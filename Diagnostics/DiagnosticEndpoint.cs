using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace TradingWorkspace.Diagnostics;

internal sealed record DiagnosticEvent(string? Event, string? Stage, string? Code, int? Messages, int? Frames, int? ReadableFrames, bool? ActiveThread, int? Images, bool? Incomplete);

internal sealed class DiagnosticEndpoint(string key)
{
    private static readonly HashSet<string> Events = ["probe_tab", "probe_screenshot", "scan_complete", "export_started", "visual_capture_complete", "capture_complete", "notes_saved", "export_failed", "request_failed"];
    private static readonly HashSet<string> Stages = ["scan", "visual", "archive", "extract", "pair", "batches", "send", "capture", "notes", "html", "md", "pdf", "page", "messages", "highlight"];
    private static readonly HashSet<string> Codes = ["ok", "no_response", "no_batch", "no_selection", "visual_permission", "visual_tab_changed", "visual_no_image", "reader_failed", "reader_no_response", "reader_unreachable", "archive_wrong_tab", "archive_read_failed", "archive_capture_failed", "archive_size", "bridge_unreachable", "wrong_tab", "http_401", "http_404", "http_413", "http_500"];
    private readonly ConcurrentQueue<(DateTimeOffset Received, DiagnosticEvent Event)> events = new();
    private readonly HttpClient notes = new() { BaseAddress = new Uri("http://127.0.0.1:43871"), Timeout = TimeSpan.FromSeconds(2) };

    public event Action? Updated;
    public string Report(string notesStatus) => JsonSerializer.Serialize(new
    {
        app = "Trading Workspace Diagnostics",
        version = "0.1.0",
        notesStatus,
        events = events.Select(item => new { received = item.Received, details = item.Event }).ToArray()
    }, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });

    public WebApplication Create()
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server =>
        {
            server.Listen(IPAddress.Loopback, 43872);
            server.Limits.MaxRequestBodySize = 4096;
        });
        var app = builder.Build();
        var expected = Encoding.UTF8.GetBytes("Bearer " + key);
        app.Use(async (context, next) =>
        {
            if (context.Request.Host.Host != "127.0.0.1" ||
                !CryptographicOperations.FixedTimeEquals(expected, Encoding.UTF8.GetBytes(context.Request.Headers.Authorization.ToString())))
            {
                context.Response.StatusCode = 401;
                return;
            }
            context.Response.Headers.CacheControl = "no-store";
            await next(context);
        });
        app.MapGet("/health", async () => Results.Ok(new { notes = await CheckNotes(), protocol = 1 }));
        app.MapPost("/events", (DiagnosticEvent item) =>
        {
            if (item.Event is null || !Events.Contains(item.Event)) return Results.BadRequest();
            var clean = item with
            {
                Stage = item.Stage is not null && Stages.Contains(item.Stage) ? item.Stage : null,
                Code = item.Code is null ? null : Codes.Contains(item.Code) ? item.Code : "unclassified",
                Messages = Count(item.Messages), Frames = Count(item.Frames),
                ReadableFrames = Count(item.ReadableFrames), Images = Count(item.Images)
            };
            events.Enqueue((DateTimeOffset.UtcNow, clean));
            while (events.Count > 100) events.TryDequeue(out _);
            Updated?.Invoke();
            return Results.NoContent();
        });
        return app;
    }

    private static int? Count(int? value) => value is >= 0 and <= 100000 ? value : null;

    public async Task<string> CheckNotes()
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TradingWorkspace", "settings.json");
            using var request = new HttpRequestMessage(HttpMethod.Get, "/batches");
            if (File.Exists(path))
            {
                using var settings = JsonDocument.Parse(await File.ReadAllTextAsync(path));
                var property = settings.RootElement.EnumerateObject().FirstOrDefault(item => item.Name.Equals("pairingKey", StringComparison.OrdinalIgnoreCase));
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    var notesKey = property.Value.GetString();
                    if (notesKey?.Length == 64 && notesKey.All(Uri.IsHexDigit))
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", notesKey);
                }
            }
            using var response = await notes.SendAsync(request);
            return response.IsSuccessStatusCode ? "ready" :
                response.StatusCode == HttpStatusCode.Unauthorized ? "auth_failed" : "http_" + (int)response.StatusCode;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException) { return "unreachable"; }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException) { return "settings_unavailable"; }
    }
}
