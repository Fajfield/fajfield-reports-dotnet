using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Fajfield.Reports;

// Usage: dotnet run --project tests/Fajfield.Reports.Tests -- <path to fajfield-reports-server checkout>
var serverDir = Path.GetFullPath(args.Length > 0 ? args[0] : "../fajfield-reports-server");
var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
var psi = new ProcessStartInfo("node", "bin/fajfield-reports.js serve") { WorkingDirectory = serverDir, RedirectStandardOutput = true };
psi.Environment["PORT"] = port.ToString(); psi.Environment["TEMPLATES_DIR"] = Path.Combine(serverDir, "templates"); psi.Environment["API_KEYS"] = "k1";
using var server = Process.Start(psi)!;
var failed = 0;
void Check(string name, bool ok) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}"); if (!ok) failed++; }
try
{
    using var client = new ReportClient($"http://localhost:{port}", "k1");
    for (var i = 0; i < 50 && !await client.IsHealthyAsync(); i++) await Task.Delay(100);

    // Typical ERP objects: PascalCase classes, decimals and dates.
    var r = await client.RenderResultAsync("invoice", new
    {
        Company = new { Name = "Harbour Foods Co.", Address = "Kochi", Email = "billing@example.com", TaxId = "TRN 1", Web = "example.com" },
        Customer = new Dictionary<string, object> { ["name"] = "Fresh Mart", ["address"] = "Dubai" },
        Invoice = new { No = "INV-1", Date = new DateTime(2026, 11, 30), Due = new DateTime(2026, 12, 14), Terms = "14 days" },
        Items = new[] { new Line { Name = "Rice \"5 kg\"", Qty = 4, Rate = 18.50m, TaxRate = 0.05m } },
    });
    Check("renders a stored template from C# objects", Encoding.ASCII.GetString(r.Pdf, 0, 5) == "%PDF-" && r.Pages == 1);
    Check("no warnings when all data is passed", r.Warnings.Count == 0);

    var w = await client.RenderResultAsync("invoice", new { items = new object[0] });
    Check("warnings come back", w.Warnings.Any(x => x.Contains("No data for \"company\"")));

    var file = Path.Combine(serverDir, "templates", "sales.fjt");
    var s = await client.RenderResultAsync(file, null, new RenderOptions { FillMissingWithSample = true });
    Check("renders a .fjt file with sample data", s.Pages == 2);

    var raw = await client.RenderResultAsync("invoice", "{\"items\":[]}");
    Check("accepts JSON text as data", raw.Pdf.Length > 1000);

    Check("lists templates", string.Join(",", await client.TemplatesAsync()) == "invoice,sales");

    try { await client.RenderAsync("nope"); Check("unknown template is an error", false); }
    catch (ReportException e) { Check("unknown template is an error", e.Status == 404 && e.Message.Contains("No template named")); }

    try { using var bad = new ReportClient($"http://localhost:{port}", "wrong"); await bad.RenderAsync("invoice"); Check("wrong key is refused", false); }
    catch (ReportException e) { Check("wrong key is refused", e.Status == 401); }

    try { using var off = new ReportClient("http://localhost:1"); await off.RenderAsync("invoice"); Check("unreachable server is status 0", false); }
    catch (ReportException e) { Check("unreachable server is status 0", e.Status == 0); }
}
finally { server.Kill(); }
Console.WriteLine(failed == 0 ? "All passed." : $"{failed} failed.");
return failed == 0 ? 0 : 1;

class Line { public string Name { get; set; } = ""; public int Qty { get; set; } public decimal Rate { get; set; } public decimal TaxRate { get; set; } }
