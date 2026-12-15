using System.Globalization;
using System.Text;
using Inventor;

namespace SheetMetalBendSequenceAddin;

public sealed class AssemblyBendPartItem
{
    public string UniqueKey { get; init; } = "";
    public string PartName { get; init; } = "";
    public double ThicknessMm { get; init; }
    public string Material { get; init; } = "";
    public int Quantity { get; set; }
    public PartDocument PartDocument { get; init; } = null!;
    public BendSequencePlan? CachedPlan { get; set; }
}

public sealed class BatchDrawingItemResult
{
    public AssemblyBendPartItem Item { get; init; } = null!;
    public bool Success { get; init; }
    public string Status { get; init; } = "";
    public string DrawingPath { get; init; } = "";
    public string PdfPath { get; init; } = "";
    public string SheetName { get; init; } = "";
    public int BendCount { get; init; }
    public int OpSteps { get; init; }
    public double MaxTonnage { get; init; }
}

/// <summary>
/// Scans an Inventor Assembly (.iam) for unique Sheet Metal parts and batch-predicts bend sequences
/// + generates GD&amp;T-compliant Barlow manufacturing drawings.
/// Supports grouping all parts of the same sheet thickness into a SINGLE multi-sheet .idw (+ multi-page .pdf)
/// where each part gets its own sheet and per-sheet Title Block (Part Name, BOM Qty, Thickness, Scale, Made By, Confidentiality).
/// </summary>
public static class AssemblyBendBatchProcessor
{
    public static List<AssemblyBendPartItem> ScanAssembly(AssemblyDocument asmDoc)
    {
        var map = new Dictionary<string, AssemblyBendPartItem>(StringComparer.OrdinalIgnoreCase);
        TraverseOccurrences(asmDoc.ComponentDefinition.Occurrences, map);

        return map.Values
            .OrderBy(i => i.ThicknessMm)
            .ThenBy(i => i.PartName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string GetCleanAssemblyName(AssemblyDocument asmDoc)
    {
        string raw = !string.IsNullOrWhiteSpace(asmDoc.FullFileName)
            ? System.IO.Path.GetFileNameWithoutExtension(asmDoc.FullFileName)
            : System.IO.Path.GetFileNameWithoutExtension(asmDoc.DisplayName);
        return SheetMetalBendAnalyzer.SanitizeFileName(string.IsNullOrWhiteSpace(raw) ? "Assembly" : raw);
    }

    public static string GetDefaultBatchOutputDirectory(AssemblyDocument asmDoc)
    {
        string baseDir = !string.IsNullOrWhiteSpace(asmDoc.FullFileName)
            ? (System.IO.Path.GetDirectoryName(asmDoc.FullFileName) ?? System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments))
            : System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);

        return System.IO.Path.Combine(baseDir, $"{GetCleanAssemblyName(asmDoc)}_BendDrawings");
    }

    public static string FormatThicknessGroupKey(double thicknessMm) =>
        string.Format(CultureInfo.InvariantCulture, "{0:0.##}mm", Math.Round(thicknessMm, 2));

    /// <summary>
    /// Pure helper to group parts by sheet thickness (used by both batch execution and unit tests).
    /// </summary>
    public static List<(string ThicknessTag, double ThicknessMm, List<T> Items)> GroupItemsByThickness<T>(
        IEnumerable<T> items,
        Func<T, double> thicknessSelector)
    {
        return items
            .GroupBy(x => FormatThicknessGroupKey(thicknessSelector(x)), StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => thicknessSelector(g.First()))
            .Select(g => (g.Key, Math.Round(thicknessSelector(g.First()), 2), g.ToList()))
            .ToList();
    }

    public static List<BatchDrawingItemResult> RunBatch(
        Inventor.Application inventorApp,
        string assemblyName,
        List<AssemblyBendPartItem> selectedItems,
        string outputRootDir,
        BendSequenceSettings settings,
        Action<int, int, string>? progressCallback = null)
    {
        BendSequenceSettings batchSettings = settings.Clone();
        if (batchSettings.SaveDrawingAutomatically && !string.IsNullOrWhiteSpace(outputRootDir))
        {
            Directory.CreateDirectory(outputRootDir);
        }

        // When NOT auto-saving, keep every generated drawing OPEN & UNSAVED in Inventor so the user can review first!
        batchSettings.KeepDrawingOpenInInventor = !batchSettings.SaveDrawingAutomatically;

        List<BatchDrawingItemResult> results = batchSettings.GroupBatchByThicknessMultiSheet
            ? RunGroupedMultiSheetBatch(inventorApp, assemblyName, selectedItems, outputRootDir, batchSettings, progressCallback)
            : RunPerPartSeparateFilesBatch(inventorApp, selectedItems, outputRootDir, batchSettings, progressCallback);

        if (batchSettings.SaveDrawingAutomatically && !string.IsNullOrWhiteSpace(outputRootDir))
        {
            WriteCsvSummary(outputRootDir, results);
        }
        return results;
    }

    /// <summary>
    /// Groups all selected Sheet Metal parts of the SAME sheet thickness into ONE multi-sheet .idw file
    /// (e.g., "2mm_FrontFrame_BendDrawings.idw"), placing each part on its own dedicated sheet!
    /// </summary>
    private static List<BatchDrawingItemResult> RunGroupedMultiSheetBatch(
        Inventor.Application inventorApp,
        string assemblyName,
        List<AssemblyBendPartItem> selectedItems,
        string outputRootDir,
        BendSequenceSettings batchSettings,
        Action<int, int, string>? progressCallback)
    {
        // Map item -> result so returned list preserves exact input order for UI DataGridView rows
        var resultByItem = new Dictionary<AssemblyBendPartItem, BatchDrawingItemResult>();
        var groups = GroupItemsByThickness(selectedItems, i => i.ThicknessMm);
        string cleanAsm = SheetMetalBendAnalyzer.SanitizeFileName(string.IsNullOrWhiteSpace(assemblyName) ? "SheetMetal" : assemblyName);

        int processedCount = 0;
        int totalCount = selectedItems.Count;

        foreach (var (thickTag, thickMm, groupItems) in groups)
        {
            string baseGroupName = $"{cleanAsm}_BendDrawings";
            string idwFileName = ManufacturingDrawingGenerator.BuildDrawingFileName(
                baseGroupName,
                thickMm,
                batchSettings.AppendThicknessToFilename,
                batchSettings.ThicknessPosition,
                ".idw");
            string displayNameNoExt = System.IO.Path.GetFileNameWithoutExtension(idwFileName);
            string idwPath = System.IO.Path.Combine(outputRootDir, idwFileName);
            string pdfPath = System.IO.Path.ChangeExtension(idwPath, ".pdf");

            var docWarnings = new List<string>();
            string fontName = ManufacturingDrawingGenerator.ResolveFontName(batchSettings, docWarnings);

            DrawingDocument? groupDoc = null;
            bool shouldCloseDoc = batchSettings.SaveDrawingAutomatically;
            try
            {
                groupDoc = ManufacturingDrawingGenerator.CreateDrawingDocument(
                    inventorApp, batchSettings, fontName, out BarlowStyleSet barlowStyles,
                    visibleOverride: !batchSettings.SaveDrawingAutomatically);

                Sheet sheet1 = groupDoc.ActiveSheet;
                int sheetIndex = 0;
                var groupSuccessItems = new List<(AssemblyBendPartItem Item, BendSequencePlan Plan, string SheetName)>();

                foreach (AssemblyBendPartItem item in groupItems)
                {
                    processedCount++;
                    progressCallback?.Invoke(processedCount, totalCount, $"[{thickTag}] Sheet {sheetIndex + 1}/{groupItems.Count}: {item.PartName}...");

                    try
                    {
                        BendSequencePlan plan = item.CachedPlan ??
                            BendSequencePredictor.Predict(SheetMetalBendAnalyzer.AnalyzePart(item.PartDocument), batchSettings);
                        item.CachedPlan = plan;

                        if (batchSettings.WriteBendOrderToPart && plan.Steps.Count > 0)
                        {
                            SheetMetalBendAnalyzer.ApplyBendSequenceToPart(item.PartDocument, plan);
                        }

                        PreferredSheetSize resolvedSize = DrawingLayoutCalculator.ResolveSheetSize(
                            batchSettings.SheetSize, plan.Part, plan.Steps.Count);

                        Sheet targetSheet = sheetIndex == 0
                            ? sheet1
                            : ManufacturingDrawingGenerator.AddBlankSheet(groupDoc, sheet1, resolvedSize, item.PartName);

                        var partWarnings = new List<string>();
                        ManufacturingDrawingGenerator.PopulatePartOnSheet(
                            inventorApp,
                            groupDoc,
                            targetSheet,
                            item.PartDocument,
                            plan,
                            batchSettings,
                            barlowStyles,
                            fontName,
                            resolvedSize,
                            quantity: Math.Max(1, item.Quantity),
                            sheetLabel: item.PartName,
                            allowStepByStepSheet2: false, // 1 clean manufacturing sheet per part in multi-sheet workbook
                            warnings: partWarnings);

                        groupSuccessItems.Add((item, plan, targetSheet.Name));
                        AddinLogger.LogBendPlanSummary(item.PartName, plan, $"{idwPath} [{targetSheet.Name}]");
                        sheetIndex++;
                    }
                    catch (Exception ex)
                    {
                        AddinLogger.Error($"Batch multi-sheet failed for '{item.PartName}'.", ex);
                        resultByItem[item] = new BatchDrawingItemResult
                        {
                            Item = item,
                            Success = false,
                            Status = $"Error: {ex.Message}"
                        };
                    }
                }

                // Finalize multi-sheet document: refresh "Sheet X / N", enforce Barlow on every sheet, save .idw + multi-page .pdf
                if (groupSuccessItems.Count > 0)
                {
                    if (batchSettings.UseCustomBarlowTitleBlock)
                    {
                        BarlowTitleBlockBuilder.RefreshSheetNumbers(groupDoc);
                    }
                    if (batchSettings.EnforceBarlowFontEverywhere)
                    {
                        foreach (Sheet s in groupDoc.Sheets)
                        {
                            BarlowFontEnforcer.EnforceSheetEntitiesBarlow(s, barlowStyles, fontName);
                        }
                    }

                    ManufacturingDrawingGenerator.ApplySuggestedSaveMetadata(
                        groupDoc, displayNameNoExt, baseGroupName, thickMm, outputRootDir);

                    try { sheet1.Activate(); } catch { }
                    try { groupDoc.Update2(AcceptErrorsAndContinue: true); } catch { }

                    string savedIdw = "";
                    string exportedPdf = "";
                    if (batchSettings.SaveDrawingAutomatically)
                    {
                        groupDoc.SaveAs(idwPath, SaveCopyAs: false);
                        savedIdw = idwPath;
                        if (batchSettings.ExportPdfAlongsideDrawing)
                        {
                            if (ManufacturingDrawingGenerator.TryExportPdf(inventorApp, groupDoc, pdfPath, out _))
                            {
                                exportedPdf = pdfPath;
                            }
                        }
                    }
                    else
                    {
                        try { groupDoc.Activate(); } catch { }
                    }

                    for (int k = 0; k < groupSuccessItems.Count; k++)
                    {
                        var (item, plan, sName) = groupSuccessItems[k];
                        resultByItem[item] = new BatchDrawingItemResult
                        {
                            Item = item,
                            Success = true,
                            Status = batchSettings.SaveDrawingAutomatically
                                ? $"Saved ({thickTag} Sheet {k + 1}/{groupSuccessItems.Count})"
                                : $"Open for review ({thickTag} Sheet {k + 1}/{groupSuccessItems.Count})",
                            DrawingPath = savedIdw,
                            PdfPath = exportedPdf,
                            SheetName = sName,
                            BendCount = plan.Steps.Count,
                            OpSteps = plan.TotalOperationSteps,
                            MaxTonnage = plan.MaxStepTonnageMetricTons
                        };
                    }
                }
            }
            catch (Exception ex)
            {
                AddinLogger.Error($"Thickness group '{thickTag}' drawing creation failed.", ex);
                foreach (AssemblyBendPartItem item in groupItems)
                {
                    if (!resultByItem.ContainsKey(item))
                    {
                        resultByItem[item] = new BatchDrawingItemResult
                        {
                            Item = item,
                            Success = false,
                            Status = $"Group Error: {ex.Message}"
                        };
                    }
                }
            }
            finally
            {
                if (groupDoc is not null && shouldCloseDoc)
                {
                    try { groupDoc.Close(SkipSave: true); } catch { }
                }
            }
        }

        return selectedItems.Select(i => resultByItem[i]).ToList();
    }

    private static List<BatchDrawingItemResult> RunPerPartSeparateFilesBatch(
        Inventor.Application inventorApp,
        List<AssemblyBendPartItem> selectedItems,
        string outputRootDir,
        BendSequenceSettings batchSettings,
        Action<int, int, string>? progressCallback)
    {
        var results = new List<BatchDrawingItemResult>();

        for (int i = 0; i < selectedItems.Count; i++)
        {
            AssemblyBendPartItem item = selectedItems[i];
            progressCallback?.Invoke(i + 1, selectedItems.Count, $"Processing {item.PartName}...");

            try
            {
                BendSequencePlan plan = item.CachedPlan ??
                    BendSequencePredictor.Predict(SheetMetalBendAnalyzer.AnalyzePart(item.PartDocument), batchSettings);
                item.CachedPlan = plan;

                BendSequenceSettings partSettings = batchSettings.Clone();
                partSettings.PartQuantity = Math.Max(1, item.Quantity);

                string idwName = ManufacturingDrawingGenerator.BuildDrawingFileName(
                    item.PartName,
                    item.ThicknessMm,
                    batchSettings.AppendThicknessToFilename,
                    batchSettings.ThicknessPosition,
                    ".idw");
                string idwPath = System.IO.Path.Combine(outputRootDir, idwName);

                DrawingGenerationResult gen = ManufacturingDrawingGenerator.Generate(
                    inventorApp, item.PartDocument, plan, partSettings, idwPath);

                AddinLogger.LogBendPlanSummary(item.PartName, plan, gen.DrawingPath);

                results.Add(new BatchDrawingItemResult
                {
                    Item = item,
                    Success = gen.Success,
                    Status = batchSettings.SaveDrawingAutomatically
                        ? (gen.Warnings.Count > 0 ? $"Saved ({gen.Warnings.Count} note(s))" : "Saved")
                        : "Open for review",
                    DrawingPath = gen.DrawingPath,
                    PdfPath = gen.PdfPath,
                    SheetName = item.PartName,
                    BendCount = plan.Steps.Count,
                    OpSteps = plan.TotalOperationSteps,
                    MaxTonnage = plan.MaxStepTonnageMetricTons
                });
            }
            catch (Exception ex)
            {
                AddinLogger.Error($"Batch drawing failed for '{item.PartName}'.", ex);
                results.Add(new BatchDrawingItemResult
                {
                    Item = item,
                    Success = false,
                    Status = $"Error: {ex.Message}"
                });
            }
        }

        return results;
    }

    private static void WriteCsvSummary(string outputRootDir, List<BatchDrawingItemResult> results)
    {
        try
        {
            string csvPath = System.IO.Path.Combine(outputRootDir, "BendSequence_Summary.csv");
            var sb = new StringBuilder();
            sb.AppendLine("PartName,Material,Thickness_mm,Qty,Bends,OpSteps,MaxTonnage_Tons,Status,DrawingFile,SheetName,PdfFile");
            foreach (BatchDrawingItemResult r in results)
            {
                sb.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "\"{0}\",\"{1}\",{2:0.###},{3},{4},{5},{6:0.#},\"{7}\",\"{8}\",\"{9}\",\"{10}\"",
                    r.Item.PartName.Replace("\"", "\"\""),
                    r.Item.Material.Replace("\"", "\"\""),
                    r.Item.ThicknessMm,
                    r.Item.Quantity,
                    r.BendCount,
                    r.OpSteps,
                    r.MaxTonnage,
                    r.Status.Replace("\"", "\"\""),
                    System.IO.Path.GetFileName(r.DrawingPath),
                    r.SheetName.Replace("\"", "\"\""),
                    System.IO.Path.GetFileName(r.PdfPath)));
            }
            System.IO.File.WriteAllText(csvPath, sb.ToString(), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            AddinLogger.Warn($"Could not write BendSequence_Summary.csv: {ex.Message}");
        }
    }

    private static void TraverseOccurrences(ComponentOccurrences occurrences, Dictionary<string, AssemblyBendPartItem> map)
    {
        foreach (ComponentOccurrence occ in occurrences) ProcessOccurrence(occ, map);
    }

    private static void TraverseSubOccurrences(ComponentOccurrencesEnumerator occurrences, Dictionary<string, AssemblyBendPartItem> map)
    {
        foreach (ComponentOccurrence occ in occurrences) ProcessOccurrence(occ, map);
    }

    private static void ProcessOccurrence(ComponentOccurrence occ, Dictionary<string, AssemblyBendPartItem> map)
    {
        try
        {
            if (occ.Suppressed) return;
            if (occ.BOMStructure == BOMStructureEnum.kReferenceBOMStructure) return;

            ComponentDefinition def = occ.Definition;
            if (def is null) return;

            try
            {
                if (def.BOMStructure == BOMStructureEnum.kReferenceBOMStructure) return;
            }
            catch { }

            if (occ.DefinitionDocumentType == DocumentTypeEnum.kAssemblyDocumentObject)
            {
                if (occ.SubOccurrences is not null && occ.SubOccurrences.Count > 0)
                {
                    TraverseSubOccurrences(occ.SubOccurrences, map);
                }
                return;
            }

            if (occ.DefinitionDocumentType == DocumentTypeEnum.kPartDocumentObject &&
                def is SheetMetalComponentDefinition smDef &&
                def.Document is PartDocument partDoc)
            {
                string key = !string.IsNullOrWhiteSpace(partDoc.FullFileName)
                    ? partDoc.FullFileName
                    : partDoc.DisplayName;

                if (map.TryGetValue(key, out AssemblyBendPartItem? existing))
                {
                    existing.Quantity++;
                }
                else
                {
                    map[key] = new AssemblyBendPartItem
                    {
                        UniqueKey = key,
                        PartName = SheetMetalBendAnalyzer.GetCleanPartName(partDoc),
                        ThicknessMm = SheetMetalBendAnalyzer.GetThicknessMm(smDef),
                        Material = SheetMetalBendAnalyzer.GetMaterialName(partDoc, smDef),
                        Quantity = 1,
                        PartDocument = partDoc
                    };
                }
            }
        }
        catch (Exception ex)
        {
            AddinLogger.Warn($"Skipped assembly occurrence during scan: {ex.Message}");
        }
    }
}
