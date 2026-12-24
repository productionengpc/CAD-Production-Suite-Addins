using System.Text.Json;
using System.Text.Json.Serialization;
using InventorProductionSuite.Core;

namespace InventorProductionSuite.Modules.SwShortcuts;

public enum GestureContext
{
    Sketch = 0,
    Part = 1,
    Assembly = 2,
    Drawing = 3
}

public enum GestureTriggerMode
{
    RightClickDrag = 0,
    AltRightClickDrag = 1,
    XButton1Drag = 2,
    XButton2Drag = 3,
    MiddleClickDrag = 4
}

public sealed class GestureSlot
{
    public int SectorIndex { get; set; }
    public string CommandInternalName { get; set; } = "";
    public string DisplayLabel { get; set; } = "";
}

public sealed class KeyboardShortcutBinding
{
    public string KeyCombo { get; set; } = "";
    public string CommandInternalName { get; set; } = "";
    public string DisplayLabel { get; set; } = "";
    public bool ContextSpecific { get; set; } = false;
    public GestureContext Context { get; set; } = GestureContext.Part;
    public bool SyncToInventorNative { get; set; } = false;
}

public sealed class SBarSlot
{
    public string CommandInternalName { get; set; } = "";
    public string DisplayLabel { get; set; } = "";
}

/// <summary>
/// Persisted SolidWorks-style Mouse Gestures (4/8/12 directions), S-Key Quick Bar, and Keyboard Shortcut profile.
/// Stored at %APPDATA%\InventorProductionSuite\sw_shortcuts.json (and exportable/importable across workstations).
/// </summary>
public sealed class ShortcutProfile
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public int ProfileVersion { get; set; } = 3;
    public bool EnableMouseGestures { get; set; } = true;
    public bool EnableSKeyBar { get; set; } = true;
    public bool EnableCustomKeyboardShortcuts { get; set; } = true;

    public GestureTriggerMode TriggerMode { get; set; } = GestureTriggerMode.RightClickDrag;

    /// <summary>Supported values: 4, 8, or 12 (SolidWorks 12-direction clock-face default).</summary>
    public int DirectionCount { get; set; } = 12;

    public int DragThresholdPx { get; set; } = 18;
    public int WheelRadiusPx { get; set; } = 104;
    public string SBarKey { get; set; } = "S";

    public Dictionary<GestureContext, List<GestureSlot>> Gestures { get; set; } = new();
    public Dictionary<GestureContext, List<SBarSlot>> SBarItems { get; set; } = new();
    public List<KeyboardShortcutBinding> KeyboardShortcuts { get; set; } = new();

    public static string ProfilePath => Path.Combine(SuiteLogger.AppDataDirectory, "sw_shortcuts.json");

    public static ShortcutProfile Load()
    {
        try
        {
            if (File.Exists(ProfilePath))
            {
                string json = File.ReadAllText(ProfilePath);
                ShortcutProfile? loaded = JsonSerializer.Deserialize<ShortcutProfile>(json, JsonOptions);
                if (loaded is not null && loaded.ProfileVersion >= 3)
                {
                    loaded.EnsureValidSlots();
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            SuiteLogger.Warn($"Could not load sw_shortcuts.json, restoring SolidWorks 12-direction defaults: {ex.Message}");
        }

        ShortcutProfile def = CreateSolidWorksDefaults();
        def.Save();
        return def;
    }

    public void Save(string? customPath = null)
    {
        try
        {
            EnsureValidSlots();
            string target = string.IsNullOrWhiteSpace(customPath) ? ProfilePath : customPath;
            string? dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(target, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Failed to save sw_shortcuts.json.", ex);
        }
    }

    public static ShortcutProfile LoadFromFile(string path)
    {
        string json = File.ReadAllText(path);
        ShortcutProfile loaded = JsonSerializer.Deserialize<ShortcutProfile>(json, JsonOptions)
            ?? throw new InvalidDataException("Invalid shortcut profile JSON.");
        loaded.EnsureValidSlots();
        return loaded;
    }

    public void EnsureValidSlots()
    {
        if (DirectionCount is not (4 or 8 or 12)) DirectionCount = 12;
        DragThresholdPx = Math.Clamp(DragThresholdPx, 10, 60);
        WheelRadiusPx = Math.Clamp(WheelRadiusPx, 75, 175);
        if (string.IsNullOrWhiteSpace(SBarKey)) SBarKey = "S";

        ShortcutProfile defaults = CreateSolidWorksDefaults();
        foreach (GestureContext ctx in Enum.GetValues<GestureContext>())
        {
            if (!Gestures.TryGetValue(ctx, out List<GestureSlot>? slots) || slots.Count == 0)
            {
                Gestures[ctx] = defaults.Gestures[ctx];
            }
            else
            {
                // Ensure slots 0..11 all exist so switching between 4/8/12 never loses mappings
                for (int i = 0; i < 12; i++)
                {
                    if (!slots.Any(s => s.SectorIndex == i))
                    {
                        GestureSlot? d = defaults.Gestures[ctx].FirstOrDefault(x => x.SectorIndex == i);
                        slots.Add(new GestureSlot
                        {
                            SectorIndex = i,
                            CommandInternalName = d?.CommandInternalName ?? "",
                            DisplayLabel = d?.DisplayLabel ?? ""
                        });
                    }
                }
                slots.Sort((a, b) => a.SectorIndex.CompareTo(b.SectorIndex));

                // Auto-migrate any legacy v1/v2 Inventor command names to live-verified Inventor 2025 InternalNames
                foreach (GestureSlot slot in slots)
                {
                    if (!string.IsNullOrWhiteSpace(slot.CommandInternalName) &&
                        InventorCommandCatalog.LegacyCommandMigrations.TryGetValue(slot.CommandInternalName.Trim(), out string? migrated))
                    {
                        slot.CommandInternalName = migrated;
                    }
                }
            }

            if (!SBarItems.TryGetValue(ctx, out List<SBarSlot>? sbar) || sbar.Count == 0)
            {
                SBarItems[ctx] = defaults.SBarItems[ctx];
            }
            else
            {
                foreach (SBarSlot sb in sbar)
                {
                    if (!string.IsNullOrWhiteSpace(sb.CommandInternalName) &&
                        InventorCommandCatalog.LegacyCommandMigrations.TryGetValue(sb.CommandInternalName.Trim(), out string? migrated))
                    {
                        sb.CommandInternalName = migrated;
                    }
                }
            }
        }

        foreach (KeyboardShortcutBinding kb in KeyboardShortcuts)
        {
            if (!string.IsNullOrWhiteSpace(kb.CommandInternalName) &&
                InventorCommandCatalog.LegacyCommandMigrations.TryGetValue(kb.CommandInternalName.Trim(), out string? migrated))
            {
                kb.CommandInternalName = migrated;
            }
        }
    }

    /// <summary>
    /// Returns the active GestureSlot for the current wheel direction count (4, 8, or 12).
    /// Sector 0 is always 12 o'clock (North), advancing clockwise.
    /// </summary>
    public GestureSlot? GetSlotForActiveSector(GestureContext ctx, int activeSector)
    {
        if (!Gestures.TryGetValue(ctx, out List<GestureSlot>? slots)) return null;
        int storageIdx = MapActiveSectorTo12Index(activeSector, DirectionCount);
        return slots.FirstOrDefault(s => s.SectorIndex == storageIdx);
    }

    public static int MapActiveSectorTo12Index(int activeSector, int directionCount)
    {
        int n = Math.Max(1, directionCount);
        int s = ((activeSector % n) + n) % n;
        return directionCount switch
        {
            4 => s * 3,  // 0->12:00, 1->3:00, 2->6:00, 3->9:00
            8 => s switch
            {
                0 => 0,  // N  (12:00)
                1 => 2,  // NE (~1:30 -> slot 2)
                2 => 3,  // E  (3:00)
                3 => 5,  // SE (~4:30 -> slot 5)
                4 => 6,  // S  (6:00)
                5 => 7,  // SW (~7:30 -> slot 7)
                6 => 9,  // W  (9:00)
                _ => 11  // NW (~10:30 -> slot 11)
            },
            _ => s       // 12-way exact 0..11 clock hours (12, 1, 2, ..., 11)
        };
    }

    /// <summary>
    /// Pure radial geometry math: maps a screen drag vector (dx, dy) with +Y downward
    /// to sector index 0..(directionCount-1), where 0 = 12 o'clock (Up), advancing clockwise.
    /// Returns -1 when inside the center cancel deadzone.
    /// </summary>
    public static int ComputeSectorIndex(double dx, double dy, int directionCount, double cancelRadiusPx)
    {
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist < cancelRadiusPx) return -1;

        int n = directionCount is 4 or 8 or 12 ? directionCount : 12;
        // Angle clockwise from 12 o'clock (0,-1): atan2(dx, -dy) in [0, 360)
        double deg = Math.Atan2(dx, -dy) * (180.0 / Math.PI);
        if (deg < 0) deg += 360.0;

        double sliceDeg = 360.0 / n;
        double shifted = (deg + sliceDeg * 0.5) % 360.0;
        int sector = (int)(shifted / sliceDeg);
        return Math.Clamp(sector, 0, n - 1);
    }

    public static string GetDirectionName(int activeSector, int directionCount)
    {
        if (directionCount == 4)
        {
            return activeSector switch { 0 => "12:00 (Up)", 1 => "3:00 (Right)", 2 => "6:00 (Down)", _ => "9:00 (Left)" };
        }
        if (directionCount == 8)
        {
            string[] n8 = { "N (12:00)", "NE (1:30)", "E (3:00)", "SE (4:30)", "S (6:00)", "SW (7:30)", "W (9:00)", "NW (10:30)" };
            return n8[Math.Clamp(activeSector, 0, 7)];
        }
        int hr = activeSector == 0 ? 12 : activeSector;
        return $"{hr}:00";
    }

    /// <summary>
    /// Builds the user's exact SolidWorks 12-direction Mouse Gesture layout across Sketch, Part, Assembly, and Drawing.
    /// </summary>
    public static ShortcutProfile CreateSolidWorksDefaults()
    {
        var p = new ShortcutProfile
        {
            ProfileVersion = 3,
            EnableMouseGestures = true,
            EnableSKeyBar = true,
            EnableCustomKeyboardShortcuts = true,
            TriggerMode = GestureTriggerMode.RightClickDrag,
            DirectionCount = 12,
            DragThresholdPx = 18,
            WheelRadiusPx = 104,
            SBarKey = "S"
        };

        // SKETCH (100% live-verified Inventor 2025 InternalNames matching user's SW Top-Right Wheel)
        p.Gestures[GestureContext.Sketch] = new()
        {
            new() { SectorIndex = 0,  CommandInternalName = "SketchCenterPointCircleCmd",    DisplayLabel = "Circle" },         // 12:00 Center Point Circle
            new() { SectorIndex = 1,  CommandInternalName = "Finish2dSketchCmd",             DisplayLabel = "Finish Sk" },      // 1:00  Finish 2D Sketch
            new() { SectorIndex = 2,  CommandInternalName = "SketchLineCmd",                 DisplayLabel = "Line" },           // 2:00  Line
            new() { SectorIndex = 3,  CommandInternalName = "SketchGeneralDimensionCmd",     DisplayLabel = "Dimension" },      // 3:00  General Dimension
            new() { SectorIndex = 4,  CommandInternalName = "SketchOffsetCmd",               DisplayLabel = "Offset" },         // 4:00  Offset
            new() { SectorIndex = 5,  CommandInternalName = "SketchTwoPointRectangleCmd",    DisplayLabel = "Corner Rect" },    // 5:00  Two Point Rectangle
            new() { SectorIndex = 6,  CommandInternalName = "SketchTwoPointCenRectangleCmd", DisplayLabel = "Center Rect" },    // 6:00  Two Point Center Rect
            new() { SectorIndex = 7,  CommandInternalName = "SketchTrimCmd",                 DisplayLabel = "Trim" },           // 7:00  Trim
            new() { SectorIndex = 8,  CommandInternalName = "SketchSplineCmd",               DisplayLabel = "Spline" },         // 8:00  Spline
            new() { SectorIndex = 9,  CommandInternalName = "AppMeasureDistanceCmd",         DisplayLabel = "Measure" },        // 9:00  Measure
            new() { SectorIndex = 10, CommandInternalName = "AppLookAtCmd",                  DisplayLabel = "Normal To" },      // 10:00 Look At (Normal To)
            new() { SectorIndex = 11, CommandInternalName = "AppIsometricViewCmd",           DisplayLabel = "Isometric" }       // 11:00 Home / Isometric View
        };

        // PART (100% live-verified Inventor 2025 InternalNames matching user's SW Top-Left Wheel)
        p.Gestures[GestureContext.Part] = new()
        {
            new() { SectorIndex = 0,  CommandInternalName = "SheetMetalFlangeCmd",           DisplayLabel = "Flange" },         // 12:00 Edge Flange
            new() { SectorIndex = 1,  CommandInternalName = "PartExtrudeCmd",                DisplayLabel = "Extrude Cut" },    // 1:00  Extrude
            new() { SectorIndex = 2,  CommandInternalName = "PartChamferCmd",                DisplayLabel = "Chamfer" },        // 2:00  Chamfer
            new() { SectorIndex = 3,  CommandInternalName = "PartFilletCmd",                 DisplayLabel = "Fillet" },         // 3:00  Fillet
            new() { SectorIndex = 4,  CommandInternalName = "AppZoomAllCmd",                 DisplayLabel = "Zoom Fit" },       // 4:00  Zoom All
            new() { SectorIndex = 5,  CommandInternalName = "PartRectangularPatternCmd",     DisplayLabel = "Linear Pat" },     // 5:00  Rectangular Pattern
            new() { SectorIndex = 6,  CommandInternalName = "SheetMetalFlatPatternCmd",      DisplayLabel = "Flatten" },        // 6:00  Flat Pattern
            new() { SectorIndex = 7,  CommandInternalName = "PartCircularPatternCmd",        DisplayLabel = "Circular Pat" },   // 7:00  Circular Pattern
            new() { SectorIndex = 8,  CommandInternalName = "PartMirrorFeatureCmd",          DisplayLabel = "Mirror" },         // 8:00  Mirror Feature
            new() { SectorIndex = 9,  CommandInternalName = "AppMeasureDistanceCmd",         DisplayLabel = "Measure" },        // 9:00  Measure
            new() { SectorIndex = 10, CommandInternalName = "AppLookAtCmd",                  DisplayLabel = "Normal To" },      // 10:00 Look At (Normal To)
            new() { SectorIndex = 11, CommandInternalName = "PartExtrudeCmd",                DisplayLabel = "Extrude Boss" }    // 11:00 Extrude
        };

        // ASSEMBLY (100% live-verified Inventor 2025 InternalNames matching user's SW Bottom-Left Wheel)
        p.Gestures[GestureContext.Assembly] = new()
        {
            new() { SectorIndex = 0,  CommandInternalName = "AssemblyPlaceComponentCmd",     DisplayLabel = "Insert Comp" },    // 12:00 Place Component
            new() { SectorIndex = 1,  CommandInternalName = "AppLocalUpdateCmd",             DisplayLabel = "Rebuild" },        // 1:00  Update / Rebuild
            new() { SectorIndex = 2,  CommandInternalName = "AssemblyAnalyzeInterferenceCmd",DisplayLabel = "Inspect" },        // 2:00  Analyze Interference
            new() { SectorIndex = 3,  CommandInternalName = "AssemblyInsertConstraintCmd",   DisplayLabel = "Mate" },           // 3:00  Constraint (Mate)
            new() { SectorIndex = 4,  CommandInternalName = "AppZoomAllCmd",                 DisplayLabel = "Zoom Fit" },       // 4:00  Zoom All
            new() { SectorIndex = 5,  CommandInternalName = "AssemblyPatternComponentCmd",   DisplayLabel = "Linear Pat" },     // 5:00  Pattern Component
            new() { SectorIndex = 6,  CommandInternalName = "AssemblyRotateComponentCmd",    DisplayLabel = "Rotate Comp" },    // 6:00  Rotate Component
            new() { SectorIndex = 7,  CommandInternalName = "AssemblyPatternComponentCmd",   DisplayLabel = "Circular Pat" },   // 7:00  Pattern Component
            new() { SectorIndex = 8,  CommandInternalName = "AssemblyMirrorComponentCmd",    DisplayLabel = "Mirror Comp" },    // 8:00  Mirror Components
            new() { SectorIndex = 9,  CommandInternalName = "AppMeasureDistanceCmd",         DisplayLabel = "Measure" },        // 9:00  Measure
            new() { SectorIndex = 10, CommandInternalName = "AppLookAtCmd",                  DisplayLabel = "Normal To" },      // 10:00 Look At (Normal To)
            new() { SectorIndex = 11, CommandInternalName = "AppIsometricViewCmd",           DisplayLabel = "Isometric" }       // 11:00 Home / Isometric View
        };

        // DRAWING (100% live-verified Inventor 2025 InternalNames matching user's SW Bottom-Right Wheel)
        p.Gestures[GestureContext.Drawing] = new()
        {
            new() { SectorIndex = 0,  CommandInternalName = "DrawingCenterMarkCmd",          DisplayLabel = "Centermark" },     // 12:00 Center Mark
            new() { SectorIndex = 1,  CommandInternalName = "DrawingProjectedViewCmd",       DisplayLabel = "Proj View" },      // 1:00  Projected View
            new() { SectorIndex = 2,  CommandInternalName = "SketchCenterPointCircleCmd",    DisplayLabel = "Circle" },         // 2:00  Circle
            new() { SectorIndex = 3,  CommandInternalName = "DrawingGeneralDimensionCmd",    DisplayLabel = "Dimension" },      // 3:00  General Dimension
            new() { SectorIndex = 4,  CommandInternalName = "SketchTwoPointRectangleCmd",    DisplayLabel = "Rectangle" },      // 4:00  Rectangle
            new() { SectorIndex = 5,  CommandInternalName = "SketchLineCmd",                 DisplayLabel = "Line" },           // 5:00  Line
            new() { SectorIndex = 6,  CommandInternalName = "DrawingRetrieveDimsCmd",        DisplayLabel = "Model Items" },    // 6:00  Retrieve Model Annotations
            new() { SectorIndex = 7,  CommandInternalName = "DrawingSectionViewCmd",         DisplayLabel = "Section" },        // 7:00  Section View
            new() { SectorIndex = 8,  CommandInternalName = "DrawingLeaderTextCmd",          DisplayLabel = "Note" },           // 8:00  Leader Text
            new() { SectorIndex = 9,  CommandInternalName = "AppMeasureDistanceCmd",         DisplayLabel = "Measure" },        // 9:00  Measure
            new() { SectorIndex = 10, CommandInternalName = "DrawingBaseViewCmd",            DisplayLabel = "Base View" },      // 10:00 Base View
            new() { SectorIndex = 11, CommandInternalName = "DrawingPartsListCmd",           DisplayLabel = "BOM / List" }      // 11:00 Parts List
        };

        // SolidWorks S-Key Quick Bar Presets per Context (100% live-verified Inventor 2025 InternalNames)
        p.SBarItems[GestureContext.Sketch] = new()
        {
            new() { CommandInternalName = "SketchLineCmd", DisplayLabel = "Line" },
            new() { CommandInternalName = "SketchTwoPointRectangleCmd", DisplayLabel = "Corner Rect" },
            new() { CommandInternalName = "SketchTwoPointCenRectangleCmd", DisplayLabel = "Center Rect" },
            new() { CommandInternalName = "SketchCenterPointCircleCmd", DisplayLabel = "Circle" },
            new() { CommandInternalName = "SketchGeneralDimensionCmd", DisplayLabel = "Dimension" },
            new() { CommandInternalName = "SketchTrimCmd", DisplayLabel = "Trim" },
            new() { CommandInternalName = "SketchOffsetCmd", DisplayLabel = "Offset" },
            new() { CommandInternalName = "SketchFilletCmd", DisplayLabel = "Fillet" },
            new() { CommandInternalName = "SketchMirrorCmd", DisplayLabel = "Mirror" },
            new() { CommandInternalName = "SketchProjectGeometryCmd", DisplayLabel = "Project Geo" },
            new() { CommandInternalName = "AppMeasureDistanceCmd", DisplayLabel = "Measure" },
            new() { CommandInternalName = "Finish2dSketchCmd", DisplayLabel = "Finish Sketch" }
        };

        p.SBarItems[GestureContext.Part] = new()
        {
            new() { CommandInternalName = "PartNewSketchCmd", DisplayLabel = "2D Sketch" },
            new() { CommandInternalName = "PartExtrudeCmd", DisplayLabel = "Extrude" },
            new() { CommandInternalName = "SheetMetalFlangeCmd", DisplayLabel = "Flange" },
            new() { CommandInternalName = "PartHoleCmd", DisplayLabel = "Hole" },
            new() { CommandInternalName = "PartFilletCmd", DisplayLabel = "Fillet" },
            new() { CommandInternalName = "PartChamferCmd", DisplayLabel = "Chamfer" },
            new() { CommandInternalName = "AppMeasureDistanceCmd", DisplayLabel = "Measure" },
            new() { CommandInternalName = "SheetMetalFlatPatternCmd", DisplayLabel = "Flat Pattern" },
            new() { CommandInternalName = "IPS:ExportFlatDxf", DisplayLabel = "Export DXF" },
            new() { CommandInternalName = "IPS:BendSequenceDrawing", DisplayLabel = "Bend & Dwg" },
            new() { CommandInternalName = "IPS:DfmCheck", DisplayLabel = "DFM Check" },
            new() { CommandInternalName = "IPS:PemHoleCheck", DisplayLabel = "PEM Check" }
        };

        p.SBarItems[GestureContext.Assembly] = new()
        {
            new() { CommandInternalName = "AssemblyPlaceComponentCmd", DisplayLabel = "Place Part" },
            new() { CommandInternalName = "AssemblyInsertConstraintCmd", DisplayLabel = "Mate / Constr" },
            new() { CommandInternalName = "AssemblyJointComponentCmd", DisplayLabel = "Joint" },
            new() { CommandInternalName = "AppMeasureDistanceCmd", DisplayLabel = "Measure" },
            new() { CommandInternalName = "AssemblyHalfSectionViewCmd", DisplayLabel = "Section View" },
            new() { CommandInternalName = "IPS:BatchExportDxf", DisplayLabel = "Batch DXF" },
            new() { CommandInternalName = "IPS:ProductionBom", DisplayLabel = "Prod BOM" },
            new() { CommandInternalName = "IPS:SheetNesting", DisplayLabel = "2D Nesting" },
            new() { CommandInternalName = "IPS:BulkProperties", DisplayLabel = "iProperties" },
            new() { CommandInternalName = "IPS:DfmCheck", DisplayLabel = "DFM Check" },
            new() { CommandInternalName = "IPS:ShopTravelers", DisplayLabel = "Travelers" },
            new() { CommandInternalName = "IPS:ReleasePack", DisplayLabel = "Release Pack" }
        };

        p.SBarItems[GestureContext.Drawing] = new()
        {
            new() { CommandInternalName = "DrawingBaseViewCmd", DisplayLabel = "Base View" },
            new() { CommandInternalName = "DrawingProjectedViewCmd", DisplayLabel = "Proj View" },
            new() { CommandInternalName = "DrawingSectionViewCmd", DisplayLabel = "Section View" },
            new() { CommandInternalName = "DrawingGeneralDimensionCmd", DisplayLabel = "Dimension" },
            new() { CommandInternalName = "DrawingRetrieveDimsCmd", DisplayLabel = "Model Items" },
            new() { CommandInternalName = "DrawingHoleThreadNotesCmd", DisplayLabel = "Hole Note" },
            new() { CommandInternalName = "DrawingBendNotesCmd", DisplayLabel = "Bend Note" },
            new() { CommandInternalName = "DrawingCenterMarkCmd", DisplayLabel = "Centermark" },
            new() { CommandInternalName = "DrawingLeaderTextCmd", DisplayLabel = "Note" },
            new() { CommandInternalName = "DrawingPartsListCmd", DisplayLabel = "Parts List" },
            new() { CommandInternalName = "IPS:DrawingAudit", DisplayLabel = "QC Audit" },
            new() { CommandInternalName = "IPS:SaveDrawingPdf", DisplayLabel = "Save & PDF" }
        };

        // Useful Default Keyboard Shortcuts (SolidWorks + Production Suite quick combos)
        p.KeyboardShortcuts = new()
        {
            new() { KeyCombo = "Ctrl+Shift+D", CommandInternalName = "IPS:ExportFlatDxf", DisplayLabel = "Export Flat DXF" },
            new() { KeyCombo = "Ctrl+Shift+B", CommandInternalName = "IPS:BendSequenceDrawing", DisplayLabel = "Bend Sequence & Drawing" },
            new() { KeyCombo = "Ctrl+Shift+Q", CommandInternalName = "IPS:DfmCheck", DisplayLabel = "DFM & Design Check" },
            new() { KeyCombo = "Ctrl+Shift+I", CommandInternalName = "IPS:BulkProperties", DisplayLabel = "iProperties & Routing" },
            new() { KeyCombo = "Ctrl+Shift+M", CommandInternalName = "IPS:ProductionBom", DisplayLabel = "Production BOM & Costing" },
            new() { KeyCombo = "Ctrl+Shift+N", CommandInternalName = "IPS:SheetNesting", DisplayLabel = "2D Sheet Nesting" },
            new() { KeyCombo = "Ctrl+Shift+R", CommandInternalName = "IPS:ReleasePack", DisplayLabel = "One-Click Release Pack" },
            new() { KeyCombo = "Ctrl+Shift+E", CommandInternalName = "IPS:EcoDiff", DisplayLabel = "ECO Revision Diff" },
            new() { KeyCombo = "Alt+M",        CommandInternalName = "AppMeasureDistanceCmd", DisplayLabel = "Measure Distance" },
            new() { KeyCombo = "F",            CommandInternalName = "AppZoomAllCmd", DisplayLabel = "Zoom Fit (SolidWorks F)" }
        };

        return p;
    }
}
