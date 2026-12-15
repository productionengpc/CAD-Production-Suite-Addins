using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using InventorProductionSuite.Core;
using Color = System.Drawing.Color;

namespace InventorProductionSuite.Modules.PemHoleValidator;

public sealed class PemHoleValidatorDialog : Form
{
    private readonly PemHoleReport _report;

    public PemHoleValidatorDialog(PemHoleReport report)
    {
        _report = report;

        Text = $"PEM / Clinch Hardware & ISO Hole Validator — {report.DocumentName}";
        Size = new Size(1160, 680);
        MinimumSize = new Size(880, 500);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        var top = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(12, 12, 12, 8) };
        top.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Font = new Font("Barlow", 10.5f, FontStyle.Bold),
            ForeColor = report.WarningOrNonStandardCount > 0 ? Color.FromArgb(180, 83, 9) : Color.FromArgb(21, 128, 61),
            Text = $"Sheet Metal Parts Scanned: {report.PartsScanned}  |  Hardware Holes Checked (<=Ø22mm): {report.TotalHolesScanned}  |  Warnings / Near-Misses: {report.WarningOrNonStandardCount}"
        });

        var tabs = new TabControl { Dock = DockStyle.Fill };

        var gridAudit = MakeGrid();
        gridAudit.Columns.Add("Status", "Status");
        gridAudit.Columns.Add("PN", "Part Number");
        gridAudit.Columns.Add("Name", "Part Name");
        gridAudit.Columns.Add("Thk", "Thk (mm)");
        gridAudit.Columns.Add("Dia", "Hole Ø (mm)");
        gridAudit.Columns.Add("Qty", "Count");
        gridAudit.Columns.Add("Match", "Matched PEM / ISO Standard");
        gridAudit.Columns.Add("BendCl", "Min Bend C/L (mm)");
        gridAudit.Columns.Add("Note", "Recommendation / Shop Notes");

        foreach (HoleValidationFinding f in report.Findings.OrderBy(x => x.Status == "OK" ? 2 : 0).ThenBy(x => x.PartName))
        {
            int idx = gridAudit.Rows.Add(f.Status, f.PartNumber, f.PartName, f.ThicknessMm.ToString("0.##"),
                $"Ø{f.HoleDiameterMm:0.##}", f.HoleCount, f.MatchedStandard,
                f.MinBendClearanceMm >= 0 ? f.MinBendClearanceMm.ToString("0.#") : "-", f.Recommendation);
            if (f.Status == "NON-STANDARD") gridAudit.Rows[idx].DefaultCellStyle.BackColor = Color.FromArgb(254, 226, 226);
            else if (f.Status == "WARN") gridAudit.Rows[idx].DefaultCellStyle.BackColor = Color.FromArgb(254, 249, 195);
            else if (f.Status == "OK") gridAudit.Rows[idx].DefaultCellStyle.BackColor = Color.FromArgb(240, 253, 244);
        }

        var gridChart = MakeGrid();
        gridChart.Columns.Add("Cat", "Category");
        gridChart.Columns.Add("Des", "Hardware / Standard");
        gridChart.Columns.Add("Dia", "Hole Ø (mm)");
        gridChart.Columns.Add("Tol", "Tolerance (±mm)");
        gridChart.Columns.Add("Edge", "Min C/L to Edge/Bend (mm)");
        gridChart.Columns.Add("Notes", "Engineering Notes");
        foreach (StandardHoleSpec s in PemHoleValidatorEngine.StandardChart)
        {
            gridChart.Rows.Add(s.Category, s.Designation, $"Ø{s.NominalDiaMm:0.##}", $"±{s.TolerancePlusMinusMm:0.##}", $"{s.MinCenterToEdgeMm:0.#} mm", s.Notes);
        }

        var t1 = new TabPage("Part Hole Validation & PEM Map"); t1.Controls.Add(gridAudit);
        var t2 = new TabPage("Shop Quick-Reference Chart (PEM / RivNut / ISO)"); t2.Controls.Add(gridChart);
        tabs.TabPages.AddRange(new[] { t1, t2 });

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 8, 10, 8), BackColor = Color.FromArgb(248, 250, 252) };
        var btnClose = new Button { Text = "Close", Width = 90, Height = 30 };
        btnClose.Click += (_, _) => Close();
        var btnExcel = new Button { Text = "Export PEM & Hole Map (.xlsx)", Width = 220, Height = 30, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnExcel.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog { Filter = "Excel Workbook (*.xlsx)|*.xlsx", FileName = $"{_report.DocumentName}_PEM_Hole_Map.xlsx" };
            if (sfd.ShowDialog(this) != DialogResult.OK) return;
            PemHoleValidatorEngine.ExportToExcel(_report, sfd.FileName);
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{sfd.FileName}\"") { UseShellExecute = true });
        };
        bottom.Controls.AddRange(new Control[] { btnClose, btnExcel });

        Controls.Add(tabs);
        Controls.Add(top);
        Controls.Add(bottom);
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
}
