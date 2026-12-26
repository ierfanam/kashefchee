using System.Text.Json;
using GovernmentMiningApp.Models;

namespace GovernmentMiningApp.Services.OfficialData;

/// <summary>
/// Applies a record from an explicitly authorized official source to a detection
/// and its asset/evidence/contact children. Every write carries the source name,
/// source record ID and query time. No value is inferred if the source omits it.
/// </summary>
public static class IdentityApplier
{
    public static void Apply(
        DatabaseService db,
        DetectedDevice detection,
        OfficialIdentityRecord identity,
        string sourceName,
        string authorizedBy)
    {
        detection.SubscriberName = identity.SubscriberName;
        detection.PhoneNumber = identity.PhoneNumber;
        detection.Province = identity.Province;
        detection.City = identity.City;
        detection.Street = identity.Street;
        detection.PostalCode = identity.PostalCode;
        detection.ISP = identity.ISP;
        detection.OperatorName = identity.OperatorName;
        detection.DataSource = sourceName;
        detection.SourceRecordId = identity.SourceRecordId;
        detection.SourceQueriedAt = identity.QueriedAt;
        detection.MatchStatus = "Matched";
        detection.Confidence = 1;
        detection.ActionNotes += $" هویت از منبع رسمی {sourceName} با سند {identity.SourceRecordId} تأیید شد.";

        if (!string.IsNullOrWhiteSpace(identity.DeviceModel))
        {
            detection.DeviceModel = identity.DeviceModel;
            detection.HashRate = identity.HashRate;
        }

        var evidenceId = Guid.NewGuid().ToString("N");
        db.AddEvidence(new EvidenceRecord
        {
            EvidenceID = evidenceId,
            OperationID = detection.OperationID,
            EvidenceType = "OfficialIdentity",
            IPAddress = detection.IPAddress,
            Port = detection.Port,
            Value = identity.SubscriberName,
            Details = JsonSerializer.Serialize(new
            {
                identity.SourceRecordId,
                identity.SubscriberName,
                identity.PhoneNumber,
                identity.Province,
                identity.City,
                identity.Street,
                identity.PostalCode,
                identity.ISP,
                identity.OperatorName,
                identity.DeviceModel,
                identity.Manufacturer,
                identity.SerialNumber,
                identity.FirmwareVersion,
                identity.PoolAddress,
                identity.WalletAddress,
                identity.MacAddress,
                identity.Hostname,
                identity.HashRate,
                identity.PowerWatts,
                identity.Notes
            }),
            Source = sourceName,
            SourceRecordId = identity.SourceRecordId,
            ObservedAt = identity.QueriedAt,
            CapturedBy = authorizedBy,
            Confidence = 1,
            MatchStatus = "Matched",
            IsSynthetic = false,
            Notes = identity.Notes
        });
        detection.EvidenceId = evidenceId;

        if (!string.IsNullOrWhiteSpace(identity.SubscriberName) ||
            !string.IsNullOrWhiteSpace(identity.PhoneNumber) ||
            !string.IsNullOrWhiteSpace(identity.Street))
        {
            db.AddContact(new ContactRecord
            {
                OperationID = detection.OperationID,
                ContactType = "Subscriber/مالک (منبع رسمی)",
                FullName = identity.SubscriberName,
                PhoneNumber = identity.PhoneNumber,
                Address = identity.Street,
                Province = identity.Province,
                City = identity.City,
                Source = sourceName,
                SourceRecordId = identity.SourceRecordId,
                MatchStatus = "Matched",
                Verified = false,
                IsSynthetic = false,
                ObservedAt = identity.QueriedAt,
                Notes = identity.Notes
            });
        }

        if (!string.IsNullOrWhiteSpace(identity.DeviceModel) ||
            !string.IsNullOrWhiteSpace(identity.SerialNumber) ||
            !string.IsNullOrWhiteSpace(identity.WalletAddress))
        {
            db.AddAsset(new DeviceAsset
            {
                OperationID = detection.OperationID,
                DeviceModel = identity.DeviceModel,
                Manufacturer = identity.Manufacturer,
                SerialNumber = identity.SerialNumber,
                FirmwareVersion = identity.FirmwareVersion,
                PoolAddress = identity.PoolAddress,
                WalletAddress = identity.WalletAddress,
                MacAddress = identity.MacAddress,
                Hostname = identity.Hostname,
                HashRate = identity.HashRate,
                PowerWatts = identity.PowerWatts,
                DataSource = sourceName,
                SourceRecordId = identity.SourceRecordId,
                MatchStatus = "Matched",
                IsSynthetic = false,
                Notes = identity.Notes
            });
        }
    }
}
