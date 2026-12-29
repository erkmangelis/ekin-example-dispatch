import { useMemo, useState } from 'react';
import { api } from '../lib/api';
import { STATUS_LABEL, time } from '../lib/format';
import type { Paged, Parcel, ParcelDetail, Point, Shop } from '../lib/types';
import { Dialog } from '../ui/Dialog';
import { Copy, External, Key, Plus } from '../ui/Icons';
import { MapView, type MapMarker } from '../ui/MapView';
import { useToast } from '../ui/Toast';
import { StatusBadge, Timeline, usePolling } from './common';

// Made-up recipients on real Amsterdam streets, so booking takes two clicks. Any point works:
// click the map to drop the parcel somewhere else.
const ADDRESSES: { address: string; at: Point }[] = [
  { address: 'Westerstraat 120, Amsterdam', at: { latitude: 52.3776, longitude: 4.8823 } },
  { address: 'Nieuwe Herengracht 95, Amsterdam', at: { latitude: 52.3655, longitude: 4.9076 } },
  { address: 'Van Baerlestraat 33, Amsterdam', at: { latitude: 52.3585, longitude: 4.8792 } },
  { address: 'Dapperstraat 41, Amsterdam', at: { latitude: 52.3631, longitude: 4.9295 } },
  { address: 'Jan Pieter Heijestraat 88, Amsterdam', at: { latitude: 52.3643, longitude: 4.8585 } },
  { address: 'Govert Flinckstraat 210, Amsterdam', at: { latitude: 52.3560, longitude: 4.8930 } },
];

export function ShopPage() {
  const [shop] = usePolling(() => api<Shop>('/v1/shop', { as: 'shop' }), 15000);
  const [parcels, reload] = usePolling(() => api<Paged<Parcel>>('/v1/shop/parcels?pageSize=50', { as: 'shop' }), 4000);
  const [booking, setBooking] = useState(false);
  const [keys, setKeys] = useState(false);
  const [open, setOpen] = useState<string | null>(null);

  return (
    <div className="page">
      <div className="page-head">
        <div>
          <h1>{shop?.name ?? 'Your shop'}</h1>
          <p className="muted small">{shop?.address}</p>
        </div>
        <div className="row gap">
          <button type="button" className="btn" onClick={() => setKeys(true)}><Key /> Store API key</button>
          <button type="button" className="btn primary" disabled={!shop} onClick={() => setBooking(true)}><Plus /> Book a parcel</button>
        </div>
      </div>
      {!parcels ? <div className="skeleton" style={{ height: 320 }} /> : parcels.items.length === 0 ? (
        <div className="empty card"><strong>No parcels yet</strong>Book one, then follow it on the Dispatch tab and its tracking page.</div>
      ) : (
        <div className="table-wrap card">
          <table className="table">
            <thead><tr><th>Code</th><th>Recipient</th><th>Status</th><th>Booked</th><th><span className="sr-only">Open</span></th></tr></thead>
            <tbody>
              {parcels.items.map((parcel) => (
                <tr key={parcel.id} onClick={() => setOpen(parcel.id)} className="clickable">
                  <td className="mono">{parcel.trackingCode}{parcel.reference && <div className="faint small">{parcel.reference}</div>}</td>
                  <td>{parcel.recipientName}<div className="small muted">{parcel.dropoffAddress}</div></td>
                  <td><StatusBadge status={parcel.status} /></td>
                  <td className="small muted">{time(parcel.createdAt)}</td>
                  <td><button type="button" className="btn small ghost" onClick={(e) => { e.stopPropagation(); setOpen(parcel.id); }}>Details</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {booking && shop && <BookDialog shop={shop} onClose={() => setBooking(false)} onBooked={(id) => { setBooking(false); reload(); setOpen(id); }} />}
      {open && <ShopParcel id={open} onClose={() => setOpen(null)} onChanged={reload} />}
      {keys && <KeyDialog onClose={() => setKeys(false)} />}
    </div>
  );
}

function BookDialog({ shop, onClose, onBooked }: { shop: Shop; onClose: () => void; onBooked: (id: string) => void }) {
  const toast = useToast();
  const [name, setName] = useState('Marit Jonker');
  const [phone, setPhone] = useState('+31 6 2468 1357');
  const [address, setAddress] = useState(ADDRESSES[0]!.address);
  const [at, setAt] = useState<Point>(ADDRESSES[0]!.at);
  const [size, setSize] = useState('Small');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [errors, setErrors] = useState<Record<string, string[]>>({});

  const markers = useMemo<MapMarker[]>(() => [
    { id: 'shop', at: shop.location, kind: 'pickup', label: shop.name },
    { id: 'to', at, kind: 'dropoff', label: address, selected: true },
  ], [shop, at, address]);

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    setBusy(true);
    try {
      const parcel = await api<Parcel>('/v1/shop/parcels', {
        as: 'shop',
        body: { recipientName: name, recipientPhone: phone, dropoffAddress: address, dropoffLatitude: at.latitude, dropoffLongitude: at.longitude, size, note: note || undefined },
      });
      toast(`Booked ${parcel.trackingCode}`);
      onBooked(parcel.id);
    } catch (error) {
      setErrors((error as { errors?: Record<string, string[]> }).errors ?? {});
      toast(error instanceof Error ? error.message : 'Booking failed.');
      setBusy(false);
    }
  };
  const fieldError = (key: string) => errors[key]?.[0] ?? errors[key.charAt(0).toUpperCase() + key.slice(1)]?.[0];

  return (
    <Dialog title="Book a parcel" onClose={onClose}>
      <form className="stack" onSubmit={submit}>
        <div className="grid two">
          <label className="field"><span>Recipient</span><input value={name} onChange={(e) => setName(e.target.value)} required maxLength={100} />{fieldError('recipientName') && <em>{fieldError('recipientName')}</em>}</label>
          <label className="field"><span>Phone</span><input value={phone} onChange={(e) => setPhone(e.target.value)} required inputMode="tel" />{fieldError('recipientPhone') && <em>{fieldError('recipientPhone')}</em>}</label>
        </div>
        <label className="field">
          <span>Address</span>
          <select value={ADDRESSES.some((a) => a.address === address) ? address : ''} onChange={(e) => { const pick = ADDRESSES.find((a) => a.address === e.target.value); if (pick) { setAddress(pick.address); setAt(pick.at); } }}>
            {ADDRESSES.map((a) => <option key={a.address} value={a.address}>{a.address}</option>)}
            {!ADDRESSES.some((a) => a.address === address) && <option value="">{address}</option>}
          </select>
        </label>
        <MapView markers={markers} fitKey={shop.id} className="map form-map" onMapClick={(point) => { setAt(point); setAddress(`Pinned point ${point.latitude.toFixed(4)}, ${point.longitude.toFixed(4)}`); }} />
        <p className="faint small">Or click the map to drop it anywhere.</p>
        <div className="grid two">
          <label className="field"><span>Size</span><select value={size} onChange={(e) => setSize(e.target.value)}><option>Small</option><option>Medium</option><option>Large</option></select></label>
          <label className="field"><span>Note for the driver</span><input value={note} onChange={(e) => setNote(e.target.value)} maxLength={300} placeholder="Ring twice" /></label>
        </div>
        <div className="row gap end">
          <button type="button" className="btn ghost" onClick={onClose}>Cancel</button>
          <button type="submit" className="btn primary" disabled={busy}>Book</button>
        </div>
      </form>
    </Dialog>
  );
}

function ShopParcel({ id, onClose, onChanged }: { id: string; onClose: () => void; onChanged: () => void }) {
  const toast = useToast();
  const [detail, reload] = usePolling(() => api<ParcelDetail>(`/v1/shop/parcels/${id}`, { as: 'shop' }), 4000, [id]);
  const cancel = async () => {
    try { await api(`/v1/shop/parcels/${id}/cancel`, { as: 'shop', method: 'POST' }); toast('Cancelled'); reload(); onChanged(); } catch (e) { toast(e instanceof Error ? e.message : 'That did not work.'); }
  };
  const link = detail ? new URL(detail.parcel.trackingUrl, location.origin) : null;
  const localLink = link ? `${location.origin}${link.pathname}${link.search}` : '';
  return (
    <Dialog title={detail ? detail.parcel.trackingCode : 'Parcel'} onClose={onClose} drawer>
      {!detail ? <div className="skeleton" style={{ height: 240 }} /> : (
        <div className="stack">
          <div><StatusBadge status={detail.parcel.status} /> <span className="small muted">{STATUS_LABEL[detail.parcel.status]}</span></div>
          <dl className="facts">
            <dt>To</dt><dd>{detail.parcel.recipientName}<br /><span className="small muted">{detail.parcel.dropoffAddress}</span></dd>
            <dt>Parcel</dt><dd>{detail.parcel.size}{detail.parcel.note ? ` · “${detail.parcel.note}”` : ''}</dd>
            {detail.parcel.receivedBy && <><dt>Received by</dt><dd>{detail.parcel.receivedBy}</dd></>}
            {detail.parcel.failureReason && <><dt>Why not</dt><dd>{detail.parcel.failureReason}</dd></>}
          </dl>
          <section className="stack tight">
            <h3>Tracking link for the recipient</h3>
            <p className="faint small">Anyone with this link sees this parcel only, and the driver only while it is on the way.</p>
            <div className="row gap">
              <a className="btn small" href={localLink} target="_blank" rel="noopener noreferrer">Open the tracking page <External /></a>
              <button type="button" className="btn small ghost" onClick={() => navigator.clipboard.writeText(localLink).then(() => toast('Link copied'))}><Copy /> Copy</button>
            </div>
          </section>
          <section className="stack tight"><h3>Timeline</h3><Timeline entries={detail.timeline} /></section>
          {(detail.parcel.status === 'Booked' || detail.parcel.status === 'Assigned') && <button type="button" className="btn small danger-ghost" onClick={cancel}>Cancel this parcel</button>}
        </div>
      )}
    </Dialog>
  );
}

function KeyDialog({ onClose }: { onClose: () => void }) {
  const toast = useToast();
  const [key, setKey] = useState<string | null>(null);
  const create = async () => {
    try {
      const created = await api<{ key: string }>('/v1/api-keys', { as: 'shop', body: { name: 'Web store', scopes: ['parcels:read', 'parcels:write'], expiresInDays: 30 } });
      setKey(created.key);
    } catch (e) { toast(e instanceof Error ? e.message : 'That did not work.'); }
  };
  const example = `curl -X POST ${location.origin}/v1/shop/parcels \\\n  -H "X-Api-Key: ${key ?? '<key>'}" -H "Content-Type: application/json" \\\n  -d '{"recipientName":"Ada","recipientPhone":"+31 6 1111 2222","dropoffAddress":"Spui 21, Amsterdam","dropoffLatitude":52.369,"dropoffLongitude":4.889,"reference":"ORDER-1001"}'`;
  return (
    <Dialog title="Store API key" onClose={onClose}>
      <div className="stack">
        <p className="small muted">Your web store books parcels with a key instead of a person signing in. A key only reaches this shop's parcels; booking twice with the same <code>reference</code> returns the first parcel.</p>
        {key ? <div className="code"><code>{key}</code></div> : <button type="button" className="btn primary" onClick={create}><Key /> Create a key</button>}
        {key && <p className="faint small">Shown once. It is stored hashed.</p>}
        <pre className="code small">{example}</pre>
      </div>
    </Dialog>
  );
}
