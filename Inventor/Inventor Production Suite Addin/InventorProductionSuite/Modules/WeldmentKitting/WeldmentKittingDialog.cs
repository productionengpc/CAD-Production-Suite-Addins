using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Inventor;
using InventorProductionSuite.Core;
using Color = System.Drawing.Color;

namespace InventorProductionSuite.Modules.WeldmentKitting;

public sealed class WeldmentKittingDialog : Form
{
    private readonly Inventor.Application _app;
    private readonly Document _rootDoc;
    private readonly List<ScannedComponent> _components;
    private readonly SuiteSettings _settings;
    private WeldmentKittingReport _report = new();

    private readonly NumericUpDown _numBarLen;
    private readonly NumericUpDown _numKerf;
    private readonly NumericUpDown _numTrim;
    private readonly NumericUpDown _numBatch;
    private readonly Label _lblSummary;
    private readonly DataGridView _gridCuts;
    private readonly DataGridView _gridBars;
    private readonly DataGridView _gridHardware;

    public WeldmentKittingDialog(Inventor.Application app, Document rootDoc, List<ScannedComponent> components, SuiteSettings settings)
    {
        _app = app;
        _rootDoc = rootDoc;
        _components = components;
        _settings = settings;

        Text = $"Weldment Cut-List, 1D Bar Nesting & Hardware Kitting — {InventorHelper.GetCleanDocumentName(rootDoc)}";
        Size = new Size(1220, 720);
        MinimumSize = new Size(920, 540);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        var topPanel = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(10, 6, 10, 6) };
        _lblSummary = new Label { Dock = DockStyle.Top, Height = 30, Font = new Font("Barlow", 10.5f, FontStyle.Bold), ForeColor = Color.FromArgb(27, 54, 93) };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill };
        flow.Controls.Add(new Label { Text = "Stock Bar Length (mm):", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        _numBarLen = new NumericUpDown { Minimum = 500, Maximum = 15000, Increment = 500, Value = (decimal)Math.Clamp(settings.StandardBarLengthMm, 500, 15000), Width = 78 };
        flow.Controls.Add(_numBarLen);

        flow.Controls.Add(new Label { Text = "  Saw Kerf (mm):", AutoSize = true, Padding = new Padding(6, 6, 4, 0) });
        _numKerf = new NumericUpDown { Minimum = 0, Maximum = 25, DecimalPlaces = 1, Value = (decimal)Math.Clamp(settings.SawKerfMm, 0, 25), Width = 54 };
        flow.Controls.Add(_numKerf);

        flow.Controls.Add(new Label { Text = "  End Trim (mm):", AutoSize = true, Padding = new Padding(6, 6, 4, 0) });
        _numTrim = new NumericUpDown { Minimum = 0, Maximum = 150, DecimalPlaces = 0, Value = (decimal)Math.Clamp(settings.BarEndTrimMm, 0, 150), Width = 56 };
        flow.Controls.Add(_numTrim);

        flow.Controls.Add(new Label { Text = "  Batch ×:", AutoSize = true, Padding = new Padding(6, 6, 4, 0) });
        _numBatch = new NumericUpDown { Minimum = 1, Maximum = 1000, Value = Math.Max(1, settings.BatchQuantityMultiplier), Width = 58 };
        flow.Controls.Add(_numBatch);

        var btnRecalc = new Button { Text = "Recalculate Nesting", Height = 26, Width = 148, BackColor = Color.FromArgb(27, 54, 93), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(10, 2, 0, 0) };
        btnRecalc.Click += (_, _) => Recalculate();
        flow.Controls.Add(btnRecalc);

        topPanel.Controls.Add(flow);
        topPanel.Controls.Add(_lblSummary);

        var tabs = new TabControl { Dock = DockStyle.Fill };

        _gridCuts = MakeGrid();
        _gridCuts.Columns.Add("Prof", "Profile");
        _gridCuts.Columns.Add("Mat", "Material");
        _gridCuts.Columns.Add("PN", "Part Number");
        _gridCuts.Columns.Add("Name", "Part Name");
        _gridCuts.Columns.Add("Len", "Cut Length (mm)");
        _gridCuts.Columns.Add("A1", "Start Miter (°)");
        _gridCuts.Columns.Add("A2", "End Miter (°)");
        _gridCuts.Columns.Add("Qty", "Total Qty");
        _gridCuts.Columns.Add("Mass", "Mass (kg)");

        _gridBars = MakeGrid();
        _gridBars.Columns.Add("Prof", "Profile");
        _gridBars.Columns.Add("Mat", "Material");
        _gridBars.Columns.Add("Bar", "Bar #");
        _gridBars.Columns.Add("Used", "Used (mm)");
        _gridBars.Columns.Add("Drop", "Offcut Drop (mm)");
        _gridBars.Columns.Add("Util", "Util %");
        _gridBars.Columns.Add("Seq", "Cut Sequence on Stock Bar");

        _gridHardware = MakeGrid();
        _gridHardware.Columns.Add("Cat", "Category");
        _gridHardware.Columns.Add("PN", "Part Number");
        _gridHardware.Columns.Add("Name", "Part Name");
        _gridHardware.Columns.Add("Desc", "Description");
        _gridHardware.Columns.Add("Vendor", "Vendor");
        _gridHardware.Columns.Add("UQty", "Unit Qty");
        _gridHardware.Columns.Add("TQty", "Total Pick Qty");
        _gridHardware.Columns.Add("Mass", "Mass (kg)");

        var t1 = new TabPage("Tube & Frame Cut-List"); t1.Controls.Add(_gridCuts);
        var t2 = new TabPage("1D Stock Bar Saw Nesting"); t2.Controls.Add(_gridBars);
        var t3 = new TabPage("Hardware & Fastener Pick-List"); t3.Controls.Add(_gridHardware);
        tabs.TabPages.AddRange(new[] { t1, t2, t3 });

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(10, 8, 10, 8),
            BackColor = Color.FromArgb(248, 250, 252)
        };
        var btnClose = new Button { Text = "Close", Width = 90, Height = 30 };
        btnClose.Click += (_, _) => Close();
        var btnStep = new Button { Text = "Export Tube/CNC STEP Files", Width = 190, Height = 30 };
        btnStep.Click += (_, _) => ExportStepFiles();
        var btnHtml = new Button { Text = "Export Printable Shop HTML", Width = 190, Height = 30 };
        btnHtml.Click += (_, _) => ExportHtml();
        var btnExcel = new Button { Text = "Export Excel (.xlsx)", Width = 155, Height = 30, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnExcel.Click += (_, _) => ExportExcel();

        bottom.Controls.AddRange(new Control[] { btnClose, btnExcel, btnHtml, btnStep });

        Controls.Add(tabs);
        Controls.Add(topPanel);
        Controls.Add(bottom);

        Recalculate();
    }

    private static DataGridView MakeGrid() => new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells,
        RowHeadersVisible = false,
        BackgroundColor = Color.White,
        BorderStyle = BorderStyle.None
    };

    private void Recalculate()
    {
        _settings.StandardBarLengthMm = (double)_numBarLen.Value;
        _settings.SawKerfMm = (double)_numKerf.Value;
        _settings.BarEndTrimMm = (double)_numTrim.Value;
        _settings.BatchQuantityMultiplier = (int)_numBatch.Value;
        _settings.Save();

        _report = WeldmentKittingEngine.BuildReport(
            InventorHelper.GetCleanDocumentName(_rootDoc),
            _components,
            _settings.StandardBarLengthMm,
            _settings.SawKerfMm,
            _settings.BarEndTrimMm,
            _settings.BatchQuantityMultiplier);

        _lblSummary.Text = $"Structural Tube Parts: {_report.TubeCuts.Count} ({_report.TotalTubePieces} pcs)  |  " +
                           $"Stock Bars Needed ({_report.StandardBarLengthMm:0}mm): {_report.TotalStockBarsRequired}  |  " +
                           $"Hardware/Purchased SKUs: {_report.HardwareKit.Count} ({_report.TotalHardwarePieces} pcs to pick)";

        _gridCuts.Rows.Clear();
        foreach (TubeCutLine t in _report.TubeCuts)
        {
            _gridCuts.Rows.Add(t.Profile, t.Material, t.PartNumber, t.PartName, t.CutLengthMm.ToString("0.#"),
                t.MiterStartDeg.ToString("0.#"), t.MiterEndDeg.ToString("0.#"), t.TotalQty, t.TotalMassKg.ToString("0.##"));
        }

        _gridBars.Rows.Clear();
        foreach (StockBarPlan b in _report.BarPlans)
        {
            string seq = string.Join(" + ", b.Cuts.Select(c => $"{c.LengthMm:0.#} ({c.PartName})"));
            _gridBars.Rows.Add(b.Profile, b.Material, $"#{b.BarNumber}", b.UsedLengthMm.ToString("0.#"),
                b.RemainingDropMm.ToString("0.#"), $"{b.UtilizationPercent:0.0}%", seq);
        }

        _gridHardware.Rows.Clear();
        foreach (HardwareKitLine h in _report.HardwareKit)
        {
            _gridHardware.Rows.Add(h.Category, h.PartNumber, h.PartName, h.Description, h.Vendor, h.UnitQty, h.TotalQty, h.TotalMassKg.ToString("0.###"));
        }
    }

    private void ExportStepFiles()
    {
        var targets = _components
            .Where(c => c.Category is ComponentCategory.TubeOrFrame or ComponentCategory.MachinedOrSolid && c.PartDocument is not null)
            .ToList();

        if (targets.Count == 0)
        {
            MessageBox.Show(this, "No structural tube or CNC/solid parts were found to export as STEP.", "Export STEP", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var fbd = new FolderBrowserDialog
        {
            Description = "Select folder for Tube / CNC STEP (.stp) export",
            SelectedPath = InventorHelper.GetDefaultOutputFolder(_rootDoc, "STEP")
        };
        if (fbd.ShowDialog(this) != DialogResult.OK) return;

        Cursor = Cursors.WaitCursor;
        int ok = 0, fail = 0;
        try
        {
            Directory.CreateDirectory(fbd.SelectedPath);
            foreach (ScannedComponent c in targets)
            {
                string sub = c.Category == ComponentCategory.TubeOrFrame ? "TubeLaser_STEP" : "CNC_Machined_STEP";
                string outPath = System.IO.Path.Combine(fbd.SelectedPath, sub, $"{InventorHelper.SanitizeFileName(c.PartName)}_Qty{c.Quantity * (int)_numBatch.Value}.stp");
                if (InventorHelper.TryExportStep(_app, c.Document, outPath, out _)) ok++; else fail++;
            }
        }
        finally
        {
            Cursor = Cursors.Default;
        }

        MessageBox.Show(this, $"Exported {ok} STEP file(s) ({fail} failed) to:\n{fbd.SelectedPath}", "STEP Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
        Process.Start(new ProcessStartInfo("explorer.exe", fbd.SelectedPath) { UseShellExecute = true });
    }

    private void ExportExcel()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Export Weldment & Hardware Kit (Excel)",
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            FileName = $"{_report.DocumentName}_Weldment_Hardware_Kit.xlsx"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        WeldmentKittingEngine.ExportToExcel(_report, sfd.FileName);
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{sfd.FileName}\"") { UseShellExecute = true });
    }

    private void ExportHtml()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Export Shop Floor Saw & Kitting Sheet (HTML)",
            Filter = "HTML Report (*.html)|*.html",
            FileName = $"{_report.DocumentName}_Shop_Saw_Kit.html"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        WeldmentKittingEngine.ExportShopHtml(_report, sfd.FileName);
        Process.Start(new ProcessStartInfo(sfd.FileName) { UseShellExecute = true });
    }
}
