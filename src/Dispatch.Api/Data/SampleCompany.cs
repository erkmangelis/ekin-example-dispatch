namespace Dispatch.Api.Data;

/// <summary>
/// A small courier company in Amsterdam: one depot, a dispatcher, six drivers, three shops and a
/// morning's parcels in every state. For local development and the demo. The names and addresses
/// are made up; the coordinates are on real streets so the map looks right.
/// </summary>
/// <remarks>
/// Sample data sets the times of the past itself (when a parcel was booked, picked up, delivered),
/// and fills the fleet's stop list directly, which in the running app only the parcel events do.
/// </remarks>
internal static class SampleCompany
{
    public sealed record Place(string Address, double Latitude, double Longitude);

    public sealed record SampleDriver(string Name, Vehicle Vehicle, string Phone, double Latitude, double Longitude);

    public static readonly Place DepotPlace = new("Contactweg 40, 1014 AN Amsterdam", 52.3866, 4.8566);

    public static readonly (string Name, Place Place)[] Shops =
    [
        ("Bloem & Zo", new Place("Haarlemmerstraat 52, Amsterdam", 52.3801, 4.8890)),
        ("Koffie Lab", new Place("Ferdinand Bolstraat 120, Amsterdam", 52.3530, 4.8914)),
        ("Pagina Books", new Place("Spui 12, Amsterdam", 52.3687, 4.8902)),
    ];

    public static readonly SampleDriver[] Drivers =
    [
        new("Sam Jansen", Vehicle.Bike, "+31 6 1234 0001", 52.3712, 4.8842),
        new("Noor Bakker", Vehicle.Bike, "+31 6 1234 0002", 52.3598, 4.8853),
        new("Lucas de Vries", Vehicle.Car, "+31 6 1234 0003", 52.3655, 4.9180),
        new("Emma Visser", Vehicle.Van, "+31 6 1234 0004", 52.3802, 4.8702),
        new("Daan Smit", Vehicle.Bike, "+31 6 1234 0005", 52.3560, 4.9020),
        new("Sofia Mulder", Vehicle.Car, "+31 6 1234 0006", 52.3747, 4.8990),
    ];

    public const string DispatcherName = "Dana Peters";

    public static readonly (string Name, Place Place)[] Recipients =
    [
        ("Anna de Boer", new Place("Prinsengracht 263, Amsterdam", 52.3752, 4.8840)),
        ("Bram Hendriks", new Place("Vondelstraat 72, Amsterdam", 52.3618, 4.8725)),
        ("Chloé Martin", new Place("Javastraat 98, Amsterdam", 52.3633, 4.9400)),
        ("David Kok", new Place("Czaar Peterstraat 140, Amsterdam", 52.3672, 4.9300)),
        ("Eva Willems", new Place("Overtoom 301, Amsterdam", 52.3593, 4.8665)),
        ("Finn van Dijk", new Place("Bilderdijkstraat 165, Amsterdam", 52.3683, 4.8682)),
        ("Giulia Rossi", new Place("Ceintuurbaan 282, Amsterdam", 52.3534, 4.8987)),
        ("Hugo Vermeer", new Place("Kinkerstraat 211, Amsterdam", 52.3664, 4.8662)),
        ("Iris Meijer", new Place("Van Woustraat 89, Amsterdam", 52.3533, 4.9037)),
        ("Jasper Bos", new Place("Rozengracht 133, Amsterdam", 52.3739, 4.8768)),
        ("Kim Huisman", new Place("Linnaeusstraat 55, Amsterdam", 52.3596, 4.9265)),
        ("Lotte Brouwer", new Place("Albert Cuypstraat 180, Amsterdam", 52.3557, 4.8946)),
        ("Mila Dekker", new Place("De Clercqstraat 60, Amsterdam", 52.3713, 4.8630)),
        ("Nina Schouten", new Place("Plantage Middenlaan 20, Amsterdam", 52.3660, 4.9105)),
        ("Omar Haddad", new Place("Westerstraat 187, Amsterdam", 52.3780, 4.8809)),
        ("Pim Kramer", new Place("Utrechtsestraat 54, Amsterdam", 52.3628, 4.8985)),
        ("Quinn Peeters", new Place("Eerste Helmersstraat 100, Amsterdam", 52.3626, 4.8752)),
        ("Rosa Vos", new Place("Wibautstraat 150, Amsterdam", 52.3554, 4.9159)),
        ("Stijn Koster", new Place("Lindengracht 90, Amsterdam", 52.3803, 4.8830)),
        ("Tess Prins", new Place("Frederik Hendrikstraat 66, Amsterdam", 52.3749, 4.8710)),
        ("Umar Farooq", new Place("Nassaukade 120, Amsterdam", 52.3740, 4.8752)),
        ("Vera Lammers", new Place("Sarphatipark 30, Amsterdam", 52.3545, 4.8960)),
    ];

    /// <summary>The accounts of keycloak/realm.json, for local development.</summary>
    public static string DevelopmentEmails(string role, int index) => (role, index) switch
    {
        ("dispatcher", _) => "dispatcher@example.com",
        ("driver", 0) => "driver@example.com",
        ("shop", 0) => "shop@example.com",
        _ => $"{role}{index + 1}@example.com",
    };

    private static readonly string?[] _notes = [null, "Ring twice", null, "Fragile", null, "Leave with neighbour at no. 5", null, null, "Gate code 4411"];

    /// <summary>
    /// Adds the whole company under <paramref name="depotId"/>, with emails from <paramref name="emails"/>
    /// (role and index to address), and saves. The first driver starts with no stops of their own
    /// beyond two, so a visitor playing them has a short, clear day.
    /// </summary>
    public static async Task AddAsync(AppDbContext db, Guid depotId, Func<string, int, string> emails, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var random = new Random(depotId.GetHashCode());
        db.Depots.Add(new Depot
        {
            Id = depotId,
            Name = "Amsterdam West",
            Address = DepotPlace.Address,
            Location = FleetStore.PointAt(DepotPlace.Latitude, DepotPlace.Longitude),
            TimeZone = "Europe/Amsterdam",
        });
        db.Dispatchers.Add(new Dispatcher { Id = Guid.CreateVersion7(now), DepotId = depotId, Name = DispatcherName, Email = emails("dispatcher", 0) });

        var drivers = new List<Driver>();
        for (var index = 0; index < Drivers.Length; index++)
        {
            var sample = Drivers[index];
            var driver = new Driver
            {
                Id = Guid.CreateVersion7(now),
                DepotId = depotId,
                Name = sample.Name,
                Email = emails("driver", index),
                Phone = sample.Phone,
                Vehicle = sample.Vehicle,
                // The visitor's own driver starts off shift: starting the shift is the first thing to try.
                OnShift = index != 0,
                ShiftStartedAt = index != 0 ? now.AddHours(-3) : null,
                LastPosition = index != 0 ? FleetStore.PointAt(sample.Latitude, sample.Longitude) : null,
                LastSeenAt = index != 0 ? now : null,
            };
            drivers.Add(driver);
            db.Drivers.Add(driver);
        }

        var shops = new List<Shop>();
        for (var index = 0; index < Shops.Length; index++)
        {
            var (name, place) = Shops[index];
            var shop = new Shop
            {
                Id = Guid.CreateVersion7(now),
                DepotId = depotId,
                Name = name,
                Address = place.Address,
                Location = FleetStore.PointAt(place.Latitude, place.Longitude),
                Email = emails("shop", index),
            };
            shops.Add(shop);
            db.Shops.Add(shop);
        }

        // Status of each sample parcel, in order: some waiting, some with drivers, some done.
        ParcelStatus[] plan =
        [
            ParcelStatus.Booked, ParcelStatus.Booked, ParcelStatus.Booked, ParcelStatus.Booked, ParcelStatus.Booked, ParcelStatus.Booked, ParcelStatus.Booked,
            ParcelStatus.Assigned, ParcelStatus.Assigned, ParcelStatus.Assigned, ParcelStatus.Assigned, ParcelStatus.Assigned,
            ParcelStatus.PickedUp, ParcelStatus.PickedUp, ParcelStatus.PickedUp, ParcelStatus.PickedUp,
            ParcelStatus.Delivered, ParcelStatus.Delivered, ParcelStatus.Delivered, ParcelStatus.Delivered, ParcelStatus.Delivered,
            ParcelStatus.Failed,
        ];
        for (var index = 0; index < plan.Length; index++)
        {
            var status = plan[index];
            var (recipient, place) = Recipients[index % Recipients.Length];
            var shop = shops[index % shops.Count];
            // The first driver gets one assigned and one picked-up parcel; the rest go round the others.
            var driver = status == ParcelStatus.Booked ? null
                : index is 7 or 12 ? drivers[0]
                : drivers[1 + (index % (drivers.Count - 1))];
            var booked = now.AddMinutes(-(240 - (index * 9)));
            var parcel = new Parcel
            {
                Id = Guid.CreateVersion7(booked),
                DepotId = depotId,
                ShopId = shop.Id,
                TrackingCode = TrackingCodes.NewCode(),
                RecipientName = recipient,
                RecipientPhone = $"+31 6 {random.Next(1000, 9999)} {random.Next(1000, 9999)}",
                DropoffAddress = place.Address,
                DropoffLocation = FleetStore.PointAt(place.Latitude, place.Longitude),
                Size = (ParcelSize)(index % 3),
                Note = _notes[index % _notes.Length],
                Reference = $"ORD-{1040 + index}",
                Status = status,
                DriverId = driver?.Id,
                CreatedAt = booked,
            };
            db.Parcels.Add(parcel);
            db.ParcelEvents.Add(new ParcelEvent { ParcelId = parcel.Id, Status = ParcelStatus.Booked, At = booked });
            if (driver is null)
            {
                continue;
            }

            parcel.AssignedAt = booked.AddMinutes(12);
            db.ParcelEvents.Add(new ParcelEvent { ParcelId = parcel.Id, Status = ParcelStatus.Assigned, At = parcel.AssignedAt.Value });
            if (status is ParcelStatus.PickedUp or ParcelStatus.Delivered or ParcelStatus.Failed)
            {
                parcel.PickedUpAt = parcel.AssignedAt.Value.AddMinutes(15);
                db.ParcelEvents.Add(new ParcelEvent { ParcelId = parcel.Id, Status = ParcelStatus.PickedUp, At = parcel.PickedUpAt.Value });
            }

            if (status == ParcelStatus.Delivered)
            {
                parcel.ClosedAt = parcel.PickedUpAt!.Value.AddMinutes(20);
                parcel.ReceivedBy = recipient.Split(' ')[0];
                db.ParcelEvents.Add(new ParcelEvent { ParcelId = parcel.Id, Status = status, At = parcel.ClosedAt.Value, Detail = $"Received by {parcel.ReceivedBy}" });
            }
            else if (status == ParcelStatus.Failed)
            {
                parcel.ClosedAt = parcel.PickedUpAt!.Value.AddMinutes(20);
                parcel.FailureReason = "Nobody home, no safe place";
                db.ParcelEvents.Add(new ParcelEvent { ParcelId = parcel.Id, Status = status, At = parcel.ClosedAt.Value, Detail = parcel.FailureReason });
            }
            else
            {
                db.DriverStops.Add(new DriverStop { DriverId = driver.Id, ParcelId = parcel.Id, AssignedAt = parcel.AssignedAt.Value });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
