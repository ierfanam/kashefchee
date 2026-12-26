using System.Globalization;
using System.Text.Json;
using GovernmentMiningApp.Models;

namespace GovernmentMiningApp.Services.OfficialData;

/// <summary>
/// File-backed adapter for an official export supplied by the data owner (for
/// example an ISP/court/registry extract). The application never scrapes the
/// web and never infers identity from an IP. The export must carry a source
/// record ID and provenance; every match is written with that provenance.
/// </summary>
public sealed class FileBackedOfficialIdentitySource : IOfficialIdentitySource
{
    private readonly string _filePath;
    private readonly object _lock = new();
    private Dictionary<string, OfficialIdentityRecord>? _records;
    private string? _loadError;

    public FileBackedOfficialIdentitySource(string filePath)
    {
        _filePath = filePath;
    }

    public string SourceName => "OfficialFile";
    public bool IsConfigured => File.Exists(_filePath);

    public Task<OfficialIdentityRecord?> ResolveAsync(string ipAddress, DateTime observedAt, string operationCode, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsConfigured)
        {
            _loadError = "فایل منبع رسمی یافت نشد.";
            return Task.FromResult<OfficialIdentityRecord?>(null);
        }

        try
        {
            lock (_lock)
            {
                if (_records == null)
                    Load();
            }

            if (_records != null && _records.TryGetValue(ipAddress.Trim(), out var record))
            {
                var enriched = record with { QueriedAt = observedAt };
                return Task.FromResult<OfficialIdentityRecord?>(enriched);
            }

            return Task.FromResult<OfficialIdentityRecord?>(null);
        }
        catch (Exception ex)
        {
            _loadError = ex.Message;
            return Task.FromResult<OfficialIdentityRecord?>(null);
        }
    }

    public string? LastError => _loadError;

    private void Load()
    {
        _records = new(StringComparer.Ordinal);
        using var stream = File.OpenRead(_filePath);
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;

        string sourceName = "OfficialFile";
        string? manifestId = null;
        if (root.TryGetProperty("sourceName", out var sn)) sourceName = sn.GetString() ?? sourceName;
        if (root.TryGetProperty("sourceRecordId", out var mid)) manifestId = mid.GetString();

        if (!root.TryGetProperty("records", out var records) || records.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("قالب فایل منبع رسمی نامعتبر است: پرونده «records» یافت نشد.");

        foreach (var item in records.EnumerateArray())
        {
            var ip = GetString(item, "ip") ?? GetString(item, "IPAddress") ?? "";
            if (string.IsNullOrWhiteSpace(ip)) continue;
            var queried = GetDateTime(item, "queriedAt") ?? DateTime.UtcNow;

            var record = new OfficialIdentityRecord
            {
                SourceRecordId = GetString(item, "sourceRecordId") ?? manifestId ?? ip,
                SubscriberName = GetString(item, "subscriberName") ?? GetString(item, "subscriber") ?? "",
                PhoneNumber = GetString(item, "phoneNumber") ?? GetString(item, "phone") ?? "",
                Province = GetString(item, "province") ?? "",
                City = GetString(item, "city") ?? "",
                Street = GetString(item, "street") ?? "",
                PostalCode = GetString(item, "postalCode") ?? GetString(item, "postal") ?? "",
                ISP = GetString(item, "isp") ?? "",
                OperatorName = GetString(item, "operatorName") ?? GetString(item, "operator") ?? "",
                DeviceModel = GetString(item, "deviceModel") ?? "",
                Manufacturer = GetString(item, "manufacturer") ?? "",
                SerialNumber = GetString(item, "serialNumber") ?? "",
                FirmwareVersion = GetString(item, "firmwareVersion") ?? "",
                PoolAddress = GetString(item, "poolAddress") ?? "",
                WalletAddress = GetString(item, "walletAddress") ?? "",
                MacAddress = GetString(item, "macAddress") ?? "",
                Hostname = GetString(item, "hostname") ?? "",
                HashRate = GetString(item, "hashRate") ?? "",
                PowerWatts = GetDouble(item, "powerWatts"),
                Notes = GetString(item, "notes") ?? "",
                QueriedAt = queried
            };

            // The manifest ID is a provenance anchor for the whole export, not a
            // per-record identity claim; individual records should carry their own.
            if (string.IsNullOrWhiteSpace(record.SourceRecordId))
                record = record with { SourceRecordId = manifestId ?? ip };

            _records[ip.Trim()] = record;
        }

        _loadError = null;
    }

    private static string? GetString(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }

    private static DateTime? GetDateTime(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
            return null;
        return DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto)
            ? dto.LocalDateTime
            : null;
    }

    private static double? GetDouble(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var value)) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var d) ? d : null;
    }
}
