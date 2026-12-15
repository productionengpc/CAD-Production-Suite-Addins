using System.Globalization;
using System.Text;
using Inventor;

namespace SheetMetalDxfAddin;

public sealed class DxfExportResult
{
    public string PartName { get; init; } = "";
    public string OutputPath { get; init; } = "";
    public double ThicknessMm { get; init; }
    public string Material { get; init; } = "";
    public DxfProcessResult ProcessResult { get; init; } = new();
}

/// <summary>
/// Exports an Inventor Sheet Metal part's flat pattern via DataIO and runs DxfVNotchProcessor.
/// </summary>
public static class FlatPatternDxfExporter
{
    public static DxfExportResult Export(
        PartDocument partDoc,
        string outputPath,
        ExportSettings settings,
        bool flipBaseFace = false)
    {
        if (partDoc.ComponentDefinition is not SheetMetalComponentDefinition smDef)
        {
            throw new InvalidOperationException($"Part '{partDoc.DisplayName}' is not a Sheet Metal part.");
        }

        string partName = GetCleanPartName(partDoc);
        double thicknessMm = GetThicknessMm(smDef);
        string material = GetMaterialName(partDoc, smDef);
        double unitsPerMm = GetUnitsPerMm(partDoc.UnitsOfMeasure.LengthUnits);

        bool wasInFlatPattern = IsCurrentlyInFlatPattern(partDoc, smDef);
        bool enteredFlatPattern = false;
        bool didFlipFace = false;

        string? outDir = System.IO.Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        try
        {
            if (!smDef.HasFlatPattern)
            {
                smDef.Unfold();
                enteredFlatPattern = true;
            }
            else if (!wasInFlatPattern)
            {
                try
                {
                    smDef.FlatPattern.Edit();
                    enteredFlatPattern = true;
                }
                catch (Exception ex)
                {
                    // Read-only or locked documents with an existing flat pattern can still export directly.
                    AddinLogger.Warn($"FlatPattern.Edit() skipped for '{partName}', exporting existing flat pattern directly: {ex.Message}");
                }
            }

            FlatPattern flatPattern = smDef.FlatPattern;
            if (flipBaseFace)
            {
                flatPattern.FlipBaseFace();
                didFlipFace = true;
            }

            string formatString = BuildDataIoFormatString(settings);
            flatPattern.DataIO.WriteDataToFile(formatString, outputPath);
        }
        finally
        {
            if (didFlipFace && smDef.HasFlatPattern)
            {
                try
                {
                    smDef.FlatPattern.FlipBaseFace();
                }
                catch (Exception ex)
                {
                    AddinLogger.Warn($"Could not restore original flat pattern base face for '{partName}': {ex.Message}");
                }
            }

            if (enteredFlatPattern && !wasInFlatPattern && smDef.HasFlatPattern)
            {
                try
                {
                    smDef.FlatPattern.ExitEdit();
                }
                catch (Exception ex)
                {
                    AddinLogger.Warn($"Could not restore folded state for '{partName}': {ex.Message}");
                }
            }
        }

        DxfNotchOptions notchOptions = BuildNotchOptions(settings, thicknessMm, unitsPerMm);
        DxfProcessResult processResult = DxfVNotchProcessor.ProcessFile(outputPath, notchOptions);

        return new DxfExportResult
        {
            PartName = partName,
            OutputPath = outputPath,
            ThicknessMm = thicknessMm,
            Material = material,
            ProcessResult = processResult
        };
    }

    public static DxfNotchOptions BuildNotchOptions(ExportSettings settings, double thicknessMm, double unitsPerMm)
    {
        (double widthMm, double depthMm) = settings.GetEffectiveNotchDimensions(thicknessMm);
        return new DxfNotchOptions
        {
            EnableNotches = settings.EnableNotches,
            Shape = settings.NotchShape,
            NotchWidthMm = widthMm,
            NotchDepthMm = depthMm,
            IncludeBendLines = settings.IncludeBendLines,
            UnitsPerMm = unitsPerMm,
            PartThicknessMm = thicknessMm,
            OrientLongestSideHorizontal = settings.OrientLongestSideHorizontal,
            ApplyLaserLayerColors = settings.ApplyLaserLayerColors,
            CleanConcentricCountersinks = settings.CleanConcentricCountersinks,
            RemoveDuplicateEdges = settings.RemoveDuplicateEdges,
            MarkMismatchedFeaturesAsEtch = settings.MarkMismatchedFeaturesAsEtch
        };
    }

    /// <summary>
    /// Exports the raw (pre-notch) Inventor flat pattern DXF to a temporary file, reads it into memory,
    /// deletes the temp file, and restores folded state (and base face if flipped) so dialogs can render
    /// an instant interactive preview before saving the final file.
    /// </summary>
    public static (string RawDxf, double UnitsPerMm) ExportRawFlatPatternForPreview(
        PartDocument partDoc,
        ExportSettings settings,
        bool flipBaseFace = false)
    {
        if (partDoc.ComponentDefinition is not SheetMetalComponentDefinition smDef)
        {
            throw new InvalidOperationException($"Part '{partDoc.DisplayName}' is not a Sheet Metal part.");
        }

        string partName = GetCleanPartName(partDoc);
        double unitsPerMm = GetUnitsPerMm(partDoc.UnitsOfMeasure.LengthUnits);

        bool wasInFlatPattern = IsCurrentlyInFlatPattern(partDoc, smDef);
        bool enteredFlatPattern = false;
        bool didFlipFace = false;
        string tempPath = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"SheetMetalDxfPreview_{Guid.NewGuid():N}.dxf");

        try
        {
            if (!smDef.HasFlatPattern)
            {
                smDef.Unfold();
                enteredFlatPattern = true;
            }
            else if (!wasInFlatPattern)
            {
                try
                {
                    smDef.FlatPattern.Edit();
                    enteredFlatPattern = true;
                }
                catch (Exception ex)
                {
                    AddinLogger.Warn($"FlatPattern.Edit() skipped during preview for '{partName}': {ex.Message}");
                }
            }

            FlatPattern flatPattern = smDef.FlatPattern;
            if (flipBaseFace)
            {
                flatPattern.FlipBaseFace();
                didFlipFace = true;
            }

            string formatString = BuildDataIoFormatString(settings);
            flatPattern.DataIO.WriteDataToFile(formatString, tempPath);

            string rawDxf = System.IO.File.ReadAllText(tempPath);
            return (rawDxf, unitsPerMm);
        }
        finally
        {
            if (didFlipFace && smDef.HasFlatPattern)
            {
                try
                {
                    smDef.FlatPattern.FlipBaseFace();
                }
                catch (Exception ex)
                {
                    AddinLogger.Warn($"Could not restore base face after preview for '{partName}': {ex.Message}");
                }
            }

            if (enteredFlatPattern && !wasInFlatPattern && smDef.HasFlatPattern)
            {
                try
                {
                    smDef.FlatPattern.ExitEdit();
                }
                catch (Exception ex)
                {
                    AddinLogger.Warn($"Could not restore folded state after preview for '{partName}': {ex.Message}");
                }
            }

            try
            {
                if (System.IO.File.Exists(tempPath))
                {
                    System.IO.File.Delete(tempPath);
                }
            }
            catch
            {
                // Ignore temp cleanup failure
            }
        }
    }

    public static string BuildDataIoFormatString(ExportSettings settings)
    {
        // Note: IV_FEATURE_PROFILES and IV_FEATURE_PROFILES_DOWN are intentionally left visible to DataIO
        // so DxfVNotchProcessor can detect upper/lower face mismatches (countersinks, bevels, partial features)
        // and either mark them on IV_FEATURE_ETCH or strip them cleanly. Clean matching parts emit nothing on them.
        var invisible = new List<string>
        {
            "IV_ALTREP_FRONT",
            "IV_ALTREP_BACK",
            "IV_UNCONSUMED_SKETCHES",
            "IV_ARC_CENTERS",
            "IV_TOOL_CENTER",
            "IV_TOOL_CENTER_DOWN"
        };

        if (!settings.IncludeTangentLines)
        {
            invisible.Add("IV_TANGENT");
            invisible.Add("IV_ROLL_TANGENT");
            invisible.Add("IV_ROLL");
        }

        var sb = new StringBuilder();
        sb.Append("FLAT PATTERN DXF?AcadVersion=").Append(settings.AcadVersion);
        sb.Append("&OuterProfileLayer=IV_OUTER_PROFILE");
        sb.Append("&InteriorProfilesLayer=IV_INTERIOR_PROFILES");
        sb.Append("&BendUpLayer=IV_BEND");
        sb.Append("&BendDownLayer=IV_BEND_DOWN");
        // CRITICAL: Keep MergeProfilesIntoPolyline=False so Inventor does not dump unmerged contours onto layer 0
        // or emit legacy heavy 2D POLYLINE entities; DxfVNotchProcessor builds clean closed LWPOLYLINEs instead.
        sb.Append("&MergeProfilesIntoPolyline=False");
        sb.Append("&RebaseGeometry=True");
        sb.Append("&SimplifySplines=True");
        sb.Append("&SplineTolerance=0.05");
        sb.Append("&InvisibleLayers=").Append(string.Join(";", invisible));
        return sb.ToString();
    }

    public static double GetUnitsPerMm(UnitsTypeEnum lengthUnits) => lengthUnits switch
    {
        UnitsTypeEnum.kMillimeterLengthUnits => 1.0,
        UnitsTypeEnum.kCentimeterLengthUnits => 0.1,
        UnitsTypeEnum.kMeterLengthUnits => 0.001,
        UnitsTypeEnum.kMicronLengthUnits => 1000.0,
        UnitsTypeEnum.kInchLengthUnits => 1.0 / 25.4,
        UnitsTypeEnum.kFootLengthUnits => 1.0 / 304.8,
        _ => 1.0
    };

    public static double GetThicknessMm(SheetMetalComponentDefinition smDef)
    {
        try
        {
            // Inventor internal database unit for length is always centimeters -> multiply by 10 for mm.
            double cm = Convert.ToDouble(smDef.Thickness.Value, CultureInfo.InvariantCulture);
            return Math.Round(cm * 10.0, 3);
        }
        catch
        {
            return 0.0;
        }
    }

    public static string GetMaterialName(PartDocument partDoc, SheetMetalComponentDefinition smDef)
    {
        try
        {
            if (partDoc.ActiveMaterial is not null && !string.IsNullOrWhiteSpace(partDoc.ActiveMaterial.DisplayName))
            {
                return partDoc.ActiveMaterial.DisplayName;
            }
        }
        catch
        {
            // Fallback below
        }

        try
        {
            if (smDef.Material is not null && !string.IsNullOrWhiteSpace(smDef.Material.Name))
            {
                return smDef.Material.Name;
            }
        }
        catch
        {
            // Ignore
        }

        return "Unspecified";
    }

    public static string GetCleanPartName(PartDocument partDoc)
    {
        string raw = !string.IsNullOrWhiteSpace(partDoc.FullFileName)
            ? System.IO.Path.GetFileNameWithoutExtension(partDoc.FullFileName)
            : System.IO.Path.GetFileNameWithoutExtension(partDoc.DisplayName);
        return SanitizeFileName(string.IsNullOrWhiteSpace(raw) ? "SheetMetalPart" : raw);
    }

    public static string GetDefaultOutputDirectory(PartDocument partDoc)
    {
        if (!string.IsNullOrWhiteSpace(partDoc.FullFileName))
        {
            string? dir = System.IO.Path.GetDirectoryName(partDoc.FullFileName);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                return dir;
            }
        }
        return System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);
    }

    public static string FormatThicknessTag(double thicknessMm) =>
        string.Format(CultureInfo.InvariantCulture, "{0:0.##}mm", thicknessMm);

    public static string BuildThicknessDxfFolderName(double thicknessMm) =>
        $"{FormatThicknessTag(thicknessMm)} DXF FILES";

    /// <summary>
    /// Ensures the target directory ends with "&lt;thickness&gt; DXF FILES" (e.g. "2mm DXF FILES")
    /// without double-nesting if the folder is already selected.
    /// </summary>
    public static string EnsureThicknessDxfSubfolder(string directory, double thicknessMm)
    {
        if (thicknessMm <= 0 || string.IsNullOrWhiteSpace(directory)) return directory;

        string folderName = BuildThicknessDxfFolderName(thicknessMm);
        string trimmed = directory.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        string leaf = System.IO.Path.GetFileName(trimmed);
        if (string.Equals(leaf, folderName, StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return System.IO.Path.Combine(trimmed, folderName);
    }

    public static string BuildOutputFileName(
        string partName,
        double thicknessMm,
        bool includeThickness,
        int? quantity = null,
        bool appendQuantity = false,
        ThicknessNamePosition thicknessPosition = ThicknessNamePosition.Suffix)
    {
        string cleanName = SanitizeFileName(partName);
        var sb = new StringBuilder();

        if (includeThickness && thicknessMm > 0 && thicknessPosition == ThicknessNamePosition.Prefix)
        {
            sb.Append(FormatThicknessTag(thicknessMm)).Append('_');
        }

        sb.Append(cleanName);

        if (includeThickness && thicknessMm > 0 && thicknessPosition == ThicknessNamePosition.Suffix)
        {
            sb.Append('_').Append(FormatThicknessTag(thicknessMm));
        }

        if (appendQuantity && quantity.HasValue && quantity.Value > 0)
        {
            sb.Append("_QTY").Append(quantity.Value.ToString(CultureInfo.InvariantCulture));
        }

        sb.Append(".dxf");
        return sb.ToString();
    }

    public static string SanitizeFileName(string name)
    {
        char[] invalid = System.IO.Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            sb.Append(invalid.Contains(c) ? '_' : c);
        }
        return sb.ToString().Trim();
    }

    private static bool IsCurrentlyInFlatPattern(PartDocument partDoc, SheetMetalComponentDefinition smDef)
    {
        try
        {
            return smDef.HasFlatPattern && partDoc.ActivatedObject is FlatPattern;
        }
        catch
        {
            return false;
        }
    }
}
