using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using InventorProductionSuite.Core;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using TextBox = System.Windows.Forms.TextBox;

namespace InventorProductionSuite.Modules.DxfEtchMarker;

/// <summary>
/// Configure laser part-marking settings and optionally batch-stamp an existing folder of DXFs
/// with single-line stroke Part IDs + UP-side arrows on a dedicated ETCH layer.
/// </summary>
public sealed class DxfEtchMarkerDialog : Form
{
    private readonly SuiteSettings _settings;
    private readonly TextBox _txtFolder;
    private readonly TextBox _txtLayer;
    private readonly ComboBox _cmbColor;
    private readonly TextBox _txtTemplate;
    private readonly NumericUpDown _numHeight;
    private readonly CheckBox _chkUpArrow;
    private readonly CheckBox _chkAutoOnRelease;
    private readonly CheckBox _chkRecursive;
    private readonly Label _lblStatus;

    public DxfEtchMarkerDialog(SuiteSettings settings, string defaultFolder)
    {
        _settings = settings;

        Text = "Laser DXF Part-Marking / Etch Layer Tool";
        Size = new Size(620, 420);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        var header = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.FromArgb(27, 54, 93), Padding = new Padding(14, 8, 14, 6) };
        header.Controls.Add(new Label { Text = "Laser Part-Marking / Etch Layer Generator", ForeColor = Color.White, Font = new Font("Barlow", 11.5f, FontStyle.Bold), Dock = DockStyle.Top, Height = 22 });
        header.Controls.Add(new Label { Text = "Adds single-line stroke vector text onto a dedicated laser ETCH layer for shop-floor traceability.", ForeColor = Color.FromArgb(203, 213, 225), Font = new Font("Barlow", 8.5f), Dock = DockStyle.Bottom, Height = 18 });

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 12, 16, 10) };
        int y = 12;

        body.Controls.Add(new Label { Text = "Etch Layer Name:", Location = new Point(16, y + 3), AutoSize = true });
        _txtLayer = new TextBox { Location = new Point(155, y), Width = 160, Text = settings.DxfEtchLayerName };
        body.Controls.Add(new Label { Text = "ACI Color:", Location = new Point(335, y + 3), AutoSize = true });
        _cmbColor = new ComboBox { Location = new Point(415, y), Width = 170, DropDownStyle = ComboBoxStyle.DropDownList };
        _cmbColor.Items.AddRange(new object[] { "3 - Green (Standard Etch)", "5 - Blue (Feature Etch)", "2 - Yellow", "6 - Magenta", "1 - Red" });
        _cmbColor.SelectedIndex = settings.DxfEtchAciColor switch { 5 => 1, 2 => 2, 6 => 3, 1 => 4, _ => 0 };
        body.Controls.AddRange(new Control[] { _txtLayer, _cmbColor });
        y += 36;

        body.Controls.Add(new Label { Text = "Text Template:", Location = new Point(16, y + 3), AutoSize = true });
        _txtTemplate = new TextBox { Location = new Point(155, y), Width = 240, Text = settings.DxfEtchTemplate };
        body.Controls.Add(new Label { Text = "Height (mm):", Location = new Point(410, y + 3), AutoSize = true });
        _numHeight = new NumericUpDown { Location = new Point(505, y), Width = 80, DecimalPlaces = 1, Minimum = 2.0m, Maximum = 30.0m, Value = (decimal)Math.Clamp(settings.DxfEtchTextHeightMm, 2.0, 30.0) };
        body.Controls.AddRange(new Control[] { _txtTemplate, _numHeight });
        y += 28;

        body.Controls.Add(new Label { Text = "Tokens for Release Pack: {PartNumber}, {PartName}, {Rev}, {Thk}, {Qty}", Location = new Point(155, y), AutoSize = true, ForeColor = Color.FromArgb(100, 116, 139), Font = new Font("Barlow", 8.2f) });
        y += 26;

        _chkUpArrow = new CheckBox { Text = "Prefix text with '^' UP-Side indicator arrow (shows press-brake A-side)", Checked = settings.DxfEtchIncludeSideUpArrow, Location = new Point(16, y), AutoSize = true };
        y += 26;
        _chkAutoOnRelease = new CheckBox { Text = "Automatically apply Laser Etch marks during One-Click Production Release Pack", Checked = settings.EnableAutoDxfEtchMark, Location = new Point(16, y), AutoSize = true };
        body.Controls.AddRange(new Control[] { _chkUpArrow, _chkAutoOnRelease });
        y += 36;

        var grp = new GroupBox { Text = "Batch Stamp Existing DXF Folder (uses each DXF filename as Part ID)", Location = new Point(16, y), Size = new Size(570, 102) };
        _txtFolder = new TextBox { Location = new Point(14, 26), Width = 460, Text = defaultFolder };
        var btnBrowse = new Button { Text = "Browse...", Location = new Point(482, 25), Width = 74, Height = 25 };
        btnBrowse.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { SelectedPath = _txtFolder.Text };
            if (fbd.ShowDialog(this) == DialogResult.OK) _txtFolder.Text = fbd.SelectedPath;
        };
        _chkRecursive = new CheckBox { Text = "Include subfolders", Checked = true, Location = new Point(14, 62), AutoSize = true };
        var btnStamp = new Button { Text = "Stamp All DXFs in Folder", Location = new Point(356, 58), Width = 200, Height = 28, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnStamp.Click += (_, _) => BatchStampFolder();
        grp.Controls.AddRange(new Control[] { _txtFolder, btnBrowse, _chkRecursive, btnStamp });
        body.Controls.Add(grp);
        y += 110;

        _lblStatus = new Label { Location = new Point(16, y), Size = new Size(570, 22), ForeColor = Color.FromArgb(71, 85, 105), Text = "Settings apply automatically to future Release Packager DXFs." };
        body.Controls.Add(_lblStatus);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 8), BackColor = Color.FromArgb(248, 250, 252) };
        var btnClose = new Button { Text = "Close", Width = 90, Height = 30 };
        btnClose.Click += (_, _) => Close();
        var btnSave = new Button { Text = "Save Etch Settings", Width = 145, Height = 30, BackColor = Color.FromArgb(27, 54, 93), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnSave.Click += (_, _) => { SaveSettings(); MessageBox.Show(this, "Laser Etch settings saved!", "Laser Etch Marker", MessageBoxButtons.OK, MessageBoxIcon.Information); };
        footer.Controls.AddRange(new Control[] { btnClose, btnSave });

        Controls.Add(body);
        Controls.Add(header);
        Controls.Add(footer);
    }

    private void SaveSettings()
    {
        _settings.DxfEtchLayerName = string.IsNullOrWhiteSpace(_txtLayer.Text) ? "ETCH_MARK" : _txtLayer.Text.Trim();
        _settings.DxfEtchAciColor = _cmbColor.SelectedIndex switch { 1 => 5, 2 => 2, 3 => 6, 4 => 1, _ => 3 };
        _settings.DxfEtchTemplate = _txtTemplate.Text.Trim();
        _settings.DxfEtchTextHeightMm = (double)_numHeight.Value;
        _settings.DxfEtchIncludeSideUpArrow = _chkUpArrow.Checked;
        _settings.EnableAutoDxfEtchMark = _chkAutoOnRelease.Checked;
        _settings.Save();
    }

    private void BatchStampFolder()
    {
        SaveSettings();
        string folder = _txtFolder.Text.Trim();
        if (!Directory.Exists(folder))
        {
            MessageBox.Show(this, "Please select an existing folder containing .dxf files.", "Laser Etch Marker", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string[] files = Directory.GetFiles(folder, "*.dxf", _chkRecursive.Checked ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
        if (files.Length == 0)
        {
            MessageBox.Show(this, "No .dxf files found in the selected folder.", "Laser Etch Marker", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var opts = new DxfEtchOptions
        {
            LayerName = _settings.DxfEtchLayerName,
            AciColor = _settings.DxfEtchAciColor,
            PreferredTextHeightMm = _settings.DxfEtchTextHeightMm,
            IncludeUpSideMarker = _settings.DxfEtchIncludeSideUpArrow
        };

        int ok = 0, fail = 0;
        foreach (string file in files)
        {
            string label = Path.GetFileNameWithoutExtension(file);
            DxfEtchResult r = DxfPartEtchMarker.ApplyEtchToFile(file, label, opts);
            if (r.Success) ok++; else fail++;
        }

        _lblStatus.Text = $"Stamped {ok} DXF file(s) ({fail} skipped).";
        MessageBox.Show(this, $"Stamped {ok} DXF file(s) with single-line stroke etch marks on layer '{opts.LayerName}'.\nSkipped/Failed: {fail}", "Batch Laser Etch Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
        Process.Start(new ProcessStartInfo("explorer.exe", folder) { UseShellExecute = true });
    }
}
