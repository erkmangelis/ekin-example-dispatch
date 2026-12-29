import type { Point, Status } from './types';

export const STATUS_LABEL: Record<Status, string> = {
  Booked: 'Waiting for a driver',
  Assigned: 'Driver on the way to pick up',
  PickedUp: 'Out for delivery',
  Delivered: 'Delivered',
  Failed: 'Not delivered',
  Cancelled: 'Cancelled',
};

export const STATUS_SHORT: Record<Status, string> = {
  Booked: 'Waiting',
  Assigned: 'Assigned',
  PickedUp: 'Out for delivery',
  Delivered: 'Delivered',
  Failed: 'Failed',
  Cancelled: 'Cancelled',
};

export const time = (value: string | null | undefined) =>
  value ? new Date(value).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' }) : '';

export function ago(value: string | null | undefined): string {
  if (!value) return '';
  const seconds = Math.max(0, Math.round((Date.now() - new Date(value).getTime()) / 1000));
  if (seconds < 45) return 'just now';
  const minutes = Math.round(seconds / 60);
  if (minutes < 60) return `${minutes} min ago`;
  return `${Math.floor(minutes / 60)} h ${minutes % 60} min ago`;
}

export const distance = (metres: number) => (metres < 950 ? `${Math.round(metres / 10) * 10} m` : `${(metres / 1000).toFixed(1)} km`);

/** Metres between two points on the earth (haversine), for the page's own simulation only. */
export function metresBetween(a: Point, b: Point): number {
  const rad = Math.PI / 180;
  const dLat = (b.latitude - a.latitude) * rad;
  const dLon = (b.longitude - a.longitude) * rad;
  const h = Math.sin(dLat / 2) ** 2 + Math.cos(a.latitude * rad) * Math.cos(b.latitude * rad) * Math.sin(dLon / 2) ** 2;
  return 2 * 6371000 * Math.asin(Math.sqrt(h));
}

/** A point that far from a towards b, or b itself when it is closer. */
export function stepTowards(a: Point, b: Point, metres: number): Point {
  const total = metresBetween(a, b);
  if (total <= metres) return b;
  const t = metres / total;
  return { latitude: a.latitude + (b.latitude - a.latitude) * t, longitude: a.longitude + (b.longitude - a.longitude) * t };
}
