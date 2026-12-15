using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using InventorProductionSuite.Core;
using Color = System.Drawing.Color;
using TextBox = System.Windows.Forms.TextBox;

namespace InventorProductionSuite.Modules.EcoComparator;

public sealed class EcoComparatorDialog : Form
{
    private readonly Inventor.Document _rootDoc;
    private readonly List<ScannedComponent> _components;
    private readonly SuiteSettings _settings;
    private EcoDiffReport? _diff;

    private readonly TextBox _txtCurrRev;
    private readonly Label _lblSummary;
    private readonly CheckBox _chkShowUnchanged;
    private readonly DataGridView _grid;

    public EcoComparatorDialog(Inventor.Document rootDoc, List<ScannedComponent> components, SuiteSettings settings)
    {
        _rootDoc = rootDoc;
        _components = components;
        _settings = settings;

        Text = $"ECO / Revision Diff & Delta Release — {InventorHelper.GetCleanDocumentName(rootDoc)}";
        Size = new Size(1220, 700);
        MinimumSize = new Size(920, 520);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        var topPanel = new Panel { Dock = DockStyle.Top, Height = 96, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(10, 6, 10, 6) };
        _lblSummary = new Label
        {
            Dock = DockStyle.Top,
            Height = 30,
            Font = new Font("Barlow", 10.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(27, 54, 93),
            Text = $"Current Assembly: {components.Count} unique parts. Save a Baseline Snapshot (.json) or load a previous revision to compare."
        };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill };
        flow.Controls.Add(new Label { Text = "Current Rev Tag:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        _txtCurrRev = new TextBox { Width = 100, Text = settings.DefaultRevision };
        flow.Controls.Add(_txtCurrRev);

        var btnSaveBase = new Button { Text = "1. Save Current Baseline (.json)", Width = 215, Height = 28, BackColor = Color.FromArgb(27, 54, 93), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(8, 2, 4, 0) };
        btnSaveBase.Click += (_, _) => SaveBaseline();
        flow.Controls.Add(btnSaveBase);

        var btnCompare = new Button { Text = "2. Load Previous Baseline & Diff...", Width = 230, Height = 28, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(4, 2, 10, 0) };
        btnCompare.Click += (_, _) => LoadAndCompare();
        flow.Controls.Add(btnCompare);

        _chkShowUnchanged = new CheckBox { Text = "Show Unchanged Parts", Checked = false, AutoSize = true, Margin = new Padding(6, 6, 0, 0) };
        _chkShowUnchanged.CheckedChanged += (_, _) => BindGrid();
        flow.Controls.Add(_chkShowUnchanged);

        topPanel.Controls.Add(flow);
        topPanel.Controls.Add(_lblSummary);

        _grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None
        };
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Change", FillWeight = 13 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Part Number", FillWeight = 14 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Part Name", FillWeight = 16 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Category", FillWeight = 11 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Old Qty", FillWeight = 7 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "New Qty", FillWeight = 7 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "What Changed", FillWeight = 28 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Shop Floor Action", FillWeight = 22 });

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 8, 10, 8), BackColor = Color.FromArgb(248, 250, 252) };
        var btnClose = new Button { Text = "Close", Width = 90, Height = 30 };
        btnClose.Click += (_, _) => Close();
        var btnDeltaDxf = new Button { Text = "Export Delta Laser DXFs (Changed/Added Only)", Width = 290, Height = 30, BackColor = Color.FromArgb(234, 88, 12), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnDeltaDxf.Click += (_, _) => ExportDeltaDxfs();
        var btnHtml = new Button { Text = "Export ECO HTML", Width = 140, Height = 30 };
        btnHtml.Click += (_, _) => ExportHtml();
        var btnExcel = new Button { Text = "Export ECO Excel (.xlsx)", Width = 175, Height = 30 };
        btnExcel.Click += (_, _) => ExportExcel();

        bottom.Controls.AddRange(new Control[] { btnClose, btnDeltaDxf, btnExcel, btnHtml });

        Controls.Add(_grid);
        Controls.Add(topPanel);
        Controls.Add(bottom);
    }

    private void SaveBaseline()
    {
        string docName = InventorHelper.GetCleanDocumentName(_rootDoc);
        string rev = InventorHelper.SanitizeFileName(_txtCurrRev.Text.Trim());
        using var sfd = new SaveFileDialog
        {
            Title = "Save ECO Revision Baseline Snapshot",
            Filter = "ECO Baseline Snapshot (*.eco.json)|*.eco.json|JSON (*.json)|*.json",
            FileName = $"{docName}_{rev}.eco.json"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        EcoSnapshot snap = EcoComparatorEngine.CaptureSnapshot(docName, _txtCurrRev.Text.Trim(), _components);
        EcoComparatorEngine.SaveSnapshot(snap, sfd.FileName);
        MessageBox.Show(this, $"Saved baseline snapshot ({snap.Parts.Count} parts) for '{snap.RevisionTag}':\n{sfd.FileName}", "ECO Baseline Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void LoadAndCompare()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Select Previous Revision Baseline (.eco.json)",
            Filter = "ECO Baseline Snapshot (*.eco.json;*.json)|*.eco.json;*.json"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            EcoSnapshot baseline = EcoComparatorEngine.LoadSnapshot(ofd.FileName);
            EcoSnapshot current = EcoComparatorEngine.CaptureSnapshot(InventorHelper.GetCleanDocumentName(_rootDoc), _txtCurrRev.Text.Trim(), _components);
            _diff = EcoComparatorEngine.Compare(baseline, current);

            _lblSummary.Text = $"ECO Diff ({_diff.BaselineRev} -> {_diff.CurrentRev}):  " +
                               $"Added: {_diff.AddedCount}  |  Geometry Modified: {_diff.GeometryChangedCount}  |  " +
                               $"Removed: {_diff.RemovedCount}  |  Qty Changed: {_diff.QtyChangedCount}  |  Unchanged: {_diff.UnchangedCount}";
            BindGrid();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not compare baseline:\n{ex.Message}", "ECO Diff - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void BindGrid()
    {
        _grid.Rows.Clear();
        if (_diff is null) return;

        IEnumerable<EcoDiffRow> rows = _chkShowUnchanged.Checked
            ? _diff.Rows
            : _diff.Rows.Where(r => r.ChangeKind != EcoChangeKind.Unchanged);

        foreach (EcoDiffRow r in rows.OrderBy(x => x.ChangeKind == EcoChangeKind.Unchanged ? 9 : (int)x.ChangeKind))
        {
            int idx = _grid.Rows.Add(r.ChangeKind.ToString(), r.PartNumber, r.PartName, r.Category, r.OldQty, r.NewQty, r.ChangeSummary, r.ShopAction);
            DataGridViewRow row = _grid.Rows[idx];
            row.DefaultCellStyle.BackColor = r.ChangeKind switch
            {
                EcoChangeKind.Added => Color.FromArgb(240, 253, 244),
                EcoChangeKind.Removed => Color.FromArgb(254, 242, 242),
                EcoChangeKind.GeometryModified => Color.FromArgb(255, 247, 237),
                EcoChangeKind.QuantityChanged => Color.FromArgb(254, 252, 232),
                _ => Color.White
            };
        }
    }

    private void ExportDeltaDxfs()
    {
        if (_diff is null)
        {
            MessageBox.Show(this, "Load a previous baseline snapshot first to identify changed/added parts.", "Delta DXF Pack", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var fbd = new FolderBrowserDialog
        {
            Description = "Select folder for ECO Delta Laser DXFs (Changed & Added Sheet Metal parts only)",
            SelectedPath = InventorHelper.GetDefaultOutputFolder(_rootDoc, "ECO_Delta_DXF")
        };
        if (fbd.ShowDialog(this) != DialogResult.OK) return;

        Cursor = Cursors.WaitCursor;
        try
        {
            var (exported, warnings) = EcoComparatorEngine.ExportDeltaDxfs(_diff, _components, fbd.SelectedPath, _settings);
            string warnLine = warnings.Count > 0 ? $"\nWarnings:\n- {string.Join("\n- ", warnings.Take(6))}" : "";
            MessageBox.Show(this, $"Exported {exported} changed/added Sheet Metal DXF(s) to:\n{fbd.SelectedPath}{warnLine}", "Delta DXF Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Process.Start(new ProcessStartInfo("explorer.exe", fbd.SelectedPath) { UseShellExecute = true });
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void ExportExcel()
    {
        if (_diff is null) return;
        using var sfd = new SaveFileDialog { Filter = "Excel Workbook (*.xlsx)|*.xlsx", FileName = $"{_diff.DocumentName}_ECO_Diff.xlsx" };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        EcoComparatorEngine.ExportToExcel(_diff, sfd.FileName);
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{sfd.FileName}\"") { UseShellExecute = true });
    }

    private void ExportHtml()
    {
        if (_diff is null) return;
        using var sfd = new SaveFileDialog { Filter = "HTML Report (*.html)|*.html", FileName = $"{_diff.DocumentName}_ECO_Diff.html" };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        EcoComparatorEngine.ExportToHtml(_diff, sfd.FileName);
        Process.Start(new ProcessStartInfo(sfd.FileName) { UseShellExecute = true });
    }
}
