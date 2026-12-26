using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using GovernmentMiningApp.Models;
using GovernmentMiningApp.Services.OfficialData;

namespace GovernmentMiningApp.Services;

public sealed class DossierService
{
    private readonly DatabaseService _db;
    private readonly IOfficialIdentitySource _identitySource;

    public DossierService(DatabaseService db, IOfficialIdentitySource? source = null)
    {
        _db = db;
        _identitySource = source ?? new UnconfiguredOfficialIdentitySource();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public DeviceDossier BuildDossier(string operationId, string generatedBy)
    {
        var device = _db.GetDetection(operationId)
            ?? throw new InvalidOperationException("دستگاه/شناسه شناسایی یافت نشد.");

        var dossier = new DeviceDossier
        {
            Device = device,
            Assets = _db.GetAssets(operationId),
            Evidence = _db.GetEvidence(operationId),
            Contacts = _db.GetContacts(operationId),
            Authorizations = _db.GetLegalAuthorizations(device.OperationCode),
            Exports = _db.GetExports(operationId),
            Audit = _db.GetAuditLog(500).Where(a =>
                string.Equals(a.EntityID, operationId, StringComparison.Ordinal) ||
                string.Equals(a.EntityID, device.OperationCode, StringComparison.Ordinal))
                .ToList(),
            GeneratedAt = DateTime.Now,
            GeneratedBy = generatedBy
        };

        dossier.ContainsPersonalData = HasPersonalData(dossier);
        dossier.ContainsSynthetic = dossier.Assets.Any(a => a.IsSynthetic)
            || dossier.Evidence.Any(e => e.IsSynthetic)
            || dossier.Contacts.Any(c => c.IsSynthetic)
            || device.IsSynthetic;
        dossier.ManifestHash = ComputeManifest(dossier);
        return dossier;
    }

    public async Task<string> ResolveOfficialIdentityAsync(string operationId)
        {
            try
            {
                var device = _db.GetDetection(operationId);
                if (device == null) return "شناسه شناسایی یافت نشد.";
                if (string.IsNullOrWhiteSpace(device.IPAddress)) return "IP برای تطبیق خالی است.";
                if (!_identitySource.IsConfigured)
                    return "منبع رسمی هویت پیکربندی نشده است. مسیر فایل/اتصال را در تنظیمات مشخص کنید.";

                var identity = await _identitySource.ResolveAsync(device.IPAddress, DateTime.UtcNow, device.OperationCode);
                if (identity == null)
                    return "منبع رسمی برای این نشانی پاسخ نداد؛ هیچ هویتی استنتاج یا تولید نشد.";

                IdentityApplier.Apply(_db, device, identity, _identitySource.SourceName, AppSession.CurrentUser?.FullName ?? "سیستم");
                _db.SaveDetection(device);
                _db.AddAudit(new AuditEntry
                {
                    EventType = "OfficialIdentityResolved",
                    EntityType = "Detection",
                    EntityID = operationId,
                    Actor = AppSession.CurrentUser?.FullName ?? "سیستم",
                    Details = $"منبع={_identitySource.SourceName} | سند={identity.SourceRecordId} | IP={device.IPAddress}"
                });
                return $"تطبیق با منبع رسمی ثبت شد: {identity.SourceRecordId}";
            }
            catch (Exception ex)
            {
                return "خطا در تطبیق هویت: " + ex.Message;
            }
        }

        public DossierExportResult ExportDossier(
        string operationId,
        string format,
        string? authorizationId,
        string requestedBy,
        string purpose,
        bool includeSynthetic,
        bool redactPersonal)
    {
        var result = new DossierExportResult();
        try
        {
            var dossier = BuildDossier(operationId, requestedBy);

            if (dossier.ContainsSynthetic && !includeSynthetic)
            {
                result.BlockingReason = "این پرونده شامل داده نمونه/مصنوعی است. برای خروج، باید صریحاً گزینه «شامل داده نمونه» را تأیید کنید.";
                return result;
            }

            DeviceDossier toExport = dossier;
            LegalAuthorization? auth = null;
            if (!string.IsNullOrWhiteSpace(authorizationId))
                auth = _db.GetLegalAuthorization(authorizationId);

            if (dossier.ContainsPersonalData)
            {
                var authorized = auth != null
                    && _db.AuthorizationCoversFor(auth.AuthorizationID, dossier.Device.IPAddress, dossier.Device.Province, DateTime.Now);

                if (!authorized)
                {
                    if (!redactPersonal)
                    {
                        result.BlockingReason = auth == null
                            ? "برای خروج شامل داده شخصی، یک مجوز قانونی فعال و پوشش‌دهنده این دستگاه انتخاب کنید."
                            : "مجوز انتخابی فعال نیست یا نشانی/محدوده این دستگاه را پوشش نمی‌دهد.";
                        return result;
                    }

                    toExport = Redact(dossier);
                    result.Redacted = true;
                }
            }

            var directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Reports", "Dossiers");
            Directory.CreateDirectory(directory);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
            var safeId = new string(operationId.Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray());
            var extension = format.ToLowerInvariant();
            var path = Path.Combine(directory, $"{dossier.Device.OperationCode}_{safeId}_{stamp}.{extension}");

            switch (format.ToLowerInvariant())
            {
                case "json":
                    File.WriteAllText(path, JsonSerializer.Serialize(toExport, JsonOptions), new UTF8Encoding(true));
                    break;
                case "html":
                    File.WriteAllText(path, BuildHtml(toExport, auth, result.Redacted), new UTF8Encoding(true));
                    break;
                case "csv":
                    File.WriteAllText(path, BuildCsv(toExport, result.Redacted), new UTF8Encoding(true));
                    break;
                case "zip":
                case "package":
                    path = BuildPackage(toExport, auth, result.Redacted, directory, stamp, safeId);
                    break;
                default:
                    result.BlockingReason = "فرمت خروج نامعتبر است. یکی از JSON، HTML، CSV یا ZIP انتخاب شود.";
                    return result;
            }

            var info = new FileInfo(path);
            var hash = DatabaseService.Sha256File(path);
            result.Success = true;
            result.FilePath = path;
            result.FileSHA256 = hash;
            result.FileSizeBytes = info.Length;
            result.IncludesPersonalData = toExport.ContainsPersonalData;
            result.IncludesSynthetic = toExport.ContainsSynthetic;
            result.ExportID = Guid.NewGuid().ToString("N");

            _db.AddExport(new ExportRecord
            {
                ExportID = result.ExportID,
                OperationID = operationId,
                OperationCode = dossier.Device.OperationCode,
                DeviceID = operationId,
                Format = format.Equals("zip", StringComparison.OrdinalIgnoreCase) || format.Equals("package", StringComparison.OrdinalIgnoreCase) ? "ZIP" : format.ToUpperInvariant(),
                Purpose = purpose + (result.Redacted ? " [redacted]" : ""),
                AuthorizationID = auth?.AuthorizationID,
                RequestedBy = requestedBy,
                RequestedAt = DateTime.Now,
                FilePath = path,
                FileSHA256 = hash,
                FileSizeBytes = info.Length,
                IncludesSynthetic = toExport.ContainsSynthetic,
                Status = "Completed"
            });

            _db.AddAudit(new AuditEntry
            {
                EventType = "DossierExport",
                EntityType = "Detection",
                EntityID = operationId,
                Actor = requestedBy,
                Details = $"فرمت={format} | مسیر={path} | SHA256={hash} | مجوز={(auth?.AuthorizationID ?? "-")} | redacted={result.Redacted}"
            });

            return result;
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.BlockingReason = "خطا در تولید پرونده: " + ex.Message;
            return result;
        }
    }

    private static string BuildPackage(
        DeviceDossier dossier,
        LegalAuthorization? auth,
        bool redacted,
        string directory,
        string stamp,
        string safeId)
    {
        var temp = Path.Combine(Path.GetTempPath(), "gma_dossier_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var jsonPath = Path.Combine(temp, "dossier.json");
            var htmlPath = Path.Combine(temp, "dossier.html");
            var csvPath = Path.Combine(temp, "dossier.csv");
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(dossier, JsonOptions), new UTF8Encoding(true));
            File.WriteAllText(htmlPath, BuildHtml(dossier, auth, redacted), new UTF8Encoding(true));
            File.WriteAllText(csvPath, BuildCsv(dossier, redacted), new UTF8Encoding(true));

            var manifest = new StringBuilder();
            manifest.AppendLine("SHA256  FILE");
            foreach (var file in new[] { jsonPath, htmlPath, csvPath })
                manifest.AppendLine($"{DatabaseService.Sha256File(file)}  {Path.GetFileName(file)}");
            manifest.AppendLine();
            manifest.AppendLine($"ManifestHash: {dossier.ManifestHash}");
            manifest.AppendLine($"GeneratedAt: {dossier.GeneratedAt:O}");
            manifest.AppendLine($"GeneratedBy: {dossier.GeneratedBy}");
            if (redacted) manifest.AppendLine("Redacted: true");
            File.WriteAllText(Path.Combine(temp, "manifest.sha256"), manifest.ToString(), new UTF8Encoding(true));

            File.WriteAllText(Path.Combine(temp, "README.txt"),
                "پرونده کامل دستگاه — سند داخلی مجاز\n" +
                "این بسته توسط برنامه قانونی و مجوزدار سفارشی دولت تولید شد.\n" +
                "داده شخصی فقط در صورت وجود مجوز قانونی معتبر یا در خروج غیرقابل‌شفاف‌سازی ارائه می‌شود.\n" +
                "برای احراز صحت، مقادیر SHA256 در manifest.sha256 را با فایل‌ها مقایسه کنید.\n", new UTF8Encoding(true));

            var final = Path.Combine(directory, $"{dossier.Device.OperationCode}_{safeId}_{stamp}.zip");
            ZipFile.CreateFromDirectory(temp, final, CompressionLevel.Optimal, true);
            return final;
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { /* ignore */ }
        }
    }

    private static DeviceDossier Redact(DeviceDossier source)
    {
        var copy = Clone(source);
        copy.Device.SubscriberName = "";
        copy.Device.PhoneNumber = "";
        copy.Device.Street = "";
        copy.Device.PostalCode = "";
        copy.Device.ISP = "";
        copy.Device.OperatorName = "";

        foreach (var asset in copy.Assets)
        {
            asset.SerialNumber = null;
            asset.WalletAddress = null;
            asset.PoolAddress = null;
            asset.MacAddress = null;
            asset.Hostname = null;
        }

        foreach (var contact in copy.Contacts)
        {
            contact.FullName = null;
            contact.NationalID = null;
            contact.PhoneNumber = null;
            contact.Email = null;
            contact.Address = null;
            contact.Province = null;
            contact.City = null;
        }

        copy.ContainsPersonalData = false;
        copy.ManifestHash = ComputeManifest(copy);
        return copy;
    }

    private static DeviceDossier Clone(DeviceDossier source)
    {
        var clone = new DeviceDossier
        {
            Device = new DetectedDevice
            {
                OperationID = source.Device.OperationID,
                OperationCode = source.Device.OperationCode,
                IPAddress = source.Device.IPAddress,
                Port = source.Device.Port,
                LocationLatitude = source.Device.LocationLatitude,
                LocationLongitude = source.Device.LocationLongitude,
                LocationAccuracy = source.Device.LocationAccuracy,
                Province = source.Device.Province,
                City = source.Device.City,
                Street = source.Device.Street,
                PostalCode = source.Device.PostalCode,
                SubscriberName = source.Device.SubscriberName,
                PhoneNumber = source.Device.PhoneNumber,
                ISP = source.Device.ISP,
                OperatorName = source.Device.OperatorName,
                DeviceModel = source.Device.DeviceModel,
                HashRate = source.Device.HashRate,
                EstimatedConsumption = source.Device.EstimatedConsumption,
                DetectionTime = source.Device.DetectionTime,
                ActionStatus = source.Device.ActionStatus,
                ActionType = source.Device.ActionType,
                ActionTimestamp = source.Device.ActionTimestamp,
                ActionEnforcedBy = source.Device.ActionEnforcedBy,
                ActionNotes = source.Device.ActionNotes,
                Confidence = source.Device.Confidence,
                EvidenceType = source.Device.EvidenceType,
                DataSource = source.Device.DataSource,
                SourceRecordId = source.Device.SourceRecordId,
                SourceQueriedAt = source.Device.SourceQueriedAt,
                MatchStatus = source.Device.MatchStatus,
                EvidenceId = source.Device.EvidenceId,
                IsSynthetic = source.Device.IsSynthetic,
                CreatedBy = source.Device.CreatedBy
            },
            GeneratedAt = source.GeneratedAt,
            GeneratedBy = source.GeneratedBy,
            ContainsPersonalData = source.ContainsPersonalData,
            ContainsSynthetic = source.ContainsSynthetic,
            ManifestHash = ""
        };

        foreach (var a in source.Assets)
            clone.Assets.Add(new DeviceAsset
            {
                AssetID = a.AssetID, OperationID = a.OperationID, DeviceModel = a.DeviceModel,
                Manufacturer = a.Manufacturer, SerialNumber = a.SerialNumber, FirmwareVersion = a.FirmwareVersion,
                PoolAddress = a.PoolAddress, WalletAddress = a.WalletAddress, MacAddress = a.MacAddress,
                Hostname = a.Hostname, HashRate = a.HashRate, PowerWatts = a.PowerWatts,
                FirstSeen = a.FirstSeen, LastSeen = a.LastSeen, DataSource = a.DataSource,
                SourceRecordId = a.SourceRecordId, MatchStatus = a.MatchStatus,
                IsSynthetic = a.IsSynthetic, Notes = a.Notes
            });

        foreach (var e in source.Evidence)
            clone.Evidence.Add(new EvidenceRecord
            {
                EvidenceID = e.EvidenceID, OperationID = e.OperationID, EvidenceType = e.EvidenceType,
                IPAddress = e.IPAddress, Port = e.Port, Value = e.Value, Details = e.Details,
                Source = e.Source, SourceRecordId = e.SourceRecordId, ObservedAt = e.ObservedAt,
                CapturedBy = e.CapturedBy, Confidence = e.Confidence, MatchStatus = e.MatchStatus,
                IsSynthetic = e.IsSynthetic, ContentSHA256 = e.ContentSHA256, Notes = e.Notes
            });

        foreach (var c in source.Contacts)
            clone.Contacts.Add(new ContactRecord
            {
                ContactID = c.ContactID, OperationID = c.OperationID, ContactType = c.ContactType,
                FullName = c.FullName, NationalID = c.NationalID, PhoneNumber = c.PhoneNumber,
                Email = c.Email, Address = c.Address, Province = c.Province, City = c.City,
                Source = c.Source, SourceRecordId = c.SourceRecordId, MatchStatus = c.MatchStatus,
                Verified = c.Verified, IsSynthetic = c.IsSynthetic, ObservedAt = c.ObservedAt, Notes = c.Notes
            });

        foreach (var a in source.Authorizations)
            clone.Authorizations.Add(new LegalAuthorization
            {
                AuthorizationID = a.AuthorizationID, OperationCode = a.OperationCode, OrderNumber = a.OrderNumber,
                Authority = a.Authority, AuthorizationType = a.AuthorizationType, ScopeSummary = a.ScopeSummary,
                IpScope = a.IpScope, Region = a.Region, IssuedAt = a.IssuedAt, ExpiresAt = a.ExpiresAt,
                Status = a.Status, CreatedBy = a.CreatedBy, Notes = a.Notes, CreatedAt = a.CreatedAt
            });

        foreach (var e in source.Exports)
            clone.Exports.Add(new ExportRecord
            {
                ExportID = e.ExportID, OperationID = e.OperationID, OperationCode = e.OperationCode,
                DeviceID = e.DeviceID, Format = e.Format, Purpose = e.Purpose, AuthorizationID = e.AuthorizationID,
                RequestedBy = e.RequestedBy, RequestedAt = e.RequestedAt, FilePath = e.FilePath,
                FileSHA256 = e.FileSHA256, FileSizeBytes = e.FileSizeBytes,
                IncludesSynthetic = e.IncludesSynthetic, Status = e.Status
            });

        foreach (var a in source.Audit)
            clone.Audit.Add(new AuditEntry
            {
                AuditID = a.AuditID, EventType = a.EventType, EntityType = a.EntityType, EntityID = a.EntityID,
                Actor = a.Actor, Details = a.Details, CreatedAt = a.CreatedAt,
                PreviousHash = a.PreviousHash, Hash = a.Hash
            });

        return clone;
    }

    private static string ComputeManifest(DeviceDossier dossier)
    {
        var clone = Clone(dossier);
        clone.ManifestHash = "";
        clone.GeneratedAt = dossier.GeneratedAt;
        return DatabaseService.Sha256(JsonSerializer.Serialize(clone, JsonOptions));
    }

    private static bool HasPersonalData(DeviceDossier dossier)
    {
        var d = dossier.Device;
        if (!string.IsNullOrWhiteSpace(d.SubscriberName) || !string.IsNullOrWhiteSpace(d.PhoneNumber)
            || !string.IsNullOrWhiteSpace(d.Street) || !string.IsNullOrWhiteSpace(d.PostalCode))
            return true;

        return dossier.Contacts.Any(c => !string.IsNullOrWhiteSpace(c.FullName)
            || !string.IsNullOrWhiteSpace(c.NationalID) || !string.IsNullOrWhiteSpace(c.PhoneNumber)
            || !string.IsNullOrWhiteSpace(c.Email) || !string.IsNullOrWhiteSpace(c.Address));
    }

    private static string BuildHtml(DeviceDossier d, LegalAuthorization? auth, bool redacted)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang=\"fa\" dir=\"rtl\"><head><meta charset=\"utf-8\">");
        sb.AppendLine("<title>پرونده کامل دستگاه</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("body{font-family:'Segoe UI','Tahoma',sans-serif;direction:rtl;text-align:right;margin:24px;color:#1b2430}");
        sb.AppendLine("h1,h2{color:#123a63;border-bottom:2px solid #123a63;padding-bottom:6px}");
        sb.AppendLine(".card{border:1px solid #c9d3dd;border-radius:8px;padding:12px;margin:12px 0;background:#fff}");
        sb.AppendLine(".warn{background:#fff4e5;border:1px solid #e0a800;padding:10px;margin:10px 0;border-radius:6px}");
        sb.AppendLine(".danger{background:#fdecec;border:1px solid #c0392b;padding:10px;margin:10px 0;border-radius:6px}");
        sb.AppendLine("table{width:100%;border-collapse:collapse;margin:8px 0 16px}");
        sb.AppendLine("th,td{border:1px solid #b9c3cc;padding:7px;vertical-align:top;font-size:13px}");
        sb.AppendLine("th{background:#e8eef5;text-align:right}");
        sb.AppendLine("pre{white-space:pre-wrap;word-break:break-word;background:#f6f8fa;padding:8px;direction:ltr;text-align:left}");
        sb.AppendLine(".muted{color:#5b6773}code{font-family:Consolas,monospace}");
        sb.AppendLine("</style></head><body>");
        sb.AppendLine("<h1>پرونده کامل دستگاه</h1>");
        sb.AppendLine($"<div class='card'>تولید: {Html(d.GeneratedAt.ToString("yyyy-MM-dd HH:mm:ss"))} | " +
                      $"تهیه‌کننده: {Html(d.GeneratedBy)} | شناسه شناسایی: {Html(d.Device.OperationID)}<br>" +
                      $"عملیات: {Html(d.Device.OperationCode)} | IP: {Html(d.Device.IPAddress)} | پورت: {d.Device.Port} | " +
                      $"وضعیت: {Html(d.Device.ActionStatus)} | وضعیت تطبیق: {Html(d.Device.MatchStatus)} | " +
                      $"منبع: {Html(d.Device.DataSource)}</div>");

        if (redacted)
            sb.AppendLine("<div class='danger'>این خروج داده‌های شخصی/شناسایی حذف شده است. برای دسترسی به داده کامل، مجوز قانونی معتبر و جداگانه لازم است.</div>");
        if (d.ContainsSynthetic)
            sb.AppendLine("<div class='warn'>این پرونده شامل داده نمونه/مصنوعی است و برای ادله عملیاتی معتبر نیست.</div>");

        sb.AppendLine("<h2>دستگاه</h2><div class='card'><table>");
        Kv(sb, "مدل دستگاه", d.Device.DeviceModel);
        Kv(sb, "هش‌ریت", d.Device.HashRate);
        Kv(sb, "مصرف تخمینی", $"{d.Device.EstimatedConsumption:F0} وات");
        Kv(sb, "طبیعت‌موقعیت", d.Device.LocationLatitude.HasValue && d.Device.LocationLongitude.HasValue
            ? $"{d.Device.LocationLatitude:F6}, {d.Device.LocationLongitude:F6} (دقت: {d.Device.LocationAccuracy?.ToString("F1") ?? "-"})"
            : "دریافت نشده");
        Kv(sb, "استان/شهر", $"{d.Device.Province} / {d.Device.City}");
        Kv(sb, "نشانی", $"{d.Device.Street} / کدپستی: {d.Device.PostalCode}");
        Kv(sb, "مشترک/مالک", d.Device.SubscriberName);
        Kv(sb, "تلفن", d.Device.PhoneNumber);
        Kv(sb, "ISP/اپراتور", $"{d.Device.ISP} / {d.Device.OperatorName}");
        Kv(sb, "نوع شواهد/منبع/سند", $"{d.Device.EvidenceType} / {d.Device.DataSource} / {d.Device.SourceRecordId ?? "-"}");
        Kv(sb, "زمان تطبیق هویت", d.Device.SourceQueriedAt?.ToString("yyyy-MM-dd HH:mm:ss") ?? "-");
        Kv(sb, "زمان شناسایی", d.Device.DetectionTime.ToString("yyyy-MM-dd HH:mm:ss"));
        Kv(sb, "اطمینان مشاهده", $"{d.Device.Confidence:P0}");
        Kv(sb, "توضیح", d.Device.ActionNotes);
        sb.AppendLine("</table></div>");

        sb.AppendLine("<h2>دارایی/دستگاه</h2><div class='card'><table>");
        if (d.Assets.Count == 0) sb.AppendLine("<tr><td colspan='2' class='muted'>ثبت نشده.</td></tr>");
        foreach (var a in d.Assets)
        {
            sb.AppendLine($"<tr><th>مدل/سازنده</th><td>{Html(a.DeviceModel)} / {Html(a.Manufacturer ?? "-")}</td></tr>");
            Kv(sb, "سری/فریم‌ورک", $"{a.SerialNumber ?? "-"} / {a.FirmwareVersion ?? "-"}");
            Kv(sb, "پول/کیف/مک/هاستنم", $"{a.PoolAddress ?? "-"} / {a.WalletAddress ?? "-"} / {a.MacAddress ?? "-"} / {a.Hostname ?? "-"}");
            Kv(sb, "هش‌ریت/توان", $"{a.HashRate ?? "-"} / {(a.PowerWatts?.ToString("F0") ?? "-")} وات");
            Kv(sb, "منبع/سند/اعتبار", $"{a.DataSource} / {a.SourceRecordId ?? "-"} / {a.MatchStatus}");
            Kv(sb, "زمان اول/آخرین دید", $"{a.FirstSeen ?? "-"} / {a.LastSeen ?? "-"}");
        }
        sb.AppendLine("</table></div>");

        sb.AppendLine("<h2>شواهد</h2><div class='card'><table><tr><th>نوع</th><th>منبع</th><th>سند</th><th>زمان</th><th>اعتبار</th><th>مصنوعی</th><th>مقدار</th></tr>");
        if (d.Evidence.Count == 0) sb.AppendLine("<tr><td colspan='7' class='muted'>ثبت نشده.</td></tr>");
        foreach (var e in d.Evidence)
        {
            sb.AppendLine($"<tr><td>{Html(e.EvidenceType)}</td><td>{Html(e.Source)}</td><td>{Html(e.SourceRecordId ?? "-")}</td>" +
                          $"<td>{e.ObservedAt:yyyy-MM-dd HH:mm:ss}</td><td>{e.Confidence?.ToString("P0") ?? "-"}</td>" +
                          $"<td>{(e.IsSynthetic ? "بله" : "خیر")}</td><td><pre style='margin:0'>{Html(e.Value ?? e.Details ?? "-")}</pre></td></tr>");
        }
        sb.AppendLine("</table></div>");

        sb.AppendLine("<h2>مالک/تماس‌ها</h2><div class='card'><table><tr><th>نوع</th><th>نام/شناسه</th><th>تلفن/ایمیل</th><th>نشانی</th><th>منبع/سند</th><th>اعتبار</th></tr>");
        if (redacted)
            sb.AppendLine("<tr><td colspan='6' class='muted'>داده شخصی در این خروج حذف شده است.</td></tr>");
        else if (d.Contacts.Count == 0)
            sb.AppendLine("<tr><td colspan='6' class='muted'>ثبت نشده.</td></tr>");
        else
        {
            foreach (var c in d.Contacts)
                sb.AppendLine($"<tr><td>{Html(c.ContactType)}</td><td>{Html(c.FullName ?? "-")} / {Html(c.NationalID ?? "-")}</td>" +
                              $"<td>{Html(c.PhoneNumber ?? "-")} / {Html(c.Email ?? "-")}</td><td>{Html(c.Address ?? "-")}</td>" +
                              $"<td>{Html(c.Source)} / {Html(c.SourceRecordId ?? "-")}</td><td>{Html(c.MatchStatus)}</td></tr>");
        }
        sb.AppendLine("</table></div>");

        sb.AppendLine("<h2>مجوز قانونی</h2><div class='card'><table><tr><th>شماره</th><th>مرجع/نوع</th><th>محدوده</th><th>اعتبار</th><th>تأمین‌کننده</th></tr>");
        if (d.Authorizations.Count == 0) sb.AppendLine("<tr><td colspan='5' class='muted'>ثبت نشده.</td></tr>");
        foreach (var a in d.Authorizations)
            sb.AppendLine($"<tr><td>{Html(a.OrderNumber)}</td><td>{Html(a.Authority)} / {Html(a.AuthorizationType)}</td>" +
                          $"<td>{Html(a.IpScope ?? a.Region ?? "-")}</td><td>{a.Status} / {a.IssuedAt:yyyy-MM-dd} تا {a.ExpiresAt?.ToString("yyyy-MM-dd") ?? "بدون انقضا"}</td>" +
                          $"<td>{Html(a.CreatedBy)}</td></tr>");
        sb.AppendLine("</table></div>");

        sb.AppendLine("<h2>خروج‌های قبلی و ممیزی</h2><div class='card'><table><tr><th>فرمت</th><th>تاریخ</th><th>کاربر</th><th>SHA256</th></tr>");
        foreach (var e in d.Exports.TakeLast(20))
            sb.AppendLine($"<tr><td>{Html(e.Format)}</td><td>{e.RequestedAt:yyyy-MM-dd HH:mm}</td><td>{Html(e.RequestedBy)}</td><td>{Html(e.FileSHA256 ?? "-")}</td></tr>");
        if (d.Exports.Count == 0) sb.AppendLine("<tr><td colspan='4' class='muted'>ثبت نشده.</td></tr>");
        sb.AppendLine("</table></div>");

        sb.AppendLine($"<div class='card'><strong>مشخصات صحت (ManifestHash)</strong><br><code>{Html(d.ManifestHash)}</code><br>" +
                      "<span class='muted'>برای احراز صحت، این مقدار را با نسخه JSON/ZIP متناظر مقایسه کنید. " +
                      "هش فایل نهایی در لاگ خروجی ثبت شده است.</span></div>");
        sb.AppendLine("<p class='muted'>پایان پرونده — سند داخلی مجاز. داده‌های استنتاج‌نشده/تأییدنشده صریحاً به‌عنوان Unresolved یا تأییدنشده ثبت شده‌اند.</p>");
        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    private static void Kv(StringBuilder sb, string key, string? value)
    {
        sb.AppendLine($"<tr><th>{Html(key)}</th><td>{Html(value)}</td></tr>");
    }

    private static string BuildCsv(DeviceDossier d, bool redacted)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Section,RecordType,ID,Field,Value,IsSynthetic,Source,MatchStatus");
        void Row(string section, string type, string id, string field, string? value, bool synthetic, string source, string match)
        {
            sb.AppendLine(string.Join(",", Csv(section), Csv(type), Csv(id), Csv(field), Csv(value),
                Csv(synthetic ? "1" : "0"), Csv(source), Csv(match)));
        }

        var dd = d.Device;
        Row("Device", "Detection", dd.OperationID, "OperationCode", dd.OperationCode, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "IPAddress", dd.IPAddress, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "Port", dd.Port.ToString(), dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "DeviceModel", dd.DeviceModel, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "HashRate", dd.HashRate, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "EstimatedConsumption", dd.EstimatedConsumption.ToString("F0"), dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "Province", dd.Province, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "City", dd.City, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "Street", redacted ? "حذف‌شده" : dd.Street, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "PostalCode", redacted ? "حذف‌شده" : dd.PostalCode, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "SubscriberName", redacted ? "حذف‌شده" : dd.SubscriberName, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "PhoneNumber", redacted ? "حذف‌شده" : dd.PhoneNumber, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "ISP", redacted ? "حذف‌شده" : dd.ISP, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "OperatorName", redacted ? "حذف‌شده" : dd.OperatorName, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "Confidence", dd.Confidence.ToString("F2"), dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "DetectionTime", dd.DetectionTime.ToString("yyyy-MM-dd HH:mm:ss"), dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "ActionStatus", dd.ActionStatus, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "ActionNotes", dd.ActionNotes, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);
        Row("Device", "Detection", dd.OperationID, "ManifestHash", d.ManifestHash, dd.IsSynthetic, dd.DataSource, dd.MatchStatus);

        foreach (var a in d.Assets)
        {
            Row("Asset", "Asset", a.AssetID, "DeviceModel", a.DeviceModel, a.IsSynthetic, a.DataSource, a.MatchStatus);
            Row("Asset", "Asset", a.AssetID, "Manufacturer", a.Manufacturer, a.IsSynthetic, a.DataSource, a.MatchStatus);
            Row("Asset", "Asset", a.AssetID, "SerialNumber", redacted ? "حذف‌شده" : a.SerialNumber, a.IsSynthetic, a.DataSource, a.MatchStatus);
            Row("Asset", "Asset", a.AssetID, "FirmwareVersion", a.FirmwareVersion, a.IsSynthetic, a.DataSource, a.MatchStatus);
            Row("Asset", "Asset", a.AssetID, "PoolAddress", redacted ? "حذف‌شده" : a.PoolAddress, a.IsSynthetic, a.DataSource, a.MatchStatus);
            Row("Asset", "Asset", a.AssetID, "WalletAddress", redacted ? "حذف‌شده" : a.WalletAddress, a.IsSynthetic, a.DataSource, a.MatchStatus);
            Row("Asset", "Asset", a.AssetID, "MacAddress", redacted ? "حذف‌شده" : a.MacAddress, a.IsSynthetic, a.DataSource, a.MatchStatus);
            Row("Asset", "Asset", a.AssetID, "Hostname", redacted ? "حذف‌شده" : a.Hostname, a.IsSynthetic, a.DataSource, a.MatchStatus);
            Row("Asset", "Asset", a.AssetID, "HashRate", a.HashRate, a.IsSynthetic, a.DataSource, a.MatchStatus);
            Row("Asset", "Asset", a.AssetID, "PowerWatts", a.PowerWatts?.ToString("F0"), a.IsSynthetic, a.DataSource, a.MatchStatus);
            Row("Asset", "Asset", a.AssetID, "SourceRecordId", a.SourceRecordId, a.IsSynthetic, a.DataSource, a.MatchStatus);
        }

        foreach (var e in d.Evidence)
            Row("Evidence", "Evidence", e.EvidenceID, e.EvidenceType, e.Value ?? e.Details, e.IsSynthetic, e.Source, e.MatchStatus);

        foreach (var c in d.Contacts)
        {
            Row("Contact", "Contact", c.ContactID, "ContactType", c.ContactType, c.IsSynthetic, c.Source, c.MatchStatus);
            Row("Contact", "Contact", c.ContactID, "FullName", redacted ? "حذف‌شده" : c.FullName, c.IsSynthetic, c.Source, c.MatchStatus);
            Row("Contact", "Contact", c.ContactID, "NationalID", redacted ? "حذف‌شده" : c.NationalID, c.IsSynthetic, c.Source, c.MatchStatus);
            Row("Contact", "Contact", c.ContactID, "PhoneNumber", redacted ? "حذف‌شده" : c.PhoneNumber, c.IsSynthetic, c.Source, c.MatchStatus);
            Row("Contact", "Contact", c.ContactID, "Email", redacted ? "حذف‌شده" : c.Email, c.IsSynthetic, c.Source, c.MatchStatus);
            Row("Contact", "Contact", c.ContactID, "Address", redacted ? "حذف‌شده" : c.Address, c.IsSynthetic, c.Source, c.MatchStatus);
            Row("Contact", "Contact", c.ContactID, "SourceRecordId", c.SourceRecordId, c.IsSynthetic, c.Source, c.MatchStatus);
        }

        foreach (var a in d.Authorizations)
        {
            Row("Authorization", "LegalAuthorization", a.AuthorizationID, "OrderNumber", a.OrderNumber, false, "Legal", a.Status);
            Row("Authorization", "LegalAuthorization", a.AuthorizationID, "Authority", a.Authority, false, "Legal", a.Status);
            Row("Authorization", "LegalAuthorization", a.AuthorizationID, "IpScope", a.IpScope, false, "Legal", a.Status);
            Row("Authorization", "LegalAuthorization", a.AuthorizationID, "ExpiresAt", a.ExpiresAt?.ToString("yyyy-MM-dd HH:mm:ss"), false, "Legal", a.Status);
        }

        foreach (var e in d.Exports)
            Row("Export", "ExportLog", e.ExportID, "Format", e.Format, e.IncludesSynthetic, "System", e.Status);

        return sb.ToString();
    }

    private static string Csv(string? s)
    {
        s ??= "";
        return s.Contains(',') || s.Contains('"') || s.Contains('\n') || s.Contains('\r')
            ? "\"" + s.Replace("\"", "\"\"") + "\""
            : s;
    }

    private static string Html(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "—";
        return System.Net.WebUtility.HtmlEncode(s);
    }
}
