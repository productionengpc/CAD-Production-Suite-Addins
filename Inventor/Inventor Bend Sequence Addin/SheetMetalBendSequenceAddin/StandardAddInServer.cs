using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Inventor;

namespace SheetMetalBendSequenceAddin;

/// <summary>
/// Autodesk Inventor 2025+ COM Add-in entry point for SheetMetalBendSequenceAddin.
/// Modeled on SheetMetalDxfAddin's StandardAddInServer.
/// </summary>
[ComVisible(true)]
[Guid("E4F82A19-7C3D-4B61-A5E2-9D1C8F304B72")]
public sealed class StandardAddInServer : ApplicationAddInServer
{
    public const string ClientId = "{E4F82A19-7C3D-4B61-A5E2-9D1C8F304B72}";

    private Inventor.Application? _inventorApp;
    private ButtonDefinition? _singleBendDrawingButton;
    private ButtonDefinition? _batchBendDrawingButton;
    private ButtonDefinition? _saveDrawingWithThicknessButton;
    private UserInterfaceEvents? _uiEvents;

    public void Activate(ApplicationAddInSite addInSiteObject, bool firstTime)
    {
        try
        {
            _inventorApp = addInSiteObject.Application;
            AddinLogger.Info($"Activating SheetMetalBendSequenceAddin v1.0.0 (firstTime={firstTime}, Inventor={_inventorApp.SoftwareVersion.DisplayName}).");

            ControlDefinitions controlDefs = _inventorApp.CommandManager.ControlDefinitions;

            object? singleSmallDisp = TryCreateIconDisp(() => PictureDispConverter.CreateBendSequenceIcon(16));
            object? singleLargeDisp = TryCreateIconDisp(() => PictureDispConverter.CreateBendSequenceIcon(32));
            object? batchSmallDisp = TryCreateIconDisp(() => PictureDispConverter.CreateBatchDrawingIcon(16));
            object? batchLargeDisp = TryCreateIconDisp(() => PictureDispConverter.CreateBatchDrawingIcon(32));

            _singleBendDrawingButton = controlDefs.AddButtonDefinition(
                "Bend Sequence\n& Drawing",
                "SheetMetalBendSequenceAddin:BendSequenceDrawingCmd",
                CommandTypesEnum.kNonShapeEditCmdType,
                ClientId,
                "Predict press-brake bend sequence for the active Sheet Metal part and generate a manufacturing drawing with all fonts in Barlow.",
                "Predict Bend Sequence & Generate Barlow Drawing",
                singleSmallDisp ?? Type.Missing,
                singleLargeDisp ?? Type.Missing,
                ButtonDisplayEnum.kAlwaysDisplayText);

            _batchBendDrawingButton = controlDefs.AddButtonDefinition(
                "Batch Bend\nDrawings",
                "SheetMetalBendSequenceAddin:BatchBendDrawingsCmd",
                CommandTypesEnum.kNonShapeEditCmdType,
                ClientId,
                "Predict bend sequences and generate Barlow manufacturing drawings for all Sheet Metal parts in the active assembly.",
                "Batch Bend Sequence & Drawings",
                batchSmallDisp ?? Type.Missing,
                batchLargeDisp ?? Type.Missing,
                ButtonDisplayEnum.kAlwaysDisplayText);

            _saveDrawingWithThicknessButton = controlDefs.AddButtonDefinition(
                "Save Drawing\n& PDF",
                "SheetMetalBendSequenceAddin:SaveDrawingWithThicknessCmd",
                CommandTypesEnum.kFileOperationsCmdType,
                ClientId,
                "Save the reviewed drawing with sheet thickness before or after the name, choose location/rename, and optionally export PDF.",
                "Save Drawing & PDF (With Thickness Name)",
                singleSmallDisp ?? Type.Missing,
                singleLargeDisp ?? Type.Missing,
                ButtonDisplayEnum.kAlwaysDisplayText);

            _singleBendDrawingButton.OnExecute += OnSinglePartBendSequence;
            _batchBendDrawingButton.OnExecute += OnBatchAssemblyBendDrawings;
            _saveDrawingWithThicknessButton.OnExecute += OnSaveActiveDrawingWithThickness;

            _uiEvents = _inventorApp.UserInterfaceManager.UserInterfaceEvents;
            _uiEvents.OnResetRibbonInterface += OnResetRibbonInterface;

            AddButtonsToRibbons();
            AddinLogger.Info("SheetMetalBendSequenceAddin activated successfully.");
        }
        catch (Exception ex)
        {
            AddinLogger.Error("Failed to activate SheetMetalBendSequenceAddin.", ex);
            MessageBox.Show(
                $"SheetMetalBendSequenceAddin failed to activate:\n{ex.Message}",
                "SheetMetalBendSequenceAddin",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    public void Deactivate()
    {
        try
        {
            if (_singleBendDrawingButton is not null)
            {
                _singleBendDrawingButton.OnExecute -= OnSinglePartBendSequence;
                Marshal.ReleaseComObject(_singleBendDrawingButton);
                _singleBendDrawingButton = null;
            }

            if (_batchBendDrawingButton is not null)
            {
                _batchBendDrawingButton.OnExecute -= OnBatchAssemblyBendDrawings;
                Marshal.ReleaseComObject(_batchBendDrawingButton);
                _batchBendDrawingButton = null;
            }

            if (_saveDrawingWithThicknessButton is not null)
            {
                _saveDrawingWithThicknessButton.OnExecute -= OnSaveActiveDrawingWithThickness;
                Marshal.ReleaseComObject(_saveDrawingWithThicknessButton);
                _saveDrawingWithThicknessButton = null;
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

            AddinLogger.Info("SheetMetalBendSequenceAddin deactivated.");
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

        if (_singleBendDrawingButton is not null)
        {
            Ribbon? partRibbon = TryGetRibbon(uiMgr, "Part");
            if (partRibbon is not null)
            {
                string[] partTabs = { "id_TabSheetMetal", "id_TabFlatPattern", "id_TabTools" };
                foreach (string tabId in partTabs)
                {
                    AddButtonToTab(
                        partRibbon,
                        tabId,
                        $"SheetMetalBendSequenceAddin:PartPanel:{tabId}",
                        "Bend Sequence",
                        _singleBendDrawingButton);
                }
            }
        }

        if (_batchBendDrawingButton is not null)
        {
            Ribbon? asmRibbon = TryGetRibbon(uiMgr, "Assembly");
            if (asmRibbon is not null)
            {
                string[] asmTabs = { "id_TabAssemble", "id_TabTools" };
                foreach (string tabId in asmTabs)
                {
                    AddButtonToTab(
                        asmRibbon,
                        tabId,
                        $"SheetMetalBendSequenceAddin:AsmPanel:{tabId}",
                        "Bend Sequence",
                        _batchBendDrawingButton);
                }
            }
        }

        if (_saveDrawingWithThicknessButton is not null)
        {
            Ribbon? dwgRibbon = TryGetRibbon(uiMgr, "Drawing");
            if (dwgRibbon is not null)
            {
                string[] dwgTabs = { "id_TabPlaceViews", "id_TabAnnotate", "id_TabTools" };
                foreach (string tabId in dwgTabs)
                {
                    AddButtonToTab(
                        dwgRibbon,
                        tabId,
                        $"SheetMetalBendSequenceAddin:DwgPanel:{tabId}",
                        "Bend Sequence",
                        _saveDrawingWithThicknessButton);
                }
            }
        }
    }

    private static Ribbon? TryGetRibbon(UserInterfaceManager uiMgr, string ribbonName)
    {
        try { return uiMgr.Ribbons[ribbonName]; }
        catch { return null; }
    }

    private static void AddButtonToTab(
        Ribbon ribbon,
        string tabInternalName,
        string panelInternalName,
        string panelDisplayName,
        ButtonDefinition button)
    {
        RibbonTab? tab;
        try { tab = ribbon.RibbonTabs[tabInternalName]; }
        catch { return; }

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

    private void OnSinglePartBendSequence(NameValueMap context)
    {
        if (_inventorApp is null) return;

        IWin32Window owner = new WindowWrapper((IntPtr)_inventorApp.MainFrameHWND);

        try
        {
            if (_inventorApp.ActiveDocument is not PartDocument partDoc ||
                partDoc.ComponentDefinition is not SheetMetalComponentDefinition)
            {
                MessageBox.Show(
                    owner,
                    "Please open a Sheet Metal part (.ipt) before running Bend Sequence & Drawing.",
                    "Bend Sequence & Drawing",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            BendSequenceSettings settings = BendSequenceSettings.Load();
            PartBendAnalysis analysis = SheetMetalBendAnalyzer.AnalyzePart(partDoc);
            BendSequencePlan initialPlan = BendSequencePredictor.Predict(analysis, settings);

            string defaultDir = SheetMetalBendAnalyzer.GetDefaultOutputDirectory(partDoc);
            List<string> templates = ManufacturingDrawingGenerator.DiscoverDrawingTemplates(_inventorApp);

            using var dialog = new BendSequenceDialog(analysis, initialPlan, defaultDir, templates, settings);
            if (dialog.ShowDialog(owner) != DialogResult.OK || dialog.ChosenAction == BendDialogAction.Cancel)
            {
                return;
            }

            settings = dialog.UpdatedSettings;
            settings.Save();
            BendSequencePlan finalPlan = dialog.FinalPlan;

            if (dialog.ChosenAction == BendDialogAction.ApplyBendOrderOnly)
            {
                bool ok = SheetMetalBendAnalyzer.ApplyBendSequenceToPart(partDoc, finalPlan);
                AddinLogger.LogBendPlanSummary(analysis.PartName, finalPlan);

                MessageBox.Show(
                    owner,
                    ok
                        ? $"Bend sequence ({finalPlan.Steps.Count} bends across {finalPlan.TotalOperationSteps} press-brake steps) applied to '{analysis.PartName}' Flat Pattern!"
                        : "Could not apply bend order to the part (ensure the part is not read-only and contains bends).",
                    "Bend Sequence Applied",
                    MessageBoxButtons.OK,
                    ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                return;
            }

            // Generate full manufacturing drawing in Barlow font + apply bend order
            string outputIdw = dialog.OutputDrawingPath;
            DrawingGenerationResult result = ManufacturingDrawingGenerator.Generate(
                _inventorApp,
                partDoc,
                finalPlan,
                settings,
                outputIdw);

            AddinLogger.LogBendPlanSummary(analysis.PartName, finalPlan, result.DrawingPath);

            string pdfLine = string.IsNullOrEmpty(result.PdfPath) ? "" : $"\nPDF Exported: {result.PdfPath}";
            string htmlLine = string.IsNullOrEmpty(result.HtmlSetupSheetPath) ? "" : $"\nHTML Setup Sheet: {result.HtmlSetupSheetPath}";
            string warnLine = result.Warnings.Count == 0
                ? ""
                : "\n\nNotes:\n- " + string.Join("\n- ", result.Warnings);

            string statusHeader = string.IsNullOrEmpty(result.DrawingPath)
                ? "Manufacturing drawing opened UNSAVED in Inventor for your review!\nCheck the views/dimensions, then press Ctrl+S or click 'Save Drawing & PDF' on the Drawing ribbon to choose location & rename."
                : "Manufacturing drawing generated and saved successfully!";

            string summary = string.Format(
                CultureInfo.InvariantCulture,
                "{0}\n\n" +
                "Drawing: {1}{2}{3}\n" +
                "Sheet Size: {4}   |   Sheets: {5}   |   Font Enforced: {6} ({7} styles updated)\n" +
                "Bend Sequence: {8} bends in {9} press-brake step(s)   |   V-Die: V{10:0.#}   |   Max Force: {11:0.#}t\n" +
                "Bend Order Written to .ipt: {12}\n" +
                "Views: {13}   |   Bend IDs: {14}   |   Hole Callouts: {15}   |   Dimensions: {16}   |   Centermarks: {17}{18}",
                statusHeader,
                string.IsNullOrEmpty(result.DrawingPath) ? "(Unsaved — Open in Inventor for Review)" : result.DrawingPath,
                pdfLine,
                htmlLine,
                result.SheetSizeLabel,
                result.Sheet2Created ? "2 (Mfg + Step-by-Step Guide)" : "1",
                result.AppliedFont,
                result.TextStylesConvertedToBarlow,
                finalPlan.Steps.Count,
                finalPlan.TotalOperationSteps,
                finalPlan.RecommendedPrimaryVDieMm,
                finalPlan.MaxStepTonnageMetricTons,
                result.BendOrderWrittenToPart ? "Yes" : "No",
                result.ViewsCreated,
                result.BendNotesCreated,
                result.HoleCalloutsCreated,
                result.DimensionsCreated,
                result.CentermarksCreated,
                warnLine);

            MessageBox.Show(owner, summary, "Bend Sequence & Barlow Drawing", MessageBoxButtons.OK, MessageBoxIcon.Information);

            if (settings.OpenOutputFolderAfterGeneration && !string.IsNullOrEmpty(result.DrawingPath) && System.IO.File.Exists(result.DrawingPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{result.DrawingPath}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            AddinLogger.Error("Single-part Bend Sequence & Drawing failed.", ex);
            MessageBox.Show(
                owner,
                $"Bend Sequence & Drawing failed:\n\n{ex.Message}",
                "Bend Sequence & Drawing - Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void OnBatchAssemblyBendDrawings(NameValueMap context)
    {
        if (_inventorApp is null) return;

        IWin32Window owner = new WindowWrapper((IntPtr)_inventorApp.MainFrameHWND);

        try
        {
            if (_inventorApp.ActiveDocument is not AssemblyDocument asmDoc)
            {
                MessageBox.Show(
                    owner,
                    "Please open an Assembly (.iam) before running Batch Bend Drawings.",
                    "Batch Bend Drawings",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            List<AssemblyBendPartItem> items = AssemblyBendBatchProcessor.ScanAssembly(asmDoc);
            if (items.Count == 0)
            {
                MessageBox.Show(
                    owner,
                    "No active (non-suppressed, non-Reference) Sheet Metal parts were found in this assembly.",
                    "Batch Bend Drawings",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            string asmName = AssemblyBendBatchProcessor.GetCleanAssemblyName(asmDoc);
            string defaultOutDir = AssemblyBendBatchProcessor.GetDefaultBatchOutputDirectory(asmDoc);
            List<string> templates = ManufacturingDrawingGenerator.DiscoverDrawingTemplates(_inventorApp);
            BendSequenceSettings settings = BendSequenceSettings.Load();

            using var dialog = new AssemblyBatchDrawingDialog(_inventorApp, asmName, items, defaultOutDir, templates, settings);
            dialog.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            AddinLogger.Error("Batch Assembly Bend Drawings failed.", ex);
            MessageBox.Show(
                owner,
                $"Batch Bend Drawings failed:\n\n{ex.Message}",
                "Batch Bend Drawings - Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void OnSaveActiveDrawingWithThickness(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = new WindowWrapper((IntPtr)_inventorApp.MainFrameHWND);

        try
        {
            if (_inventorApp.ActiveDocument is not DrawingDocument drawingDoc)
            {
                MessageBox.Show(owner, "Please open a Drawing (.idw) first.", "Save Drawing & PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            BendSequenceSettings settings = BendSequenceSettings.Load();

            // Recover suggested base name, thickness, and folder from custom iProperties or referenced Sheet Metal part
            string baseName = "";
            double thicknessMm = 0.0;
            string initialDir = "";

            try
            {
                PropertySet custom = drawingDoc.PropertySets["Inventor User Defined Properties"];
                try { baseName = custom["SuggestedBaseName"].Value?.ToString() ?? ""; } catch { }
                try
                {
                    string? ts = custom["SuggestedThicknessMm"].Value?.ToString();
                    if (!string.IsNullOrWhiteSpace(ts))
                        double.TryParse(ts, NumberStyles.Float, CultureInfo.InvariantCulture, out thicknessMm);
                }
                catch { }
                try { initialDir = custom["SuggestedOutputDir"].Value?.ToString() ?? ""; } catch { }
            }
            catch { }

            if (thicknessMm <= 0 || string.IsNullOrWhiteSpace(baseName))
            {
                try
                {
                    foreach (Document refDoc in drawingDoc.AllReferencedDocuments)
                    {
                        if (refDoc is PartDocument pd && pd.ComponentDefinition is SheetMetalComponentDefinition sm)
                        {
                            if (thicknessMm <= 0) thicknessMm = SheetMetalBendAnalyzer.GetThicknessMm(sm);
                            if (string.IsNullOrWhiteSpace(baseName)) baseName = SheetMetalBendAnalyzer.GetCleanPartName(pd);
                            if (string.IsNullOrWhiteSpace(initialDir)) initialDir = SheetMetalBendAnalyzer.GetDefaultOutputDirectory(pd);
                            break;
                        }
                    }
                }
                catch { }
            }

            if (string.IsNullOrWhiteSpace(baseName))
            {
                baseName = !string.IsNullOrWhiteSpace(drawingDoc.FullFileName)
                    ? System.IO.Path.GetFileNameWithoutExtension(drawingDoc.FullFileName)
                    : System.IO.Path.GetFileNameWithoutExtension(drawingDoc.DisplayName);
            }
            if (string.IsNullOrWhiteSpace(initialDir) || !Directory.Exists(initialDir))
            {
                initialDir = !string.IsNullOrWhiteSpace(drawingDoc.FullFileName)
                    ? (System.IO.Path.GetDirectoryName(drawingDoc.FullFileName) ?? System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments))
                    : System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);
            }

            using var dlg = new SaveDrawingDialog(baseName, thicknessMm, initialDir, settings);
            if (dlg.ShowDialog(owner) != DialogResult.OK) return;

            settings.AppendThicknessToFilename = dlg.IncludeThickness;
            settings.ThicknessPosition = dlg.ThicknessPosition;
            settings.ExportPdfAlongsideDrawing = dlg.ExportPdf;
            settings.OpenOutputFolderAfterGeneration = dlg.OpenFolderAfterSave;
            settings.Save();

            string saveIdw = dlg.FinalIdwPath;
            string? outDir = System.IO.Path.GetDirectoryName(saveIdw);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

            drawingDoc.SaveAs(saveIdw, SaveCopyAs: false);

            string pdfInfo = "";
            if (dlg.ExportPdf)
            {
                string pdfPath = System.IO.Path.ChangeExtension(saveIdw, ".pdf");
                if (ManufacturingDrawingGenerator.TryExportPdf(_inventorApp, drawingDoc, pdfPath, out string? pdfErr))
                {
                    pdfInfo = $"\nPDF: {pdfPath}";
                }
                else if (!string.IsNullOrEmpty(pdfErr))
                {
                    pdfInfo = $"\nPDF skipped: {pdfErr}";
                }
            }

            MessageBox.Show(owner, $"Drawing saved successfully!\n\nFile: {saveIdw}{pdfInfo}", "Save Drawing & PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);

            if (dlg.OpenFolderAfterSave && System.IO.File.Exists(saveIdw))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{saveIdw}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            AddinLogger.Error("Save Drawing & PDF failed.", ex);
            MessageBox.Show(owner, $"Failed to save drawing:\n\n{ex.Message}", "Save Drawing & PDF - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private sealed class WindowWrapper : IWin32Window
    {
        public IntPtr Handle { get; }
        public WindowWrapper(IntPtr handle) => Handle = handle;
    }
}
