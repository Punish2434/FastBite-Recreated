using Azure.Identity;
using Azure.Messaging.ServiceBus;
using FastBite.Models;
using System.Threading.Channels;

namespace FastBite.Services;

public sealed record OrderEvent(int OrderId, int Version, string Stage)
{
    public string Id() => $"order:{OrderId}:v{Version}";
    public bool Valid() => OrderId > 0 && Version >= 0 && Stage is Statuses.Pending
        or Statuses.Approved or Statuses.Ready or Statuses.Assigned or Statuses.PickedUp
        or Statuses.Delivered or Statuses.Cancelled;
}

// Best-effort analytics only. SQL remains authoritative even when the buffer is full.
public sealed class OrderFeed(DateTimeOffset until)
{
    private readonly Channel<OrderEvent> buffer = Channel.CreateBounded<OrderEvent>(64);
    public DateTimeOffset Until => until;
    public bool TryPublish(Order o) => DateTimeOffset.UtcNow >= Until ||
        buffer.Writer.TryWrite(new(o.Id, o.Version, o.Status));
    public ChannelReader<OrderEvent> Reader => buffer.Reader;
}

internal sealed class OrderBus(OrderFeed feed, OrderMonitoring monitor) : BackgroundService
{
    const string Queue = "order-events";
    const string Host = "sb-fastbite-orders-dccc-lab22.servicebus.windows.net";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var expiry = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var remaining = feed.Until - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero) return;
        expiry.CancelAfter(remaining);
        var ct = expiry.Token;
        try
        {
            await using var client = new ServiceBusClient(Host,
                new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned),
                new ServiceBusClientOptions { TransportType = ServiceBusTransportType.AmqpWebSockets });
            await using var sender = client.CreateSender(Queue);
            await using var processor = client.CreateProcessor(Queue, new ServiceBusProcessorOptions
            {
                AutoCompleteMessages = false, MaxConcurrentCalls = 1, ReceiveMode = ServiceBusReceiveMode.PeekLock
            });
            processor.ProcessMessageAsync += Consume;
            processor.ProcessErrorAsync += e =>
            {
                monitor.log.LogWarning("BusReceiveError {Reason}", Reason(e.Exception));
                return Task.CompletedTask;
            };
            await processor.StartProcessingAsync(ct);
            monitor.log.LogInformation("OrderBusStarted");
            await foreach (var item in feed.Reader.ReadAllAsync(ct))
            {
                try
                {
                    await sender.SendMessageAsync(new ServiceBusMessage(BinaryData.FromObjectAsJson(item))
                    {
                        MessageId = item.Id(), Subject = "OrderStatusChanged.v1", ContentType = "application/json"
                    }, ct);
                    monitor.log.LogInformation("BusSent {EventId}", item.Id());
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    monitor.log.LogWarning("BusSendError {EventId} {Reason}", item.Id(), Reason(ex));
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { monitor.log.LogWarning("BusStopped {Reason}", Reason(ex)); }
    }

    private static string Reason(Exception e) => e is ServiceBusException bus ? bus.Reason.ToString() : e.GetType().Name;

    private async Task Consume(ProcessMessageEventArgs args)
    {
        var m = args.Message;
        OrderEvent? item = null;
        try { item = m.Body.ToObjectFromJson<OrderEvent>(); }
        catch (System.Text.Json.JsonException) { }
        if (item is null || !item.Valid() || item.Id() != m.MessageId || m.Subject != "OrderStatusChanged.v1")
        {
            await args.DeadLetterMessageAsync(m, "InvalidOrderEvent");
            return;
        }
        // Logs can repeat after a lost acknowledgement. Group by EventId in analytics.
        monitor.log.LogInformation("BusReceived {EventId} {Stage}", item.Id(), item.Stage);
        await args.CompleteMessageAsync(m);
        monitor.log.LogInformation("BusCompleted {EventId}", item.Id());
    }
}
