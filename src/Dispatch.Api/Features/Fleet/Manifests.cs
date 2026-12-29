using System.Globalization;

namespace Dispatch.Api.Features.Fleet;

/// <summary>
/// A driver's manifest: their parcels of one local day, as a printable PDF (through
/// <see cref="PdfReports"/>) or as CSV (through <see cref="Spreadsheets"/>, which defuses formula cells:
/// recipients' names and addresses come from shops' stores).
/// </summary>
internal static class Manifests
{
    public const int MaxRows = 500;

    private static readonly string[] _headers = ["Assigned", "Code", "Status", "Shop", "Pickup", "Recipient", "Phone", "Drop-off", "Size", "Note"];

    public static async Task<IResult> PdfAsync(Driver driver, Depot depot, DateOnly day, ParcelStore store, ParcelViews views, TimeProvider time, CancellationToken cancellationToken)
    {
        var rows = await RowsAsync(driver, depot, day, store, views, cancellationToken);
        var zone = DepotClock.ZoneOf(depot);
        var printed = TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone);
        var pdf = PdfReports.Table(
            $"Manifest: {driver.Name}, {day:yyyy-MM-dd}",
            $"{depot.Name} · {rows.Count} parcel(s) · {driver.Vehicle} · printed {printed:yyyy-MM-dd HH:mm} ({depot.TimeZone})",
            [new PdfColumn("Time", 1), new PdfColumn("Code", 2), new PdfColumn("Status", 2), new PdfColumn("Pick up at", 4), new PdfColumn("Deliver to", 5), new PdfColumn("Note", 3)],
            rows.Select(row => new[] { row[0], row[1], row[2], $"{row[3]}, {row[4]}", $"{row[5]} ({row[6]}), {row[7]}", row[9] }));
        return TypedResults.File(pdf, PdfReports.ContentType, $"manifest-{Slug(driver.Name)}-{day:yyyy-MM-dd}.pdf");
    }

    public static async Task CsvAsync(HttpContext http, Driver driver, Depot depot, DateOnly day, ParcelStore store, ParcelViews views, CancellationToken cancellationToken)
    {
        var rows = await RowsAsync(driver, depot, day, store, views, cancellationToken);
        http.Response.ContentType = $"{Spreadsheets.CsvContentType}; charset=utf-8";
        http.Response.Headers.ContentDisposition = $"attachment; filename=\"manifest-{Slug(driver.Name)}-{day:yyyy-MM-dd}.csv\"";
        await Spreadsheets.WriteCsvAsync(http.Response.Body, _headers, rows.ToAsyncEnumerable(), cancellationToken);
    }

    private static async Task<List<string?[]>> RowsAsync(Driver driver, Depot depot, DateOnly day, ParcelStore store, ParcelViews views, CancellationToken cancellationToken)
    {
        var (from, before) = DepotClock.DayRange(depot, day);
        var zone = DepotClock.ZoneOf(depot);
        var parcels = await store.ManifestAsync(driver.Id, from, before, MaxRows, cancellationToken);
        var rows = new List<string?[]>();
        foreach (var parcel in parcels)
        {
            var response = await views.ToResponseAsync(parcel, cancellationToken);
            var assigned = parcel.AssignedAt is { } at ? TimeZoneInfo.ConvertTime(at, zone).ToString("HH:mm", CultureInfo.InvariantCulture) : "";
            rows.Add([assigned, parcel.TrackingCode, parcel.Status.ToString(), response.ShopName, response.PickupAddress,
                parcel.RecipientName, parcel.RecipientPhone, parcel.DropoffAddress, parcel.Size.ToString(), parcel.Note]);
        }

        return rows;
    }

    private static string Slug(string name) =>
        new([.. name.ToLowerInvariant().Select(character => char.IsAsciiLetterOrDigit(character) ? character : '-')]);
}
