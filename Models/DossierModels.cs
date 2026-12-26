namespace GovernmentMiningApp.Models;

public sealed record OfficialIdentityRecord
{
    public string SourceRecordId { get; init; } = "";
    public string SubscriberName { get; init; } = "";
    public string PhoneNumber { get; init; } = "";
    public string Province { get; init; } = "";
    public string City { get; init; } = "";
    public string Street { get; init; } = "";
    public string PostalCode { get; init; } = "";
    public string ISP { get; init; } = "";
    public string OperatorName { get; init; } = "";

    // Optional device facts published by the same authorized source. They are not inferred.
    public string DeviceModel { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public string SerialNumber { get; init; } = "";
    public string FirmwareVersion { get; set; } = "";
    public string PoolAddress { get; init; } = "";
    public string WalletAddress { get; init; } = "";
    public string MacAddress { get; init; } = "";
    public string Hostname { get; init; } = "";
    public string HashRate { get; init; } = "";
    public double? PowerWatts { get; init; }
    public string Notes { get; init; } = "";
    public DateTime QueriedAt { get; init; }
}

public sealed class DeviceAsset
{
    public string AssetID { get; set; } = "";
    public string OperationID { get; set; } = "";
    public string DeviceModel { get; set; } = "";
    public string? Manufacturer { get; set; }
    public string? SerialNumber { get; set; }
    public string? FirmwareVersion { get; set; }
    public string? PoolAddress { get; set; }
    public string? WalletAddress { get; set; }
    public string? MacAddress { get; set; }
    public string? Hostname { get; set; }
    public string? HashRate { get; set; }
    public double? PowerWatts { get; set; }
    public string? FirstSeen { get; set; }
    public string? LastSeen { get; set; }
    public string DataSource { get; set; } = "Unobserved";
    public string? SourceRecordId { get; set; }
    public string MatchStatus { get; set; } = "Unresolved";
    public bool IsSynthetic { get; set; }
    public string? Notes { get; set; }
}

public sealed class EvidenceRecord
{
    public string EvidenceID { get; set; } = "";
    public string OperationID { get; set; } = "";
    public string EvidenceType { get; set; } = "";
    public string? IPAddress { get; set; }
    public int? Port { get; set; }
    public string? Value { get; set; }
    public string? Details { get; set; }
    public string Source { get; set; } = "";
    public string? SourceRecordId { get; set; }
    public DateTime ObservedAt { get; set; }
    public string CapturedBy { get; set; } = "";
    public double? Confidence { get; set; }
    public string MatchStatus { get; set; } = "Unresolved";
    public bool IsSynthetic { get; set; }
    public string? ContentSHA256 { get; set; }
    public string? Notes { get; set; }
}

public sealed class ContactRecord
{
    public string ContactID { get; set; } = "";
    public string OperationID { get; set; } = "";
    public string ContactType { get; set; } = "";
    public string? FullName { get; set; }
    public string? NationalID { get; set; }
    public string? PhoneNumber { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? Province { get; set; }
    public string? City { get; set; }
    public string Source { get; set; } = "";
    public string? SourceRecordId { get; set; }
    public string MatchStatus { get; set; } = "Unresolved";
    public bool Verified { get; set; }
    public bool IsSynthetic { get; set; }
    public DateTime ObservedAt { get; set; }
    public string? Notes { get; set; }
}

public sealed class LegalAuthorization
{
    public string AuthorizationID { get; set; } = "";
    public string OperationCode { get; set; } = "";
    public string OrderNumber { get; set; } = "";
    public string Authority { get; set; } = "";
    public string AuthorizationType { get; set; } = "";
    public string? ScopeSummary { get; set; }
    public string? IpScope { get; set; }
    public string? Region { get; set; }
    public DateTime IssuedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public string Status { get; set; } = "Active";
    public string CreatedBy { get; set; } = "";
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }

    public bool IsActiveAt(DateTime when) =>
        string.Equals(Status, "Active", StringComparison.OrdinalIgnoreCase)
        && IssuedAt <= when
        && (!ExpiresAt.HasValue || ExpiresAt.Value >= when);
}

public sealed class ExportRecord
{
    public string ExportID { get; set; } = "";
    public string? OperationID { get; set; }
    public string? OperationCode { get; set; }
    public string? DeviceID { get; set; }
    public string Format { get; set; } = "";
    public string Purpose { get; set; } = "";
    public string? AuthorizationID { get; set; }
    public string RequestedBy { get; set; } = "";
    public DateTime RequestedAt { get; set; }
    public string? FilePath { get; set; }
    public string? FileSHA256 { get; set; }
    public long? FileSizeBytes { get; set; }
    public bool IncludesSynthetic { get; set; }
    public string Status { get; set; } = "Completed";
}

public sealed class AuditEntry
{
    public string AuditID { get; set; } = "";
    public string EventType { get; set; } = "";
    public string? EntityType { get; set; }
    public string? EntityID { get; set; }
    public string Actor { get; set; } = "";
    public string? Details { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? PreviousHash { get; set; }
    public string? Hash { get; set; }
}

public sealed class DeviceDossier
{
    public DetectedDevice Device { get; set; } = null!;
    public List<DeviceAsset> Assets { get; set; } = new();
    public List<EvidenceRecord> Evidence { get; set; } = new();
    public List<ContactRecord> Contacts { get; set; } = new();
    public List<LegalAuthorization> Authorizations { get; set; } = new();
    public List<ExportRecord> Exports { get; set; } = new();
    public List<AuditEntry> Audit { get; set; } = new();
    public bool ContainsPersonalData { get; set; }
    public bool ContainsSynthetic { get; set; }
    public string ManifestHash { get; set; } = "";
    public DateTime GeneratedAt { get; set; }
    public string GeneratedBy { get; set; } = "";
}

public sealed class DossierExportResult
{
    public bool Success { get; set; }
    public string? FilePath { get; set; }
    public string? FileSHA256 { get; set; }
    public long? FileSizeBytes { get; set; }
    public string? BlockingReason { get; set; }
    public bool IncludesPersonalData { get; set; }
    public bool IncludesSynthetic { get; set; }
    public bool Redacted { get; set; }
    public string ExportID { get; set; } = "";
}
