using System.Globalization;
using System.Net;
using System.Text.Json;

namespace BaptisteTellier.Plugin.HealthCheck.Vbr;

/// <summary>The backup server could not be read at all, with a reason that an operator can act on.</summary>
public sealed class VbrUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Something the report cannot show, and why. A gap is never read as "everything is fine".</summary>
public sealed record CollectionGap(string Resource, string Reason);

/// <summary>What was read from one backup server. A resource that is not in it was not collected.</summary>
public sealed class VbrData
{
    private readonly Dictionary<string, JsonElement> _objects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<JsonElement>> _lists = new(StringComparer.Ordinal);

    public string ApiVersion { get; init; } = "";

    public List<CollectionGap> Gaps { get; } = [];

    public JsonElement? Object(string resource) => _objects.TryGetValue(resource, out var value) ? value : null;

    /// <summary>Null when the list was not collected, which is not the same as an empty list.</summary>
    public IReadOnlyList<JsonElement>? List(string resource) => _lists.GetValueOrDefault(resource);

    public void Set(string resource, JsonElement value) => _objects[resource] = value;

    public void Set(string resource, IReadOnlyList<JsonElement> values) => _lists[resource] = values;
}

public static class VbrResources
{
    public const string ServerInfo = "serverInfo";
    public const string License = "license";
    public const string ConfigBackup = "configBackup";
    public const string GeneralOptions = "generalOptions";
    public const string BestPractices = "securityAnalyzer/bestPractices";
    public const string AnalyzerLastRun = "securityAnalyzer/lastRun";
    public const string SecuritySettings = "security/settings";
    public const string HighAvailability = "highAvailabilityCluster";

    public const string ManagedServers = "backupInfrastructure/managedServers";
    public const string Repositories = "backupInfrastructure/repositories";
    public const string RepositoryStates = "backupInfrastructure/repositories/states";
    public const string ScaleOutRepositories = "backupInfrastructure/scaleOutRepositories";
    public const string Proxies = "backupInfrastructure/proxies";
    public const string ProxyStates = "backupInfrastructure/proxies/states";
    public const string Jobs = "jobs";
    public const string JobStates = "jobs/states";
    public const string Users = "security/users";
    public const string MalwareEvents = "malwareDetection/events";
    public const string Sessions = "sessions";
    public const string TaskSessions = "taskSessions";
}

/// <summary>Reads everything the health check needs from one backup server, one request at a time.</summary>
public sealed class VbrCollector
{
    /// <summary>The revisions this plugin knows, newest first. A server accepts its own revision and older ones.</summary>
    public static readonly IReadOnlyList<string> ApiVersions = ["1.3-rev3", "1.3-rev2", "1.3-rev1", "1.3-rev0", "1.2-rev1", "1.2-rev0"];

    private const int PageSize = 500;
    private const int MaxItems = 20_000;
    private const int MaxSessions = 50_000;

    private readonly IVbrProxy _proxy;
    private readonly ILogger<VbrCollector> _logger;

    public VbrCollector(IVbrProxy proxy, ILogger<VbrCollector> logger)
    {
        _proxy = proxy;
        _logger = logger;
    }

    public async Task<VbrData> CollectAsync(Guid agentUid, DateTimeOffset since, CancellationToken ct)
    {
        var data = await ConnectAsync(agentUid, ct);

        foreach (var resource in new[]
                 {
                     VbrResources.License, VbrResources.ConfigBackup, VbrResources.GeneralOptions, VbrResources.BestPractices,
                     VbrResources.AnalyzerLastRun, VbrResources.SecuritySettings, VbrResources.HighAvailability,
                 })
        {
            await ReadObjectAsync(agentUid, data, resource, ct);
        }

        foreach (var resource in new[]
                 {
                     VbrResources.ManagedServers, VbrResources.Repositories, VbrResources.RepositoryStates,
                     VbrResources.ScaleOutRepositories, VbrResources.Proxies, VbrResources.ProxyStates, VbrResources.Jobs,
                     VbrResources.JobStates, VbrResources.Users,
                 })
        {
            await ReadListAsync(agentUid, data, resource, "", MaxItems, ct);
        }

        var from = Uri.EscapeDataString(since.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        // Newest first, so that a list that reaches its maximum loses the oldest entries.
        await ReadListAsync(agentUid, data, VbrResources.MalwareEvents, $"detectedAfterTimeUtcFilter={from}", MaxItems, ct);
        await ReadListAsync(agentUid, data, VbrResources.Sessions, $"createdAfterFilter={from}&orderColumn=CreationTime&orderAsc=false", MaxSessions, ct);
        await ReadListAsync(agentUid, data, VbrResources.TaskSessions, $"typeFilter=Backup&createdAfterFilter={from}&orderColumn=CreationTime&orderAsc=false", MaxSessions, ct);

        return data;
    }

    private async Task<VbrData> ConnectAsync(Guid agentUid, CancellationToken ct)
    {
        VbrResponse? last = null;
        foreach (var version in ApiVersions)
        {
            last = await SendAsync(agentUid, VbrResources.ServerInfo, version, ct);
            if (last.IsSuccess)
            {
                var data = new VbrData { ApiVersion = version };
                data.Set(VbrResources.ServerInfo, Parse(last));
                return data;
            }

            // Only a refusal of the revision is worth another try. 502 and 403 are the same for every revision.
            if (last.Status is not (HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.NotAcceptable))
                break;
        }

        throw new VbrUnavailableException(last!.Status switch
        {
            HttpStatusCode.BadGateway =>
                $"VSPC could not reach the backup server through its management agent ({VbrProxy.Reason(last)}). Check that the agent is 9.4 or later and online, and that the organization's policy allows REST API proxying.",
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                $"VSPC or the backup server refused the request ({VbrProxy.Reason(last)}). The plugin has to be installed by a Portal Administrator.",
            _ => $"The REST API of the backup server did not answer as expected ({VbrProxy.Reason(last)}). Veeam Backup & Replication 12.2 or later is required.",
        });
    }

    private async Task ReadObjectAsync(Guid agentUid, VbrData data, string resource, CancellationToken ct)
    {
        try
        {
            var response = await SendAsync(agentUid, resource, data.ApiVersion, ct);
            if (response.IsSuccess && Parse(response) is { ValueKind: JsonValueKind.Object } value)
                data.Set(resource, value);
            else
                AddGap(data, resource, response);
        }
        catch (VbrUnavailableException ex)
        {
            data.Gaps.Add(new CollectionGap(resource, ex.Message));
        }
    }

    private async Task ReadListAsync(Guid agentUid, VbrData data, string resource, string filter, int maximum, CancellationToken ct)
    {
        var items = new List<JsonElement>();
        try
        {
            while (true)
            {
                var query = $"{resource}?skip={items.Count}&limit={PageSize}{(filter.Length > 0 ? "&" + filter : "")}";
                var response = await SendAsync(agentUid, query, data.ApiVersion, ct);
                if (!response.IsSuccess)
                {
                    // A list that broke off in the middle is not collected: half a list would make false findings.
                    AddGap(data, resource, response);
                    return;
                }

                var page = Parse(response);
                var before = items.Count;
                items.AddRange(page.Items("data"));

                // The server may give less than a full page, so the total decides and not the length of the page.
                if (items.Count == before || items.Count >= (page.Num("pagination.total") ?? 0))
                    break;

                if (items.Count >= maximum)
                {
                    data.Gaps.Add(new CollectionGap(resource, $"Only the first {items.Count} entries were read."));
                    break;
                }
            }

            data.Set(resource, items);
        }
        catch (VbrUnavailableException ex)
        {
            data.Gaps.Add(new CollectionGap(resource, ex.Message));
        }
    }

    private void AddGap(VbrData data, string resource, VbrResponse response)
    {
        _logger.LogInformation("Resource {Resource} was not collected: HTTP {Status}.", resource, (int)response.Status);

        // No high availability cluster is an answer, not a gap.
        if (resource == VbrResources.HighAvailability && response.Status is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
            return;

        data.Gaps.Add(new CollectionGap(
            resource,
            response.Status is HttpStatusCode.NotFound
                ? $"Not offered by revision {data.ApiVersion} of the REST API, or not configured."
                : VbrProxy.Reason(response)));
    }

    private async Task<VbrResponse> SendAsync(Guid agentUid, string resource, string version, CancellationToken ct)
    {
        try
        {
            return await _proxy.GetAsync(agentUid, "api/v1/" + resource, version, ct);
        }
        // An HTTP timeout is an OperationCanceledException too. It is the server's failure, not our cancellation.
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new VbrUnavailableException(
                ex is HttpRequestException ? "The connection to VSPC failed." : "The request timed out.", ex);
        }
    }

    private static JsonElement Parse(VbrResponse response)
    {
        try
        {
            using var document = JsonDocument.Parse(response.Body);
            return document.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new VbrUnavailableException("The answer is not valid JSON.", ex);
        }
    }
}
