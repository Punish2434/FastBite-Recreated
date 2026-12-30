using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using FastBite.Services;

var root = Path.GetFullPath("../../../../../FastBite/wwwroot", AppContext.BaseDirectory);
var original = File.ReadAllBytes(Path.Combine(root,"images","food.svg"));
foreach (var mode in new[] { "ok", "forbidden", "mismatch", "expired" })
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { WebRootPath = root });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    await using var app = builder.Build();
    var stub = new StubBlob(mode,original);
    app.UseCatalogueReader(stub,mode == "expired" ? DateTimeOffset.MinValue : DateTimeOffset.MaxValue);
    app.UseStaticFiles();
    await app.StartAsync();
    using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
    await Task.WhenAll(Enumerable.Range(0,10).Select(async i =>
    {
        using var r = await http.GetAsync("/images/food.svg?v="+i);
        var expected = mode switch { "ok" => "azure-blob", "expired" => null, _ => "packaged" };
        if (!r.IsSuccessStatusCode || (r.Headers.TryGetValues("X-FastBite-Image", out var values) ? values.Single() : null) != expected ||
            !(await r.Content.ReadAsByteArrayAsync()).SequenceEqual(original))
            throw new Exception(mode);
    }));
    if (stub.Calls != (mode == "expired" ? 0 : 1)) throw new Exception("Unexpected storage calls");
    Console.WriteLine($"PASS {mode}: 10 requests, {stub.Calls} reads, original bytes");
    await app.StopAsync();
}

sealed class StubBlob(string mode, byte[] original) : BlobClient
{
    public int Calls;
    public override async Task<Response<BlobDownloadResult>> DownloadContentAsync(
        BlobDownloadOptions options, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref Calls);
        await Task.Delay(30,cancellationToken);
        if (mode == "forbidden") throw new RequestFailedException(403,"test");
        var data = mode == "ok" ? new BinaryData(original) : new BinaryData("<svg>unexpected</svg>");
        return Response.FromValue(BlobsModelFactory.BlobDownloadResult(data,null),null!);
    }
}
