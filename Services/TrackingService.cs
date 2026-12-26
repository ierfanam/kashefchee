using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using GovernmentMiningApp.Models;
using GovernmentMiningApp.Services.OfficialData;

namespace GovernmentMiningApp.Services;

/// <summary>
/// Authorized network observation service. Only explicitly supplied targets are
/// probed. A TCP open port is an observation, not proof of device model, power,
/// operator or subscriber identity. Identity/owner data is accepted only from a
/// configured official source and is stored with its provenance.
/// </summary>
public sealed class TrackingService
{
    private readonly DatabaseService _db;
    private readonly IOfficialIdentitySource _identitySource;

    public static readonly int[] MinerPorts =
    {
        3333, 4028, 4444, 5555, 7777, 8008, 8080, 8333, 8443, 8545,
        8888, 9332, 9333, 9999, 14433, 14444, 18080, 19332, 19333
    };

    public event EventHandler<ScanProgressEventArgs>? ProgressChanged;

    public TrackingService(DatabaseService db, IOfficialIdentitySource? identitySource = null)
    {
        _db = db;
        _identitySource = identitySource ?? new UnconfiguredOfficialIdentitySource();
    }

    public string IdentitySourceName => _identitySource.SourceName;
    public bool IdentitySourceConfigured => _identitySource.IsConfigured;

    public async Task<List<DetectedDevice>> RunAuthorizedScanAsync(
        string operationCode,
        string region,
        IReadOnlyList<string> targetIps,
        IReadOnlyList<int> ports,
        string authorizedBy,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(operationCode))
            throw new ArgumentException("کد عملیاتی الزامی است.");
        if (!AppSession.IsAuthenticated)
            throw new UnauthorizedAccessException("اسکن فقط برای کاربر احراز‌شده مجاز است.");
        if (targetIps.Count == 0)
            throw new ArgumentException("لیست IP هدف خالی است.");

        var start = DateTime.Now;
        var found = new List<DetectedDevice>();
        var portsToUse = ports.Count > 0 ? ports.ToArray() : MinerPorts;
        var total = targetIps.Count * portsToUse.Length;
        var scanned = 0;

        foreach (var raw in targetIps)
        {
            ct.ThrowIfCancellationRequested();
            if (!IPAddress.TryParse(raw.Trim(), out var parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
            {
                scanned += portsToUse.Length;
                Report(scanned, total, found.Count, $"نشانی نامعتبر: {raw}");
                continue;
            }

            foreach (var port in portsToUse)
            {
                ct.ThrowIfCancellationRequested();
                scanned++;
                if (!await IsPortOpenAsync(parsed, port, 600, ct))
                {
                    Report(scanned, total, found.Count, $"بررسی {parsed}:{port}");
                    continue;
                }

                var observedAt = DateTime.UtcNow;
                var banner = await TryReadBannerAsync(parsed, port, 450, ct);
                var detection = BuildObservation(operationCode, region, parsed, port, authorizedBy, banner);

                if (_identitySource.IsConfigured)
                {
                    var identity = await _identitySource.ResolveAsync(parsed.ToString(), observedAt, operationCode, ct);
                    if (identity != null)
                        ApplyIdentity(detection, identity, authorizedBy);
                    else
                        detection.ActionNotes += " منبع رسمی هویت برای این نشانی پاسخ نداد؛ هویت استنتاج نشد.";
                }
                else
                {
                    detection.DataSource = "NotConfigured";
                    detection.ActionNotes += " منبع رسمی هویت پیکربندی نشده است؛ هیچ اطلاعات هویتی استنتاج یا تولید نشد.";
                }

                _db.SaveDetection(detection);
                found.Add(detection);

                if (banner.Length > 0)
                {
                    _db.AddEvidence(new EvidenceRecord
                    {
                        OperationID = detection.OperationID,
                        EvidenceType = "PortBanner",
                        IPAddress = detection.IPAddress,
                        Port = port,
                        Value = banner,
                        Details = $"{{\"family\":\"IPv4\",\"port\":{port},\"bytes\":{banner.Length}}}",
                        Source = "NetworkProbe",
                        SourceRecordId = null,
                        ObservedAt = observedAt,
                        CapturedBy = authorizedBy,
                        Confidence = 1,
                        MatchStatus = "Observation",
                        IsSynthetic = false,
                        Notes = "توپ‌لیت اولیه سرویس؛ بدون فرض مربوط به مدل دستگاه."
                    });
                }

                _db.AddEvidence(new EvidenceRecord
                {
                    OperationID = detection.OperationID,
                    EvidenceType = "TcpObservation",
                    IPAddress = detection.IPAddress,
                    Port = port,
                    Value = "connection established",
                    Details = $"{{\"ip\":\"{detection.IPAddress}\",\"port\":{port},\"observedUtc\":\"{observedAt:O}\"}}",
                    Source = "NetworkProbe",
                    SourceRecordId = null,
                    ObservedAt = observedAt,
                    CapturedBy = authorizedBy,
                    Confidence = 1,
                    MatchStatus = "Observation",
                    IsSynthetic = false,
                    Notes = "مشاهده وضعیت اتصال؛ تضمین‌کننده مدل/توان/هویت نیست."
                });

                Report(scanned, total, found.Count, $"مشاهده واقعی {parsed}:{port}");
            }
        }

        _db.SaveScanHistory(operationCode, "AuthorizedScan", start, DateTime.Now, total, found.Count,
            $"مجازکننده: {authorizedBy} | منطقه: {region} | منبع هویت: {_identitySource.SourceName} | پیکربندی: {_identitySource.IsConfigured}");

        _db.AddAudit(new AuditEntry
        {
            EventType = "AuthorizedScanCompleted",
            EntityType = "Operation",
            EntityID = operationCode,
            Actor = authorizedBy,
            Details = $"پرسش: {total} | یافته: {found.Count} | منبع هویت: {_identitySource.SourceName}"
        });

        Report(100, 100, found.Count, "اسکن تکمیل شد");
        return found;
    }

    public async Task<List<DetectedDevice>> QuickLocalProbeAsync(string operationCode, string region, CancellationToken ct = default)
    {
        if (!AppSession.IsAuthenticated)
            throw new UnauthorizedAccessException("پروب محلی فقط برای کاربر احراز‌شده مجاز است.");

        var localIps = GetLocalIpv4Addresses();
        if (localIps.Count == 0) localIps.Add("127.0.0.1");
        var ports = new[] { 3333, 4028, 8333, 9332, 8080 };
        return await RunAuthorizedScanAsync(operationCode, region, localIps, ports,
            AppSession.CurrentUser?.FullName ?? "سیستم", ct);
    }

    private static DetectedDevice BuildObservation(
        string opCode,
        string region,
        IPAddress ip,
        int port,
        string authorizedBy,
        string banner)
    {
        return new DetectedDevice
        {
            OperationID = Guid.NewGuid().ToString("N"),
            OperationCode = opCode,
            IPAddress = ip.ToString(),
            Port = port,
            Province = "",
            City = "",
            Street = "",
            PostalCode = "",
            SubscriberName = "",
            PhoneNumber = "",
            ISP = "",
            OperatorName = "",
            DeviceModel = "تأیید نشده",
            HashRate = "تأیید نشده",
            EstimatedConsumption = 0,
            DetectionTime = DateTime.Now,
            ActionStatus = "منتظر‌دستورالعمل",
            Confidence = 1,
            EvidenceType = "NetworkObservation",
            DataSource = "NetworkProbe",
            MatchStatus = "Unresolved",
            IsSynthetic = false,
            CreatedBy = authorizedBy,
            ActionNotes = string.IsNullOrWhiteSpace(region)
                ? $"اتصال TCP روی {ip}:{port} مشاهده شد. این مشاهده به‌تنهایی مدل دستگاه، توان، مالک یا نشانی را اثبات نمی‌کند."
                : $"اتصال TCP روی {ip}:{port} در منطقه {region} مشاهده شد. این مشاهده به‌تنهایی مدل دستگاه، توان، مالک یا نشانی را اثبات نمی‌کند."
        };
    }

    private void ApplyIdentity(DetectedDevice detection, OfficialIdentityRecord identity, string authorizedBy)
        => IdentityApplier.Apply(_db, detection, identity, _identitySource.SourceName, authorizedBy);

    private static async Task<string> TryReadBannerAsync(IPAddress ip, int port, int timeoutMs, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(timeoutMs);
            await client.ConnectAsync(ip, port, linked.Token);
            client.ReceiveTimeout = timeoutMs;
            var buffer = new byte[1024];
            var received = await client.Client.ReceiveAsync(buffer, SocketFlags.None, linked.Token);
            if (received <= 0) return "";
            var text = Encoding.UTF8.GetString(buffer, 0, received);
            var clean = text.Trim().Replace("\r", " ").Replace("\n", " ");
            return clean[..Math.Min(500, clean.Length)];
        }
        catch
        {
            return "";
        }
    }

    private static async Task<bool> IsPortOpenAsync(IPAddress address, int port, int timeoutMs, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(timeoutMs);
            await client.ConnectAsync(address, port, timeout.Token);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }

    private static List<string> GetLocalIpv4Addresses()
    {
        var list = new List<string>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var s = ua.Address.ToString();
                    if (!list.Contains(s)) list.Add(s);
                }
            }
        }
        catch { /* ignore */ }
        return list;
    }

    private void Report(int current, int total, int found, string message)
    {
        var pct = total <= 0 ? 0 : (int)Math.Min(100, current * 100.0 / total);
        ProgressChanged?.Invoke(this, new ScanProgressEventArgs
        {
            Percent = pct,
            Message = message,
            Found = found,
            Scanned = current
        });
    }
}
