using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Inventor;
using InventorProductionSuite.Core;
using Color = System.Drawing.Color;
using Environment = System.Environment;
using Point = System.Drawing.Point;
using TextBox = System.Windows.Forms.TextBox;
using ProgressBar = System.Windows.Forms.ProgressBar;

namespace InventorProductionSuite.Modules.ReleasePackager;

public sealed class ReleasePackagerDialog : Form
{
    private readonly Inventor.Application _app;
    private readonly Document _rootDoc;
    private readonly SuiteSettings _settings;

    private readonly TextBox _txtFolder;
    private readonly TextBox _txtRev;
    private readonly NumericUpDown _numBatch;
    private readonly CheckBox _chkDfm;
    private readonly CheckBox _chkDxf;
    private readonly CheckBox _chkDxfEtch;
    private readonly CheckBox _chkDxfGroup;
    private readonly CheckBox _chkBendDrawings;
    private readonly CheckBox _chkStep;
    private readonly CheckBox _chkBom;
    private readonly CheckBox _chkNesting;
    private readonly CheckBox _chkKit;
    private readonly CheckBox _chkTravelers;
    private readonly CheckBox _chkPackingCg;
    private readonly CheckBox _chkEcoSnap;
    private readonly CheckBox _chkOpenManifest;
    private readonly ProgressBar _progressBar;
    private readonly Label _lblStatus;
    private readonly Button _btnRun;

    public ReleasePackagerDialog(Inventor.Application app, Document rootDoc, SuiteSettings settings)
    {
        _app = app;
        _rootDoc = rootDoc;
        _settings = settings;

        Text = $"One-Click Production Release Packager — {InventorHelper.GetCleanDocumentName(rootDoc)}";
        Size = new Size(660, 650);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        var header = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.FromArgb(27, 54, 93), Padding = new Padding(14, 10, 14, 8) };
        header.Controls.Add(new Label
        {
            Text = "One-Click Production Release Packager",
            ForeColor = Color.White,
            Font = new Font("Barlow", 12f, FontStyle.Bold),
            Dock = DockStyle.Top,
            Height = 24
        });
        header.Controls.Add(new Label
        {
            Text = "Generates a complete, revision-stamped shop-floor folder with DXFs, STEPs, BOM, Nesting, Kitting & DFM Audit.",
            ForeColor = Color.FromArgb(203, 213, 225),
            Font = new Font("Barlow", 8.5f),
            Dock = DockStyle.Bottom,
            Height = 18
        });

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 12, 16, 10) };
        int y = 8;

        // Output Root Folder
        body.Controls.Add(new Label { Text = "Output Root Folder:", Location = new Point(16, y), AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
        y += 22;
        _txtFolder = new TextBox
        {
            Location = new Point(16, y),
            Width = 515,
            Text = System.IO.Path.GetDirectoryName(InventorHelper.GetDefaultOutputFolder(rootDoc, "Release")) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        var btnBrowse = new Button { Text = "Browse...", Location = new Point(538, y - 1), Width = 78, Height = 26 };
        btnBrowse.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { SelectedPath = _txtFolder.Text };
            if (fbd.ShowDialog(this) == DialogResult.OK) _txtFolder.Text = fbd.SelectedPath;
        };
        body.Controls.AddRange(new Control[] { _txtFolder, btnBrowse });
        y += 38;

        // Revision + Batch Qty
        body.Controls.Add(new Label { Text = "Release Revision Tag:", Location = new Point(16, y + 3), AutoSize = true });
        _txtRev = new TextBox { Location = new Point(155, y), Width = 140, Text = settings.DefaultRevision };
        body.Controls.Add(new Label { Text = "Production Batch Qty:", Location = new Point(330, y + 3), AutoSize = true });
        _numBatch = new NumericUpDown { Location = new Point(472, y), Width = 75, Minimum = 1, Maximum = 10000, Value = Math.Max(1, settings.BatchQuantityMultiplier) };
        body.Controls.AddRange(new Control[] { _txtRev, _numBatch });
        y += 40;

        // Deliverables Checklist
        var grp = new GroupBox { Text = "Included Production Deliverables", Location = new Point(16, y), Size = new Size(610, 332) };
        int gy = 22;
        _chkDfm = new CheckBox { Text = "00. DFM & Pre-Release Audit (Excel .xlsx + HTML Report)", Checked = true, Location = new Point(14, gy), AutoSize = true }; gy += 25;
        _chkEcoSnap = new CheckBox { Text = "00. Save ECO Revision Baseline (.eco.json) for future Rev Diff / Delta DXFs", Checked = true, Location = new Point(14, gy), AutoSize = true }; gy += 25;
        _chkDxf = new CheckBox { Text = "01. Laser-Ready Sheet Metal DXFs (with V-Notches & Closed Polylines)", Checked = true, Location = new Point(14, gy), AutoSize = true }; gy += 23;
        _chkDxfEtch = new CheckBox { Text = "      ├─ Etch Part ID & '^' UP-Side Mark onto Laser ETCH layer", Checked = settings.EnableAutoDxfEtchMark, Location = new Point(22, gy), AutoSize = true }; gy += 23;
        _chkDxfGroup = new CheckBox { Text = "      └─ Group DXFs into subfolders by Material & Thickness", Checked = true, Location = new Point(22, gy), AutoSize = true }; gy += 25;
        _chkBendDrawings = new CheckBox { Text = "02. Press-Brake Bend Sequence Barlow Drawings & PDFs (takes longer)", Checked = false, Location = new Point(14, gy), AutoSize = true }; gy += 25;
        _chkStep = new CheckBox { Text = "03. 3D STEP (AP214) Files for CNC Machined & Tube-Laser Parts", Checked = true, Location = new Point(14, gy), AutoSize = true }; gy += 25;
        _chkBom = new CheckBox { Text = "04. Production BOM, Material Rollup & Costing Sheet (.xlsx + .csv + .html)", Checked = true, Location = new Point(14, gy), AutoSize = true }; gy += 25;
        _chkNesting = new CheckBox { Text = "04. 2D Sheet Nesting & Purchasing Sheet Estimate (.xlsx + Visual SVG .html)", Checked = true, Location = new Point(14, gy), AutoSize = true }; gy += 25;
        _chkKit = new CheckBox { Text = "05. Weldment 1D Bar Saw Nesting & Hardware Pick-List (.xlsx + .html)", Checked = true, Location = new Point(14, gy), AutoSize = true }; gy += 25;
        _chkTravelers = new CheckBox { Text = "06. Printable Shop-Floor Job Travelers (Barcodes) & Press-Brake Capacity Plan", Checked = true, Location = new Point(14, gy), AutoSize = true }; gy += 25;
        _chkPackingCg = new CheckBox { Text = "07. Packing, Crating, Volume (CBM) & Lifting CG Dispatch Sheet (.xlsx + .html)", Checked = true, Location = new Point(14, gy), AutoSize = true };

        grp.Controls.AddRange(new Control[] { _chkDfm, _chkEcoSnap, _chkDxf, _chkDxfEtch, _chkDxfGroup, _chkBendDrawings, _chkStep, _chkBom, _chkNesting, _chkKit, _chkTravelers, _chkPackingCg });
        body.Controls.Add(grp);
        y += 342;

        _chkOpenManifest = new CheckBox { Text = "Open Master Release Manifest & Folder when finished", Checked = true, Location = new Point(16, y), AutoSize = true };
        body.Controls.Add(_chkOpenManifest);
        y += 30;

        _progressBar = new ProgressBar { Location = new Point(16, y), Size = new Size(600, 18), Minimum = 0, Maximum = 100 };
        body.Controls.Add(_progressBar);
        y += 24;

        _lblStatus = new Label { Location = new Point(16, y), Size = new Size(600, 22), Text = "Ready to build production release package.", ForeColor = Color.FromArgb(71, 85, 105) };
        body.Controls.Add(_lblStatus);

        // Footer
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 8), BackColor = Color.FromArgb(248, 250, 252) };
        var btnCancel = new Button { Text = "Close", Width = 90, Height = 32 };
        btnCancel.Click += (_, _) => Close();
        _btnRun = new Button
        {
            Text = "Generate Production Release Pack",
            Width = 230,
            Height = 32,
            BackColor = Color.FromArgb(21, 128, 61),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        _btnRun.Click += (_, _) => RunRelease();
        footer.Controls.AddRange(new Control[] { btnCancel, _btnRun });

        Controls.Add(body);
        Controls.Add(header);
        Controls.Add(footer);
    }

    private void RunRelease()
    {
        if (string.IsNullOrWhiteSpace(_txtFolder.Text))
        {
            MessageBox.Show(this, "Please select an output root folder.", "Release Packager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _btnRun.Enabled = false;
        Cursor = Cursors.WaitCursor;
        try
        {
            _settings.DefaultRevision = _txtRev.Text.Trim();
            _settings.BatchQuantityMultiplier = (int)_numBatch.Value;
            _settings.Save();

            var opts = new ReleasePackOptions
            {
                OutputRootFolder = _txtFolder.Text.Trim(),
                RevisionTag = _txtRev.Text.Trim(),
                BatchMultiplier = (int)_numBatch.Value,
                IncludeDfmAudit = _chkDfm.Checked,
                IncludeLaserDxf = _chkDxf.Checked,
                ApplyLaserEtchToDxf = _chkDxfEtch.Checked,
                GroupDxfByThickness = _chkDxfGroup.Checked,
                IncludeBendDrawingsAndPdf = _chkBendDrawings.Checked,
                IncludeCncAndTubeStep = _chkStep.Checked,
                IncludeProductionBom = _chkBom.Checked,
                Include2DSheetNesting = _chkNesting.Checked,
                IncludeWeldmentAndHardwareKit = _chkKit.Checked,
                IncludeShopTravelersAndBrakePlan = _chkTravelers.Checked,
                IncludePackingCgSheet = _chkPackingCg.Checked,
                SaveEcoBaselineSnapshot = _chkEcoSnap.Checked,
                OpenManifestWhenDone = _chkOpenManifest.Checked
            };

            ReleasePackResult res = ReleasePackagerEngine.Execute(_app, _rootDoc, opts, _settings, (pct, msg) =>
            {
                _progressBar.Value = Math.Clamp(pct, 0, 100);
                _lblStatus.Text = msg;
                System.Windows.Forms.Application.DoEvents();
            });

            string warnText = res.Warnings.Count > 0 ? $"\nNotes/Warnings: {res.Warnings.Count} (see Release Manifest)" : "";
            MessageBox.Show(this,
                $"Production Release Package Created!\n\n" +
                $"Folder: {res.ReleaseFolder}\n" +
                $"Components Scanned: {res.ComponentsScanned}\n" +
                $"DFM Audit: {res.DfmErrors} Error(s), {res.DfmWarnings} Warning(s)\n" +
                $"Laser DXFs Exported: {res.DxfsExported}\n" +
                $"Bend Drawings Generated: {res.BendDrawingsGenerated}\n" +
                $"CNC/Tube STEPs Exported: {res.StepsExported}\n" +
                $"Raw Stock Sheets Needed: {res.SheetsRequired}  |  Stock Bars Needed: {res.StockBarsRequired}\n" +
                $"Total Mass: {res.TotalMassKg:0.##} kg  |  Est. Fab Cost: {res.Currency}{res.GrandTotalCost:N2}{warnText}",
                "Production Release Complete",
                MessageBoxButtons.OK,
                res.DfmErrors > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);

            if (opts.OpenManifestWhenDone)
            {
                if (System.IO.File.Exists(res.ManifestHtmlPath))
                    Process.Start(new ProcessStartInfo(res.ManifestHtmlPath) { UseShellExecute = true });
                Process.Start(new ProcessStartInfo("explorer.exe", res.ReleaseFolder) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Release Packager failed.", ex);
            MessageBox.Show(this, $"Release Packager failed:\n\n{ex.Message}", "Release Packager - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
            _btnRun.Enabled = true;
        }
    }
}
