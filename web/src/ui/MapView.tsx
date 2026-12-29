import { useEffect, useRef } from 'react';
import L from 'leaflet';
import 'leaflet/dist/leaflet.css';
import type { Point } from '../lib/types';

export type MarkerKind = 'depot' | 'driver' | 'driver-off' | 'parcel' | 'pickup' | 'dropoff' | 'me';

export interface MapMarker {
  id: string;
  at: Point;
  kind: MarkerKind;
  label: string;
  /** A short text drawn in the marker, such as a driver's initials. */
  text?: string;
  selected?: boolean;
  onClick?: () => void;
}

interface Props {
  markers: MapMarker[];
  /** Drawn as a line, such as a driver's trail. */
  line?: Point[];
  /** Refit the view when this value changes; otherwise the visitor's panning is kept. */
  fitKey?: string;
  onMapClick?: (point: Point) => void;
  className?: string;
}

const icon = (marker: MapMarker) => L.divIcon({
  className: `pin pin-${marker.kind}${marker.selected ? ' pin-selected' : ''}`,
  html: marker.text ? `<span>${marker.text.replace(/[^A-Za-z0-9]/g, '').slice(0, 3)}</span>` : '',
  iconSize: marker.kind === 'depot' ? [30, 30] : marker.kind.startsWith('driver') || marker.kind === 'me' ? [28, 28] : [18, 18],
});

/** An OpenStreetMap map with the app's own markers; Leaflet is driven directly, without a React wrapper. */
export function MapView({ markers, line, fitKey, onMapClick, className }: Props) {
  const host = useRef<HTMLDivElement>(null);
  const map = useRef<L.Map | null>(null);
  const layer = useRef<L.LayerGroup | null>(null);
  const click = useRef(onMapClick);
  click.current = onMapClick;

  useEffect(() => {
    if (!host.current) return;
    const created = L.map(host.current, { zoomControl: true, attributionControl: true }).setView([52.37, 4.89], 13);
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19,
      attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
    }).addTo(created);
    created.on('click', (event: L.LeafletMouseEvent) => click.current?.({ latitude: event.latlng.lat, longitude: event.latlng.lng }));
    created.attributionControl.setPrefix('<a href="https://leafletjs.com">Leaflet</a>');
    layer.current = L.layerGroup().addTo(created);
    map.current = created;
    return () => { created.remove(); map.current = null; };
  }, []);

  useEffect(() => {
    const group = layer.current;
    if (!group) return;
    group.clearLayers();
    if (line && line.length > 1) {
      L.polyline(line.map((p) => [p.latitude, p.longitude] as [number, number]), { className: 'trail' }).addTo(group);
    }
    for (const marker of markers) {
      const item = L.marker([marker.at.latitude, marker.at.longitude], { icon: icon(marker), title: marker.label, keyboard: !!marker.onClick, zIndexOffset: marker.selected ? 1000 : marker.kind.startsWith('driver') ? 500 : 0 });
      item.bindTooltip(marker.label, { direction: 'top', offset: [0, -10] });
      if (marker.onClick) item.on('click', marker.onClick);
      item.addTo(group);
    }
  }, [markers, line]);

  useEffect(() => {
    if (!map.current || markers.length === 0) return;
    const bounds = L.latLngBounds(markers.map((m) => [m.at.latitude, m.at.longitude] as [number, number]));
    map.current.fitBounds(bounds.pad(0.15), { maxZoom: 15 });
    // Only when fitKey changes: later marker moves keep the visitor's view.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [fitKey]);

  return <div ref={host} className={className ?? 'map'} />;
}
