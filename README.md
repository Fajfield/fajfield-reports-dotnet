# Fajfield.Reports for .NET

Render invoices, statements and multi-page reports to **PDF from .NET**: ASP.NET Core, ASP.NET MVC on .NET Framework, WinForms, WPF, worker services. Design the template in the free [Fajfield report designer](https://fajfield.com/designer/report/), export it as `.fjt`, and render it with your data.

An **RDLC / Crystal Reports alternative** that runs anywhere: no ReportViewer, no Windows-only runtime, no license fee. Tables continue across pages with the header repeated, groups get subtotals, text boxes grow, and "Page 2 of 5" is always right.

The package talks to a **[Fajfield report server](https://github.com/Fajfield/fajfield-reports-server)** you run yourself (Docker or Node), so your data stays on your network. It works on **.NET Framework 4.6.1+ and .NET 6/8+**, with **no dependencies**.

## Install

```sh
dotnet add package Fajfield.Reports
```

Start a report server once, on any machine your app can reach:

```sh
docker run -p 8080:8080 -e API_KEYS=change-me -v ./templates:/templates fajfield/reports-server
```

## Render a report

```csharp
using Fajfield.Reports;

var reports = new ReportClient("http://localhost:8080", "change-me");

byte[] pdf = await reports.RenderAsync("invoice", new
{
    Company  = new { Name = "Harbour Foods Co." },
    Customer = new { Name = order.Customer.Name, Address = order.Customer.Address },
    Invoice  = new { No = order.Number, Date = order.Date },
    Items    = order.Lines.Select(l => new { l.Name, l.Qty, Rate = l.Price, TaxRate = 0.05m }),
});
```

- **Template:** the name of a template stored on the server (`"invoice"`), a path to a `.fjt` file, or the template's JSON.
- **Data:** one property per dataset: lists for rows, objects for single records. Anonymous objects, classes, records and dictionaries all work. Property names become camelCase (`InvoiceNo` → `invoiceNo`) to match the designer; set `reports.Naming = PropertyNaming.AsIs` to keep them as declared. Already have JSON? Pass the string, or wrap it in `new RawJson(json)`.
- `decimal`, `DateTime` (dates without a time are sent as `yyyy-MM-dd`), `DateOnly`, `Guid` and enums are converted for you.

### ASP.NET Core

```csharp
builder.Services.AddSingleton(new ReportClient(builder.Configuration["Reports:Url"], builder.Configuration["Reports:Key"]));

app.MapGet("/invoices/{id}.pdf", async (int id, ReportClient reports, Db db) =>
    Results.File(await reports.RenderAsync("invoice", await db.InvoiceData(id)), "application/pdf"));
```

### ASP.NET MVC (.NET Framework)

```csharp
public async Task<ActionResult> Invoice(int id)
{
    var pdf = await Reports.RenderAsync("invoice", InvoiceData(id));
    return File(pdf, "application/pdf", $"INV-{id}.pdf");
}
```

Create one `ReportClient` and reuse it; it is safe to share between threads. You can also pass your own `HttpClient` (for example from `IHttpClientFactory`).

## Warnings and errors

```csharp
var r = await reports.RenderResultAsync("invoice", data);
// r.Pdf, r.Pages, r.Warnings  e.g. "No data for \"customer\". Pass it as data: { customer: { ... } }."
```

Problems the report can live with (missing data, bad barcode data) come back in `Warnings`; the PDF is still made. Real errors throw `ReportException` with a plain message and `Status`: 400 bad request or template, 401 wrong API key, 404 unknown template, 413 too large, 504 too slow, 0 server not reachable.

## Settings

`new ReportClient()` with no arguments reads `FAJFIELD_REPORTS_URL` (default `http://localhost:8080`) and `FAJFIELD_REPORTS_KEY` from the environment.

## Also from Fajfield

[Report designer](https://fajfield.com/designer/report/) · [Report server](https://github.com/Fajfield/fajfield-reports-server) · [JavaScript](https://www.npmjs.com/package/@fajfield/reports) · [Python](https://pypi.org/project/fajfield-reports/) · [Flutter](https://pub.dev/packages/fajfield_reports_flutter)

MIT license. Made by [Fajfield](https://fajfield.com): research and development for ERP, warehouse, POS and business data.
