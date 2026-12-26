using System.Text;
using GovernmentMiningApp.Models;

namespace GovernmentMiningApp.Services;

public sealed class ReportService
{
    private readonly DatabaseService _db;

    public ReportService(DatabaseService db) => _db = db;

    public string GenerateTextReport(string? operationCode, string generatedBy)
    {
        var reportsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Reports");
        Directory.CreateDirectory(reportsDir);
        var path = Path.Combine(reportsDir, $"Report_{DateTime.Now:yyyyMMdd_HHmmss}.txt");

        var detections = _db.GetDetections(operationCode);
        var ops = _db.GetOperations();
        if (!string.IsNullOrWhiteSpace(operationCode))
            ops = ops.Where(o => o.OperationCode == operationCode).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("════════════════════════════════════════════════════════════════");
        sb.AppendLine("  گزارش رسمی — برنامه قانونی و مجوزدار سفارشی دولت");
        sb.AppendLine("  سیستم مدیریت عملیات ردیابی دستگاه‌های ماینر");
        sb.AppendLine("════════════════════════════════════════════════════════════════");
        sb.AppendLine($"تاریخ تولید: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"تهیه‌کننده: {generatedBy}");
        sb.AppendLine($"کد عملیاتی فیلتر: {(string.IsNullOrWhiteSpace(operationCode) ? "همه" : operationCode)}");
        sb.AppendLine();

        sb.AppendLine("── عملیات‌ها ──");
        foreach (var o in ops)
        {
            sb.AppendLine($"  [{o.OperationCode}] {o.Region} | {o.Status} | مجاز: {o.AuthorizedBy}");
            sb.AppendLine($"     شروع: {o.StartTime:yyyy-MM-dd HH:mm} | شناسایی: {o.DetectionCount} | مصرف ثبت‌شده: {o.TotalConsumption:F0} W");
        }
        sb.AppendLine();

        sb.AppendLine("── دستگاه‌های شناسایی‌شده ──");
        sb.AppendLine($"تعداد کل: {detections.Count}");
        sb.AppendLine($"مصرف تخمینی کل: {detections.Sum(d => d.EstimatedConsumption):F0} وات ({detections.Sum(d => d.EstimatedConsumption) / 1000.0:F2} کیلووات)");
        sb.AppendLine();

        foreach (var d in detections)
        {
            sb.AppendLine($"• {d.IPAddress}:{d.Port}");
            sb.AppendLine($"  نوع شواهد: {d.EvidenceType} | منبع داده: {d.DataSource} | وضعیت تطبیق: {d.MatchStatus}");
            sb.AppendLine($"  مدل: {d.DeviceModel} | هش‌ریت: {d.HashRate} | توان: {d.EstimatedConsumption:F0} W");
            sb.AppendLine($"  استان/شهر/نشانی: {d.Province} / {d.City} / {d.Street} | کدپستی: {d.PostalCode}");
            sb.AppendLine($"  مشترک/مالک: {d.SubscriberName} | تلفن: {d.PhoneNumber} | ISP: {d.ISP} / {d.OperatorName}");
            sb.AppendLine($"  وضعیت اقدام: {d.ActionStatus} | اطمینان مشاهده: {d.Confidence:P0} | مصنوعی: {(d.IsSynthetic ? "بله" : "خیر")}");
            sb.AppendLine($"  زمان شناسایی: {d.DetectionTime:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"  توضیح: {d.ActionNotes}");
            sb.AppendLine();
        }

        sb.AppendLine("── آمار منطقه‌ای ──");
        foreach (var (prov, count, power) in _db.GetRegionalStats())
            sb.AppendLine($"  {prov}: {count} دستگاه — {power:F0} وات");

        sb.AppendLine();
        sb.AppendLine("── هشدار اعتبار ──");
        sb.AppendLine("وجود پورت باز یا پاسخ شبکه به‌تنهایی اثبات‌کننده مدل دستگاه، توان مصرفی، هویت مشترک، نشانی یا شماره تلفن نیست.");
        sb.AppendLine("این موارد فقط در صورت ثبت منبع رسمی و مجاز (با شناسه سند) یا شاهد/حکم قانونی معتبرند.");
        sb.AppendLine("════════════════════════════════════════════════════════════════");
        sb.AppendLine("پایان گزارش — سند داخلی مجاز");

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        _db.SaveReportMeta(Guid.NewGuid().ToString("N"), operationCode, "Text", generatedBy, path,
            detections.Count, detections.Sum(d => d.EstimatedConsumption));
        return path;
    }

    public string ExportCsv(string? operationCode, string generatedBy)
    {
        var reportsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Reports");
        Directory.CreateDirectory(reportsDir);
        var path = Path.Combine(reportsDir, $"Export_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        var detections = _db.GetDetections(operationCode);

        var sb = new StringBuilder();
        sb.AppendLine("OperationID,OperationCode,IP,Port,EvidenceType,DataSource,MatchStatus,Model,HashRate,PowerW,Province,City,Street,PostalCode,Subscriber,Phone,ISP,Operator,Status,Confidence,Synthetic,DetectionTime");
        foreach (var d in detections)
        {
            sb.AppendLine(string.Join(",",
                Csv(d.OperationID), Csv(d.OperationCode), Csv(d.IPAddress), d.Port, Csv(d.EvidenceType),
                Csv(d.DataSource), Csv(d.MatchStatus), Csv(d.DeviceModel), Csv(d.HashRate),
                d.EstimatedConsumption.ToString("F0"), Csv(d.Province), Csv(d.City), Csv(d.Street),
                Csv(d.PostalCode), Csv(d.SubscriberName), Csv(d.PhoneNumber), Csv(d.ISP),
                Csv(d.OperatorName), Csv(d.ActionStatus), d.Confidence.ToString("F2"),
                d.IsSynthetic ? "1" : "0", Csv(d.DetectionTime.ToString("yyyy-MM-dd HH:mm:ss"))));
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        _db.SaveReportMeta(Guid.NewGuid().ToString("N"), operationCode, "CSV", generatedBy, path,
            detections.Count, detections.Sum(d => d.EstimatedConsumption));
        return path;
    }

    private static string Csv(string? s)
    {
        s ??= "";
        if (s.Contains(',') || s.Contains('"') || s.Contains('\n') || s.Contains('\r'))
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }
}
