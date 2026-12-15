using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace SheetMetalBendSequenceAddin;

/// <summary>
/// Clean Barlow Save-As dialog triggered from Inventor's Drawing Ribbon ("Save Drawing &amp; PDF")
/// after the user has reviewed an unsaved drawing. Lets the user insert sheet thickness
/// before or after the drawing name (like SheetMetalDxfAddin), rename it, choose the save folder,
/// and optionally export a matching multi-page PDF.
/// </summary>
public sealed class SaveDrawingDialog : Form
{
    private readonly double _thicknessMm;
    private readonly TextBox _txtBaseName;
    private readonly TextBox _txtFolder;
    private readonly CheckBox _chkIncludeThickness;
    private readonly ComboBox _cmbThicknessPosition;
    private readonly TextBox _txtFullPathPreview;
    private readonly CheckBox _chkExportPdf;
    private readonly CheckBox _chkOpenFolder;

    public string FinalIdwPath => _txtFullPathPreview.Text.Trim();
    public bool IncludeThickness => _chkIncludeThickness.Checked;
    public ThicknessNamePosition ThicknessPosition =>
        _cmbThicknessPosition.SelectedIndex == 1 ? ThicknessNamePosition.Suffix : ThicknessNamePosition.Prefix;
    public bool ExportPdf => _chkExportPdf.Checked;
    public bool OpenFolderAfterSave => _chkOpenFolder.Checked;

    public SaveDrawingDialog(
        string initialBaseName,
        double thicknessMm,
        string initialFolder,
        BendSequenceSettings settings)
    {
        _thicknessMm = thicknessMm;

        Text = "Save Sheet Metal Manufacturing Drawing (With Thickness Name)";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(580, 316);
        Font = new Font("Barlow", 9.5f);

        var lblInfo = new Label
        {
            Text = _thicknessMm > 0
                ? string.Format(CultureInfo.InvariantCulture, "Detected Sheet Thickness: {0:0.###} mm", _thicknessMm)
                : "Sheet Thickness: Not detected (set thickness manually in name if desired)",
            Location = new Point(16, 14),
            Size = new Size(548, 22),
            Font = new Font("Barlow", 10f, FontStyle.Bold),
            ForeColor = Color.FromArgb(24, 90, 162)
        };

        var lblName = new Label { Text = "Drawing Name (rename if needed):", Location = new Point(16, 44), Size = new Size(250, 20) };
        _txtBaseName = new TextBox
        {
            Location = new Point(16, 66),
            Size = new Size(548, 24),
            Text = initialBaseName
        };
        _txtBaseName.TextChanged += (_, _) => RefreshPreview();

        _chkIncludeThickness = new CheckBox
        {
            Text = "Include thickness in filename:",
            Location = new Point(16, 100),
            Size = new Size(192, 22),
            Checked = settings.AppendThicknessToFilename && _thicknessMm > 0,
            Enabled = _thicknessMm > 0
        };

        _cmbThicknessPosition = new ComboBox
        {
            Location = new Point(214, 98),
            Size = new Size(350, 24),
            DropDownStyle = ComboBoxStyle.DropDownList,
            Enabled = _chkIncludeThickness.Checked
        };
        string preEx = ManufacturingDrawingGenerator.BuildDrawingFileName(initialBaseName, _thicknessMm, true, ThicknessNamePosition.Prefix);
        string sufEx = ManufacturingDrawingGenerator.BuildDrawingFileName(initialBaseName, _thicknessMm, true, ThicknessNamePosition.Suffix);
        _cmbThicknessPosition.Items.Add($"In front of name ({preEx})");
        _cmbThicknessPosition.Items.Add($"At end of name ({sufEx})");
        _cmbThicknessPosition.SelectedIndex = settings.ThicknessPosition == ThicknessNamePosition.Suffix ? 1 : 0;

        _chkIncludeThickness.CheckedChanged += (_, _) =>
        {
            _cmbThicknessPosition.Enabled = _chkIncludeThickness.Checked;
            RefreshPreview();
        };
        _cmbThicknessPosition.SelectedIndexChanged += (_, _) => RefreshPreview();

        var lblFolder = new Label { Text = "Save Location (Folder):", Location = new Point(16, 134), Size = new Size(200, 20) };
        _txtFolder = new TextBox
        {
            Location = new Point(16, 156),
            Size = new Size(456, 24),
            Text = initialFolder
        };
        _txtFolder.TextChanged += (_, _) => RefreshPreview();

        var btnBrowse = new Button { Text = "Browse...", Location = new Point(480, 155), Size = new Size(84, 26) };
        btnBrowse.Click += OnBrowseFolder;

        var lblPrev = new Label { Text = "Final File Path:", Location = new Point(16, 190), Size = new Size(120, 20) };
        _txtFullPathPreview = new TextBox
        {
            Location = new Point(16, 212),
            Size = new Size(548, 24),
            ReadOnly = true,
            BackColor = Color.FromArgb(245, 248, 252)
        };

        _chkExportPdf = new CheckBox
        {
            Text = "Also export PDF alongside .idw",
            Location = new Point(16, 246),
            Size = new Size(235, 22),
            Checked = settings.ExportPdfAlongsideDrawing
        };

        _chkOpenFolder = new CheckBox
        {
            Text = "Open folder after saving",
            Location = new Point(265, 246),
            Size = new Size(200, 22),
            Checked = settings.OpenOutputFolderAfterGeneration
        };

        var btnSave = new Button
        {
            Text = "Save Drawing",
            Location = new Point(342, 274),
            Size = new Size(124, 32),
            BackColor = Color.FromArgb(28, 114, 198),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Barlow", 9.8f, FontStyle.Bold)
        };
        btnSave.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_txtBaseName.Text))
            {
                MessageBox.Show(this, "Please enter a drawing name.", "Save Drawing", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(_txtFolder.Text))
            {
                MessageBox.Show(this, "Please choose a folder to save.", "Save Drawing", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        };

        var btnCancel = new Button
        {
            Text = "Cancel",
            Location = new Point(474, 274),
            Size = new Size(90, 32),
            DialogResult = DialogResult.Cancel
        };

        Controls.AddRange(new Control[]
        {
            lblInfo, lblName, _txtBaseName,
            _chkIncludeThickness, _cmbThicknessPosition,
            lblFolder, _txtFolder, btnBrowse,
            lblPrev, _txtFullPathPreview,
            _chkExportPdf, _chkOpenFolder,
            btnSave, btnCancel
        });

        AcceptButton = btnSave;
        CancelButton = btnCancel;
        RefreshPreview();
    }

    private void OnBrowseFolder(object? sender, EventArgs e)
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Choose Location and Filename for Manufacturing Drawing",
            Filter = "Inventor Drawing (*.idw)|*.idw",
            InitialDirectory = Directory.Exists(_txtFolder.Text) ? _txtFolder.Text : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            FileName = Path.GetFileName(_txtFullPathPreview.Text)
        };
        if (sfd.ShowDialog(this) == DialogResult.OK)
        {
            string? dir = Path.GetDirectoryName(sfd.FileName);
            if (!string.IsNullOrEmpty(dir)) _txtFolder.Text = dir;
            string nameNoExt = Path.GetFileNameWithoutExtension(sfd.FileName);
            // Strip thickness tag if user edited directly to avoid double-tagging
            if (_thicknessMm > 0)
            {
                string tag = ManufacturingDrawingGenerator.FormatThicknessTag(_thicknessMm);
                if (nameNoExt.StartsWith(tag + "_", StringComparison.OrdinalIgnoreCase))
                    nameNoExt = nameNoExt.Substring(tag.Length + 1);
                else if (nameNoExt.EndsWith("_" + tag, StringComparison.OrdinalIgnoreCase))
                    nameNoExt = nameNoExt.Substring(0, nameNoExt.Length - tag.Length - 1);
            }
            _txtBaseName.Text = nameNoExt;
            RefreshPreview();
        }
    }

    private void RefreshPreview()
    {
        string fileName = ManufacturingDrawingGenerator.BuildDrawingFileName(
            _txtBaseName.Text.Trim(),
            _thicknessMm,
            _chkIncludeThickness.Checked,
            ThicknessPosition,
            ".idw");
        string folder = _txtFolder.Text.Trim();
        _txtFullPathPreview.Text = string.IsNullOrEmpty(folder) ? fileName : Path.Combine(folder, fileName);
    }
}
