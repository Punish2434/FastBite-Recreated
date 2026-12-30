using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace FastBite.Services;

// Only the original shared catalogue artwork. Owner uploads have a separate lifecycle.
public static class CatalogueBlob
{
    public static void UseCatalogueBlob(this WebApplication app)
    {
        var account = app.Configuration["Catalogue:StorageAccount"];
        if (string.IsNullOrEmpty(account)) return;
        if (!System.Text.RegularExpressions.Regex.IsMatch(account, @"\A[a-z0-9]{3,24}\z"))
            throw new InvalidOperationException("Invalid catalogue storage account name.");

        var options = new BlobClientOptions();
        options.Retry.MaxRetries = 0;
        var blob = new BlobClient(new Uri($"https://{account}.blob.core.windows.net/catalogue/food.svg"),
            new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned), options);
        app.UseCatalogueReader(blob, new DateTimeOffset(2027, 10, 20, 0, 0, 0, TimeSpan.Zero));
    }

    public static void UseCatalogueReader(this WebApplication app, BlobClient blob, DateTimeOffset stop)
    {
        var original = File.ReadAllBytes(Path.Combine(app.Environment.WebRootPath, "images", "food.svg"));
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Catalogue");
        var gate = new SemaphoreSlim(1, 1);
        byte[]? cached = null;
        var retryAt = DateTimeOffset.MinValue;

        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path != "/images/food.svg" ||
                !(HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method)) ||
                DateTimeOffset.UtcNow >= stop)
            {
                await next();
                return;
            }

            await gate.WaitAsync(ctx.RequestAborted);
            byte[]? image;
            try
            {
                if (DateTimeOffset.UtcNow >= retryAt)
                {
                    cached = null;
                    retryAt = DateTimeOffset.UtcNow.AddHours(1);
                    try
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                        var result = await blob.DownloadContentAsync(new BlobDownloadOptions
                        {
                            Range = new HttpRange(0, original.Length + 1)
                        }, timeout.Token);
                        var bytes = result.Value.Content.ToArray();
                        // Never serve arbitrary SVG markup under the application origin.
                        if (bytes.AsSpan().SequenceEqual(original))
                        {
                            cached = bytes;
                            retryAt = DateTimeOffset.UtcNow.AddDays(1);
                        }
                        else log.LogWarning("Catalogue artwork mismatch. Using packaged image.");
                    }
                    catch (Exception ex) when (ex is RequestFailedException or AuthenticationFailedException
                        or OperationCanceledException or IOException or HttpRequestException)
                    {
                        log.LogWarning("Catalogue fallback after {Kind}", ex.GetType().Name);
                    }
                }
                image = cached;
            }
            finally { gate.Release(); }

            if (image == null)
            {
                ctx.Response.Headers["X-FastBite-Image"] = "packaged";
                await next();
                return;
            }
            ctx.Response.ContentType = "image/svg+xml";
            ctx.Response.ContentLength = image.Length;
            ctx.Response.Headers.CacheControl = "public,max-age=3600";
            ctx.Response.Headers["X-FastBite-Image"] = "azure-blob";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            if (HttpMethods.IsGet(ctx.Request.Method))
                await ctx.Response.Body.WriteAsync(image, ctx.RequestAborted);
        });
    }
}
