using FastBite.Models;
using FastBite.Services;
using System.Text.Json;
var order = new Order { Id = 42, Name = "private", Address = "private", Phone = "private" };
var feed = new OrderFeed(DateTimeOffset.UtcNow.AddMinutes(1));
foreach (var status in new[]{Statuses.Pending, Statuses.Approved, Statuses.Ready,
    Statuses.Assigned, Statuses.PickedUp, Statuses.Delivered, Statuses.Cancelled})
{
    order.Status = status;
    if (!feed.TryPublish(order) || !feed.Reader.TryRead(out var item) || !item.Valid()
        || item.Id() != $"order:42:v{order.Version}" || item.Stage != status) throw new Exception("Contract");
    var json = JsonSerializer.SerializeToElement(item);
    if (json.EnumerateObject().Count() != 3 || json.ToString().Contains("private")) throw new Exception("Privacy");
    order.Version++;
}
if (new OrderEvent(1,0,"unknown").Valid()) throw new Exception("Stage");
for (int i=0; i<64; i++) if (!feed.TryPublish(order)) throw new Exception("Capacity");
if (feed.TryPublish(order)) throw new Exception("Overflow");
var expired = new OrderFeed(DateTimeOffset.UtcNow.AddSeconds(-1));
expired.TryPublish(order);
if (expired.Reader.TryRead(out _)) throw new Exception("Cutoff");
Console.WriteLine("PASS stages, IDs, privacy, saturation, expiry");
