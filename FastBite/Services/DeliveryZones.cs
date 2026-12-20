using Azure.Identity;
using Microsoft.Azure.Cosmos;
using System.Net;
using System.Text.Json;

namespace FastBite.Services;

public record Estimate(int Min, int Max);
public record DeliveryZone(string Id, string PostalCode, string Area, bool Available,
    Estimate? Estimate, int? DeliveryFeeRupees);

public static class DeliveryZones
{
    public static CosmosClientOptions Options() => new()
    {
        ConnectionMode = ConnectionMode.Gateway,
        UseSystemTextJsonSerializerWithOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
    };

    public static IServiceCollection AddDeliveryZones(this IServiceCollection services, IConfiguration config)
    {
        if (config["Cosmos:Endpoint"] is string endpoint && !string.IsNullOrWhiteSpace(endpoint))
        {
            services.AddSingleton(_ => new CosmosClient(endpoint,
                new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned), Options()));
        }
        return services;
    }

    public static async Task<DeliveryZone?> ReadAsync(CosmosClient client, string pin, CancellationToken token)
    {
        var container = client.GetContainer("FastBite", "DeliveryZones");
        try
        {
            var response = await container.ReadItemAsync<DeliveryZone>("coverage",
                new PartitionKey(pin), cancellationToken: token);
            return response.Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound && ex.SubStatusCode == 0)
        {
            return null;
        }
    }
}
