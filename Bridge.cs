using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace TradingWorkspace;

internal sealed record ImportRequest(Guid Id, string BatchId, string Title, string Rich, string Source);
internal sealed record BatchRequest(string Name);

internal static class Bridge
{
    public static WebApplication Create(Store store, string key, Action changed)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server =>
        {
            server.Listen(System.Net.IPAddress.Loopback, 43871);
            server.Limits.MaxRequestBodySize = 25_000_000;
        });
        var app = builder.Build();
        var expected = Encoding.UTF8.GetBytes("Bearer " + key);
        app.Use(async (context, next) =>
        {
            var supplied = Encoding.UTF8.GetBytes(context.Request.Headers.Authorization.ToString());
            if (context.Request.Host.Host != "127.0.0.1" || !CryptographicOperations.FixedTimeEquals(expected, supplied))
            {
                context.Response.StatusCode = 401;
                return;
            }
            await next(context);
        });
        app.MapGet("/health", () => Results.Ok(new
        {
            ok = true,
            app = "TradingWorkspace",
            version = "0.3.0",
            batches = store.Batches().Count,
            notes = store.Notes().Count
        }));
        app.MapGet("/batches", () => store.Batches());
        app.MapPost("/batches", (BatchRequest request) =>
        {
            try
            {
                var batch = store.CreateBatch(request.Name ?? "");
                changed();
                return Results.Ok(batch);
            }
            catch (ArgumentException error) { return Results.BadRequest(error.Message); }
        });
        app.MapPost("/notes", (ImportRequest request) =>
        {
            if (request.Id == Guid.Empty || string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 200 ||
                string.IsNullOrWhiteSpace(request.Rich) || !Uri.TryCreate(request.Source, UriKind.Absolute, out var url) ||
                url.Scheme != "https" || url.Host is not ("chatgpt.com" or "chat.openai.com"))
                return Results.BadRequest("Invalid note.");
            if (!store.Batches().Any(batch => batch.Id == request.BatchId)) return Results.NotFound("Batch unavailable.");
            var now = DateTimeOffset.UtcNow.ToString("O");
            store.Save(new(request.Id.ToString(), request.BatchId, request.Title.Trim(), "", request.Rich, url.AbsoluteUri, now, now), import: true);
            changed();
            return Results.Ok(new { request.Id, request.BatchId, title = request.Title.Trim() });
        });
        return app;
    }
}
