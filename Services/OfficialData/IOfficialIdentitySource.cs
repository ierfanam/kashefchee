using GovernmentMiningApp.Models;

namespace GovernmentMiningApp.Services.OfficialData;

/// <summary>
/// Contract for resolving an observation against an explicitly authorized official
/// data source. Implementations must use credentials, endpoints and scopes supplied
/// by the data owner. No web scraping, credential bypass, database guessing or
/// IP-to-person inference belongs here.
/// </summary>
public interface IOfficialIdentitySource
{
    string SourceName { get; }
    bool IsConfigured { get; }
    Task<OfficialIdentityRecord?> ResolveAsync(string ipAddress, DateTime observedAt, string operationCode, CancellationToken cancellationToken = default);
}

/// <summary>
/// Production-safe default: no identity is asserted without an official adapter.
/// </summary>
public sealed class UnconfiguredOfficialIdentitySource : IOfficialIdentitySource
{
    public string SourceName => "NotConfigured";
    public bool IsConfigured => false;

    public Task<OfficialIdentityRecord?> ResolveAsync(string ipAddress, DateTime observedAt, string operationCode, CancellationToken cancellationToken = default)
        => Task.FromResult<OfficialIdentityRecord?>(null);
}
