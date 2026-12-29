// The API's shapes, as the page uses them (see the records in src/Dispatch.Api/Features).

export interface Point { latitude: number; longitude: number }

export type Status = 'Booked' | 'Assigned' | 'PickedUp' | 'Delivered' | 'Failed' | 'Cancelled';

export interface Parcel {
  id: string;
  trackingCode: string;
  status: Status;
  depotId: string;
  shopId: string;
  shopName: string;
  pickup: Point;
  pickupAddress: string;
  recipientName: string;
  recipientPhone: string;
  dropoffAddress: string;
  dropoff: Point;
  size: string;
  note: string | null;
  reference: string | null;
  driverId: string | null;
  assignedAt: string | null;
  pickedUpAt: string | null;
  closedAt: string | null;
  receivedBy: string | null;
  failureReason: string | null;
  createdAt: string;
  version: number;
  trackingUrl: string;
}

export interface TimelineEntry { status: Status; at: string; detail: string | null }

export interface ParcelDetail { parcel: Parcel; timeline: TimelineEntry[] }

export interface Driver {
  id: string;
  name: string;
  vehicle: 'Bike' | 'Car' | 'Van';
  phone: string | null;
  onShift: boolean;
  shiftStartedAt: string | null;
  position: Point | null;
  lastSeenAt: string | null;
  openStops: number;
  linked: boolean;
}

export interface Depot { id: string; name: string; address: string; location: Point; timeZone: string }

export interface Board { depot: Depot; unassigned: Parcel[]; inProgress: Parcel[]; drivers: Driver[] }

export interface DriverDay { driver: Driver; depot: Depot; stops: Parcel[] }

export interface NearbyDriver { driver: Driver; distanceMetres: number }

export interface Shop { id: string; name: string; address: string; location: Point; depotId: string }

export interface Paged<T> { items: T[]; page: number; pageSize: number; totalCount: number }

export interface SearchHit { id: string; title: string; snippet: string | null; score: number; updatedAt: string }

export interface Notification { id: string; type: string; title: string; body: string; link: string | null; createdAt: string; readAt: string | null }

export interface TrackedDriver { firstName: string; vehicle: string; position: Point | null; seenAt: string | null }

export interface Tracking {
  trackingCode: string;
  status: Status;
  shopName: string;
  recipientName: string;
  dropoffAddress: string;
  dropoff: Point;
  timeline: TimelineEntry[];
  driver: TrackedDriver | null;
}

export type Role = 'dispatcher' | 'driver' | 'shop';

export interface MemberRole { role: Role; id: string; name: string; depotId: string }

export interface CompanyMe { userId: string; name: string | null; email: string | null; roles: MemberRole[]; permissions: string[] }

export interface DemoAccount { role: Role; name: string; email: string; token: string; bot: boolean }

export interface DemoVisit { id: string; expiresAt: string; accounts: DemoAccount[] }
export interface PageSliceHits { items: SearchHit[] }
