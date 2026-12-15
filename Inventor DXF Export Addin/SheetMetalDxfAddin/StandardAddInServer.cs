using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Inventor;

namespace SheetMetalDxfAddin;

/// <summary>
/// Autodesk Inventor 2025+ COM Add-in entry point for SheetMetalDxfAddin.
/// </summary>
[ComVisible(true)]
[Guid("A7E3C914-6B2F-4D85-9C3A-1E5F82B4D709")]
public sealed class StandardAddInServer : ApplicationAddInServer
{
    public const string ClientId = "{A7E3C914-6B2F-4D85-9C3A-1E5F82B4D709}";

    private Inventor.Application? _inventorApp;
    private ButtonDefinition? _exportSingleButton;
    private ButtonDefinition? _batchExportButton;
    private ButtonDefinition? _groupByThicknessButton;
    private UserInterfaceEvents? _uiEvents;

    public void Activate(ApplicationAddInSite addInSiteObject, bool firstTime)
    {
        try
        {
            _inventorApp = addInSiteObject.Application;
            AddinLogger.Info($"Activating SheetMetalDxfAddin v1.0.0 (firstTime={firstTime}, Inventor={_inventorApp.SoftwareVersion.DisplayName}).");

            ControlDefinitions controlDefs = _inventorApp.CommandManager.ControlDefinitions;

            object? singleSmallDisp = TryCreateIconDisp(() => PictureDispConverter.CreateSingleExportIcon(16));
            object? singleLargeDisp = TryCreateIconDisp(() => PictureDispConverter.CreateSingleExportIcon(32));
            object? batchSmallDisp = TryCreateIconDisp(() => PictureDispConverter.CreateBatchExportIcon(16));
            object? batchLargeDisp = TryCreateIconDisp(() => PictureDispConverter.CreateBatchExportIcon(32));
            object? groupSmallDisp = TryCreateIconDisp(() => PictureDispConverter.CreateGroupByThicknessIcon(16));
            object? groupLargeDisp = TryCreateIconDisp(() => PictureDispConverter.CreateGroupByThicknessIcon(32));

            _exportSingleButton = controlDefs.AddButtonDefinition(
                "Export Flat\nDXF",
                "SheetMetalDxfAddin:ExportFlatDxfCmd",
                CommandTypesEnum.kFileOperationsCmdType,
                ClientId,
                "Export active Sheet Metal flat pattern to a laser-ready DXF with bend-line notches.",
                "Export Flat DXF",
                singleSmallDisp ?? Type.Missing,
                singleLargeDisp ?? Type.Missing,
                ButtonDisplayEnum.kAlwaysDisplayText);

            _batchExportButton = controlDefs.AddButtonDefinition(
                "Batch Export\nSheet Metal DXF",
                "SheetMetalDxfAddin:BatchExportDxfCmd",
                CommandTypesEnum.kFileOperationsCmdType,
                ClientId,
                "Batch export all Sheet Metal parts in the active assembly to laser-ready DXF files.",
                "Batch Export Sheet Metal DXF",
                batchSmallDisp ?? Type.Missing,
                batchLargeDisp ?? Type.Missing,
                ButtonDisplayEnum.kAlwaysDisplayText);

            _groupByThicknessButton = controlDefs.AddButtonDefinition(
                "Group Sheet Metal\nby Thickness",
                "SheetMetalDxfAddin:GroupByThicknessCmd",
                CommandTypesEnum.kShapeEditCmdType,
                ClientId,
                "Automatically organize all Sheet Metal parts of the same thickness into Model Browser folders named '<thickness> Bracket' in a single click.",
                "Group Sheet Metal by Thickness",
                groupSmallDisp ?? Type.Missing,
                groupLargeDisp ?? Type.Missing,
                ButtonDisplayEnum.kAlwaysDisplayText);

            _exportSingleButton.OnExecute += OnExportSinglePart;
            _batchExportButton.OnExecute += OnBatchExportAssembly;
            _groupByThicknessButton.OnExecute += OnGroupSheetMetalByThickness;

            _uiEvents = _inventorApp.UserInterfaceManager.UserInterfaceEvents;
            _uiEvents.OnResetRibbonInterface += OnResetRibbonInterface;

            if (firstTime)
            {
                AddButtonsToRibbons();
            }
            else
            {
                // Ensure buttons exist even if ribbon state changed across versions.
                AddButtonsToRibbons();
            }

            AddinLogger.Info("SheetMetalDxfAddin activated successfully.");
        }
        catch (Exception ex)
        {
            AddinLogger.Error("Failed to activate SheetMetalDxfAddin.", ex);
            MessageBox.Show(
                $"SheetMetalDxfAddin failed to activate:\n{ex.Message}",
                "SheetMetalDxfAddin",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    public void Deactivate()
    {
        try
        {
            if (_exportSingleButton is not null)
            {
                _exportSingleButton.OnExecute -= OnExportSinglePart;
                Marshal.ReleaseComObject(_exportSingleButton);
                _exportSingleButton = null;
            }

            if (_batchExportButton is not null)
            {
                _batchExportButton.OnExecute -= OnBatchExportAssembly;
                Marshal.ReleaseComObject(_batchExportButton);
                _batchExportButton = null;
            }

            if (_groupByThicknessButton is not null)
            {
                _groupByThicknessButton.OnExecute -= OnGroupSheetMetalByThickness;
                Marshal.ReleaseComObject(_groupByThicknessButton);
                _groupByThicknessButton = null;
            }

            if (_uiEvents is not null)
            {
                _uiEvents.OnResetRibbonInterface -= OnResetRibbonInterface;
                Marshal.ReleaseComObject(_uiEvents);
                _uiEvents = null;
            }

            if (_inventorApp is not null)
            {
                Marshal.ReleaseComObject(_inventorApp);
                _inventorApp = null;
            }

            AddinLogger.Info("SheetMetalDxfAddin deactivated.");
        }
        catch (Exception ex)
        {
            AddinLogger.Error("Error during Deactivate.", ex);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    public void ExecuteCommand(int commandID)
    {
        // Deprecated by Inventor; commands use ButtonDefinition.OnExecute.
    }

    public object? Automation => null;

    private static object? TryCreateIconDisp(Func<System.Drawing.Bitmap> factory)
    {
        try
        {
            using System.Drawing.Bitmap bmp = factory();
            return PictureDispConverter.ToIPictureDisp(bmp);
        }
        catch (Exception ex)
        {
            AddinLogger.Warn($"Icon conversion failed (falling back to text button): {ex.Message}");
            return null;
        }
    }

    private void OnResetRibbonInterface(NameValueMap context)
    {
        try
        {
            AddButtonsToRibbons();
        }
        catch (Exception ex)
        {
            AddinLogger.Error("Failed to re-add buttons on ribbon reset.", ex);
        }
    }

    private void AddButtonsToRibbons()
    {
        if (_inventorApp is null) return;

        UserInterfaceManager uiMgr = _inventorApp.UserInterfaceManager;

        if (_exportSingleButton is not null)
        {
            Ribbon? partRibbon = TryGetRibbon(uiMgr, "Part");
            if (partRibbon is not null)
            {
                string[] partTabs = { "id_TabSheetMetal", "id_TabFlatPattern", "id_TabTools" };
                foreach (string tabId in partTabs)
                {
                    AddButtonToTab(partRibbon, tabId, $"SheetMetalDxfAddin:PartPanel:{tabId}", "Sheet Metal DXF", _exportSingleButton);
                }
            }
        }

        if (_batchExportButton is not null || _groupByThicknessButton is not null)
        {
            Ribbon? asmRibbon = TryGetRibbon(uiMgr, "Assembly");
            if (asmRibbon is not null)
            {
                string[] asmTabs = { "id_TabAssemble", "id_TabTools" };
                foreach (string tabId in asmTabs)
                {
                    if (_batchExportButton is not null)
                    {
                        AddButtonToTab(asmRibbon, tabId, $"SheetMetalDxfAddin:AsmPanel:{tabId}", "Sheet Metal DXF", _batchExportButton);
                    }
                    if (_groupByThicknessButton is not null)
                    {
                        AddButtonToTab(asmRibbon, tabId, $"SheetMetalDxfAddin:AsmPanel:{tabId}", "Sheet Metal DXF", _groupByThicknessButton);
                    }
                }
            }
        }
    }

    private static Ribbon? TryGetRibbon(UserInterfaceManager uiMgr, string ribbonName)
    {
        try
        {
            return uiMgr.Ribbons[ribbonName];
        }
        catch
        {
            return null;
        }
    }

    private static void AddButtonToTab(
        Ribbon ribbon,
        string tabInternalName,
        string panelInternalName,
        string panelDisplayName,
        ButtonDefinition button)
    {
        RibbonTab? tab = null;
        try
        {
            tab = ribbon.RibbonTabs[tabInternalName];
        }
        catch
        {
            return;
        }

        if (tab is null) return;

        RibbonPanel? panel = null;
        foreach (RibbonPanel existing in tab.RibbonPanels)
        {
            if (string.Equals(existing.InternalName, panelInternalName, StringComparison.OrdinalIgnoreCase))
            {
                panel = existing;
                break;
            }
        }

        panel ??= tab.RibbonPanels.Add(panelDisplayName, panelInternalName, ClientId);

        foreach (CommandControl ctrl in panel.CommandControls)
        {
            if (string.Equals(ctrl.InternalName, button.InternalName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        panel.CommandControls.AddButton(button, UseLargeIcon: true);
    }

    private void OnExportSinglePart(NameValueMap context)
    {
        if (_inventorApp is null) return;

        IWin32Window owner = new WindowWrapper((IntPtr)_inventorApp.MainFrameHWND);

        try
        {
            if (_inventorApp.ActiveDocument is not PartDocument partDoc ||
                partDoc.ComponentDefinition is not SheetMetalComponentDefinition smDef)
            {
                MessageBox.Show(
                    owner,
                    "Please open a Sheet Metal part (.ipt) before exporting a flat pattern DXF.",
                    "Export Flat DXF",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            string partName = FlatPatternDxfExporter.GetCleanPartName(partDoc);
            double thicknessMm = FlatPatternDxfExporter.GetThicknessMm(smDef);
            string defaultDir = FlatPatternDxfExporter.GetDefaultOutputDirectory(partDoc);

            ExportSettings settings = ExportSettings.Load();
            using var dialog = new ExportDxfDialog(
                partName,
                thicknessMm,
                defaultDir,
                settings,
                rawPreviewProvider: (s, flip) => FlatPatternDxfExporter.ExportRawFlatPatternForPreview(partDoc, s, flip));

            if (dialog.ShowDialog(owner) != DialogResult.OK)
            {
                return;
            }

            settings = dialog.UpdatedSettings;
            settings.Save();

            string outputPath = dialog.OutputFilePath;
            DxfExportResult exportResult = FlatPatternDxfExporter.Export(partDoc, outputPath, settings, dialog.FlipBaseFace);
            DxfProcessResult stats = exportResult.ProcessResult;

            AddinLogger.LogExportSummary(partName, outputPath, stats);

            string warnings = stats.BuildWarningsSummary();
            string warnLine = string.IsNullOrEmpty(warnings) ? "" : $"\nFabrication Warnings: {warnings}";

            string summary = string.Format(
                CultureInfo.InvariantCulture,
                "DXF exported successfully!\n\n" +
                "File: {0}\n" +
                "Flat Size: {1:0.##} x {2:0.##} mm{3}\n" +
                "Thickness: {4:0.##} mm\n" +
                "Pierces: {5}   |   Cut Length: {6:0.#} mm\n" +
                "Bend Lines Found: {7}   |   Notches Cut: {8}\n" +
                "Closed Polylines: {9}   |   Gaps Closed: {10}   |   Skipped: {11}{12}",
                outputPath,
                stats.PartWidthMm,
                stats.PartHeightMm,
                stats.WasRotatedHorizontal ? " (rotated horizontal)" : "",
                thicknessMm,
                stats.PierceCount,
                stats.TotalCutLengthMm,
                stats.BendLinesFound,
                stats.NotchesCut,
                stats.PolylinesEmitted,
                stats.GapsClosed,
                stats.SkippedEndpoints,
                warnLine);

            MessageBox.Show(owner, summary, "Export Flat DXF", MessageBoxButtons.OK, MessageBoxIcon.Information);

            if (settings.OpenFolderAfterExport && System.IO.File.Exists(outputPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{outputPath}\"")
                {
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            AddinLogger.Error("Single-part DXF export failed.", ex);
            MessageBox.Show(
                owner,
                $"Failed to export flat pattern DXF:\n\n{ex.Message}",
                "Export Flat DXF - Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void OnBatchExportAssembly(NameValueMap context)
    {
        if (_inventorApp is null) return;

        IWin32Window owner = new WindowWrapper((IntPtr)_inventorApp.MainFrameHWND);

        try
        {
            if (_inventorApp.ActiveDocument is not AssemblyDocument asmDoc)
            {
                MessageBox.Show(
                    owner,
                    "Please open an Assembly (.iam) before running Batch Export Sheet Metal DXF.",
                    "Batch Export Sheet Metal DXF",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            List<AssemblySheetMetalItem> items = AssemblyBatchExporter.ScanAssembly(asmDoc);
            if (items.Count == 0)
            {
                MessageBox.Show(
                    owner,
                    "No active (non-suppressed, non-Reference) Sheet Metal parts were found in this assembly.",
                    "Batch Export Sheet Metal DXF",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            string defaultOutputFolder = AssemblyBatchExporter.GetDefaultBatchOutputDirectory(asmDoc);
            ExportSettings settings = ExportSettings.Load();

            using var dialog = new BatchExportDialog(asmDoc, items, defaultOutputFolder, settings);
            dialog.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            AddinLogger.Error("Assembly batch export failed.", ex);
            MessageBox.Show(
                owner,
                $"Batch export failed:\n\n{ex.Message}",
                "Batch Export Sheet Metal DXF - Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void OnGroupSheetMetalByThickness(NameValueMap context)
    {
        if (_inventorApp is null) return;

        IWin32Window owner = new WindowWrapper((IntPtr)_inventorApp.MainFrameHWND);

        try
        {
            AssemblyDocument? asmDoc = _inventorApp.ActiveEditDocument as AssemblyDocument
                ?? _inventorApp.ActiveDocument as AssemblyDocument;

            if (asmDoc is null)
            {
                MessageBox.Show(
                    owner,
                    "Please open an Assembly (.iam) to group Sheet Metal parts into thickness folders.",
                    "Group Sheet Metal by Thickness",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            BrowserOrganizeResult result = AssemblyBrowserOrganizer.GroupSheetMetalByThickness(_inventorApp, asmDoc);

            if (result.TotalSheetMetalFound == 0)
            {
                string extra = result.SkippedPatternCount > 0
                    ? $"\n({result.SkippedPatternCount} patterned Sheet Metal occurrence(s) belong to assembly patterns and remain under their pattern nodes.)"
                    : "";
                MessageBox.Show(
                    owner,
                    $"No top-level Sheet Metal parts were found in this assembly.{extra}",
                    "Group Sheet Metal by Thickness",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var lines = new List<string>();
            if (result.TotalMoved > 0)
            {
                lines.Add($"Organized {result.TotalMoved} Sheet Metal part(s) into {result.Groups.Count} Model Browser folder(s):");
            }
            else
            {
                lines.Add("All Sheet Metal parts are already organized in their thickness Bracket folders:");
            }

            lines.Add("");
            foreach (BrowserFolderGroupSummary g in result.Groups)
            {
                lines.Add($"  • {g.FolderName} ({g.TotalInGroup} part{(g.TotalInGroup == 1 ? "" : "s")})");
            }

            if (result.SkippedPatternCount > 0)
            {
                lines.Add("");
                lines.Add($"Note: {result.SkippedPatternCount} patterned occurrence(s) kept under their assembly pattern node.");
            }

            lines.Add("");
            lines.Add("Tip: Press Ctrl+Z in Inventor to undo this folder grouping.");

            MessageBox.Show(
                owner,
                string.Join("\n", lines),
                "Group Sheet Metal by Thickness",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AddinLogger.Error("Grouping Sheet Metal by thickness failed.", ex);
            MessageBox.Show(
                owner,
                $"Failed to group Sheet Metal parts by thickness:\n\n{ex.Message}",
                "Group Sheet Metal by Thickness - Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private sealed class WindowWrapper : IWin32Window
    {
        public IntPtr Handle { get; }
        public WindowWrapper(IntPtr handle) => Handle = handle;
    }
}
