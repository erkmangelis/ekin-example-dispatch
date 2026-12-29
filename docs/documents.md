# Documents

A driver's manifest, the list of the day's parcels, printed or opened on a laptop:

| Endpoint | What it does |
| --- | --- |
| `GET /v1/driver/manifest.pdf?date=` | The driver's own parcels of a day as a printable PDF table |
| `GET /v1/dispatch/drivers/{id}/manifest.pdf?date=` | The same, for a dispatcher |
| `GET /v1/dispatch/drivers/{id}/manifest.csv?date=` | The same rows as CSV, for a spreadsheet |

The day is the depot's local day (`DepotClock`). The code is in `Features/Fleet/Manifests.cs`:
`PdfReports.Table` for the PDF and `Spreadsheets.WriteCsvAsync` for the CSV.

## Libraries

- [MiniExcel](https://github.com/mini-software/MiniExcel) (Apache-2.0) reads and writes `.xlsx` and
  reads CSV, without Office. CSV is written by `Spreadsheets.WriteCsvAsync`, a row at a time.
- [PdfPig](https://github.com/UglyToad/PdfPig) (Apache-2.0) builds the PDF. Text is set in
  Liberation Sans (SIL Open Font License, `Infrastructure/Documents/Fonts/OFL.txt`), embedded and
  subset in each PDF, so Turkish and other Latin, Greek and Cyrillic text prints the same everywhere.

Not used, for their licences: QuestPDF (paid above a revenue limit), PDFsharp 6.5 and later (AGPL),
ClosedXML (needs SixLabors.Fonts, paid above a revenue limit), EPPlus (paid). Check a library's
licence again before you upgrade it across a major version.

## Safe exports

A cell that starts with `=`, `+`, `-` or `@` is a formula to Excel and LibreOffice, which can run
commands or send data away when the file is opened (CSV injection). `Spreadsheets.Defused` prefixes
such cells with an apostrophe in both CSV and Excel exports. Keep every export going through it.

CSV is written in UTF-8 with a byte order mark, which Excel needs to show accented letters.
