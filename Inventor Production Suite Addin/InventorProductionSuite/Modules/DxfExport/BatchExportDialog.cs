using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace SheetMetalDxfAddin;

/// <summary>
/// Assembly batch Sheet Metal DXF export dialog with:
/// - Embedded live DXF preview of ALL parts with Prev / Next navigation buttons (and full-screen Expand)
/// - Per-thickness automatic notch sizing (minimal material removal) shown live per part in the list &amp; preview
/// - Material &amp; thickness subfolder sorting, prefix/suffix thickness naming, laser CAM options, and progress bar
/// </summary>
public sealed class BatchExportDialog : Form
{
    private readonly List<AssemblySheetMetalItem> _items;
    private readonly ExportSettings _settings;
    private readonly Dictionary<string, (string RawDxf, double UnitsPerMm, bool TangentSetting, bool Flipped)> _rawCache =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _flippedPartKeys = new(StringComparer.OrdinalIgnoreCase);

    private int _previewIndex;
    private bool _syncingSelection;

    private readonly TextBox _txtOutputFolder;
    private readonly ListView _listParts;
    private readonly CheckBox _chkSortByMaterial;
    private readonly CheckBox _chkSortByThickness;
    private readonly CheckBox _chkIncludeThickness;
    private readonly ComboBox _cmbThicknessPosition;
    private readonly CheckBox _chkAppendQty;
    private readonly Label _lblFilenameExample;
    private readonly CheckBox _chkEnableNotches;
    private readonly CheckBox _chkAutoNotchSize;
    private readonly ComboBox _cmbShape;
    private readonly NumericUpDown _numWidth;
    private readonly NumericUpDown _numDepth;
    private readonly ComboBox _cmbAcadVersion;
    private readonly CheckBox _chkKeepBendLines;
    private readonly CheckBox _chkIncludeTangent;
    private readonly CheckBox _chkOrientHorizontal;
    private readonly CheckBox _chkLaserColors;
    private readonly CheckBox _chkCleanMismatch;
    private readonly CheckBox _chkEtchMismatch;
    private readonly CheckBox _chkOpenFolder;
    private readonly ProgressBar _progressBar;
    private readonly Label _lblStatus;
    private readonly Button _btnExport;
    private readonly Button _btnClose;

    // Right-side live multi-part preview controls
    private readonly DxfPreviewControl _dxfPreview;
    private readonly Button _btnPrevPart;
    private readonly Button _btnNextPart;
    private readonly Label _lblPreviewHeader;
    private readonly Button _btnInspectNotch;
    private readonly Button _btnFlipFace;
    private readonly Button _btnExpandPreview;

    public BatchExportDialog(
        Inventor.AssemblyDocument asmDoc,
        List<AssemblySheetMetalItem> items,
        string defaultOutputFolder,
        ExportSettings settings)
    {
        _items = items;
        _settings = settings.Clone();

        string asmName = !string.IsNullOrWhiteSpace(asmDoc.FullFileName)
            ? Path.GetFileNameWithoutExtension(asmDoc.FullFileName)
            : asmDoc.DisplayName;

        Text = $"Batch Export Sheet Metal DXF - {asmName}";
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(1260, 742);
        MinimumSize = new Size(1060, 695);
        Font = new Font("Barlow", 9.5f);

        // --- Left Settings & Parts Panel ---
        var leftPanel = new Panel
        {
            Dock = DockStyle.Left,
            Width = 668,
            Padding = new Padding(0)
        };

        // --- Output Folder ---
        var grpFolder = new GroupBox
        {
            Text = "Output Folder",
            Location = new Point(12, 10),
            Size = new Size(646, 54)
        };

        _txtOutputFolder = new TextBox
        {
            Location = new Point(12, 22),
            Size = new Size(532, 23),
            Text = defaultOutputFolder
        };

        var btnBrowse = new Button
        {
            Text = "Browse...",
            Location = new Point(552, 20),
            Size = new Size(82, 26)
        };
        btnBrowse.Click += OnBrowseFolder;

        grpFolder.Controls.Add(_txtOutputFolder);
        grpFolder.Controls.Add(btnBrowse);
        leftPanel.Controls.Add(grpFolder);

        // --- Parts ListView ---
        var grpParts = new GroupBox
        {
            Text = $"Sheet Metal Parts Found ({_items.Count} unique)",
            Location = new Point(12, 70),
            Size = new Size(646, 222)
        };

        _listParts = new ListView
        {
            Location = new Point(12, 22),
            Size = new Size(622, 158),
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            GridLines = true
        };

        _listParts.Columns.Add("Part Name", 220);
        _listParts.Columns.Add("Thk (mm)", 74, HorizontalAlignment.Right);
        _listParts.Columns.Add("Notch (mm)", 90, HorizontalAlignment.Center);
        _listParts.Columns.Add("Material", 162);
        _listParts.Columns.Add("Qty", 50, HorizontalAlignment.Right);

        foreach (AssemblySheetMetalItem item in _items)
        {
            var lvi = new ListViewItem(item.PartName)
            {
                Checked = true,
                Tag = item
            };
            lvi.SubItems.Add(item.ThicknessMm.ToString("0.###", CultureInfo.InvariantCulture));
            lvi.SubItems.Add(FormatNotchColumn(_settings, item.ThicknessMm));
            lvi.SubItems.Add(item.Material);
            lvi.SubItems.Add(item.Quantity.ToString(CultureInfo.InvariantCulture));
            _listParts.Items.Add(lvi);
        }

        _listParts.SelectedIndexChanged += OnPartListSelectionChanged;
        _listParts.DoubleClick += (_, _) => OpenExpandedPreview();

        var btnSelectAll = new Button
        {
            Text = "Select All",
            Location = new Point(12, 186),
            Size = new Size(86, 26)
        };
        btnSelectAll.Click += (_, _) => SetAllChecked(true);

        var btnSelectNone = new Button
        {
            Text = "Select None",
            Location = new Point(104, 186),
            Size = new Size(88, 26)
        };
        btnSelectNone.Click += (_, _) => SetAllChecked(false);

        int totalQty = _items.Sum(i => i.Quantity);
        var lblTotalQty = new Label
        {
            Text = $"Total instances: {totalQty}",
            Location = new Point(440, 190),
            Size = new Size(194, 20),
            TextAlign = ContentAlignment.MiddleRight
        };

        grpParts.Controls.Add(_listParts);
        grpParts.Controls.Add(btnSelectAll);
        grpParts.Controls.Add(btnSelectNone);
        grpParts.Controls.Add(lblTotalQty);
        leftPanel.Controls.Add(grpParts);

        // --- Naming & Folder Options ---
        var grpNaming = new GroupBox
        {
            Text = "File & Folder Organization",
            Location = new Point(12, 298),
            Size = new Size(646, 102)
        };

        _chkSortByMaterial = new CheckBox
        {
            Text = @"Material subfolders",
            Location = new Point(12, 24),
            Size = new Size(146, 22),
            Checked = _settings.SortIntoMaterialSubfolders
        };
        _chkSortByMaterial.CheckedChanged += (_, _) => UpdateFilenameExample();

        _chkSortByThickness = new CheckBox
        {
            Text = @"Thickness folders (2mm DXF FILES\)",
            Location = new Point(166, 24),
            Size = new Size(242, 22),
            Checked = _settings.SortIntoThicknessSubfolders
        };
        _chkSortByThickness.CheckedChanged += (_, _) => UpdateFilenameExample();

        _chkAppendQty = new CheckBox
        {
            Text = "Append quantity (_QTYx)",
            Location = new Point(416, 24),
            Size = new Size(190, 22),
            Checked = _settings.AppendQuantityToFilename
        };
        _chkAppendQty.CheckedChanged += (_, _) => UpdateFilenameExample();

        _chkIncludeThickness = new CheckBox
        {
            Text = "Include thickness in filename:",
            Location = new Point(12, 52),
            Size = new Size(192, 22),
            Checked = _settings.AppendThicknessToFilename
        };

        _cmbThicknessPosition = new ComboBox
        {
            Location = new Point(208, 50),
            Size = new Size(240, 23),
            DropDownStyle = ComboBoxStyle.DropDownList,
            Enabled = _settings.AppendThicknessToFilename
        };
        _cmbThicknessPosition.Items.Add("In front of name (2mm_Part.dxf)");
        _cmbThicknessPosition.Items.Add("At end of name (Part_2mm.dxf)");
        _cmbThicknessPosition.SelectedIndex = _settings.ThicknessPosition == ThicknessNamePosition.Suffix ? 1 : 0;

        _chkIncludeThickness.CheckedChanged += (_, _) =>
        {
            _cmbThicknessPosition.Enabled = _chkIncludeThickness.Checked;
            UpdateFilenameExample();
        };
        _cmbThicknessPosition.SelectedIndexChanged += (_, _) => UpdateFilenameExample();

        _lblFilenameExample = new Label
        {
            Location = new Point(12, 78),
            Size = new Size(622, 18),
            ForeColor = Color.FromArgb(40, 95, 160),
            AutoEllipsis = true
        };

        grpNaming.Controls.Add(_chkSortByMaterial);
        grpNaming.Controls.Add(_chkSortByThickness);
        grpNaming.Controls.Add(_chkAppendQty);
        grpNaming.Controls.Add(_chkIncludeThickness);
        grpNaming.Controls.Add(_cmbThicknessPosition);
        grpNaming.Controls.Add(_lblFilenameExample);
        leftPanel.Controls.Add(grpNaming);

        // --- Shared Notch & DXF Settings ---
        var grpSettings = new GroupBox
        {
            Text = "Notch & Laser CAM Settings",
            Location = new Point(12, 406),
            Size = new Size(646, 224)
        };

        _chkEnableNotches = new CheckBox
        {
            Text = "Cut bend-line notches",
            Location = new Point(12, 24),
            Size = new Size(164, 22),
            Checked = _settings.EnableNotches
        };

        var lblShape = new Label
        {
            Text = "Shape:",
            Location = new Point(182, 26),
            Size = new Size(46, 20)
        };

        _cmbShape = new ComboBox
        {
            Location = new Point(230, 23),
            Size = new Size(156, 23),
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
            Text = "W:",
            Location = new Point(394, 26),
            Size = new Size(22, 20)
        };

        _numWidth = new NumericUpDown
        {
            Location = new Point(418, 23),
            Size = new Size(68, 23),
            DecimalPlaces = 2,
            Minimum = 0.20M,
            Maximum = 50.00M,
            Increment = 0.50M,
            Value = Math.Clamp((decimal)_settings.NotchWidthMm, 0.20M, 50.00M)
        };

        var lblDepth = new Label
        {
            Text = "D:",
            Location = new Point(494, 26),
            Size = new Size(22, 20)
        };

        _numDepth = new NumericUpDown
        {
            Location = new Point(518, 23),
            Size = new Size(68, 23),
            DecimalPlaces = 2,
            Minimum = 0.20M,
            Maximum = 50.00M,
            Increment = 0.50M,
            Value = Math.Clamp((decimal)_settings.NotchDepthMm, 0.20M, 50.00M)
        };

        _chkAutoNotchSize = new CheckBox
        {
            Text = "Auto notch size per thickness (<=1: 1.2x1 | <=1.5: 1.6x1.2 | <=2: 2x1.5 | <=3: 2.5x1.8 | >3: scaled)",
            Location = new Point(12, 54),
            Size = new Size(624, 22),
            Font = new Font("Barlow", 8.5f),
            Checked = _settings.AutoNotchSizeByThickness
        };

        var lblAcad = new Label
        {
            Text = "AutoCAD Version:",
            Location = new Point(12, 88),
            Size = new Size(106, 22)
        };

        _cmbAcadVersion = new ComboBox
        {
            Location = new Point(122, 85),
            Size = new Size(92, 23),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _cmbAcadVersion.Items.AddRange(new object[] { "2000", "2004", "2007", "2010", "2013", "2018" });
        int verIdx = _cmbAcadVersion.Items.IndexOf(_settings.AcadVersion);
        _cmbAcadVersion.SelectedIndex = verIdx >= 0 ? verIdx : 5;

        _chkKeepBendLines = new CheckBox
        {
            Text = "Keep bend lines",
            Location = new Point(236, 87),
            Size = new Size(134, 22),
            Checked = _settings.IncludeBendLines
        };

        _chkIncludeTangent = new CheckBox
        {
            Text = "Include tangent / roll lines",
            Location = new Point(386, 87),
            Size = new Size(240, 22),
            Checked = _settings.IncludeTangentLines
        };

        _chkOrientHorizontal = new CheckBox
        {
            Text = "Orient longest side horizontal (auto 90 deg)",
            Location = new Point(12, 120),
            Size = new Size(280, 22),
            Checked = _settings.OrientLongestSideHorizontal
        };

        _chkLaserColors = new CheckBox
        {
            Text = "Color-code layers for laser CAM (ACI)",
            Location = new Point(308, 120),
            Size = new Size(280, 22),
            Checked = _settings.ApplyLaserLayerColors
        };

        _chkCleanMismatch = new CheckBox
        {
            Text = "Clean countersinks & dup edges (if mismatch)",
            Location = new Point(12, 152),
            Size = new Size(288, 22),
            Font = new Font("Barlow", 8.5f),
            Checked = _settings.CleanConcentricCountersinks || _settings.RemoveDuplicateEdges
        };

        _chkEtchMismatch = new CheckBox
        {
            Text = "Etch opposite-side features (if mismatch)",
            Location = new Point(308, 152),
            Size = new Size(288, 22),
            Font = new Font("Barlow", 8.5f),
            Checked = _settings.MarkMismatchedFeaturesAsEtch
        };

        _chkOpenFolder = new CheckBox
        {
            Text = "Open output folder after batch export completes",
            Location = new Point(12, 184),
            Size = new Size(340, 22),
            Checked = _settings.OpenFolderAfterExport
        };

        // Wire live preview & notch column updates on every option change
        _chkEnableNotches.CheckedChanged += (_, _) => OnSettingsChanged(fitView: false);
        _chkAutoNotchSize.CheckedChanged += (_, _) => OnSettingsChanged(fitView: false);
        _cmbShape.SelectedIndexChanged += (_, _) => OnSettingsChanged(fitView: false);
        _numWidth.ValueChanged += (_, _) => OnSettingsChanged(fitView: false);
        _numDepth.ValueChanged += (_, _) => OnSettingsChanged(fitView: false);
        _chkKeepBendLines.CheckedChanged += (_, _) => OnSettingsChanged(fitView: false);
        _chkIncludeTangent.CheckedChanged += (_, _) => OnSettingsChanged(fitView: false);
        _chkOrientHorizontal.CheckedChanged += (_, _) => OnSettingsChanged(fitView: true);
        _chkCleanMismatch.CheckedChanged += (_, _) => OnSettingsChanged(fitView: false);
        _chkEtchMismatch.CheckedChanged += (_, _) => OnSettingsChanged(fitView: false);

        grpSettings.Controls.Add(_chkEnableNotches);
        grpSettings.Controls.Add(lblShape);
        grpSettings.Controls.Add(_cmbShape);
        grpSettings.Controls.Add(lblWidth);
        grpSettings.Controls.Add(_numWidth);
        grpSettings.Controls.Add(lblDepth);
        grpSettings.Controls.Add(_numDepth);
        grpSettings.Controls.Add(_chkAutoNotchSize);
        grpSettings.Controls.Add(lblAcad);
        grpSettings.Controls.Add(_cmbAcadVersion);
        grpSettings.Controls.Add(_chkKeepBendLines);
        grpSettings.Controls.Add(_chkIncludeTangent);
        grpSettings.Controls.Add(_chkOrientHorizontal);
        grpSettings.Controls.Add(_chkLaserColors);
        grpSettings.Controls.Add(_chkCleanMismatch);
        grpSettings.Controls.Add(_chkEtchMismatch);
        grpSettings.Controls.Add(_chkOpenFolder);
        leftPanel.Controls.Add(grpSettings);

        // --- Progress Bar & Status ---
        _progressBar = new ProgressBar
        {
            Location = new Point(12, 640),
            Size = new Size(646, 20),
            Minimum = 0,
            Maximum = Math.Max(1, _items.Count),
            Value = 0
        };

        _lblStatus = new Label
        {
            Text = "Ready. Use < Prev / Next > or click any part to preview every DXF before saving.",
            Location = new Point(12, 666),
            Size = new Size(646, 20),
            AutoEllipsis = true
        };

        var btnViewLog = new Button
        {
            Text = "View Log",
            Location = new Point(12, 694),
            Size = new Size(80, 28)
        };
        btnViewLog.Click += OnOpenLogClick;

        _btnExport = new Button
        {
            Text = "Export Selected",
            Location = new Point(436, 694),
            Size = new Size(124, 28),
            Font = new Font("Barlow", 9.5f, FontStyle.Bold)
        };
        _btnExport.Click += OnExportClick;

        _btnClose = new Button
        {
            Text = "Close",
            DialogResult = DialogResult.Cancel,
            Location = new Point(566, 694),
            Size = new Size(92, 28)
        };

        leftPanel.Controls.Add(_progressBar);
        leftPanel.Controls.Add(_lblStatus);
        leftPanel.Controls.Add(btnViewLog);
        leftPanel.Controls.Add(_btnExport);
        leftPanel.Controls.Add(_btnClose);

        // --- Right Live Multi-Part DXF Preview Panel ---
        var rightContainer = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(0, 10, 12, 12)
        };

        var grpPreview = new GroupBox
        {
            Text = "Live Batch DXF Preview (Before Saving)",
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 6, 8, 8)
        };

        // Row 1: Prev / Next part navigation bar
        var navBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 34
        };

        _btnPrevPart = new Button
        {
            Text = "< Prev",
            Location = new Point(0, 3),
            Size = new Size(74, 27),
            Font = new Font("Barlow", 9.5f, FontStyle.Bold),
            Enabled = _items.Count > 1
        };
        _btnPrevPart.Click += (_, _) => NavigatePreview(_previewIndex - 1);

        _btnNextPart = new Button
        {
            Text = "Next >",
            Location = new Point(80, 3),
            Size = new Size(74, 27),
            Font = new Font("Barlow", 9.5f, FontStyle.Bold),
            Enabled = _items.Count > 1
        };
        _btnNextPart.Click += (_, _) => NavigatePreview(_previewIndex + 1);

        _lblPreviewHeader = new Label
        {
            Location = new Point(162, 7),
            Size = new Size(380, 20),
            Font = new Font("Barlow", 9.5f, FontStyle.Bold),
            AutoEllipsis = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };

        navBar.Controls.Add(_btnPrevPart);
        navBar.Controls.Add(_btnNextPart);
        navBar.Controls.Add(_lblPreviewHeader);

        // Row 2: Zoom / Fit / Inspect Notch / Expand toolbar
        var toolsBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 32
        };

        var btnFit = new Button { Text = "Fit", Location = new Point(0, 3), Size = new Size(46, 25) };
        var btnZoomIn = new Button { Text = "+", Location = new Point(50, 3), Size = new Size(28, 25) };
        var btnZoomOut = new Button { Text = "-", Location = new Point(82, 3), Size = new Size(28, 25) };
        _btnInspectNotch = new Button { Text = "Inspect Notch", Location = new Point(114, 3), Size = new Size(94, 25), Enabled = false };
        _btnFlipFace = new Button { Text = "Flip A/B", Location = new Point(212, 3), Size = new Size(98, 25), Enabled = false };
        _btnExpandPreview = new Button { Text = "Expand...", Location = new Point(314, 3), Size = new Size(72, 25), Enabled = _items.Count > 0 };

        _dxfPreview = new DxfPreviewControl
        {
            Dock = DockStyle.Fill
        };

        btnFit.Click += (_, _) => _dxfPreview.FitToView();
        btnZoomIn.Click += (_, _) => _dxfPreview.ZoomBy(1.3f);
        btnZoomOut.Click += (_, _) => _dxfPreview.ZoomBy(0.75f);
        _btnInspectNotch.Click += (_, _) => _dxfPreview.ZoomToNextNotch();
        _btnFlipFace.Click += (_, _) => ToggleFlipForCurrentPart();
        _btnExpandPreview.Click += (_, _) => OpenExpandedPreview();

        toolsBar.Controls.Add(btnFit);
        toolsBar.Controls.Add(btnZoomIn);
        toolsBar.Controls.Add(btnZoomOut);
        toolsBar.Controls.Add(_btnInspectNotch);
        toolsBar.Controls.Add(_btnFlipFace);
        toolsBar.Controls.Add(_btnExpandPreview);

        grpPreview.Controls.Add(_dxfPreview);
        grpPreview.Controls.Add(toolsBar);
        grpPreview.Controls.Add(navBar);
        rightContainer.Controls.Add(grpPreview);

        Controls.Add(rightContainer);
        Controls.Add(leftPanel);

        AcceptButton = _btnExport;
        CancelButton = _btnClose;

        UpdateNotchControlsState();
        if (_listParts.Items.Count > 0)
        {
            _syncingSelection = true;
            _listParts.Items[0].Selected = true;
            _syncingSelection = false;
        }
        UpdateFilenameExample();

        Shown += (_, _) =>
        {
            if (_items.Count > 0)
            {
                LoadPreviewForIndex(0, fitView: true);
            }
        };
    }

    private ThicknessNamePosition SelectedThicknessPosition =>
        _cmbThicknessPosition.SelectedIndex == 1 ? ThicknessNamePosition.Suffix : ThicknessNamePosition.Prefix;

    private static string FormatNotchColumn(ExportSettings s, double thicknessMm)
    {
        if (!s.EnableNotches) return "Off";
        (double w, double d) = s.GetEffectiveNotchDimensions(thicknessMm);
        return s.NotchShape == NotchShape.Circle
            ? string.Format(CultureInfo.InvariantCulture, "D={0:0.##}", w)
            : string.Format(CultureInfo.InvariantCulture, "{0:0.##} x {1:0.##}", w, d);
    }

    private void RefreshNotchColumnInList()
    {
        ExportSettings current = CaptureCurrentSettings();
        for (int i = 0; i < _listParts.Items.Count && i < _items.Count; i++)
        {
            _listParts.Items[i].SubItems[2].Text = FormatNotchColumn(current, _items[i].ThicknessMm);
        }
    }

    private void OnSettingsChanged(bool fitView)
    {
        UpdateNotchControlsState();
        RefreshNotchColumnInList();
        if (IsHandleCreated && Visible && _items.Count > 0)
        {
            LoadPreviewForIndex(_previewIndex, fitView: fitView);
        }
    }

    private void OnPartListSelectionChanged(object? sender, EventArgs e)
    {
        if (_syncingSelection) return;
        UpdateFilenameExample();
        if (_listParts.SelectedIndices.Count > 0)
        {
            int idx = _listParts.SelectedIndices[0];
            if (idx != _previewIndex && IsHandleCreated && Visible)
            {
                LoadPreviewForIndex(idx, fitView: true);
            }
        }
    }

    private void NavigatePreview(int targetIndex)
    {
        if (_items.Count == 0) return;
        int wrapped = ((targetIndex % _items.Count) + _items.Count) % _items.Count;

        _syncingSelection = true;
        _listParts.SelectedItems.Clear();
        _listParts.Items[wrapped].Selected = true;
        _listParts.Items[wrapped].EnsureVisible();
        _syncingSelection = false;

        UpdateFilenameExample();
        LoadPreviewForIndex(wrapped, fitView: true);
    }

    private void ToggleFlipForCurrentPart()
    {
        if (_previewIndex < 0 || _previewIndex >= _items.Count) return;
        string key = _items[_previewIndex].UniqueKey;
        if (!_flippedPartKeys.Add(key))
        {
            _flippedPartKeys.Remove(key);
        }
        LoadPreviewForIndex(_previewIndex, fitView: true);
    }

    private DxfPreviewSlide BuildSlideForIndex(int index)
    {
        AssemblySheetMetalItem item = _items[index];
        ExportSettings current = CaptureCurrentSettings();
        bool flipped = _flippedPartKeys.Contains(item.UniqueKey);

        if (!_rawCache.TryGetValue(item.UniqueKey, out var cached) ||
            cached.TangentSetting != current.IncludeTangentLines ||
            cached.Flipped != flipped)
        {
            (string rawDxf, double unitsPerMm) = FlatPatternDxfExporter.ExportRawFlatPatternForPreview(item.PartDocument, current, flipped);
            cached = (rawDxf, unitsPerMm, current.IncludeTangentLines, flipped);
            _rawCache[item.UniqueKey] = cached;
        }

        DxfNotchOptions notchOpts = FlatPatternDxfExporter.BuildNotchOptions(current, item.ThicknessMm, cached.UnitsPerMm);
        (string processedDxf, DxfProcessResult stats) = DxfVNotchProcessor.ProcessContent(cached.RawDxf, notchOpts);

        return new DxfPreviewSlide
        {
            PartName = item.PartName,
            ThicknessMm = item.ThicknessMm,
            NotchLabel = FormatNotchColumn(current, item.ThicknessMm),
            ProcessedDxf = processedDxf,
            RawDxfForReferenceBends = cached.RawDxf,
            Stats = stats,
            UnitsPerMm = cached.UnitsPerMm
        };
    }

    private void LoadPreviewForIndex(int index, bool fitView)
    {
        if (index < 0 || index >= _items.Count) return;
        _previewIndex = index;
        AssemblySheetMetalItem item = _items[index];

        try
        {
            Cursor = Cursors.WaitCursor;
            _lblPreviewHeader.Text = $"[{index + 1}/{_items.Count}] Loading {item.PartName}...";
            _dxfPreview.SetStatusMessage($"Generating preview for {item.PartName} ({index + 1} of {_items.Count})...");
            _dxfPreview.Refresh();

            DxfPreviewSlide slide = BuildSlideForIndex(index);

            _lblPreviewHeader.Text = string.Format(
                CultureInfo.InvariantCulture,
                "[{0}/{1}] {2} ({3:0.###} mm | Notch: {4})",
                index + 1,
                _items.Count,
                slide.PartName,
                slide.ThicknessMm,
                slide.NotchLabel);

            _dxfPreview.LoadPreview(
                slide.ProcessedDxf,
                slide.RawDxfForReferenceBends,
                slide.Stats,
                slide.UnitsPerMm,
                preserveViewIfPossible: !fitView);

            _btnInspectNotch.Enabled = _dxfPreview.NotchFocusCount > 0;
            _btnExpandPreview.Enabled = true;

            bool isFlipped = _flippedPartKeys.Contains(item.UniqueKey);
            bool allowFlip = slide.Stats.FaceMismatchDetected || isFlipped;
            _btnFlipFace.Enabled = allowFlip;
            _btnFlipFace.Text = isFlipped ? "Side B (Flip)" : (allowFlip ? "Side A (Flip)" : "Flip A/B");
            _btnFlipFace.BackColor = allowFlip
                ? (isFlipped ? Color.FromArgb(255, 224, 150) : Color.FromArgb(255, 240, 195))
                : SystemColors.Control;
            _lblStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Previewing {0}/{1}: {2} ({3:0.##} x {4:0.##} mm, Notch: {5}, {6} notches cut).",
                index + 1,
                _items.Count,
                item.PartName,
                slide.Stats.PartWidthMm,
                slide.Stats.PartHeightMm,
                slide.NotchLabel,
                slide.Stats.NotchesCut);
        }
        catch (Exception ex)
        {
            AddinLogger.Warn($"Preview failed for '{item.PartName}': {ex.Message}");
            _lblPreviewHeader.Text = $"[{index + 1}/{_items.Count}] {item.PartName} (Error)";
            _dxfPreview.SetStatusMessage($"Preview error: {ex.Message}");
            _btnInspectNotch.Enabled = false;
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void OpenExpandedPreview()
    {
        if (_items.Count == 0) return;

        using var dlg = new DxfPreviewDialog(_items.Count, _previewIndex, BuildSlideForIndex);
        dlg.ShowDialog(this);

        if (dlg.CurrentIndex != _previewIndex)
        {
            NavigatePreview(dlg.CurrentIndex);
        }
    }

    private AssemblySheetMetalItem? GetSelectedItem()
    {
        if (_listParts.SelectedItems.Count > 0 && _listParts.SelectedItems[0].Tag is AssemblySheetMetalItem sel)
        {
            return sel;
        }
        return _items.Count > 0 ? _items[Math.Clamp(_previewIndex, 0, _items.Count - 1)] : null;
    }

    private void UpdateFilenameExample()
    {
        AssemblySheetMetalItem? sample = GetSelectedItem();
        if (sample is null)
        {
            _lblFilenameExample.Text = "";
            return;
        }

        string fileName = FlatPatternDxfExporter.BuildOutputFileName(
            sample.PartName,
            sample.ThicknessMm,
            _chkIncludeThickness.Checked,
            sample.Quantity,
            _chkAppendQty.Checked,
            SelectedThicknessPosition);

        var parts = new List<string>();
        if (_chkSortByMaterial.Checked && !string.IsNullOrWhiteSpace(sample.Material))
        {
            parts.Add(FlatPatternDxfExporter.SanitizeFileName(sample.Material));
        }
        if (_chkSortByThickness.Checked && sample.ThicknessMm > 0)
        {
            parts.Add(FlatPatternDxfExporter.BuildThicknessDxfFolderName(sample.ThicknessMm));
        }
        parts.Add(fileName);

        _lblFilenameExample.Text = $"Example output: {string.Join("\\", parts)}";
    }

    private ExportSettings CaptureCurrentSettings()
    {
        ExportSettings s = _settings.Clone();
        s.SortIntoMaterialSubfolders = _chkSortByMaterial.Checked;
        s.SortIntoThicknessSubfolders = _chkSortByThickness.Checked;
        s.AppendThicknessToFilename = _chkIncludeThickness.Checked;
        s.ThicknessPosition = SelectedThicknessPosition;
        s.AppendQuantityToFilename = _chkAppendQty.Checked;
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

    private void SetAllChecked(bool check)
    {
        foreach (ListViewItem lvi in _listParts.Items)
        {
            lvi.Checked = check;
        }
    }

    private void UpdateNotchControlsState()
    {
        bool enabled = _chkEnableNotches.Checked;
        bool manualSize = enabled && !_chkAutoNotchSize.Checked;
        NotchShape shape = (NotchShape)Math.Max(0, _cmbShape.SelectedIndex);
        _chkAutoNotchSize.Enabled = enabled;
        _cmbShape.Enabled = enabled;
        _numWidth.Enabled = manualSize;
        _numDepth.Enabled = manualSize && shape != NotchShape.Circle;
    }

    private void OnBrowseFolder(object? sender, EventArgs e)
    {
        using var fbd = new FolderBrowserDialog
        {
            Description = "Select output folder for Sheet Metal DXF files",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(_txtOutputFolder.Text) ? _txtOutputFolder.Text : ""
        };

        if (fbd.ShowDialog(this) == DialogResult.OK)
        {
            _txtOutputFolder.Text = fbd.SelectedPath;
        }
    }

    private void OnExportClick(object? sender, EventArgs e)
    {
        string outFolder = _txtOutputFolder.Text.Trim();
        if (string.IsNullOrWhiteSpace(outFolder))
        {
            MessageBox.Show(this, "Please select an output folder.", "Batch Export",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var selected = new List<AssemblySheetMetalItem>();
        foreach (ListViewItem lvi in _listParts.Items)
        {
            if (lvi.Checked && lvi.Tag is AssemblySheetMetalItem item)
            {
                selected.Add(item);
            }
        }

        if (selected.Count == 0)
        {
            MessageBox.Show(this, "Please select at least one Sheet Metal part to export.", "Batch Export",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ExportSettings activeSettings = CaptureCurrentSettings();
        activeSettings.Save();

        _btnExport.Enabled = false;
        _btnClose.Enabled = false;
        _btnPrevPart.Enabled = false;
        _btnNextPart.Enabled = false;
        _progressBar.Maximum = selected.Count;
        _progressBar.Value = 0;

        try
        {
            Cursor = Cursors.WaitCursor;

            BatchExportSummary summary = AssemblyBatchExporter.ExportBatch(
                selected,
                outFolder,
                activeSettings,
                (current, total, statusText) =>
                {
                    _progressBar.Value = Math.Clamp(current, 0, total);
                    _lblStatus.Text = $"{statusText} ({current}/{total})";
                    System.Windows.Forms.Application.DoEvents();
                },
                _flippedPartKeys);

            _progressBar.Value = selected.Count;
            _lblStatus.Text = $"Completed: {summary.SucceededCount} succeeded, {summary.FailedCount} failed.";

            int warningParts = summary.Results.Count(r => r.Success && r.ProcessResult is not null && !string.IsNullOrEmpty(r.ProcessResult.BuildWarningsSummary()));
            double totalCutM = summary.Results.Where(r => r.Success && r.ProcessResult is not null)
                .Sum(r => r.ProcessResult!.TotalCutLengthMm * r.Item.Quantity) / 1000.0;
            int totalPierces = summary.Results.Where(r => r.Success && r.ProcessResult is not null)
                .Sum(r => r.ProcessResult!.PierceCount * r.Item.Quantity);

            string message = string.Format(
                CultureInfo.InvariantCulture,
                "Batch DXF Export Completed!\n\n" +
                "Exported: {0} / {1} parts  (Failed: {2})\n" +
                "Total Pierces (x Qty): {3}   |   Total Cut Length (x Qty): {4:0.##} m\n" +
                "Total Notches Cut: {5}   |   Total Gaps Closed: {6}\n" +
                "Parts with Fabrication Warnings: {7}\n" +
                "Summary CSV: {8}",
                summary.SucceededCount,
                summary.Results.Count,
                summary.FailedCount,
                totalPierces,
                totalCutM,
                summary.TotalNotchesCut,
                summary.TotalGapsClosed,
                warningParts,
                summary.CsvSummaryPath);

            MessageBox.Show(
                this,
                message,
                "Batch Export Complete",
                MessageBoxButtons.OK,
                (summary.FailedCount > 0 || warningParts > 0) ? MessageBoxIcon.Warning : MessageBoxIcon.Information);

            if (activeSettings.OpenFolderAfterExport && Directory.Exists(outFolder))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{outFolder}\"")
                {
                    UseShellExecute = true
                });
            }

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            AddinLogger.Error("Unexpected error during batch export.", ex);
            MessageBox.Show(this, $"Batch export encountered an error:\n\n{ex.Message}",
                "Batch Export Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
            _btnExport.Enabled = true;
            _btnClose.Enabled = true;
            _btnPrevPart.Enabled = _items.Count > 1;
            _btnNextPart.Enabled = _items.Count > 1;
        }
    }
}
