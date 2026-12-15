using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using InventorProductionSuite.Core;
using Color = System.Drawing.Color;

namespace InventorProductionSuite.Modules.PressBrakePlanner;

public sealed class PressBrakePlannerDialog : Form
{
    private readonly Inventor.Document _rootDoc;
    private readonly List<ScannedComponent> _components;
    private readonly SuiteSettings _settings;
    private PressBrakePlanReport _report = new();

    private readonly NumericUpDown _numBatch;
    private readonly Label _lblKpi;
    private readonly DataGridView _gridMachines;
    private readonly DataGridView _gridQueue;
    private readonly DataGridView _gridFleetConfig;

    public PressBrakePlannerDialog(Inventor.Document rootDoc, List<ScannedComponent> components, SuiteSettings settings)
    {
        _rootDoc = rootDoc;
        _components = components;
        _settings = settings;

        Text = $"Press-Brake Machine Capacity & V-Die Setup Planner — {InventorHelper.GetCleanDocumentName(rootDoc)}";
        Size = new Size(1240, 740);
        MinimumSize = new Size(940, 560);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Barlow", 9.5f);

        var topPanel = new Panel { Dock = DockStyle.Top, Height = 86, BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(10, 6, 10, 6) };
        _lblKpi = new Label { Dock = DockStyle.Top, Height = 30, Font = new Font("Barlow", 10.5f, FontStyle.Bold), ForeColor = Color.FromArgb(27, 54, 93) };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill };
        flow.Controls.Add(new Label { Text = "Production Batch Multiplier:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        _numBatch = new NumericUpDown { Minimum = 1, Maximum = 10000, Value = Math.Max(1, settings.BatchQuantityMultiplier), Width = 72 };
        flow.Controls.Add(_numBatch);

        var btnPlan = new Button { Text = "Recalculate Machine Load & V-Die Batches", Width = 285, Height = 26, BackColor = Color.FromArgb(27, 54, 93), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(10, 2, 0, 0) };
        btnPlan.Click += (_, _) => Recalculate();
        flow.Controls.Add(btnPlan);

        topPanel.Controls.Add(flow);
        topPanel.Controls.Add(_lblKpi);

        var tabs = new TabControl { Dock = DockStyle.Fill };

        _gridQueue = MakeGrid(readOnly: true);
        _gridQueue.Columns.Add("Mach", "Assigned Press Brake");
        _gridQueue.Columns.Add("VDie", "V-Die");
        _gridQueue.Columns.Add("PN", "Part Number");
        _gridQueue.Columns.Add("Name", "Part Name");
        _gridQueue.Columns.Add("Mat", "Material");
        _gridQueue.Columns.Add("Thk", "Thk (mm)");
        _gridQueue.Columns.Add("Qty", "Total Qty");
        _gridQueue.Columns.Add("Bends", "Bends/Pc");
        _gridQueue.Columns.Add("Len", "Max Bend Len (mm)");
        _gridQueue.Columns.Add("Tons", "Req. Force (t)");
        _gridQueue.Columns.Add("Load", "Load %");
        _gridQueue.Columns.Add("Min", "Run (min)");
        _gridQueue.Columns.Add("Status", "Capacity Status");

        _gridMachines = MakeGrid(readOnly: true);
        _gridMachines.Columns.Add("Mach", "Press Brake");
        _gridMachines.Columns.Add("Cap", "Capacity");
        _gridMachines.Columns.Add("Parts", "Parts Assigned");
        _gridMachines.Columns.Add("Bends", "Total Bends");
        _gridMachines.Columns.Add("Setups", "V-Die Swaps");
        _gridMachines.Columns.Add("Seq", "V-Die Sequence");
        _gridMachines.Columns.Add("SetupH", "Setup Hrs");
        _gridMachines.Columns.Add("RunH", "Run Hrs");
        _gridMachines.Columns.Add("TotH", "Total Hrs");
        _gridMachines.Columns.Add("Cost", "Est. Labor");

        _gridFleetConfig = MakeGrid(readOnly: false);
        _gridFleetConfig.AllowUserToAddRows = true;
        _gridFleetConfig.AllowUserToDeleteRows = true;
        _gridFleetConfig.Columns.Add("Name", "Machine Name");
        _gridFleetConfig.Columns.Add("Tons", "Max Tonnage (t)");
        _gridFleetConfig.Columns.Add("Bed", "Max Bed Length (mm)");
        _gridFleetConfig.Columns.Add("Rate", "Hourly Rate");
        _gridFleetConfig.Columns.Add("SetupMin", "Setup Min / V-Die Swap");
        _gridFleetConfig.Columns.Add("Dies", "Available V-Dies (comma-sep mm)");
        foreach (PressBrakeMachineConfig m in settings.PressBrakes)
        {
            _gridFleetConfig.Rows.Add(m.Name, m.MaxTonnageTons, m.MaxBedLengthMm, m.HourlyRate, m.SetupMinutesPerChangeover, m.AvailableVDiesMm);
        }

        var t1 = new TabPage("Optimized Operator Setup Queue"); t1.Controls.Add(_gridQueue);
        var t2 = new TabPage("Machine Fleet Load & Hours"); t2.Controls.Add(_gridMachines);
        var t3 = new TabPage("Configure My Shop Press Brakes"); t3.Controls.Add(_gridFleetConfig);
        tabs.TabPages.AddRange(new[] { t1, t2, t3 });

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 8, 10, 8), BackColor = Color.FromArgb(248, 250, 252) };
        var btnClose = new Button { Text = "Close", Width = 90, Height = 30 };
        btnClose.Click += (_, _) => Close();
        var btnHtml = new Button { Text = "Export Shop HTML Plan", Width = 175, Height = 30 };
        btnHtml.Click += (_, _) => ExportHtml();
        var btnExcel = new Button { Text = "Export Excel Schedule (.xlsx)", Width = 200, Height = 30, BackColor = Color.FromArgb(21, 128, 61), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnExcel.Click += (_, _) => ExportExcel();
        bottom.Controls.AddRange(new Control[] { btnClose, btnExcel, btnHtml });

        Controls.Add(tabs);
        Controls.Add(topPanel);
        Controls.Add(bottom);

        Recalculate();
    }

    private static DataGridView MakeGrid(bool readOnly) => new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = readOnly,
        AllowUserToAddRows = !readOnly,
        AllowUserToDeleteRows = !readOnly,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells,
        RowHeadersVisible = false,
        BackgroundColor = Color.White,
        BorderStyle = BorderStyle.None
    };

    private void SaveFleetFromGrid()
    {
        var list = new List<PressBrakeMachineConfig>();
        foreach (DataGridViewRow row in _gridFleetConfig.Rows)
        {
            if (row.IsNewRow) continue;
            string name = row.Cells[0].Value?.ToString()?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(name)) continue;
            double.TryParse(row.Cells[1].Value?.ToString(), out double tons);
            double.TryParse(row.Cells[2].Value?.ToString(), out double bed);
            double.TryParse(row.Cells[3].Value?.ToString(), out double rate);
            double.TryParse(row.Cells[4].Value?.ToString(), out double setupMin);
            string dies = row.Cells[5].Value?.ToString()?.Trim() ?? "8,12,16,24";
            list.Add(new PressBrakeMachineConfig
            {
                Name = name,
                MaxTonnageTons = tons > 0 ? tons : 100,
                MaxBedLengthMm = bed > 0 ? bed : 3000,
                HourlyRate = rate > 0 ? rate : 70,
                SetupMinutesPerChangeover = setupMin >= 0 ? setupMin : 15,
                AvailableVDiesMm = dies
            });
        }
        if (list.Count > 0)
        {
            _settings.PressBrakes = list;
            _settings.Save();
        }
    }

    private void Recalculate()
    {
        Cursor = Cursors.WaitCursor;
        try
        {
            SaveFleetFromGrid();
            List<BrakeJobInput> jobs = PressBrakePlannerEngine.ExtractJobsFromComponents(_components, (int)_numBatch.Value);
            _report = PressBrakePlannerEngine.PlanSchedule(
                InventorHelper.GetCleanDocumentName(_rootDoc),
                jobs,
                _settings.PressBrakes,
                _settings.CurrencySymbol,
                (int)_numBatch.Value);

            _lblKpi.Text = $"Bent Parts: {_report.Assignments.Count}  |  Total Shop Load: {_report.TotalShopHours:0.##} hrs  |  " +
                           $"Est. Labor: {_report.Currency}{_report.TotalBendingLaborCost:N2}  |  Over-Capacity Alerts: {_report.OverCapacityCount}";
            _lblKpi.ForeColor = _report.OverCapacityCount > 0 ? Color.FromArgb(185, 28, 28) : Color.FromArgb(27, 54, 93);

            _gridQueue.Rows.Clear();
            foreach (BrakeJobAssignment a in _report.Assignments)
            {
                int idx = _gridQueue.Rows.Add(a.AssignedMachine, $"V{a.SelectedVDieMm:0.#}", a.Job.PartNumber, a.Job.PartName,
                    a.Job.Material, a.Job.ThicknessMm.ToString("0.##"), a.Job.Quantity, a.Job.BendCount,
                    a.Job.MaxBendLineLengthMm.ToString("0.#"), a.Job.RequiredTonnageTons.ToString("0.#"),
                    $"{a.MachineLoadPercent:0}%", a.CycleMinutes.ToString("0.#"), a.CapacityWarning);
                if (a.ExceedsShopCapacity)
                    _gridQueue.Rows[idx].DefaultCellStyle.BackColor = Color.FromArgb(254, 226, 226);
            }

            _gridMachines.Rows.Clear();
            foreach (MachineScheduleSummary m in _report.MachineSummaries)
            {
                _gridMachines.Rows.Add(m.MachineName, $"{m.MaxTonnageTons:0}T / {m.MaxBedLengthMm:0}mm", m.PartsAssigned,
                    m.TotalBends, m.DistinctVDieSetups, string.Join(" -> ", m.VDieSequence.Select(v => $"V{v:0.#}")),
                    m.SetupHours.ToString("0.##"), m.RunHours.ToString("0.##"), m.TotalHours.ToString("0.##"),
                    $"{_report.Currency}{m.EstimatedCost:N2}");
            }
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void ExportExcel()
    {
        using var sfd = new SaveFileDialog { Filter = "Excel Workbook (*.xlsx)|*.xlsx", FileName = $"{_report.DocumentName}_PressBrake_Plan.xlsx" };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        PressBrakePlannerEngine.ExportToExcel(_report, sfd.FileName);
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{sfd.FileName}\"") { UseShellExecute = true });
    }

    private void ExportHtml()
    {
        using var sfd = new SaveFileDialog { Filter = "HTML Report (*.html)|*.html", FileName = $"{_report.DocumentName}_PressBrake_Plan.html" };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        PressBrakePlannerEngine.ExportToHtml(_report, sfd.FileName);
        Process.Start(new ProcessStartInfo(sfd.FileName) { UseShellExecute = true });
    }
}
