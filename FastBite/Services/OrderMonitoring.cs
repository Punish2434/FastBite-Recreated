using System.Diagnostics;
using Azure.Monitor.OpenTelemetry.Exporter;
using FastBite.Models;
using Microsoft.AspNetCore.Mvc.Controllers;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace FastBite.Services;

public sealed class OrderMonitoring : IDisposable
{
    private const string SourceName = "FastBite.Orders";
    private static readonly ActivitySource Source = new(SourceName);
    private readonly ILoggerFactory factory;
    internal readonly ILogger log;
    private readonly OrderFeed? feed;

    // Use an isolated logger so framework logs, SQL and Identity data stay out of Azure.
    public OrderMonitoring(string connection, OrderFeed? feed = null)
    {
        this.feed = feed;
        factory = LoggerFactory.Create(b => b.AddOpenTelemetry(o =>
        {
            o.SetResourceBuilder(ResourceBuilder.CreateDefault().AddService("FastBite"));
            o.IncludeFormattedMessage = true;
            o.AddAzureMonitorLogExporter(x => { x.ConnectionString = connection; x.DisableOfflineStorage = true; });
        }));
        log = factory.CreateLogger(SourceName);
    }

    public static void Configure(WebApplicationBuilder builder, string connection)
    {
        if (DateTimeOffset.TryParse(builder.Configuration["FastBiteBus:UntilUtc"], out var until)
            && until > DateTimeOffset.UtcNow && until <= DateTimeOffset.UtcNow.AddHours(1))
        {
            builder.Services.AddSingleton(new OrderFeed(until));
            builder.Services.AddHostedService<OrderBus>();
        }
        builder.Services.AddSingleton(sp => new OrderMonitoring(connection, sp.GetService<OrderFeed>()));
        builder.Services.AddOpenTelemetry().ConfigureResource(r => r.AddService("FastBite"))
            .WithTracing(t => t.SetSampler(new AlwaysOnSampler()).AddSource(SourceName)
                .AddAzureMonitorTraceExporter(o => { o.ConnectionString = connection; o.DisableOfflineStorage = true; o.TracesPerSecond = null; o.SamplingRatio = 1f; }));
    }

    // Only call after a successful commit. A checkout retry returning an existing order skips this.
    public void Committed(Order order)
    {
        if (feed is not null && !feed.TryPublish(order))
            log.LogWarning("OrderFeedFull {OrderId}", order.Id);
        Activity.Current?.SetTag("OrderId", order.Id.ToString());
        Activity.Current?.SetTag("Stage", order.Status);
        log.LogInformation("OrderCommitted {OrderId} {Stage} v{Version}", order.Id, order.Status, order.Version);
    }

    public async Task Measure(HttpContext context, RequestDelegate next)
    {
        var action = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
        if (action?.ControllerName is not ("Cart" or "Order"))
        {
            await next(context);
            return;
        }
        var method = context.Request.Method;
        var name = $"{method} {action.ControllerName}.{action.ActionName}";
        using var span = Source.StartActivity(name, ActivityKind.Server);
        span?.SetTag("http.request.method", method);
        span?.SetTag("http.route", $"{action.ControllerName}.{action.ActionName}");
        int code = 500;
        try
        {
            await next(context);
            code = context.Response.StatusCode;
        }
        catch (Exception ex)
        {
            span?.SetTag("FailureType", ex.GetType().Name);
            throw;
        }
        finally
        {
            span?.SetTag("http.response.status_code", code);
            if (code >= 400)
            {
                span?.SetStatus(ActivityStatusCode.Error);
                log.LogWarning("OrderRequestFailed {Endpoint} {Code}", name, code);
            }
        }
    }

    public void Dispose() => factory.Dispose();
}

