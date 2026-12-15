using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using InventorProductionSuite.Core;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using TextBox = System.Windows.Forms.TextBox;

namespace InventorProductionSuite.Modules.ShopTraveler;

public sealed class ShopTravelerDialog : Form
{
    private readonly Inventor.Document _rootDoc;
    private readonly List<ScannedComponent> _components;
    private readonly SuiteSettings _settings;

    private readonly TextBox _txtWo;
    private readonly TextBox _txtCustomer;
    private readonly TextBox _txtRev;
    private readonly DateTimePicker _dtDue;
    private readonly NumericUpDown _numBatch;
    private readonly CheckBox _chkHardware;

    public ShopTravelerDialog(Inventor.Document rootDoc, List<ScannedComponent> components, SuiteSettings settings)
    {
        _rootDoc = rootDoc;
        _components = components;
        _settings = settings;

        Text = $"Shop-Floor Job Travelers & Barcode Cards — {InventorHelper.GetCleanDocumentName(rootDoc)}";
        Size = new Size(540, 360);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        var header = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.FromArgb(27, 54, 93), Padding = new Padding(14, 8, 14, 6) };
        header.Controls.Add(new Label { Text = "Printable Shop-Floor Job Travelers (Code-128 Barcodes)", ForeColor = Color.White, Font = new Font("Barlow", 11f, FontStyle.Bold), Dock = DockStyle.Top, Height = 22 });
        header.Controls.Add(new Label { Text = $"Found {components.Count(c => c.Category is ComponentCategory.SheetMetal or ComponentCategory.TubeOrFrame or ComponentCategory.MachinedOrSolid)} fabricated part(s) ready for routing cards.", ForeColor = Color.FromArgb(203, 213, 225), Font = new Font("Barlow", 8.5f), Dock = DockStyle.Bottom, Height = 18 });

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 10) };
        int y = 12;

        body.Controls.Add(new Label { Text = "Work Order #:", Location = new Point(16, y + 3), AutoSize = true });
        _txtWo = new TextBox { Location = new Point(155, y), Width = 340, Text = $"WO-{DateTime.Now:yyyyMMdd}-01" };
        body.Controls.Add(_txtWo); y += 34;

        body.Controls.Add(new Label { Text = "Customer / Project:", Location = new Point(16, y + 3), AutoSize = true });
        _txtCustomer = new TextBox { Location = new Point(155, y), Width = 340, Text = InventorHelper.GetCleanDocumentName(rootDoc) };
        body.Controls.Add(_txtCustomer); y += 34;

        body.Controls.Add(new Label { Text = "Revision Tag:", Location = new Point(16, y + 3), AutoSize = true });
        _txtRev = new TextBox { Location = new Point(155, y), Width = 120, Text = settings.DefaultRevision };
        body.Controls.Add(new Label { Text = "Batch Qty:", Location = new Point(305, y + 3), AutoSize = true });
        _numBatch = new NumericUpDown { Location = new Point(385, y), Width = 110, Minimum = 1, Maximum = 10000, Value = Math.Max(1, settings.BatchQuantityMultiplier) };
        body.Controls.AddRange(new Control[] { _txtRev, _numBatch }); y += 34;

        body.Controls.Add(new Label { Text = "Target Due Date:", Location = new Point(16, y + 3), AutoSize = true });
        _dtDue = new DateTimePicker { Location = new Point(155, y), Width = 180, Format = DateTimePickerFormat.Short, Value = DateTime.Today.AddDays(10) };
        body.Controls.Add(_dtDue); y += 36;

        _chkHardware = new CheckBox { Text = "Also generate cards for Hardware & Purchased items", Checked = false, Location = new Point(16, y), AutoSize = true };
        body.Controls.Add(_chkHardware);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 8), BackColor = Color.FromArgb(248, 250, 252) };
        var btnClose = new Button { Text = "Close", Width = 90, Height = 30 };
        btnClose.Click += (_, _) => Close();
        var btnGen = new Button { Text = "Generate & Open Printable Travelers", Width = 245, Height = 30, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnGen.Click += (_, _) => Generate();
        footer.Controls.AddRange(new Control[] { btnClose, btnGen });

        Controls.Add(body);
        Controls.Add(header);
        Controls.Add(footer);
    }

    private void Generate()
    {
        string docName = InventorHelper.GetCleanDocumentName(_rootDoc);
        using var sfd = new SaveFileDialog
        {
            Title = "Save Shop-Floor Job Travelers (Printable HTML)",
            Filter = "Printable HTML (*.html)|*.html",
            FileName = $"{docName}_{InventorHelper.SanitizeFileName(_txtWo.Text)}_Travelers.html"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        var opts = new TravelerOptions
        {
            WorkOrderNumber = _txtWo.Text.Trim(),
            ProjectOrCustomer = _txtCustomer.Text.Trim(),
            Revision = _txtRev.Text.Trim(),
            DueDate = _dtDue.Value.ToString("yyyy-MM-dd"),
            BatchMultiplier = (int)_numBatch.Value,
            IncludeHardwareCards = _chkHardware.Checked
        };

        ShopTravelerGenerator.ExportTravelerHtml(docName, _components, opts, sfd.FileName);
        Process.Start(new ProcessStartInfo(sfd.FileName) { UseShellExecute = true });
    }
}
