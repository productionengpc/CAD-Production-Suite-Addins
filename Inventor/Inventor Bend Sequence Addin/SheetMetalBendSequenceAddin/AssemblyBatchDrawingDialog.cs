using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace SheetMetalBendSequenceAddin;

/// <summary>
/// Assembly Batch Bend Sequence &amp; GD&amp;T Barlow Manufacturing Drawing Dialog.
/// Groups all Sheet Metal parts of the same thickness into a SINGLE multi-sheet .idw file
/// (one sheet per part, each with its own BOM Qty, Thickness, Scale, Made By Ajay Oli &amp; Confidentiality Notice).
/// </summary>
public sealed class AssemblyBatchDrawingDialog : Form
{
    private readonly Inventor.Application _inventorApp;
    private readonly string _assemblyName;
    private readonly List<AssemblyBendPartItem> _items;
    private readonly BendSequenceSettings _settings;

    private readonly DataGridView _grid;
    private readonly TextBox _txtOutputDir;
    private readonly ComboBox _cmbTemplate;
    private readonly ComboBox _cmbSheetSize;
    private readonly TextBox _txtMadeBy;
    private readonly CheckBox _chkGroupByThickness;
    private readonly CheckBox _chkIncludeThicknessName;
    private readonly ComboBox _cmbThicknessPosition;
    private readonly CheckBox _chkAutoSave;
    private readonly CheckBox _chkModeNormal;
    private readonly CheckBox _chkModeFlatIsoTable;
    private readonly CheckBox _chkModeTolOnly;
    private readonly CheckBox _chkModeDatumAndTol;
    private readonly CheckBox _chkDatumView;
    private readonly CheckBox _chkCustomTitleBlock;
    private readonly CheckBox _chkEnforceBarlow;
    private readonly CheckBox _chkWriteOrder;
    private readonly CheckBox _chkExportPdf;
    private readonly ProgressBar _progress;
    private bool _suppressModeEvents;
    private readonly Label _lblStatus;
    private readonly Button _btnRun;

    public AssemblyBatchDrawingDialog(
        Inventor.Application inventorApp,
        string assemblyName,
        List<AssemblyBendPartItem> items,
        string defaultOutputFolder,
        List<string> availableTemplates,
        BendSequenceSettings settings)
    {
        _inventorApp = inventorApp;
        _assemblyName = assemblyName;
        _items = items;
        _settings = settings.Clone();

        Text = "Batch Bend Sequence & Multi-Sheet Barlow Drawings";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(940, 704);
        MinimumSize = new Size(840, 640);
        Font = new Font("Barlow", 9.5f);

        int distinctThicknesses = AssemblyBendBatchProcessor.GroupItemsByThickness(_items, i => i.ThicknessMm).Count;
        var lblHeader = new Label
        {
            Text = $"Found {_items.Count} unique Sheet Metal part(s) across {distinctThicknesses} thickness group(s):",
            Location = new Point(14, 12),
            Size = new Size(650, 22),
            Font = new Font("Barlow", 10f, FontStyle.Bold)
        };

        var btnSelectAll = new Button { Text = "Select All", Location = new Point(736, 10), Size = new Size(92, 26) };
        var btnSelectNone = new Button { Text = "Select None", Location = new Point(834, 10), Size = new Size(92, 26) };

        _grid = new DataGridView
        {
            Location = new Point(14, 42),
            Size = new Size(912, 290),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            BackgroundColor = Color.White,
            Font = new Font("Barlow", 9f),
            ColumnHeadersHeight = 28
        };
        _grid.ColumnHeadersDefaultCellStyle.Font = new Font("Barlow", 8.8f, FontStyle.Bold);
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Selected", HeaderText = "Run", Width = 44 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PartName", HeaderText = "Sheet Metal Part", Width = 240, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Material", HeaderText = "Material", Width = 140, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Thickness", HeaderText = "Thick (mm)", Width = 80, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Qty", HeaderText = "Qty", Width = 48, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Bends", HeaderText = "Bends", Width = 64, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, ReadOnly = true });

        foreach (AssemblyBendPartItem item in _items)
        {
            _grid.Rows.Add(
                true,
                item.PartName,
                item.Material,
                string.Format(CultureInfo.InvariantCulture, "{0:0.###}", item.ThicknessMm),
                item.Quantity,
                "—",
                $"Group: {AssemblyBendBatchProcessor.FormatThicknessGroupKey(item.ThicknessMm)}");
        }

        btnSelectAll.Click += (_, _) => SetAllRowsChecked(true);
        btnSelectNone.Click += (_, _) => SetAllRowsChecked(false);

        // Settings Panel
        var grpOpts = new GroupBox
        {
            Text = "Batch Multi-Sheet, Thickness Naming, Drawing Mode && Barlow Options",
            Location = new Point(14, 340),
            Size = new Size(912, 274),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };

        var lblOut = new Label { Text = "Output Folder:", Location = new Point(12, 24), Size = new Size(92, 20) };
        _txtOutputDir = new TextBox { Location = new Point(108, 21), Size = new Size(700, 24), Text = defaultOutputFolder };
        var btnBrowseOut = new Button { Text = "Browse...", Location = new Point(814, 20), Size = new Size(84, 26) };
        btnBrowseOut.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { SelectedPath = _txtOutputDir.Text };
            if (fbd.ShowDialog(this) == DialogResult.OK) _txtOutputDir.Text = fbd.SelectedPath;
        };

        var lblTpl = new Label { Text = "Template:", Location = new Point(12, 56), Size = new Size(92, 20) };
        _cmbTemplate = new ComboBox { Location = new Point(108, 53), Size = new Size(340, 24), DropDownStyle = ComboBoxStyle.DropDownList };
        _cmbTemplate.Items.Add("(Auto-Detect Metric Template)");
        foreach (string tpl in availableTemplates) _cmbTemplate.Items.Add(tpl);
        _cmbTemplate.SelectedIndex = availableTemplates.Count > 0 ? 1 : 0;

        var lblSheet = new Label { Text = "Sheet Size:", Location = new Point(460, 56), Size = new Size(72, 20) };
        _cmbSheetSize = new ComboBox { Location = new Point(536, 53), Size = new Size(124, 24), DropDownStyle = ComboBoxStyle.DropDownList };
        _cmbSheetSize.Items.AddRange(new object[] { "Auto", "A4", "A3", "A2", "A1" });
        _cmbSheetSize.SelectedIndex = (int)_settings.SheetSize;

        var lblMade = new Label { Text = "Made By:", Location = new Point(672, 56), Size = new Size(60, 20) };
        _txtMadeBy = new TextBox
        {
            Location = new Point(736, 53),
            Size = new Size(162, 24),
            Text = string.IsNullOrWhiteSpace(_settings.MadeBy) ? "Ajay Oli" : _settings.MadeBy
        };

        // Highlighted Multi-Sheet Thickness Grouping option
        _chkGroupByThickness = new CheckBox
        {
            Text = "Group same sheet thickness into ONE multi-sheet .idw file (one sheet per part, e.g. 2mm_Assembly_BendDrawings.idw)",
            Location = new Point(14, 88),
            Size = new Size(880, 22),
            Checked = _settings.GroupBatchByThicknessMultiSheet,
            Font = new Font("Barlow", 9.2f, FontStyle.Bold),
            ForeColor = Color.FromArgb(20, 90, 165)
        };

        // Thickness Prefix / Suffix in Drawing Name
        _chkIncludeThicknessName = new CheckBox
        {
            Text = "Include thickness in filename:",
            Location = new Point(14, 114),
            Size = new Size(192, 22),
            Checked = _settings.AppendThicknessToFilename
        };
        _cmbThicknessPosition = new ComboBox
        {
            Location = new Point(210, 112),
            Size = new Size(340, 24),
            DropDownStyle = ComboBoxStyle.DropDownList,
            Enabled = _settings.AppendThicknessToFilename
        };
        _cmbThicknessPosition.Items.Add($"In front of name (2mm_{_assemblyName}_BendDrawings.idw)");
        _cmbThicknessPosition.Items.Add($"At end of name ({_assemblyName}_BendDrawings_2mm.idw)");
        _cmbThicknessPosition.SelectedIndex = _settings.ThicknessPosition == ThicknessNamePosition.Suffix ? 1 : 0;
        _chkIncludeThicknessName.CheckedChanged += (_, _) => _cmbThicknessPosition.Enabled = _chkIncludeThicknessName.Checked;

        _chkAutoSave = new CheckBox
        {
            Text = "Auto-save immediately (uncheck to review in Inventor first)",
            Location = new Point(560, 114),
            Size = new Size(344, 22),
            Checked = _settings.SaveDrawingAutomatically,
            Font = new Font("Barlow", 8.8f, FontStyle.Bold)
        };

        // Drawing Mode (4 clean check/uncheck options)
        _chkModeNormal = new CheckBox
        {
            Text = "Normal Mfg Drawing",
            Location = new Point(14, 142),
            Size = new Size(165, 22),
            Checked = _settings.ToleranceMode == DrawingToleranceMode.NormalManufacturing,
            Font = new Font("Barlow", 8.8f, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 68, 118)
        };
        _chkModeFlatIsoTable = new CheckBox
        {
            Text = "Flat + Dims + Bend Table + Iso Only",
            Location = new Point(188, 142),
            Size = new Size(256, 22),
            Checked = _settings.ToleranceMode == DrawingToleranceMode.FlatPatternIsoAndBendTable,
            Font = new Font("Barlow", 8.8f, FontStyle.Bold),
            ForeColor = Color.FromArgb(18, 108, 146)
        };
        _chkModeTolOnly = new CheckBox
        {
            Text = "Mfg + Tolerances Only",
            Location = new Point(452, 142),
            Size = new Size(176, 22),
            Checked = _settings.ToleranceMode == DrawingToleranceMode.ManufacturingWithTolerancesOnly,
            Font = new Font("Barlow", 8.8f, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 68, 118)
        };
        _chkModeDatumAndTol = new CheckBox
        {
            Text = "Datums + Tolerances (GD&&T)",
            Location = new Point(14, 166),
            Size = new Size(225, 22),
            Checked = _settings.ToleranceMode == DrawingToleranceMode.GdtDatumsAndTolerances,
            Font = new Font("Barlow", 8.8f, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 68, 118)
        };
        _chkDatumView = new CheckBox
        {
            Text = "Datum-Only View [A|B|C]",
            Location = new Point(250, 166),
            Size = new Size(205, 22),
            Checked = _settings.IncludeDatumReferenceView,
            Enabled = _settings.ToleranceMode == DrawingToleranceMode.GdtDatumsAndTolerances
        };
        _chkModeNormal.CheckedChanged += (_, _) => OnBatchModeChanged(_chkModeNormal);
        _chkModeFlatIsoTable.CheckedChanged += (_, _) => OnBatchModeChanged(_chkModeFlatIsoTable);
        _chkModeTolOnly.CheckedChanged += (_, _) => OnBatchModeChanged(_chkModeTolOnly);
        _chkModeDatumAndTol.CheckedChanged += (_, _) => OnBatchModeChanged(_chkModeDatumAndTol);

        _chkEnforceBarlow = new CheckBox
        {
            Text = "Enforce ALL Fonts in Barlow",
            Location = new Point(14, 194),
            Size = new Size(205, 22),
            Checked = _settings.EnforceBarlowFontEverywhere,
            Font = new Font("Barlow", 9f, FontStyle.Bold),
            ForeColor = Color.FromArgb(18, 110, 68)
        };
        _chkCustomTitleBlock = new CheckBox
        {
            Text = "Yatri Barlow Title Block",
            Location = new Point(226, 194),
            Size = new Size(190, 22),
            Checked = _settings.UseCustomBarlowTitleBlock
        };
        _chkExportPdf = new CheckBox
        {
            Text = "Export Multi-Page PDF",
            Location = new Point(426, 194),
            Size = new Size(190, 22),
            Checked = _settings.ExportPdfAlongsideDrawing,
            Enabled = _settings.SaveDrawingAutomatically
        };
        _chkAutoSave.CheckedChanged += (_, _) => _chkExportPdf.Enabled = _chkAutoSave.Checked;

        _chkWriteOrder = new CheckBox
        {
            Text = "Write Bend Sequence to .ipt",
            Location = new Point(626, 194),
            Size = new Size(260, 22),
            Checked = _settings.WriteBendOrderToPart
        };

        _progress = new ProgressBar { Location = new Point(14, 240), Size = new Size(560, 18) };
        _lblStatus = new Label { Location = new Point(584, 239), Size = new Size(314, 20), Text = "Ready." };

        grpOpts.Controls.AddRange(new Control[]
        {
            lblOut, _txtOutputDir, btnBrowseOut,
            lblTpl, _cmbTemplate, lblSheet, _cmbSheetSize, lblMade, _txtMadeBy,
            _chkGroupByThickness,
            _chkIncludeThicknessName, _cmbThicknessPosition, _chkAutoSave,
            _chkModeNormal, _chkModeFlatIsoTable, _chkModeTolOnly, _chkModeDatumAndTol, _chkDatumView,
            _chkEnforceBarlow, _chkCustomTitleBlock, _chkExportPdf, _chkWriteOrder,
            _progress, _lblStatus
        });

        _btnRun = new Button
        {
            Text = "Generate Multi-Sheet Batch Drawings",
            Location = new Point(546, 626),
            Size = new Size(270, 36),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            BackColor = Color.FromArgb(28, 114, 198),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Barlow", 9.8f, FontStyle.Bold)
        };
        _btnRun.Click += OnRunBatchClick;

        var btnClose = new Button
        {
            Text = "Close",
            Location = new Point(826, 626),
            Size = new Size(100, 36),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            DialogResult = DialogResult.Cancel
        };

        Controls.AddRange(new Control[] { lblHeader, btnSelectAll, btnSelectNone, _grid, grpOpts, _btnRun, btnClose });
    }

    private void OnBatchModeChanged(CheckBox changed)
    {
        if (_suppressModeEvents) return;
        _suppressModeEvents = true;
        try
        {
            if (changed.Checked)
            {
                if (changed != _chkModeNormal) _chkModeNormal.Checked = false;
                if (changed != _chkModeFlatIsoTable) _chkModeFlatIsoTable.Checked = false;
                if (changed != _chkModeTolOnly) _chkModeTolOnly.Checked = false;
                if (changed != _chkModeDatumAndTol) _chkModeDatumAndTol.Checked = false;
            }
            else if (!_chkModeNormal.Checked && !_chkModeFlatIsoTable.Checked && !_chkModeTolOnly.Checked && !_chkModeDatumAndTol.Checked)
            {
                _chkModeNormal.Checked = true;
            }
            _chkDatumView.Enabled = _chkModeDatumAndTol.Checked;
        }
        finally
        {
            _suppressModeEvents = false;
        }
    }

    private void SetAllRowsChecked(bool check)
    {
        foreach (DataGridViewRow row in _grid.Rows)
        {
            row.Cells["Selected"].Value = check;
        }
    }

    private void OnRunBatchClick(object? sender, EventArgs e)
    {
        var selectedIndices = new List<int>();
        for (int i = 0; i < _grid.Rows.Count; i++)
        {
            if (Convert.ToBoolean(_grid.Rows[i].Cells["Selected"].Value))
            {
                selectedIndices.Add(i);
            }
        }

        if (selectedIndices.Count == 0)
        {
            MessageBox.Show(this, "Select at least one Sheet Metal part to process.", "Batch Drawings", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string outDir = _txtOutputDir.Text.Trim();
        if (string.IsNullOrWhiteSpace(outDir))
        {
            MessageBox.Show(this, "Please specify an output folder.", "Batch Drawings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string? selTpl = _cmbTemplate.SelectedItem?.ToString();
        _settings.DrawingTemplatePath = (selTpl is not null && System.IO.File.Exists(selTpl)) ? selTpl : "";
        _settings.SheetSize = (PreferredSheetSize)Math.Max(0, _cmbSheetSize.SelectedIndex);
        _settings.MadeBy = string.IsNullOrWhiteSpace(_txtMadeBy.Text) ? "Ajay Oli" : _txtMadeBy.Text.Trim();
        _settings.GroupBatchByThicknessMultiSheet = _chkGroupByThickness.Checked;
        _settings.AppendThicknessToFilename = _chkIncludeThicknessName.Checked;
        _settings.ThicknessPosition = _cmbThicknessPosition.SelectedIndex == 1
            ? ThicknessNamePosition.Suffix
            : ThicknessNamePosition.Prefix;
        _settings.SaveDrawingAutomatically = _chkAutoSave.Checked;
        _settings.UseCustomBarlowTitleBlock = _chkCustomTitleBlock.Checked;
        _settings.ToleranceMode = _chkModeDatumAndTol.Checked
            ? DrawingToleranceMode.GdtDatumsAndTolerances
            : (_chkModeTolOnly.Checked
                ? DrawingToleranceMode.ManufacturingWithTolerancesOnly
                : (_chkModeFlatIsoTable.Checked
                    ? DrawingToleranceMode.FlatPatternIsoAndBendTable
                    : DrawingToleranceMode.NormalManufacturing));
        _settings.IncludeGdtAndDatums = _settings.ToleranceMode == DrawingToleranceMode.GdtDatumsAndTolerances;
        _settings.IncludeOrthographicViews = !_chkModeFlatIsoTable.Checked;
        _settings.IncludeDatumReferenceView = _chkDatumView.Checked;
        _settings.EnforceBarlowFontEverywhere = _chkEnforceBarlow.Checked;
        _settings.WriteBendOrderToPart = _chkWriteOrder.Checked;
        _settings.ExportPdfAlongsideDrawing = _chkExportPdf.Checked;
        _settings.Save();

        _btnRun.Enabled = false;
        _progress.Maximum = selectedIndices.Count;
        _progress.Value = 0;

        try
        {
            var selectedItems = selectedIndices.Select(i => _items[i]).ToList();
            List<BatchDrawingItemResult> results = AssemblyBendBatchProcessor.RunBatch(
                _inventorApp,
                _assemblyName,
                selectedItems,
                outDir,
                _settings,
                progressCallback: (done, total, msg) =>
                {
                    _progress.Value = Math.Min(done, _progress.Maximum);
                    _lblStatus.Text = $"{done}/{total}: {msg}";
                    System.Windows.Forms.Application.DoEvents();
                });

            for (int k = 0; k < results.Count; k++)
            {
                int rowIdx = selectedIndices[k];
                BatchDrawingItemResult r = results[k];
                _grid.Rows[rowIdx].Cells["Bends"].Value = r.BendCount;
                _grid.Rows[rowIdx].Cells["Status"].Value = r.Status;
                _grid.Rows[rowIdx].DefaultCellStyle.BackColor = r.Success
                    ? Color.FromArgb(236, 250, 240)
                    : Color.FromArgb(255, 236, 236);
            }

            int ok = results.Count(r => r.Success);
            int fail = results.Count - ok;
            int uniqueIdws = results.Where(r => r.Success && !string.IsNullOrEmpty(r.DrawingPath))
                .Select(r => r.DrawingPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();

            if (_settings.SaveDrawingAutomatically)
            {
                _lblStatus.Text = $"Saved: {ok} sheets in {uniqueIdws} file(s), {fail} failed.";
                DialogResult openRes = MessageBox.Show(
                    this,
                    $"Batch drawings saved!\n\nParts Processed: {ok} succeeded, {fail} failed\nDrawing Files Created: {uniqueIdws}\nOutput Folder: {outDir}\nSummary CSV: BendSequence_Summary.csv\n\nOpen output folder now?",
                    "Batch Bend Drawings",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information);

                if (openRes == DialogResult.Yes && Directory.Exists(outDir))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{outDir}\"") { UseShellExecute = true });
                }
            }
            else
            {
                _lblStatus.Text = $"Open for review: {ok} sheets ({fail} failed) — not saved yet.";
                MessageBox.Show(
                    this,
                    $"Batch drawings generated and opened UNSAVED in Inventor for your review!\n\n" +
                    $"Parts Processed: {ok} succeeded, {fail} failed\n\n" +
                    "After checking each multi-sheet drawing, press Ctrl+S (or click 'Save Drawing & PDF' on the Drawing ribbon) to choose where to save and rename it.",
                    "Batch Bend Drawings — Review Before Saving",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                Close();
            }
        }
        catch (Exception ex)
        {
            AddinLogger.Error("Batch drawing execution failed.", ex);
            MessageBox.Show(this, $"Batch drawing failed:\n{ex.Message}", "Batch Drawings - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _btnRun.Enabled = true;
        }
    }
}
