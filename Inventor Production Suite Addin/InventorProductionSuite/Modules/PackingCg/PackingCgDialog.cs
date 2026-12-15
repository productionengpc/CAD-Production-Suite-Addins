using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using InventorProductionSuite.Core;
using Color = System.Drawing.Color;

namespace InventorProductionSuite.Modules.PackingCg;

public sealed class PackingCgDialog : Form
{
    private readonly Inventor.Document _rootDoc;
    private readonly SuiteSettings _settings;
    private PackingCgReport _report;

    private readonly NumericUpDown _numSideClr;
    private readonly NumericUpDown _numTopClr;
    private readonly NumericUpDown _numPalletH;
    private readonly NumericUpDown _numTarePct;
    private readonly Label _lblSummary;
    private readonly Panel _canvas;

    public PackingCgDialog(Inventor.Document rootDoc, SuiteSettings settings)
    {
        _rootDoc = rootDoc;
        _settings = settings;
        _report = PackingCgEngine.AnalyzeDocument(rootDoc, settings);

        Text = $"Packing, Crating & Center-of-Gravity (CG) Sheet — {_report.DocumentName}";
        Size = new Size(920, 620);
        MinimumSize = new Size(760, 500);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        var top = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(10, 6, 10, 6) };
        _lblSummary = new Label { Dock = DockStyle.Top, Height = 32, Font = new Font("Barlow", 10.5f, FontStyle.Bold), ForeColor = Color.FromArgb(27, 54, 93) };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill };
        flow.Controls.Add(new Label { Text = "Side Clr (mm):", AutoSize = true, Padding = new Padding(0, 6, 2, 0) });
        _numSideClr = new NumericUpDown { Minimum = 0, Maximum = 500, Value = (decimal)settings.CrateClearanceSideMm, Width = 60 };
        flow.Controls.Add(_numSideClr);

        flow.Controls.Add(new Label { Text = "  Top Clr (mm):", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numTopClr = new NumericUpDown { Minimum = 0, Maximum = 500, Value = (decimal)settings.CrateClearanceTopMm, Width = 60 };
        flow.Controls.Add(_numTopClr);

        flow.Controls.Add(new Label { Text = "  Pallet Base (mm):", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numPalletH = new NumericUpDown { Minimum = 0, Maximum = 400, Value = (decimal)settings.PalletBaseHeightMm, Width = 62 };
        flow.Controls.Add(_numPalletH);

        flow.Controls.Add(new Label { Text = "  Tare %:", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numTarePct = new NumericUpDown { Minimum = 0, Maximum = 50, DecimalPlaces = 1, Value = (decimal)settings.CrateTareWeightPercent, Width = 54 };
        flow.Controls.Add(_numTarePct);

        var btnRecalc = new Button { Text = "Update Crate & CG", Width = 145, Height = 26, BackColor = Color.FromArgb(27, 54, 93), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(8, 2, 0, 0) };
        btnRecalc.Click += (_, _) => Recalculate();
        flow.Controls.Add(btnRecalc);

        top.Controls.Add(flow);
        top.Controls.Add(_lblSummary);

        _canvas = new BufferedPanel { Dock = DockStyle.Fill, BackColor = Color.White };
        _canvas.Paint += OnPaintDiagram;

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 8, 10, 8), BackColor = Color.FromArgb(248, 250, 252) };
        var btnClose = new Button { Text = "Close", Width = 90, Height = 30 };
        btnClose.Click += (_, _) => Close();
        var btnHtml = new Button { Text = "Export Packing Sheet (HTML)", Width = 195, Height = 30 };
        btnHtml.Click += (_, _) => ExportHtml();
        var btnExcel = new Button { Text = "Export Excel (.xlsx)", Width = 155, Height = 30, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnExcel.Click += (_, _) => ExportExcel();
        bottom.Controls.AddRange(new Control[] { btnClose, btnExcel, btnHtml });

        Controls.Add(_canvas);
        Controls.Add(top);
        Controls.Add(bottom);

        RefreshUi();
    }

    private void Recalculate()
    {
        _settings.CrateClearanceSideMm = (double)_numSideClr.Value;
        _settings.CrateClearanceTopMm = (double)_numTopClr.Value;
        _settings.PalletBaseHeightMm = (double)_numPalletH.Value;
        _settings.CrateTareWeightPercent = (double)_numTarePct.Value;
        _settings.Save();

        _report = PackingCgEngine.AnalyzeDocument(_rootDoc, _settings);
        RefreshUi();
    }

    private void RefreshUi()
    {
        _lblSummary.Text = $"Crate: {_report.CrateLengthMm:0} × {_report.CrateWidthMm:0} × {_report.CrateHeightMm:0} mm  |  " +
                           $"Net: {_report.NetMassKg:0.#} kg  |  Gross: {_report.GrossShippingWeightKg:0.#} kg  |  Vol: {_report.ShippingVolumeCbm:0.###} m³  |  {_report.RecommendedCarrier}";
        _lblSummary.ForeColor = _report.IsCgUnbalanced ? Color.FromArgb(180, 83, 9) : Color.FromArgb(27, 54, 93);
        _canvas.Invalidate();
    }

    private void OnPaintDiagram(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.White);

        int w = _canvas.ClientSize.Width;
        int h = _canvas.ClientSize.Height;
        int halfW = w / 2;

        // Left: Top Plan View (X vs Z) with CG marker
        DrawCrateView(g, new RectangleF(24, 30, halfW - 44, h - 120),
            "TOP PLAN VIEW (L × W) — Lifting CG Balance",
            _report.CrateLengthMm, _report.CrateWidthMm,
            _report.ProductLengthMm, _report.ProductWidthMm,
            _report.CgOffsetXMm, _report.CgOffsetZMm);

        // Right: Front Elevation (L × H) with Pallet & CG height
        DrawCrateView(g, new RectangleF(halfW + 20, 30, halfW - 44, h - 120),
            "FRONT ELEVATION (L × H) — Pallet & CG Height",
            _report.CrateLengthMm, _report.CrateHeightMm,
            _report.ProductLengthMm, _report.ProductHeightMm,
            _report.CgOffsetXMm, -_report.CgOffsetYMm);

        // Bottom Advisory banner
        RectangleF banner = new(24, h - 72, w - 48, 54);
        using var bg = new SolidBrush(_report.IsCgUnbalanced ? Color.FromArgb(254, 243, 199) : Color.FromArgb(220, 252, 231));
        using var bd = new Pen(_report.IsCgUnbalanced ? Color.FromArgb(217, 119, 6) : Color.FromArgb(22, 163, 74), 1.5f);
        g.FillRectangle(bg, banner);
        g.DrawRectangle(bd, banner.X, banner.Y, banner.Width, banner.Height);
        using var fnt = new Font("Barlow", 9.5f, FontStyle.Bold);
        g.DrawString(_report.LiftingAdvisory + $"\nCG Offsets: dX={_report.CgOffsetXMm:+0.#;-0.#;0}mm ({_report.CgOffsetXPct:0.0}%), dZ={_report.CgOffsetZMm:+0.#;-0.#;0}mm ({_report.CgOffsetZPct:0.0}%), dY={_report.CgOffsetYMm:+0.#;-0.#;0}mm",
            fnt, Brushes.Black, new RectangleF(banner.X + 10, banner.Y + 6, banner.Width - 20, banner.Height - 10));
    }

    private static void DrawCrateView(Graphics g, RectangleF area, string title, double outerW, double outerH, double innerW, double innerH, double cgDx, double cgDy)
    {
        using var titleF = new Font("Barlow", 9.5f, FontStyle.Bold);
        g.DrawString(title, titleF, Brushes.MidnightBlue, area.X, area.Y - 22);

        float scale = (float)Math.Min((area.Width - 20) / Math.Max(1, outerW), (area.Height - 20) / Math.Max(1, outerH));
        float dw = (float)(outerW * scale);
        float dh = (float)(outerH * scale);
        float ox = area.X + (area.Width - dw) / 2f;
        float oy = area.Y + (area.Height - dh) / 2f;

        using var crateFill = new SolidBrush(Color.FromArgb(254, 243, 199));
        using var cratePen = new Pen(Color.FromArgb(146, 64, 14), 2f);
        g.FillRectangle(crateFill, ox, oy, dw, dh);
        g.DrawRectangle(cratePen, ox, oy, dw, dh);

        float pw = (float)(innerW * scale);
        float ph = (float)(innerH * scale);
        float px = ox + (dw - pw) / 2f;
        float py = oy + (dh - ph) / 2f;
        using var prodFill = new SolidBrush(Color.FromArgb(219, 234, 254));
        using var prodPen = new Pen(Color.FromArgb(30, 64, 175), 1.5f);
        g.FillRectangle(prodFill, px, py, pw, ph);
        g.DrawRectangle(prodPen, px, py, pw, ph);

        // Geometric Center Crosshair (dashed gray)
        float cx = ox + dw / 2f;
        float cy = oy + dh / 2f;
        using var dash = new Pen(Color.Gray, 1f) { DashStyle = DashStyle.Dash };
        g.DrawLine(dash, ox, cy, ox + dw, cy);
        g.DrawLine(dash, cx, oy, cx, oy + dh);

        // Actual CG symbol
        float gx = cx + (float)(cgDx * scale);
        float gy = cy + (float)(cgDy * scale);
        float r = 9f;
        g.FillEllipse(Brushes.White, gx - r, gy - r, 2 * r, 2 * r);
        g.FillPie(Brushes.Crimson, gx - r, gy - r, 2 * r, 2 * r, 0, 90);
        g.FillPie(Brushes.Crimson, gx - r, gy - r, 2 * r, 2 * r, 180, 90);
        g.DrawEllipse(Pens.Black, gx - r, gy - r, 2 * r, 2 * r);
        g.DrawString("CG", titleF, Brushes.Crimson, gx + 10, gy - 8);
    }

    private void ExportExcel()
    {
        using var sfd = new SaveFileDialog { Filter = "Excel Workbook (*.xlsx)|*.xlsx", FileName = $"{_report.DocumentName}_Packing_CG.xlsx" };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        PackingCgEngine.ExportToExcel(_report, sfd.FileName);
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{sfd.FileName}\"") { UseShellExecute = true });
    }

    private void ExportHtml()
    {
        using var sfd = new SaveFileDialog { Filter = "HTML Report (*.html)|*.html", FileName = $"{_report.DocumentName}_Packing_CG.html" };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        PackingCgEngine.ExportToHtml(_report, sfd.FileName);
        Process.Start(new ProcessStartInfo(sfd.FileName) { UseShellExecute = true });
    }

    private sealed class BufferedPanel : Panel { public BufferedPanel() => DoubleBuffered = true; }
}
