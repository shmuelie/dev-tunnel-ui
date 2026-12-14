using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.Core.Management;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ClusterAvailability))]
[JsonSerializable(typeof(ClusterDetails))]
[JsonSerializable(typeof(ClusterDetails[]))]
[JsonSerializable(typeof(ClusterRecommendation))]
[JsonSerializable(typeof(ClusterRecommendationResponse))]
[JsonSerializable(typeof(ErrorDetail))]
[JsonSerializable(typeof(InnerErrorDetail))]
[JsonSerializable(typeof(LocalNetworkTunnelEndpoint))]
[JsonSerializable(typeof(NamedRateStatus))]
[JsonSerializable(typeof(NamedRateStatus[]))]
[JsonSerializable(typeof(ProblemDetails))]
[JsonSerializable(typeof(RateStatus))]
[JsonSerializable(typeof(ResourceStatus))]
[JsonSerializable(typeof(ServiceVersionDetails))]
[JsonSerializable(typeof(Tunnel))]
[JsonSerializable(typeof(Tunnel[]))]
[JsonSerializable(typeof(TunnelAccessControl))]
[JsonSerializable(typeof(TunnelAccessControlEntry))]
[JsonSerializable(typeof(TunnelAccessControlEntry[]))]
[JsonSerializable(typeof(TunnelAccessControlEntryType))]
[JsonSerializable(typeof(TunnelAccessSubject))]
[JsonSerializable(typeof(TunnelAccessSubject[]))]
[JsonSerializable(typeof(TunnelConnectionMode))]
[JsonSerializable(typeof(TunnelEndpoint))]
[JsonSerializable(typeof(TunnelEndpoint[]))]
[JsonSerializable(typeof(TunnelEvent))]
[JsonSerializable(typeof(TunnelListByRegion))]
[JsonSerializable(typeof(TunnelListByRegion[]))]
[JsonSerializable(typeof(TunnelListByRegionResponse))]
[JsonSerializable(typeof(TunnelOptions))]
[JsonSerializable(typeof(TunnelPort))]
[JsonSerializable(typeof(TunnelPort[]))]
[JsonSerializable(typeof(TunnelPortListResponse))]
[JsonSerializable(typeof(TunnelPortStatus))]
[JsonSerializable(typeof(TunnelProgress))]
[JsonSerializable(typeof(TunnelRelayTunnelEndpoint))]
[JsonSerializable(typeof(TunnelStatus))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, string[]>))]
[JsonSerializable(typeof(string[]))]
internal sealed partial class DevTunnelsContractsJsonContext : JsonSerializerContext;

/// <summary>
/// Configures <see cref="TunnelContracts.JsonOptions"/> with source-generated metadata and
/// AOT-safe generic enum converters so <c>Microsoft.DevTunnels.Management</c> serializes
/// contract DTOs reliably under Native AOT.
/// </summary>
public static class DevTunnelsJsonAotInitializer
{
    private static readonly Lock InitLock = new();
    private static bool initialized;

    public static void EnsureInitialized()
    {
        if (initialized)
        {
            return;
        }

        lock (InitLock)
        {
            if (initialized)
            {
                return;
            }

            JsonSerializerOptions options = TunnelContracts.JsonOptions;
            if (!options.IsReadOnly)
            {
                // Replace the non-generic JsonStringEnumConverter (which relies on MakeGenericType)
                // with AOT-safe generic converters matching the SDK's default naming/number settings.
                for (int i = options.Converters.Count - 1; i >= 0; i--)
                {
                    if (options.Converters[i].GetType() == typeof(JsonStringEnumConverter))
                    {
                        options.Converters.RemoveAt(i);
                    }
                }

                AddConverterIfMissing<JsonStringEnumConverter<ClusterAvailability>>(options);
                AddConverterIfMissing<JsonStringEnumConverter<TunnelAccessControlEntryType>>(options);
                AddConverterIfMissing<JsonStringEnumConverter<TunnelConnectionMode>>(options);
                AddConverterIfMissing<JsonStringEnumConverter<TunnelProgress>>(options);

                if (!options.TypeInfoResolverChain.Contains(DevTunnelsContractsJsonContext.Default))
                {
                    options.TypeInfoResolverChain.Insert(0, DevTunnelsContractsJsonContext.Default);
                }
            }

            initialized = true;
        }
    }

    private static void AddConverterIfMissing<TConverter>(JsonSerializerOptions options)
        where TConverter : JsonConverter, new()
    {
        foreach (JsonConverter existing in options.Converters)
        {
            if (existing is TConverter)
            {
                return;
            }
        }

        options.Converters.Add(new TConverter());
    }
}
