using System.Text.Json;

namespace InventorProductionSuite.Core;

/// <summary>
/// Persisted shop-floor rates, DFM thresholds, nesting defaults, and release pack preferences.
/// Stored under %APPDATA%\InventorProductionSuite\suite_settings.json.
/// </summary>
public sealed class SuiteSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    // --- DFM Rules ---
    public double MinHoleToThicknessRatio { get; set; } = 1.0;
    public double MinHoleToBendDistanceMultiplier { get; set; } = 2.5; // + BendRadius
    public double MinFlangeToThicknessRatio { get; set; } = 4.0;
    public double DefaultVDieMultiplier { get; set; } = 8.0;
    public double MinBendRadiusToThicknessRatio { get; set; } = 0.5;
    public double MaxBendRadiusToThicknessRatio { get; set; } = 4.0;
    public bool CheckMissingFlatPatterns { get; set; } = true;
    public bool CheckInterference { get; set; } = false; // Optional because slow on huge assemblies
    public bool CheckDuplicatePartNumbers { get; set; } = true;
    public bool CheckOutOfDateDrawings { get; set; } = true;

    // --- Costing Rates (Currency agnostic, default USD) ---
    public string CurrencySymbol { get; set; } = "$";
    public double DefaultSteelPricePerKg { get; set; } = 1.85;
    public double StainlessPricePerKg { get; set; } = 4.80;
    public double AluminumPricePerKg { get; set; } = 5.20;
    public double GalvanizedPricePerKg { get; set; } = 2.10;
    public double LaserCutRatePerMeter { get; set; } = 0.65;
    public double LaserPierceCost { get; set; } = 0.08;
    public double BendCostPerBend { get; set; } = 0.45;
    public double PowderCoatCostPerSqM { get; set; } = 14.00;
    public double ScrapOverheadPercent { get; set; } = 18.0;

    // --- 2D Sheet Nesting Defaults ---
    public double SheetWidthMm { get; set; } = 2500.0;
    public double SheetHeightMm { get; set; } = 1250.0;
    public double SheetEdgeMarginMm { get; set; } = 15.0;
    public double PartSpacingKerfMm { get; set; } = 8.0;
    public bool Allow90DegRotation { get; set; } = true;
    public int BatchQuantityMultiplier { get; set; } = 1;

    // --- 1D Tube / Bar Nesting Defaults ---
    public double StandardBarLengthMm { get; set; } = 6000.0;
    public double SawKerfMm { get; set; } = 3.0;
    public double BarEndTrimMm { get; set; } = 20.0;

    // --- Engineering Metadata Defaults ---
    public string DefaultEngineerName { get; set; } = Environment.UserName;
    public string DefaultFinish { get; set; } = "Powder Coat RAL 7035";
    public string DefaultRevision { get; set; } = "REV A";

    // --- Laser DXF Part-Marking / Etch Defaults ---
    public bool EnableAutoDxfEtchMark { get; set; } = true;
    public string DxfEtchLayerName { get; set; } = "ETCH_MARK";
    public int DxfEtchAciColor { get; set; } = 3; // Green
    public double DxfEtchTextHeightMm { get; set; } = 8.0;
    public string DxfEtchTemplate { get; set; } = "{PartNumber} {Rev}";
    public bool DxfEtchIncludeSideUpArrow { get; set; } = true;

    // --- Press-Brake Shop Machine Fleet ---
    public List<PressBrakeMachineConfig> PressBrakes { get; set; } = new()
    {
        new PressBrakeMachineConfig { Name = "Press Brake #1 (Small)", MaxTonnageTons = 50, MaxBedLengthMm = 1500, HourlyRate = 55, SetupMinutesPerChangeover = 12, AvailableVDiesMm = "6,8,10,12,16,20" },
        new PressBrakeMachineConfig { Name = "Press Brake #2 (Main)", MaxTonnageTons = 135, MaxBedLengthMm = 3100, HourlyRate = 75, SetupMinutesPerChangeover = 15, AvailableVDiesMm = "8,10,12,16,20,24,32,40,50" },
        new PressBrakeMachineConfig { Name = "Press Brake #3 (Heavy)", MaxTonnageTons = 250, MaxBedLengthMm = 4100, HourlyRate = 95, SetupMinutesPerChangeover = 20, AvailableVDiesMm = "16,20,24,32,40,50,63,80" }
    };

    // --- Packing & Crating Defaults ---
    public double CrateClearanceSideMm { get; set; } = 60.0;
    public double CrateClearanceTopMm { get; set; } = 80.0;
    public double PalletBaseHeightMm { get; set; } = 145.0;
    public double CrateTareWeightPercent { get; set; } = 12.0;
    public double MinCrateTareWeightKg { get; set; } = 28.0;
    public double MaxCgOffsetPercentWarning { get; set; } = 15.0;

    // --- Drawing Audit Defaults ---
    public string RequiredDrawingFont { get; set; } = "Barlow";
    public string RequiredTitleBlockFields { get; set; } = "Part Number,Description,Material,Revision Number";

    public static string SettingsFilePath =>
        Path.Combine(SuiteLogger.AppDataDirectory, "suite_settings.json");

    public static SuiteSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                string json = File.ReadAllText(SettingsFilePath);
                SuiteSettings? loaded = JsonSerializer.Deserialize<SuiteSettings>(json);
                if (loaded is not null) return loaded;
            }
        }
        catch (Exception ex)
        {
            SuiteLogger.Warn($"Could not load suite settings, using defaults: {ex.Message}");
        }
        return new SuiteSettings();
    }

    public void Save()
    {
        try
        {
            string json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
        }
        catch (Exception ex)
        {
            SuiteLogger.Warn($"Could not save suite settings: {ex.Message}");
        }
    }

    public double GetMaterialPricePerKg(string materialName)
    {
        string m = (materialName ?? "").ToLowerInvariant();
        if (m.Contains("stainless") || m.Contains("ss304") || m.Contains("ss316") || m.Contains("304") || m.Contains("316") || m.Contains("inox"))
            return StainlessPricePerKg;
        if (m.Contains("alum") || m.Contains("5052") || m.Contains("6061") || m.Contains("al "))
            return AluminumPricePerKg;
        if (m.Contains("galv") || m.Contains("gi ") || m.Contains("zinc") || m.Contains("eg "))
            return GalvanizedPricePerKg;
        return DefaultSteelPricePerKg;
    }
}

public sealed class PressBrakeMachineConfig
{
    public string Name { get; set; } = "Press Brake";
    public double MaxTonnageTons { get; set; } = 120.0;
    public double MaxBedLengthMm { get; set; } = 3000.0;
    public double HourlyRate { get; set; } = 75.0;
    public double SetupMinutesPerChangeover { get; set; } = 15.0;
    public string AvailableVDiesMm { get; set; } = "6,8,10,12,16,20,24,32,40,50";

    public List<double> ParseAvailableVDies()
    {
        var list = new List<double>();
        foreach (string tok in (AvailableVDiesMm ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (double.TryParse(tok.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && v > 0)
                list.Add(v);
        }
        list.Sort();
        return list;
    }
}
