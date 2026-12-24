using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace SolidWorksProductionSuite.Core
{
    /// <summary>
    /// Shared Barlow-styled WinForms UI helpers & HTML report chrome for SOLIDWORKS Production Suite.
    /// </summary>
    public static class SwReportUi
    {
        public static string PickFolder(string description)
        {
            using (var fbd = new FolderBrowserDialog { Description = description, ShowNewFolderButton = true })
            {
                return fbd.ShowDialog() == DialogResult.OK ? fbd.SelectedPath : null;
            }
        }

        public static string PromptText(string title, string prompt, string defaultVal)
        {
            using (var form = new Form
            {
                Text = title,
                Size = new Size(460, 175),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterScreen,
                MaximizeBox = false,
                MinimizeBox = false,
                BackColor = Color.FromArgb(248, 250, 252),
                Font = new Font("Barlow", 10f)
            })
            {
                var lbl = new Label { Text = prompt, Location = new Point(16, 16), Size = new Size(410, 24), Font = new Font("Barlow", 10f, FontStyle.Bold), ForeColor = Color.FromArgb(27, 54, 93) };
                var txt = new TextBox { Text = defaultVal ?? "", Location = new Point(16, 46), Size = new Size(410, 28), Font = new Font("Barlow", 10f) };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(256, 90), Size = new Size(80, 30), BackColor = Color.FromArgb(2, 132, 199), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Barlow", 9.5f, FontStyle.Bold) };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(346, 90), Size = new Size(80, 30), Font = new Font("Barlow", 9.5f) };
                form.Controls.AddRange(new Control[] { lbl, txt, ok, cancel });
                form.AcceptButton = ok;
                form.CancelButton = cancel;
                return form.ShowDialog() == DialogResult.OK ? txt.Text : null;
            }
        }

        public static void OpenFile(string path)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && (File.Exists(path) || Directory.Exists(path)))
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch { }
        }

        public static string WrapBarlowHtml(string title, string subtitle, string bodyHtml)
        {
            return "<!DOCTYPE html><html><head><meta charset='utf-8'/>" +
                   $"<title>{SuiteHelper.HtmlEscape(title)}</title>" +
                   "<style>" +
                   "body{font-family:'Barlow','Segoe UI',sans-serif;background:#f8fafc;color:#0f172a;margin:0;padding:24px;}" +
                   ".hdr{background:#1b365d;color:#fff;padding:18px 24px;border-radius:10px;margin-bottom:18px;}" +
                   ".hdr h1{margin:0;font-size:22px;font-weight:700;}.hdr p{margin:4px 0 0;color:#cbd5e1;font-size:13px;}" +
                   ".kpi-grid{display:flex;gap:12px;flex-wrap:wrap;margin-bottom:16px;}" +
                   ".kpi{background:#fff;border:1px solid #cbd5e1;border-radius:8px;padding:12px 16px;min-width:150px;}" +
                   ".kpi .v{font-size:20px;font-weight:700;color:#1b365d;}.kpi .l{font-size:12px;color:#64748b;}" +
                   "table{width:100%;border-collapse:collapse;background:#fff;border:1px solid #cbd5e1;margin-bottom:18px;font-size:13px;}" +
                   "th{background:#1b365d;color:#fff;text-align:left;padding:9px 10px;font-weight:600;}" +
                   "td{padding:8px 10px;border-bottom:1px solid #e2e8f0;}" +
                   "tr:nth-child(even) td{background:#f8fafc;}" +
                   ".err{color:#b91c1c;font-weight:700;}.warn{color:#b45309;font-weight:700;}.ok{color:#15803d;font-weight:700;}" +
                   "@media print{body{padding:8px;background:#fff;}}" +
                   "</style></head><body>" +
                   $"<div class='hdr'><h1>{SuiteHelper.HtmlEscape(title)}</h1><p>{SuiteHelper.HtmlEscape(subtitle)} &bull; Generated {DateTime.Now:yyyy-MM-dd HH:mm}</p></div>" +
                   bodyHtml + "</body></html>";
        }
    }

    /// <summary>
    /// Barlow-styled Bulk Custom Properties & Process Routing Editor for SOLIDWORKS parts/assemblies.
    /// </summary>
    public sealed class BulkPropertiesDialog : Form
    {
        private readonly DataGridView _grid;
        private readonly List<SwComponentRecord> _records;
        public bool ApplyRequested { get; private set; }

        public BulkPropertiesDialog(List<SwComponentRecord> records)
        {
            _records = records;
            Text = "Bulk Custom Properties & Process Routing — SOLIDWORKS Production Suite";
            Size = new Size(1060, 620);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(248, 250, 252);
            Font = new Font("Barlow", 9.5f);

            var hdr = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.FromArgb(27, 54, 93), Padding = new Padding(14, 8, 14, 6) };
            hdr.Controls.Add(new Label { Text = "Bulk Custom Properties & Manufacturing Routing Editor", ForeColor = Color.White, Font = new Font("Barlow", 12f, FontStyle.Bold), Dock = DockStyle.Top, Height = 24 });
            hdr.Controls.Add(new Label { Text = "Edit Part Numbers, Descriptions, Finish/RAL, Revisions, and Process Routes, then write directly back to SOLIDWORKS Custom Properties.", ForeColor = Color.FromArgb(203, 213, 225), Font = new Font("Barlow", 8.5f), Dock = DockStyle.Bottom, Height = 16 });

            var topBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(10, 7, 10, 4) };
            var txtPrefix = new TextBox { Text = "FAB-", Width = 90 };
            var btnAutoNum = new Button { Text = "Auto-Number Fabricated Parts", Width = 210, Height = 28, BackColor = Color.FromArgb(2, 132, 199), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Barlow", 9f, FontStyle.Bold) };
            btnAutoNum.Click += (s, e) => AutoNumber(txtPrefix.Text.Trim());
            topBar.Controls.Add(new Label { Text = "P/N Prefix:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
            topBar.Controls.Add(txtPrefix);
            topBar.Controls.Add(btnAutoNum);

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                RowHeadersVisible = false,
                BackgroundColor = Color.White,
                Font = new Font("Barlow", 9.5f)
            };
            _grid.Columns.Add("PN", "Part Number");
            _grid.Columns.Add("Desc", "Description");
            _grid.Columns.Add("Cat", "Category");
            _grid.Columns.Add("Mat", "Material");
            _grid.Columns.Add("Fin", "Finish / RAL");
            _grid.Columns.Add("Rev", "Revision");
            _grid.Columns.Add("Route", "Process Route");
            _grid.Columns["Cat"].ReadOnly = true;
            _grid.Columns["Mat"].ReadOnly = true;

            foreach (var r in _records)
                _grid.Rows.Add(r.PartNumber, r.Description, r.Category.ToString(), r.Material, r.Finish, r.Revision, r.ProcessRoute);

            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 8), BackColor = Color.FromArgb(241, 245, 249) };
            var btnCancel = new Button { Text = "Cancel", Width = 90, Height = 30 };
            btnCancel.Click += (s, e) => Close();
            var btnApply = new Button { Text = "Write to SOLIDWORKS", Width = 175, Height = 30, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Barlow", 9.5f, FontStyle.Bold) };
            btnApply.Click += (s, e) =>
            {
                for (int i = 0; i < _records.Count && i < _grid.Rows.Count; i++)
                {
                    _records[i].PartNumber = Convert.ToString(_grid.Rows[i].Cells["PN"].Value) ?? "";
                    _records[i].Description = Convert.ToString(_grid.Rows[i].Cells["Desc"].Value) ?? "";
                    _records[i].Finish = Convert.ToString(_grid.Rows[i].Cells["Fin"].Value) ?? "";
                    _records[i].Revision = Convert.ToString(_grid.Rows[i].Cells["Rev"].Value) ?? "";
                    _records[i].ProcessRoute = Convert.ToString(_grid.Rows[i].Cells["Route"].Value) ?? "";
                }
                ApplyRequested = true;
                DialogResult = DialogResult.OK;
                Close();
            };
            footer.Controls.AddRange(new Control[] { btnCancel, btnApply });

            Controls.Add(_grid);
            Controls.Add(topBar);
            Controls.Add(hdr);
            Controls.Add(footer);
        }

        private void AutoNumber(string prefix)
        {
            int n = 100;
            for (int i = 0; i < _records.Count && i < _grid.Rows.Count; i++)
            {
                if (_records[i].Category == PartCategory.SheetMetal ||
                    _records[i].Category == PartCategory.TubeOrStructural ||
                    _records[i].Category == PartCategory.MachinedOrCnc)
                {
                    _grid.Rows[i].Cells["PN"].Value = $"{prefix}{n:000}";
                    n += 10;
                }
            }
        }
    }

    /// <summary>
    /// Barlow-styled Suite Settings dialog for costing rates, stock sizes, laser bed, etch &amp; V-notch defaults.
    /// </summary>
    public sealed class SuiteSettingsDialog : Form
    {
        public SuiteSettingsDialog(SuiteSettings settings)
        {
            Text = "Suite Settings — SOLIDWORKS Design & Production Suite";
            Size = new Size(520, 560);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            BackColor = Color.FromArgb(248, 250, 252);
            Font = new Font("Barlow", 9.5f);

            var hdr = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Color.FromArgb(27, 54, 93), Padding = new Padding(12, 8, 12, 6) };
            hdr.Controls.Add(new Label { Text = "Production Suite Settings (Saved to AppData)", ForeColor = Color.White, Font = new Font("Barlow", 11.5f, FontStyle.Bold), Dock = DockStyle.Fill });

            var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(14, 10, 14, 10) };
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));

            int row = 0;
            Func<string, string, TextBox> addText = (lbl, val) =>
            {
                tbl.Controls.Add(new Label { Text = lbl, AutoSize = true, Padding = new Padding(0, 5, 0, 0) }, 0, row);
                var tb = new TextBox { Text = val, Width = 170 };
                tbl.Controls.Add(tb, 1, row++);
                return tb;
            };
            Func<string, double, TextBox> addNum = (lbl, val) => addText(lbl, val.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));

            var txtRev = addText("Default Revision Tag:", settings.DefaultRevision);
            var txtCur = addText("Currency Symbol:", settings.CurrencySymbol);
            var txtLaser = addNum("Laser Rate (/min):", settings.LaserRatePerMin);
            var txtBrake = addNum("Press-Brake Rate (/bend):", settings.BrakeRatePerBend);
            var txtPaint = addNum("Paint / Coating Rate (/m²):", settings.PaintRatePerSqm);
            var txtSheetL = addNum("Stock Sheet Length (mm):", settings.StockSheetLengthMm);
            var txtSheetW = addNum("Stock Sheet Width (mm):", settings.StockSheetWidthMm);
            var txtBarL = addNum("Stock Bar Length (mm):", settings.StockBarLengthMm);
            var txtBedL = addNum("Max Laser Bed Length (mm):", settings.MaxLaserBedLengthMm);
            var txtBedW = addNum("Max Laser Bed Width (mm):", settings.MaxLaserBedWidthMm);
            var txtEtchL = addText("Laser Etch DXF Layer:", settings.EtchLayerName);
            var txtEtchH = addNum("Etch Text Height (mm):", settings.EtchTextHeightMm);

            var chkNotch = new CheckBox { Text = "Enable Bend-Line V-Notches by Default", Checked = settings.EnableNotches, AutoSize = true };
            tbl.Controls.Add(chkNotch, 0, row); tbl.SetColumnSpan(chkNotch, 2); row++;

            var chkAutoNotch = new CheckBox { Text = "Auto-Size V-Notches by Sheet Thickness", Checked = settings.AutoNotchSizeByThickness, AutoSize = true };
            tbl.Controls.Add(chkAutoNotch, 0, row); tbl.SetColumnSpan(chkAutoNotch, 2); row++;

            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 8), BackColor = Color.FromArgb(241, 245, 249) };
            var btnCancel = new Button { Text = "Cancel", Width = 85, Height = 28 };
            btnCancel.Click += (s, e) => Close();
            var btnSave = new Button { Text = "Save Settings", Width = 130, Height = 28, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Barlow", 9.5f, FontStyle.Bold) };
            btnSave.Click += (s, e) =>
            {
                settings.DefaultRevision = string.IsNullOrWhiteSpace(txtRev.Text) ? "REV A" : txtRev.Text.Trim();
                settings.CurrencySymbol = string.IsNullOrWhiteSpace(txtCur.Text) ? "$" : txtCur.Text.Trim();
                if (double.TryParse(txtLaser.Text, out double v1) && v1 > 0) settings.LaserRatePerMin = v1;
                if (double.TryParse(txtBrake.Text, out double v2) && v2 >= 0) settings.BrakeRatePerBend = v2;
                if (double.TryParse(txtPaint.Text, out double v3) && v3 >= 0) settings.PaintRatePerSqm = v3;
                if (double.TryParse(txtSheetL.Text, out double v4) && v4 > 100) settings.StockSheetLengthMm = v4;
                if (double.TryParse(txtSheetW.Text, out double v5) && v5 > 100) settings.StockSheetWidthMm = v5;
                if (double.TryParse(txtBarL.Text, out double v6) && v6 > 100) settings.StockBarLengthMm = v6;
                if (double.TryParse(txtBedL.Text, out double v7) && v7 > 100) settings.MaxLaserBedLengthMm = v7;
                if (double.TryParse(txtBedW.Text, out double v8) && v8 > 100) settings.MaxLaserBedWidthMm = v8;
                settings.EtchLayerName = string.IsNullOrWhiteSpace(txtEtchL.Text) ? "ETCH_MARK" : txtEtchL.Text.Trim();
                if (double.TryParse(txtEtchH.Text, out double v9) && v9 > 1) settings.EtchTextHeightMm = v9;
                settings.EnableNotches = chkNotch.Checked;
                settings.AutoNotchSizeByThickness = chkAutoNotch.Checked;
                settings.Save();
                DialogResult = DialogResult.OK;
                Close();
            };
            footer.Controls.AddRange(new Control[] { btnCancel, btnSave });

            Controls.Add(tbl);
            Controls.Add(hdr);
            Controls.Add(footer);
        }
    }
}
