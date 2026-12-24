using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using InventorProductionSuite.Core;
using Color = System.Drawing.Color;

namespace InventorProductionSuite.Modules.DrawingAuditor;

public sealed class DrawingAuditorDialog : Form
{
    private readonly DrawingAuditReport _report;

    public DrawingAuditorDialog(DrawingAuditReport report)
    {
        _report = report;

        Text = $"Drawing Quality & Standards Auditor — {report.ScopeName}";
        Size = new Size(1160, 660);
        MinimumSize = new Size(880, 480);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        var top = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(12, 12, 12, 8) };
        top.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Font = new Font("Barlow", 10.5f, FontStyle.Bold),
            ForeColor = report.ErrorCount > 0 ? Color.FromArgb(185, 28, 28) : (report.WarningCount > 0 ? Color.FromArgb(180, 83, 9) : Color.FromArgb(21, 128, 61)),
            Text = $"Drawings Audited: {report.DrawingsAudited}  |  Sheets: {report.SheetsAudited}  |  Errors: {report.ErrorCount}  |  Warnings: {report.WarningCount}"
        });

        var grid = new DataGridView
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
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Severity", FillWeight = 9 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Rule", FillWeight = 9 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Drawing", FillWeight = 16 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Sheet", FillWeight = 11 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Finding", FillWeight = 20 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Details", FillWeight = 25 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Recommended Fix", FillWeight = 24 });

        foreach (DrawingAuditFinding f in report.Findings.OrderByDescending(x => x.Severity))
        {
            int idx = grid.Rows.Add(f.Severity.ToString().ToUpperInvariant(), f.RuleCode, f.DrawingName, f.SheetName, f.Title, f.Details, f.FixAction);
            grid.Rows[idx].DefaultCellStyle.BackColor = f.Severity == AuditSeverity.Error
                ? Color.FromArgb(254, 226, 226)
                : Color.FromArgb(254, 249, 195);
        }

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 8, 10, 8), BackColor = Color.FromArgb(248, 250, 252) };
        var btnClose = new Button { Text = "Close", Width = 90, Height = 30 };
        btnClose.Click += (_, _) => Close();
        var btnHtml = new Button { Text = "Export HTML Report", Width = 155, Height = 30 };
        btnHtml.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog { Filter = "HTML Report (*.html)|*.html", FileName = $"{_report.ScopeName}_Drawing_Audit.html" };
            if (sfd.ShowDialog(this) != DialogResult.OK) return;
            DrawingAuditorEngine.ExportToHtml(_report, sfd.FileName);
            Process.Start(new ProcessStartInfo(sfd.FileName) { UseShellExecute = true });
        };
        var btnExcel = new Button { Text = "Export Excel (.xlsx)", Width = 155, Height = 30, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnExcel.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog { Filter = "Excel Workbook (*.xlsx)|*.xlsx", FileName = $"{_report.ScopeName}_Drawing_Audit.xlsx" };
            if (sfd.ShowDialog(this) != DialogResult.OK) return;
            DrawingAuditorEngine.ExportToExcel(_report, sfd.FileName);
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{sfd.FileName}\"") { UseShellExecute = true });
        };
        bottom.Controls.AddRange(new Control[] { btnClose, btnExcel, btnHtml });

        Controls.Add(grid);
        Controls.Add(top);
        Controls.Add(bottom);
    }
}
