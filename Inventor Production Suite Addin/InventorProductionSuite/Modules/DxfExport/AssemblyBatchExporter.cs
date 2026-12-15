using System.Globalization;
using System.Text;
using Inventor;

namespace SheetMetalDxfAddin;

public sealed class AssemblySheetMetalItem
{
    public string UniqueKey { get; init; } = "";
    public string PartName { get; init; } = "";
    public double ThicknessMm { get; init; }
    public string Material { get; init; } = "";
    public int Quantity { get; set; }
    public PartDocument PartDocument { get; init; } = null!;
}

public sealed class BatchExportItemResult
{
    public AssemblySheetMetalItem Item { get; init; } = null!;
    public bool Success { get; init; }
    public string Status { get; init; } = "";
    public string OutputPath { get; init; } = "";
    public DxfProcessResult? ProcessResult { get; init; }
}

public sealed class BatchExportSummary
{
    public List<BatchExportItemResult> Results { get; } = new();
    public string CsvSummaryPath { get; set; } = "";
    public int SucceededCount => Results.Count(r => r.Success);
    public int FailedCount => Results.Count(r => !r.Success);
    public int TotalNotchesCut => Results.Where(r => r.Success && r.ProcessResult is not null).Sum(r => r.ProcessResult!.NotchesCut);
    public int TotalGapsClosed => Results.Where(r => r.Success && r.ProcessResult is not null).Sum(r => r.ProcessResult!.GapsClosed);
}

/// <summary>
/// Recursively scans an Inventor assembly for unique Sheet Metal parts and batch exports them to DXF + CSV summary.
/// </summary>
public static class AssemblyBatchExporter
{
    public static List<AssemblySheetMetalItem> ScanAssembly(AssemblyDocument asmDoc)
    {
        var map = new Dictionary<string, AssemblySheetMetalItem>(StringComparer.OrdinalIgnoreCase);
        TraverseOccurrences(asmDoc.ComponentDefinition.Occurrences, map);

        return map.Values
            .OrderBy(i => i.ThicknessMm)
            .ThenBy(i => i.PartName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void TraverseOccurrences(
        ComponentOccurrences occurrences,
        Dictionary<string, AssemblySheetMetalItem> map)
    {
        foreach (ComponentOccurrence occ in occurrences)
        {
            ProcessOccurrence(occ, map);
        }
    }

    private static void TraverseSubOccurrences(
        ComponentOccurrencesEnumerator occurrences,
        Dictionary<string, AssemblySheetMetalItem> map)
    {
        foreach (ComponentOccurrence occ in occurrences)
        {
            ProcessOccurrence(occ, map);
        }
    }

    private static void ProcessOccurrence(
        ComponentOccurrence occ,
        Dictionary<string, AssemblySheetMetalItem> map)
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
            catch
            {
                // Some virtual/weldment definitions may not expose BOMStructure cleanly.
            }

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
                string key = GetUniqueDocumentKey(partDoc);
                if (map.TryGetValue(key, out AssemblySheetMetalItem? existing))
                {
                    existing.Quantity++;
                }
                else
                {
                    map[key] = new AssemblySheetMetalItem
                    {
                        UniqueKey = key,
                        PartName = FlatPatternDxfExporter.GetCleanPartName(partDoc),
                        ThicknessMm = FlatPatternDxfExporter.GetThicknessMm(smDef),
                        Material = FlatPatternDxfExporter.GetMaterialName(partDoc, smDef),
                        Quantity = 1,
                        PartDocument = partDoc
                    };
                }
            }
        }
        catch (Exception ex)
        {
            AddinLogger.Warn($"Skipped occurrence '{occ.Name}' during assembly scan: {ex.Message}");
        }
    }

    private static string GetUniqueDocumentKey(PartDocument partDoc)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(partDoc.FullDocumentName))
            {
                return partDoc.FullDocumentName;
            }
        }
        catch
        {
            // Fallback below
        }

        return !string.IsNullOrWhiteSpace(partDoc.FullFileName)
            ? partDoc.FullFileName
            : partDoc.DisplayName;
    }

    public static string GetDefaultBatchOutputDirectory(AssemblyDocument asmDoc)
    {
        string baseDir = !string.IsNullOrWhiteSpace(asmDoc.FullFileName)
            ? System.IO.Path.GetDirectoryName(asmDoc.FullFileName) ?? System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments)
            : System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);

        string asmName = !string.IsNullOrWhiteSpace(asmDoc.FullFileName)
            ? System.IO.Path.GetFileNameWithoutExtension(asmDoc.FullFileName)
            : System.IO.Path.GetFileNameWithoutExtension(asmDoc.DisplayName);

        return System.IO.Path.Combine(baseDir, $"{FlatPatternDxfExporter.SanitizeFileName(asmName)}_DXF");
    }

    public static BatchExportSummary ExportBatch(
        IReadOnlyList<AssemblySheetMetalItem> selectedItems,
        string outputRootFolder,
        ExportSettings settings,
        Action<int, int, string>? progressCallback = null,
        IReadOnlySet<string>? flippedPartKeys = null)
    {
        Directory.CreateDirectory(outputRootFolder);
        var summary = new BatchExportSummary();
        var usedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < selectedItems.Count; i++)
        {
            AssemblySheetMetalItem item = selectedItems[i];
            progressCallback?.Invoke(i, selectedItems.Count, $"Exporting {item.PartName}...");

            string targetDir = outputRootFolder;
            if (settings.SortIntoMaterialSubfolders && !string.IsNullOrWhiteSpace(item.Material))
            {
                string matFolder = FlatPatternDxfExporter.SanitizeFileName(item.Material);
                if (!string.IsNullOrEmpty(matFolder))
                {
                    targetDir = System.IO.Path.Combine(targetDir, matFolder);
                }
            }
            if (settings.SortIntoThicknessSubfolders && item.ThicknessMm > 0)
            {
                targetDir = FlatPatternDxfExporter.EnsureThicknessDxfSubfolder(targetDir, item.ThicknessMm);
            }
            Directory.CreateDirectory(targetDir);

            string fileName = FlatPatternDxfExporter.BuildOutputFileName(
                item.PartName,
                item.ThicknessMm,
                settings.AppendThicknessToFilename,
                item.Quantity,
                settings.AppendQuantityToFilename,
                settings.ThicknessPosition);

            string outputPath = EnsureUniquePath(System.IO.Path.Combine(targetDir, fileName), usedPaths);

            try
            {
                bool flipBaseFace = flippedPartKeys is not null && flippedPartKeys.Contains(item.UniqueKey);
                DxfExportResult res = FlatPatternDxfExporter.Export(item.PartDocument, outputPath, settings, flipBaseFace);
                AddinLogger.LogExportSummary(item.PartName, outputPath, res.ProcessResult);

                summary.Results.Add(new BatchExportItemResult
                {
                    Item = item,
                    Success = true,
                    Status = "OK",
                    OutputPath = outputPath,
                    ProcessResult = res.ProcessResult
                });
            }
            catch (Exception ex)
            {
                AddinLogger.Error($"Batch export failed for '{item.PartName}'.", ex);
                summary.Results.Add(new BatchExportItemResult
                {
                    Item = item,
                    Success = false,
                    Status = $"Error: {ex.Message}",
                    OutputPath = outputPath,
                    ProcessResult = null
                });
            }
        }

        progressCallback?.Invoke(selectedItems.Count, selectedItems.Count, "Writing summary CSV...");
        summary.CsvSummaryPath = System.IO.Path.Combine(outputRootFolder, "DXF_Export_Summary.csv");
        WriteCsvSummary(summary.CsvSummaryPath, summary.Results, outputRootFolder);

        AddinLogger.Info(
            $"Batch export complete -> '{outputRootFolder}' | Succeeded: {summary.SucceededCount}/{summary.Results.Count}, " +
            $"Failed: {summary.FailedCount}, TotalNotches: {summary.TotalNotchesCut}, TotalGapsClosed: {summary.TotalGapsClosed}");

        return summary;
    }

    private static string EnsureUniquePath(string candidate, HashSet<string> usedPaths)
    {
        if (usedPaths.Add(candidate)) return candidate;

        string dir = System.IO.Path.GetDirectoryName(candidate) ?? "";
        string stem = System.IO.Path.GetFileNameWithoutExtension(candidate);
        string ext = System.IO.Path.GetExtension(candidate);

        int suffix = 2;
        while (true)
        {
            string next = System.IO.Path.Combine(dir, $"{stem}_{suffix}{ext}");
            if (usedPaths.Add(next)) return next;
            suffix++;
        }
    }

    private static void WriteCsvSummary(string csvPath, List<BatchExportItemResult> results, string rootFolder)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Part Name,Thickness (mm),Material,Qty,Flat Width (mm),Flat Height (mm),Pierce Count,Cut Length (mm),Bend Lines,Notches Cut,Gaps Closed,Warnings,Status,DXF File");

        foreach (BatchExportItemResult r in results)
        {
            DxfProcessResult? p = r.ProcessResult;
            string relFile = r.Success ? System.IO.Path.GetRelativePath(rootFolder, r.OutputPath) : "";
            string warnings = p is not null ? p.BuildWarningsSummary() : "";

            sb.Append(CsvEscape(r.Item.PartName)).Append(',');
            sb.Append(r.Item.ThicknessMm.ToString("0.###", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(CsvEscape(r.Item.Material)).Append(',');
            sb.Append(r.Item.Quantity.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(p is not null ? p.PartWidthMm.ToString("0.##", CultureInfo.InvariantCulture) : "").Append(',');
            sb.Append(p is not null ? p.PartHeightMm.ToString("0.##", CultureInfo.InvariantCulture) : "").Append(',');
            sb.Append(p is not null ? p.PierceCount.ToString(CultureInfo.InvariantCulture) : "0").Append(',');
            sb.Append(p is not null ? p.TotalCutLengthMm.ToString("0.#", CultureInfo.InvariantCulture) : "").Append(',');
            sb.Append(p is not null ? p.BendLinesFound.ToString(CultureInfo.InvariantCulture) : "0").Append(',');
            sb.Append(p is not null ? p.NotchesCut.ToString(CultureInfo.InvariantCulture) : "0").Append(',');
            sb.Append(p is not null ? p.GapsClosed.ToString(CultureInfo.InvariantCulture) : "0").Append(',');
            sb.Append(CsvEscape(warnings)).Append(',');
            sb.Append(CsvEscape(r.Status)).Append(',');
            sb.AppendLine(CsvEscape(relFile));
        }

        System.IO.File.WriteAllText(csvPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static string CsvEscape(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        return value;
    }
}
