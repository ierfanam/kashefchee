using System.Text;
using System.Text.Json;
using GovernmentMiningApp.Models;
using GovernmentMiningApp.Services;
using GovernmentMiningApp.Ui;

#pragma warning disable CS8618, CS8602
namespace GovernmentMiningApp.Forms;

public sealed class EvidenceForm : Form
{
    private readonly DatabaseService _db;
    private DataGridView _grid;
    private ComboBox _opFilter;
    private Label _statusLabel;

    public EvidenceForm(DatabaseService db, string? operationId = null)
    {
        _db = db;
        Text = "شواهد و منابع — ثبت و وارد کردن";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(950, 650);
        ClientSize = new Size(1200, 800);
        BackColor = UiTheme.Surface;
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        Font = UiTheme.BodyFont;

        BuildUi();
        if (!string.IsNullOrWhiteSpace(operationId))
        {
            var op = _db.GetDetection(operationId)?.OperationCode;
            if (op != null)
            {
                for (var i = 0; i < _opFilter.Items.Count; i++)
                    if (Convert.ToString(_opFilter.Items[i]) == op)
                    {
                        _opFilter.SelectedIndex = i;
                        break;
                    }
            }
        }

        LoadAll();
    }

    private void BuildUi()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = UiTheme.Primary };
        var title = new Label
        {
            Text = "شواهد و منابع",
            Dock = DockStyle.Fill,
            ForeColor = Color.White,
            Font = UiTheme.TitleFont,
            TextAlign = ContentAlignment.MiddleRight,
            Padding = new Padding(12, 0, 16, 0)
        };
        top.Controls.Add(title);

        var bar = new Panel { Dock = DockStyle.Top, Height = 44 };
        _opFilter = new ComboBox { Width = 260, Left = 16, Top = 8, DropDownStyle = ComboBoxStyle.DropDownList };
        _opFilter.Items.Add("همه عملیات");
        foreach (var o in _db.GetOperations()) _opFilter.Items.Add(o.OperationCode);
        _opFilter.SelectedIndex = 0;
        _opFilter.SelectedIndexChanged += (_, _) => LoadAll();

        var refresh = new Button { Text = "بازنشانی", Width = 110, Height = 34, Left = 290, Top = 6 };
        var add = new Button { Text = "افزودن شاهد", Width = 140, Height = 34, Left = 410, Top = 6 };
        var import = new Button { Text = "وارد کردن فایل", Width = 150, Height = 34, Left = 560, Top = 6 };
        var details = new Button { Text = "جزئیات", Width = 110, Height = 34, Left = 720, Top = 6 };
        UiTheme.StyleSecondaryButton(refresh);
        UiTheme.StylePrimaryButton(add);
        UiTheme.StyleSecondaryButton(import);
        UiTheme.StyleSecondaryButton(details);

        refresh.Click += (_, _) => LoadAll();
        add.Click += (_, _) => AddEvidenceDialog();
        import.Click += (_, _) => ImportDialog();
        details.Click += (_, _) => ShowDetails();

        bar.Controls.AddRange(new Control[] { details, import, add, refresh, _opFilter });
        Controls.Add(bar);
        Controls.Add(top);

        _grid = new DataGridView { Dock = DockStyle.Fill };
        UiTheme.StyleDataGrid(_grid);
        foreach (var c in new[] { "ID", "OperationCode", "IPAddress", "Port", "EvidenceType", "Source", "SourceRecordId", "ObservedAt", "CapturedBy", "Confidence", "MatchStatus", "IsSynthetic", "Value" })
            _grid.Columns.Add(c, c);
        _grid.Columns[0].Visible = false;
        _grid.Columns["Value"].Width = 360;
        _grid.SelectionChanged += (_, _) => { };
        _grid.CellDoubleClick += (_, _) => ShowDetails();

        _statusLabel = new Label
        {
            Name = "StatusLabel",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            Padding = new Padding(10, 0, 10, 0),
            ForeColor = Color.LimeGreen,
            Text = "✓ سامانه آماده است"
        };
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 28, BackColor = Color.FromArgb(40, 45, 50) };
        bottom.Controls.Add(_statusLabel);
        Controls.Add(bottom);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        root.Controls.Add(_grid, 0, 0);
        root.Controls.Add(_statusLabel, 0, 1);
        Controls.Add(root);
    }

    private void LoadAll()
    {
        if (_grid.IsDisposed) return;
        _grid.Rows.Clear();
        var op = _opFilter.SelectedItem?.ToString();
        if (op == "همه عملیات") op = null;

        var detections = _db.GetDetections(op);
        var byId = detections.ToDictionary(d => d.OperationID, d => d);
        foreach (var e in _db.GetEvidence())
        {
            if (op != null && !byId.ContainsKey(e.OperationID)) continue;
            var d = byId.GetValueOrDefault(e.OperationID);
            _grid.Rows.Add(e.EvidenceID, d?.OperationCode ?? "", e.IPAddress ?? "", e.Port?.ToString() ?? "",
                e.EvidenceType, e.Source, e.SourceRecordId ?? "", e.ObservedAt.ToString("yyyy-MM-dd HH:mm:ss"),
                e.CapturedBy, e.Confidence?.ToString("P0") ?? "-", e.MatchStatus, e.IsSynthetic ? "بله" : "خیر",
                e.Value ?? e.Details ?? "");
        }
        _statusLabel.Text = $"✓ شاهدها: {_grid.Rows.Count}";
    }

    private void ShowDetails()
    {
        if (_grid.CurrentRow == null) return;
        var id = _grid.CurrentRow.Cells[0].Value?.ToString();
        if (string.IsNullOrEmpty(id)) return;
        var e = _db.GetEvidence().FirstOrDefault(x => x.EvidenceID == id);
        if (e == null) return;

        using var dlg = new Form
        {
            Text = "جزئیات شاهد",
            ClientSize = new Size(820, 620),
            StartPosition = FormStartPosition.CenterParent,
            RightToLeft = RightToLeft.Yes,
            FormBorderStyle = FormBorderStyle.Sizable,
            MinimumSize = new Size(700, 500)
        };

        var text = new StringBuilder();
        text.AppendLine($"شاهد: {e.EvidenceID}");
        text.AppendLine($"عملیات/شناسه: {e.OperationID}");
        text.AppendLine($"نوع: {e.EvidenceType}");
        text.AppendLine($"منبع/سند: {e.Source} / {e.SourceRecordId ?? "-"}");
        text.AppendLine($"زمان/بازیاب: {e.ObservedAt:yyyy-MM-dd HH:mm:ss} / {e.CapturedBy}");
        text.AppendLine($"اعتبار/تطبیق/مصنوعی: {e.Confidence?.ToString("P0") ?? "-"} / {e.MatchStatus} / {(e.IsSynthetic ? "بله" : "خیر")}");
        text.AppendLine($"SHA256 محتوا: {e.ContentSHA256 ?? "-"}");
        text.AppendLine();
        text.AppendLine("— مقدار —");
        text.AppendLine(e.Value ?? "");
        text.AppendLine();
        text.AppendLine("— جزئیات —");
        text.AppendLine(e.Details ?? "");
        text.AppendLine();
        text.AppendLine("— یادداشت —");
        text.AppendLine(e.Notes ?? "");

        var box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = text.ToString() };
        var ok = new Button { Text = "بستن", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 36 };
        dlg.Controls.Add(box);
        dlg.Controls.Add(ok);
        dlg.AcceptButton = ok;
        dlg.ShowDialog(this);
    }

    private void AddEvidenceDialog()
    {
        using var dlg = new Form
        {
            Text = "افزودن شاهد",
            ClientSize = new Size(860, 760),
            StartPosition = FormStartPosition.CenterParent,
            RightToLeft = RightToLeft.Yes,
            RightToLeftLayout = true,
            FormBorderStyle = FormBorderStyle.Sizable,
            MinimumSize = new Size(800, 700)
        };

        var fields = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 14, Padding = new Padding(12) };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 12; i++) fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
        fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));

        int r = 0;
        void Row(string label, Control control, int height = 36)
        {
            if (height != 36)
            {
                fields.RowStyles[r] = new RowStyle(SizeType.Absolute, height);
            }
            fields.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(0, 0, 8, 0) }, 0, r);
            fields.Controls.Add(control, 1, r);
            r++;
        }

        var operation = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        var idByText = new Dictionary<string, string>();
        foreach (var d in _db.GetDetections())
        {
            var text = $"{d.IPAddress}:{d.Port} | {d.OperationCode} | {d.DetectionTime:yyyy-MM-dd HH:mm}";
            idByText[text] = d.OperationID;
            operation.Items.Add(text);
        }
        if (operation.Items.Count > 0) operation.SelectedIndex = 0;

        var type = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        type.Items.AddRange(new object[] { "TcpObservation", "PortObservation", "PortBanner", "OfficialIdentity", "Geolocation", "ISPLookup", "Document", "FieldInspection", "Other" });
        type.SelectedIndex = 0;

        var ip = new TextBox { Dock = DockStyle.Fill };
        var port = new NumericUpDown { Dock = DockStyle.Fill, Minimum = 0, Maximum = 65535, Value = 3333 };

        var value = new TextBox { Dock = DockStyle.Fill, Multiline = true };
        var details = new TextBox { Dock = DockStyle.Fill, Multiline = true };

        var source = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        source.Items.AddRange(new object[] { "ManualEntry", "NetworkProbe", "OfficialFile", "CourtOrder", "FieldInvestigation", "DocumentImport", "Other" });
        source.SelectedIndex = 0;

        var sourceRecordId = new TextBox { Dock = DockStyle.Fill };
        var observed = new DateTimePicker { Dock = DockStyle.Fill, Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd HH:mm:ss" };
        observed.Value = DateTime.Now;
        var confidence = new NumericUpDown { Dock = DockStyle.Fill, Minimum = 0, Maximum = 1, DecimalPlaces = 2, Value = 1m };
        var match = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        match.Items.AddRange(new object[] { "Observation", "Matched", "Unresolved", "Synthetic" });
        match.SelectedIndex = 0;
        var synthetic = new CheckBox { Text = "داده نمونه/مصنوعی (برای ادله معتبر نیست)", AutoSize = true, Dock = DockStyle.Fill };
        var notes = new TextBox { Dock = DockStyle.Fill, Multiline = true };

        Row("کد شناسایی", operation);
        Row("نوع شاهد", type);
        Row("IP", ip);
        Row("پورت", port);
        Row("مقدار", value, 100);
        Row("جزئیات (JSON/متن)", details, 100);
        Row("منبع", source);
        Row("شناسه منبع", sourceRecordId);
        Row("زمان مشاهده", observed);
        Row("اطمینان", confidence);
        Row("وضعیت تطبیق", match);
        Row("مصنوعی", synthetic);
        Row("یادداشت", notes, 100);

        var ok = new Button { Text = "ذخیره", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 40 };
        UiTheme.StylePrimaryButton(ok);
        dlg.Controls.Add(ok);
        dlg.Controls.Add(fields);
        dlg.AcceptButton = ok;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (!idByText.TryGetValue(operation.Text, out var opId))
        {
            MessageBox.Show("یک شناسایی را انتخاب کنید.", "توجه");
            return;
        }

        try
        {
            var e = new EvidenceRecord
            {
                OperationID = opId,
                EvidenceType = type.Text,
                IPAddress = ip.Text.Trim(),
                Port = (int)port.Value,
                Value = value.Text,
                Details = details.Text,
                Source = source.Text,
                SourceRecordId = sourceRecordId.Text.Trim(),
                ObservedAt = observed.Value,
                CapturedBy = AppSession.CurrentUser?.FullName ?? "سیستم",
                Confidence = (double)confidence.Value,
                MatchStatus = match.Text,
                IsSynthetic = synthetic.Checked,
                Notes = notes.Text.Trim()
            };
            _db.AddEvidence(e);
            _db.AddAudit(new AuditEntry
            {
                EventType = "EvidenceAdded",
                EntityType = "Evidence",
                EntityID = e.EvidenceID,
                Actor = AppSession.CurrentUser?.FullName ?? "سیستم",
                Details = $"type={e.EvidenceType} | source={e.Source} | op={opId} | synthetic={e.IsSynthetic}"
            });
            LoadAll();
            MessageBox.Show("شاهد ذخیره شد.", "موفق", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("خطا در ذخیره شاهد: " + ex.Message, "خطا", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ImportDialog()
    {
        using var dlg = new Form
        {
            Text = "وارد کردن شاهد از فایل",
            ClientSize = new Size(720, 360),
            StartPosition = FormStartPosition.CenterParent,
            RightToLeft = RightToLeft.Yes,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false
        };

        var path = new TextBox { Dock = DockStyle.Top, Height = 32 };
        var browse = new Button { Text = "جستجو", Dock = DockStyle.Top, Height = 34 };
        var source = new TextBox { Dock = DockStyle.Top, Height = 32, PlaceholderText = "نام منبع رسمی (ضروری)" };
        var manifest = new TextBox { Dock = DockStyle.Top, Height = 32, PlaceholderText = "شناسه خام/مانیفست (اختیاری)" };
        var observed = new DateTimePicker { Dock = DockStyle.Top, Height = 34, Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd HH:mm:ss" };
        observed.Value = DateTime.Now;
        var synthetic = new CheckBox { Text = "همه ردیف‌ها داده نمونه/مصنوعی هستند", AutoSize = true, Dock = DockStyle.Top };
        var note = new Label
        {
            Dock = DockStyle.Top,
            Height = 50,
            ForeColor = UiTheme.Danger,
            Text = "فایل JSON (با آرایه records) یا CSV با سرستون‌ها پشتیبانی می‌شود. هر ردیف باید OperationID یا IP+پورت مرتبط با یک شناسایی موجود داشته باشد."
        };

        var ok = new Button { Text = "وارد کردن", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 40 };
        UiTheme.StylePrimaryButton(ok);
        dlg.Controls.Add(ok);
        dlg.Controls.Add(note);
        dlg.Controls.Add(synthetic);
        dlg.Controls.Add(observed);
        dlg.Controls.Add(manifest);
        dlg.Controls.Add(source);
        dlg.Controls.Add(browse);
        dlg.Controls.Add(path);
        dlg.AcceptButton = ok;

        browse.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog { Filter = "فایل‌های شاهد (JSON/CSV)|*.json;*.csv|همه فایلها|*.*" };
            if (ofd.ShowDialog(this) == DialogResult.OK) path.Text = ofd.FileName;
        };

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (!File.Exists(path.Text))
        {
            MessageBox.Show("فایل یافت نشد.", "توجه");
            return;
        }
        if (string.IsNullOrWhiteSpace(source.Text))
        {
            MessageBox.Show("نام منبع رسمی الزامی است.", "توجه");
            return;
        }

        try
        {
            var result = ImportFile(path.Text, source.Text.Trim(), manifest.Text.Trim(), observed.Value, synthetic.Checked);
            LoadAll();
            MessageBox.Show(result, "وارد کردن", MessageBoxButtons.OK,
                result.Contains("خطا") ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("خطا در وارد کردن: " + ex.Message, "خطا", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private string ImportFile(string path, string sourceName, string manifestId, DateTime defaultObserved, bool defaultSynthetic)
    {
        var text = File.ReadAllText(path);
        List<Dictionary<string, string>> rows;
        try
        {
            rows = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? ParseJson(text) : ParseCsv(text);
        }
        catch (Exception ex)
        {
            return "فایل قابل تفسیر نیست: " + ex.Message;
        }

        var added = 0;
        var errors = new List<string>();
        foreach (var row in rows)
        {
            try
            {
                var opId = Get(row, "operationId", "OperationID", "operation_id");
                if (string.IsNullOrWhiteSpace(opId))
                {
                    var ip = Get(row, "ipAddress", "IP", "ip");
                    var portText = Get(row, "port", "Port");
                    var port = int.TryParse(portText, out var p) ? p : 0;
                    if (string.IsNullOrWhiteSpace(ip))
                        throw new InvalidOperationException("ردیف بدون OperationID و IP است.");

                    var opCode = _opFilter.SelectedItem?.ToString();
                    if (opCode == "همه عملیات") opCode = null;
                    var match = _db.GetDetections(opCode).FirstOrDefault(d =>
                        string.Equals(d.IPAddress, ip, StringComparison.OrdinalIgnoreCase) && (port == 0 || d.Port == port));
                    if (match == null)
                        throw new InvalidOperationException($"هیچ شناسایی با IP/پورت {ip}:{port} یافت نشد.");
                    opId = match.OperationID;
                }

                var e = new EvidenceRecord
                {
                    OperationID = opId,
                    EvidenceType = Get(row, "evidenceType", "EvidenceType", "type") is { Length: > 0 } t ? t : "ImportedEvidence",
                    IPAddress = Get(row, "ipAddress", "IP", "ip"),
                    Port = int.TryParse(Get(row, "port", "Port"), out var p2) ? p2 : null,
                    Value = Get(row, "value", "Value"),
                    Details = Get(row, "details", "Details"),
                    Source = Get(row, "source", "Source") is { Length: > 0 } s ? s : sourceName,
                    SourceRecordId = Get(row, "sourceRecordId", "SourceRecordId", "source_record_id") is { Length: > 0 } srid ? srid : manifestId,
                    ObservedAt = ParseDate(Get(row, "observedAt", "ObservedAt", "observed_at")) ?? defaultObserved,
                    CapturedBy = Get(row, "capturedBy", "CapturedBy") ?? AppSession.CurrentUser?.FullName ?? "واردکننده فایل",
                    Confidence = Get(row, "confidence", "Confidence") is { Length: > 0 } c && double.TryParse(c, out var cd) ? cd : null,
                    MatchStatus = Get(row, "matchStatus", "MatchStatus") is { Length: > 0 } ms ? ms : "Unresolved",
                    IsSynthetic = ParseBool(Get(row, "isSynthetic", "IsSynthetic")) || defaultSynthetic,
                    ContentSHA256 = null,
                    Notes = Get(row, "notes", "Notes")
                };
                _db.AddEvidence(e);
                added++;
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
            }
        }

        _db.AddAudit(new AuditEntry
        {
            EventType = "EvidenceImported",
            EntityType = "Import",
            EntityID = Path.GetFileName(path),
            Actor = AppSession.CurrentUser?.FullName ?? "سیستم",
            Details = $"source={sourceName} | manifest={manifestId} | added={added} | errors={errors.Count}"
        });

        return $"{added} شاهد اضافه شد.{Environment.NewLine}{(errors.Count > 0 ? "خطاها:" + Environment.NewLine + string.Join(Environment.NewLine, errors.Take(20)) : "")}";
    }

    private static List<Dictionary<string, string>> ParseJson(string text)
    {
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("records", out var records))
            root = records;
        if (root.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("آرایه یا کلید «records» یافت نشد.");

        var result = new List<Dictionary<string, string>>();
        foreach (var item in root.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in item.EnumerateObject())
                row[prop.Name] = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() ?? "" : prop.Value.ToString() ?? "";
            result.Add(row);
        }
        return result;
    }

    private static List<Dictionary<string, string>> ParseCsv(string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else inQuotes = false;
                }
                else cell.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') { row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = new List<string>(); }
            else cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }

        if (rows.Count == 0) return new List<Dictionary<string, string>>();
        var headers = rows[0].Select(h => h.Trim()).ToList();
        var result = new List<Dictionary<string, string>>();
        for (var r = 1; r < rows.Count; r++)
        {
            if (rows[r].All(f => string.IsNullOrWhiteSpace(f))) continue;
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < headers.Count; c++)
                dict[headers[c]] = c < rows[r].Count ? rows[r][c] : "";
            result.Add(dict);
        }
        return result;
    }

    private static string Get(Dictionary<string, string> row, params string[] keys)
    {
        foreach (var key in keys)
            if (row.TryGetValue(key, out var value)) return value;
        return "";
    }

    private static DateTime? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return DateTimeOffset.TryParse(value, out var dto) ? dto.LocalDateTime : null;
    }

    private static bool ParseBool(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        (value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
         value == "1" || value.Equals("yes", StringComparison.OrdinalIgnoreCase));
}
