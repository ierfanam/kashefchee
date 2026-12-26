using System.Text;
using GovernmentMiningApp.Models;
using GovernmentMiningApp.Services;
using GovernmentMiningApp.Services.OfficialData;
using GovernmentMiningApp.Ui;

#pragma warning disable CS8618, CS8602
namespace GovernmentMiningApp.Forms;

public sealed class DossiersForm : Form
{
    private readonly DatabaseService _db;
    private readonly DossierService _dossiers;
    private DataGridView _devices;
    private ComboBox _opFilter;
    private TabControl _tabs;
    private DataGridView _evidenceGrid;
    private DataGridView _contactGrid;
    private DataGridView _authGrid;
    private DataGridView _exportGrid;
    private DataGridView _auditGrid;
    private TextBox _deviceText;
    private Label _summary;
    private Label _authStatus;
    private CheckBox _includeSynthetic;
    private ComboBox _authCombo;
    private Label _statusLabel;
    private string? _currentId;
    private bool _loading;

    public DossiersForm(DatabaseService db, IOfficialIdentitySource? identitySource = null)
    {
        _db = db;
        _dossiers = new DossierService(db, identitySource);
        Text = "پرونده کامل دستگاه — استخراج، شاهد و صلاحیت خروج";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(1100, 760);
        ClientSize = new Size(1400, 900);
        BackColor = UiTheme.Surface;
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        Font = UiTheme.BodyFont;

        BuildUi();
        LoadDevices();
    }

    private void BuildUi()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = UiTheme.Primary };
        var title = new Label
        {
            Text = "پرونده کامل دستگاه",
            Dock = DockStyle.Fill,
            ForeColor = Color.White,
            Font = UiTheme.TitleFont,
            TextAlign = ContentAlignment.MiddleRight,
            Padding = new Padding(14, 0, 20, 0)
        };
        top.Controls.Add(title);

        var bar = new Panel { Dock = DockStyle.Top, Height = 46 };
        _opFilter = new ComboBox { Width = 240, Left = 16, Top = 8, DropDownStyle = ComboBoxStyle.DropDownList };
        _opFilter.Items.Add("همه عملیات");
        foreach (var o in _db.GetOperations()) _opFilter.Items.Add(o.OperationCode);
        _opFilter.SelectedIndex = 0;
        _opFilter.SelectedIndexChanged += (_, _) => LoadDevices();

        var refresh = new Button { Text = "بازنشانی", Width = 110, Height = 34, Left = 270, Top = 6 };
        var resolve = new Button { Text = "تحلیل هویت رسمی", Width = 180, Height = 34, Left = 390, Top = 6 };
        UiTheme.StyleSecondaryButton(refresh);
        UiTheme.StylePrimaryButton(resolve);

        resolve.Click += async (_, _) =>
        {
            if (_currentId == null) return;
            var result = await _dossiers.ResolveOfficialIdentityAsync(_currentId);
            MessageBox.Show(result, "تطبیق هویت", MessageBoxButtons.OK,
                result.Contains("تأیید شد") ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            LoadDossier();
        };

        refresh.Click += (_, _) => LoadDevices();

        bar.Controls.AddRange(new Control[] { resolve, refresh, _opFilter });
        Controls.Add(bar);
        Controls.Add(top);

        _devices = new DataGridView { Dock = DockStyle.Fill };
        UiTheme.StyleDataGrid(_devices);
        foreach (var c in new[] { "ID", "IPAddress", "Port", "DeviceModel", "EstimatedConsumption", "Province", "City", "ActionStatus", "MatchStatus", "DataSource", "IsSynthetic" })
            _devices.Columns.Add(c, c);
        _devices.Columns[0].Visible = false;
        _devices.Columns["EstimatedConsumption"].HeaderText = "مصرف W";
        _devices.SelectionChanged += (_, _) => SelectDevice();
        _devices.CellDoubleClick += (_, _) => SelectDevice();

        _evidenceGrid = new DataGridView { Dock = DockStyle.Fill };
        UiTheme.StyleDataGrid(_evidenceGrid);
        foreach (var c in new[] { "ID", "EvidenceType", "Source", "SourceRecordId", "ObservedAt", "Confidence", "MatchStatus", "IsSynthetic", "Value" })
            _evidenceGrid.Columns.Add(c, c);
        _evidenceGrid.Columns[0].Visible = false;
        _evidenceGrid.Columns["Value"].Width = 380;

        _contactGrid = new DataGridView { Dock = DockStyle.Fill };
        UiTheme.StyleDataGrid(_contactGrid);
        foreach (var c in new[] { "ID", "ContactType", "FullName", "NationalID", "PhoneNumber", "Email", "Address", "Source", "SourceRecordId", "MatchStatus", "Verified", "IsSynthetic" })
            _contactGrid.Columns.Add(c, c);
        _contactGrid.Columns[0].Visible = false;

        _authGrid = new DataGridView { Dock = DockStyle.Fill };
        UiTheme.StyleDataGrid(_authGrid);
        foreach (var c in new[] { "ID", "OrderNumber", "Authority", "AuthorizationType", "Region", "IpScope", "IssuedAt", "ExpiresAt", "Status", "CreatedBy" })
            _authGrid.Columns.Add(c, c);
        _authGrid.Columns[0].Visible = false;

        _exportGrid = new DataGridView { Dock = DockStyle.Fill };
        UiTheme.StyleDataGrid(_exportGrid);
        foreach (var c in new[] { "ExportID", "Format", "Purpose", "AuthorizationID", "RequestedBy", "RequestedAt", "FileSHA256", "FileSizeBytes", "IncludesSynthetic", "Status" })
            _exportGrid.Columns.Add(c, c);
        _exportGrid.Columns[0].Visible = false;

        _auditGrid = new DataGridView { Dock = DockStyle.Fill };
        UiTheme.StyleDataGrid(_auditGrid);
        foreach (var c in new[] { "AuditID", "EventType", "EntityType", "EntityID", "Actor", "CreatedAt", "Details", "Hash" })
            _auditGrid.Columns.Add(c, c);
        _auditGrid.Columns[0].Visible = false;

        _deviceText = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 9.5f),
            BackColor = Color.White
        };

        _summary = new Label
        {
            Dock = DockStyle.Top,
            Height = 34,
            Padding = new Padding(10, 0, 10, 0),
            Text = "یک دستگاه انتخاب کنید.",
            ForeColor = UiTheme.Primary,
            Font = UiTheme.HeaderFont
        };

        _authStatus = new Label
        {
            Dock = DockStyle.Top,
            Height = 44,
            Padding = new Padding(10, 0, 10, 0),
            Text = "صلاحیت خروج: —",
            ForeColor = UiTheme.Danger
        };

        _authCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Height = 32 };
        _includeSynthetic = new CheckBox { Text = "شامل داده نمونه/مصنوعی", AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(12, 8, 0, 0) };

        var exportButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 46,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 6, 0, 0)
        };
        var jsonBtn = new Button { Text = "JSON", Width = 110, Height = 34 };
        var htmlBtn = new Button { Text = "HTML", Width = 110, Height = 34 };
        var csvBtn = new Button { Text = "CSV", Width = 110, Height = 34 };
        var zipBtn = new Button { Text = "بسته کامل ZIP", Width = 180, Height = 34 };
        var redactBtn = new Button { Text = "خروج فنی (حذف شخصی)", Width = 220, Height = 34 };
        UiTheme.StylePrimaryButton(jsonBtn);
        UiTheme.StylePrimaryButton(htmlBtn);
        UiTheme.StyleSecondaryButton(csvBtn);
        UiTheme.StyleDangerButton(zipBtn);
        UiTheme.StyleSecondaryButton(redactBtn);

        jsonBtn.Click += (_, _) => Export("json", false);
        htmlBtn.Click += (_, _) => Export("html", false);
        csvBtn.Click += (_, _) => Export("csv", false);
        zipBtn.Click += (_, _) => Export("zip", false);
        redactBtn.Click += (_, _) => Export("zip", true);

        exportButtons.Controls.AddRange(new Control[] { redactBtn, zipBtn, csvBtn, htmlBtn, jsonBtn });

        var evidenceTab = new TabPage("شواهد");
        _tabs = new TabControl { Dock = DockStyle.Fill };
        var evidenceButtons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, FlowDirection = FlowDirection.RightToLeft };
        var manageEvidence = new Button { Text = "مدیریت شواهد", Width = 160, Height = 34 };
        var refreshEvidence = new Button { Text = "به‌روزرسانی", Width = 140, Height = 34 };
        UiTheme.StylePrimaryButton(manageEvidence);
        UiTheme.StyleSecondaryButton(refreshEvidence);
        manageEvidence.Click += (_, _) => OpenChild(new EvidenceForm(_db, _currentId));
        refreshEvidence.Click += (_, _) => LoadDossier();
        evidenceButtons.Controls.AddRange(new Control[] { refreshEvidence, manageEvidence });
        var evidenceHost = TitledGrid("فهرست شواهد", _evidenceGrid, evidenceButtons);
        evidenceTab.Controls.Add(evidenceHost);

        var contactTab = new TabPage("مالک/تماس‌ها");
        var contactButtons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, FlowDirection = FlowDirection.RightToLeft };
        var resolveContact = new Button { Text = "تحلیل هویت رسمی", Width = 190, Height = 34 };
        var refreshContacts = new Button { Text = "به‌روزرسانی", Width = 140, Height = 34 };
        UiTheme.StylePrimaryButton(resolveContact);
        UiTheme.StyleSecondaryButton(refreshContacts);
        resolveContact.Click += async (_, _) =>
        {
            if (_currentId == null) return;
            var result = await _dossiers.ResolveOfficialIdentityAsync(_currentId);
            MessageBox.Show(result, "تطبیق هویت", MessageBoxButtons.OK,
                result.Contains("تأیید شد") ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            LoadDossier();
        };
        refreshContacts.Click += (_, _) => LoadDossier();
        contactButtons.Controls.AddRange(new Control[] { refreshContacts, resolveContact });
        var contactHost = TitledGrid("تماس‌های مالک/مشترک (فقط منبع رسمی/حکم/بررسی مجاز)", _contactGrid, contactButtons);
        contactTab.Controls.Add(contactHost);

        var authTab = new TabPage("مجوز قانونی");
        var authButtons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, FlowDirection = FlowDirection.RightToLeft };
        var manageAuth = new Button { Text = "مدیریت مجوزها", Width = 170, Height = 34 };
        var refreshAuth = new Button { Text = "به‌روزرسانی", Width = 140, Height = 34 };
        UiTheme.StylePrimaryButton(manageAuth);
        UiTheme.StyleSecondaryButton(refreshAuth);
        manageAuth.Click += (_, _) =>
        {
            var op = _db.GetDetection(_currentId ?? "")?.OperationCode;
            if (op == null) return;
            OpenChild(new LegalAuthorizationsForm(_db, op));
        };
        refreshAuth.Click += (_, _) => LoadDossier();
        authButtons.Controls.AddRange(new Control[] { refreshAuth, manageAuth });
        var authHost = TitledGrid("مجوزها/حکم‌های مرتبط با عملیات", _authGrid, authButtons);
        authTab.Controls.Add(authHost);

        var exportTab = new TabPage("خروج/صلاحیت");
        var exportHost = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        exportHost.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        exportHost.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        exportHost.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        exportHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        exportHost.Controls.Add(_authStatus, 0, 0);
        exportHost.Controls.Add(_authCombo, 1, 0);
        exportHost.Controls.Add(_includeSynthetic, 1, 1);
        exportHost.Controls.Add(exportButtons, 0, 2);
        exportHost.Controls.Add(TitledGrid("سابقه خروج‌ها", _exportGrid, null), 0, 3);
        exportTab.Controls.Add(exportHost);

        var auditTab = new TabPage("ممیزی");
        var auditHost = TitledGrid("اجراها/خروج‌ها/تطبیق‌ها (آخرین ۲۰۰ ردیف)", _auditGrid, null);
        auditTab.Controls.Add(auditHost);

        _tabs.TabPages.Add(evidenceTab);
        _tabs.TabPages.Add(contactTab);
        _tabs.TabPages.Add(authTab);
        _tabs.TabPages.Add(exportTab);
        _tabs.TabPages.Add(auditTab);

        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var devicesTitle = new Label
        {
            Text = "فهرست شناسایی‌ها",
            Dock = DockStyle.Top,
            Height = 30,
            Font = UiTheme.HeaderFont,
            ForeColor = UiTheme.Primary,
            TextAlign = ContentAlignment.MiddleRight
        };
        left.Controls.Add(devicesTitle, 0, 0);
        left.Controls.Add(_devices, 0, 1);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.Controls.Add(_summary, 0, 0);
        right.Controls.Add(_tabs, 1, 0);

        var deviceHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        deviceHost.Controls.Add(_deviceText);
        var deviceTab = new TabPage("دستگاه/دارایی");
        deviceTab.Controls.Add(deviceHost);
        // Insert the device tab as the first page.
        _tabs.TabPages.Insert(0, deviceTab);
        _tabs.SelectedTab = deviceTab;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 460));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.Controls.Add(left, 0, 0);
        root.Controls.Add(right, 1, 0);
        Controls.Add(root);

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
    }

    private static Control TitledGrid(string title, DataGridView grid, FlowLayoutPanel? buttons)
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = buttons == null ? 2 : 3 };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        if (buttons != null) root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var titleLabel = new Label
        {
            Text = title,
            Dock = DockStyle.Fill,
            Font = UiTheme.HeaderFont,
            ForeColor = UiTheme.Primary,
            TextAlign = ContentAlignment.MiddleRight,
            Padding = new Padding(8, 0, 8, 0)
        };
        root.Controls.Add(titleLabel, 0, 0);
        if (buttons != null) root.Controls.Add(buttons, 0, 1);
        root.Controls.Add(grid, 0, buttons == null ? 1 : 2);
        return root;
    }

    private void LoadDevices()
    {
        _loading = true;
        try
        {
            _devices.Rows.Clear();
            var op = _opFilter.SelectedItem?.ToString();
            if (op == "همه عملیات") op = null;
            foreach (var d in _db.GetDetections(op))
                _devices.Rows.Add(d.OperationID, d.IPAddress, d.Port, d.DeviceModel, d.EstimatedConsumption,
                    d.Province, d.City, d.ActionStatus, d.MatchStatus, d.DataSource, d.IsSynthetic ? "بله" : "خیر");

            if (_devices.Rows.Count > 0) _devices.CurrentCell = _devices.Rows[0].Cells[0];
            SelectDevice();
        }
        finally { _loading = false; }
        _statusLabel.Text = $"✓ شناسایی‌ها: {_devices.Rows.Count}";
    }

    private void SelectDevice()
    {
        if (_loading || _devices.CurrentRow == null) return;
        var id = _devices.CurrentRow.Cells[0].Value?.ToString();
        if (string.IsNullOrEmpty(id)) return;
        _currentId = id;
        LoadDossier();
    }

    private void LoadDossier()
    {
        if (_currentId == null) return;
        try
        {
            _loading = true;
            var d = _dossiers.BuildDossier(_currentId, AppSession.CurrentUser?.FullName ?? "سیستم");

            _deviceText.Text = BuildSummary(d);
            _summary.Text = $"دارایی: {d.Assets.Count} | شاهد: {d.Evidence.Count} | تماس: {d.Contacts.Count} | مجوز: {d.Authorizations.Count} | Manifest: {d.ManifestHash[..Math.Min(16, d.ManifestHash.Length)]}…";

            LoadEvidence(d);
            LoadContacts(d);
            LoadAuthorizations(d);
            LoadExports(d);
            LoadAudit(d);
            PopulateAuthCombo(d);

            var covering = d.Authorizations.Any(a => a.IsActiveAt(DateTime.Now)
                && _db.AuthorizationCoversFor(a.AuthorizationID, d.Device.IPAddress, d.Device.Province, DateTime.Now));
            _authStatus.Text = d.ContainsPersonalData
                ? (covering
                    ? "پرونده داده شخصی دارد و مجوز فعال/پوشش‌دهنده وجود دارد. خروج کامل مجاز است."
                    : "پرونده داده شخصی دارد. خروج کامل نیازمند مجوز فعال و پوشش‌دهنده است؛ استفاده از «خروج فنی» داده‌های شخصی را حذف می‌کند.")
                : "پرونده داده شخصی ندارد؛ خروج فنی/کامل مجاز است.";
            _authStatus.ForeColor = covering || !d.ContainsPersonalData ? Color.FromArgb(0, 100, 60) : UiTheme.Danger;

            _statusLabel.Text = $"✓ پرونده {d.Device.IPAddress}:{d.Device.Port} بارگذاری شد.";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "خطا: " + ex.Message;
        }
        finally { _loading = false; }
    }

    private string BuildSummary(DeviceDossier d)
    {
        var dd = d.Device;
        var sb = new StringBuilder();
        sb.AppendLine($"پرونده: {dd.IPAddress}:{dd.Port}");
        sb.AppendLine($"عملیات: {dd.OperationCode} | وضعیت: {dd.ActionStatus} | اطمینان مشاهده: {dd.Confidence:P0}");
        sb.AppendLine($"مدل: {dd.DeviceModel} | هش‌ریت: {dd.HashRate} | مصرف: {dd.EstimatedConsumption:F0} W");
        sb.AppendLine($"موقعیت: {dd.Province} / {dd.City} | {(dd.LocationLatitude.HasValue ? $"{dd.LocationLatitude:F4}, {dd.LocationLongitude:F4}" : "دریافت نشده")}");
        sb.AppendLine($"مشترک/تلفن/ISP: {dd.SubscriberName} / {dd.PhoneNumber} / {dd.ISP}");
        sb.AppendLine($"منبع/سند/تطبیق: {dd.DataSource} / {dd.SourceRecordId ?? "-"} / {dd.MatchStatus}");
        sb.AppendLine($"داده شخصی: {(d.ContainsPersonalData ? "بله" : "خیر")} | مصنوعی: {(d.ContainsSynthetic ? "بله" : "خیر")}");
        sb.AppendLine($"دارایی: {d.Assets.Count} | شاهد: {d.Evidence.Count} | تماس: {d.Contacts.Count} | مجوز: {d.Authorizations.Count}");
        sb.AppendLine();
        sb.AppendLine("— دارایی‌ها —");
        foreach (var a in d.Assets)
            sb.AppendLine($"• {a.DeviceModel} | سری: {a.SerialNumber ?? "-"} | FW: {a.FirmwareVersion ?? "-"} | پول: {a.PoolAddress ?? "-"} | منبع: {a.DataSource}/{a.MatchStatus}");
        sb.AppendLine("— شواهد —");
        foreach (var e in d.Evidence.Take(20))
            sb.AppendLine($"• [{e.EvidenceType}] {e.Source} | {e.ObservedAt:yyyy-MM-dd HH:mm} | {e.Value ?? e.Details ?? "-"}");
        if (d.Evidence.Count > 20) sb.AppendLine($"… و {d.Evidence.Count - 20} شاهد دیگر");
        sb.AppendLine("— تماس‌ها —");
        foreach (var c in d.Contacts.Take(20))
            sb.AppendLine($"• {c.ContactType}: {c.FullName ?? "-"} | {c.PhoneNumber ?? "-"} | {c.Source}/{c.MatchStatus}");
        sb.AppendLine("— مجوزها —");
        foreach (var a in d.Authorizations)
            sb.AppendLine($"• {a.OrderNumber} | {a.Authority} | {a.Status} | محدوده: {a.IpScope ?? a.Region ?? "-"}");
        sb.AppendLine();
        sb.AppendLine($"ManifestHash: {d.ManifestHash}");
        sb.AppendLine("داده‌های تأییدنشده/Unresolved به‌عنوان شاهد/هویت استنتاج نشده‌اند.");
        return sb.ToString();
    }

    private void LoadEvidence(DeviceDossier d)
    {
        _evidenceGrid.Rows.Clear();
        foreach (var e in d.Evidence)
            _evidenceGrid.Rows.Add(e.EvidenceID, e.EvidenceType, e.Source, e.SourceRecordId ?? "", e.ObservedAt.ToString("yyyy-MM-dd HH:mm:ss"),
                e.Confidence?.ToString("P0") ?? "-", e.MatchStatus, e.IsSynthetic ? "بله" : "خیر", e.Value ?? e.Details ?? "");
    }

    private void LoadContacts(DeviceDossier d)
    {
        _contactGrid.Rows.Clear();
        foreach (var c in d.Contacts)
            _contactGrid.Rows.Add(c.ContactID, c.ContactType, c.FullName ?? "", c.NationalID ?? "", c.PhoneNumber ?? "",
                c.Email ?? "", c.Address ?? "", c.Source, c.SourceRecordId ?? "", c.MatchStatus, c.Verified ? "بله" : "خیر",
                c.IsSynthetic ? "بله" : "خیر");
    }

    private void LoadAuthorizations(DeviceDossier d)
    {
        _authGrid.Rows.Clear();
        foreach (var a in d.Authorizations)
            _authGrid.Rows.Add(a.AuthorizationID, a.OrderNumber, a.Authority, a.AuthorizationType, a.Region ?? "",
                a.IpScope ?? "", a.IssuedAt.ToString("yyyy-MM-dd HH:mm"), a.ExpiresAt?.ToString("yyyy-MM-dd HH:mm") ?? "بدون انقضا",
                a.Status, a.CreatedBy);
    }

    private void LoadExports(DeviceDossier d)
    {
        _exportGrid.Rows.Clear();
        foreach (var e in d.Exports)
            _exportGrid.Rows.Add(e.ExportID, e.Format, e.Purpose, e.AuthorizationID ?? "", e.RequestedBy,
                e.RequestedAt.ToString("yyyy-MM-dd HH:mm"), e.FileSHA256 ?? "", DatabaseService.FormatBytes(e.FileSizeBytes),
                e.IncludesSynthetic ? "بله" : "خیر", e.Status);
    }

    private void LoadAudit(DeviceDossier d)
    {
        _auditGrid.Rows.Clear();
        foreach (var a in d.Audit)
            _auditGrid.Rows.Add(a.AuditID, a.EventType, a.EntityType ?? "", a.EntityID ?? "", a.Actor,
                a.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss"), a.Details ?? "", (a.Hash ?? "")[..Math.Min(16, (a.Hash ?? "").Length)]);
    }

    private void PopulateAuthCombo(DeviceDossier d)
    {
        _authCombo.Items.Clear();
        _authCombo.Items.Add(new AuthItem
        {
            Auth = new LegalAuthorization
            {
                AuthorizationID = "",
                OrderNumber = "— بدون مجوز (خروج فنی/حذف داده شخصی) —",
                Status = "None"
            }
        });
        foreach (var a in d.Authorizations.Where(x => x.OperationCode == d.Device.OperationCode))
            _authCombo.Items.Add(new AuthItem { Auth = a });
        _authCombo.SelectedIndex = 0;
    }

    private void Export(string format, bool redact)
    {
        if (_currentId == null) return;
        var purpose = PromptPurpose();
        if (string.IsNullOrEmpty(purpose)) return;

        var auth = (_authCombo.SelectedItem as AuthItem)?.Auth;
        var result = _dossiers.ExportDossier(
            _currentId,
            format,
            auth?.AuthorizationID,
            AppSession.CurrentUser?.FullName ?? "سیستم",
            purpose,
            _includeSynthetic.Checked,
            redact);

        if (result.Success)
        {
            MessageBox.Show(
                $"خروج ذخیره شد:\n{result.FilePath}\n\n" +
                $"SHA256: {result.FileSHA256}\n" +
                $"حجم: {DatabaseService.FormatBytes(result.FileSizeBytes)}\n" +
                $"داده شخصی: {(result.IncludesPersonalData ? "شامل" : "حذف/ندارد")}\n" +
                $"داده مصنوعی: {(result.IncludesSynthetic ? "شامل" : "ندارد")}",
                "خروج موفق", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else
        {
            MessageBox.Show(result.BlockingReason ?? "خروج انجام نشد.", "خروج مسدود", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        LoadDossier();
    }

    private string? PromptPurpose()
    {
        using var dlg = new Form
        {
            Text = "هدف خروج",
            ClientSize = new Size(480, 170),
            StartPosition = FormStartPosition.CenterParent,
            RightToLeft = RightToLeft.Yes,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false
        };
        var tb = new TextBox { Dock = DockStyle.Fill, Multiline = true, Text = "اعتباردهی/اداری" };
        var ok = new Button { Text = "تأیید", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 38 };
        UiTheme.StylePrimaryButton(ok);
        dlg.Controls.Add(ok);
        dlg.Controls.Add(tb);
        dlg.AcceptButton = ok;
        return dlg.ShowDialog(this) == DialogResult.OK ? tb.Text.Trim() : null;
    }

    private void OpenChild(Form form)
    {
        form.StartPosition = FormStartPosition.CenterParent;
        form.ShowDialog(this);
        if (!IsDisposed) LoadDossier();
    }

    private sealed class AuthItem
    {
        public LegalAuthorization Auth { get; set; } = new();
        public override string ToString() => $"{Auth.AuthorizationID} | {Auth.OrderNumber} | {Auth.Status}";
    }
}
