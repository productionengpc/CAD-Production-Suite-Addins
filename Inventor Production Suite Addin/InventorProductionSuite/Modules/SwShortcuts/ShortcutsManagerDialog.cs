using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using TextBox = System.Windows.Forms.TextBox;

namespace InventorProductionSuite.Modules.SwShortcuts;

/// <summary>
/// SolidWorks-style visual customizer for 4/8/12-direction Mouse Gestures,
/// the 'S'-Key floating Quick Bar, and custom Keyboard Shortcuts (with JSON profile import/export).
/// </summary>
public sealed class ShortcutsManagerDialog : Form
{
    private readonly Inventor.Application _app;
    private readonly List<CommandEntry> _allCommands;
    private ShortcutProfile _profile;

    public ShortcutProfile UpdatedProfile => _profile;

    // Tab 1: Mouse Gestures
    private readonly CheckBox _chkEnableGestures;
    private readonly ComboBox _cmbDirections;
    private readonly ComboBox _cmbTrigger;
    private readonly NumericUpDown _numThreshold;
    private readonly NumericUpDown _numWheelRadius;
    private readonly ComboBox _cmbGestureContext;
    private readonly Panel _wheelCanvas;
    private readonly Label _lblSelectedSlot;
    private readonly TextBox _txtSlotLabel;
    private readonly TextBox _txtCmdSearch;
    private readonly ListBox _lstCommands;
    private int _selectedActiveSector = 0;

    // Tab 2: S-Key Quick Bar
    private readonly CheckBox _chkEnableSBar;
    private readonly TextBox _txtSBarKey;
    private readonly ComboBox _cmbSBarContext;
    private readonly ListBox _lstSBarSlots;
    private readonly TextBox _txtSBarSearch;
    private readonly ListBox _lstSBarCatalog;

    // Tab 3: Keyboard Shortcuts
    private readonly CheckBox _chkEnableKbd;
    private readonly DataGridView _gridKbd;
    private readonly TextBox _txtKeyCapture;
    private readonly TextBox _txtKbdSearch;
    private readonly ListBox _lstKbdCatalog;
    private readonly CheckBox _chkSyncNative;

    public ShortcutsManagerDialog(Inventor.Application app, ShortcutProfile currentProfile)
    {
        _app = app;
        _profile = ShortcutProfile.Load(); // work on fresh copy
        _allCommands = InventorCommandCatalog.GetAllCommands(app);

        Text = "SolidWorks-Style Mouse Gestures, S-Key Bar & Keyboard Shortcuts";
        Size = new Size(1180, 740);
        MinimumSize = new Size(980, 620);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        var header = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.FromArgb(27, 54, 93), Padding = new Padding(14, 8, 14, 6) };
        header.Controls.Add(new Label { Text = "SolidWorks-Style Mouse Gestures (4 / 8 / 12 Dir) & Keyboard Shortcuts", ForeColor = Color.White, Font = new Font("Barlow", 12f, FontStyle.Bold), Dock = DockStyle.Top, Height = 24 });
        header.Controls.Add(new Label { Text = "Right-Click + Drag on the Inventor viewport for radial commands, press 'S' for the floating cursor bar, or map any Inventor / Suite hotkey.", ForeColor = Color.FromArgb(203, 213, 225), Font = new Font("Barlow", 8.5f), Dock = DockStyle.Bottom, Height = 18 });

        var tabs = new TabControl { Dock = DockStyle.Fill };

        // =========================================================
        // TAB 1: MOUSE GESTURES (INTERACTIVE 12-DIRECTION WHEEL)
        // =========================================================
        var tabGestures = new TabPage("1. Mouse Gestures (4 / 8 / 12 Dir)");
        var gTop = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(10, 7, 10, 4) };

        _chkEnableGestures = new CheckBox { Text = "Enable Mouse Gestures", Checked = _profile.EnableMouseGestures, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 5, 12, 0) };
        gTop.Controls.Add(_chkEnableGestures);

        gTop.Controls.Add(new Label { Text = "Wheel:", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _cmbDirections = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 148 };
        _cmbDirections.Items.AddRange(new object[] { "4 Directions", "8 Directions", "12 Directions (SW)" });
        _cmbDirections.SelectedIndex = _profile.DirectionCount == 4 ? 0 : (_profile.DirectionCount == 8 ? 1 : 2);
        _cmbDirections.SelectedIndexChanged += (_, _) =>
        {
            _profile.DirectionCount = _cmbDirections.SelectedIndex == 0 ? 4 : (_cmbDirections.SelectedIndex == 1 ? 8 : 12);
            _selectedActiveSector = 0;
            RefreshGestureSelectionUi();
        };
        gTop.Controls.Add(_cmbDirections);

        gTop.Controls.Add(new Label { Text = "  Trigger:", AutoSize = true, Padding = new Padding(6, 6, 2, 0) });
        _cmbTrigger = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 195 };
        _cmbTrigger.Items.AddRange(new object[] { "Right-Click + Drag (SW)", "Alt + Right-Click Drag", "Side Button X1 + Drag", "Side Button X2 + Drag", "Middle-Click + Drag" });
        _cmbTrigger.SelectedIndex = (int)_profile.TriggerMode;
        gTop.Controls.Add(_cmbTrigger);

        gTop.Controls.Add(new Label { Text = "  Deadzone:", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numThreshold = new NumericUpDown { Minimum = 10, Maximum = 60, Value = Math.Clamp(_profile.DragThresholdPx, 10, 60), Width = 48 };
        gTop.Controls.Add(_numThreshold);

        gTop.Controls.Add(new Label { Text = "  Wheel Size:", AutoSize = true, Padding = new Padding(4, 6, 2, 0) });
        _numWheelRadius = new NumericUpDown { Minimum = 75, Maximum = 175, Increment = 5, Value = Math.Clamp(_profile.WheelRadiusPx, 75, 175), Width = 54 };
        gTop.Controls.Add(_numWheelRadius);

        gTop.Controls.Add(new Label { Text = "  Env:", AutoSize = true, Padding = new Padding(6, 6, 2, 0) });
        _cmbGestureContext = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
        _cmbGestureContext.Items.AddRange(new object[] { "Sketch", "Part / SheetMetal", "Assembly", "Drawing" });
        _cmbGestureContext.SelectedIndex = (int)InventorCommandCatalog.DetectCurrentContext(app);
        _cmbGestureContext.SelectedIndexChanged += (_, _) => RefreshGestureSelectionUi();
        gTop.Controls.Add(_cmbGestureContext);

        var gSplit = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 540 };

        _wheelCanvas = new BufferedPanel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(248, 250, 252), Cursor = Cursors.Hand };
        _wheelCanvas.Paint += OnPaintInteractiveWheel;
        _wheelCanvas.MouseClick += OnWheelCanvasClick;
        gSplit.Panel1.Controls.Add(_wheelCanvas);

        // Right command assignment panel
        var assignPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        _lblSelectedSlot = new Label { Dock = DockStyle.Top, Height = 32, Font = new Font("Barlow", 10.5f, FontStyle.Bold), ForeColor = Color.FromArgb(27, 54, 93) };

        var lblRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34 };
        lblRow.Controls.Add(new Label { Text = "Wheel Label:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        _txtSlotLabel = new TextBox { Width = 180 };
        var btnUpdateLbl = new Button { Text = "Update Label", Width = 100, Height = 26 };
        btnUpdateLbl.Click += (_, _) => UpdateSelectedSlotLabel();
        var btnClearSlot = new Button { Text = "Clear Slot", Width = 90, Height = 26 };
        btnClearSlot.Click += (_, _) => ClearSelectedSlot();
        lblRow.Controls.AddRange(new Control[] { _txtSlotLabel, btnUpdateLbl, btnClearSlot });

        _lstCommands = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = new Font("Barlow", 9.2f) };
        _lstCommands.DoubleClick += (_, _) => AssignSelectedCommandToWheel();

        _txtCmdSearch = new TextBox { Dock = DockStyle.Top, PlaceholderText = "Search any Inventor or Suite command (e.g. Extrude, Flange, DXF, Dimension, Measure)..." };
        _txtCmdSearch.TextChanged += (_, _) => PopulateCommandList(_lstCommands, _txtCmdSearch.Text);

        var btnAssign = new Button { Text = "Assign Highlighted Command to Selected Wheel Sector", Dock = DockStyle.Bottom, Height = 34, BackColor = Color.FromArgb(2, 132, 199), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnAssign.Click += (_, _) => AssignSelectedCommandToWheel();

        assignPanel.Controls.Add(_lstCommands);
        assignPanel.Controls.Add(_txtCmdSearch);
        assignPanel.Controls.Add(lblRow);
        assignPanel.Controls.Add(_lblSelectedSlot);
        assignPanel.Controls.Add(btnAssign);
        gSplit.Panel2.Controls.Add(assignPanel);

        tabGestures.Controls.Add(gSplit);
        tabGestures.Controls.Add(gTop);

        // =========================================================
        // TAB 2: SOLIDWORKS 'S'-KEY QUICK BAR
        // =========================================================
        var tabSBar = new TabPage("2. SolidWorks 'S'-Key Quick Bar");
        var sTop = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(10, 7, 10, 4) };
        _chkEnableSBar = new CheckBox { Text = "Enable Floating S-Key Bar", Checked = _profile.EnableSKeyBar, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 5, 12, 0) };
        sTop.Controls.Add(_chkEnableSBar);
        sTop.Controls.Add(new Label { Text = "Activation Hotkey:", AutoSize = true, Padding = new Padding(4, 6, 4, 0) });
        _txtSBarKey = new TextBox { Width = 90, Text = _profile.SBarKey, ReadOnly = true, BackColor = Color.White };
        _txtSBarKey.KeyDown += (_, e) => CaptureHotkeyBox(_txtSBarKey, e);
        sTop.Controls.Add(_txtSBarKey);
        sTop.Controls.Add(new Label { Text = "  Environment:", AutoSize = true, Padding = new Padding(12, 6, 4, 0) });
        _cmbSBarContext = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
        _cmbSBarContext.Items.AddRange(new object[] { "Sketch", "Part / SheetMetal", "Assembly", "Drawing" });
        _cmbSBarContext.SelectedIndex = 0;
        _cmbSBarContext.SelectedIndexChanged += (_, _) => RefreshSBarList();
        sTop.Controls.Add(_cmbSBarContext);

        var sSplit = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 460 };
        var sLeft = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        _lstSBarSlots = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        var sLeftBtns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 38 };
        var btnSRem = new Button { Text = "Remove Selected", Width = 130, Height = 28 };
        btnSRem.Click += (_, _) => RemoveSBarItem();
        var btnSUp = new Button { Text = "Move Up", Width = 85, Height = 28 };
        btnSUp.Click += (_, _) => MoveSBarItem(-1);
        var btnSDown = new Button { Text = "Move Down", Width = 95, Height = 28 };
        btnSDown.Click += (_, _) => MoveSBarItem(+1);
        sLeftBtns.Controls.AddRange(new Control[] { btnSUp, btnSDown, btnSRem });
        sLeft.Controls.Add(_lstSBarSlots);
        sLeft.Controls.Add(new Label { Text = "Buttons Shown on Floating S-Key Bar:", Dock = DockStyle.Top, Height = 24, Font = new Font(Font, FontStyle.Bold) });
        sLeft.Controls.Add(sLeftBtns);
        sSplit.Panel1.Controls.Add(sLeft);

        var sRight = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        _lstSBarCatalog = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        _lstSBarCatalog.DoubleClick += (_, _) => AddSelectedToSBar();
        _txtSBarSearch = new TextBox { Dock = DockStyle.Top, PlaceholderText = "Search commands to add to S-Key bar..." };
        _txtSBarSearch.TextChanged += (_, _) => PopulateCommandList(_lstSBarCatalog, _txtSBarSearch.Text);
        var btnSAdd = new Button { Text = "Add Selected Command to S-Key Bar", Dock = DockStyle.Bottom, Height = 32, BackColor = Color.FromArgb(2, 132, 199), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnSAdd.Click += (_, _) => AddSelectedToSBar();
        sRight.Controls.Add(_lstSBarCatalog);
        sRight.Controls.Add(_txtSBarSearch);
        sRight.Controls.Add(btnSAdd);
        sSplit.Panel2.Controls.Add(sRight);

        tabSBar.Controls.Add(sSplit);
        tabSBar.Controls.Add(sTop);

        // =========================================================
        // TAB 3: CUSTOM KEYBOARD SHORTCUTS
        // =========================================================
        var tabKbd = new TabPage("3. Custom Keyboard Shortcuts");
        var kTop = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(10, 7, 10, 4) };
        _chkEnableKbd = new CheckBox { Text = "Enable Custom Keyboard Shortcuts", Checked = _profile.EnableCustomKeyboardShortcuts, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 5, 16, 0) };
        kTop.Controls.Add(_chkEnableKbd);
        kTop.Controls.Add(new Label { Text = "Press Key Combo:", AutoSize = true, Padding = new Padding(6, 6, 4, 0) });
        _txtKeyCapture = new TextBox { Width = 140, PlaceholderText = "Click & press keys...", ReadOnly = true, BackColor = Color.White };
        _txtKeyCapture.KeyDown += (_, e) => CaptureHotkeyBox(_txtKeyCapture, e);
        kTop.Controls.Add(_txtKeyCapture);
        _chkSyncNative = new CheckBox { Text = "Also sync to Inventor Native Shortcut", AutoSize = true, Margin = new Padding(8, 5, 8, 0) };
        kTop.Controls.Add(_chkSyncNative);

        var kSplit = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 620 };
        var kLeft = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        _gridKbd = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false,
            BackgroundColor = Color.White
        };
        _gridKbd.Columns.Add("Key", "Shortcut Key");
        _gridKbd.Columns.Add("Label", "Command Name");
        _gridKbd.Columns.Add("Internal", "Inventor InternalName");
        _gridKbd.Columns.Add("Native", "Sync Native");
        var btnKRem = new Button { Text = "Remove Selected Shortcut", Dock = DockStyle.Bottom, Height = 30 };
        btnKRem.Click += (_, _) => RemoveSelectedKbdShortcut();
        kLeft.Controls.Add(_gridKbd);
        kLeft.Controls.Add(btnKRem);
        kSplit.Panel1.Controls.Add(kLeft);

        var kRight = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        _lstKbdCatalog = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        _txtKbdSearch = new TextBox { Dock = DockStyle.Top, PlaceholderText = "Search command to bind to key combo..." };
        _txtKbdSearch.TextChanged += (_, _) => PopulateCommandList(_lstKbdCatalog, _txtKbdSearch.Text);
        var btnKAdd = new Button { Text = "Bind Key Combo to Selected Command", Dock = DockStyle.Bottom, Height = 32, BackColor = Color.FromArgb(2, 132, 199), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnKAdd.Click += (_, _) => AddKeyboardShortcut();
        kRight.Controls.Add(_lstKbdCatalog);
        kRight.Controls.Add(_txtKbdSearch);
        kRight.Controls.Add(btnKAdd);
        kSplit.Panel2.Controls.Add(kRight);

        tabKbd.Controls.Add(kSplit);
        tabKbd.Controls.Add(kTop);

        tabs.TabPages.AddRange(new[] { tabGestures, tabSBar, tabKbd });

        // =========================================================
        // FOOTER ACTIONS
        // =========================================================
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 8), BackColor = Color.FromArgb(248, 250, 252) };
        var btnCancel = new Button { Text = "Cancel", Width = 90, Height = 32 };
        btnCancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var btnSave = new Button { Text = "Save & Apply Live", Width = 160, Height = 32, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnSave.Click += (_, _) => OnSaveAndClose();

        var btnReset = new Button { Text = "Reset SW 12-Dir Defaults", Width = 175, Height = 32 };
        btnReset.Click += (_, _) => OnResetDefaults();

        var btnExport = new Button { Text = "Export Profile (.json)", Width = 155, Height = 32 };
        btnExport.Click += (_, _) => OnExportProfile();

        var btnImport = new Button { Text = "Import Profile (.json)", Width = 155, Height = 32 };
        btnImport.Click += (_, _) => OnImportProfile();

        footer.Controls.AddRange(new Control[] { btnCancel, btnSave, btnExport, btnImport, btnReset });

        Controls.Add(tabs);
        Controls.Add(header);
        Controls.Add(footer);

        PopulateCommandList(_lstCommands, "");
        PopulateCommandList(_lstSBarCatalog, "");
        PopulateCommandList(_lstKbdCatalog, "");
        RefreshGestureSelectionUi();
        RefreshSBarList();
        RefreshKbdGrid();
    }

    private GestureContext CurrentGestureContext => (GestureContext)Math.Clamp(_cmbGestureContext.SelectedIndex, 0, 3);
    private GestureContext CurrentSBarContext => (GestureContext)Math.Clamp(_cmbSBarContext.SelectedIndex, 0, 3);

    private void PopulateCommandList(ListBox lb, string query)
    {
        lb.BeginUpdate();
        lb.Items.Clear();
        string q = (query ?? "").Trim();
        IEnumerable<CommandEntry> filtered = string.IsNullOrEmpty(q)
            ? _allCommands.Take(250)
            : _allCommands.Where(c =>
                c.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                c.InternalName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                c.Category.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(250);

        foreach (CommandEntry c in filtered)
            lb.Items.Add(new CmdItem(c));
        lb.EndUpdate();
    }

    private void RefreshGestureSelectionUi()
    {
        GestureSlot? slot = _profile.GetSlotForActiveSector(CurrentGestureContext, _selectedActiveSector);
        string dirName = ShortcutProfile.GetDirectionName(_selectedActiveSector, _profile.DirectionCount);
        _lblSelectedSlot.Text = $"Selected Sector: {dirName} ({CurrentGestureContext})  ->  {(string.IsNullOrWhiteSpace(slot?.CommandInternalName) ? "(Empty)" : slot!.CommandInternalName)}";
        _txtSlotLabel.Text = slot?.DisplayLabel ?? "";
        _wheelCanvas.Invalidate();
    }

    private void OnWheelCanvasClick(object? sender, MouseEventArgs e)
    {
        double dx = e.X - _wheelCanvas.Width / 2.0;
        double dy = e.Y - _wheelCanvas.Height / 2.0;
        int sec = ShortcutProfile.ComputeSectorIndex(dx, dy, _profile.DirectionCount, 36);
        if (sec >= 0)
        {
            _selectedActiveSector = sec;
            RefreshGestureSelectionUi();
        }
    }

    private void OnPaintInteractiveWheel(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.FromArgb(248, 250, 252));

        float cx = _wheelCanvas.Width / 2f;
        float cy = _wheelCanvas.Height / 2f;
        float outerR = Math.Min(cx, cy) - 24f;
        float innerR = outerR * 0.43f;
        int n = _profile.DirectionCount;
        float sliceDeg = 360f / n;

        // Soft drop shadow
        using (var sh = new SolidBrush(Color.FromArgb(24, 15, 23, 42)))
            g.FillEllipse(sh, cx - outerR - 4, cy - outerR - 2, (outerR + 4) * 2, (outerR + 4) * 2);

        // Frosted SolidWorks ring
        using (var bg = new LinearGradientBrush(new RectangleF(cx - outerR, cy - outerR, outerR * 2, outerR * 2),
            Color.FromArgb(255, 252, 253, 255), Color.FromArgb(255, 236, 242, 249), LinearGradientMode.Vertical))
        {
            g.FillEllipse(bg, cx - outerR, cy - outerR, outerR * 2, outerR * 2);
        }

        for (int i = 0; i < n; i++)
        {
            float startDeg = -90f + i * sliceDeg - sliceDeg * 0.5f;
            if (i == _selectedActiveSector)
            {
                using var path = new GraphicsPath();
                path.AddPie(cx - outerR + 1, cy - outerR + 1, (outerR - 1) * 2, (outerR - 1) * 2, startDeg, sliceDeg);
                using var selBrush = new SolidBrush(Color.FromArgb(255, 2, 132, 199));
                g.FillPath(selBrush, path);
            }

            double rad = startDeg * Math.PI / 180.0;
            using var div = new Pen(Color.FromArgb(110, 148, 163, 184), 1.0f);
            g.DrawLine(div, cx + (float)(innerR * Math.Cos(rad)), cy + (float)(innerR * Math.Sin(rad)),
                cx + (float)(outerR * Math.Cos(rad)), cy + (float)(outerR * Math.Sin(rad)));
        }

        using (var rim = new Pen(Color.FromArgb(220, 148, 163, 184), 1.6f))
            g.DrawEllipse(rim, cx - outerR, cy - outerR, outerR * 2, outerR * 2);

        // Icons + clean Barlow labels inside each wedge
        float midR = (innerR + outerR) * 0.52f;
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using var lblF = new Font("Barlow", n == 12 ? 7.6f : 8.8f, FontStyle.Bold);

        for (int i = 0; i < n; i++)
        {
            double midRad = (-90.0 + i * sliceDeg) * Math.PI / 180.0;
            float sx = cx + (float)(midR * Math.Cos(midRad));
            float sy = cy + (float)(midR * Math.Sin(midRad));
            GestureSlot? slot = _profile.GetSlotForActiveSector(CurrentGestureContext, i);
            string lbl = string.IsNullOrWhiteSpace(slot?.DisplayLabel) ? "—" : slot!.DisplayLabel;
            bool sel = (i == _selectedActiveSector);

            GestureVectorIcons.DrawIcon(g, $"{lbl} {slot?.CommandInternalName}", sx, sy - 6f, 10.5f, sel);
            using var tb = new SolidBrush(sel ? Color.White : Color.FromArgb(255, 30, 41, 59));
            g.DrawString(lbl, lblF, tb, new RectangleF(sx - 34, sy + 7f, 68, 15), sf);
        }

        // Center hub
        using (var hub = new SolidBrush(Color.White))
        using (var hubPen = new Pen(Color.FromArgb(255, 2, 132, 199), 2f))
        {
            g.FillEllipse(hub, cx - innerR, cy - innerR, innerR * 2, innerR * 2);
            g.DrawEllipse(hubPen, cx - innerR, cy - innerR, innerR * 2, innerR * 2);
        }

        using var hubF = new Font("Barlow", 9.5f, FontStyle.Bold);
        using var subF = new Font("Barlow", 7.8f);
        g.DrawString(CurrentGestureContext.ToString().ToUpperInvariant(), hubF, Brushes.MidnightBlue,
            new RectangleF(cx - innerR + 6, cy - 16, (innerR - 6) * 2, 20), sf);
        g.DrawString($"{n}-Dir • Click Slice", subF, Brushes.SlateGray,
            new RectangleF(cx - innerR + 6, cy + 5, (innerR - 6) * 2, 16), sf);
    }

    private void AssignSelectedCommandToWheel()
    {
        if (_lstCommands.SelectedItem is not CmdItem item) return;
        GestureSlot? slot = _profile.GetSlotForActiveSector(CurrentGestureContext, _selectedActiveSector);
        if (slot is null) return;
        slot.CommandInternalName = item.Entry.InternalName;
        slot.DisplayLabel = item.Entry.DisplayName.Length > 15 ? item.Entry.DisplayName[..15] : item.Entry.DisplayName;
        RefreshGestureSelectionUi();
    }

    private void UpdateSelectedSlotLabel()
    {
        GestureSlot? slot = _profile.GetSlotForActiveSector(CurrentGestureContext, _selectedActiveSector);
        if (slot is null) return;
        slot.DisplayLabel = _txtSlotLabel.Text.Trim();
        RefreshGestureSelectionUi();
    }

    private void ClearSelectedSlot()
    {
        GestureSlot? slot = _profile.GetSlotForActiveSector(CurrentGestureContext, _selectedActiveSector);
        if (slot is null) return;
        slot.CommandInternalName = "";
        slot.DisplayLabel = "";
        RefreshGestureSelectionUi();
    }

    private void RefreshSBarList()
    {
        _lstSBarSlots.Items.Clear();
        if (_profile.SBarItems.TryGetValue(CurrentSBarContext, out var list))
        {
            foreach (SBarSlot s in list)
                _lstSBarSlots.Items.Add($"{s.DisplayLabel}   ({s.CommandInternalName})");
        }
    }

    private void AddSelectedToSBar()
    {
        if (_lstSBarCatalog.SelectedItem is not CmdItem item) return;
        if (!_profile.SBarItems.TryGetValue(CurrentSBarContext, out var list))
        {
            list = new List<SBarSlot>();
            _profile.SBarItems[CurrentSBarContext] = list;
        }
        list.Add(new SBarSlot { CommandInternalName = item.Entry.InternalName, DisplayLabel = item.Entry.DisplayName });
        RefreshSBarList();
    }

    private void RemoveSBarItem()
    {
        int idx = _lstSBarSlots.SelectedIndex;
        if (idx < 0 || !_profile.SBarItems.TryGetValue(CurrentSBarContext, out var list) || idx >= list.Count) return;
        list.RemoveAt(idx);
        RefreshSBarList();
    }

    private void MoveSBarItem(int delta)
    {
        int idx = _lstSBarSlots.SelectedIndex;
        if (idx < 0 || !_profile.SBarItems.TryGetValue(CurrentSBarContext, out var list)) return;
        int next = idx + delta;
        if (next < 0 || next >= list.Count) return;
        (list[idx], list[next]) = (list[next], list[idx]);
        RefreshSBarList();
        _lstSBarSlots.SelectedIndex = next;
    }

    private void RefreshKbdGrid()
    {
        _gridKbd.Rows.Clear();
        foreach (KeyboardShortcutBinding kb in _profile.KeyboardShortcuts)
        {
            _gridKbd.Rows.Add(kb.KeyCombo, kb.DisplayLabel, kb.CommandInternalName, kb.SyncToInventorNative ? "Yes" : "No");
        }
    }

    private void CaptureHotkeyBox(TextBox box, KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;
        if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return;
        box.Text = MouseKeyboardHookService.BuildKeyComboString(e.KeyCode, e.Control, e.Shift, e.Alt);
    }

    private void AddKeyboardShortcut()
    {
        string combo = _txtKeyCapture.Text.Trim();
        if (string.IsNullOrWhiteSpace(combo))
        {
            MessageBox.Show(this, "Click the 'Press Key Combo' box and press your desired shortcut key first.", "Keyboard Shortcut", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (_lstKbdCatalog.SelectedItem is not CmdItem item)
        {
            MessageBox.Show(this, "Select a command on the right first.", "Keyboard Shortcut", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _profile.KeyboardShortcuts.RemoveAll(k => string.Equals(k.KeyCombo, combo, StringComparison.OrdinalIgnoreCase));
        _profile.KeyboardShortcuts.Add(new KeyboardShortcutBinding
        {
            KeyCombo = combo,
            CommandInternalName = item.Entry.InternalName,
            DisplayLabel = item.Entry.DisplayName,
            SyncToInventorNative = _chkSyncNative.Checked
        });
        RefreshKbdGrid();
    }

    private void RemoveSelectedKbdShortcut()
    {
        if (_gridKbd.SelectedRows.Count == 0) return;
        int idx = _gridKbd.SelectedRows[0].Index;
        if (idx >= 0 && idx < _profile.KeyboardShortcuts.Count)
        {
            _profile.KeyboardShortcuts.RemoveAt(idx);
            RefreshKbdGrid();
        }
    }

    private void SyncControlsToProfile()
    {
        _profile.EnableMouseGestures = _chkEnableGestures.Checked;
        _profile.TriggerMode = (GestureTriggerMode)Math.Clamp(_cmbTrigger.SelectedIndex, 0, 4);
        _profile.DragThresholdPx = (int)_numThreshold.Value;
        _profile.WheelRadiusPx = (int)_numWheelRadius.Value;
        _profile.EnableSKeyBar = _chkEnableSBar.Checked;
        _profile.SBarKey = string.IsNullOrWhiteSpace(_txtSBarKey.Text) ? "S" : _txtSBarKey.Text.Trim();
        _profile.EnableCustomKeyboardShortcuts = _chkEnableKbd.Checked;
    }

    private void OnSaveAndClose()
    {
        SyncControlsToProfile();
        _profile.Save();
        DialogResult = DialogResult.OK;
        Close();
    }

    private void OnResetDefaults()
    {
        if (MessageBox.Show(this, "Reset all Mouse Gestures (12-Direction SolidWorks layout), S-Key Bar, and Keyboard Shortcuts to defaults?", "Reset Defaults", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        _profile = ShortcutProfile.CreateSolidWorksDefaults();
        _cmbDirections.SelectedIndex = 2;
        _cmbTrigger.SelectedIndex = 0;
        _numThreshold.Value = _profile.DragThresholdPx;
        _numWheelRadius.Value = _profile.WheelRadiusPx;
        _txtSBarKey.Text = _profile.SBarKey;
        RefreshGestureSelectionUi();
        RefreshSBarList();
        RefreshKbdGrid();
    }

    private void OnExportProfile()
    {
        SyncControlsToProfile();
        using var sfd = new SaveFileDialog { Filter = "Shortcut Profile (*.json)|*.json", FileName = "Inventor_SW_Shortcuts_Profile.json" };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        _profile.Save(sfd.FileName);
        MessageBox.Show(this, $"Exported shortcut & gesture profile to:\n{sfd.FileName}", "Profile Exported", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OnImportProfile()
    {
        using var ofd = new OpenFileDialog { Filter = "Shortcut Profile (*.json)|*.json" };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _profile = ShortcutProfile.LoadFromFile(ofd.FileName);
            _chkEnableGestures.Checked = _profile.EnableMouseGestures;
            _cmbDirections.SelectedIndex = _profile.DirectionCount == 4 ? 0 : (_profile.DirectionCount == 8 ? 1 : 2);
            _cmbTrigger.SelectedIndex = (int)_profile.TriggerMode;
            _numThreshold.Value = Math.Clamp(_profile.DragThresholdPx, 10, 60);
            _numWheelRadius.Value = Math.Clamp(_profile.WheelRadiusPx, 75, 175);
            _chkEnableSBar.Checked = _profile.EnableSKeyBar;
            _txtSBarKey.Text = _profile.SBarKey;
            _chkEnableKbd.Checked = _profile.EnableCustomKeyboardShortcuts;
            RefreshGestureSelectionUi();
            RefreshSBarList();
            RefreshKbdGrid();
            MessageBox.Show(this, "Imported shortcut & gesture profile! Click 'Save & Apply Live' to activate.", "Profile Imported", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Import failed:\n{ex.Message}", "Import Profile - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private sealed class CmdItem
    {
        public CommandEntry Entry { get; }
        public CmdItem(CommandEntry e) => Entry = e;
        public override string ToString() => $"{Entry.DisplayName}   [{Entry.Category}]   ({Entry.InternalName})";
    }

    private sealed class BufferedPanel : Panel { public BufferedPanel() => DoubleBuffered = true; }
}
