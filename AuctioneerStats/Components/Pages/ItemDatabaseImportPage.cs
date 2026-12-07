using System.Text.Encodings.Web;
using AuctioneerStats.Services;
using Microsoft.AspNetCore.Antiforgery;

namespace AuctioneerStats.Components.Pages;

internal static class ItemDatabaseImportPage
{
    public static void Map(WebApplication app, string? importPath)
    {
        if (string.IsNullOrWhiteSpace(importPath))
        {
            return;
        }

        if (importPath.Length < 2 || !importPath.StartsWith('/') || importPath.StartsWith("//", StringComparison.Ordinal) ||
            importPath.Contains('?') || importPath.Contains('#'))
        {
            throw new InvalidOperationException("ItemDatabase:ImportPath must be a site-relative URL path.");
        }

        // A middleware branch keeps the configured path out of the endpoint catalog.
        app.MapWhen(context => string.Equals(context.Request.Path.Value, importPath, StringComparison.Ordinal),
            branch => branch.Run(HandleAsync));
    }

    private static async Task HandleAsync(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["X-Robots-Tag"] = "noindex";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";

        var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
        if (HttpMethods.IsGet(context.Request.Method))
        {
            await RenderAsync(context, "Download the latest WoW item catalog and update the database?",
                antiforgery.GetAndStoreTokens(context));
            return;
        }

        if (!HttpMethods.IsPost(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            context.Response.Headers.Allow = "GET, POST";
            await RenderAsync(context, "Open this page with GET to confirm an import.");
            return;
        }

        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await RenderAsync(context, "Reopen the confirmation page and try again.");
            return;
        }

        string message;
        try
        {
            var importer = context.RequestServices.GetRequiredService<ItemDatabaseImportService>();
            var result = await importer.ImportAsync(context.RequestAborted);
            message = result.Status switch
            {
                ItemDatabaseImportStatus.Imported when result.NumItems == 1 => "Imported 1 catalog item.",
                ItemDatabaseImportStatus.Imported => $"Imported {result.NumItems:N0} catalog items.",
                ItemDatabaseImportStatus.ValidatorUpdated => "Updated the download validator for the current catalog.",
                _ => "The item catalog is up to date."
            };
        }
        catch (InvalidDataException exception)
        {
            context.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            message = exception.Message;
        }
        catch (Exception exception) when (!context.RequestAborted.IsCancellationRequested)
        {
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger(nameof(ItemDatabaseImportPage));
            logger.LogError(exception, "The manual item catalog import failed.");
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            message = "The item catalog import failed. Check the application logs for details.";
        }

        await RenderAsync(context, message);
    }

    private static Task RenderAsync(HttpContext context, string message, AntiforgeryTokenSet? tokens = null)
    {
        var encoder = HtmlEncoder.Default;
        var form = tokens is null ? "" : $"""
            <form id="catalog-import-form" method="post">
                <input type="hidden" name="{encoder.Encode(tokens.FormFieldName)}" value="{encoder.Encode(tokens.RequestToken!)}">
                <button class="button-primary" type="submit">Import item catalog</button>
            </form>
            <div role="status">
                <div id="catalog-import-progress" class="card import-progress" hidden>
                    <p id="catalog-import-stage">Importing item catalog…</p>
                    <progress aria-labelledby="catalog-import-stage"></progress>
                </div>
            </div>
            <script src="{encoder.Encode(context.Request.PathBase + "/js/itemDatabaseImport.js")}" defer></script>
            """;
        context.Response.ContentType = "text/html; charset=utf-8";
        return context.Response.WriteAsync($"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
                <meta charset="utf-8">
                <meta name="viewport" content="width=device-width, initial-scale=1">
                <meta name="robots" content="noindex">
                <link rel="stylesheet" href="{encoder.Encode(context.Request.PathBase + "/css/app.css")}">
                <title>Import WoW item catalog</title>
            </head>
            <body>
                <main class="container">
                    <h1>Import WoW item catalog</h1>
                    <p>{encoder.Encode(message)}</p>
                    {form}
                </main>
            </body>
            </html>
            """, context.RequestAborted);
    }
}
