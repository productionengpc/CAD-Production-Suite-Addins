using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Inventor;
using InventorProductionSuite.Core;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using TextBox = System.Windows.Forms.TextBox;

namespace InventorProductionSuite.Modules.PropertiesManager;

public sealed class PropertiesManagerDialog : Form
{
    private readonly Document _rootDoc;
    private readonly SuiteSettings _settings;
    private readonly List<ScannedComponent> _allItems;

    private readonly DataGridView _grid;
    private readonly ComboBox _cmbCategory;
    private readonly TextBox _txtSearch;
    private readonly TextBox _txtBatchFinish;
    private readonly TextBox _txtBatchRev;
    private readonly ComboBox _cmbBatchRoute;
    private readonly TextBox _txtAutoPrefix;
    private readonly NumericUpDown _numAutoStart;
    private readonly CheckBox _chkSyncExtents;
    private readonly CheckBox _chkSaveDocs;
    private readonly Label _lblStatus;

    public PropertiesManagerDialog(Document rootDoc, List<ScannedComponent> items, SuiteSettings settings)
    {
        _rootDoc = rootDoc;
        _allItems = items;
        _settings = settings;

        Text = $"Bulk iProperties & Process Routing Manager — {InventorHelper.GetCleanDocumentName(rootDoc)}";
        Size = new Size(1280, 740);
        MinimumSize = new Size(980, 560);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        // Top Filter + Batch-Fill Toolbar
        var topPanel = new Panel { Dock = DockStyle.Top, Height = 96, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(10, 6, 10, 6) };

        var row1 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, WrapContents = false };
        row1.Controls.Add(new Label { Text = "Category:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        _cmbCategory = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 145 };
        _cmbCategory.Items.Add("All Categories");
        foreach (ComponentCategory cat in Enum.GetValues<ComponentCategory>())
            _cmbCategory.Items.Add(cat.ToString());
        _cmbCategory.SelectedIndex = 0;
        _cmbCategory.SelectedIndexChanged += (_, _) => PopulateGrid();
        row1.Controls.Add(_cmbCategory);

        row1.Controls.Add(new Label { Text = "  Search:", AutoSize = true, Padding = new Padding(6, 6, 4, 0) });
        _txtSearch = new TextBox { Width = 180 };
        _txtSearch.TextChanged += (_, _) => PopulateGrid();
        row1.Controls.Add(_txtSearch);

        row1.Controls.Add(new Label { Text = "  Auto-Number Prefix:", AutoSize = true, Padding = new Padding(12, 6, 4, 0) });
        _txtAutoPrefix = new TextBox { Width = 95, Text = InventorHelper.GetCleanDocumentName(rootDoc).ToUpperInvariant().Split('_')[0] };
        row1.Controls.Add(_txtAutoPrefix);
        _numAutoStart = new NumericUpDown { Minimum = 1, Maximum = 9999, Value = 101, Width = 62 };
        row1.Controls.Add(_numAutoStart);

        var btnAutoNum = new Button { Text = "Auto-Number Visible", Height = 26, Width = 140 };
        btnAutoNum.Click += (_, _) => OnAutoNumber();
        row1.Controls.Add(btnAutoNum);

        var btnCheckDups = new Button { Text = "Highlight Duplicates", Height = 26, Width = 140 };
        btnCheckDups.Click += (_, _) => HighlightDuplicates();
        row1.Controls.Add(btnCheckDups);

        var row2 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, WrapContents = false, Padding = new Padding(0, 4, 0, 0) };
        row2.Controls.Add(new Label { Text = "Batch Fill Selected/Visible ->  Finish:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        _txtBatchFinish = new TextBox { Width = 165, Text = settings.DefaultFinish };
        row2.Controls.Add(_txtBatchFinish);

        row2.Controls.Add(new Label { Text = "Rev:", AutoSize = true, Padding = new Padding(6, 6, 4, 0) });
        _txtBatchRev = new TextBox { Width = 70, Text = settings.DefaultRevision };
        row2.Controls.Add(_txtBatchRev);

        row2.Controls.Add(new Label { Text = "Route:", AutoSize = true, Padding = new Padding(6, 6, 4, 0) });
        _cmbBatchRoute = new ComboBox { Width = 220 };
        _cmbBatchRoute.Items.AddRange(PropertiesManagerService.StandardRoutes);
        _cmbBatchRoute.SelectedIndex = 0;
        row2.Controls.Add(_cmbBatchRoute);

        var btnFillFinish = new Button { Text = "Apply Finish & Rev", Height = 26, Width = 130 };
        btnFillFinish.Click += (_, _) => BatchFill(applyFinishRev: true, applyRoute: false);
        row2.Controls.Add(btnFillFinish);

        var btnFillRoute = new Button { Text = "Apply Route", Height = 26, Width = 96 };
        btnFillRoute.Click += (_, _) => BatchFill(applyFinishRev: false, applyRoute: true);
        row2.Controls.Add(btnFillRoute);

        topPanel.Controls.Add(row2);
        topPanel.Controls.Add(row1);

        // Editable DataGridView
        _grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = true,
            RowHeadersVisible = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None
        };

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PartName", HeaderText = "Part File", ReadOnly = true, Width = 145 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Category", HeaderText = "Category", ReadOnly = true, Width = 100 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Qty", HeaderText = "Qty", ReadOnly = true, Width = 42 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "PartNumber", HeaderText = "Part Number*", Width = 120 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Description", HeaderText = "Description*", Width = 175 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Material", HeaderText = "Material", ReadOnly = true, Width = 110 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Thickness", HeaderText = "Thk(mm)", ReadOnly = true, Width = 64 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Finish", HeaderText = "Finish / RAL*", Width = 145 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ProcessRoute", HeaderText = "Process Route*", Width = 195 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Revision", HeaderText = "Rev*", Width = 62 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Author", HeaderText = "Author*", Width = 90 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Vendor", HeaderText = "Vendor*", Width = 100 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Notes", HeaderText = "Shop Notes*", Width = 130 });

        _grid.CellEndEdit += (_, e) => SyncRowBackToModel(e.RowIndex);

        // Bottom Bar
        var bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 54, BackColor = Color.FromArgb(248, 250, 252), Padding = new Padding(10, 10, 10, 8) };

        _chkSyncExtents = new CheckBox
        {
            Text = "Sync Sheet Metal Extents (Thickness, BlankSize, BendCount, Mass) to Custom iProperties",
            Checked = true,
            AutoSize = true,
            Location = new Point(10, 15)
        };
        _chkSaveDocs = new CheckBox
        {
            Text = "Auto-Save Modified Parts",
            Checked = false,
            AutoSize = true,
            Location = new Point(545, 15)
        };
        _lblStatus = new Label { AutoSize = true, Location = new Point(725, 16), ForeColor = Color.FromArgb(71, 85, 105) };

        var btnCancel = new Button { Text = "Close", Width = 85, Height = 32, Anchor = AnchorStyles.Right | AnchorStyles.Top, Location = new Point(1170, 10) };
        btnCancel.Click += (_, _) => Close();

        var btnExcel = new Button { Text = "Export Excel", Width = 105, Height = 32, Anchor = AnchorStyles.Right | AnchorStyles.Top, Location = new Point(1058, 10) };
        btnExcel.Click += (_, _) => ExportExcel();

        var btnApply = new Button
        {
            Text = "Apply to Inventor",
            Width = 145,
            Height = 32,
            BackColor = Color.FromArgb(27, 54, 93),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Anchor = AnchorStyles.Right | AnchorStyles.Top,
            Location = new Point(906, 10)
        };
        btnApply.Click += (_, _) => ApplyAllChanges();

        bottomPanel.Controls.AddRange(new Control[] { _chkSyncExtents, _chkSaveDocs, _lblStatus, btnApply, btnExcel, btnCancel });

        Controls.Add(_grid);
        Controls.Add(topPanel);
        Controls.Add(bottomPanel);

        PopulateGrid();
    }

    private IEnumerable<ScannedComponent> GetFilteredItems()
    {
        IEnumerable<ScannedComponent> q = _allItems;
        if (_cmbCategory.SelectedIndex > 0)
        {
            string catName = _cmbCategory.SelectedItem?.ToString() ?? "";
            q = q.Where(x => x.Category.ToString() == catName);
        }
        string term = _txtSearch.Text.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            q = q.Where(x =>
                x.PartName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.PartNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.Description.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.Material.Contains(term, StringComparison.OrdinalIgnoreCase));
        }
        return q;
    }

    private void PopulateGrid()
    {
        _grid.Rows.Clear();
        foreach (ScannedComponent c in GetFilteredItems())
        {
            int idx = _grid.Rows.Add(
                c.PartName,
                c.Category.ToString(),
                c.Quantity,
                c.PartNumber,
                c.Description,
                c.Material,
                c.ThicknessMm > 0 ? c.ThicknessMm.ToString("0.##") : "",
                c.Finish,
                c.ProcessRoute,
                c.Revision,
                c.Author,
                c.Vendor,
                c.Notes);
            _grid.Rows[idx].Tag = c;
        }
        HighlightDuplicates();
        _lblStatus.Text = $"{_grid.Rows.Count} / {_allItems.Count} parts shown";
    }

    private void SyncRowBackToModel(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= _grid.Rows.Count) return;
        DataGridViewRow row = _grid.Rows[rowIndex];
        if (row.Tag is not ScannedComponent c) return;

        c.PartNumber = row.Cells["PartNumber"].Value?.ToString()?.Trim() ?? "";
        c.Description = row.Cells["Description"].Value?.ToString()?.Trim() ?? "";
        c.Finish = row.Cells["Finish"].Value?.ToString()?.Trim() ?? "";
        c.ProcessRoute = row.Cells["ProcessRoute"].Value?.ToString()?.Trim() ?? "";
        c.Revision = row.Cells["Revision"].Value?.ToString()?.Trim() ?? "";
        c.Author = row.Cells["Author"].Value?.ToString()?.Trim() ?? "";
        c.Vendor = row.Cells["Vendor"].Value?.ToString()?.Trim() ?? "";
        c.Notes = row.Cells["Notes"].Value?.ToString()?.Trim() ?? "";
    }

    private void BatchFill(bool applyFinishRev, bool applyRoute)
    {
        var targetRows = _grid.SelectedRows.Count > 1
            ? _grid.SelectedRows.Cast<DataGridViewRow>().ToList()
            : _grid.Rows.Cast<DataGridViewRow>().ToList();

        foreach (DataGridViewRow row in targetRows)
        {
            if (row.Tag is not ScannedComponent c) continue;
            if (applyFinishRev)
            {
                c.Finish = _txtBatchFinish.Text.Trim();
                c.Revision = _txtBatchRev.Text.Trim();
                if (string.IsNullOrWhiteSpace(c.Author)) c.Author = _settings.DefaultEngineerName;
                row.Cells["Finish"].Value = c.Finish;
                row.Cells["Revision"].Value = c.Revision;
                row.Cells["Author"].Value = c.Author;
            }
            if (applyRoute)
            {
                c.ProcessRoute = _cmbBatchRoute.Text.Trim();
                row.Cells["ProcessRoute"].Value = c.ProcessRoute;
            }
        }
    }

    private void OnAutoNumber()
    {
        var visible = _grid.Rows.Cast<DataGridViewRow>()
            .Select(r => r.Tag as ScannedComponent)
            .Where(c => c is not null)
            .Cast<ScannedComponent>()
            .ToList();

        PropertiesManagerService.AutoNumberPartNumbers(visible, _txtAutoPrefix.Text, (int)_numAutoStart.Value, padDigits: 3, skipHardware: true);
        PopulateGrid();
    }

    private void HighlightDuplicates()
    {
        HashSet<string> dups = PropertiesManagerService.FindDuplicatePartNumbers(_allItems);
        foreach (DataGridViewRow row in _grid.Rows)
        {
            string pn = row.Cells["PartNumber"].Value?.ToString()?.Trim() ?? "";
            bool isDup = dups.Contains(pn);
            row.Cells["PartNumber"].Style.BackColor = isDup ? Color.FromArgb(254, 226, 226) : Color.White;
            row.Cells["PartNumber"].Style.ForeColor = isDup ? Color.FromArgb(185, 28, 28) : Color.Black;
        }
    }

    private void ApplyAllChanges()
    {
        for (int i = 0; i < _grid.Rows.Count; i++) SyncRowBackToModel(i);

        _settings.DefaultFinish = _txtBatchFinish.Text.Trim();
        _settings.DefaultRevision = _txtBatchRev.Text.Trim();
        _settings.Save();

        Cursor = Cursors.WaitCursor;
        try
        {
            PropertyEditResult res = PropertiesManagerService.ApplyChangesToInventor(
                _allItems,
                syncSheetMetalExtents: _chkSyncExtents.Checked,
                saveModifiedDocuments: _chkSaveDocs.Checked);

            string errMsg = res.Errors.Count > 0 ? $"\n\nErrors ({res.Errors.Count}):\n- " + string.Join("\n- ", res.Errors.Take(8)) : "";
            MessageBox.Show(this,
                $"Updated iProperties on {res.UpdatedCount} component(s).\nSkipped read-only: {res.SkippedReadOnlyCount}{errMsg}",
                "Bulk iProperties Manager",
                MessageBoxButtons.OK,
                res.Errors.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void ExportExcel()
    {
        for (int i = 0; i < _grid.Rows.Count; i++) SyncRowBackToModel(i);

        using var sfd = new SaveFileDialog
        {
            Title = "Export Engineering Properties Table",
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            FileName = $"{InventorHelper.GetCleanDocumentName(_rootDoc)}_iProperties.xlsx"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        PropertiesManagerService.ExportTableToExcel(InventorHelper.GetCleanDocumentName(_rootDoc), _allItems, sfd.FileName);
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{sfd.FileName}\"") { UseShellExecute = true });
    }
}
