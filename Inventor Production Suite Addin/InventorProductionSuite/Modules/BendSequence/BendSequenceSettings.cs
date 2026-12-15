using System.Text.Json;
using System.Text.Json.Serialization;

namespace SheetMetalBendSequenceAddin;

public enum PreferredSheetSize
{
    Auto = 0,
    A4 = 1,
    A3 = 2,
    A2 = 3,
    A1 = 4
}

public enum ProjectionStandardMode
{
    TemplateDefault = 0,
    FirstAngle = 1,
    ThirdAngle = 2
}

public enum ThicknessNamePosition
{
    Suffix = 0,
    Prefix = 1
}

public enum DrawingToleranceMode
{
    NormalManufacturing = 0,
    ManufacturingWithTolerancesOnly = 1,
    GdtDatumsAndTolerances = 2,
    FlatPatternIsoAndBendTable = 3
}

/// <summary>
/// Persisted user preferences saved to %APPDATA%\SheetMetalBendSequenceAddin\settings.json.
/// </summary>
public sealed class BendSequenceSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string SettingsFilePath => Path.Combine(AddinLogger.AppDataFolder, "settings.json");

    // --- Bend Sequence Prediction Settings ---
    public bool GroupCollinearBends { get; set; } = true;
    public bool MinimizePartFlips { get; set; } = true;
    public bool PrioritizeOuterFlangesFirst { get; set; } = true;
    public bool WriteBendOrderToPart { get; set; } = true;
    public double VDieMultiplier { get; set; } = 8.0;
    public string AvailableVDiesMm { get; set; } = "12, 20";
    public double PunchClearanceHeightMm { get; set; } = 120.0;
    public double DefaultMaterialUtsMpa { get; set; } = 420.0;

    // --- Manufacturing Notes & Title Block Metadata (Yatri Design Studio Pvt. Ltd.) ---
    public string MadeBy { get; set; } = "Ajay Oli";
    public int PartQuantity { get; set; } = 1;
    public string RevisionNumber { get; set; } = "0";
    public string ConfidentialityNotice { get; set; } = "ALL INFORMATION CONTAINED HEREIN IS PROPRIETARY, AND AS SUCH, MAY NOT BE REPRODUCED IN WHOLE OR PART, OR DISCLOSED TO OTHERS, WITHOUT THE PRIOR WRITTEN CONSENT OF YATRI DESIGN STUDIO PVT. LTD.";
    public string GeneralToleranceStandard { get; set; } = "+/-0.5mm, +/-0.5 degrees";
    public string SurfaceFinish { get; set; } = "As-Cut / Deburr All Edges";

    // --- Drawing Generation Settings ---
    public string DrawingTemplatePath { get; set; } = "";
    public PreferredSheetSize SheetSize { get; set; } = PreferredSheetSize.A3;
    public ProjectionStandardMode ProjectionMode { get; set; } = ProjectionStandardMode.TemplateDefault;

    public bool UseCustomBarlowTitleBlock { get; set; } = true;
    public bool IncludeOrthographicViews { get; set; } = true;
    public bool IncludeIsometricView { get; set; } = true;
    public bool IncludeDatumReferenceView { get; set; } = true;
    public bool IncludeFlatPatternView { get; set; } = true;
    public bool IncludeBendNotes { get; set; } = true;
    public bool IncludeBendSequenceTable { get; set; } = true;
    public bool IncludeOverallDimensions { get; set; } = true;
    public bool IncludeBendLineDimensions { get; set; } = true;
    public bool IncludeCentermarks { get; set; } = true;
    public bool IncludeGroupedHoleCallouts { get; set; } = true;
    public DrawingToleranceMode ToleranceMode { get; set; } = DrawingToleranceMode.GdtDatumsAndTolerances;
    public bool IncludeGdtAndDatums { get; set; } = true;
    public bool IncludeManufacturingNotes { get; set; } = true;
    public bool IncludeStepByStepSheet2 { get; set; } = false;
    public bool ShowHiddenLinesOnOrtho { get; set; } = true;
    public bool GroupBatchByThicknessMultiSheet { get; set; } = true;

    [JsonIgnore]
    public bool IncludeGeometricTolerances =>
        ToleranceMode == DrawingToleranceMode.ManufacturingWithTolerancesOnly ||
        ToleranceMode == DrawingToleranceMode.GdtDatumsAndTolerances;

    [JsonIgnore]
    public bool IncludeDatums => ToleranceMode == DrawingToleranceMode.GdtDatumsAndTolerances;

    [JsonIgnore]
    public bool IsFlatIsoBendTableOnlyMode => ToleranceMode == DrawingToleranceMode.FlatPatternIsoAndBendTable;

    // --- Typography (Barlow) ---
    public bool EnforceBarlowFontEverywhere { get; set; } = true;
    public string FontFamilyName { get; set; } = "Barlow";

    // --- Output & Workflow (Review in Inventor before saving by default!) ---
    public bool AppendThicknessToFilename { get; set; } = true;
    public ThicknessNamePosition ThicknessPosition { get; set; } = ThicknessNamePosition.Prefix;
    public bool SaveDrawingAutomatically { get; set; } = false;
    public bool ExportPdfAlongsideDrawing { get; set; } = true;
    public bool ExportHtmlSetupSheet { get; set; } = false;
    public bool KeepDrawingOpenInInventor { get; set; } = true;
    public bool OpenOutputFolderAfterGeneration { get; set; } = false;

    /// <summary>
    /// Parses the configured shop V-Die list (default: 12 mm and 20 mm only) into a sorted array.
    /// </summary>
    public double[] GetAvailableVDiesMm()
    {
        var list = new List<double>();
        if (!string.IsNullOrWhiteSpace(AvailableVDiesMm))
        {
            string[] tokens = AvailableVDiesMm.Split(new[] { ',', ';', ' ', '/', '|' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string t in tokens)
            {
                if (double.TryParse(t.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && v >= 4.0 && v <= 200.0)
                {
                    if (!list.Any(x => Math.Abs(x - v) < 0.05)) list.Add(v);
                }
            }
        }
        if (list.Count == 0) return new[] { 12.0, 20.0 };
        list.Sort();
        return list.ToArray();
    }

    public BendSequenceSettings Clone() => new()
    {
        GroupCollinearBends = GroupCollinearBends,
        MinimizePartFlips = MinimizePartFlips,
        PrioritizeOuterFlangesFirst = PrioritizeOuterFlangesFirst,
        WriteBendOrderToPart = WriteBendOrderToPart,
        VDieMultiplier = VDieMultiplier,
        AvailableVDiesMm = AvailableVDiesMm,
        PunchClearanceHeightMm = PunchClearanceHeightMm,
        DefaultMaterialUtsMpa = DefaultMaterialUtsMpa,
        MadeBy = MadeBy,
        PartQuantity = PartQuantity,
        RevisionNumber = RevisionNumber,
        ConfidentialityNotice = ConfidentialityNotice,
        GeneralToleranceStandard = GeneralToleranceStandard,
        SurfaceFinish = SurfaceFinish,
        DrawingTemplatePath = DrawingTemplatePath,
        SheetSize = SheetSize,
        ProjectionMode = ProjectionMode,
        UseCustomBarlowTitleBlock = UseCustomBarlowTitleBlock,
        IncludeOrthographicViews = IncludeOrthographicViews,
        IncludeIsometricView = IncludeIsometricView,
        IncludeDatumReferenceView = IncludeDatumReferenceView,
        IncludeFlatPatternView = IncludeFlatPatternView,
        IncludeBendNotes = IncludeBendNotes,
        IncludeBendSequenceTable = IncludeBendSequenceTable,
        IncludeOverallDimensions = IncludeOverallDimensions,
        IncludeBendLineDimensions = IncludeBendLineDimensions,
        IncludeCentermarks = IncludeCentermarks,
        IncludeGroupedHoleCallouts = IncludeGroupedHoleCallouts,
        ToleranceMode = ToleranceMode,
        IncludeGdtAndDatums = IncludeGdtAndDatums,
        IncludeManufacturingNotes = IncludeManufacturingNotes,
        IncludeStepByStepSheet2 = IncludeStepByStepSheet2,
        ShowHiddenLinesOnOrtho = ShowHiddenLinesOnOrtho,
        GroupBatchByThicknessMultiSheet = GroupBatchByThicknessMultiSheet,
        EnforceBarlowFontEverywhere = EnforceBarlowFontEverywhere,
        FontFamilyName = FontFamilyName,
        AppendThicknessToFilename = AppendThicknessToFilename,
        ThicknessPosition = ThicknessPosition,
        SaveDrawingAutomatically = SaveDrawingAutomatically,
        ExportPdfAlongsideDrawing = ExportPdfAlongsideDrawing,
        ExportHtmlSetupSheet = ExportHtmlSetupSheet,
        KeepDrawingOpenInInventor = KeepDrawingOpenInInventor,
        OpenOutputFolderAfterGeneration = OpenOutputFolderAfterGeneration
    };

    public static BendSequenceSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                string json = File.ReadAllText(SettingsFilePath);
                BendSequenceSettings? loaded = JsonSerializer.Deserialize<BendSequenceSettings>(json, JsonOptions);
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

        var defaults = new BendSequenceSettings();
        defaults.Sanitize();
        return defaults;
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

    public void Sanitize()
    {
        if (VDieMultiplier < 4.0 || VDieMultiplier > 16.0 || double.IsNaN(VDieMultiplier))
            VDieMultiplier = 8.0;
        if (string.IsNullOrWhiteSpace(AvailableVDiesMm))
            AvailableVDiesMm = "12, 20";
        if (PunchClearanceHeightMm < 20.0 || PunchClearanceHeightMm > 500.0 || double.IsNaN(PunchClearanceHeightMm))
            PunchClearanceHeightMm = 120.0;
        if (DefaultMaterialUtsMpa < 80.0 || DefaultMaterialUtsMpa > 1500.0 || double.IsNaN(DefaultMaterialUtsMpa))
            DefaultMaterialUtsMpa = 420.0;
        if (string.IsNullOrWhiteSpace(FontFamilyName))
            FontFamilyName = "Barlow";
        if (string.IsNullOrWhiteSpace(MadeBy))
            MadeBy = "Ajay Oli";
        if (PartQuantity < 1)
            PartQuantity = 1;
        if (string.IsNullOrWhiteSpace(RevisionNumber))
            RevisionNumber = "0";
        if (string.IsNullOrWhiteSpace(ConfidentialityNotice))
            ConfidentialityNotice = "ALL INFORMATION CONTAINED HEREIN IS PROPRIETARY, AND AS SUCH, MAY NOT BE REPRODUCED IN WHOLE OR PART, OR DISCLOSED TO OTHERS, WITHOUT THE PRIOR WRITTEN CONSENT OF YATRI DESIGN STUDIO PVT. LTD.";
        if (string.IsNullOrWhiteSpace(GeneralToleranceStandard))
            GeneralToleranceStandard = "+/-0.5mm, +/-0.5 degrees";
        if (string.IsNullOrWhiteSpace(SurfaceFinish))
            SurfaceFinish = "As-Cut / Deburr All Edges";
        if (!Enum.IsDefined(typeof(DrawingToleranceMode), ToleranceMode))
            ToleranceMode = IncludeGdtAndDatums ? DrawingToleranceMode.GdtDatumsAndTolerances : DrawingToleranceMode.NormalManufacturing;
        IncludeGdtAndDatums = ToleranceMode == DrawingToleranceMode.GdtDatumsAndTolerances;
    }
}
