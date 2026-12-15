using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Inventor;
using InventorProductionSuite.Core;
using Color = System.Drawing.Color;

namespace InventorProductionSuite.Modules.SheetNesting;

public sealed class SheetNestingDialog : Form
{
    private readonly Document _rootDoc;
    private readonly List<ScannedComponent> _components;
    private readonly SuiteSettings _settings;
    private NestingReport _report = new();
    private NestedSheetLayout? _selectedSheet;

    private readonly ComboBox _cmbPreset;
    private readonly NumericUpDown _numW;
    private readonly NumericUpDown _numH;
    private readonly NumericUpDown _numMargin;
    private readonly NumericUpDown _numKerf;
    private readonly NumericUpDown _numBatch;
    private readonly CheckBox _chkRotate;
    private readonly Label _lblKpi;
    private readonly ListBox _lstSheets;
    private readonly Panel _previewPanel;

    private static readonly Color[] Palette =
    {
        Color.FromArgb(215, 59, 130, 246),
        Color.FromArgb(215, 16, 185, 129),
        Color.FromArgb(215, 245, 158, 11),
        Color.FromArgb(215, 139, 92, 246),
        Color.FromArgb(215, 236, 72, 153),
        Color.FromArgb(215, 6, 182, 212),
        Color.FromArgb(215, 132, 204, 22),
        Color.FromArgb(215, 249, 115, 22),
        Color.FromArgb(215, 99, 102, 241),
        Color.FromArgb(215, 20, 184, 166)
    };

    public SheetNestingDialog(Document rootDoc, List<ScannedComponent> components, SuiteSettings settings)
    {
        _rootDoc = rootDoc;
        _components = components;
        _settings = settings;

        Text = $"2D Sheet Nesting & Material Utilization Estimator — {InventorHelper.GetCleanDocumentName(rootDoc)}";
        Size = new Size(1240, 750);
        MinimumSize = new Size(940, 560);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        // Top Controls
        var topPanel = new Panel { Dock = DockStyle.Top, Height = 98, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(10, 6, 10, 6) };
        _lblKpi = new Label { Dock = DockStyle.Top, Height = 30, Font = new Font("Barlow", 10.5f, FontStyle.Bold), ForeColor = Color.FromArgb(27, 54, 93) };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true };
        flow.Controls.Add(new Label { Text = "Stock Sheet:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        _cmbPreset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 148 };
        _cmbPreset.Items.AddRange(new object[] { "2500 × 1250 mm", "3000 × 1500 mm", "2440 × 1220 mm (4×8ft)", "2000 × 1000 mm", "Custom" });
        _cmbPreset.SelectedIndex = 0;
        _cmbPreset.SelectedIndexChanged += (_, _) => OnPresetChanged();
        flow.Controls.Add(_cmbPreset);

        flow.Controls.Add(new Label { Text = " W:", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numW = new NumericUpDown { Minimum = 200, Maximum = 12000, Value = (decimal)Math.Clamp(settings.SheetWidthMm, 200, 12000), Width = 68 };
        flow.Controls.Add(_numW);

        flow.Controls.Add(new Label { Text = " H:", AutoSize = true, Padding = new Padding(2, 6, 2, 0) });
        _numH = new NumericUpDown { Minimum = 200, Maximum = 6000, Value = (decimal)Math.Clamp(settings.SheetHeightMm, 200, 6000), Width = 68 };
        flow.Controls.Add(_numH);

        flow.Controls.Add(new Label { Text = " Margin:", AutoSize = true, Padding = new Padding(6, 6, 2, 0) });
        _numMargin = new NumericUpDown { Minimum = 0, Maximum = 100, DecimalPlaces = 1, Value = (decimal)Math.Clamp(settings.SheetEdgeMarginMm, 0, 100), Width = 54 };
        flow.Controls.Add(_numMargin);

        flow.Controls.Add(new Label { Text = " Kerf:", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numKerf = new NumericUpDown { Minimum = 0, Maximum = 50, DecimalPlaces = 1, Value = (decimal)Math.Clamp(settings.PartSpacingKerfMm, 0, 50), Width = 52 };
        flow.Controls.Add(_numKerf);

        flow.Controls.Add(new Label { Text = " Batch ×:", AutoSize = true, Padding = new Padding(6, 6, 2, 0) });
        _numBatch = new NumericUpDown { Minimum = 1, Maximum = 1000, Value = Math.Max(1, settings.BatchQuantityMultiplier), Width = 56 };
        flow.Controls.Add(_numBatch);

        _chkRotate = new CheckBox { Text = "Allow 90°", Checked = settings.Allow90DegRotation, AutoSize = true, Margin = new Padding(6, 5, 6, 0) };
        flow.Controls.Add(_chkRotate);

        var btnRun = new Button { Text = "Run Nesting", Height = 26, Width = 110, BackColor = Color.FromArgb(27, 54, 93), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnRun.Click += (_, _) => RunNesting();
        flow.Controls.Add(btnRun);

        topPanel.Controls.Add(flow);
        topPanel.Controls.Add(_lblKpi);

        // Split: Left sheet list, Right live visual preview
        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 330 };

        _previewPanel = new DoubleBufferedPanel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(248, 250, 252) };
        _previewPanel.Paint += OnPaintPreview;
        split.Panel2.Padding = new Padding(8);
        split.Panel2.Controls.Add(_previewPanel);

        _lstSheets = new ListBox
        {
            Dock = DockStyle.Fill,
            Font = new Font("Barlow", 9.5f),
            IntegralHeight = false,
            BorderStyle = BorderStyle.FixedSingle
        };
        _lstSheets.SelectedIndexChanged += (_, _) =>
        {
            _selectedSheet = _lstSheets.SelectedItem is SheetListEntry entry ? entry.Sheet : null;
            _previewPanel.Invalidate();
        };
        split.Panel1.Padding = new Padding(8);
        split.Panel1.Controls.Add(_lstSheets);

        // Bottom Bar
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
        var btnHtml = new Button { Text = "Export Visual HTML (SVG)", Width = 185, Height = 30 };
        btnHtml.Click += (_, _) => ExportHtml();
        var btnExcel = new Button { Text = "Export Purchasing Plan (.xlsx)", Width = 205, Height = 30, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnExcel.Click += (_, _) => ExportExcel();

        bottom.Controls.AddRange(new Control[] { btnClose, btnExcel, btnHtml });

        Controls.Add(split);
        Controls.Add(topPanel);
        Controls.Add(bottom);

        RunNesting();
    }

    private void OnPresetChanged()
    {
        switch (_cmbPreset.SelectedIndex)
        {
            case 0: _numW.Value = 2500; _numH.Value = 1250; break;
            case 1: _numW.Value = 3000; _numH.Value = 1500; break;
            case 2: _numW.Value = 2440; _numH.Value = 1220; break;
            case 3: _numW.Value = 2000; _numH.Value = 1000; break;
        }
    }

    private void RunNesting()
    {
        _settings.SheetWidthMm = (double)_numW.Value;
        _settings.SheetHeightMm = (double)_numH.Value;
        _settings.SheetEdgeMarginMm = (double)_numMargin.Value;
        _settings.PartSpacingKerfMm = (double)_numKerf.Value;
        _settings.Allow90DegRotation = _chkRotate.Checked;
        _settings.BatchQuantityMultiplier = (int)_numBatch.Value;
        _settings.Save();

        List<NestingPartRequest> reqs = SheetNestingEngine.FromComponents(_components, (int)_numBatch.Value);
        _report = SheetNestingEngine.RunNesting(
            InventorHelper.GetCleanDocumentName(_rootDoc),
            reqs,
            _settings.SheetWidthMm,
            _settings.SheetHeightMm,
            _settings.SheetEdgeMarginMm,
            _settings.PartSpacingKerfMm,
            _settings.Allow90DegRotation,
            _settings.BatchQuantityMultiplier);

        _lblKpi.Text = $"Total Raw Sheets Required: {_report.TotalSheetsRequired}  |  Parts Nested: {_report.TotalPartsPlaced}  |  " +
                       $"Overall Utilization: {_report.OverallUtilizationPercent:0.0}%  |  Scrap: {Math.Max(0, 100 - _report.OverallUtilizationPercent):0.0}%  |  " +
                       $"Est. Raw Sheet Weight: {_report.TotalRawMaterialKg:0.##} kg";

        _lstSheets.Items.Clear();
        foreach (MaterialNestingGroup g in _report.Groups)
        {
            foreach (NestedSheetLayout sh in g.Sheets)
            {
                _lstSheets.Items.Add(new SheetListEntry(sh, $"{g.Material} ({g.ThicknessMm:0.##}mm) — Sheet #{sh.SheetNumber}  [{sh.UtilizationPercent:0.0}% util, {sh.Placements.Count} pcs]"));
            }
            foreach (string oversized in g.OversizedParts)
            {
                _lstSheets.Items.Add($"[OVERSIZED] {g.Material} {g.ThicknessMm:0.##}mm: {oversized}");
            }
        }

        if (_lstSheets.Items.Count > 0)
        {
            _lstSheets.SelectedIndex = 0;
        }
        else
        {
            _selectedSheet = null;
            _previewPanel.Invalidate();
        }
    }

    private void OnPaintPreview(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.FromArgb(248, 250, 252));

        if (_selectedSheet is null)
        {
            using var f = new Font("Barlow", 11f);
            g.DrawString("No sheet metal blanks to nest (or select a sheet on the left).", f, Brushes.DimGray, 24, 24);
            return;
        }

        NestedSheetLayout sh = _selectedSheet;
        float pad = 34f;
        float availW = Math.Max(50, _previewPanel.ClientSize.Width - 2 * pad);
        float availH = Math.Max(50, _previewPanel.ClientSize.Height - 2 * pad - 28);
        float scale = (float)Math.Min(availW / sh.SheetWidthMm, availH / sh.SheetHeightMm);

        float drawW = (float)(sh.SheetWidthMm * scale);
        float drawH = (float)(sh.SheetHeightMm * scale);
        float ox = (_previewPanel.ClientSize.Width - drawW) / 2f;
        float oy = 36f + (availH - drawH) / 2f;

        // Title
        using (var titleFont = new Font("Barlow", 10.5f, FontStyle.Bold))
        {
            g.DrawString($"{sh.Material} {sh.ThicknessMm:0.##} mm — Sheet #{sh.SheetNumber}  ({sh.SheetWidthMm:0} × {sh.SheetHeightMm:0} mm)  |  Utilization: {sh.UtilizationPercent:0.0}%  |  Scrap: {sh.ScrapPercent:0.0}%",
                titleFont, Brushes.MidnightBlue, ox, 10f);
        }

        // Raw Sheet rectangle
        using (var sheetFill = new SolidBrush(Color.FromArgb(226, 232, 240)))
        using (var sheetBorder = new Pen(Color.FromArgb(30, 41, 59), 2f))
        {
            g.FillRectangle(sheetFill, ox, oy, drawW, drawH);
            g.DrawRectangle(sheetBorder, ox, oy, drawW, drawH);
        }

        // Usable edge-margin boundary
        float m = (float)(sh.EdgeMarginMm * scale);
        using (var marginPen = new Pen(Color.FromArgb(148, 163, 184), 1f) { DashStyle = DashStyle.Dash })
        {
            g.DrawRectangle(marginPen, ox + m, oy + m, Math.Max(1, drawW - 2 * m), Math.Max(1, drawH - 2 * m));
        }

        // Placed Blanks
        using var partBorder = new Pen(Color.FromArgb(15, 23, 42), 1.2f);
        using var labelFont = new Font("Barlow", 8f, FontStyle.Bold);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };

        foreach (PlacedBlank p in sh.Placements)
        {
            float px = ox + (float)(p.X * scale);
            float py = oy + (float)(p.Y * scale);
            float pw = Math.Max(2f, (float)(p.WidthMm * scale));
            float ph = Math.Max(2f, (float)(p.HeightMm * scale));

            using var brush = new SolidBrush(Palette[p.ColorIndex % Palette.Length]);
            g.FillRectangle(brush, px, py, pw, ph);
            g.DrawRectangle(partBorder, px, py, pw, ph);

            if (pw > 38 && ph > 18)
            {
                string lbl = ph > 34
                    ? $"{p.PartName}\n{p.WidthMm:0}×{p.HeightMm:0}{(p.Rotated90 ? " ↻" : "")}"
                    : p.PartName;
                g.DrawString(lbl, labelFont, Brushes.White, new RectangleF(px + 2, py + 2, pw - 4, ph - 4), sf);
            }
        }
    }

    private void ExportExcel()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Export 2D Nesting Purchasing Plan",
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            FileName = $"{_report.DocumentName}_Sheet_Nesting.xlsx"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        SheetNestingEngine.ExportToExcel(_report, sfd.FileName);
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{sfd.FileName}\"") { UseShellExecute = true });
    }

    private void ExportHtml()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Export Visual Sheet Nesting Layout (HTML)",
            Filter = "HTML Report (*.html)|*.html",
            FileName = $"{_report.DocumentName}_Sheet_Nesting.html"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        SheetNestingEngine.ExportVisualHtml(_report, sfd.FileName);
        Process.Start(new ProcessStartInfo(sfd.FileName) { UseShellExecute = true });
    }

    private sealed class SheetListEntry
    {
        public NestedSheetLayout Sheet { get; }
        private readonly string _label;
        public SheetListEntry(NestedSheetLayout sheet, string label) { Sheet = sheet; _label = label; }
        public override string ToString() => _label;
    }

    private sealed class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel() => DoubleBuffered = true;
    }
}
