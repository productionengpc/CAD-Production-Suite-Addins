using System.Drawing;
using System.Windows.Forms;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using TextBox = System.Windows.Forms.TextBox;

namespace InventorProductionSuite.Modules.SwShortcuts;

/// <summary>
/// SolidWorks-style 'S'-Key floating cursor shortcut bar with context-aware favorite commands
/// AND an instant live Inventor command search box right at your mouse pointer.
/// </summary>
public sealed class SKeyQuickBarForm : Form
{
    private readonly Inventor.Application _app;
    private readonly List<CommandEntry> _allCommands;
    private readonly TextBox _txtSearch;
    private readonly ListBox _lstSearch;
    private readonly FlowLayoutPanel _btnPanel;

    public SKeyQuickBarForm(Inventor.Application app, GestureContext context, ShortcutProfile profile, Point cursorScreen)
    {
        _app = app;
        _allCommands = InventorCommandCatalog.GetAllCommands(app);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(24, 34, 52);
        Padding = new Padding(5);
        Font = new Font("Barlow", 8.2f);
        KeyPreview = true;

        var lblHeader = new Label
        {
            Text = $" {context.ToString().ToUpperInvariant()} QUICK BAR  (Esc)",
            Dock = DockStyle.Top,
            Height = 18,
            ForeColor = Color.FromArgb(125, 211, 252),
            Font = new Font("Barlow", 7.8f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        };

        // Live Command Search (just like SolidWorks S-Key Command Search!)
        _txtSearch = new TextBox
        {
            Dock = DockStyle.Top,
            PlaceholderText = "Search any Inventor or Suite command (Enter to run)...",
            BackColor = Color.FromArgb(15, 23, 42),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };
        _txtSearch.TextChanged += (_, _) => FilterSearch();
        _txtSearch.KeyDown += OnSearchKeyDown;

        _lstSearch = new ListBox
        {
            Dock = DockStyle.Top,
            Height = 140,
            Visible = false,
            BackColor = Color.FromArgb(15, 23, 42),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };
        _lstSearch.DoubleClick += (_, _) => ExecuteSelectedSearch();
        _lstSearch.KeyDown += OnSearchKeyDown;

        // Favorite Quick Buttons Grid
        _btnPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = true,
            AutoScroll = false,
            Padding = new Padding(0, 6, 0, 0)
        };

        List<SBarSlot> slots = profile.SBarItems.TryGetValue(context, out var s) ? s : new List<SBarSlot>();
        foreach (SBarSlot slot in slots)
        {
            if (string.IsNullOrWhiteSpace(slot.CommandInternalName)) continue;
            var btn = new Button
            {
                Text = string.IsNullOrWhiteSpace(slot.DisplayLabel) ? slot.CommandInternalName : slot.DisplayLabel,
                Width = 84,
                Height = 26,
                Margin = new Padding(2),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(38, 54, 80),
                ForeColor = Color.White,
                Font = new Font("Barlow", 7.6f, FontStyle.Bold),
                Tag = slot.CommandInternalName
            };
            btn.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
            btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(2, 132, 199);
            btn.Click += (_, _) => RunAndClose(slot.CommandInternalName);
            _btnPanel.Controls.Add(btn);
        }

        int cols = 4;
        int rows = Math.Max(1, (int)Math.Ceiling(_btnPanel.Controls.Count / (double)cols));
        int width = cols * 88 + 16;
        int height = 52 + rows * 30 + 10;
        Size = new Size(width, height);

        // Keep completely inside current screen work area
        Screen scr = Screen.FromPoint(cursorScreen);
        int x = Math.Clamp(cursorScreen.X - width / 2, scr.WorkingArea.Left + 8, scr.WorkingArea.Right - width - 8);
        int y = Math.Clamp(cursorScreen.Y - 28, scr.WorkingArea.Top + 8, scr.WorkingArea.Bottom - height - 8);
        Location = new Point(x, y);

        Controls.Add(_btnPanel);
        Controls.Add(_lstSearch);
        Controls.Add(_txtSearch);
        Controls.Add(lblHeader);

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) Close();
        };
        Deactivate += (_, _) => Close();
        Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(56, 189, 248), 2f);
            e.Graphics.DrawRectangle(pen, 1, 1, Width - 2, Height - 2);
        };
    }

    private void FilterSearch()
    {
        string term = _txtSearch.Text.Trim();
        if (term.Length < 1)
        {
            _lstSearch.Visible = false;
            return;
        }

        var matches = _allCommands
            .Where(c => c.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                        c.InternalName.Contains(term, StringComparison.OrdinalIgnoreCase))
            .Take(12)
            .ToList();

        _lstSearch.Items.Clear();
        foreach (CommandEntry c in matches)
            _lstSearch.Items.Add(new SearchItem(c));

        _lstSearch.Visible = matches.Count > 0;
        if (matches.Count > 0) _lstSearch.SelectedIndex = 0;
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            Close();
            return;
        }
        if (e.KeyCode == Keys.Down && _lstSearch.Visible && _lstSearch.Items.Count > 0)
        {
            _lstSearch.SelectedIndex = Math.Min(_lstSearch.Items.Count - 1, _lstSearch.SelectedIndex + 1);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Up && _lstSearch.Visible && _lstSearch.Items.Count > 0)
        {
            _lstSearch.SelectedIndex = Math.Max(0, _lstSearch.SelectedIndex - 1);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Enter && _lstSearch.Visible && _lstSearch.SelectedItem is SearchItem)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            ExecuteSelectedSearch();
        }
    }

    private void ExecuteSelectedSearch()
    {
        if (_lstSearch.SelectedItem is SearchItem item)
        {
            RunAndClose(item.Entry.InternalName);
        }
    }

    private void RunAndClose(string internalName)
    {
        Close();
        InventorCommandCatalog.TryExecuteCommand(_app, internalName, out _);
    }

    private sealed class SearchItem
    {
        public CommandEntry Entry { get; }
        public SearchItem(CommandEntry entry) => Entry = entry;
        public override string ToString() => $"{Entry.DisplayName}  [{Entry.Category}]";
    }
}
