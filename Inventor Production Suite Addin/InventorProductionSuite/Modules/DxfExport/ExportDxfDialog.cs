using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace SheetMetalDxfAddin;

/// <summary>
/// Single-part Sheet Metal flat pattern DXF export dialog with:
/// - Prefix / Suffix thickness naming option (2mm_Part.dxf vs Part_2mm.dxf)
/// - Smart notch presets (Auto by thickness / Thin / Medium / Heavy) + GDI+ close-up preview
/// - Auto-orient longest side horizontal &amp; laser CAM ACI layer colors
/// - Live interactive full flat-pattern DXF preview before saving (zoom, pan, cursor coords, warnings, inspect notch)
/// </summary>
public sealed class ExportDxfDialog : Form
{
    private readonly string _partName;
    private readonly double _thicknessMm;
    private readonly string _defaultDirectory;
    private readonly ExportSettings _settings;
    private readonly Func<ExportSettings, bool, (string RawDxf, double UnitsPerMm)>? _rawPreviewProvider;

    private string? _cachedRawDxf;
    private double _cachedUnitsPerMm = 1.0;
    private bool? _cachedTangentSetting;
    private bool? _cachedFlipSetting;
    private bool _flipBaseFace;
    private string? _lastProcessedDxf;
    private DxfProcessResult? _lastStats;
    private bool _suppressEvents;

    private readonly TextBox _txtOutputPath;
    private readonly CheckBox _chkIncludeThickness;
    private readonly ComboBox _cmbThicknessPosition;
    private readonly CheckBox _chkEnableNotches;
    private readonly CheckBox _chkAutoNotchSize;
    private readonly ComboBox _cmbShape;
    private readonly NumericUpDown _numWidth;
    private readonly NumericUpDown _numDepth;
    private readonly Button _btnPresetThin;
    private readonly Button _btnPresetMed;
    private readonly Button _btnPresetHeavy;
    private readonly NotchPreviewPanel _notchPreviewPanel;
    private readonly ComboBox _cmbAcadVersion;
    private readonly CheckBox _chkKeepBendLines;
    private readonly CheckBox _chkIncludeTangent;
    private readonly CheckBox _chkOrientHorizontal;
    private readonly CheckBox _chkLaserColors;
    private readonly CheckBox _chkCleanMismatch;
    private readonly CheckBox _chkEtchMismatch;
    private readonly CheckBox _chkOpenFolder;

    private readonly DxfPreviewControl _dxfPreview;
    private readonly Button _btnInspectNotch;
    private readonly Button _btnFlipFace;
    private readonly Button _btnExpandPreview;

    public string OutputFilePath => _txtOutputPath.Text.Trim();
    public bool FlipBaseFace => _flipBaseFace;
    public ExportSettings UpdatedSettings { get; private set; }

    public ExportDxfDialog(
        string partName,
        double thicknessMm,
        string defaultDirectory,
        ExportSettings settings,
        Func<ExportSettings, bool, (string RawDxf, double UnitsPerMm)>? rawPreviewProvider = null)
    {
        _partName = partName;
        _thicknessMm = thicknessMm;
        _defaultDirectory = defaultDirectory;
        _settings = settings.Clone();
        _rawPreviewProvider = rawPreviewProvider;
        UpdatedSettings = _settings;

        Text = "Export Sheet Metal Flat Pattern DXF";
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(1120, 615);
        MinimumSize = new Size(980, 600);
        Font = new Font("Barlow", 9.5f);

        // --- Left Settings Panel (fixed width) ---
        var leftPanel = new Panel
        {
            Dock = DockStyle.Left,
            Width = 560,
            Padding = new Padding(0)
        };

        // --- Part Info Group ---
        var grpInfo = new GroupBox
        {
            Text = "Active Sheet Metal Part",
            Location = new Point(12, 10),
            Size = new Size(536, 52)
        };

        var lblPart = new Label
        {
            Text = $"Part: {_partName}",
            Location = new Point(12, 22),
            Size = new Size(340, 20),
            Font = new Font("Barlow", 9.5f, FontStyle.Bold),
            AutoEllipsis = true
        };

        var lblThick = new Label
        {
            Text = string.Format(CultureInfo.InvariantCulture, "Thickness: {0:0.###} mm", _thicknessMm),
            Location = new Point(360, 22),
            Size = new Size(164, 20),
            TextAlign = ContentAlignment.MiddleRight
        };

        grpInfo.Controls.Add(lblPart);
        grpInfo.Controls.Add(lblThick);
        leftPanel.Controls.Add(grpInfo);

        // --- Output File Group ---
        var grpOutput = new GroupBox
        {
            Text = "Output File",
            Location = new Point(12, 68),
            Size = new Size(536, 92)
        };

        _txtOutputPath = new TextBox
        {
            Location = new Point(12, 22),
            Size = new Size(424, 23)
        };

        var btnBrowse = new Button
        {
            Text = "Browse...",
            Location = new Point(444, 20),
            Size = new Size(80, 26)
        };
        btnBrowse.Click += OnBrowseClick;

        _chkIncludeThickness = new CheckBox
        {
            Text = "Include thickness in filename:",
            Location = new Point(12, 55),
            Size = new Size(192, 22),
            Checked = _settings.AppendThicknessToFilename
        };

        string suffixEx = FlatPatternDxfExporter.BuildOutputFileName(_partName, _thicknessMm, true, thicknessPosition: ThicknessNamePosition.Suffix);
        string prefixEx = FlatPatternDxfExporter.BuildOutputFileName(_partName, _thicknessMm, true, thicknessPosition: ThicknessNamePosition.Prefix);

        _cmbThicknessPosition = new ComboBox
        {
            Location = new Point(208, 53),
            Size = new Size(316, 23),
            DropDownStyle = ComboBoxStyle.DropDownList,
            Enabled = _settings.AppendThicknessToFilename
        };
        _cmbThicknessPosition.Items.Add($"In front of name ({prefixEx})");
        _cmbThicknessPosition.Items.Add($"At end of name ({suffixEx})");
        _cmbThicknessPosition.SelectedIndex = _settings.ThicknessPosition == ThicknessNamePosition.Suffix ? 1 : 0;

        _chkIncludeThickness.CheckedChanged += (_, _) =>
        {
            _cmbThicknessPosition.Enabled = _chkIncludeThickness.Checked;
            RefreshDefaultFileName();
        };
        _cmbThicknessPosition.SelectedIndexChanged += (_, _) => RefreshDefaultFileName();

        grpOutput.Controls.Add(_txtOutputPath);
        grpOutput.Controls.Add(btnBrowse);
        grpOutput.Controls.Add(_chkIncludeThickness);
        grpOutput.Controls.Add(_cmbThicknessPosition);
        leftPanel.Controls.Add(grpOutput);

        // --- Bend-Line Notches Group ---
        var grpNotch = new GroupBox
        {
            Text = "Bend-Line Notches",
            Location = new Point(12, 166),
            Size = new Size(536, 192)
        };

        _chkEnableNotches = new CheckBox
        {
            Text = "Cut bend-line notches into flat pattern profile",
            Location = new Point(12, 22),
            Size = new Size(295, 22),
            Checked = _settings.EnableNotches
        };

        _chkAutoNotchSize = new CheckBox
        {
            Text = "Auto notch size per thickness (minimal material removal)",
            Location = new Point(12, 46),
            Size = new Size(298, 20),
            Font = new Font("Barlow", 8.5f),
            Checked = _settings.AutoNotchSizeByThickness
        };

        var lblShape = new Label
        {
            Text = "Shape:",
            Location = new Point(12, 74),
            Size = new Size(80, 22),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _cmbShape = new ComboBox
        {
            Location = new Point(98, 72),
            Size = new Size(195, 23),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _cmbShape.Items.AddRange(new object[]
        {
            "Triangle (V-Notch)",
            "Circle (Semicircle)",
            "U-Slot (Rounded)",
            "Rectangle (Square)"
        });
        _cmbShape.SelectedIndex = (int)_settings.NotchShape;

        var lblWidth = new Label
        {
            Text = "Width (mm):",
            Location = new Point(12, 104),
            Size = new Size(80, 22),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _numWidth = new NumericUpDown
        {
            Location = new Point(98, 102),
            Size = new Size(95, 23),
            DecimalPlaces = 2,
            Minimum = 0.20M,
            Maximum = 50.00M,
            Increment = 0.50M,
            Value = Math.Clamp((decimal)_settings.NotchWidthMm, 0.20M, 50.00M)
        };

        var lblDepth = new Label
        {
            Text = "Depth (mm):",
            Location = new Point(12, 134),
            Size = new Size(80, 22),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _numDepth = new NumericUpDown
        {
            Location = new Point(98, 132),
            Size = new Size(95, 23),
            DecimalPlaces = 2,
            Minimum = 0.20M,
            Maximum = 50.00M,
            Increment = 0.50M,
            Value = Math.Clamp((decimal)_settings.NotchDepthMm, 0.20M, 50.00M)
        };

        var lblPresets = new Label
        {
            Text = "Presets:",
            Location = new Point(12, 163),
            Size = new Size(54, 20),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _btnPresetThin = new Button { Text = "Std (2x1.5)", Location = new Point(68, 160), Size = new Size(76, 24), Font = new Font("Barlow", 8.2f) };
        _btnPresetMed = new Button { Text = "Med (3x2)", Location = new Point(148, 160), Size = new Size(72, 24), Font = new Font("Barlow", 8.2f) };
        _btnPresetHeavy = new Button { Text = "Heavy (5x3)", Location = new Point(224, 160), Size = new Size(78, 24), Font = new Font("Barlow", 8.2f) };

        _btnPresetThin.Click += (_, _) => ApplyPreset(2.0, 1.5);
        _btnPresetMed.Click += (_, _) => ApplyPreset(3.0, 2.0);
        _btnPresetHeavy.Click += (_, _) => ApplyPreset(5.0, 3.0);

        _notchPreviewPanel = new NotchPreviewPanel
        {
            Location = new Point(312, 22),
            Size = new Size(212, 158)
        };

        _chkEnableNotches.CheckedChanged += (_, _) => OnNotchOrDxfSettingChanged(reloadRaw: false, fitView: false);
        _chkAutoNotchSize.CheckedChanged += (_, _) => OnAutoNotchToggled();
        _cmbShape.SelectedIndexChanged += (_, _) => OnNotchOrDxfSettingChanged(reloadRaw: false, fitView: false);
        _numWidth.ValueChanged += (_, _) => OnNotchOrDxfSettingChanged(reloadRaw: false, fitView: false);
        _numDepth.ValueChanged += (_, _) => OnNotchOrDxfSettingChanged(reloadRaw: false, fitView: false);

        grpNotch.Controls.Add(_chkEnableNotches);
        grpNotch.Controls.Add(_chkAutoNotchSize);
        grpNotch.Controls.Add(lblShape);
        grpNotch.Controls.Add(_cmbShape);
        grpNotch.Controls.Add(lblWidth);
        grpNotch.Controls.Add(_numWidth);
        grpNotch.Controls.Add(lblDepth);
        grpNotch.Controls.Add(_numDepth);
        grpNotch.Controls.Add(lblPresets);
        grpNotch.Controls.Add(_btnPresetThin);
        grpNotch.Controls.Add(_btnPresetMed);
        grpNotch.Controls.Add(_btnPresetHeavy);
        grpNotch.Controls.Add(_notchPreviewPanel);
        leftPanel.Controls.Add(grpNotch);

        // --- DXF Options Group ---
        var grpDxf = new GroupBox
        {
            Text = "DXF & Laser CAM Options",
            Location = new Point(12, 366),
            Size = new Size(536, 158)
        };

        var lblAcad = new Label
        {
            Text = "AutoCAD Version:",
            Location = new Point(12, 26),
            Size = new Size(106, 22),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _cmbAcadVersion = new ComboBox
        {
            Location = new Point(122, 24),
            Size = new Size(100, 23),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _cmbAcadVersion.Items.AddRange(new object[] { "2000", "2004", "2007", "2010", "2013", "2018" });
        int verIdx = _cmbAcadVersion.Items.IndexOf(_settings.AcadVersion);
        _cmbAcadVersion.SelectedIndex = verIdx >= 0 ? verIdx : 5;

        _chkKeepBendLines = new CheckBox
        {
            Text = "Keep bend lines (IV_BEND / IV_BEND_DOWN)",
            Location = new Point(242, 25),
            Size = new Size(282, 22),
            Checked = _settings.IncludeBendLines
        };
        _chkKeepBendLines.CheckedChanged += (_, _) => OnNotchOrDxfSettingChanged(reloadRaw: false, fitView: false);

        _chkIncludeTangent = new CheckBox
        {
            Text = "Include tangent / roll lines",
            Location = new Point(12, 56),
            Size = new Size(216, 22),
            Checked = _settings.IncludeTangentLines
        };
        _chkIncludeTangent.CheckedChanged += (_, _) => OnNotchOrDxfSettingChanged(reloadRaw: true, fitView: false);

        _chkOrientHorizontal = new CheckBox
        {
            Text = "Orient longest side horizontal (auto 90 deg)",
            Location = new Point(242, 56),
            Size = new Size(282, 22),
            Checked = _settings.OrientLongestSideHorizontal
        };
        _chkOrientHorizontal.CheckedChanged += (_, _) => OnNotchOrDxfSettingChanged(reloadRaw: false, fitView: true);

        _chkLaserColors = new CheckBox
        {
            Text = "Color-code layers for CAM (ACI)",
            Location = new Point(12, 88),
            Size = new Size(216, 22),
            Checked = _settings.ApplyLaserLayerColors
        };

        _chkOpenFolder = new CheckBox
        {
            Text = "Open output folder after export",
            Location = new Point(242, 88),
            Size = new Size(282, 22),
            Checked = _settings.OpenFolderAfterExport
        };

        _chkCleanMismatch = new CheckBox
        {
            Text = "Clean countersinks & dup edges (if mismatch)",
            Location = new Point(12, 120),
            Size = new Size(265, 22),
            Font = new Font("Barlow", 8.5f),
            Checked = _settings.CleanConcentricCountersinks || _settings.RemoveDuplicateEdges
        };
        _chkCleanMismatch.CheckedChanged += (_, _) => OnNotchOrDxfSettingChanged(reloadRaw: false, fitView: false);

        _chkEtchMismatch = new CheckBox
        {
            Text = "Etch opposite-side features (if mismatch)",
            Location = new Point(282, 120),
            Size = new Size(244, 22),
            Font = new Font("Barlow", 8.5f),
            Checked = _settings.MarkMismatchedFeaturesAsEtch
        };
        _chkEtchMismatch.CheckedChanged += (_, _) => OnNotchOrDxfSettingChanged(reloadRaw: false, fitView: false);

        grpDxf.Controls.Add(lblAcad);
        grpDxf.Controls.Add(_cmbAcadVersion);
        grpDxf.Controls.Add(_chkKeepBendLines);
        grpDxf.Controls.Add(_chkIncludeTangent);
        grpDxf.Controls.Add(_chkOrientHorizontal);
        grpDxf.Controls.Add(_chkLaserColors);
        grpDxf.Controls.Add(_chkOpenFolder);
        grpDxf.Controls.Add(_chkCleanMismatch);
        grpDxf.Controls.Add(_chkEtchMismatch);
        leftPanel.Controls.Add(grpDxf);

        // --- Action Buttons (bottom of left panel) ---
        var btnViewLog = new Button
        {
            Text = "View Log",
            Location = new Point(12, 538),
            Size = new Size(80, 28)
        };
        btnViewLog.Click += OnOpenLogClick;

        var btnExport = new Button
        {
            Text = "Save / Export DXF",
            Location = new Point(316, 538),
            Size = new Size(138, 30),
            Font = new Font("Barlow", 9.5f, FontStyle.Bold)
        };
        btnExport.Click += OnExportClick;

        var btnCancel = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(462, 538),
            Size = new Size(86, 30)
        };

        leftPanel.Controls.Add(btnViewLog);
        leftPanel.Controls.Add(btnExport);
        leftPanel.Controls.Add(btnCancel);

        // --- Right Live Flat Pattern DXF Preview Group ---
        var rightContainer = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(0, 10, 12, 12)
        };

        var grpPreview = new GroupBox
        {
            Text = "Live Flat Pattern DXF Preview (Before Saving)",
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 6, 8, 8)
        };

        var previewToolbar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 32
        };

        var btnFit = new Button { Text = "Fit", Location = new Point(0, 3), Size = new Size(46, 25) };
        var btnZoomIn = new Button { Text = "+", Location = new Point(50, 3), Size = new Size(28, 25) };
        var btnZoomOut = new Button { Text = "-", Location = new Point(82, 3), Size = new Size(28, 25) };
        _btnInspectNotch = new Button { Text = "Inspect Notch", Location = new Point(114, 3), Size = new Size(94, 25), Enabled = false };
        _btnFlipFace = new Button { Text = "Flip A/B", Location = new Point(212, 3), Size = new Size(98, 25), Enabled = false };
        var btnRefresh = new Button { Text = "Refresh", Location = new Point(314, 3), Size = new Size(60, 25) };
        _btnExpandPreview = new Button { Text = "Expand...", Location = new Point(378, 3), Size = new Size(68, 25), Enabled = false };

        _dxfPreview = new DxfPreviewControl
        {
            Dock = DockStyle.Fill
        };

        btnFit.Click += (_, _) => _dxfPreview.FitToView();
        btnZoomIn.Click += (_, _) => _dxfPreview.ZoomBy(1.3f);
        btnZoomOut.Click += (_, _) => _dxfPreview.ZoomBy(0.75f);
        _btnInspectNotch.Click += (_, _) => _dxfPreview.ZoomToNextNotch();
        _btnFlipFace.Click += (_, _) =>
        {
            _flipBaseFace = !_flipBaseFace;
            RefreshFullDxfPreview(forceReloadRaw: true, fitView: true);
        };
        btnRefresh.Click += (_, _) => RefreshFullDxfPreview(forceReloadRaw: true, fitView: false);
        _btnExpandPreview.Click += OnExpandPreviewClick;

        previewToolbar.Controls.Add(btnFit);
        previewToolbar.Controls.Add(btnZoomIn);
        previewToolbar.Controls.Add(btnZoomOut);
        previewToolbar.Controls.Add(_btnInspectNotch);
        previewToolbar.Controls.Add(_btnFlipFace);
        previewToolbar.Controls.Add(btnRefresh);
        previewToolbar.Controls.Add(_btnExpandPreview);

        grpPreview.Controls.Add(_dxfPreview);
        grpPreview.Controls.Add(previewToolbar);
        rightContainer.Controls.Add(grpPreview);

        Controls.Add(rightContainer);
        Controls.Add(leftPanel);

        AcceptButton = btnExport;
        CancelButton = btnCancel;

        RefreshDefaultFileName(force: true);
        if (_chkAutoNotchSize.Checked)
        {
            ApplyAutoNotchValuesToInputs();
        }
        UpdateNotchControlsAndCloseUp();

        Shown += (_, _) => RefreshFullDxfPreview(forceReloadRaw: true, fitView: true);
    }

    private ThicknessNamePosition SelectedThicknessPosition =>
        _cmbThicknessPosition.SelectedIndex == 1 ? ThicknessNamePosition.Suffix : ThicknessNamePosition.Prefix;

    private void ApplyPreset(double widthMm, double depthMm)
    {
        _suppressEvents = true;
        _chkEnableNotches.Checked = true;
        _chkAutoNotchSize.Checked = false;
        _numWidth.Value = (decimal)widthMm;
        _numDepth.Value = (decimal)depthMm;
        _suppressEvents = false;
        OnNotchOrDxfSettingChanged(reloadRaw: false, fitView: false);
    }

    private void OnAutoNotchToggled()
    {
        if (_suppressEvents) return;
        if (_chkAutoNotchSize.Checked)
        {
            ApplyAutoNotchValuesToInputs();
        }
        OnNotchOrDxfSettingChanged(reloadRaw: false, fitView: false);
    }

    private void ApplyAutoNotchValuesToInputs()
    {
        ExportSettings temp = CaptureCurrentSettings();
        temp.AutoNotchSizeByThickness = true;
        (double w, double d) = temp.GetEffectiveNotchDimensions(_thicknessMm);
        _suppressEvents = true;
        _numWidth.Value = Math.Clamp((decimal)w, _numWidth.Minimum, _numWidth.Maximum);
        _numDepth.Value = Math.Clamp((decimal)d, _numDepth.Minimum, _numDepth.Maximum);
        _suppressEvents = false;
    }

    private void RefreshDefaultFileName(bool force = false)
    {
        string currentDir = _defaultDirectory;
        if (!force && !string.IsNullOrWhiteSpace(_txtOutputPath.Text))
        {
            string? existingDir = Path.GetDirectoryName(_txtOutputPath.Text);
            if (!string.IsNullOrWhiteSpace(existingDir))
            {
                currentDir = existingDir;
            }
        }

        string targetDir = FlatPatternDxfExporter.EnsureThicknessDxfSubfolder(currentDir, _thicknessMm);
        string fileName = FlatPatternDxfExporter.BuildOutputFileName(
            _partName,
            _thicknessMm,
            _chkIncludeThickness.Checked,
            thicknessPosition: SelectedThicknessPosition);
        _txtOutputPath.Text = Path.Combine(targetDir, fileName);
    }

    private void OnNotchOrDxfSettingChanged(bool reloadRaw, bool fitView)
    {
        if (_suppressEvents) return;
        UpdateNotchControlsAndCloseUp();
        if (IsHandleCreated && Visible)
        {
            RefreshFullDxfPreview(forceReloadRaw: reloadRaw, fitView: fitView);
        }
    }

    private void UpdateNotchControlsAndCloseUp()
    {
        bool enabled = _chkEnableNotches.Checked;
        bool manualSize = enabled && !_chkAutoNotchSize.Checked;
        NotchShape shape = (NotchShape)Math.Max(0, _cmbShape.SelectedIndex);

        _chkAutoNotchSize.Enabled = enabled;
        _cmbShape.Enabled = enabled;
        _numWidth.Enabled = manualSize;
        _numDepth.Enabled = manualSize && shape != NotchShape.Circle;
        _btnPresetThin.Enabled = enabled;
        _btnPresetMed.Enabled = enabled;
        _btnPresetHeavy.Enabled = enabled;

        _notchPreviewPanel.UpdatePreview(
            enabled,
            shape,
            (double)_numWidth.Value,
            (double)_numDepth.Value);
    }

    private ExportSettings CaptureCurrentSettings()
    {
        ExportSettings s = _settings.Clone();
        s.AppendThicknessToFilename = _chkIncludeThickness.Checked;
        s.ThicknessPosition = SelectedThicknessPosition;
        s.EnableNotches = _chkEnableNotches.Checked;
        s.AutoNotchSizeByThickness = _chkAutoNotchSize.Checked;
        s.NotchShape = (NotchShape)Math.Max(0, _cmbShape.SelectedIndex);
        s.NotchWidthMm = (double)_numWidth.Value;
        s.NotchDepthMm = (double)_numDepth.Value;
        s.AcadVersion = _cmbAcadVersion.SelectedItem?.ToString() ?? "2018";
        s.IncludeBendLines = _chkKeepBendLines.Checked;
        s.IncludeTangentLines = _chkIncludeTangent.Checked;
        s.OrientLongestSideHorizontal = _chkOrientHorizontal.Checked;
        s.ApplyLaserLayerColors = _chkLaserColors.Checked;
        s.CleanConcentricCountersinks = _chkCleanMismatch.Checked;
        s.RemoveDuplicateEdges = _chkCleanMismatch.Checked;
        s.MarkMismatchedFeaturesAsEtch = _chkEtchMismatch.Checked;
        s.OpenFolderAfterExport = _chkOpenFolder.Checked;
        return s;
    }

    private void RefreshFullDxfPreview(bool forceReloadRaw, bool fitView)
    {
        if (_rawPreviewProvider is null)
        {
            _dxfPreview.SetStatusMessage("Live DXF preview unavailable.");
            return;
        }

        try
        {
            ExportSettings current = CaptureCurrentSettings();
            bool needRaw = forceReloadRaw ||
                           _cachedRawDxf is null ||
                           _cachedTangentSetting != current.IncludeTangentLines ||
                           _cachedFlipSetting != _flipBaseFace;

            if (needRaw)
            {
                Cursor = Cursors.WaitCursor;
                _dxfPreview.SetStatusMessage("Generating flat pattern preview from Inventor...");
                _dxfPreview.Refresh();

                (_cachedRawDxf, _cachedUnitsPerMm) = _rawPreviewProvider(current, _flipBaseFace);
                _cachedTangentSetting = current.IncludeTangentLines;
                _cachedFlipSetting = _flipBaseFace;
            }

            DxfNotchOptions notchOpts = FlatPatternDxfExporter.BuildNotchOptions(current, _thicknessMm, _cachedUnitsPerMm);
            (_lastProcessedDxf, _lastStats) = DxfVNotchProcessor.ProcessContent(_cachedRawDxf!, notchOpts);
            _dxfPreview.LoadPreview(_lastProcessedDxf, _cachedRawDxf, _lastStats, _cachedUnitsPerMm, preserveViewIfPossible: !fitView);
            _btnInspectNotch.Enabled = _dxfPreview.NotchFocusCount > 0;
            _btnExpandPreview.Enabled = true;

            // Only activate Flip Face button when top & bottom faces actually differ (or user already flipped).
            bool allowFlip = _lastStats.FaceMismatchDetected || _flipBaseFace;
            _btnFlipFace.Enabled = allowFlip;
            _btnFlipFace.Text = _flipBaseFace ? "Side B (Flip)" : (allowFlip ? "Side A (Flip)" : "Flip A/B");
            _btnFlipFace.BackColor = allowFlip
                ? (_flipBaseFace ? Color.FromArgb(255, 224, 150) : Color.FromArgb(255, 240, 195))
                : SystemColors.Control;
        }
        catch (Exception ex)
        {
            AddinLogger.Warn($"Preview generation failed for '{_partName}': {ex.Message}");
            _dxfPreview.SetStatusMessage($"Preview error: {ex.Message}");
            _btnInspectNotch.Enabled = false;
            _btnFlipFace.Enabled = _flipBaseFace;
            _btnExpandPreview.Enabled = false;
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void OnExpandPreviewClick(object? sender, EventArgs e)
    {
        if (_lastProcessedDxf is null || _lastStats is null) return;

        using var dlg = new DxfPreviewDialog(
            _partName,
            _thicknessMm,
            _lastProcessedDxf,
            _cachedRawDxf,
            _lastStats,
            _cachedUnitsPerMm);
        dlg.ShowDialog(this);
    }

    private void OnOpenLogClick(object? sender, EventArgs e)
    {
        if (File.Exists(AddinLogger.LogFilePath))
        {
            Process.Start(new ProcessStartInfo(AddinLogger.LogFilePath) { UseShellExecute = true });
        }
        else
        {
            MessageBox.Show(this, $"Log file has not been created yet:\n{AddinLogger.LogFilePath}",
                "Add-in Log", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void OnBrowseClick(object? sender, EventArgs e)
    {
        string? currentDir = Path.GetDirectoryName(_txtOutputPath.Text);
        string initialDir = !string.IsNullOrWhiteSpace(currentDir) && Directory.Exists(currentDir)
            ? currentDir
            : _defaultDirectory;

        using var sfd = new SaveFileDialog
        {
            Title = "Save Flat Pattern DXF",
            Filter = "AutoCAD DXF Files (*.dxf)|*.dxf|All Files (*.*)|*.*",
            DefaultExt = "dxf",
            FileName = Path.GetFileName(_txtOutputPath.Text),
            InitialDirectory = initialDir
        };

        if (sfd.ShowDialog(this) == DialogResult.OK)
        {
            string? chosenDir = Path.GetDirectoryName(sfd.FileName);
            string chosenFile = Path.GetFileName(sfd.FileName);
            string targetDir = !string.IsNullOrWhiteSpace(chosenDir)
                ? FlatPatternDxfExporter.EnsureThicknessDxfSubfolder(chosenDir, _thicknessMm)
                : FlatPatternDxfExporter.EnsureThicknessDxfSubfolder(_defaultDirectory, _thicknessMm);
            _txtOutputPath.Text = Path.Combine(targetDir, chosenFile);
        }
    }

    private void OnExportClick(object? sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_txtOutputPath.Text))
        {
            MessageBox.Show(this, "Please select an output DXF file path.", "Export Flat DXF",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        UpdatedSettings = CaptureCurrentSettings();
        DialogResult = DialogResult.OK;
        Close();
    }
}
