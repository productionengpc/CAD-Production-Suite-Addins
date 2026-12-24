using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Inventor;

namespace InventorProductionSuite.Core;

public enum ComponentCategory
{
    SheetMetal,
    TubeOrFrame,
    MachinedOrSolid,
    HardwareFastener,
    PurchasedComponent,
    SubAssembly
}

public sealed class ScannedComponent
{
    public string UniqueKey { get; init; } = "";
    public string PartName { get; set; } = "";
    public string FilePath { get; init; } = "";
    public string DocumentTypeLabel { get; init; } = "";
    public ComponentCategory Category { get; set; }
    public int Quantity { get; set; } = 1;
    public Document Document { get; init; } = null!;
    public PartDocument? PartDocument => Document as PartDocument;
    public AssemblyDocument? AssemblyDocument => Document as AssemblyDocument;

    // Standard & Custom iProperties
    public string PartNumber { get; set; } = "";
    public string Description { get; set; } = "";
    public string StockNumber { get; set; } = "";
    public string Material { get; set; } = "";
    public string Revision { get; set; } = "";
    public string Author { get; set; } = "";
    public string Finish { get; set; } = "";
    public string ProcessRoute { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string Notes { get; set; } = "";

    // Physical & Manufacturing Metrics
    public double MassKg { get; set; }
    public double SurfaceAreaSqM { get; set; }
    public double ThicknessMm { get; set; }
    public double BlankLengthMm { get; set; }
    public double BlankWidthMm { get; set; }
    public double FoldedLengthMm { get; set; }
    public double FoldedWidthMm { get; set; }
    public double FoldedHeightMm { get; set; }
    public double CutPerimeterMm { get; set; }
    public int PierceCount { get; set; }
    public int BendCount { get; set; }
    public double InnerBendRadiusMm { get; set; }
    public bool HasFlatPattern { get; set; }
    public string SheetMetalRule { get; set; } = "";

    // Frame / Tube specific
    public string FrameProfile { get; set; } = "";
    public double FrameCutLengthMm { get; set; }
    public double MiterAngleStartDeg { get; set; }
    public double MiterAngleEndDeg { get; set; }

    // Associated drawing status
    public string AssociatedDrawingPath { get; set; } = "";
    public bool DrawingOutOfDate { get; set; }
}

/// <summary>
/// Shared Autodesk Inventor API helper utilities for scanning assemblies, classifying components,
/// reading/writing iProperties, measuring physical &amp; sheet-metal metrics, and exporting STEP/PDF.
/// </summary>
public static class InventorHelper
{
    public const string StepTranslatorId = "{90AF7F40-0C01-11D5-8E83-0010B541CD80}";
    public const string PdfTranslatorId = "{0AC6FD96-2F4D-42CE-8BE0-8AEA580399E4}";

    private static readonly Regex HardwarePattern = new(
        @"\b(bolt|screw|nut|washer|rivet|pem|stud|standoff|insert|din|iso|ansi|asme|shcs|bhcs|fhcs|hex|m3|m4|m5|m6|m8|m10|m12|m16|circlip|dowel|pin|hinge|latch|lock|grommet|caster|bearing|o-ring|fastener|clinch)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TubeFramePattern = new(
        @"\b(rhs|shs|chs|tube|pipe|channel|angle|i-beam|h-beam|beam|c-channel|u-channel|square hollow|rectangular hollow|flat bar|round bar|extrusion|80/20|t-slot|en 10219|en 10210|aisc)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string SanitizeFileName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Unnamed";
        char[] invalid = System.IO.Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw.Trim())
        {
            sb.Append(invalid.Contains(c) ? '_' : c);
        }
        return sb.ToString().Trim();
    }

    public static string GetCleanDocumentName(Document doc)
    {
        string raw = !string.IsNullOrWhiteSpace(doc.FullFileName)
            ? System.IO.Path.GetFileNameWithoutExtension(doc.FullFileName)
            : System.IO.Path.GetFileNameWithoutExtension(doc.DisplayName);
        return SanitizeFileName(string.IsNullOrWhiteSpace(raw) ? "Document" : raw);
    }

    public static string GetDefaultOutputFolder(Document doc, string suffix)
    {
        string baseDir = !string.IsNullOrWhiteSpace(doc.FullFileName)
            ? (System.IO.Path.GetDirectoryName(doc.FullFileName) ?? System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments))
            : System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);
        return System.IO.Path.Combine(baseDir, $"{GetCleanDocumentName(doc)}_{suffix}");
    }

    /// <summary>
    /// Recursively scans an Inventor AssemblyDocument (or single PartDocument) and extracts
    /// full engineering, sheet-metal, frame, hardware, and iProperty metadata.
    /// </summary>
    public static List<ScannedComponent> ScanDocument(Document rootDoc, bool includeDeepSheetMetalMetrics = true, Action<int, int, string>? progress = null)
    {
        var map = new Dictionary<string, ScannedComponent>(StringComparer.OrdinalIgnoreCase);

        if (rootDoc is PartDocument singlePart)
        {
            ScannedComponent comp = BuildComponentFromPart(singlePart, includeDeepSheetMetalMetrics);
            map[comp.UniqueKey] = comp;
            return map.Values.ToList();
        }

        if (rootDoc is AssemblyDocument asmDoc)
        {
            var rawParts = new Dictionary<string, (Document Doc, int Qty, bool IsSubAsm)>(StringComparer.OrdinalIgnoreCase);
            TraverseOccurrences(asmDoc.ComponentDefinition.Occurrences, rawParts);

            int total = rawParts.Count;
            int idx = 0;
            foreach (var kv in rawParts)
            {
                idx++;
                progress?.Invoke(idx, total, GetCleanDocumentName(kv.Value.Doc));

                if (kv.Value.Doc is PartDocument pd)
                {
                    ScannedComponent comp = BuildComponentFromPart(pd, includeDeepSheetMetalMetrics);
                    comp.Quantity = kv.Value.Qty;
                    map[kv.Key] = comp;
                }
            }
        }

        return map.Values
            .OrderBy(c => c.Category)
            .ThenBy(c => c.Material, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.ThicknessMm)
            .ThenBy(c => c.PartName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void TraverseOccurrences(
        ComponentOccurrences occurrences,
        Dictionary<string, (Document Doc, int Qty, bool IsSubAsm)> map)
    {
        foreach (ComponentOccurrence occ in occurrences)
        {
            ProcessOccurrence(occ, map);
        }
    }

    private static void TraverseSubOccurrences(
        ComponentOccurrencesEnumerator occurrences,
        Dictionary<string, (Document Doc, int Qty, bool IsSubAsm)> map)
    {
        foreach (ComponentOccurrence occ in occurrences)
        {
            ProcessOccurrence(occ, map);
        }
    }

    private static void ProcessOccurrence(
        ComponentOccurrence occ,
        Dictionary<string, (Document Doc, int Qty, bool IsSubAsm)> map)
    {
        try
        {
            if (occ.Suppressed) return;
            if (occ.BOMStructure == BOMStructureEnum.kReferenceBOMStructure) return;

            ComponentDefinition? def = null;
            try { def = occ.Definition; } catch { return; }
            if (def is null) return;

            try
            {
                if (def.BOMStructure == BOMStructureEnum.kReferenceBOMStructure) return;
            }
            catch { }

            if (occ.DefinitionDocumentType == DocumentTypeEnum.kAssemblyDocumentObject)
            {
                bool isPurchasedSubAsm = false;
                try
                {
                    isPurchasedSubAsm = occ.BOMStructure == BOMStructureEnum.kPurchasedBOMStructure ||
                                        def.BOMStructure == BOMStructureEnum.kPurchasedBOMStructure;
                }
                catch { }

                if (!isPurchasedSubAsm && occ.SubOccurrences is not null && occ.SubOccurrences.Count > 0)
                {
                    TraverseSubOccurrences(occ.SubOccurrences, map);
                }
                return;
            }

            if (occ.DefinitionDocumentType == DocumentTypeEnum.kPartDocumentObject && def.Document is PartDocument partDoc)
            {
                Document docRef = (Document)partDoc;
                string key = GetUniqueKey(docRef);
                if (map.TryGetValue(key, out var existing))
                {
                    map[key] = (existing.Doc, existing.Qty + 1, false);
                }
                else
                {
                    map[key] = (docRef, 1, false);
                }
            }
        }
        catch (Exception ex)
        {
            SuiteLogger.Warn($"Skipped occurrence during scan: {ex.Message}");
        }
    }

    public static string GetUniqueKey(Document doc)
    {
        if (!string.IsNullOrWhiteSpace(doc.FullFileName)) return doc.FullFileName;
        return $"{doc.InternalName}|{doc.DisplayName}";
    }

    private static ScannedComponent BuildComponentFromPart(PartDocument partDoc, bool includeDeepSheetMetalMetrics)
    {
        Document doc = (Document)partDoc;
        PartComponentDefinition pDef = partDoc.ComponentDefinition;
        bool isSheetMetal = pDef is SheetMetalComponentDefinition;

        string partName = GetCleanDocumentName(doc);
        string partNumber = GetIProperty(doc, "Design Tracking Properties", "Part Number", partName);
        string description = GetIProperty(doc, "Design Tracking Properties", "Description", "");
        string stockNumber = GetIProperty(doc, "Design Tracking Properties", "Stock Number", "");
        string vendor = GetIProperty(doc, "Design Tracking Properties", "Vendor", "");
        string revision = GetIProperty(doc, "Inventor Summary Information", "Revision Number", "");
        string author = GetIProperty(doc, "Inventor Summary Information", "Author", "");
        string finish = GetCustomIProperty(doc, "Finish", GetCustomIProperty(doc, "Coating", ""));
        string route = GetCustomIProperty(doc, "ProcessRoute", GetCustomIProperty(doc, "Routing", ""));
        string notes = GetCustomIProperty(doc, "ProductionNotes", "");

        string material = GetMaterialName(partDoc);
        double massKg = GetMassKg(pDef);
        double surfaceAreaSqM = GetSurfaceAreaSqM(pDef);
        (double lenMm, double widMm, double hgtMm) = MeasureBoundingBoxMm((ComponentDefinition)pDef);

        // Detect Content Center / Purchased / Frame Generator
        bool isPurchasedBom = false;
        try { isPurchasedBom = pDef.BOMStructure == BOMStructureEnum.kPurchasedBOMStructure; } catch { }

        string gLStr = GetCustomIProperty(doc, "G_L", "");
        string gDesc = GetCustomIProperty(doc, "G_DESCRIPTION", "");
        bool hasFrameLength = TryParseInventorLengthMm(gLStr, out double gLengthMm);

        ComponentCategory category = ClassifyPart(
            isSheetMetal,
            isPurchasedBom,
            hasFrameLength,
            partDoc.FullFileName ?? "",
            partName,
            description,
            stockNumber,
            gDesc);

        var comp = new ScannedComponent
        {
            UniqueKey = GetUniqueKey(doc),
            PartName = partName,
            FilePath = partDoc.FullFileName ?? "",
            DocumentTypeLabel = isSheetMetal ? "Sheet Metal" : "Part",
            Category = category,
            Quantity = 1,
            Document = doc,
            PartNumber = string.IsNullOrWhiteSpace(partNumber) ? partName : partNumber,
            Description = description,
            StockNumber = stockNumber,
            Material = material,
            Revision = revision,
            Author = author,
            Finish = finish,
            ProcessRoute = string.IsNullOrWhiteSpace(route) ? SuggestDefaultRoute(category) : route,
            Vendor = vendor,
            Notes = notes,
            MassKg = massKg,
            SurfaceAreaSqM = surfaceAreaSqM,
            FoldedLengthMm = lenMm,
            FoldedWidthMm = widMm,
            FoldedHeightMm = hgtMm
        };

        // Frame / Tube metrics
        if (category == ComponentCategory.TubeOrFrame)
        {
            comp.FrameCutLengthMm = hasFrameLength && gLengthMm > 0 ? gLengthMm : Math.Max(lenMm, Math.Max(widMm, hgtMm));
            comp.FrameProfile = !string.IsNullOrWhiteSpace(stockNumber)
                ? stockNumber
                : (!string.IsNullOrWhiteSpace(gDesc) ? gDesc : (!string.IsNullOrWhiteSpace(description) ? description : $"{Math.Round(widMm, 1)}x{Math.Round(hgtMm, 1)}"));

            TryParseAngleDeg(GetCustomIProperty(doc, "CUTDETAIL1", ""), out double a1);
            TryParseAngleDeg(GetCustomIProperty(doc, "CUTDETAIL2", ""), out double a2);
            comp.MiterAngleStartDeg = a1;
            comp.MiterAngleEndDeg = a2;
        }

        // Sheet Metal metrics
        if (pDef is SheetMetalComponentDefinition smDef)
        {
            comp.ThicknessMm = GetSheetThicknessMm(smDef);
            comp.HasFlatPattern = smDef.HasFlatPattern;
            try { comp.SheetMetalRule = smDef.ActiveSheetMetalStyle?.Name ?? ""; } catch { }
            try { comp.InnerBendRadiusMm = Math.Round(Convert.ToDouble(smDef.BendRadius.Value) * 10.0, 3); } catch { }

            if (includeDeepSheetMetalMetrics)
            {
                PopulateSheetMetalMetrics(partDoc, smDef, comp);
            }
            else if (smDef.HasFlatPattern)
            {
                TryReadExistingFlatMetrics(smDef, comp);
            }
        }

        // Associated drawing check
        if (!string.IsNullOrWhiteSpace(comp.FilePath))
        {
            FindAssociatedDrawing(comp);
        }

        return comp;
    }

    public static ComponentCategory ClassifyPart(
        bool isSheetMetal,
        bool isPurchasedBom,
        bool hasFrameLengthProp,
        string filePath,
        string partName,
        string description,
        string stockNumber,
        string gDescription)
    {
        if (isSheetMetal) return ComponentCategory.SheetMetal;

        string combined = $"{partName} {description} {stockNumber} {gDescription}".Replace('_', ' ');
        bool isContentCenter = filePath.Contains("Content Center", StringComparison.OrdinalIgnoreCase);

        if (hasFrameLengthProp || TubeFramePattern.IsMatch(combined))
        {
            if (!HardwarePattern.IsMatch(combined))
                return ComponentCategory.TubeOrFrame;
        }

        if (HardwarePattern.IsMatch(combined))
            return ComponentCategory.HardwareFastener;

        if (isContentCenter || isPurchasedBom)
            return ComponentCategory.PurchasedComponent;

        return ComponentCategory.MachinedOrSolid;
    }

    public static string SuggestDefaultRoute(ComponentCategory category) => category switch
    {
        ComponentCategory.SheetMetal => "Laser -> Bend -> Weld -> Paint",
        ComponentCategory.TubeOrFrame => "Saw/Tube Laser -> Weld -> Paint",
        ComponentCategory.MachinedOrSolid => "CNC Machining -> Deburr",
        ComponentCategory.HardwareFastener => "Stock / Hardware Kit",
        ComponentCategory.PurchasedComponent => "Purchase / Assembly",
        _ => "Assembly"
    };

    private static void PopulateSheetMetalMetrics(PartDocument partDoc, SheetMetalComponentDefinition smDef, ScannedComponent comp)
    {
        bool wasFlat = false;
        bool entered = false;
        try
        {
            wasFlat = partDoc.ActivatedObject is FlatPattern;
            if (!smDef.HasFlatPattern)
            {
                try
                {
                    smDef.Unfold();
                    entered = true;
                    comp.HasFlatPattern = true;
                }
                catch
                {
                    comp.HasFlatPattern = false;
                    return;
                }
            }

            TryReadExistingFlatMetrics(smDef, comp);
        }
        catch (Exception ex)
        {
            SuiteLogger.Warn($"Sheet metal metrics extraction partial for '{comp.PartName}': {ex.Message}");
        }
        finally
        {
            if (entered && !wasFlat && smDef.HasFlatPattern)
            {
                try { smDef.FlatPattern.ExitEdit(); } catch { }
            }
        }
    }

    private static void TryReadExistingFlatMetrics(SheetMetalComponentDefinition smDef, ScannedComponent comp)
    {
        if (!smDef.HasFlatPattern) return;
        FlatPattern fp = smDef.FlatPattern;

        try
        {
            double l = Math.Abs(fp.Length) * 10.0;
            double w = Math.Abs(fp.Width) * 10.0;
            comp.BlankLengthMm = Math.Round(Math.Max(l, w), 2);
            comp.BlankWidthMm = Math.Round(Math.Min(l, w), 2);
        }
        catch
        {
            try
            {
                Box b = fp.RangeBox;
                double dx = Math.Abs(b.MaxPoint.X - b.MinPoint.X) * 10.0;
                double dy = Math.Abs(b.MaxPoint.Y - b.MinPoint.Y) * 10.0;
                comp.BlankLengthMm = Math.Round(Math.Max(dx, dy), 2);
                comp.BlankWidthMm = Math.Round(Math.Min(dx, dy), 2);
            }
            catch { }
        }

        // Count unique top-face bends
        try
        {
            int topBends = 0;
            int totalBends = 0;
            foreach (FlatBendResult fbr in fp.FlatBendResults)
            {
                totalBends++;
                bool onBottom = false;
                try { onBottom = fbr.IsOnBottomFace; } catch { }
                if (!onBottom) topBends++;
            }
            comp.BendCount = topBends > 0 ? topBends : totalBends / 2;
        }
        catch { }

        // Estimate laser cut perimeter and pierce count from top flat face loops
        try
        {
            Face? topFace = fp.TopFace;
            if (topFace is not null)
            {
                int loopCount = 0;
                double totalPerimeterMm = 0.0;
                foreach (EdgeLoop loop in topFace.EdgeLoops)
                {
                    loopCount++;
                    foreach (Edge edge in loop.Edges)
                    {
                        try
                        {
                            CurveEvaluator eval = edge.Evaluator;
                            eval.GetParamExtents(out double minP, out double maxP);
                            eval.GetLengthAtParam(minP, maxP, out double lenCm);
                            totalPerimeterMm += Math.Abs(lenCm) * 10.0;
                        }
                        catch { }
                    }
                }
                comp.PierceCount = Math.Max(1, loopCount);
                comp.CutPerimeterMm = Math.Round(totalPerimeterMm, 1);
            }
        }
        catch
        {
            // Fallback rectangle perimeter estimate
            comp.PierceCount = 1;
            comp.CutPerimeterMm = Math.Round(2.0 * (comp.BlankLengthMm + comp.BlankWidthMm), 1);
        }
    }

    private static void FindAssociatedDrawing(ScannedComponent comp)
    {
        try
        {
            string idw = System.IO.Path.ChangeExtension(comp.FilePath, ".idw");
            string dwg = System.IO.Path.ChangeExtension(comp.FilePath, ".dwg");
            string? found = System.IO.File.Exists(idw) ? idw : (System.IO.File.Exists(dwg) ? dwg : null);
            if (found is not null)
            {
                comp.AssociatedDrawingPath = found;
                DateTime modelTime = System.IO.File.GetLastWriteTimeUtc(comp.FilePath);
                DateTime dwgTime = System.IO.File.GetLastWriteTimeUtc(found);
                // Flag if model is more than 2 minutes newer than drawing
                comp.DrawingOutOfDate = (modelTime - dwgTime) > TimeSpan.FromMinutes(2);
            }
        }
        catch { }
    }

    public static double GetSheetThicknessMm(SheetMetalComponentDefinition smDef)
    {
        try
        {
            return Math.Round(Convert.ToDouble(smDef.Thickness.Value) * 10.0, 3);
        }
        catch
        {
            return 0.0;
        }
    }

    public static string GetMaterialName(PartDocument partDoc)
    {
        try
        {
            if (partDoc.ActiveMaterial is not null && !string.IsNullOrWhiteSpace(partDoc.ActiveMaterial.DisplayName))
                return partDoc.ActiveMaterial.DisplayName.Trim();
        }
        catch { }

        try
        {
            string mat = GetIProperty((Document)partDoc, "Design Tracking Properties", "Material", "");
            if (!string.IsNullOrWhiteSpace(mat)) return mat;
        }
        catch { }

        return "Mild Steel";
    }

    public static double GetMassKg(PartComponentDefinition def)
    {
        try
        {
            return Math.Round(def.MassProperties.Mass, 4);
        }
        catch
        {
            return 0.0;
        }
    }

    public static double GetSurfaceAreaSqM(PartComponentDefinition def)
    {
        try
        {
            // Inventor internal area is cm^2 -> / 10000 for m^2
            return Math.Round(def.MassProperties.Area / 10000.0, 4);
        }
        catch
        {
            return 0.0;
        }
    }

    public static (double LengthMm, double WidthMm, double HeightMm) MeasureBoundingBoxMm(ComponentDefinition def)
    {
        try
        {
            Box b = def.RangeBox;
            double[] dims =
            {
                Math.Abs(b.MaxPoint.X - b.MinPoint.X) * 10.0,
                Math.Abs(b.MaxPoint.Y - b.MinPoint.Y) * 10.0,
                Math.Abs(b.MaxPoint.Z - b.MinPoint.Z) * 10.0
            };
            Array.Sort(dims);
            return (Math.Round(dims[2], 2), Math.Round(dims[1], 2), Math.Round(dims[0], 2));
        }
        catch
        {
            return (0, 0, 0);
        }
    }

    public static string GetIProperty(Document doc, string propSetName, string propName, string fallback = "")
    {
        try
        {
            PropertySet ps = doc.PropertySets[propSetName];
            Property p = ps[propName];
            return p.Value?.ToString()?.Trim() ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    public static bool SetIProperty(Document doc, string propSetName, string propName, object value)
    {
        try
        {
            PropertySet ps = doc.PropertySets[propSetName];
            Property p = ps[propName];
            p.Value = value;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string GetCustomIProperty(Document doc, string propName, string fallback = "")
    {
        try
        {
            PropertySet ps = doc.PropertySets["Inventor User Defined Properties"];
            Property p = ps[propName];
            return p.Value?.ToString()?.Trim() ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    public static bool SetCustomIProperty(Document doc, string propName, object value)
    {
        try
        {
            PropertySet ps = doc.PropertySets["Inventor User Defined Properties"];
            try
            {
                Property existing = ps[propName];
                existing.Value = value;
            }
            catch
            {
                ps.Add(value, propName);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryExportStep(Inventor.Application app, Document doc, string outputStepPath, out string? error)
    {
        error = null;
        try
        {
            if (app.ApplicationAddIns.ItemById[StepTranslatorId] is not TranslatorAddIn stepAddin)
            {
                error = "STEP Translator Add-in not found in Inventor.";
                return false;
            }

            string? dir = System.IO.Path.GetDirectoryName(outputStepPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            TranslationContext ctx = app.TransientObjects.CreateTranslationContext();
            ctx.Type = IOMechanismEnum.kFileBrowseIOMechanism;

            NameValueMap options = app.TransientObjects.CreateNameValueMap();
            if (stepAddin.HasSaveCopyAsOptions[doc, ctx, options])
            {
                options.Value["ApplicationProtocolType"] = 3; // AP214
            }

            DataMedium medium = app.TransientObjects.CreateDataMedium();
            medium.FileName = outputStepPath;

            stepAddin.SaveCopyAs(doc, ctx, options, medium);
            return System.IO.File.Exists(outputStepPath);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool TryExportDrawingPdf(Inventor.Application app, DrawingDocument drawingDoc, string outputPdfPath, out string? error)
    {
        error = null;
        try
        {
            if (app.ApplicationAddIns.ItemById[PdfTranslatorId] is not TranslatorAddIn pdfAddin)
            {
                error = "PDF Translator Add-in not found in Inventor.";
                return false;
            }

            string? dir = System.IO.Path.GetDirectoryName(outputPdfPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            TranslationContext ctx = app.TransientObjects.CreateTranslationContext();
            ctx.Type = IOMechanismEnum.kFileBrowseIOMechanism;

            NameValueMap options = app.TransientObjects.CreateNameValueMap();
            if (pdfAddin.HasSaveCopyAsOptions[drawingDoc, ctx, options])
            {
                options.Value["All_Color_AS_Black"] = 0;
                options.Value["Remove_Line_Weights"] = 0;
                options.Value["Vector_Resolution"] = 400;
                options.Value["Sheet_Range"] = PrintRangeEnum.kPrintAllSheets;
            }

            DataMedium medium = app.TransientObjects.CreateDataMedium();
            medium.FileName = outputPdfPath;

            pdfAddin.SaveCopyAs(drawingDoc, ctx, options, medium);
            return System.IO.File.Exists(outputPdfPath);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool TryParseInventorLengthMm(string raw, out double mm)
    {
        mm = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim().ToLowerInvariant();
        double mult = 1.0;
        if (s.EndsWith("mm")) { s = s[..^2].Trim(); mult = 1.0; }
        else if (s.EndsWith("cm")) { s = s[..^2].Trim(); mult = 10.0; }
        else if (s.EndsWith("in")) { s = s[..^2].Trim(); mult = 25.4; }
        else if (s.EndsWith("m")) { s = s[..^1].Trim(); mult = 1000.0; }

        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
        {
            mm = Math.Round(val * mult, 2);
            return mm > 0;
        }
        return false;
    }

    private static bool TryParseAngleDeg(string raw, out double deg)
    {
        deg = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        // Extract first number from strings like "Miter 45.00 deg"
        var sb = new StringBuilder();
        bool started = false;
        foreach (char c in raw)
        {
            if (char.IsDigit(c) || c == '.' || (c == '-' && !started))
            {
                sb.Append(c);
                started = true;
            }
            else if (started) break;
        }
        return double.TryParse(sb.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out deg);
    }
}
