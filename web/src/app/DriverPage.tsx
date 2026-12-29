import { useEffect, useMemo, useRef, useState } from 'react';
import { api, demoVisit, download } from '../lib/api';
import { step, nextStop, TICK_MS } from '../lib/drive';
import { distance, metresBetween, STATUS_LABEL, time } from '../lib/format';
import type { DriverDay, Parcel, Point } from '../lib/types';
import { Dialog } from '../ui/Dialog';
import { Download, Pin, Trash } from '../ui/Icons';
import { MapView, type MapMarker } from '../ui/MapView';
import { useToast } from '../ui/Toast';
import { StatusBadge, usePolling } from './common';

type Gps = 'simulated' | 'device' | 'off';

/** The driver's phone: the shift, the next stop with its buttons, the rest of the day. */
export function DriverPage() {
  const toast = useToast();
  const [day, reload, error] = usePolling(() => api<DriverDay>('/v1/driver', { as: 'driver' }), 4000);
  const [gps, setGps] = useState<Gps>(demoVisit() ? 'simulated' : 'device');
  const [at, setAt] = useState<Point | null>(null);
  const [busy, setBusy] = useState(false);
  const [failing, setFailing] = useState<Parcel | null>(null);
  const dayRef = useRef(day);
  dayRef.current = day;
  const atRef = useRef(at);
  atRef.current = at;

  const onShift = day?.driver.onShift ?? false;

  // Simulated GPS: drive towards the next stop and report, as the phone would. No automatic
  // pickup or delivery: on this page the visitor presses those buttons.
  useEffect(() => {
    if (!onShift || gps !== 'simulated') return;
    const timer = window.setInterval(() => {
      const current = dayRef.current;
      if (!current) return;
      const from = atRef.current ?? current.driver.position ?? current.depot.location;
      step('driver', current, from, false).then(setAt, () => {});
    }, TICK_MS);
    return () => window.clearInterval(timer);
  }, [onShift, gps]);

  // The phone's own position, when the visitor allows it.
  useEffect(() => {
    if (!onShift || gps !== 'device' || !navigator.geolocation) return;
    const watch = navigator.geolocation.watchPosition(
      (position) => {
        const point = { latitude: position.coords.latitude, longitude: position.coords.longitude };
        setAt(point);
        api('/v1/driver/position', { as: 'driver', body: { ...point, speed: position.coords.speed ?? undefined } }).catch(() => {});
      },
      () => { toast('The browser gave no position. Switched to simulated GPS.'); setGps('simulated'); },
      { enableHighAccuracy: true, maximumAge: 5000 },
    );
    return () => navigator.geolocation.clearWatch(watch);
  }, [onShift, gps, toast]);

  const run = async (action: () => Promise<unknown>, done: string) => {
    setBusy(true);
    try { await action(); toast(done); reload(); } catch (e) { toast(e instanceof Error ? e.message : 'That did not work.'); } finally { setBusy(false); }
  };

  const shift = (value: boolean) => run(() => api('/v1/driver/shift', { as: 'driver', body: { onShift: value } }), value ? 'Shift started' : 'Shift ended');
  const next = day ? nextStop(day.stops) : null;
  const here = at ?? day?.driver.position ?? null;
  const open = day?.stops.filter((s) => s.status === 'Assigned' || s.status === 'PickedUp') ?? [];
  const closed = day?.stops.filter((s) => s.status !== 'Assigned' && s.status !== 'PickedUp') ?? [];

  const markers = useMemo<MapMarker[]>(() => {
    if (!day) return [];
    const list: MapMarker[] = [];
    for (const stop of open) {
      list.push(stop.status === 'Assigned'
        ? { id: `${stop.id}-p`, at: stop.pickup, kind: 'pickup', label: `Pick up at ${stop.shopName}`, selected: next?.parcel.id === stop.id }
        : { id: `${stop.id}-d`, at: stop.dropoff, kind: 'dropoff', label: `Deliver to ${stop.recipientName}`, selected: next?.parcel.id === stop.id });
    }
    if (here && onShift) list.push({ id: 'me', at: here, kind: 'me', label: 'You', text: 'You' });
    else list.push({ id: 'depot', at: day.depot.location, kind: 'depot', label: day.depot.name, text: 'D' });
    return list;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [day, here, onShift]);

  if (!day) return <div className="page narrow">{error ? <p className="alert danger">{error}</p> : <div className="skeleton" style={{ height: 420 }} />}</div>;

  return (
    <div className="page narrow phone">
      <div className="card shift">
        <div className="row spread">
          <div>
            <div className="strong">{onShift ? 'On shift' : 'Off shift'}</div>
            <div className="small muted">{onShift ? `Since ${time(day.driver.shiftStartedAt)} · ${open.length} open stops` : 'Nobody sees where you are while off shift.'}</div>
          </div>
          <button type="button" className={`btn ${onShift ? '' : 'primary'}`} disabled={busy} onClick={() => shift(!onShift)}>{onShift ? 'End shift' : 'Start shift'}</button>
        </div>
        {onShift && (
          <div className="gps" role="group" aria-label="Where your position comes from">
            <Pin />
            {(['simulated', 'device'] as Gps[]).map((mode) => (
              <button key={mode} type="button" aria-pressed={gps === mode} onClick={() => setGps(mode)}>{mode === 'simulated' ? 'Simulated GPS' : "This device's GPS"}</button>
            ))}
          </div>
        )}
      </div>

      <MapView markers={markers} fitKey={`${onShift}-${next?.parcel.id ?? 'none'}`} className="map phone-map" />

      {next ? (
        <div className="card next">
          <div className="row spread">
            <span className="eyebrow">{next.leg === 'pickup' ? 'Next: pick up' : 'Next: deliver'}</span>
            {here && <span className="small faint">{distance(metresBetween(here, next.target))} away</span>}
          </div>
          {next.leg === 'pickup' ? (
            <>
              <div className="strong big">{next.parcel.shopName}</div>
              <div className="muted">{next.parcel.pickupAddress}</div>
            </>
          ) : (
            <>
              <div className="strong big">{next.parcel.recipientName}</div>
              <div className="muted">{next.parcel.dropoffAddress}</div>
              <div className="small">{next.parcel.recipientPhone}</div>
            </>
          )}
          <div className="small faint">{next.parcel.trackingCode} · {next.parcel.size}{next.parcel.note ? ` · “${next.parcel.note}”` : ''}</div>
          <div className="row gap">
            {next.leg === 'pickup' ? (
              <button type="button" className="btn primary grow" disabled={busy || !onShift} onClick={() => run(() => api(`/v1/driver/parcels/${next.parcel.id}/pickup`, { as: 'driver', method: 'POST' }), 'Picked up')}>I have the parcel</button>
            ) : (
              <>
                <button type="button" className="btn primary grow" disabled={busy || !onShift} onClick={() => run(() => api(`/v1/driver/parcels/${next.parcel.id}/deliver`, { as: 'driver', body: { receivedBy: next.parcel.recipientName } }), 'Delivered')}>Delivered</button>
                <button type="button" className="btn" disabled={busy || !onShift} onClick={() => setFailing(next.parcel)}>Couldn't deliver</button>
              </>
            )}
          </div>
          {!onShift && <p className="small faint">Start your shift to work your stops.</p>}
        </div>
      ) : (
        <div className="card empty">
          <strong>No open stops</strong>
          {demoVisit() ? 'Switch to Dispatch and give one of the waiting parcels to Sam Jansen.' : 'The dispatcher gives you parcels; they show up here.'}
        </div>
      )}

      {open.length > 1 && (
        <section className="stack tight">
          <h2>Also today</h2>
          <ul className="list">
            {open.filter((s) => s.id !== next?.parcel.id).map((stop) => <StopRow key={stop.id} stop={stop} />)}
          </ul>
        </section>
      )}
      {closed.length > 0 && (
        <section className="stack tight">
          <h2>Done</h2>
          <ul className="list">{closed.map((stop) => <StopRow key={stop.id} stop={stop} />)}</ul>
        </section>
      )}

      <div className="row gap wrap">
        <button type="button" className="btn small" onClick={() => download('/v1/driver/manifest.pdf', 'my-manifest.pdf', 'driver').catch((e: Error) => toast(e.message))}><Download /> Today's manifest</button>
        <button type="button" className="btn small ghost" onClick={() => run(() => api('/v1/driver/trail/erase', { as: 'driver', method: 'POST' }), 'Your trail is being erased')}><Trash /> Erase my trail</button>
      </div>

      {failing && <FailDialog parcel={failing} onClose={() => setFailing(null)} onDone={() => { setFailing(null); reload(); }} />}
    </div>
  );
}

function StopRow({ stop }: { stop: Parcel }) {
  return (
    <li className="row-static">
      <span className="grow">
        <span className="row spread"><strong>{stop.status === 'Assigned' ? stop.shopName : stop.recipientName}</strong><StatusBadge status={stop.status} /></span>
        <span className="small muted">{stop.status === 'Assigned' ? stop.pickupAddress : stop.dropoffAddress}</span>
        <span className="small faint">{STATUS_LABEL[stop.status]}{stop.closedAt ? ` · ${time(stop.closedAt)}` : ''}{stop.failureReason ? ` · ${stop.failureReason}` : ''}</span>
      </span>
    </li>
  );
}

const REASONS = ['Nobody home', 'Address not found', 'Refused by the recipient'];

function FailDialog({ parcel, onClose, onDone }: { parcel: Parcel; onClose: () => void; onDone: () => void }) {
  const toast = useToast();
  const [reason, setReason] = useState(REASONS[0]!);
  const [busy, setBusy] = useState(false);
  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    setBusy(true);
    try {
      await api(`/v1/driver/parcels/${parcel.id}/fail`, { as: 'driver', body: { reason } });
      toast('Marked as not delivered');
      onDone();
    } catch (e) {
      toast(e instanceof Error ? e.message : 'That did not work.');
      setBusy(false);
    }
  };
  return (
    <Dialog title="Couldn't deliver" onClose={onClose}>
      <form className="stack" onSubmit={submit}>
        <p className="small muted">{parcel.recipientName}, {parcel.dropoffAddress}. The shop and the recipient see the reason.</p>
        <div className="stack tight">
          {REASONS.map((item) => (
            <label key={item} className="radio"><input type="radio" name="reason" checked={reason === item} onChange={() => setReason(item)} /> {item}</label>
          ))}
          <label className="field">
            <span>Or say why</span>
            <input value={REASONS.includes(reason) ? '' : reason} onChange={(e) => setReason(e.target.value || REASONS[0]!)} maxLength={200} />
          </label>
        </div>
        <div className="row gap end">
          <button type="button" className="btn ghost" onClick={onClose}>Back</button>
          <button type="submit" className="btn danger" disabled={busy || reason.trim().length < 3}>Not delivered</button>
        </div>
      </form>
    </Dialog>
  );
}
