using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Inventor;
using InventorProductionSuite.Core;
using Color = System.Drawing.Color;

namespace InventorProductionSuite.Modules.DfmChecker;

public sealed class DfmCheckerDialog : Form
{
    private readonly Inventor.Application _app;
    private readonly Document _rootDoc;
    private readonly SuiteSettings _settings;
    private DfmReport _report = new();

    private readonly Label _lblSummary;
    private readonly ComboBox _cmbFilter;
    private readonly NumericUpDown _numMinHoleRatio;
    private readonly NumericUpDown _numHoleBendMult;
    private readonly NumericUpDown _numVDieMult;
    private readonly CheckBox _chkInterference;
    private readonly CheckBox _chkDupPn;
    private readonly CheckBox _chkDrawings;
    private readonly DataGridView _grid;

    public DfmCheckerDialog(Inventor.Application app, Document rootDoc, SuiteSettings settings)
    {
        _app = app;
        _rootDoc = rootDoc;
        _settings = settings;

        Text = $"DFM & Pre-Release Checker — {InventorHelper.GetCleanDocumentName(rootDoc)}";
        Size = new Size(1180, 720);
        MinimumSize = new Size(920, 560);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        // Top Rule Configuration Panel
        var topPanel = new Panel { Dock = DockStyle.Top, Height = 108, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(12, 8, 12, 8) };

        _lblSummary = new Label
        {
            Dock = DockStyle.Top,
            Height = 32,
            Font = new Font("Barlow", 11f, FontStyle.Bold),
            ForeColor = Color.FromArgb(27, 54, 93),
            Text = "Running DFM analysis..."
        };

        var rulesFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, AutoSize = false };

        rulesFlow.Controls.Add(new Label { Text = "Min Hole/t:", AutoSize = true, Padding = new Padding(0, 6, 2, 0) });
        _numMinHoleRatio = new NumericUpDown { DecimalPlaces = 2, Minimum = 0.5m, Maximum = 3.0m, Increment = 0.1m, Value = (decimal)Math.Clamp(settings.MinHoleToThicknessRatio, 0.5, 3.0), Width = 62 };
        rulesFlow.Controls.Add(_numMinHoleRatio);

        rulesFlow.Controls.Add(new Label { Text = "  Hole-Bend (×t+R):", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numHoleBendMult = new NumericUpDown { DecimalPlaces = 1, Minimum = 1.0m, Maximum = 6.0m, Increment = 0.5m, Value = (decimal)Math.Clamp(settings.MinHoleToBendDistanceMultiplier, 1.0, 6.0), Width = 58 };
        rulesFlow.Controls.Add(_numHoleBendMult);

        rulesFlow.Controls.Add(new Label { Text = "  V-Die (×t):", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numVDieMult = new NumericUpDown { DecimalPlaces = 1, Minimum = 4.0m, Maximum = 14.0m, Increment = 1.0m, Value = (decimal)Math.Clamp(settings.DefaultVDieMultiplier, 4.0, 14.0), Width = 56 };
        rulesFlow.Controls.Add(_numVDieMult);

        _chkDupPn = new CheckBox { Text = "Duplicate P/N", Checked = settings.CheckDuplicatePartNumbers, AutoSize = true, Margin = new Padding(10, 5, 4, 0) };
        _chkDrawings = new CheckBox { Text = "Out-of-Date Drawings", Checked = settings.CheckOutOfDateDrawings, AutoSize = true, Margin = new Padding(6, 5, 4, 0) };
        _chkInterference = new CheckBox { Text = "3D Interference (slower)", Checked = settings.CheckInterference, AutoSize = true, Margin = new Padding(6, 5, 8, 0) };
        rulesFlow.Controls.Add(_chkDupPn);
        rulesFlow.Controls.Add(_chkDrawings);
        rulesFlow.Controls.Add(_chkInterference);

        var btnRerun = new Button { Text = "Re-Run DFM Audit", Height = 28, Width = 140, BackColor = Color.FromArgb(27, 54, 93), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnRerun.Click += (_, _) => RunAudit();
        rulesFlow.Controls.Add(btnRerun);

        rulesFlow.Controls.Add(new Label { Text = "  Filter:", AutoSize = true, Padding = new Padding(8, 6, 2, 0) });
        _cmbFilter = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
        _cmbFilter.Items.AddRange(new object[] { "All Issues", "Errors Only", "Warnings Only" });
        _cmbFilter.SelectedIndex = 0;
        _cmbFilter.SelectedIndexChanged += (_, _) => BindGrid();
        rulesFlow.Controls.Add(_cmbFilter);

        topPanel.Controls.Add(rulesFlow);
        topPanel.Controls.Add(_lblSummary);

        // Main Results Grid
        _grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None
        };
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Severity", HeaderText = "Severity", FillWeight = 8 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rule", HeaderText = "Rule", FillWeight = 8 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Category", HeaderText = "Category", FillWeight = 12 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Part", HeaderText = "Part Name", FillWeight = 16 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "Finding", FillWeight = 20 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Details", HeaderText = "Details", FillWeight = 28 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Action", HeaderText = "Recommended Fix", FillWeight = 26 });
        _grid.CellDoubleClick += (_, _) => OpenSelectedPart();

        // Bottom Action Bar
        var bottomPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(10, 8, 10, 8),
            BackColor = Color.FromArgb(248, 250, 252)
        };

        var btnClose = new Button { Text = "Close", Width = 95, Height = 30 };
        btnClose.Click += (_, _) => Close();

        var btnExportHtml = new Button { Text = "Export HTML Report", Width = 155, Height = 30 };
        btnExportHtml.Click += (_, _) => ExportHtml();

        var btnExportExcel = new Button { Text = "Export Excel (.xlsx)", Width = 155, Height = 30, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnExportExcel.Click += (_, _) => ExportExcel();

        var btnOpenPart = new Button { Text = "Open Selected Part in Inventor", Width = 210, Height = 30 };
        btnOpenPart.Click += (_, _) => OpenSelectedPart();

        bottomPanel.Controls.Add(btnClose);
        bottomPanel.Controls.Add(btnExportExcel);
        bottomPanel.Controls.Add(btnExportHtml);
        bottomPanel.Controls.Add(btnOpenPart);

        Controls.Add(_grid);
        Controls.Add(topPanel);
        Controls.Add(bottomPanel);

        Shown += (_, _) => RunAudit();
    }

    private void RunAudit()
    {
        Cursor = Cursors.WaitCursor;
        try
        {
            _settings.MinHoleToThicknessRatio = (double)_numMinHoleRatio.Value;
            _settings.MinHoleToBendDistanceMultiplier = (double)_numHoleBendMult.Value;
            _settings.DefaultVDieMultiplier = (double)_numVDieMult.Value;
            _settings.CheckDuplicatePartNumbers = _chkDupPn.Checked;
            _settings.CheckOutOfDateDrawings = _chkDrawings.Checked;
            _settings.CheckInterference = _chkInterference.Checked;
            _settings.Save();

            _report = DfmAnalyzer.AnalyzeDocument(_rootDoc, _settings);

            string status = _report.IsReleaseReady ? "RELEASE READY" : "ACTION REQUIRED";
            _lblSummary.Text = $"Checked {_report.TotalComponentsChecked} component(s) ({_report.SheetMetalPartsChecked} Sheet Metal)  |  " +
                               $"Errors: {_report.ErrorCount}  |  Warnings: {_report.WarningCount}  |  Status: {status}";
            _lblSummary.ForeColor = _report.ErrorCount > 0
                ? Color.FromArgb(185, 28, 28)
                : (_report.WarningCount > 0 ? Color.FromArgb(180, 83, 9) : Color.FromArgb(21, 128, 61));

            BindGrid();
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("DFM audit failed.", ex);
            MessageBox.Show(this, $"DFM check failed:\n{ex.Message}", "DFM Checker", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void BindGrid()
    {
        _grid.Rows.Clear();
        IEnumerable<DfmIssue> filtered = _report.Issues.OrderByDescending(i => i.Severity).ThenBy(i => i.PartName);
        if (_cmbFilter.SelectedIndex == 1) filtered = filtered.Where(i => i.Severity == DfmSeverity.Error);
        else if (_cmbFilter.SelectedIndex == 2) filtered = filtered.Where(i => i.Severity == DfmSeverity.Warning);

        foreach (DfmIssue issue in filtered)
        {
            int idx = _grid.Rows.Add(
                issue.Severity.ToString().ToUpperInvariant(),
                issue.RuleCode,
                issue.Category,
                issue.PartName,
                issue.Title,
                issue.Details,
                issue.Recommendation);

            DataGridViewRow row = _grid.Rows[idx];
            row.Tag = issue;
            if (issue.Severity == DfmSeverity.Error)
            {
                row.DefaultCellStyle.BackColor = Color.FromArgb(254, 242, 242);
                row.Cells[0].Style.ForeColor = Color.FromArgb(185, 28, 28);
                row.Cells[0].Style.Font = new Font(Font, FontStyle.Bold);
            }
            else if (issue.Severity == DfmSeverity.Warning)
            {
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 251, 235);
                row.Cells[0].Style.ForeColor = Color.FromArgb(180, 83, 9);
                row.Cells[0].Style.Font = new Font(Font, FontStyle.Bold);
            }
        }
    }

    private void OpenSelectedPart()
    {
        if (_grid.SelectedRows.Count == 0) return;
        if (_grid.SelectedRows[0].Tag is not DfmIssue issue || string.IsNullOrWhiteSpace(issue.FilePath)) return;
        if (!System.IO.File.Exists(issue.FilePath)) return;

        try
        {
            _app.Documents.Open(issue.FilePath, OpenVisible: true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open part:\n{ex.Message}", "DFM Checker", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ExportExcel()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Save DFM Report (Excel)",
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            FileName = $"{_report.DocumentName}_DFM_Audit.xlsx",
            InitialDirectory = System.IO.Path.GetDirectoryName(InventorHelper.GetDefaultOutputFolder(_rootDoc, "DFM"))
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        DfmAnalyzer.ExportToExcel(_report, sfd.FileName);
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{sfd.FileName}\"") { UseShellExecute = true });
    }

    private void ExportHtml()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Save DFM Report (HTML)",
            Filter = "HTML Report (*.html)|*.html",
            FileName = $"{_report.DocumentName}_DFM_Audit.html",
            InitialDirectory = System.IO.Path.GetDirectoryName(InventorHelper.GetDefaultOutputFolder(_rootDoc, "DFM"))
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        DfmAnalyzer.ExportToHtml(_report, sfd.FileName);
        Process.Start(new ProcessStartInfo(sfd.FileName) { UseShellExecute = true });
    }
}
