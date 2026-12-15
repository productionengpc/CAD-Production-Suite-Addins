using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Inventor;
using InventorProductionSuite.Core;
using Color = System.Drawing.Color;

namespace InventorProductionSuite.Modules.ProductionBom;

public sealed class ProductionBomDialog : Form
{
    private readonly Document _rootDoc;
    private readonly List<ScannedComponent> _components;
    private readonly SuiteSettings _settings;
    private ProductionBomReport _report = new();

    private readonly NumericUpDown _numBatch;
    private readonly NumericUpDown _numSteelRate;
    private readonly NumericUpDown _numSsRate;
    private readonly NumericUpDown _numAlRate;
    private readonly NumericUpDown _numLaserRate;
    private readonly NumericUpDown _numBendRate;
    private readonly NumericUpDown _numPaintRate;
    private readonly Label _lblKpis;
    private readonly DataGridView _gridBom;
    private readonly DataGridView _gridRollup;

    public ProductionBomDialog(Document rootDoc, List<ScannedComponent> components, SuiteSettings settings)
    {
        _rootDoc = rootDoc;
        _components = components;
        _settings = settings;

        Text = $"Production BOM, Cut-List & Cost Estimator — {InventorHelper.GetCleanDocumentName(rootDoc)}";
        Size = new Size(1280, 760);
        MinimumSize = new Size(980, 580);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        // Top Rates + KPI Panel
        var topPanel = new Panel { Dock = DockStyle.Top, Height = 104, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(10, 6, 10, 6) };

        _lblKpis = new Label
        {
            Dock = DockStyle.Top,
            Height = 32,
            Font = new Font("Barlow", 10.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(27, 54, 93)
        };

        var ratesFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true };
        ratesFlow.Controls.Add(new Label { Text = "Batch Qty:", AutoSize = true, Padding = new Padding(0, 6, 2, 0) });
        _numBatch = MakeNum(1, 10000, 0, Math.Max(1, settings.BatchQuantityMultiplier), 60);
        ratesFlow.Controls.Add(_numBatch);

        ratesFlow.Controls.Add(new Label { Text = "  MS/kg:", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numSteelRate = MakeNum(0, 100, 2, (decimal)settings.DefaultSteelPricePerKg, 62);
        ratesFlow.Controls.Add(_numSteelRate);

        ratesFlow.Controls.Add(new Label { Text = "  SS/kg:", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numSsRate = MakeNum(0, 100, 2, (decimal)settings.StainlessPricePerKg, 62);
        ratesFlow.Controls.Add(_numSsRate);

        ratesFlow.Controls.Add(new Label { Text = "  Al/kg:", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numAlRate = MakeNum(0, 100, 2, (decimal)settings.AluminumPricePerKg, 62);
        ratesFlow.Controls.Add(_numAlRate);

        ratesFlow.Controls.Add(new Label { Text = "  Laser/m:", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numLaserRate = MakeNum(0, 50, 2, (decimal)settings.LaserCutRatePerMeter, 60);
        ratesFlow.Controls.Add(_numLaserRate);

        ratesFlow.Controls.Add(new Label { Text = "  Bend/ea:", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numBendRate = MakeNum(0, 50, 2, (decimal)settings.BendCostPerBend, 58);
        ratesFlow.Controls.Add(_numBendRate);

        ratesFlow.Controls.Add(new Label { Text = "  Paint/m²:", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numPaintRate = MakeNum(0, 200, 2, (decimal)settings.PowderCoatCostPerSqM, 62);
        ratesFlow.Controls.Add(_numPaintRate);

        var btnRecalc = new Button { Text = "Recalculate", Height = 26, Width = 100, BackColor = Color.FromArgb(27, 54, 93), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(8, 2, 0, 0) };
        btnRecalc.Click += (_, _) => Recalculate();
        ratesFlow.Controls.Add(btnRecalc);

        topPanel.Controls.Add(ratesFlow);
        topPanel.Controls.Add(_lblKpis);

        // Tabs: Detailed BOM + Material Purchasing Rollup
        var tabs = new TabControl { Dock = DockStyle.Fill };
        var tabBom = new TabPage("Detailed Production BOM & Costing");
        var tabMat = new TabPage("Material Purchasing Rollup");

        _gridBom = CreateReadOnlyGrid();
        _gridBom.Columns.Add("Item", "#");
        _gridBom.Columns.Add("PN", "Part Number");
        _gridBom.Columns.Add("Name", "Part Name");
        _gridBom.Columns.Add("Cat", "Category");
        _gridBom.Columns.Add("Mat", "Material");
        _gridBom.Columns.Add("Thk", "Thk (mm)");
        _gridBom.Columns.Add("Blank", "Blank L×W (mm)");
        _gridBom.Columns.Add("Qty", "Total Qty");
        _gridBom.Columns.Add("Mass", "Mass (kg)");
        _gridBom.Columns.Add("Area", "Paint Area (m²)");
        _gridBom.Columns.Add("Cut", "Laser (m)");
        _gridBom.Columns.Add("Bends", "Bends");
        _gridBom.Columns.Add("Route", "Route");
        _gridBom.Columns.Add("Cost", "Est. Cost");
        tabBom.Controls.Add(_gridBom);

        _gridRollup = CreateReadOnlyGrid();
        _gridRollup.Columns.Add("Mat", "Material");
        _gridRollup.Columns.Add("Thk", "Thickness / Profile");
        _gridRollup.Columns.Add("Parts", "Unique Parts");
        _gridRollup.Columns.Add("Pcs", "Total Pieces");
        _gridRollup.Columns.Add("Mass", "Net Mass (kg)");
        _gridRollup.Columns.Add("Blank", "Blank Area (m²)");
        _gridRollup.Columns.Add("Cost", "Est. Material Cost");
        tabMat.Controls.Add(_gridRollup);

        tabs.TabPages.Add(tabBom);
        tabs.TabPages.Add(tabMat);

        // Bottom Export Bar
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

        var btnHtml = new Button { Text = "Export HTML Cost Sheet", Width = 170, Height = 30 };
        btnHtml.Click += (_, _) => ExportHtml();

        var btnCsv = new Button { Text = "Export CSV", Width = 110, Height = 30 };
        btnCsv.Click += (_, _) => ExportCsv();

        var btnExcel = new Button { Text = "Export Multi-Sheet Excel (.xlsx)", Width = 220, Height = 30, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnExcel.Click += (_, _) => ExportExcel();

        bottom.Controls.AddRange(new Control[] { btnClose, btnExcel, btnHtml, btnCsv });

        Controls.Add(tabs);
        Controls.Add(topPanel);
        Controls.Add(bottom);

        Recalculate();
    }

    private static NumericUpDown MakeNum(decimal min, decimal max, int dp, decimal val, int width) =>
        new() { Minimum = min, Maximum = max, DecimalPlaces = dp, Value = Math.Clamp(val, min, max), Width = width };

    private static DataGridView CreateReadOnlyGrid() => new()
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
        _settings.BatchQuantityMultiplier = (int)_numBatch.Value;
        _settings.DefaultSteelPricePerKg = (double)_numSteelRate.Value;
        _settings.StainlessPricePerKg = (double)_numSsRate.Value;
        _settings.AluminumPricePerKg = (double)_numAlRate.Value;
        _settings.LaserCutRatePerMeter = (double)_numLaserRate.Value;
        _settings.BendCostPerBend = (double)_numBendRate.Value;
        _settings.PowderCoatCostPerSqM = (double)_numPaintRate.Value;
        _settings.Save();

        _report = ProductionBomCalculator.BuildReport(
            InventorHelper.GetCleanDocumentName(_rootDoc),
            _components,
            _settings,
            (int)_numBatch.Value);

        string c = _report.Currency;
        _lblKpis.Text = $"Items: {_report.TotalUniqueParts} ({_report.TotalPartInstances} pcs)  |  " +
                        $"Mass: {_report.TotalMassKg:0.##} kg  |  Paint Area: {_report.TotalPaintAreaSqM:0.##} m²  |  " +
                        $"Laser: {_report.TotalLaserCutMeters:0.#} m  |  Bends: {_report.TotalBends}  |  " +
                        $"Est. Total: {c}{_report.GrandTotalCost:N2}  (Mat {c}{_report.TotalMaterialCost:N2}, Laser {c}{_report.TotalLaserCost:N2}, Bend {c}{_report.TotalBendCost:N2}, Paint {c}{_report.TotalFinishCost:N2})";

        _gridBom.Rows.Clear();
        foreach (BomLineItem l in _report.Lines)
        {
            ScannedComponent comp = l.Component;
            string blank = comp.Category == ComponentCategory.SheetMetal && comp.BlankLengthMm > 0
                ? $"{comp.BlankLengthMm:0.#} × {comp.BlankWidthMm:0.#}"
                : (comp.Category == ComponentCategory.TubeOrFrame ? $"L={comp.FrameCutLengthMm:0.#}" : "");

            _gridBom.Rows.Add(
                l.ItemNo, comp.PartNumber, comp.PartName, comp.Category.ToString(), comp.Material,
                comp.ThicknessMm > 0 ? comp.ThicknessMm.ToString("0.##") : "",
                blank, l.TotalQty, l.TotalMassKg.ToString("0.###"), l.TotalSurfaceAreaSqM.ToString("0.###"),
                l.LaserCutMeters.ToString("0.##"), l.TotalBends, comp.ProcessRoute, $"{c}{l.ExtendedTotalCost:N2}");
        }

        _gridRollup.Rows.Clear();
        foreach (MaterialRollupRow r in _report.MaterialRollup)
        {
            _gridRollup.Rows.Add(r.Material, r.ThicknessLabel, r.UniqueParts, r.TotalPieceCount,
                r.TotalNetMassKg.ToString("0.##"), r.TotalGrossBlankSqM.ToString("0.###"), $"{c}{r.EstimatedMaterialCost:N2}");
        }
    }

    private void ExportExcel()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Export Production BOM (Excel)",
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            FileName = $"{_report.DocumentName}_Production_BOM.xlsx"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        ProductionBomCalculator.ExportToExcel(_report, sfd.FileName);
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{sfd.FileName}\"") { UseShellExecute = true });
    }

    private void ExportCsv()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Export Production BOM (CSV)",
            Filter = "CSV File (*.csv)|*.csv",
            FileName = $"{_report.DocumentName}_Production_BOM.csv"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        ProductionBomCalculator.ExportToCsv(_report, sfd.FileName);
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{sfd.FileName}\"") { UseShellExecute = true });
    }

    private void ExportHtml()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Export Production Cost Sheet (HTML)",
            Filter = "HTML Report (*.html)|*.html",
            FileName = $"{_report.DocumentName}_Cost_Sheet.html"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        ProductionBomCalculator.ExportToHtml(_report, sfd.FileName);
        Process.Start(new ProcessStartInfo(sfd.FileName) { UseShellExecute = true });
    }
}
