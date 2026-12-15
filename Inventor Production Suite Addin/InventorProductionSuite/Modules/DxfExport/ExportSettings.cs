using System.Text.Json;
using System.Text.Json.Serialization;

namespace SheetMetalDxfAddin;

public enum NotchShape
{
    Triangle = 0,
    Circle = 1,
    USlot = 2,
    Rectangle = 3
}

public enum ThicknessNamePosition
{
    Suffix = 0,
    Prefix = 1
}

/// <summary>
/// Persisted user preferences saved to %APPDATA%\SheetMetalDxfAddin\settings.json.
/// </summary>
public sealed class ExportSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string SettingsFilePath => Path.Combine(AddinLogger.AppDataFolder, "settings.json");

    // Notch settings
    public bool EnableNotches { get; set; } = true;
    public NotchShape NotchShape { get; set; } = NotchShape.Triangle;
    public double NotchWidthMm { get; set; } = 2.0;
    public double NotchDepthMm { get; set; } = 1.5;
    public bool AutoNotchSizeByThickness { get; set; } = true;

    // DXF export settings
    public string AcadVersion { get; set; } = "2018";
    public bool IncludeBendLines { get; set; } = false;
    public bool IncludeTangentLines { get; set; } = false;
    public bool OrientLongestSideHorizontal { get; set; } = false;
    public bool ApplyLaserLayerColors { get; set; } = true;

    // Top/Bottom face mismatch handling (only triggers when upper & lower flat-pattern contours differ)
    public bool CleanConcentricCountersinks { get; set; } = true;
    public bool RemoveDuplicateEdges { get; set; } = true;
    public bool MarkMismatchedFeaturesAsEtch { get; set; } = true;

    // Single-part dialog settings
    public bool AppendThicknessToFilename { get; set; } = true;
    public ThicknessNamePosition ThicknessPosition { get; set; } = ThicknessNamePosition.Prefix;
    public bool OpenFolderAfterExport { get; set; } = false;

    // Batch export settings
    public bool SortIntoMaterialSubfolders { get; set; } = false;
    public bool SortIntoThicknessSubfolders { get; set; } = true;
    public bool AppendQuantityToFilename { get; set; } = true;

    /// <summary>
    /// Returns the effective notch width &amp; depth (mm) for a given sheet thickness.
    /// Uses conservative thickness-matched tiers when AutoNotchSizeByThickness is enabled
    /// so thin sheets lose minimal material while thicker plates stay clearly visible for bending.
    /// </summary>
    public (double WidthMm, double DepthMm) GetEffectiveNotchDimensions(double thicknessMm)
    {
        if (!AutoNotchSizeByThickness || thicknessMm <= 0)
        {
            return (NotchWidthMm, NotchDepthMm);
        }

        if (thicknessMm <= 1.0) return (1.2, 1.0);
        if (thicknessMm <= 1.5) return (1.6, 1.2);
        if (thicknessMm <= 2.0) return (2.0, 1.5);
        if (thicknessMm <= 3.0) return (2.5, 1.8);
        if (thicknessMm <= 4.0) return (3.0, 2.0);
        if (thicknessMm <= 6.0) return (3.5, 2.5);
        return (4.0, 3.0);
    }

    public ExportSettings Clone() => new()
    {
        EnableNotches = EnableNotches,
        NotchShape = NotchShape,
        NotchWidthMm = NotchWidthMm,
        NotchDepthMm = NotchDepthMm,
        AutoNotchSizeByThickness = AutoNotchSizeByThickness,
        AcadVersion = AcadVersion,
        IncludeBendLines = IncludeBendLines,
        IncludeTangentLines = IncludeTangentLines,
        OrientLongestSideHorizontal = OrientLongestSideHorizontal,
        ApplyLaserLayerColors = ApplyLaserLayerColors,
        CleanConcentricCountersinks = CleanConcentricCountersinks,
        RemoveDuplicateEdges = RemoveDuplicateEdges,
        MarkMismatchedFeaturesAsEtch = MarkMismatchedFeaturesAsEtch,
        AppendThicknessToFilename = AppendThicknessToFilename,
        ThicknessPosition = ThicknessPosition,
        OpenFolderAfterExport = OpenFolderAfterExport,
        SortIntoMaterialSubfolders = SortIntoMaterialSubfolders,
        SortIntoThicknessSubfolders = SortIntoThicknessSubfolders,
        AppendQuantityToFilename = AppendQuantityToFilename
    };

    public static ExportSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                string json = File.ReadAllText(SettingsFilePath);
                ExportSettings? loaded = JsonSerializer.Deserialize<ExportSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.Sanitize();
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            AddinLogger.Warn($"Could not load settings.json, using defaults: {ex.Message}");
        }

        return new ExportSettings();
    }

    public void Save()
    {
        try
        {
            Sanitize();
            Directory.CreateDirectory(AddinLogger.AppDataFolder);
            string json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
        }
        catch (Exception ex)
        {
            AddinLogger.Error("Failed to save settings.json.", ex);
        }
    }

    private void Sanitize()
    {
        if (NotchWidthMm <= 0 || double.IsNaN(NotchWidthMm)) NotchWidthMm = 2.0;
        if (NotchDepthMm <= 0 || double.IsNaN(NotchDepthMm)) NotchDepthMm = 1.5;

        string[] validVersions = { "2000", "2004", "2007", "2010", "2013", "2018" };
        if (!validVersions.Contains(AcadVersion, StringComparer.OrdinalIgnoreCase))
        {
            AcadVersion = "2018";
        }
    }
}
