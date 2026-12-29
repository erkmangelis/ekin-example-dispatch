// A simulated phone: moves a driver towards their next stop and reports the position, as the driver
// app would. The demo uses it for the bot drivers, and the driver page for "simulated GPS".

import { api, type As } from './api';
import { metresBetween, stepTowards } from './format';
import type { DriverDay, Parcel, Point } from './types';

/** How far a simulated driver gets per tick: quicker than real traffic, so a visitor sees progress. */
export const METRES_PER_TICK = 70;
export const TICK_MS = 3000;
const ARRIVED_METRES = 30;

/** Where the driver heads now: the pickup of an assigned parcel, else the drop-off of one on board. */
export function nextStop(stops: Parcel[]): { parcel: Parcel; target: Point; leg: 'pickup' | 'dropoff' } | null {
  const open = stops.filter((stop) => stop.status === 'Assigned' || stop.status === 'PickedUp');
  const onBoard = open.find((stop) => stop.status === 'PickedUp');
  const parcel = onBoard ?? open[0];
  if (!parcel) return null;
  return parcel.status === 'PickedUp'
    ? { parcel, target: parcel.dropoff, leg: 'dropoff' }
    : { parcel, target: parcel.pickup, leg: 'pickup' };
}

/** One step: move, report, and when at the stop, pick up or deliver if `act` allows. Returns the new position. */
export async function step(as: As, day: DriverDay, at: Point, act: boolean): Promise<Point> {
  const next = nextStop(day.stops);
  const position = next ? stepTowards(at, next.target, METRES_PER_TICK) : at;
  await api('/v1/driver/position', { as, body: { latitude: position.latitude, longitude: position.longitude, speed: next ? METRES_PER_TICK / (TICK_MS / 1000) : 0 } });
  if (act && next && metresBetween(position, next.target) < ARRIVED_METRES) {
    if (next.leg === 'pickup') await api(`/v1/driver/parcels/${next.parcel.id}/pickup`, { as, method: 'POST' });
    else await api(`/v1/driver/parcels/${next.parcel.id}/deliver`, { as, body: { receivedBy: next.parcel.recipientName } });
  }
  return position;
}
