import { useMemo } from 'react';
import { api } from '../lib/api';
import { ago, STATUS_LABEL } from '../lib/format';
import type { Tracking } from '../lib/types';
import { MapView, type MapMarker } from '../ui/MapView';
import { Timeline, usePolling } from './common';

/** The recipient's page: no account, only the key in the link. */
export function TrackPage({ code }: { code: string }) {
  const key = new URLSearchParams(location.search).get('key') ?? '';
  const [tracking, , error] = usePolling(() => api<Tracking>(`/v1/track/${encodeURIComponent(code)}?key=${encodeURIComponent(key)}`, { anonymous: true }), 5000, [code, key]);
  const markers = useMemo<MapMarker[]>(() => {
    if (!tracking) return [];
    const list: MapMarker[] = [{ id: 'home', at: tracking.dropoff, kind: 'dropoff', label: 'Your address', selected: true }];
    if (tracking.driver?.position) list.push({ id: 'driver', at: tracking.driver.position, kind: 'driver', text: tracking.driver.firstName.slice(0, 2), label: tracking.driver.firstName });
    return list;
  }, [tracking]);

  return (
    <div className="track">
      <header className="track-head">
        <img src="/favicon.svg" alt="" width="28" height="28" />
        <span className="strong">Parcel tracking</span>
      </header>
      {!tracking ? (
        error ? <div className="empty card"><strong>We could not find that parcel</strong>Check the link in your message: it opens one parcel only.</div> : <div className="skeleton" style={{ height: 360 }} />
      ) : (
        <div className="track-body">
          <div className="card stack">
            <span className="eyebrow">From {tracking.shopName}</span>
            <h1>{STATUS_LABEL[tracking.status]}</h1>
            {tracking.driver && (
              <p className="muted">{tracking.driver.firstName} ({tracking.driver.vehicle.toLowerCase()}) {tracking.status === 'PickedUp' ? `is on the way${tracking.driver.seenAt ? `, seen ${ago(tracking.driver.seenAt)}` : ''}.` : 'will pick it up soon.'}</p>
            )}
            <p className="small">{tracking.recipientName}<br /><span className="muted">{tracking.dropoffAddress}</span></p>
            <p className="faint small mono">{tracking.trackingCode}</p>
          </div>
          <MapView markers={markers} fitKey={`${tracking.trackingCode}-${!!tracking.driver?.position}`} className="map track-map" />
          <div className="card"><Timeline entries={[...tracking.timeline].reverse()} /></div>
        </div>
      )}
    </div>
  );
}
