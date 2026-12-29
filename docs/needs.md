# Needs: courier dispatch

Written before choosing Ekin's options, so the project decides and the template has to fit. This is
the fourth lab-test app, picked to exercise the options the first three never used.

## Who uses it

A small same-day courier company in one city: a few dispatchers, ten to fifty drivers on bikes and
vans, and a few hundred shops that send parcels to their customers.

- **Shops** sign in to book parcels, or let their online store do it through the API. They want
  to know when a parcel is picked up, delivered or fails, in their own system, without polling.
- **Dispatchers** see every open parcel and every driver on a map, give parcels to drivers, find a
  parcel by a half-remembered name or street, and print each driver's list for the day.
- **Drivers** see their stops in order, mark each one picked up, delivered or failed, and their
  phone reports where they are every few seconds while on shift.
- **Recipients** have no account. A tracking link shows the parcel's status and, once it is out
  for delivery, where the driver is.

Accounts already live in the company's identity provider (single sign-on); the app must not keep
passwords of its own.

## What it must do

1. **Book parcels.** Pickup is the shop's address; drop-off is an address with a map position, a
   recipient name and phone, a size and an optional note. Each parcel gets a tracking code and a
   secret tracking link. A shop's store books through an API key, and a resent request must not
   book twice.
2. **Dispatch.** A board of unassigned parcels and a map of drivers. For a parcel, suggest the
   nearest drivers on shift. Assigning tells the driver at once. Reassign or unassign while it is
   not yet picked up.
3. **Drive.** A driver's day: stops in order, then picked up, delivered (with the name of who took
   it) or failed (with a reason). Positions stream from the phone every few seconds over a long
   connection that survives a bad network; the last position per driver is what the map shows,
   and a short trail is kept for the day.
4. **Tell people.** Status changes reach the shop's system as signed webhooks with retries, and
   the driver gets an in-app notification on each new assignment. Other parts of the system (the
   search index, the shop's webhooks, a future billing service) learn about changes through events
   that are not lost when the app restarts.
5. **Find.** Search parcels by tracking code, recipient, street or shop, forgiving typos.
6. **Manifest.** Each driver's parcels for a day as a printable PDF and a CSV, made in the
   background.
7. **Track.** The public tracking page: status timeline, the drop-off area, and the driver's
   position while out for delivery, never another parcel's details or the driver's position at any
   other time.

## Quality bar

- Position updates are cheap and keep flowing when the dispatch board is busy.
- A driver can only report their own position and change their own parcels; a shop sees only its
  own parcels; a tracking link shows one parcel.
- Times are UTC on the wire and in storage; the city's time zone decides "today" for manifests.
- Built as separate parts (parcels, fleet) that could become services later, without that cost now.
- Runs on one machine with compose and on Kubernetes; metrics and traces are on from day one.

## Left out on purpose

Route optimisation, pricing and invoices, proof-of-delivery photos and signatures, multi-city
tenancy, a native driver app (the driver page is a web page that a phone can open), and SMS to
recipients.
