using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Fajfield.Reports
{
    /// <summary>What came out of rendering a report.</summary>
    public sealed class RenderResult
    {
        internal RenderResult(byte[] pdf, int pages, IReadOnlyList<string> warnings, int ms) { Pdf = pdf; Pages = pages; Warnings = warnings; Milliseconds = ms; }
        /// <summary>The PDF file.</summary>
        public byte[] Pdf { get; }
        public int Pages { get; }
        /// <summary>Problems the report could live with: missing datasets, bad barcode data, unreadable pictures. The PDF is still made.</summary>
        public IReadOnlyList<string> Warnings { get; }
        public int Milliseconds { get; }
        public void Save(string path) => File.WriteAllBytes(path, Pdf);
    }

    /// <summary>The report could not be rendered. <see cref="Exception.Message"/> says what to fix.</summary>
    public sealed class ReportException : Exception
    {
        public ReportException(int status, string message, Exception inner = null) : base(message, inner) { Status = status; }
        /// <summary>HTTP status from the server: 400 bad request or template, 401 wrong API key, 404 unknown template, 413 too large, 504 timeout; 0 if the server could not be reached.</summary>
        public int Status { get; }
    }

    /// <summary>Options for one render.</summary>
    public sealed class RenderOptions
    {
        /// <summary>Fill datasets you did not pass with the sample data saved in the template.</summary>
        public bool FillMissingWithSample { get; set; }
    }

    /// <summary>
    /// Talks to a Fajfield report server (run it with Docker or <c>npx @fajfield/reports-server serve</c>).
    /// <code>
    /// var reports = new ReportClient("http://localhost:8080", "change-me");
    /// byte[] pdf = await reports.RenderAsync("invoice", new { invoice = new { no = "INV-0452" }, items = lines });
    /// </code>
    /// Create one and reuse it (it is safe to share between threads), or register it as a singleton.
    /// </summary>
    public sealed class ReportClient : IDisposable
    {
        readonly HttpClient _http;
        readonly bool _ownsHttp;

        /// <param name="baseUrl">The server, e.g. http://localhost:8080. Defaults to the FAJFIELD_REPORTS_URL environment variable.</param>
        /// <param name="apiKey">One of the server's API_KEYS. Defaults to FAJFIELD_REPORTS_KEY.</param>
        /// <param name="httpClient">Your own HttpClient (e.g. from IHttpClientFactory). Its BaseAddress is used if baseUrl is null.</param>
        public ReportClient(string baseUrl = null, string apiKey = null, HttpClient httpClient = null)
        {
            _ownsHttp = httpClient == null;
            _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            var url = baseUrl ?? _http.BaseAddress?.ToString() ?? Environment.GetEnvironmentVariable("FAJFIELD_REPORTS_URL") ?? "http://localhost:8080";
            BaseUrl = url.TrimEnd('/');
            ApiKey = apiKey ?? Environment.GetEnvironmentVariable("FAJFIELD_REPORTS_KEY");
        }

        public string BaseUrl { get; }
        public string ApiKey { get; }

        /// <summary>How property names of your objects are written (camelCase by default, like ASP.NET).</summary>
        public PropertyNaming Naming { get; set; } = PropertyNaming.CamelCase;

        /// <summary>Renders a report and returns the PDF.</summary>
        /// <param name="template">The name of a template stored on the server ("invoice"), a path to a .fjt file, or the template's JSON text.</param>
        /// <param name="data">One property or key per dataset: lists for rows, objects for single records. Anonymous objects, classes, records, dictionaries, JSON text and <see cref="RawJson"/> all work.</param>
        public async Task<byte[]> RenderAsync(string template, object data = null, RenderOptions options = null, CancellationToken cancellationToken = default)
            => (await RenderResultAsync(template, data, options, cancellationToken).ConfigureAwait(false)).Pdf;

        /// <summary>Like <see cref="RenderAsync"/>, and also returns the page count and warnings.</summary>
        public async Task<RenderResult> RenderResultAsync(string template, object data = null, RenderOptions options = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(template)) throw new ArgumentException("Give a template: the name of one on the server, a .fjt file path, or its JSON.", nameof(template));
            var body = new StringBuilder("{\"template\":");
            var t = template.TrimStart();
            if (t.StartsWith("{", StringComparison.Ordinal)) body.Append(template);
            else if (template.EndsWith(".fjt", StringComparison.OrdinalIgnoreCase) && File.Exists(template)) body.Append(File.ReadAllText(template, Encoding.UTF8));
            else Json.WriteString(body, template);
            if (data != null) body.Append(",\"data\":").Append(data is string s ? s : Json.Write(data, Naming));
            if (options?.FillMissingWithSample == true) body.Append(",\"fillMissingWithSample\":true");
            body.Append('}');

            using (var req = Request(HttpMethod.Post, "/render"))
            {
                req.Content = new StringContent(body.ToString(), Encoding.UTF8, "application/json");
                using (var res = await Send(req, cancellationToken).ConfigureAwait(false))
                {
                    var pdf = await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    var warnings = new List<string>();
                    var wh = Header(res, "X-Fajfield-Warnings");
                    if (!string.IsNullOrEmpty(wh) && Json.Read(Uri.UnescapeDataString(wh)) is List<object> list) warnings.AddRange(list.Select(x => Convert.ToString(x)));
                    int.TryParse(Header(res, "X-Fajfield-Pages"), out var pages);
                    int.TryParse(Header(res, "X-Fajfield-Ms"), out var ms);
                    return new RenderResult(pdf, pages, warnings, ms);
                }
            }
        }

        /// <summary>Renders a report and saves the PDF to <paramref name="path"/>.</summary>
        public async Task<RenderResult> RenderToFileAsync(string template, object data, string path, RenderOptions options = null, CancellationToken cancellationToken = default)
        {
            var r = await RenderResultAsync(template, data, options, cancellationToken).ConfigureAwait(false);
            r.Save(path);
            return r;
        }

        /// <summary>Names of the templates stored on the server.</summary>
        public async Task<IReadOnlyList<string>> TemplatesAsync(CancellationToken cancellationToken = default)
        {
            using (var req = Request(HttpMethod.Get, "/templates"))
            using (var res = await Send(req, cancellationToken).ConfigureAwait(false))
            {
                var j = Json.Read(await res.Content.ReadAsStringAsync().ConfigureAwait(false)) as Dictionary<string, object>;
                return j != null && j.TryGetValue("templates", out var v) && v is List<object> l ? l.Select(x => Convert.ToString(x)).ToList() : new List<string>();
            }
        }

        /// <summary>True when the server answers.</summary>
        public async Task<bool> IsHealthyAsync(CancellationToken cancellationToken = default)
        {
            try { using (var req = Request(HttpMethod.Get, "/health")) using (await Send(req, cancellationToken).ConfigureAwait(false)) return true; }
            catch (ReportException) { return false; }
        }

        HttpRequestMessage Request(HttpMethod method, string path)
        {
            var req = new HttpRequestMessage(method, BaseUrl + path);
            if (!string.IsNullOrEmpty(ApiKey)) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + ApiKey);
            return req;
        }

        static string Header(HttpResponseMessage res, string name) => res.Headers.TryGetValues(name, out var v) ? v.FirstOrDefault() : null;

        async Task<HttpResponseMessage> Send(HttpRequestMessage req, CancellationToken ct)
        {
            HttpResponseMessage res;
            try { res = await _http.SendAsync(req, ct).ConfigureAwait(false); }
            catch (HttpRequestException e) { throw new ReportException(0, $"Could not reach the report server at {BaseUrl}: {e.Message} Is it running?", e); }
            catch (TaskCanceledException e) when (!ct.IsCancellationRequested) { throw new ReportException(0, $"The report server at {BaseUrl} did not answer in time.", e); }
            if (res.IsSuccessStatusCode) return res;
            string msg;
            try { msg = (Json.Read(await res.Content.ReadAsStringAsync().ConfigureAwait(false)) as Dictionary<string, object>)?["error"] as string; } catch { msg = null; }
            var status = (int)res.StatusCode;
            res.Dispose();
            throw new ReportException(status, msg ?? $"The report server answered {status}.");
        }

        public void Dispose() { if (_ownsHttp) _http.Dispose(); }
    }
}
