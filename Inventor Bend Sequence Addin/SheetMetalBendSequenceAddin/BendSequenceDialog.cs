using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace SheetMetalBendSequenceAddin;

public enum BendDialogAction
{
    Cancel = 0,
    ApplyBendOrderOnly = 1,
    GenerateDrawingAndApply = 2
}

/// <summary>
/// Single-part Sheet Metal Bend Sequence Predictor &amp; Barlow Manufacturing Drawing Dialog.
/// Modeled directly on SheetMetalDxfAddin's ExportDxfDialog with Barlow typography and live 2D/3D preview.
/// </summary>
public sealed class BendSequenceDialog : Form
{
    private readonly PartBendAnalysis _part;
    private readonly string _defaultDirectory;
    private readonly List<string> _availableTemplates;
    private BendSequenceSettings _settings;
    private BendSequencePlan _plan;
    private bool _suppressEvents;

    // Controls - Sequence Grid & Actions
    private readonly DataGridView _grid;
    private readonly Label _lblSummaryStats;
    private readonly Label _lblWarnings;
    private readonly CheckBox _chkGroupCollinear;
    private readonly CheckBox _chkMinFlips;
    private readonly CheckBox _chkOuterFirst;
    private readonly TextBox _txtShopVDies;
    private readonly ComboBox _cmbBasePlate;

    // Controls - Drawing & Barlow Settings
    private readonly ComboBox _cmbTemplate;
    private readonly ComboBox _cmbSheetSize;
    private readonly ComboBox _cmbProjection;
    private readonly ComboBox _cmbTolerance;
    private readonly TextBox _txtFinish;
    private readonly TextBox _txtMadeBy;
    private readonly NumericUpDown _numQty;
    private readonly CheckBox _chkOrtho;
    private readonly CheckBox _chkIso;
    private readonly CheckBox _chkFlat;
    private readonly CheckBox _chkBendNotes;
    private readonly CheckBox _chkBendTable;
    private readonly CheckBox _chkOverallDims;
    private readonly CheckBox _chkBendDims;
    private readonly CheckBox _chkCentermarks;
    private readonly CheckBox _chkHoleCallouts;
    private readonly CheckBox _chkModeNormal;
    private readonly CheckBox _chkModeFlatIsoTable;
    private readonly CheckBox _chkModeTolOnly;
    private readonly CheckBox _chkModeDatumAndTol;
    private readonly CheckBox _chkDatumView;
    private readonly CheckBox _chkCustomTitleBlock;
    private readonly CheckBox _chkMfgNotes;
    private readonly CheckBox _chkSheet2;
    private readonly CheckBox _chkEnforceBarlow;
    private readonly CheckBox _chkWriteToPart;
    private readonly CheckBox _chkAutoSave;
    private readonly CheckBox _chkExportPdf;
    private readonly CheckBox _chkExportHtml;
    private readonly CheckBox _chkIncludeThicknessName;
    private readonly ComboBox _cmbThicknessPosition;
    private readonly TextBox _txtOutputPath;
    private readonly Button _btnBrowseOut;

    // Right Interactive Preview
    private readonly BendPreviewControl _preview;

    public BendDialogAction ChosenAction { get; private set; } = BendDialogAction.Cancel;
    public BendSequencePlan FinalPlan => _plan;
    public BendSequenceSettings UpdatedSettings => _settings;
    public string OutputDrawingPath => _txtOutputPath.Text.Trim();

    public BendSequenceDialog(
        PartBendAnalysis part,
        BendSequencePlan initialPlan,
        string defaultDirectory,
        List<string> availableTemplates,
        BendSequenceSettings settings)
    {
        _part = part;
        _plan = initialPlan;
        _defaultDirectory = defaultDirectory;
        _availableTemplates = availableTemplates;
        _settings = settings.Clone();

        Text = "Sheet Metal Bend Sequence & Manufacturing Drawing (Barlow)";
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(1240, 740);
        MinimumSize = new Size(1020, 620);
        Font = new Font("Barlow", 9.2f);

        // --- Pinned Bottom Action Footer (ALWAYS visible regardless of screen height / DPI!) ---
        var footerPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 54,
            BackColor = Color.FromArgb(242, 245, 250),
            Padding = new Padding(12, 9, 12, 9)
        };
        footerPanel.Paint += (_, pe) =>
        {
            using var p = new Pen(Color.FromArgb(204, 214, 228), 1f);
            pe.Graphics.DrawLine(p, 0, 0, footerPanel.Width, 0);
        };

        var btnApplyOnly = new Button
        {
            Text = "Apply Bend Order Only",
            Location = new Point(12, 9),
            Size = new Size(176, 36),
            Font = new Font("Barlow", 9.2f, FontStyle.Bold),
            BackColor = Color.White
        };
        btnApplyOnly.Click += (_, _) => CommitAndClose(BendDialogAction.ApplyBendOrderOnly);

        var btnGenerate = new Button
        {
            Text = "Proceed to Drawing File  →",
            Location = new Point(198, 9),
            Size = new Size(302, 36),
            BackColor = Color.FromArgb(24, 114, 202),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Barlow", 10.2f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btnGenerate.FlatAppearance.BorderSize = 0;
        btnGenerate.Click += (_, _) => CommitAndClose(BendDialogAction.GenerateDrawingAndApply);

        var btnCancel = new Button
        {
            Text = "Cancel",
            Location = new Point(510, 9),
            Size = new Size(110, 36),
            BackColor = Color.White,
            DialogResult = DialogResult.Cancel
        };

        var lblFooterHint = new Label
        {
            Text = "Drawing opens UNSAVED in Inventor so you can inspect views, GD&&T & Yatri Title Block before saving.",
            Location = new Point(638, 17),
            Size = new Size(590, 22),
            ForeColor = Color.FromArgb(65, 82, 106),
            Font = new Font("Barlow", 8.8f),
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top,
            AutoEllipsis = true
        };

        footerPanel.Controls.AddRange(new Control[] { btnApplyOnly, btnGenerate, btnCancel, lblFooterHint });
        AcceptButton = btnGenerate;
        CancelButton = btnCancel;

        // --- Left Panel (scrollable settings, docked left above pinned footer) ---
        var leftPanel = new Panel
        {
            Dock = DockStyle.Left,
            Width = 640,
            AutoScroll = true,
            Padding = new Padding(0, 0, 0, 10)
        };

        // 1. Part Info Header
        var grpInfo = new GroupBox
        {
            Text = "Active Sheet Metal Part",
            Location = new Point(12, 8),
            Size = new Size(608, 66)
        };

        var lblPart = new Label
        {
            Text = $"{_part.PartName}  ({_part.MaterialName})",
            Location = new Point(12, 20),
            Size = new Size(400, 20),
            Font = new Font("Barlow", 10f, FontStyle.Bold),
            AutoEllipsis = true
        };

        var lblThick = new Label
        {
            Text = string.Format(CultureInfo.InvariantCulture, "Thickness: {0:0.###} mm  |  K = {1:0.###}", _part.ThicknessMm, _part.KFactor),
            Location = new Point(415, 20),
            Size = new Size(182, 20),
            TextAlign = ContentAlignment.MiddleRight
        };

        _lblSummaryStats = new Label
        {
            Location = new Point(12, 42),
            Size = new Size(585, 18),
            ForeColor = Color.FromArgb(30, 88, 152),
            Font = new Font("Barlow", 8.8f, FontStyle.Bold)
        };

        grpInfo.Controls.AddRange(new Control[] { lblPart, lblThick, _lblSummaryStats });
        leftPanel.Controls.Add(grpInfo);

        // 2. Predicted Bend Sequence Group
        var grpSeq = new GroupBox
        {
            Text = "Predicted Press-Brake Bend Sequence (Click row or 2D bend line to inspect / reorder)",
            Location = new Point(12, 78),
            Size = new Size(608, 306)
        };

        // Predictor tuning row 1
        _chkOuterFirst = new CheckBox
        {
            Text = "Outside-In",
            Location = new Point(10, 20),
            Size = new Size(84, 22),
            Checked = _settings.PrioritizeOuterFlangesFirst
        };
        _chkMinFlips = new CheckBox
        {
            Text = "Min Flips",
            Location = new Point(96, 20),
            Size = new Size(74, 22),
            Checked = _settings.MinimizePartFlips
        };
        _chkGroupCollinear = new CheckBox
        {
            Text = "Collinear",
            Location = new Point(172, 20),
            Size = new Size(76, 22),
            Checked = _settings.GroupCollinearBends
        };

        var lblVDie = new Label
        {
            Text = "V-Dies:",
            Location = new Point(254, 22),
            AutoSize = true
        };
        _txtShopVDies = new TextBox
        {
            Location = new Point(304, 19),
            Size = new Size(64, 23),
            Text = _settings.AvailableVDiesMm
        };

        var lblBase = new Label
        {
            Text = "Base:",
            Location = new Point(378, 22),
            AutoSize = true
        };
        _cmbBasePlate = new ComboBox
        {
            Location = new Point(418, 19),
            Size = new Size(178, 23),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _cmbBasePlate.Items.Add("Auto (Largest Plate)");
        foreach (PlateNode pl in _part.Plates.OrderByDescending(x => x.AreaMm2))
        {
            _cmbBasePlate.Items.Add($"Plate #{pl.Id} ({pl.AreaMm2:0} mm²)");
        }
        _cmbBasePlate.SelectedIndex = 0;

        _chkOuterFirst.CheckedChanged += (_, _) => { if (!_suppressEvents) RunAutoPrediction(); };
        _chkMinFlips.CheckedChanged += (_, _) => { if (!_suppressEvents) RunAutoPrediction(); };
        _chkGroupCollinear.CheckedChanged += (_, _) => { if (!_suppressEvents) RunAutoPrediction(); };
        _txtShopVDies.Leave += (_, _) => { if (!_suppressEvents) RunAutoPrediction(); };
        _cmbBasePlate.SelectedIndexChanged += (_, _) => { if (!_suppressEvents) RunAutoPrediction(); };

        // Bend Sequence DataGridView
        _grid = new DataGridView
        {
            Location = new Point(12, 48),
            Size = new Size(584, 188),
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            ReadOnly = true,
            MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            RowHeadersVisible = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Barlow", 8.8f),
            ColumnHeadersHeight = 26
        };
        _grid.ColumnHeadersDefaultCellStyle.Font = new Font("Barlow", 8.5f, FontStyle.Bold);
        _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(236, 242, 250);
        _grid.EnableHeadersVisualStyles = false;

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Step", HeaderText = "Step", Width = 40 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", HeaderText = "ID", Width = 38 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Dir", HeaderText = "Dir", Width = 44 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Angle", HeaderText = "Angle", Width = 48 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rad", HeaderText = "Rad", Width = 44 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Len", HeaderText = "Len", Width = 48 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Flange", HeaderText = "Flange", Width = 52 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "VDie", HeaderText = "V-Die", Width = 46 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Tons", HeaderText = "Tons", Width = 44 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Note", HeaderText = "Operator Note", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });

        _grid.SelectionChanged += OnGridSelectionChanged;

        // Manual override & Quick Export toolbar
        var btnMoveUp = new Button { Text = "Move Up", Location = new Point(12, 242), Size = new Size(76, 26) };
        var btnMoveDown = new Button { Text = "Move Down", Location = new Point(92, 242), Size = new Size(84, 26) };
        var btnMergePrev = new Button { Text = "Same Step", Location = new Point(180, 242), Size = new Size(80, 26) };
        var btnSplitStep = new Button { Text = "Split", Location = new Point(264, 242), Size = new Size(52, 26) };
        var btnAutoPredict = new Button { Text = "Re-Predict", Location = new Point(320, 242), Size = new Size(80, 26), Font = new Font("Barlow", 8.5f, FontStyle.Bold) };
        var btnExportHtml = new Button { Text = "HTML Setup Sheet", Location = new Point(406, 242), Size = new Size(122, 26) };
        var btnExportCsv = new Button { Text = "CSV", Location = new Point(532, 242), Size = new Size(64, 26) };

        btnMoveUp.Click += (_, _) => MoveSelectedBend(-1);
        btnMoveDown.Click += (_, _) => MoveSelectedBend(+1);
        btnMergePrev.Click += (_, _) => MergeSelectedWithPreviousStep();
        btnSplitStep.Click += (_, _) => SplitSelectedStep();
        btnAutoPredict.Click += (_, _) => RunAutoPrediction();
        btnExportHtml.Click += OnQuickExportHtml;
        btnExportCsv.Click += OnQuickExportCsv;

        _lblWarnings = new Label
        {
            Location = new Point(12, 274),
            Size = new Size(584, 24),
            ForeColor = Color.FromArgb(180, 82, 12),
            Font = new Font("Barlow", 8.5f, FontStyle.Bold),
            AutoEllipsis = true
        };

        grpSeq.Controls.AddRange(new Control[]
        {
            _chkOuterFirst, _chkMinFlips, _chkGroupCollinear, lblVDie, _txtShopVDies, lblBase, _cmbBasePlate,
            _grid, btnMoveUp, btnMoveDown, btnMergePrev, btnSplitStep, btnAutoPredict, btnExportHtml, btnExportCsv, _lblWarnings
        });
        leftPanel.Controls.Add(grpSeq);

        // 3. Manufacturing Drawing & Barlow Font Group
        var grpDraw = new GroupBox
        {
            Text = "Manufacturing Drawing Generation (Scale 1:1 First • Period '.' Decimals • All Barlow)",
            Location = new Point(12, 388),
            Size = new Size(608, 436)
        };

        // Template row
        var lblTpl = new Label { Text = "Template:", Location = new Point(12, 24), Size = new Size(64, 20) };
        _cmbTemplate = new ComboBox
        {
            Location = new Point(80, 21),
            Size = new Size(428, 24),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        PopulateTemplatesDropdown();

        var btnBrowseTpl = new Button { Text = "Browse...", Location = new Point(514, 20), Size = new Size(82, 25) };
        btnBrowseTpl.Click += OnBrowseTemplate;

        // Sheet size & Projection row
        var lblSheet = new Label { Text = "Sheet Size:", Location = new Point(12, 54), Size = new Size(70, 20) };
        _cmbSheetSize = new ComboBox
        {
            Location = new Point(84, 51),
            Size = new Size(150, 24),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _cmbSheetSize.Items.AddRange(new object[] { "Auto (by part size)", "A4 (297×210 mm)", "A3 (420×297 mm)", "A2 (594×420 mm)", "A1 (841×594 mm)" });
        _cmbSheetSize.SelectedIndex = (int)_settings.SheetSize;

        var lblProj = new Label { Text = "Projection:", Location = new Point(252, 54), Size = new Size(68, 20) };
        _cmbProjection = new ComboBox
        {
            Location = new Point(324, 51),
            Size = new Size(272, 24),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _cmbProjection.Items.AddRange(new object[] { "Template Default", "First Angle (ISO)", "Third Angle (ANSI)" });
        _cmbProjection.SelectedIndex = (int)_settings.ProjectionMode;

        // Tolerance & Finish row
        var lblTol = new Label { Text = "Tolerance:", Location = new Point(12, 84), Size = new Size(70, 20) };
        _cmbTolerance = new ComboBox
        {
            Location = new Point(84, 81),
            Size = new Size(150, 24),
            DropDownStyle = ComboBoxStyle.DropDown
        };
        _cmbTolerance.Items.AddRange(new object[] { "+/-0.5mm, +/-0.5 degrees", "ISO 2768-m", "ISO 2768-f", "ISO 2768-c" });
        _cmbTolerance.Text = _settings.GeneralToleranceStandard;

        var lblFin = new Label { Text = "Finish:", Location = new Point(252, 84), Size = new Size(46, 20) };
        _txtFinish = new TextBox
        {
            Location = new Point(302, 81),
            Size = new Size(294, 24),
            Text = _settings.SurfaceFinish
        };

        // Made By (Ajay Oli) & Quantity row
        var lblMade = new Label { Text = "Made By:", Location = new Point(12, 114), Size = new Size(66, 20) };
        _txtMadeBy = new TextBox
        {
            Location = new Point(84, 111),
            Size = new Size(180, 24),
            Text = string.IsNullOrWhiteSpace(_settings.MadeBy) ? "Ajay Oli" : _settings.MadeBy
        };

        var lblQty = new Label { Text = "Quantity:", Location = new Point(276, 114), Size = new Size(60, 20) };
        _numQty = new NumericUpDown
        {
            Location = new Point(340, 111),
            Size = new Size(68, 24),
            Minimum = 1,
            Maximum = 99999,
            Value = Math.Max(1, _settings.PartQuantity)
        };

        _chkCustomTitleBlock = new CheckBox
        {
            Text = "Yatri Barlow Title Block",
            Location = new Point(416, 113),
            Size = new Size(182, 22),
            Checked = _settings.UseCustomBarlowTitleBlock,
            Font = new Font("Barlow", 8.8f, FontStyle.Bold)
        };

        // View & Annotation Checkboxes (3 clean columns)
        _chkOrtho = new CheckBox { Text = "Ortho Views (F/T/R)", Location = new Point(14, 142), Size = new Size(175, 22), Checked = _settings.IncludeOrthographicViews };
        _chkIso = new CheckBox { Text = "Shaded Isometric View", Location = new Point(204, 142), Size = new Size(185, 22), Checked = _settings.IncludeIsometricView };
        _chkFlat = new CheckBox { Text = "Flat Pattern View", Location = new Point(400, 142), Size = new Size(192, 22), Checked = _settings.IncludeFlatPatternView };

        _chkBendNotes = new CheckBox { Text = "Bend IDs on Flat Pattern", Location = new Point(14, 166), Size = new Size(184, 22), Checked = _settings.IncludeBendNotes };
        _chkBendTable = new CheckBox { Text = "Bend Sequence Table", Location = new Point(204, 166), Size = new Size(185, 22), Checked = _settings.IncludeBendSequenceTable };
        _chkMfgNotes = new CheckBox { Text = "Manufacturing Notes", Location = new Point(400, 166), Size = new Size(192, 22), Checked = _settings.IncludeManufacturingNotes };

        _chkOverallDims = new CheckBox { Text = "Overall Dimensions", Location = new Point(14, 190), Size = new Size(175, 22), Checked = _settings.IncludeOverallDimensions };
        _chkBendDims = new CheckBox { Text = "Bend Line Dimensions", Location = new Point(204, 190), Size = new Size(185, 22), Checked = _settings.IncludeBendLineDimensions };
        _chkCentermarks = new CheckBox { Text = "Hole Centermarks", Location = new Point(400, 190), Size = new Size(192, 22), Checked = _settings.IncludeCentermarks };

        _chkHoleCallouts = new CheckBox { Text = "Grouped Hole Callouts", Location = new Point(14, 214), Size = new Size(165, 22), Checked = _settings.IncludeGroupedHoleCallouts };
        _chkDatumView = new CheckBox { Text = "Datum-Only View [A|B|C]", Location = new Point(204, 214), Size = new Size(185, 22), Checked = _settings.IncludeDatumReferenceView, Enabled = _settings.ToleranceMode == DrawingToleranceMode.GdtDatumsAndTolerances };
        _chkSheet2 = new CheckBox { Text = "Add Sheet 2 Bend Guide", Location = new Point(400, 214), Size = new Size(192, 22), Checked = _settings.IncludeStepByStepSheet2 };

        // Drawing Type Selector (4 clean check/uncheck options in a neat 2x2 grid!)
        _chkModeNormal = new CheckBox
        {
            Text = "Normal Mfg Drawing",
            Location = new Point(14, 238),
            Size = new Size(210, 22),
            Checked = _settings.ToleranceMode == DrawingToleranceMode.NormalManufacturing,
            Font = new Font("Barlow", 8.8f, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 68, 118)
        };
        _chkModeFlatIsoTable = new CheckBox
        {
            Text = "Flat + Dims + Bend Table + Iso Only",
            Location = new Point(236, 238),
            Size = new Size(356, 22),
            Checked = _settings.ToleranceMode == DrawingToleranceMode.FlatPatternIsoAndBendTable,
            Font = new Font("Barlow", 8.8f, FontStyle.Bold),
            ForeColor = Color.FromArgb(18, 108, 146)
        };
        _chkModeTolOnly = new CheckBox
        {
            Text = "Mfg + Tolerances Only",
            Location = new Point(14, 262),
            Size = new Size(210, 22),
            Checked = _settings.ToleranceMode == DrawingToleranceMode.ManufacturingWithTolerancesOnly,
            Font = new Font("Barlow", 8.8f, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 68, 118)
        };
        _chkModeDatumAndTol = new CheckBox
        {
            Text = "Datums + Tolerances (GD&&T [ASME Y14.5 / ISO GPS])",
            Location = new Point(236, 262),
            Size = new Size(356, 22),
            Checked = _settings.ToleranceMode == DrawingToleranceMode.GdtDatumsAndTolerances,
            Font = new Font("Barlow", 8.8f, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 68, 118)
        };

        _chkModeNormal.CheckedChanged += (_, _) => OnToleranceModeCheckboxChanged(_chkModeNormal);
        _chkModeFlatIsoTable.CheckedChanged += (_, _) => OnToleranceModeCheckboxChanged(_chkModeFlatIsoTable);
        _chkModeTolOnly.CheckedChanged += (_, _) => OnToleranceModeCheckboxChanged(_chkModeTolOnly);
        _chkModeDatumAndTol.CheckedChanged += (_, _) => OnToleranceModeCheckboxChanged(_chkModeDatumAndTol);

        // Highlighted Barlow Enforcement Banner
        bool barlowOk = BarlowFontEnforcer.IsFontInstalled(_settings.FontFamilyName);
        _chkEnforceBarlow = new CheckBox
        {
            Text = barlowOk
                ? "Enforce ALL Drawing Fonts in Barlow (Styles, Dims, GD&&T, Tables && Title Block) [Barlow OK]"
                : "Enforce ALL Drawing Fonts in Barlow (Warning: Barlow TTF not detected on this PC)",
            Location = new Point(14, 290),
            Size = new Size(582, 24),
            Checked = _settings.EnforceBarlowFontEverywhere,
            Font = new Font("Barlow", 8.6f, FontStyle.Bold),
            ForeColor = barlowOk ? Color.FromArgb(18, 110, 68) : Color.FromArgb(180, 75, 16)
        };

        // Workflow options (Review before saving by default!)
        _chkWriteToPart = new CheckBox { Text = "Write Sequence to .ipt", Location = new Point(14, 318), Size = new Size(156, 22), Checked = _settings.WriteBendOrderToPart };
        _chkAutoSave = new CheckBox { Text = "Auto-save now", Location = new Point(176, 318), Size = new Size(116, 22), Checked = _settings.SaveDrawingAutomatically };
        _chkExportPdf = new CheckBox { Text = "PDF", Location = new Point(300, 318), Size = new Size(56, 22), Checked = _settings.ExportPdfAlongsideDrawing, Enabled = _settings.SaveDrawingAutomatically };
        _chkExportHtml = new CheckBox { Text = "HTML", Location = new Point(362, 318), Size = new Size(68, 22), Checked = _settings.ExportHtmlSetupSheet, Enabled = _settings.SaveDrawingAutomatically };

        // Thickness Prefix / Suffix in Drawing Name (identical to SheetMetalDxfAddin!)
        _chkIncludeThicknessName = new CheckBox
        {
            Text = "Include thickness in name:",
            Location = new Point(14, 346),
            Size = new Size(176, 22),
            Checked = _settings.AppendThicknessToFilename
        };

        string preEx = ManufacturingDrawingGenerator.BuildDrawingFileName(_part.PartName, _part.ThicknessMm, true, ThicknessNamePosition.Prefix);
        string sufEx = ManufacturingDrawingGenerator.BuildDrawingFileName(_part.PartName, _part.ThicknessMm, true, ThicknessNamePosition.Suffix);
        _cmbThicknessPosition = new ComboBox
        {
            Location = new Point(194, 344),
            Size = new Size(402, 24),
            DropDownStyle = ComboBoxStyle.DropDownList,
            Enabled = _settings.AppendThicknessToFilename
        };
        _cmbThicknessPosition.Items.Add($"In front of name ({preEx})");
        _cmbThicknessPosition.Items.Add($"At end of name ({sufEx})");
        _cmbThicknessPosition.SelectedIndex = _settings.ThicknessPosition == ThicknessNamePosition.Suffix ? 1 : 0;

        // Suggested Drawing Name / Output Path
        var lblOut = new Label { Text = "Suggested Drawing Name / Save Path:", Location = new Point(12, 376), Size = new Size(260, 20) };
        _txtOutputPath = new TextBox
        {
            Location = new Point(12, 398),
            Size = new Size(494, 24)
        };
        _btnBrowseOut = new Button { Text = "Browse...", Location = new Point(514, 397), Size = new Size(82, 26) };
        _btnBrowseOut.Click += OnBrowseOutputIdw;

        _chkIncludeThicknessName.CheckedChanged += (_, _) =>
        {
            _cmbThicknessPosition.Enabled = _chkIncludeThicknessName.Checked;
            RefreshSuggestedDrawingPath();
        };
        _cmbThicknessPosition.SelectedIndexChanged += (_, _) => RefreshSuggestedDrawingPath();
        _chkAutoSave.CheckedChanged += (_, _) =>
        {
            _chkExportPdf.Enabled = _chkAutoSave.Checked;
            _chkExportHtml.Enabled = _chkAutoSave.Checked;
        };

        grpDraw.Controls.AddRange(new Control[]
        {
            lblTpl, _cmbTemplate, btnBrowseTpl,
            lblSheet, _cmbSheetSize, lblProj, _cmbProjection,
            lblTol, _cmbTolerance, lblFin, _txtFinish,
            lblMade, _txtMadeBy, lblQty, _numQty, _chkCustomTitleBlock,
            _chkOrtho, _chkIso, _chkFlat,
            _chkBendNotes, _chkBendTable, _chkMfgNotes,
            _chkOverallDims, _chkBendDims, _chkCentermarks,
            _chkHoleCallouts, _chkDatumView, _chkSheet2,
            _chkModeNormal, _chkModeFlatIsoTable, _chkModeTolOnly, _chkModeDatumAndTol,
            _chkEnforceBarlow,
            _chkWriteToPart, _chkAutoSave, _chkExportPdf, _chkExportHtml,
            _chkIncludeThicknessName, _cmbThicknessPosition,
            lblOut, _txtOutputPath, _btnBrowseOut
        });
        leftPanel.Controls.Add(grpDraw);
        RefreshSuggestedDrawingPath();

        // --- Right Interactive 2D/3D Preview Panel ---
        var rightPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(6, 10, 12, 8)
        };

        _preview = new BendPreviewControl { Dock = DockStyle.Fill };
        _preview.StageChanged += SelectStepInGrid;
        _preview.BendClicked += SelectStepInGrid;
        rightPanel.Controls.Add(_preview);

        // Docking order matters in WinForms: Fill first, then Left, then Bottom so footer spans full width cleanly!
        Controls.Add(rightPanel);
        Controls.Add(leftPanel);
        Controls.Add(footerPanel);

        RefreshGridAndPreview(preserveStage: false);
    }

    private void PopulateTemplatesDropdown()
    {
        _cmbTemplate.Items.Clear();
        _cmbTemplate.Items.Add("(Auto-Detect Metric Template)");
        foreach (string tpl in _availableTemplates)
        {
            _cmbTemplate.Items.Add(tpl);
        }

        if (!string.IsNullOrWhiteSpace(_settings.DrawingTemplatePath))
        {
            int idx = _availableTemplates.FindIndex(p => string.Equals(p, _settings.DrawingTemplatePath, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _cmbTemplate.SelectedIndex = idx + 1;
                return;
            }
            if (System.IO.File.Exists(_settings.DrawingTemplatePath))
            {
                _cmbTemplate.Items.Add(_settings.DrawingTemplatePath);
                _cmbTemplate.SelectedIndex = _cmbTemplate.Items.Count - 1;
                return;
            }
        }

        _cmbTemplate.SelectedIndex = _availableTemplates.Count > 0 ? 1 : 0;
    }

    private void SelectStepInGrid(int stepNumber)
    {
        if (stepNumber <= 0) return;
        _suppressEvents = true;
        try
        {
            for (int r = 0; r < _plan.Steps.Count && r < _grid.Rows.Count; r++)
            {
                if (_plan.Steps[r].StepNumber == stepNumber)
                {
                    _grid.ClearSelection();
                    _grid.Rows[r].Selected = true;
                    _grid.FirstDisplayedScrollingRowIndex = r;
                    break;
                }
            }
        }
        finally { _suppressEvents = false; }
    }

    private void RunAutoPrediction()
    {
        SyncSettingsFromControls();
        int? baseOverride = null;
        if (_cmbBasePlate.SelectedIndex > 0)
        {
            var sortedPlates = _part.Plates.OrderByDescending(x => x.AreaMm2).ToList();
            int pIdx = _cmbBasePlate.SelectedIndex - 1;
            if (pIdx >= 0 && pIdx < sortedPlates.Count)
            {
                baseOverride = sortedPlates[pIdx].Id;
            }
        }
        _plan = BendSequencePredictor.Predict(_part, _settings, baseOverride);
        RefreshGridAndPreview(preserveStage: false);
    }

    private void OnQuickExportHtml(object? sender, EventArgs e)
    {
        SyncSettingsFromControls();
        using var sfd = new SaveFileDialog
        {
            Title = "Export Barlow Press-Brake Setup Sheet (.html)",
            Filter = "HTML Setup Sheet (*.html)|*.html",
            InitialDirectory = _defaultDirectory,
            FileName = $"{_part.PartName}_BendSetupSheet.html"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            string saved = BendSetupSheetExporter.ExportHtmlSetupSheet(_plan, _settings, sfd.FileName);
            Process.Start(new ProcessStartInfo(saved) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not export HTML Setup Sheet:\n{ex.Message}", "Export Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnQuickExportCsv(object? sender, EventArgs e)
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Export Bend Sequence CSV",
            Filter = "CSV File (*.csv)|*.csv",
            InitialDirectory = _defaultDirectory,
            FileName = $"{_part.PartName}_BendSequence.csv"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            string saved = BendSetupSheetExporter.ExportCsvBendTable(_plan, sfd.FileName);
            MessageBox.Show(this, $"Bend sequence CSV saved:\n{saved}", "Export CSV", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not export CSV:\n{ex.Message}", "Export Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RefreshGridAndPreview(bool preserveStage)
    {
        _suppressEvents = true;
        try
        {
            _grid.Rows.Clear();
            foreach (PredictedBendStep s in _plan.Steps)
            {
                int rowIdx = _grid.Rows.Add(
                    s.StepNumber,
                    s.BendId,
                    s.Bend.Direction == BendDirection.Up ? "UP" : "DOWN",
                    string.Format(CultureInfo.InvariantCulture, "{0:0.#}°", s.Bend.AngleDeg),
                    string.Format(CultureInfo.InvariantCulture, "R{0:0.##}", s.Bend.InnerRadiusMm),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.#}", s.Bend.LengthMm),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.#}", s.FlangeLengthMm),
                    string.Format(CultureInfo.InvariantCulture, "V{0:0.#}", s.RecommendedVDieMm),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.#}", s.EstimatedTonnageMetricTons),
                    s.OperatorNote);

                DataGridViewRow row = _grid.Rows[rowIdx];
                if (s.HasShortFlangeWarning || s.HasClearanceRisk)
                {
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 248, 228);
                }
                row.Cells["Dir"].Style.ForeColor = s.Bend.Direction == BendDirection.Up
                    ? Color.FromArgb(18, 96, 188)
                    : Color.FromArgb(196, 48, 48);
                row.Cells["Dir"].Style.Font = new Font("Barlow", 8.8f, FontStyle.Bold);
            }

            _lblSummaryStats.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Flat: {0:0.#} × {1:0.#} mm  |  Bends: {2} ({3} steps)  |  V-Die: V{4:0.#}  |  Max Force: {5:0.#} t  |  Flips: {6}",
                _part.FlatWidthMm,
                _part.FlatHeightMm,
                _plan.Steps.Count,
                _plan.TotalOperationSteps,
                _plan.RecommendedPrimaryVDieMm,
                _plan.MaxStepTonnageMetricTons,
                _plan.EstimatedPartFlips);

            if (_plan.Warnings.Count > 0)
            {
                _lblWarnings.Text = $"⚠ {_plan.Warnings.Count} Advisory: {_plan.Warnings[0].Message}";
                _lblWarnings.ForeColor = _plan.Warnings.Any(w => w.Severity == BendWarningSeverity.Critical)
                    ? Color.FromArgb(192, 32, 32)
                    : Color.FromArgb(180, 92, 12);
            }
            else
            {
                _lblWarnings.Text = "✓ Bend sequence verified — no collision or short-flange warnings.";
                _lblWarnings.ForeColor = Color.FromArgb(22, 124, 72);
            }

            _preview.LoadPlan(_plan, preserveStage);
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void OnGridSelectionChanged(object? sender, EventArgs e)
    {
        if (_suppressEvents || _grid.SelectedRows.Count == 0) return;
        int idx = _grid.SelectedRows[0].Index;
        if (idx >= 0 && idx < _plan.Steps.Count)
        {
            _preview.HighlightStep(_plan.Steps[idx].StepNumber);
        }
    }

    private void MoveSelectedBend(int delta)
    {
        if (_grid.SelectedRows.Count == 0) return;
        int idx = _grid.SelectedRows[0].Index;
        int target = idx + delta;
        if (idx < 0 || target < 0 || target >= _plan.Steps.Count) return;

        // Swap step ordering and re-number sequentially
        (_plan.Steps[idx], _plan.Steps[target]) = (_plan.Steps[target], _plan.Steps[idx]);
        for (int i = 0; i < _plan.Steps.Count; i++)
        {
            _plan.Steps[i].StepNumber = i + 1;
        }

        BendSequencePredictor.RefreshDerivedSequenceData(_plan, settings: _settings);
        RefreshGridAndPreview(preserveStage: true);

        _grid.ClearSelection();
        _grid.Rows[target].Selected = true;
        _preview.HighlightStep(_plan.Steps[target].StepNumber);
    }

    private void MergeSelectedWithPreviousStep()
    {
        if (_grid.SelectedRows.Count == 0) return;
        int idx = _grid.SelectedRows[0].Index;
        if (idx <= 0 || idx >= _plan.Steps.Count) return;

        _plan.Steps[idx].StepNumber = _plan.Steps[idx - 1].StepNumber;
        BendSequencePredictor.RefreshDerivedSequenceData(_plan, settings: _settings);
        RefreshGridAndPreview(preserveStage: true);

        _grid.ClearSelection();
        _grid.Rows[idx].Selected = true;
    }

    private void SplitSelectedStep()
    {
        if (_grid.SelectedRows.Count == 0) return;
        int idx = _grid.SelectedRows[0].Index;
        if (idx < 0 || idx >= _plan.Steps.Count) return;

        for (int i = idx; i < _plan.Steps.Count; i++)
        {
            _plan.Steps[i].StepNumber += 1;
        }
        BendSequencePredictor.RefreshDerivedSequenceData(_plan, settings: _settings);
        RefreshGridAndPreview(preserveStage: true);

        _grid.ClearSelection();
        _grid.Rows[idx].Selected = true;
    }

    private void OnBrowseTemplate(object? sender, EventArgs e)
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Select Inventor Drawing Template (.idw)",
            Filter = "Inventor Drawing Template (*.idw)|*.idw|All Files (*.*)|*.*",
            CheckFileExists = true
        };
        if (ofd.ShowDialog(this) == DialogResult.OK)
        {
            _cmbTemplate.Items.Add(ofd.FileName);
            _cmbTemplate.SelectedIndex = _cmbTemplate.Items.Count - 1;
        }
    }

    private void OnBrowseOutputIdw(object? sender, EventArgs e)
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Save Manufacturing Drawing (.idw)",
            Filter = "Inventor Drawing (*.idw)|*.idw",
            InitialDirectory = _defaultDirectory,
            FileName = System.IO.Path.GetFileName(_txtOutputPath.Text)
        };
        if (sfd.ShowDialog(this) == DialogResult.OK)
        {
            _txtOutputPath.Text = sfd.FileName;
        }
    }

    private void OnToleranceModeCheckboxChanged(CheckBox changed)
    {
        if (_suppressEvents) return;
        _suppressEvents = true;
        try
        {
            if (changed.Checked)
            {
                if (changed != _chkModeNormal) _chkModeNormal.Checked = false;
                if (changed != _chkModeFlatIsoTable) _chkModeFlatIsoTable.Checked = false;
                if (changed != _chkModeTolOnly) _chkModeTolOnly.Checked = false;
                if (changed != _chkModeDatumAndTol) _chkModeDatumAndTol.Checked = false;
            }
            else
            {
                if (!_chkModeNormal.Checked && !_chkModeFlatIsoTable.Checked && !_chkModeTolOnly.Checked && !_chkModeDatumAndTol.Checked)
                {
                    _chkModeNormal.Checked = true;
                }
            }

            bool flatIsoOnly = _chkModeFlatIsoTable.Checked;
            if (flatIsoOnly)
            {
                _chkOrtho.Checked = false;
                _chkIso.Checked = true;
                _chkFlat.Checked = true;
                _chkBendNotes.Checked = true;
                _chkBendTable.Checked = true;
                _chkOverallDims.Checked = true;
                _chkBendDims.Checked = true;
            }
            else if (changed == _chkModeNormal || changed == _chkModeTolOnly || changed == _chkModeDatumAndTol)
            {
                _chkOrtho.Checked = true;
            }

            _chkOrtho.Enabled = !flatIsoOnly;
            _chkDatumView.Enabled = _chkModeDatumAndTol.Checked;
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void RefreshSuggestedDrawingPath()
    {
        ThicknessNamePosition pos = _cmbThicknessPosition.SelectedIndex == 1
            ? ThicknessNamePosition.Suffix
            : ThicknessNamePosition.Prefix;
        string fileName = ManufacturingDrawingGenerator.BuildDrawingFileName(
            _part.PartName,
            _part.ThicknessMm,
            _chkIncludeThicknessName.Checked,
            pos,
            ".idw");
        string dir = _defaultDirectory;
        if (!string.IsNullOrWhiteSpace(_txtOutputPath.Text))
        {
            string? existingDir = System.IO.Path.GetDirectoryName(_txtOutputPath.Text);
            if (!string.IsNullOrEmpty(existingDir) && Directory.Exists(existingDir))
                dir = existingDir;
        }
        _txtOutputPath.Text = System.IO.Path.Combine(dir, fileName);
    }

    private void SyncSettingsFromControls()
    {
        _settings.PrioritizeOuterFlangesFirst = _chkOuterFirst.Checked;
        _settings.MinimizePartFlips = _chkMinFlips.Checked;
        _settings.GroupCollinearBends = _chkGroupCollinear.Checked;
        _settings.AvailableVDiesMm = string.IsNullOrWhiteSpace(_txtShopVDies.Text) ? "12, 20" : _txtShopVDies.Text.Trim();

        string? selTpl = _cmbTemplate.SelectedItem?.ToString();
        _settings.DrawingTemplatePath = (selTpl is not null && System.IO.File.Exists(selTpl)) ? selTpl : "";
        _settings.SheetSize = (PreferredSheetSize)Math.Max(0, _cmbSheetSize.SelectedIndex);
        _settings.ProjectionMode = (ProjectionStandardMode)Math.Max(0, _cmbProjection.SelectedIndex);
        _settings.GeneralToleranceStandard = string.IsNullOrWhiteSpace(_cmbTolerance.Text) ? "ISO 2768-m" : _cmbTolerance.Text.Trim();
        _settings.SurfaceFinish = string.IsNullOrWhiteSpace(_txtFinish.Text) ? "As-Cut / Deburr All Edges" : _txtFinish.Text.Trim();
        _settings.MadeBy = string.IsNullOrWhiteSpace(_txtMadeBy.Text) ? "Ajay Oli" : _txtMadeBy.Text.Trim();
        _settings.PartQuantity = (int)_numQty.Value;
        _settings.UseCustomBarlowTitleBlock = _chkCustomTitleBlock.Checked;

        _settings.IncludeOrthographicViews = _chkOrtho.Checked;
        _settings.IncludeIsometricView = _chkIso.Checked;
        _settings.IncludeFlatPatternView = _chkFlat.Checked;
        _settings.IncludeBendNotes = _chkBendNotes.Checked;
        _settings.IncludeBendSequenceTable = _chkBendTable.Checked;
        _settings.IncludeOverallDimensions = _chkOverallDims.Checked;
        _settings.IncludeBendLineDimensions = _chkBendDims.Checked;
        _settings.IncludeCentermarks = _chkCentermarks.Checked;
        _settings.IncludeGroupedHoleCallouts = _chkHoleCallouts.Checked;
        _settings.ToleranceMode = _chkModeDatumAndTol.Checked
            ? DrawingToleranceMode.GdtDatumsAndTolerances
            : (_chkModeTolOnly.Checked
                ? DrawingToleranceMode.ManufacturingWithTolerancesOnly
                : (_chkModeFlatIsoTable.Checked
                    ? DrawingToleranceMode.FlatPatternIsoAndBendTable
                    : DrawingToleranceMode.NormalManufacturing));
        _settings.IncludeGdtAndDatums = _settings.ToleranceMode == DrawingToleranceMode.GdtDatumsAndTolerances;
        _settings.IncludeDatumReferenceView = _chkDatumView.Checked;
        _settings.IncludeManufacturingNotes = _chkMfgNotes.Checked;
        _settings.IncludeStepByStepSheet2 = _chkSheet2.Checked;

        _settings.EnforceBarlowFontEverywhere = _chkEnforceBarlow.Checked;
        _settings.FontFamilyName = "Barlow";
        _settings.WriteBendOrderToPart = _chkWriteToPart.Checked;
        _settings.AppendThicknessToFilename = _chkIncludeThicknessName.Checked;
        _settings.ThicknessPosition = _cmbThicknessPosition.SelectedIndex == 1
            ? ThicknessNamePosition.Suffix
            : ThicknessNamePosition.Prefix;
        _settings.SaveDrawingAutomatically = _chkAutoSave.Checked;
        _settings.ExportPdfAlongsideDrawing = _chkExportPdf.Checked;
        _settings.ExportHtmlSetupSheet = _chkExportHtml.Checked;
        _settings.KeepDrawingOpenInInventor = true;
    }

    private void CommitAndClose(BendDialogAction action)
    {
        SyncSettingsFromControls();

        if (action == BendDialogAction.GenerateDrawingAndApply && _settings.SaveDrawingAutomatically && string.IsNullOrWhiteSpace(OutputDrawingPath))
        {
            MessageBox.Show(this, "Please specify an output .idw file path.", "Output Drawing Path", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        ChosenAction = action;
        DialogResult = DialogResult.OK;
        Close();
    }
}
