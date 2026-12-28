using Veeam.VSPC.Plugin.SDK.Vspc;

namespace BaptisteTellier.Plugin.HealthCheck.Vspc;

/// <summary>A Veeam Backup &amp; Replication server that VSPC manages. Calls to it go through its management agent.</summary>
public sealed record ManagedBackupServer(Guid Uid, Guid AgentUid, Guid OrganizationUid, string Name, string CompanyName, string Version);

public interface IBackupServerDirectory
{
    /// <summary>Every managed backup server. <c>Complete</c> is false when VSPC did not give the whole list.</summary>
    Task<(IReadOnlyList<ManagedBackupServer> Servers, bool Complete)> ListAsync(CancellationToken ct);
}

/// <summary>Reads the backup servers from VSPC, and keeps the answer for a minute, because the open page asks again and again.</summary>
public sealed class BackupServerDirectory : IBackupServerDirectory
{
    private const int MaxServers = 10_000;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    private readonly IVspcInfrastructure _infrastructure;
    private readonly IVspcCompanies _companies;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _reading = new(1, 1);
    private (IReadOnlyList<ManagedBackupServer> Servers, bool Complete)? _cached;
    private DateTimeOffset _readAt;

    public BackupServerDirectory(IVspcInfrastructure infrastructure, IVspcCompanies companies, TimeProvider clock)
    {
        _infrastructure = infrastructure;
        _companies = companies;
        _clock = clock;
    }

    public async Task<(IReadOnlyList<ManagedBackupServer> Servers, bool Complete)> ListAsync(CancellationToken ct)
    {
        await _reading.WaitAsync(ct);
        try
        {
            if (_cached is { } cached && _clock.GetUtcNow() - _readAt < Lifetime)
                return cached;

            var servers = await _infrastructure.ListBackupServersAsync(MaxServers, ct);
            var companies = (await _companies.ListAsync(ct: ct)).Items
                .GroupBy(company => company.InstanceUid)
                .ToDictionary(group => group.Key, group => group.First().Name);

            var list = servers.Items
                .Select(server => new ManagedBackupServer(
                    server.InstanceUid,
                    server.ManagementAgentUid,
                    server.OrganizationUid,
                    server.Name ?? "",
                    // A server that belongs to no company is the provider's or a reseller's own.
                    companies.GetValueOrDefault(server.OrganizationUid) ?? "",
                    server.DisplayVersion ?? server.Version ?? ""))
                .OrderBy(server => server.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            _readAt = _clock.GetUtcNow();
            _cached = (list, !servers.Truncated);
            return _cached.Value;
        }
        finally
        {
            _reading.Release();
        }
    }
}
