import { useMemo, useState } from 'react';
import { api, download } from '../lib/api';
import { ago, distance, STATUS_LABEL, time } from '../lib/format';
import type { Board, Driver, NearbyDriver, Notification, Paged, Parcel, ParcelDetail, PageSliceHits, Point } from '../lib/types';
import { MapView, type MapMarker } from '../ui/MapView';
import { Bell, Close, Download, Search } from '../ui/Icons';
import { useToast } from '../ui/Toast';
import { initials, Snippet, StatusBadge, Timeline, usePolling } from './common';

type Selection = { kind: 'parcel'; id: string } | { kind: 'driver'; id: string } | null;

export function DispatchPage() {
  const [board, reload, error] = usePolling(() => api<Board>('/v1/dispatch/board', { as: 'dispatcher' }), 3000);
  const [selection, setSelection] = useState<Selection>(null);
  const [trail, setTrail] = useState<Point[] | undefined>();

  const drivers = useMemo(() => new Map((board?.drivers ?? []).map((driver) => [driver.id, driver])), [board]);
  const markers = useMemo<MapMarker[]>(() => {
    if (!board) return [];
    const list: MapMarker[] = [{ id: 'depot', at: board.depot.location, kind: 'depot', label: `Depot ${board.depot.name}`, text: 'D' }];
    for (const parcel of board.unassigned) {
      list.push({ id: parcel.id, at: parcel.dropoff, kind: 'parcel', label: `${parcel.trackingCode}: ${parcel.dropoffAddress}`, selected: selection?.kind === 'parcel' && selection.id === parcel.id, onClick: () => setSelection({ kind: 'parcel', id: parcel.id }) });
    }
    const chosen = selection?.kind === 'parcel' ? [...board.inProgress, ...board.unassigned].find((p) => p.id === selection.id) : undefined;
    if (chosen && chosen.status !== 'Booked') {
      list.push({ id: `${chosen.id}-drop`, at: chosen.dropoff, kind: 'dropoff', label: `Drop-off: ${chosen.dropoffAddress}`, selected: true });
    }
    if (chosen) list.push({ id: `${chosen.id}-pick`, at: chosen.pickup, kind: 'pickup', label: `Pickup: ${chosen.shopName}` });
    for (const driver of board.drivers) {
      if (!driver.position) continue;
      list.push({ id: driver.id, at: driver.position, kind: 'driver', text: initials(driver.name), label: `${driver.name} (${driver.vehicle}), ${driver.openStops} open stops`, selected: (selection?.kind === 'driver' && selection.id === driver.id) || chosen?.driverId === driver.id, onClick: () => setSelection({ kind: 'driver', id: driver.id }) });
    }
    return list;
  }, [board, selection]);

  if (!board) return <div className="page">{error ? <p className="alert danger">{error}</p> : <div className="skeleton" style={{ height: 480 }} />}</div>;

  return (
    <div className="board">
      <aside className="board-side">
        <div className="board-head">
          <div>
            <h1>{board.depot.name}</h1>
            <p className="faint small">{board.unassigned.length} waiting · {board.inProgress.length} moving · {board.drivers.filter((d) => d.onShift).length} of {board.drivers.length} drivers on shift</p>
          </div>
          <Notifications />
        </div>
        <SearchBox onPick={(id) => setSelection({ kind: 'parcel', id })} />
        <section>
          <h2>Waiting for a driver</h2>
          {board.unassigned.length === 0 ? <p className="faint small">Nothing waiting. Book one from the Shop tab.</p> : (
            <ul className="list">
              {board.unassigned.map((parcel) => <ParcelRow key={parcel.id} parcel={parcel} active={selection?.kind === 'parcel' && selection.id === parcel.id} onClick={() => setSelection({ kind: 'parcel', id: parcel.id })} />)}
            </ul>
          )}
        </section>
        <section>
          <h2>With drivers</h2>
          <ul className="list">
            {board.inProgress.map((parcel) => <ParcelRow key={parcel.id} parcel={parcel} driver={parcel.driverId ? drivers.get(parcel.driverId) : undefined} active={selection?.kind === 'parcel' && selection.id === parcel.id} onClick={() => setSelection({ kind: 'parcel', id: parcel.id })} />)}
          </ul>
        </section>
        <section>
          <h2>Drivers</h2>
          <ul className="list">
            {board.drivers.map((driver) => (
              <li key={driver.id}>
                <button type="button" className={`row-btn${selection?.kind === 'driver' && selection.id === driver.id ? ' active' : ''}`} onClick={() => setSelection({ kind: 'driver', id: driver.id })}>
                  <span className={`avatar${driver.onShift ? ' on' : ''}`}>{initials(driver.name)}</span>
                  <span className="grow">
                    <strong>{driver.name}</strong>
                    <span className="small faint">{driver.vehicle} · {driver.onShift ? `on shift, seen ${ago(driver.lastSeenAt)}` : 'off shift'}</span>
                  </span>
                  <span className="count" title="Open stops">{driver.openStops}</span>
                </button>
              </li>
            ))}
          </ul>
        </section>
      </aside>
      <div className="board-map">
        <MapView markers={markers} line={selection?.kind === 'driver' ? trail : undefined} fitKey={board.depot.id} />
        {selection?.kind === 'parcel' && <ParcelPanel id={selection.id} board={board} onClose={() => setSelection(null)} onChanged={reload} />}
        {selection?.kind === 'driver' && drivers.get(selection.id) && <DriverPanel driver={drivers.get(selection.id)!} onTrail={setTrail} onClose={() => { setSelection(null); setTrail(undefined); }} />}
      </div>
    </div>
  );
}

function ParcelRow({ parcel, driver, active, onClick }: { parcel: Parcel; driver?: Driver; active: boolean; onClick: () => void }) {
  return (
    <li>
      <button type="button" className={`row-btn${active ? ' active' : ''}`} onClick={onClick}>
        <span className="grow">
          <span className="row spread"><strong className="mono">{parcel.trackingCode}</strong><StatusBadge status={parcel.status} /></span>
          <span className="small">{parcel.recipientName}, {parcel.dropoffAddress.split(',')[0]}</span>
          <span className="small faint">{parcel.shopName} · {parcel.size}{driver ? ` · ${driver.name}` : ` · booked ${time(parcel.createdAt)}`}</span>
        </span>
      </button>
    </li>
  );
}

function ParcelPanel({ id, board, onClose, onChanged }: { id: string; board: Board; onClose: () => void; onChanged: () => void }) {
  const toast = useToast();
  const [detail, reload] = usePolling(() => api<ParcelDetail>(`/v1/dispatch/parcels/${id}`, { as: 'dispatcher' }), 5000, [id]);
  const open = detail && (detail.parcel.status === 'Booked' || detail.parcel.status === 'Assigned');
  const [nearby] = usePolling(() => (open ? api<NearbyDriver[]>(`/v1/dispatch/parcels/${id}/nearest-drivers`, { as: 'dispatcher' }) : Promise.resolve([] as NearbyDriver[])), 5000, [id, open]);
  const [busy, setBusy] = useState(false);

  const act = async (path: string, body?: unknown, done?: string) => {
    if (!detail) return;
    setBusy(true);
    try {
      await api(path, { as: 'dispatcher', method: 'POST', body });
      if (done) toast(done);
      reload();
      onChanged();
    } catch (error) {
      toast(error instanceof Error ? error.message : 'That did not work.');
      reload();
    } finally {
      setBusy(false);
    }
  };

  if (!detail) return <div className="panel"><div className="skeleton" style={{ height: 200 }} /></div>;
  const { parcel } = detail;
  const driver = board.drivers.find((d) => d.id === parcel.driverId);
  return (
    <div className="panel" role="region" aria-label={`Parcel ${parcel.trackingCode}`}>
      <header className="row spread">
        <div>
          <div className="mono strong">{parcel.trackingCode}</div>
          <div className="small muted">{STATUS_LABEL[parcel.status]}</div>
        </div>
        <button type="button" className="btn ghost icon-btn" onClick={onClose} aria-label="Close"><Close /></button>
      </header>
      <dl className="facts">
        <dt>To</dt><dd>{parcel.recipientName}<br /><span className="small muted">{parcel.dropoffAddress}</span></dd>
        <dt>From</dt><dd>{parcel.shopName}<br /><span className="small muted">{parcel.pickupAddress}</span></dd>
        <dt>Parcel</dt><dd>{parcel.size}{parcel.note ? ` · “${parcel.note}”` : ''}{parcel.reference ? <span className="faint"> · {parcel.reference}</span> : null}</dd>
        {driver && <><dt>Driver</dt><dd>{driver.name} <span className="faint small">({driver.vehicle})</span></dd></>}
      </dl>
      {open && (
        <section className="stack tight">
          <h3>{parcel.status === 'Booked' ? 'Give it to a driver' : 'Move it to another driver'}</h3>
          <p className="faint small">Drivers on shift, nearest to the pickup first.</p>
          {nearby === null ? <div className="skeleton" style={{ height: 80 }} /> : nearby.length === 0 ? <p className="small muted">No driver is on shift.</p> : (
            <ul className="list compact">
              {nearby.slice(0, 5).map(({ driver: d, distanceMetres }) => (
                <li key={d.id} className="row spread">
                  <span><strong>{d.name}</strong> <span className="small faint">{d.vehicle} · {distance(distanceMetres)} · {d.openStops} stops</span></span>
                  <button type="button" className="btn small" disabled={busy || d.id === parcel.driverId} onClick={() => act(`/v1/dispatch/parcels/${parcel.id}/assign`, { driverId: d.id, version: parcel.version }, `Given to ${d.name}`)}>
                    {d.id === parcel.driverId ? 'Has it' : 'Assign'}
                  </button>
                </li>
              ))}
            </ul>
          )}
          {parcel.status === 'Assigned' && <button type="button" className="btn small ghost" disabled={busy} onClick={() => act(`/v1/dispatch/parcels/${parcel.id}/unassign`, undefined, 'Back on the waiting list')}>Take it back</button>}
        </section>
      )}
      <section className="stack tight">
        <h3>Timeline</h3>
        <Timeline entries={detail.timeline} />
      </section>
    </div>
  );
}

function DriverPanel({ driver, onTrail, onClose }: { driver: Driver; onTrail: (line: Point[] | undefined) => void; onClose: () => void }) {
  const toast = useToast();
  usePolling(() => api<{ latitude: number; longitude: number }[]>(`/v1/dispatch/drivers/${driver.id}/trail?minutes=120`, { as: 'dispatcher' }).then((points) => { onTrail(points); return points; }, () => { onTrail(undefined); return []; }), 6000, [driver.id]);
  const file = (kind: 'pdf' | 'csv') => download(`/v1/dispatch/drivers/${driver.id}/manifest.${kind}`, `manifest-${driver.name.split(' ')[0]!.toLowerCase()}.${kind}`, 'dispatcher').catch((e: Error) => toast(e.message));
  return (
    <div className="panel" role="region" aria-label={driver.name}>
      <header className="row spread">
        <div>
          <div className="strong">{driver.name}</div>
          <div className="small muted">{driver.vehicle} · {driver.onShift ? `on shift since ${time(driver.shiftStartedAt)}` : 'off shift'}</div>
        </div>
        <button type="button" className="btn ghost icon-btn" onClick={onClose} aria-label="Close"><Close /></button>
      </header>
      <dl className="facts">
        <dt>Open stops</dt><dd>{driver.openStops}</dd>
        <dt>Last seen</dt><dd>{driver.onShift ? ago(driver.lastSeenAt) || 'not yet' : 'hidden while off shift'}</dd>
        {driver.phone && <><dt>Phone</dt><dd>{driver.phone}</dd></>}
      </dl>
      <p className="faint small">The line on the map is where they went in the last two hours.</p>
      <div className="row gap">
        <button type="button" className="btn small" onClick={() => file('pdf')}><Download /> Manifest PDF</button>
        <button type="button" className="btn small" onClick={() => file('csv')}><Download /> CSV</button>
      </div>
    </div>
  );
}

function SearchBox({ onPick }: { onPick: (id: string) => void }) {
  const [q, setQ] = useState('');
  const [hits, setHits] = useState<PageSliceHits | null>(null);
  const run = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!q.trim()) { setHits(null); return; }
    try { setHits(await api<PageSliceHits>(`/v1/dispatch/search?q=${encodeURIComponent(q.trim())}&pageSize=8`, { as: 'dispatcher' })); } catch { setHits({ items: [] }); }
  };
  return (
    <div className="search">
      <form onSubmit={run} role="search" className="search-form">
        <Search />
        <input value={q} onChange={(e) => { setQ(e.target.value); if (!e.target.value) setHits(null); }} placeholder="Code, recipient, street or shop" aria-label="Search parcels" />
      </form>
      {hits && (
        <ul className="list compact search-hits">
          {hits.items.length === 0 ? <li className="faint small">No parcel matches. Typos are forgiven; try a street.</li> : hits.items.map((hit) => (
            <li key={hit.id}><button type="button" className="row-btn" onClick={() => { onPick(hit.id); setHits(null); setQ(''); }}><span className="grow"><strong>{hit.title}</strong>{hit.snippet && <span className="small faint"><Snippet html={hit.snippet} /></span>}</span></button></li>
          ))}
        </ul>
      )}
    </div>
  );
}

function Notifications() {
  const [open, setOpen] = useState(false);
  const [list, reload] = usePolling(() => api<Paged<Notification>>('/v1/notifications?pageSize=20', { as: 'dispatcher' }), 8000);
  const unread = list?.items.filter((item) => !item.readAt).length ?? 0;
  const markAll = () => api('/v1/notifications/read-all', { as: 'dispatcher', method: 'POST' }).then(reload, () => {});
  return (
    <div className="bell">
      <button type="button" className="btn ghost icon-btn" aria-label={`Notifications, ${unread} unread`} aria-expanded={open} onClick={() => { setOpen(!open); if (!open && unread) void markAll(); }}>
        <Bell />{unread > 0 && <span className="dot">{unread}</span>}
      </button>
      {open && (
        <div className="popover" role="dialog" aria-label="Notifications">
          {!list || list.items.length === 0 ? <p className="faint small">Nothing yet. A parcel nobody picks up in five minutes lands here.</p> : (
            <ul className="list compact">
              {list.items.map((item) => <li key={item.id}><strong className="small">{item.title}</strong><div className="small muted">{item.body}</div><div className="faint small">{ago(item.createdAt)}</div></li>)}
            </ul>
          )}
        </div>
      )}
    </div>
  );
}
