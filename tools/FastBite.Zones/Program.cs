using Azure.Identity;
using FastBite.Services;
using Microsoft.Azure.Cosmos;

if (args is not ["--seed-demo"]) throw new ArgumentException("Specify --seed-demo to create sample zones.");
using var client = new CosmosClient("https://cosmos-fastbite-fde-2027.documents.azure.com:443/",
    new AzureCliCredential(), DeliveryZones.Options());
var container = client.GetContainer("FastBite", "DeliveryZones");
DeliveryZone[] samples = [
    new("coverage", "110001", "Connaught Place", true, new(25, 40), 35),
    new("coverage", "201301", "Noida", false, null, null)
];
foreach (var zone in samples)
{
    var key = new PartitionKey(zone.PostalCode);
    try
    {
        var created = await container.CreateItemAsync(zone, key);
        Console.WriteLine($"{zone.PostalCode} created {created.RequestCharge} RU");
    }
    catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Conflict)
    {
        Console.WriteLine("Already exists, verifying without overwrite.");
    }
    var read = await container.ReadItemAsync<DeliveryZone>(zone.Id, key);
    if (read.Resource != zone) throw new InvalidDataException("Unexpected existing document.");
    Console.WriteLine($"{zone.PostalCode} verified {read.RequestCharge} RU");
}
