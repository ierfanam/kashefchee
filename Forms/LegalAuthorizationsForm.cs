using GovernmentMiningApp.Models;
using GovernmentMiningApp.Services;
using GovernmentMiningApp.Ui;

#pragma warning disable CS8618, CS8602
namespace GovernmentMiningApp.Forms;

public sealed class LegalAuthorizationsForm : Form
{
    private readonly DatabaseService _db;
    private DataGridView _grid;
    private DataGridView _coverage;
    private ComboBox _opFilter;
    private Label _detail;
    private Label _statusLabel;
    private LegalAuthorization? _selected;
    private bool _loading;

    public LegalAuthorizationsForm(DatabaseService db, string? operationCode = null)
    {
        _db = db;
        Text = "مجوزها/حکم‌های قانونی — پوشش داده شخصی";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimumSize = new Size(900, 620);
        ClientSize = new Size(1180, 780);
        BackColor = UiTheme.Surface;
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        Font = UiTheme.BodyFont;

        BuildUi();
        if (!string.IsNullOrWhiteSpace(operationCode))
        {
            for (var i = 0; i < _opFilter.Items.Count; i++)
                if (Convert.ToString(_opFilter.Items[i]) == operationCode)
                {
                    _opFilter.SelectedIndex = i;
                    break;
                }
        }

        LoadAll();
    }

    private void BuildUi()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = UiTheme.Primary };
        var title = new Label
        {
            Text = "مجوز/حکم قانونی",
            Dock = DockStyle.Fill,
            ForeColor = Color.White,
            Font = UiTheme.TitleFont,
            TextAlign = ContentAlignment.MiddleRight,
            Padding = new Padding(12, 0, 16, 0)
        };
        top.Controls.Add(title);

        var bar = new Panel { Dock = DockStyle.Top, Height = 44 };
        _opFilter = new ComboBox { Width = 240, Left = 16, Top = 8, DropDownStyle = ComboBoxStyle.DropDownList };
        _opFilter.Items.Add("همه عملیات");
        foreach (var o in _db.GetOperations()) _opFilter.Items.Add(o.OperationCode);
        _opFilter.SelectedIndex = 0;
        _opFilter.SelectedIndexChanged += (_, _) => LoadAll();

        var refresh = new Button { Text = "بازنشانی", Width = 110, Height = 34, Left = 270, Top = 6 };
        var add = new Button { Text = "افزودن مجوز", Width = 150, Height = 34, Left = 390, Top = 6 };
        var edit = new Button { Text = "ویرایش", Width = 100, Height = 34, Left = 550, Top = 6 };
        var toggle = new Button { Text = "تغییر وضعیت", Width = 150, Height = 34, Left = 660, Top = 6 };
        UiTheme.StyleSecondaryButton(refresh);
        UiTheme.StylePrimaryButton(add);
        UiTheme.StyleSecondaryButton(edit);
        UiTheme.StyleSecondaryButton(toggle);

        refresh.Click += (_, _) => LoadAll();
        add.Click += (_, _) => AddEditDialog(null);
        edit.Click += (_, _) => AddEditDialog(_selected);
        toggle.Click += (_, _) => ToggleSelected();

        bar.Controls.AddRange(new Control[] { toggle, edit, add, refresh, _opFilter });
        Controls.Add(bar);
        Controls.Add(top);

        _grid = new DataGridView { Dock = DockStyle.Fill };
        UiTheme.StyleDataGrid(_grid);
        foreach (var c in new[] { "ID", "OperationCode", "OrderNumber", "Authority", "AuthorizationType", "Region", "IpScope", "IssuedAt", "ExpiresAt", "Status", "CreatedBy", "ScopeSummary", "Notes" })
            _grid.Columns.Add(c, c);
        _grid.Columns[0].Visible = false;
        _grid.Columns["IpScope"].Width = 240;
        _grid.Columns["ScopeSummary"].Width = 240;
        _grid.Columns["Notes"].Width = 240;
        _grid.SelectionChanged += (_, _) => SelectFromGrid();
        _grid.CellDoubleClick += (_, _) => AddEditDialog(_selected);

        _detail = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Height = 58,
            Padding = new Padding(10),
            Font = new Font("Segoe UI", 9.5f),
            Text = "یک مجوز انتخاب کنید تا محدوده و پوشش دستگاه‌ها نمایش داده شود."
        };

        var coverageTitle = new Label
        {
            Text = "دستگاه‌های پوشش‌داده",
            Dock = DockStyle.Top,
            Height = 28,
            Font = UiTheme.HeaderFont,
            ForeColor = UiTheme.Primary,
            TextAlign = ContentAlignment.MiddleRight
        };

        _coverage = new DataGridView { Dock = DockStyle.Fill };
        UiTheme.StyleDataGrid(_coverage);
        foreach (var c in new[] { "IPAddress", "Port", "DeviceModel", "ActionStatus", "Covered" })
            _coverage.Columns.Add(c, c);

        var split = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        split.Controls.Add(_coverage);
        split.Controls.Add(coverageTitle);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 250));
        root.Controls.Add(_grid, 0, 0);
        root.Controls.Add(split, 0, 1);
        root.Controls.Add(_detail, 0, 2);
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

    private void LoadAll()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            _grid.Rows.Clear();
            var op = _opFilter.SelectedItem?.ToString();
            if (op == "همه عملیات") op = null;
            foreach (var a in _db.GetLegalAuthorizations(op))
            {
                _grid.Rows.Add(a.AuthorizationID, a.OperationCode, a.OrderNumber, a.Authority, a.AuthorizationType,
                    a.Region ?? "", a.IpScope ?? "", a.IssuedAt.ToString("yyyy-MM-dd HH:mm"),
                    a.ExpiresAt?.ToString("yyyy-MM-dd HH:mm") ?? "بدون انقضا", a.Status, a.CreatedBy,
                    a.ScopeSummary ?? "", a.Notes ?? "");
            }
            SelectFromGrid();
            LoadCoverage();
        }
        finally { _loading = false; }
        SetStatus("مجوزها به‌روز شد");
    }

    private void SelectFromGrid()
    {
        if (_loading || _grid.CurrentRow == null) return;
        var id = _grid.CurrentRow.Cells[0].Value?.ToString();
        _selected = string.IsNullOrEmpty(id) ? null : _db.GetLegalAuthorization(id);
        if (_selected == null) return;

        var scope = string.IsNullOrWhiteSpace(_selected.IpScope)
            ? (string.IsNullOrWhiteSpace(_selected.Region) ? "کل عملیات" : _selected.Region)
            : _selected.IpScope;
        _detail.Text = $"مجوز {_selected.OrderNumber} — {_selected.Authority} ({_selected.AuthorizationType})\n" +
            $"وضعیت: {_selected.Status} | اعتبار: {_selected.IssuedAt:yyyy-MM-dd HH:mm} تا {_selected.ExpiresAt?.ToString("yyyy-MM-dd HH:mm") ?? "بدون انقضا"}\n" +
            $"محدوده: {scope}\nتوضیح: {_selected.ScopeSummary ?? _selected.Notes ?? "-"}";
        LoadCoverage();
    }

    private void LoadCoverage()
    {
        _coverage.Rows.Clear();
        if (_selected == null)
        {
            foreach (var d in _db.GetDetections())
                _coverage.Rows.Add(d.IPAddress, d.Port, d.DeviceModel, d.ActionStatus, "—");
            return;
        }

        foreach (var d in _db.GetDetections(_selected.OperationCode))
        {
            var covered = _db.AuthorizationCoversFor(_selected.AuthorizationID, d.IPAddress, d.Province, DateTime.Now);
            _coverage.Rows.Add(d.IPAddress, d.Port, d.DeviceModel, d.ActionStatus, covered ? "بله" : "خیر");
        }
    }

    private void ToggleSelected()
    {
        if (_selected == null)
        {
            MessageBox.Show("یک مجوز انتخاب کنید.", "توجه");
            return;
        }
        var newStatus = _selected.Status == "Active" ? "Revoked" : "Active";
        if (MessageBox.Show($"وضعیت مجوز {_selected.OrderNumber} به «{newStatus}» تغییر کند؟", "تأیید",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        _db.UpdateLegalAuthorizationStatus(_selected.AuthorizationID, newStatus);
        _db.AddAudit(new AuditEntry
        {
            EventType = "LegalAuthorizationStatusChange",
            EntityType = "LegalAuthorization",
            EntityID = _selected.AuthorizationID,
            Actor = AppSession.CurrentUser?.FullName ?? "سیستم",
            Details = $"{_selected.OrderNumber}: {_selected.Status} -> {newStatus}"
        });
        LoadAll();
    }

    private void AddEditDialog(LegalAuthorization? existing)
    {
        var editing = existing != null;
        using var dlg = new Form
        {
            Text = editing ? "ویرایش مجوز" : "افزودن مجوز",
            ClientSize = new Size(680, 700),
            StartPosition = FormStartPosition.CenterParent,
            RightToLeft = RightToLeft.Yes,
            RightToLeftLayout = true,
            FormBorderStyle = FormBorderStyle.Sizable,
            MinimumSize = new Size(640, 640)
        };

        var operation = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, Height = 30 };
        foreach (var o in _db.GetOperations()) operation.Items.Add(o.OperationCode);
        if (existing != null) operation.SelectedItem = existing.OperationCode;
        else if (operation.Items.Count > 0) operation.SelectedIndex = 0;

        var order = new TextBox { Dock = DockStyle.Top, Height = 30 };
        var authority = new TextBox { Dock = DockStyle.Top, Height = 30 };
        var type = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, Height = 30 };
        type.Items.AddRange(new object[] { "حکم کیفری", "درخواست اخذ اطلاعات", "احکام اداری", "مرجع/کمیسیون", "Other" });
        type.SelectedIndex = 0;

        var scopeSummary = new TextBox { Dock = DockStyle.Top, Height = 60, Multiline = true };
        var ipScope = new TextBox
        {
            Dock = DockStyle.Top,
            Height = 110,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            PlaceholderText = "IP، CIDR، منطقه یا ALL (جداکننده: ویرگول/نورول)"
        };
        var region = new TextBox { Dock = DockStyle.Top, Height = 30 };
        var issued = new DateTimePicker { Dock = DockStyle.Top, Height = 34, Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd HH:mm" };
        var noExpire = new CheckBox { Text = "بدون انقضا", Dock = DockStyle.Top, Height = 26, AutoSize = true };
        var expires = new DateTimePicker { Dock = DockStyle.Top, Height = 34, Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd HH:mm" };
        var status = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, Height = 30 };
        status.Items.AddRange(new object[] { "Active", "Revoked", "Expired" });
        status.SelectedIndex = 0;
        var notes = new TextBox { Dock = DockStyle.Top, Height = 90, Multiline = true };

        if (existing != null)
        {
            order.Text = existing.OrderNumber;
            authority.Text = existing.Authority;
            type.Text = existing.AuthorizationType;
            scopeSummary.Text = existing.ScopeSummary ?? "";
            ipScope.Text = existing.IpScope ?? "";
            region.Text = existing.Region ?? "";
            issued.Value = existing.IssuedAt;
            if (existing.ExpiresAt.HasValue) expires.Value = existing.ExpiresAt.Value;
            status.Text = existing.Status;
            notes.Text = existing.Notes ?? "";
            noExpire.Checked = existing.ExpiresAt == null;
        }

        var ok = new Button { Text = "ذخیره", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 40 };
        UiTheme.StylePrimaryButton(ok);
        dlg.Controls.Add(ok);
        dlg.Controls.Add(notes);
        dlg.Controls.Add(status);
        dlg.Controls.Add(expires);
        dlg.Controls.Add(noExpire);
        dlg.Controls.Add(issued);
        dlg.Controls.Add(region);
        dlg.Controls.Add(ipScope);
        dlg.Controls.Add(scopeSummary);
        dlg.Controls.Add(type);
        dlg.Controls.Add(authority);
        dlg.Controls.Add(order);
        dlg.Controls.Add(operation);
        dlg.Controls.Add(new Label { Text = "کد عملیات، شماره/مرجع، نوع، محدوده، اعتبار و یادداشت را وارد کنید.", Dock = DockStyle.Top, Height = 30, ForeColor = UiTheme.Danger });
        dlg.AcceptButton = ok;

        noExpire.CheckedChanged += (_, _) => expires.Enabled = !noExpire.Checked;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (string.IsNullOrWhiteSpace(order.Text) || string.IsNullOrWhiteSpace(authority.Text) || operation.SelectedItem == null)
        {
            MessageBox.Show("کد عملیات، شماره/مرجع و نوع مجوز الزامی است.", "خطا", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var auth = existing ?? new LegalAuthorization { CreatedBy = AppSession.CurrentUser?.FullName ?? "سیستم" };
        auth.OperationCode = Convert.ToString(operation.SelectedItem)!;
        auth.OrderNumber = order.Text.Trim();
        auth.Authority = authority.Text.Trim();
        auth.AuthorizationType = type.Text.Trim();
        auth.ScopeSummary = scopeSummary.Text.Trim();
        auth.IpScope = ipScope.Text.Trim();
        auth.Region = region.Text.Trim();
        auth.IssuedAt = issued.Value;
        auth.ExpiresAt = noExpire.Checked ? null : expires.Value;
        auth.Status = status.Text;
        auth.Notes = notes.Text.Trim();

        try
        {
            if (editing) _db.UpdateLegalAuthorization(auth);
            else _db.AddLegalAuthorization(auth);

            _db.AddAudit(new AuditEntry
            {
                EventType = editing ? "LegalAuthorizationUpdate" : "LegalAuthorizationCreate",
                EntityType = "LegalAuthorization",
                EntityID = auth.AuthorizationID,
                Actor = AppSession.CurrentUser?.FullName ?? "سیستم",
                Details = $"{auth.OrderNumber} | {auth.OperationCode} | {auth.Status}"
            });

            LoadAll();
            MessageBox.Show("مجوز ذخیره شد.", "موفق", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("خطا در ذخیره مجوز: " + ex.Message, "خطا", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SetStatus(string message)
    {
        var found = Controls.Find("StatusLabel", true).FirstOrDefault() as Label;
        if (found != null) found.Text = message;
    }
}
