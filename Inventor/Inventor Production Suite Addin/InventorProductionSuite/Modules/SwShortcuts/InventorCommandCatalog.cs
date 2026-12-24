using Inventor;
using InventorProductionSuite.Core;

namespace InventorProductionSuite.Modules.SwShortcuts;

public sealed record CommandEntry(string InternalName, string DisplayName, string Category);

/// <summary>
/// Discovers all live Inventor ControlDefinitions (built-in CAD + Design &amp; Production Suite commands),
/// detects active CAD context (Sketch / Part / Assembly / Drawing), resolves command aliases cleanly,
/// and executes commands safely on Inventor's UI thread.
/// </summary>
public static class InventorCommandCatalog
{
    // Live-verified Inventor 2025 bidirectional fallback aliases (maps both current and legacy saved names)
    public static readonly Dictionary<string, string> LegacyCommandMigrations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SketchCircleCenterPointCmd"] = "SketchCenterPointCircleCmd",
        ["SketchArcThreePointCmd"] = "SketchThreePointArcCmd",
        ["SketchRectTwoPointCmd"] = "SketchTwoPointRectangleCmd",
        ["SketchRectTwoPointCenterCmd"] = "SketchTwoPointCenRectangleCmd",
        ["SketchFinishSketchCmd"] = "Finish2dSketchCmd",
        ["PartSketch2dCmd"] = "PartNewSketchCmd",
        ["PartMirrorCmd"] = "PartMirrorFeatureCmd",
        ["AssemblyConstraintCmd"] = "AssemblyInsertConstraintCmd",
        ["AssemblyJointCmd"] = "AssemblyJointComponentCmd",
        ["AssemblyRectangularPatternCmd"] = "AssemblyPatternComponentCmd",
        ["AssemblyMirrorCmd"] = "AssemblyMirrorComponentCmd",
        ["DrawingRetrieveDimensionsCmd"] = "DrawingRetrieveDimsCmd",
        ["DrawingHoleThreadNoteCmd"] = "DrawingHoleThreadNotesCmd",
        ["DrawingBendNoteCmd"] = "DrawingBendNotesCmd"
    };

    private static readonly Dictionary<string, string[]> FallbackAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Finish2dSketchCmd"] = new[] { "Finish2dSketchCmd", "DrawingFinishSketchCmd", "FinishSketch", "AppReturnPreviousCmd" },
        ["SketchFinishSketchCmd"] = new[] { "Finish2dSketchCmd", "DrawingFinishSketchCmd", "FinishSketch", "AppReturnPreviousCmd" },
        ["SketchCenterPointCircleCmd"] = new[] { "SketchCenterPointCircleCmd", "SketchCircleCenterPointCmd" },
        ["SketchCircleCenterPointCmd"] = new[] { "SketchCenterPointCircleCmd", "SketchCircleCenterPointCmd" },
        ["SketchThreePointArcCmd"] = new[] { "SketchThreePointArcCmd", "SketchArcThreePointCmd" },
        ["SketchArcThreePointCmd"] = new[] { "SketchThreePointArcCmd", "SketchArcThreePointCmd" },
        ["SketchTwoPointRectangleCmd"] = new[] { "SketchTwoPointRectangleCmd", "SketchRectTwoPointCmd" },
        ["SketchRectTwoPointCmd"] = new[] { "SketchTwoPointRectangleCmd", "SketchRectTwoPointCmd" },
        ["SketchTwoPointCenRectangleCmd"] = new[] { "SketchTwoPointCenRectangleCmd", "SketchRectTwoPointCenterCmd", "SketchTwoPointRectangleCmd" },
        ["SketchRectTwoPointCenterCmd"] = new[] { "SketchTwoPointCenRectangleCmd", "SketchRectTwoPointCenterCmd", "SketchTwoPointRectangleCmd" },
        ["PartNewSketchCmd"] = new[] { "PartNewSketchCmd", "AppSketch2DWrapperCmd", "PartSketch2dCmd" },
        ["PartSketch2dCmd"] = new[] { "PartNewSketchCmd", "AppSketch2DWrapperCmd", "PartSketch2dCmd" },
        ["PartMirrorFeatureCmd"] = new[] { "PartMirrorFeatureCmd", "PartMirrorCmd" },
        ["PartMirrorCmd"] = new[] { "PartMirrorFeatureCmd", "PartMirrorCmd" },
        ["AppLocalUpdateCmd"] = new[] { "AppLocalUpdateCmd", "AppGlobalUpdateCmd" },
        ["AssemblyInsertConstraintCmd"] = new[] { "AssemblyInsertConstraintCmd", "AssemblyConstraintCmd" },
        ["AssemblyConstraintCmd"] = new[] { "AssemblyInsertConstraintCmd", "AssemblyConstraintCmd" },
        ["AssemblyJointComponentCmd"] = new[] { "AssemblyJointComponentCmd", "AssemblyJointCmd" },
        ["AssemblyJointCmd"] = new[] { "AssemblyJointComponentCmd", "AssemblyJointCmd" },
        ["AssemblyAnalyzeInterferenceCmd"] = new[] { "AssemblyAnalyzeInterferenceCmd", "AssemblyHalfSectionViewCmd" },
        ["AssemblyPatternComponentCmd"] = new[] { "AssemblyPatternComponentCmd", "AssemblyRectangularPatternCmd" },
        ["AssemblyMirrorComponentCmd"] = new[] { "AssemblyMirrorComponentCmd", "AssemblyMirrorCmd" },
        ["DrawingRetrieveDimsCmd"] = new[] { "DrawingRetrieveDimsCmd", "DrawingRetrieveDimensionsCmd" },
        ["DrawingHoleThreadNotesCmd"] = new[] { "DrawingHoleThreadNotesCmd", "DrawingHoleThreadNoteCmd" },
        ["DrawingHoleThreadNoteCmd"] = new[] { "DrawingHoleThreadNotesCmd", "DrawingHoleThreadNoteCmd" },
        ["DrawingBendNotesCmd"] = new[] { "DrawingBendNotesCmd", "DrawingBendNoteCmd" },
        ["DrawingBendNoteCmd"] = new[] { "DrawingBendNotesCmd", "DrawingBendNoteCmd" }
    };

    public static GestureContext DetectCurrentContext(Inventor.Application app)
    {
        try
        {
            // If actively editing a 2D or 3D sketch in any document, use Sketch context!
            object? editObj = app.ActiveEditObject;
            if (editObj is PlanarSketch || editObj is Sketch3D || editObj is DrawingSketch)
            {
                return GestureContext.Sketch;
            }
        }
        catch { }

        try
        {
            Document? doc = app.ActiveDocument;
            if (doc is null) return GestureContext.Part;

            return doc.DocumentType switch
            {
                DocumentTypeEnum.kAssemblyDocumentObject => GestureContext.Assembly,
                DocumentTypeEnum.kDrawingDocumentObject => GestureContext.Drawing,
                _ => GestureContext.Part
            };
        }
        catch
        {
            return GestureContext.Part;
        }
    }

    public static List<CommandEntry> GetAllCommands(Inventor.Application app)
    {
        var list = new List<CommandEntry>();
        try
        {
            ControlDefinitions defs = app.CommandManager.ControlDefinitions;
            foreach (ControlDefinition cd in defs)
            {
                try
                {
                    if (cd is not ButtonDefinition) continue;
                    string internalName = cd.InternalName ?? "";
                    if (string.IsNullOrWhiteSpace(internalName)) continue;

                    string display = (cd.DisplayName ?? internalName).Replace('\n', ' ').Replace('\r', ' ').Trim();
                    string cat = ClassifyCommand(internalName);
                    list.Add(new CommandEntry(internalName, display, cat));
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            SuiteLogger.Warn($"Command catalog scan partial: {ex.Message}");
        }

        return list
            .OrderBy(c => c.Category == "Design & Production Suite" ? 0 : 1)
            .ThenBy(c => c.Category)
            .ThenBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string ClassifyCommand(string internalName)
    {
        if (internalName.StartsWith("IPS:", StringComparison.OrdinalIgnoreCase)) return "Design & Production Suite";
        if (internalName.StartsWith("Sketch", StringComparison.OrdinalIgnoreCase)) return "Sketch";
        if (internalName.StartsWith("SheetMetal", StringComparison.OrdinalIgnoreCase) || internalName.StartsWith("SM", StringComparison.OrdinalIgnoreCase)) return "Sheet Metal";
        if (internalName.StartsWith("Part", StringComparison.OrdinalIgnoreCase)) return "Part / 3D Model";
        if (internalName.StartsWith("Assembly", StringComparison.OrdinalIgnoreCase)) return "Assembly";
        if (internalName.StartsWith("Drawing", StringComparison.OrdinalIgnoreCase)) return "Drawing";
        if (internalName.StartsWith("App", StringComparison.OrdinalIgnoreCase) || internalName.StartsWith("View", StringComparison.OrdinalIgnoreCase)) return "View / Inspect / General";
        return "Other Inventor";
    }

    public static bool TryExecuteCommand(Inventor.Application app, string commandInternalName, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(commandInternalName))
        {
            error = "No command assigned to this slot.";
            return false;
        }

        ControlDefinitions defs = app.CommandManager.ControlDefinitions;
        IEnumerable<string> candidates = FallbackAliases.TryGetValue(commandInternalName, out string[]? aliases)
            ? aliases
            : new[] { commandInternalName };

        foreach (string name in candidates)
        {
            try
            {
                ControlDefinition? cd = defs[name];
                if (cd is not null)
                {
                    if (!cd.Enabled)
                    {
                        error = $"Command '{cd.DisplayName?.Replace('\n', ' ')}' is not available in the current state.";
                        return false;
                    }
                    cd.Execute2(Synchronous: false);
                    return true;
                }
            }
            catch { }
        }

        error = $"Inventor command '{commandInternalName}' was not found.";
        SuiteLogger.Warn(error);
        return false;
    }

    /// <summary>
    /// Optionally pushes single-key / native shortcuts into Inventor's ControlDefinition.OverrideShortcut.
    /// </summary>
    public static void ApplyNativeInventorShortcuts(Inventor.Application app, ShortcutProfile profile)
    {
        ControlDefinitions defs = app.CommandManager.ControlDefinitions;
        foreach (KeyboardShortcutBinding kb in profile.KeyboardShortcuts.Where(k => k.SyncToInventorNative))
        {
            if (string.IsNullOrWhiteSpace(kb.KeyCombo) || string.IsNullOrWhiteSpace(kb.CommandInternalName)) continue;
            try
            {
                ControlDefinition? cd = defs[kb.CommandInternalName];
                if (cd is not null)
                {
                    cd.OverrideShortcut = kb.KeyCombo.Replace("+", "");
                }
            }
            catch (Exception ex)
            {
                SuiteLogger.Warn($"Could not sync native Inventor shortcut '{kb.KeyCombo}' -> '{kb.CommandInternalName}': {ex.Message}");
            }
        }
    }
}
