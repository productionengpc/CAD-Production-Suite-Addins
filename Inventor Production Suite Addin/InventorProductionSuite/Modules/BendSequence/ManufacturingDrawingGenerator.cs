using System.Globalization;
using System.Text;
using Inventor;

namespace SheetMetalBendSequenceAddin;

public sealed class SheetRenderStats
{
    public int ViewsCreated { get; set; }
    public int BendNotesCreated { get; set; }
    public int DimensionsCreated { get; set; }
    public int CentermarksCreated { get; set; }
    public int HoleCalloutsCreated { get; set; }
    public int GdtFramesCreated { get; set; }
    public bool BendTableCreated { get; set; }
    public bool Sheet2Created { get; set; }
    public string ResolvedScaleLabel { get; set; } = "1:1";
}

/// <summary>
/// Generates GD&amp;T-compliant, clash-free Autodesk Inventor Sheet Metal drawings (.idw + optional .pdf/.html)
/// with 100% Barlow typography, 1:1-first scaling, Bend ID-only flat callouts (when Bend Sequence Table is present),
/// custom Barlow Title Block (Made By Ajay Oli, Thickness, Qty, Scale, Confidentiality Notice),
/// native GD&amp;T Datums [A][B][C] &amp; Feature Control Frames, and support for multi-sheet thickness-grouped batch files.
/// </summary>
public static class ManufacturingDrawingGenerator
{
    private const string PdfTranslatorAddInId = "{0AC6FD96-2F4D-42CE-8BE0-8AEA580399E4}";

    public static List<string> DiscoverDrawingTemplates(Inventor.Application? inventorApp = null)
    {
        var results = new List<string>();
        var roots = new List<string>();

        try
        {
            if (inventorApp is not null)
            {
                string tplPath = inventorApp.FileLocations.TemplatesPath;
                if (!string.IsNullOrWhiteSpace(tplPath) && Directory.Exists(tplPath))
                {
                    roots.Add(tplPath);
                }
            }
        }
        catch { }

        string[] fallbackRoots =
        {
            @"C:\Users\Public\Documents\Autodesk\Inventor 2025\Templates",
            @"C:\Users\Public\Documents\Autodesk\Inventor 2026\Templates"
        };
        foreach (string r in fallbackRoots)
        {
            if (Directory.Exists(r) && !roots.Contains(r, StringComparer.OrdinalIgnoreCase))
            {
                roots.Add(r);
            }
        }

        foreach (string root in roots)
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(root, "*.idw", SearchOption.AllDirectories))
                {
                    if (!results.Contains(file, StringComparer.OrdinalIgnoreCase))
                    {
                        results.Add(file);
                    }
                }
            }
            catch { }
        }

        return results
            .OrderByDescending(p => p.EndsWith(@"\Metric\ISO.idw", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(p => p.EndsWith(@"\Metric\ANSI (mm).idw", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(p => p.IndexOf("Metric", StringComparison.OrdinalIgnoreCase) >= 0)
            .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string FormatThicknessTag(double thicknessMm) =>
        string.Format(CultureInfo.InvariantCulture, "{0:0.##}mm", Math.Round(thicknessMm, 2));

    /// <summary>
    /// Builds a drawing filename with optional sheet thickness prefix or suffix (matching SheetMetalDxfAddin):
    /// Prefix: "2mm_PartName.idw"  |  Suffix: "PartName_2mm.idw"  |  None: "PartName.idw"
    /// </summary>
    public static string BuildDrawingFileName(
        string baseName,
        double thicknessMm,
        bool includeThickness,
        ThicknessNamePosition thicknessPosition = ThicknessNamePosition.Prefix,
        string extension = ".idw")
    {
        string cleanName = SheetMetalBendAnalyzer.SanitizeFileName(string.IsNullOrWhiteSpace(baseName) ? "SheetMetalDrawing" : baseName);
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

        if (!string.IsNullOrEmpty(extension))
        {
            sb.Append(extension.StartsWith('.') ? extension : "." + extension);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Creates a complete manufacturing drawing for a single Sheet Metal part.
    /// By default (SaveDrawingAutomatically == false), opens the drawing UNSAVED in Inventor
    /// with DisplayName pre-set to the thickness-formatted filename so the engineer can review before saving.
    /// </summary>
    public static DrawingGenerationResult Generate(
        Inventor.Application inventorApp,
        PartDocument partDoc,
        BendSequencePlan plan,
        BendSequenceSettings settings,
        string suggestedOutputIdwPath)
    {
        var warnings = new List<string>();
        string fontName = ResolveFontName(settings, warnings);

        bool bendOrderWritten = false;
        if (settings.WriteBendOrderToPart && plan.Steps.Count > 0)
        {
            bendOrderWritten = SheetMetalBendAnalyzer.ApplyBendSequenceToPart(partDoc, plan);
            if (!bendOrderWritten)
            {
                warnings.Add("Could not write bend order back into the .ipt FlatPattern (part may be read-only).");
            }
        }

        // If reviewing before saving, ALWAYS create the drawing visible so the user can inspect it!
        bool createVisible = !settings.SaveDrawingAutomatically || settings.KeepDrawingOpenInInventor;
        DrawingDocument drawingDoc = CreateDrawingDocument(inventorApp, settings, fontName, out BarlowStyleSet barlowStyles, createVisible);
        Sheet sheet1 = drawingDoc.ActiveSheet;
        PreferredSheetSize resolvedSize = DrawingLayoutCalculator.ResolveSheetSize(
            settings.SheetSize, plan.Part, plan.Steps.Count);

        SheetRenderStats stats = PopulatePartOnSheet(
            inventorApp,
            drawingDoc,
            sheet1,
            partDoc,
            plan,
            settings,
            barlowStyles,
            fontName,
            resolvedSize,
            quantity: Math.Max(1, settings.PartQuantity),
            sheetLabel: plan.Part.PartName,
            allowStepByStepSheet2: settings.IncludeStepByStepSheet2,
            warnings: warnings);

        if (settings.UseCustomBarlowTitleBlock)
        {
            BarlowTitleBlockBuilder.RefreshSheetNumbers(drawingDoc);
        }

        if (settings.EnforceBarlowFontEverywhere)
        {
            foreach (Sheet s in drawingDoc.Sheets)
            {
                BarlowFontEnforcer.EnforceSheetEntitiesBarlow(s, barlowStyles, fontName);
            }
        }

        // Pre-set suggested thickness-tagged DisplayName and save metadata so Save / Save As defaults cleanly
        string suggestedFileName = !string.IsNullOrWhiteSpace(suggestedOutputIdwPath)
            ? System.IO.Path.GetFileNameWithoutExtension(suggestedOutputIdwPath)
            : BuildDrawingFileName(plan.Part.PartName, plan.Part.ThicknessMm, settings.AppendThicknessToFilename, settings.ThicknessPosition, extension: "");
        string suggestedDir = !string.IsNullOrWhiteSpace(suggestedOutputIdwPath)
            ? (System.IO.Path.GetDirectoryName(suggestedOutputIdwPath) ?? SheetMetalBendAnalyzer.GetDefaultOutputDirectory(partDoc))
            : SheetMetalBendAnalyzer.GetDefaultOutputDirectory(partDoc);

        ApplySuggestedSaveMetadata(drawingDoc, suggestedFileName, plan.Part.PartName, plan.Part.ThicknessMm, suggestedDir);

        try { sheet1.Activate(); } catch { }
        try { drawingDoc.Update2(AcceptErrorsAndContinue: true); } catch { }

        string savedIdwPath = "";
        string savedPdfPath = "";
        string savedHtmlPath = "";

        if (settings.SaveDrawingAutomatically && !string.IsNullOrWhiteSpace(suggestedOutputIdwPath))
        {
            string? outDir = System.IO.Path.GetDirectoryName(suggestedOutputIdwPath);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

            drawingDoc.SaveAs(suggestedOutputIdwPath, SaveCopyAs: false);
            savedIdwPath = suggestedOutputIdwPath;

            if (settings.ExportPdfAlongsideDrawing)
            {
                string pdfPath = System.IO.Path.ChangeExtension(suggestedOutputIdwPath, ".pdf");
                if (TryExportPdf(inventorApp, drawingDoc, pdfPath, out string? pdfErr))
                {
                    savedPdfPath = pdfPath;
                }
                else if (!string.IsNullOrEmpty(pdfErr))
                {
                    warnings.Add($"PDF export skipped: {pdfErr}");
                }
            }

            if (settings.ExportHtmlSetupSheet)
            {
                try
                {
                    string htmlPath = System.IO.Path.Combine(
                        System.IO.Path.GetDirectoryName(suggestedOutputIdwPath) ?? "",
                        $"{System.IO.Path.GetFileNameWithoutExtension(suggestedOutputIdwPath)}_BendSetupSheet.html");
                    savedHtmlPath = BendSetupSheetExporter.ExportHtmlSetupSheet(plan, settings, htmlPath);
                }
                catch (Exception ex)
                {
                    warnings.Add($"HTML Setup Sheet export skipped: {ex.Message}");
                }
            }

            if (!settings.KeepDrawingOpenInInventor)
            {
                try { drawingDoc.Close(SkipSave: true); } catch { }
            }
        }
        else
        {
            // Keep open and active in Inventor for user review before saving!
            try { drawingDoc.Activate(); } catch { }
        }

        return new DrawingGenerationResult
        {
            Success = true,
            DrawingPath = savedIdwPath,
            PdfPath = savedPdfPath,
            HtmlSetupSheetPath = savedHtmlPath,
            SheetSizeLabel = $"{resolvedSize} ({stats.ResolvedScaleLabel})",
            AppliedFont = fontName,
            ViewsCreated = stats.ViewsCreated,
            BendNotesCreated = stats.BendNotesCreated,
            DimensionsCreated = stats.DimensionsCreated,
            CentermarksCreated = stats.CentermarksCreated,
            HoleCalloutsCreated = stats.HoleCalloutsCreated,
            TextStylesConvertedToBarlow = barlowStyles.StylesConvertedCount,
            BendTableCreated = stats.BendTableCreated,
            Sheet2Created = stats.Sheet2Created,
            BendOrderWrittenToPart = bendOrderWritten,
            Warnings = warnings
        };
    }

    public static void ApplySuggestedSaveMetadata(
        DrawingDocument drawingDoc,
        string suggestedDisplayName,
        string rawBaseName,
        double thicknessMm,
        string suggestedDirectory)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(suggestedDisplayName))
            {
                drawingDoc.DisplayName = suggestedDisplayName;
            }
        }
        catch { }

        try
        {
            PropertySet custom = drawingDoc.PropertySets["Inventor User Defined Properties"];
            UpsertCustomProp(custom, "SuggestedBaseName", rawBaseName);
            UpsertCustomProp(custom, "SuggestedThicknessMm", thicknessMm.ToString("0.###", CultureInfo.InvariantCulture));
            UpsertCustomProp(custom, "SuggestedOutputDir", suggestedDirectory);
        }
        catch { }
    }

    /// <summary>
    /// Creates a new DrawingDocument, configures projection &amp; Barlow styles, ready for single-part or multi-sheet batch population.
    /// </summary>
    public static DrawingDocument CreateDrawingDocument(
        Inventor.Application inventorApp,
        BendSequenceSettings settings,
        string fontName,
        out BarlowStyleSet barlowStyles,
        bool? visibleOverride = null)
    {
        string templatePath = ResolveTemplatePath(inventorApp, settings.DrawingTemplatePath);
        bool createVisible = visibleOverride ?? (!settings.SaveDrawingAutomatically || settings.KeepDrawingOpenInInventor);
        DrawingDocument drawingDoc = (DrawingDocument)inventorApp.Documents.Add(
            DocumentTypeEnum.kDrawingDocumentObject,
            templatePath,
            CreateVisible: createVisible);

        ApplyProjectionStandard(drawingDoc, settings.ProjectionMode);

        barlowStyles = settings.EnforceBarlowFontEverywhere
            ? BarlowFontEnforcer.EnforceDocumentStyles(drawingDoc, fontName)
            : new BarlowStyleSet();

        return drawingDoc;
    }

    /// <summary>
    /// Creates an additional blank sheet inside an existing DrawingDocument (used for multi-sheet thickness-grouped batch files).
    /// </summary>
    public static Sheet AddBlankSheet(
        DrawingDocument drawingDoc,
        Sheet templateSheet,
        PreferredSheetSize sheetSize,
        string sheetName)
    {
        DrawingSheetSizeEnum sizeEnum = ToSheetSizeEnum(sheetSize);
        Sheet newSheet = drawingDoc.Sheets.Add(
            sizeEnum,
            PageOrientationTypeEnum.kLandscapePageOrientation,
            SanitizeSheetName(sheetName));

        // Copy border from Sheet 1
        try
        {
            if (templateSheet.Border is not null)
            {
                if (templateSheet.Border.Definition.IsDefault)
                    newSheet.AddDefaultBorder();
                else
                    newSheet.AddBorder(templateSheet.Border.Definition);
            }
        }
        catch { }

        return newSheet;
    }

    /// <summary>
    /// Populates a single sheet with all manufacturing views, Bend ID-only callouts, clash-free dimensions,
    /// GD&amp;T Datums [A][B][C] &amp; Feature Control Frames, Bend Sequence Table, Manufacturing Notes, and Barlow Title Block.
    /// </summary>
    public static SheetRenderStats PopulatePartOnSheet(
        Inventor.Application inventorApp,
        DrawingDocument drawingDoc,
        Sheet sheet,
        PartDocument partDoc,
        BendSequencePlan plan,
        BendSequenceSettings settings,
        BarlowStyleSet barlowStyles,
        string fontName,
        PreferredSheetSize resolvedSize,
        int quantity,
        string sheetLabel,
        bool allowStepByStepSheet2,
        List<string> warnings)
    {
        var stats = new SheetRenderStats();
        TransientGeometry tg = inventorApp.TransientGeometry;

        try { sheet.Activate(); } catch { }
        try { sheet.Name = SanitizeSheetName(sheetLabel); } catch { }
        ApplySheetSize(sheet, resolvedSize);

        // Determine Title Block dimensions before computing view zones
        double tbHeightCm = settings.UseCustomBarlowTitleBlock ? BarlowTitleBlockBuilder.HeightCm : 4.8;
        double tbWidthCm = settings.UseCustomBarlowTitleBlock ? BarlowTitleBlockBuilder.WidthCm : 18.5;

        if (!settings.UseCustomBarlowTitleBlock)
        {
            try
            {
                if (sheet.TitleBlock is not null)
                {
                    Box2d tbBox = sheet.TitleBlock.RangeBox;
                    tbHeightCm = Math.Max(3.4, tbBox.MaxPoint.Y - tbBox.MinPoint.Y);
                    tbWidthCm = Math.Max(14.0, tbBox.MaxPoint.X - tbBox.MinPoint.X);
                }
            }
            catch { }
        }

        DrawingLayoutPlan layout = DrawingLayoutCalculator.CalculateLayout(
            plan.Part,
            plan.Steps.Count,
            settings,
            actualSheetWidthCm: sheet.Width,
            actualSheetHeightCm: sheet.Height,
            titleBlockHeightCm: tbHeightCm,
            titleBlockWidthCm: tbWidthCm);

        // 1. Place Folded Orthographic Views (Front, Top, Right) — skipped in Flat+Iso+BendTable-only mode!
        DrawingView? frontView = null;
        DrawingView? topView = null;
        DrawingView? rightView = null;
        double primaryScale = layout.IsFlatIsoRightColumnLayout ? layout.FlatScale : layout.OrthoScale;

        if (settings.IncludeOrthographicViews && !settings.IsFlatIsoBendTableOnlyMode)
        {
            DrawingViewStyleEnum orthoStyle = settings.ShowHiddenLinesOnOrtho
                ? DrawingViewStyleEnum.kHiddenLineDrawingViewStyle
                : DrawingViewStyleEnum.kHiddenLineRemovedDrawingViewStyle;

            try
            {
                frontView = sheet.DrawingViews.AddBaseView(
                    (_Document)partDoc,
                    tg.CreatePoint2d(layout.FrontViewCenterCm.X, layout.FrontViewCenterCm.Y),
                    layout.OrthoScale,
                    ViewOrientationTypeEnum.kFrontViewOrientation,
                    orthoStyle);
                ConfigureView(frontView, "FRONT VIEW", showScale: true, showTangentEdges: false, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere);
                stats.ViewsCreated++;

                try
                {
                    topView = sheet.DrawingViews.AddProjectedView(
                        frontView,
                        tg.CreatePoint2d(layout.TopViewCenterCm.X, layout.TopViewCenterCm.Y),
                        DrawingViewStyleEnum.kFromBaseDrawingViewStyle);
                    ConfigureView(topView, "TOP VIEW", showScale: false, showTangentEdges: false, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere);
                    stats.ViewsCreated++;
                }
                catch (Exception ex) { warnings.Add($"Top projected view skipped: {ex.Message}"); }

                try
                {
                    rightView = sheet.DrawingViews.AddProjectedView(
                        frontView,
                        tg.CreatePoint2d(layout.RightViewCenterCm.X, layout.RightViewCenterCm.Y),
                        DrawingViewStyleEnum.kFromBaseDrawingViewStyle);
                    ConfigureView(rightView, "RIGHT VIEW", showScale: false, showTangentEdges: false, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere);
                    stats.ViewsCreated++;
                }
                catch (Exception ex) { warnings.Add($"Right projected view skipped: {ex.Message}"); }

                // Fit cleanly inside orthoZone (1:1 first, reducing only as needed, with generous gaps for dims + GD&T!)
                RefitOrthographicTriplet(frontView, topView, rightView, layout.OrthoZoneCm, tg);
                primaryScale = frontView.Scale;

                // Update Front View label text with final refitted scale and place ALL ortho labels BELOW their views!
                UpdateViewLabelBelow(frontView, "FRONT VIEW", showScale: true, bottomClearanceCm: 0.55, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere, tg);
                if (topView is not null)
                    UpdateViewLabelBelow(topView, "TOP VIEW", showScale: false, bottomClearanceCm: 0.45, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere, tg);
                if (rightView is not null)
                    UpdateViewLabelBelow(rightView, "RIGHT VIEW", showScale: false, bottomClearanceCm: 0.55, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere, tg);

                if (settings.IncludeOverallDimensions)
                {
                    stats.DimensionsCreated += AddOverallViewDimensions(
                        sheet, frontView, tg, barlowStyles,
                        addHorizontal: true, addVertical: true,
                        topOffsetCm: 0.85, leftOffsetCm: 1.05);
                    if (rightView is not null)
                    {
                        stats.DimensionsCreated += AddOverallViewDimensions(
                            sheet, rightView, tg, barlowStyles,
                            addHorizontal: true, addVertical: false,
                            topOffsetCm: 0.85, leftOffsetCm: 1.05);
                    }
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"Orthographic views warning: {ex.Message}");
                AddinLogger.Warn($"Orthographic views error: {ex.Message}");
            }
        }

        // 2. Place Shaded Isometric 3D Reference View (for standard layout, placed now; for Flat+Iso+BendTable layout, placed right after Bend Sequence Table so it fits cleanly below the actual table height!)
        if (settings.IncludeIsometricView && !layout.IsFlatIsoRightColumnLayout &&
            layout.IsoZoneCm.Width > 1.0 && layout.IsoZoneCm.Height > 1.0)
        {
            try
            {
                DrawingView isoView = sheet.DrawingViews.AddBaseView(
                    (_Document)partDoc,
                    tg.CreatePoint2d(layout.IsoViewCenterCm.X, layout.IsoViewCenterCm.Y),
                    layout.IsoScale,
                    ViewOrientationTypeEnum.kIsoTopRightViewOrientation,
                    DrawingViewStyleEnum.kShadedDrawingViewStyle);
                ConfigureView(isoView, "ISOMETRIC VIEW", showScale: true, showTangentEdges: true, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere);
                RefitSingleView(isoView, layout.IsoZoneCm, tg, marginFactorW: 0.78, marginFactorH: 0.66, yBiasCm: 0.25);
                UpdateViewLabelBelow(isoView, "ISOMETRIC VIEW", showScale: true, bottomClearanceCm: 0.45, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere, tg);
                stats.ViewsCreated++;
            }
            catch (Exception ex)
            {
                warnings.Add($"Isometric view warning: {ex.Message}");
            }
        }

        // 2B. Place Dedicated DATUM-ONLY REFERENCE VIEW (only in GD&T Datums + Tolerances mode)
        DrawingView? datumOnlyView = null;
        if (settings.IncludeDatumReferenceView && settings.IncludeDatums &&
            layout.DatumZoneCm.Width > 1.0 && layout.DatumZoneCm.Height > 1.0)
        {
            try
            {
                datumOnlyView = sheet.DrawingViews.AddBaseView(
                    (_Document)partDoc,
                    tg.CreatePoint2d(layout.DatumViewCenterCm.X, layout.DatumViewCenterCm.Y),
                    layout.DatumScale,
                    ViewOrientationTypeEnum.kIsoTopRightViewOrientation,
                    DrawingViewStyleEnum.kHiddenLineRemovedDrawingViewStyle);
                ConfigureView(datumOnlyView, "DATUM REFERENCE VIEW", showScale: false, showTangentEdges: false, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere);
                RefitSingleView(datumOnlyView, layout.DatumZoneCm, tg, marginFactorW: 0.56, marginFactorH: 0.52, yBiasCm: 0.20);
                UpdateViewLabelBelow(datumOnlyView, "DATUM REFERENCE VIEW (A-B-C)", showScale: false, bottomClearanceCm: 0.55, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere, tg);
                stats.ViewsCreated++;
            }
            catch (Exception ex)
            {
                warnings.Add($"Datum Reference view warning: {ex.Message}");
            }
        }

        // 3. Place Flat Pattern View with ZERO-CLASH Dedicated Annotation Bands
        DrawingView? flatView = null;
        if (settings.IncludeFlatPatternView)
        {
            try
            {
                NameValueMap flatOptions = inventorApp.TransientObjects.CreateNameValueMap();
                flatOptions.Add("SheetMetalFoldedModel", false);

                flatView = sheet.DrawingViews.AddBaseView(
                    (_Document)partDoc,
                    tg.CreatePoint2d(layout.FlatViewCenterCm.X, layout.FlatViewCenterCm.Y),
                    layout.FlatScale,
                    ViewOrientationTypeEnum.kDefaultViewOrientation,
                    DrawingViewStyleEnum.kHiddenLineRemovedDrawingViewStyle,
                    AdditionalOptions: flatOptions);

                try { flatView.DisplayBendExtents = false; } catch { }
                try { flatView.DisplayTangentEdges = false; } catch { }

                ConfigureView(flatView, "FLAT PATTERN", showScale: true, showTangentEdges: false, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere);
                // In Flat+Iso+BendTable-only mode, Flat Pattern owns the entire left height so it gets generous scale & margins!
                double flatMarginW = layout.IsFlatIsoRightColumnLayout ? 0.76 : 0.70;
                double flatMarginH = layout.IsFlatIsoRightColumnLayout ? 0.58 : 0.50;
                RefitSingleView(flatView, layout.FlatZoneCm, tg, marginFactorW: flatMarginW, marginFactorH: flatMarginH);
                if (!settings.IncludeOrthographicViews || settings.IsFlatIsoBendTableOnlyMode)
                    primaryScale = flatView.Scale;

                // Track occupied annotation rectangles on the sheet so NO two annotations collide!
                var occupiedBoxes = new List<SheetRectCm>();

                // Band A (Top Row 1): Bend ID callouts (ONLY Bend ID like "B1", "B2" when Bend Sequence Table is enabled!)
                bool hasBendTopBand = false;
                if (settings.IncludeBendNotes && plan.Steps.Count > 0)
                {
                    bool idOnlyMode = settings.IncludeBendSequenceTable;
                    stats.BendNotesCreated += AddCleanBendCallouts(
                        inventorApp, sheet, flatView, plan, barlowStyles, fontName,
                        settings.EnforceBarlowFontEverywhere, idOnlyMode, occupiedBoxes);
                    hasBendTopBand = stats.BendNotesCreated > 0;
                }

                // Band B (Top Row 2 & Left): Overall Flat Pattern Blank Dimensions — clearly ABOVE the Bend ID row!
                if (settings.IncludeOverallDimensions)
                {
                    double topDimOffset = hasBendTopBand ? 1.85 : 0.95;
                    stats.DimensionsCreated += AddOverallViewDimensions(
                        sheet, flatView, tg, barlowStyles,
                        addHorizontal: true, addVertical: true,
                        topOffsetCm: topDimOffset, leftOffsetCm: 1.25);
                }

                // Band C (Bottom & Right): Baseline Bend-Line Dimensions
                double lowestBottomDimOffset = 0.0;
                if (settings.IncludeBendLineDimensions && plan.Steps.Count > 0)
                {
                    (int addedDims, double bottomExtentCm) = AddFlatPatternBendLineDimensions(sheet, flatView, tg, barlowStyles);
                    stats.DimensionsCreated += addedDims;
                    lowestBottomDimOffset = bottomExtentCm;
                }

                // Centermarks on circular holes
                if (settings.IncludeCentermarks)
                {
                    stats.CentermarksCreated += AddFlatPatternCentermarks(sheet, flatView);
                }

                // Band D (Collision-checked open band): Grouped Hole Diameter Callouts ("2× Ø8 THRU")
                if (settings.IncludeGroupedHoleCallouts)
                {
                    stats.HoleCalloutsCreated += AddGroupedHoleCallouts(
                        inventorApp, sheet, flatView, barlowStyles, fontName,
                        settings.EnforceBarlowFontEverywhere, occupiedBoxes, hasBendTopBand, lowestBottomDimOffset);
                }

                // Place FLAT PATTERN view label cleanly BELOW all bottom baseline dimensions so it NEVER clashes!
                double labelDrop = Math.Max(0.65, lowestBottomDimOffset + 0.70);
                UpdateViewLabelBelow(flatView, "FLAT PATTERN", showScale: true, bottomClearanceCm: labelDrop, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere, tg);

                stats.ViewsCreated++;
            }
            catch (Exception ex)
            {
                warnings.Add($"Flat Pattern view warning: {ex.Message}");
                AddinLogger.Error("Flat Pattern view placement failed.", ex);
            }
        }

        // 4. GD&T Annotations according to selected ToleranceMode:
        //    - NormalManufacturing: skip GD&T frames & datums
        //    - ManufacturingWithTolerancesOnly: form/profile tolerances ONLY (no datums!)
        //    - GdtDatumsAndTolerances: full [ASME Y14.5-2018] & ISO GPS Datums [A][B][C] + FCFs
        if (settings.ToleranceMode == DrawingToleranceMode.GdtDatumsAndTolerances)
        {
            stats.GdtFramesCreated += AddGdtDatumsAndControlFrames(
                inventorApp, sheet, datumOnlyView, frontView, rightView, topView, flatView, plan, barlowStyles);
        }
        else if (settings.ToleranceMode == DrawingToleranceMode.ManufacturingWithTolerancesOnly)
        {
            stats.GdtFramesCreated += AddFormTolerancesOnly(
                inventorApp, sheet, frontView, flatView, plan, barlowStyles);
        }

        // 5. Bend Sequence Table (ordered Step 1..N in Barlow)
        double actualTableBottomY = layout.BendTableTopLeftCm.Y;
        if (settings.IncludeBendSequenceTable && plan.Steps.Count > 0)
        {
            try
            {
                CustomTable? bendTable = AddBendSequenceTable(
                    sheet,
                    plan,
                    layout.BendTableTopLeftCm,
                    layout.BendTableMaxWidthCm,
                    tg,
                    barlowStyles);
                if (bendTable is not null)
                {
                    stats.BendTableCreated = true;
                    try { actualTableBottomY = bendTable.RangeBox.MinPoint.Y; }
                    catch { actualTableBottomY = layout.ManufacturingNotesTopLeftCm.Y + 0.8; }
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"Bend Sequence Table warning: {ex.Message}");
                AddinLogger.Warn($"Bend Sequence Table error: {ex.Message}");
            }
        }

        // 5B. In Flat+Iso+BendTable-only mode, place Shaded Isometric View cleanly below the actual Bend Sequence Table!
        double rightColumnBottomAfterIso = actualTableBottomY;
        if (layout.IsFlatIsoRightColumnLayout && settings.IncludeIsometricView)
        {
            try
            {
                double notesReserve = settings.IncludeManufacturingNotes ? 3.2 : 0.4;
                double isoBottom = layout.RightInfoZoneCm.Bottom + notesReserve;
                double isoTop = stats.BendTableCreated
                    ? actualTableBottomY - 0.55
                    : layout.RightInfoZoneCm.Top;
                double isoH = Math.Max(2.8, isoTop - isoBottom);
                var dynIsoZone = new SheetRectCm(layout.RightInfoZoneCm.Left, isoBottom, layout.RightInfoZoneCm.Width, isoH);

                DrawingView isoView = sheet.DrawingViews.AddBaseView(
                    (_Document)partDoc,
                    tg.CreatePoint2d(dynIsoZone.CenterX, dynIsoZone.CenterY + 0.25),
                    layout.IsoScale,
                    ViewOrientationTypeEnum.kIsoTopRightViewOrientation,
                    DrawingViewStyleEnum.kShadedDrawingViewStyle);
                ConfigureView(isoView, "ISOMETRIC VIEW", showScale: true, showTangentEdges: true, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere);
                RefitSingleView(isoView, dynIsoZone, tg, marginFactorW: 0.80, marginFactorH: 0.68, yBiasCm: 0.25);
                UpdateViewLabelBelow(isoView, "ISOMETRIC VIEW", showScale: true, bottomClearanceCm: 0.45, barlowStyles, fontName, settings.EnforceBarlowFontEverywhere, tg);
                stats.ViewsCreated++;
                rightColumnBottomAfterIso = Math.Min(isoBottom, isoView.Top - isoView.Height - 0.85);
            }
            catch (Exception ex)
            {
                warnings.Add($"Isometric view warning: {ex.Message}");
            }
        }

        // 6. Manufacturing & GD&T Specifications Notes (AddFitted — zero text clipping!)
        if (settings.IncludeManufacturingNotes)
        {
            try
            {
                double notesTopY;
                if (layout.IsFlatIsoRightColumnLayout)
                {
                    notesTopY = Math.Max(layout.RightInfoZoneCm.Bottom + 2.6, rightColumnBottomAfterIso - 0.35);
                }
                else
                {
                    notesTopY = stats.BendTableCreated
                        ? Math.Max(layout.RightInfoZoneCm.Bottom + 3.6, actualTableBottomY - 0.65)
                        : layout.RightInfoZoneCm.Top;
                }

                AddManufacturingNotes(
                    sheet,
                    plan,
                    settings,
                    quantity,
                    new Point2D(layout.RightInfoZoneCm.Left, notesTopY),
                    tg,
                    barlowStyles,
                    fontName,
                    settings.EnforceBarlowFontEverywhere);
            }
            catch (Exception ex)
            {
                warnings.Add($"Manufacturing Notes warning: {ex.Message}");
            }
        }

        // 7. Apply Custom Barlow Manufacturing Title Block (Made By Ajay Oli, Thickness, Qty, Scale, Confidentiality!)
        string scaleLabel = DrawingLayoutCalculator.FormatScaleLabel(primaryScale);
        stats.ResolvedScaleLabel = scaleLabel;

        CopyPartPropertiesToDrawing(partDoc, drawingDoc, plan, scaleLabel, quantity, settings);

        if (settings.UseCustomBarlowTitleBlock)
        {
            var tbValues = new TitleBlockSheetValues
            {
                MadeBy = string.IsNullOrWhiteSpace(settings.MadeBy) ? "Ajay Oli" : settings.MadeBy.Trim(),
                DateText = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                PartName = string.IsNullOrWhiteSpace(plan.Part.Description) ? plan.Part.PartName : plan.Part.Description,
                PartNumber = plan.Part.PartNumber,
                Material = plan.Part.MaterialName,
                ThicknessText = string.Format(CultureInfo.InvariantCulture, "{0:0.###} mm", plan.Part.ThicknessMm),
                QuantityText = BarlowTitleBlockBuilder.FormatQuantityN(quantity),
                Finish = settings.SurfaceFinish,
                ScaleText = scaleLabel,
                Tolerance = settings.GeneralToleranceStandard,
                MassText = string.Format(CultureInfo.InvariantCulture, "{0:0.###} kg", plan.Part.MassKg),
                SheetText = $"{drawingDoc.Sheets.Count} of {drawingDoc.Sheets.Count}",
                RevisionNumber = string.IsNullOrWhiteSpace(settings.RevisionNumber) ? "0" : settings.RevisionNumber.Trim(),
                ConfidentialityNotice = settings.ConfidentialityNotice
            };
            BarlowTitleBlockBuilder.ApplyToSheet(inventorApp, drawingDoc, sheet, tbValues, barlowStyles, fontName);
        }

        // 8. Optional Step-by-Step Bend Sequence Sheet 2
        if (allowStepByStepSheet2 && plan.Steps.Count > 0 && plan.SimulationStages.Count > 1)
        {
            try
            {
                stats.Sheet2Created = CreateStepByStepBendSheet2(
                    inventorApp,
                    drawingDoc,
                    sheet,
                    plan,
                    settings,
                    resolvedSize,
                    tbHeightCm,
                    barlowStyles,
                    fontName,
                    quantity,
                    scaleLabel);
            }
            catch (Exception ex)
            {
                warnings.Add($"Step-by-Step Bend Sheet skipped: {ex.Message}");
            }
        }

        return stats;
    }

    public static string ResolveFontName(BendSequenceSettings settings, List<string> warnings)
    {
        string fontName = settings.EnforceBarlowFontEverywhere
            ? (string.IsNullOrWhiteSpace(settings.FontFamilyName) ? "Barlow" : settings.FontFamilyName.Trim())
            : "Barlow";

        if (settings.EnforceBarlowFontEverywhere && !BarlowFontEnforcer.IsFontInstalled(fontName))
        {
            warnings.Add($"Font '{fontName}' was not detected in Windows Fonts — Inventor may substitute a fallback font until {fontName} is installed.");
        }
        return fontName;
    }

    // -------------------------------------------------------------------------
    // GD&T Compliance: Datums [A], [B], [C] & Feature Control Frames
    // -------------------------------------------------------------------------

    public static (double FlatnessMm, double PerpMm, double PositionMm, double ProfileMm) ComputeSheetMetalGdtTolerances(
        double thicknessMm,
        double maxSpanMm)
    {
        double flatness = maxSpanMm <= 150.0 ? 0.2 : (maxSpanMm <= 450.0 ? 0.3 : 0.5);
        double perp = thicknessMm <= 2.0 ? 0.3 : 0.5;
        double position = thicknessMm <= 3.0 ? 0.4 : 0.5;
        double profile = maxSpanMm <= 250.0 ? 0.5 : 0.8;
        return (flatness, perp, position, profile);
    }

    private static int AddGdtDatumsAndControlFrames(
        Inventor.Application app,
        Sheet sheet,
        DrawingView? datumOnlyView,
        DrawingView? frontView,
        DrawingView? rightView,
        DrawingView? topView,
        DrawingView? flatView,
        BendSequencePlan plan,
        BarlowStyleSet styles)
    {
        int created = 0;
        TransientGeometry tg = app.TransientGeometry;
        object fcfStyle = styles.PrimaryFcfStyle is not null ? styles.PrimaryFcfStyle : Type.Missing;

        double maxSpan = Math.Max(plan.Part.FlatWidthMm, plan.Part.FlatHeightMm);
        var (flatTol, perpTol, posTol, _) = ComputeSheetMetalGdtTolerances(plan.Part.ThicknessMm, maxSpan);

        // When the dedicated Datum-Only Reference View is present, place the complete 3-2-1 Datum Reference Frame [A][B][C]
        // cleanly on that dedicated view ONLY (zero linear dimensions on it, zero datum clutter on orthographic views!).
        if (datumOnlyView is not null)
        {
            double vLeft = datumOnlyView.Left;
            double vRight = datumOnlyView.Left + datumOnlyView.Width;
            double vTop = datumOnlyView.Top;
            double vBottom = datumOnlyView.Top - datumOnlyView.Height;

            // Primary Datum [A] (3 DOF): Flatness form control (no datum ref allowed per ASME Y14.5 & ISO 1101)
            DrawingCurve? edgeA = FindOuterEdgeAnyAngle(datumOnlyView, EdgeSide.Bottom);
            if (edgeA is not null)
            {
                try
                {
                    FeatureControlFrameRows rows = sheet.FeatureControlFrames.CreateFeatureControlFrameRows();
                    rows.Add(GeometricCharacteristicEnum.kFlatness, flatTol.ToString("0.0", CultureInfo.InvariantCulture));
                    ObjectCollection pts = app.TransientObjects.CreateObjectCollection();
                    pts.Add(tg.CreatePoint2d(vRight + 0.55, vBottom + 0.15));
                    pts.Add(sheet.CreateGeometryIntent(edgeA, PointIntentEnum.kMidPointIntent));
                    sheet.FeatureControlFrames.Add(pts, rows, AllAroundSymbol: false, DatumIdentifier: "A", Notes: "", FeatureControlFrameStyle: fcfStyle);
                    created++;
                }
                catch { }
            }

            // Secondary Datum [B] (2 DOF): Perpendicularity to [A]
            DrawingCurve? edgeB = FindOuterEdgeAnyAngle(datumOnlyView, EdgeSide.Right, exclude: edgeA);
            if (edgeB is not null)
            {
                try
                {
                    FeatureControlFrameRows rows = sheet.FeatureControlFrames.CreateFeatureControlFrameRows();
                    rows.Add(GeometricCharacteristicEnum.kPerpendicularity, perpTol.ToString("0.0", CultureInfo.InvariantCulture), "", "A");
                    ObjectCollection pts = app.TransientObjects.CreateObjectCollection();
                    pts.Add(tg.CreatePoint2d(vRight + 0.55, vTop - 0.15));
                    pts.Add(sheet.CreateGeometryIntent(edgeB, PointIntentEnum.kMidPointIntent));
                    sheet.FeatureControlFrames.Add(pts, rows, AllAroundSymbol: false, DatumIdentifier: "B", Notes: "", FeatureControlFrameStyle: fcfStyle);
                    created++;
                }
                catch { }
            }

            // Tertiary Datum [C] (1 DOF): Perpendicularity to [A][B]
            DrawingCurve? edgeC = FindOuterEdgeAnyAngle(datumOnlyView, EdgeSide.Left, exclude: edgeA, exclude2: edgeB);
            if (edgeC is not null)
            {
                try
                {
                    FeatureControlFrameRows rows = sheet.FeatureControlFrames.CreateFeatureControlFrameRows();
                    rows.Add(GeometricCharacteristicEnum.kPerpendicularity, perpTol.ToString("0.0", CultureInfo.InvariantCulture), "", "A", "B");
                    ObjectCollection pts = app.TransientObjects.CreateObjectCollection();
                    pts.Add(tg.CreatePoint2d(vLeft - 1.35, datumOnlyView.Center.Y + 0.25));
                    pts.Add(sheet.CreateGeometryIntent(edgeC, PointIntentEnum.kMidPointIntent));
                    sheet.FeatureControlFrames.Add(pts, rows, AllAroundSymbol: false, DatumIdentifier: "C", Notes: "", FeatureControlFrameStyle: fcfStyle);
                    created++;
                }
                catch { }
            }
        }
        else
        {
            // Fallback when Datum-Only View is turned off: attach Datums [A][B][C] to Front & Right views
            if (frontView is not null)
            {
                DrawingCurve? bottomEdge = FindOuterEdge(frontView, EdgeSide.Bottom);
                if (bottomEdge is not null)
                {
                    try
                    {
                        FeatureControlFrameRows rows = sheet.FeatureControlFrames.CreateFeatureControlFrameRows();
                        rows.Add(GeometricCharacteristicEnum.kFlatness, flatTol.ToString("0.0", CultureInfo.InvariantCulture));
                        ObjectCollection pts = app.TransientObjects.CreateObjectCollection();
                        pts.Add(tg.CreatePoint2d(frontView.Left + frontView.Width + 0.65, frontView.Top - frontView.Height - 0.55));
                        pts.Add(sheet.CreateGeometryIntent(bottomEdge, PointIntentEnum.kMidPointIntent));
                        sheet.FeatureControlFrames.Add(pts, rows, AllAroundSymbol: false, DatumIdentifier: "A", Notes: "", FeatureControlFrameStyle: fcfStyle);
                        created++;
                    }
                    catch { }
                }

                DrawingCurve? rightEdge = FindOuterEdge(frontView, EdgeSide.Right);
                if (rightEdge is not null)
                {
                    try
                    {
                        FeatureControlFrameRows rows = sheet.FeatureControlFrames.CreateFeatureControlFrameRows();
                        rows.Add(GeometricCharacteristicEnum.kPerpendicularity, perpTol.ToString("0.0", CultureInfo.InvariantCulture), "", "A");
                        ObjectCollection pts = app.TransientObjects.CreateObjectCollection();
                        pts.Add(tg.CreatePoint2d(frontView.Left + frontView.Width + 0.70, frontView.Center.Y + 0.35));
                        pts.Add(sheet.CreateGeometryIntent(rightEdge, PointIntentEnum.kMidPointIntent));
                        sheet.FeatureControlFrames.Add(pts, rows, AllAroundSymbol: false, DatumIdentifier: "B", Notes: "", FeatureControlFrameStyle: fcfStyle);
                        created++;
                    }
                    catch { }
                }
            }

            DrawingView? secondaryView = rightView ?? topView;
            if (secondaryView is not null)
            {
                DrawingCurve? sideEdge = FindOuterEdge(secondaryView, EdgeSide.Right);
                if (sideEdge is not null)
                {
                    try
                    {
                        FeatureControlFrameRows rows = sheet.FeatureControlFrames.CreateFeatureControlFrameRows();
                        rows.Add(GeometricCharacteristicEnum.kPerpendicularity, perpTol.ToString("0.0", CultureInfo.InvariantCulture), "", "A", "B");
                        ObjectCollection pts = app.TransientObjects.CreateObjectCollection();
                        pts.Add(tg.CreatePoint2d(secondaryView.Left + secondaryView.Width + 0.70, secondaryView.Center.Y));
                        pts.Add(sheet.CreateGeometryIntent(sideEdge, PointIntentEnum.kMidPointIntent));
                        sheet.FeatureControlFrames.Add(pts, rows, AllAroundSymbol: false, DatumIdentifier: "C", Notes: "", FeatureControlFrameStyle: fcfStyle);
                        created++;
                    }
                    catch { }
                }
            }
        }

        // True Position FCF (⌖ Ø0.4 Ⓜ | A | B | C) on primary circular hole in Flat Pattern per ASME Y14.5-2018 & ISO GPS
        if (flatView is not null)
        {
            DrawingCurve? holeCurve = FindBestRightmostHoleCurve(flatView);
            if (holeCurve is not null)
            {
                try
                {
                    FeatureControlFrameRows rows = sheet.FeatureControlFrames.CreateFeatureControlFrameRows();
                    rows.Add(
                        GeometricCharacteristicEnum.kPosition,
                        $"<StyleOverride Font='AIGDT'>n</StyleOverride>{posTol.ToString("0.0", CultureInfo.InvariantCulture)}<StyleOverride Font='AIGDT'>m</StyleOverride>",
                        "", "A", "B", "C");

                    double vRight = flatView.Left + flatView.Width;
                    double vBottom = flatView.Top - flatView.Height;
                    Point2d landPt = tg.CreatePoint2d(vRight + 0.90, vBottom + 0.15);

                    ObjectCollection pts = app.TransientObjects.CreateObjectCollection();
                    pts.Add(landPt);
                    pts.Add(sheet.CreateGeometryIntent(holeCurve, PointIntentEnum.kCircularRightPointIntent));

                    sheet.FeatureControlFrames.Add(pts, rows, AllAroundSymbol: false, DatumIdentifier: "", Notes: "", FeatureControlFrameStyle: fcfStyle);
                    created++;
                }
                catch { }
            }
        }

        return created;
    }

    /// <summary>
    /// Places geometric FORM tolerances ONLY (Flatness, Straightness, Circularity — NO Datum Identifiers)
    /// when the user selects "Manufacturing Drawing with Tolerances Only".
    /// 100% compliant with ASME Y14.5-2018 &amp; ISO GPS rules (form tolerances never reference datums).
    /// </summary>
    private static int AddFormTolerancesOnly(
        Inventor.Application app,
        Sheet sheet,
        DrawingView? frontView,
        DrawingView? flatView,
        BendSequencePlan plan,
        BarlowStyleSet styles)
    {
        int created = 0;
        TransientGeometry tg = app.TransientGeometry;
        object fcfStyle = styles.PrimaryFcfStyle is not null ? styles.PrimaryFcfStyle : Type.Missing;

        double maxSpan = Math.Max(plan.Part.FlatWidthMm, plan.Part.FlatHeightMm);
        var (flatTol, perpTol, _, _) = ComputeSheetMetalGdtTolerances(plan.Part.ThicknessMm, maxSpan);

        if (frontView is not null)
        {
            // Flatness (form only, no datum) on primary bottom mounting edge
            DrawingCurve? bottomEdge = FindOuterEdge(frontView, EdgeSide.Bottom);
            if (bottomEdge is not null)
            {
                try
                {
                    FeatureControlFrameRows rows = sheet.FeatureControlFrames.CreateFeatureControlFrameRows();
                    rows.Add(GeometricCharacteristicEnum.kFlatness, flatTol.ToString("0.0", CultureInfo.InvariantCulture));
                    ObjectCollection pts = app.TransientObjects.CreateObjectCollection();
                    pts.Add(tg.CreatePoint2d(frontView.Left + frontView.Width + 0.65, frontView.Top - frontView.Height - 0.50));
                    pts.Add(sheet.CreateGeometryIntent(bottomEdge, PointIntentEnum.kMidPointIntent));
                    sheet.FeatureControlFrames.Add(pts, rows, AllAroundSymbol: false, DatumIdentifier: "", Notes: "", FeatureControlFrameStyle: fcfStyle);
                    created++;
                }
                catch { }
            }

            // Straightness (form only, no datum) on right outer flange edge
            DrawingCurve? rightEdge = FindOuterEdge(frontView, EdgeSide.Right);
            if (rightEdge is not null)
            {
                try
                {
                    FeatureControlFrameRows rows = sheet.FeatureControlFrames.CreateFeatureControlFrameRows();
                    rows.Add(GeometricCharacteristicEnum.kStraightness, perpTol.ToString("0.0", CultureInfo.InvariantCulture));
                    ObjectCollection pts = app.TransientObjects.CreateObjectCollection();
                    pts.Add(tg.CreatePoint2d(frontView.Left + frontView.Width + 0.70, frontView.Center.Y + 0.30));
                    pts.Add(sheet.CreateGeometryIntent(rightEdge, PointIntentEnum.kMidPointIntent));
                    sheet.FeatureControlFrames.Add(pts, rows, AllAroundSymbol: false, DatumIdentifier: "", Notes: "", FeatureControlFrameStyle: fcfStyle);
                    created++;
                }
                catch { }
            }
        }

        // Circularity (form only, no datum) on primary circular hole in Flat Pattern
        if (flatView is not null)
        {
            DrawingCurve? holeCurve = FindBestRightmostHoleCurve(flatView);
            if (holeCurve is not null)
            {
                try
                {
                    FeatureControlFrameRows rows = sheet.FeatureControlFrames.CreateFeatureControlFrameRows();
                    rows.Add(GeometricCharacteristicEnum.kCircularity, "0.2");
                    ObjectCollection pts = app.TransientObjects.CreateObjectCollection();
                    pts.Add(tg.CreatePoint2d(flatView.Left + flatView.Width + 0.90, flatView.Top - flatView.Height + 0.15));
                    pts.Add(sheet.CreateGeometryIntent(holeCurve, PointIntentEnum.kCircularRightPointIntent));
                    sheet.FeatureControlFrames.Add(pts, rows, AllAroundSymbol: false, DatumIdentifier: "", Notes: "", FeatureControlFrameStyle: fcfStyle);
                    created++;
                }
                catch { }
            }
        }

        return created;
    }

    /// <summary>
    /// Finds a crisp outer straight edge on any view (including isometric Datum Reference View)
    /// closest to the requested side (Bottom, Right, Left, Top).
    /// </summary>
    private static DrawingCurve? FindOuterEdgeAnyAngle(
        DrawingView view,
        EdgeSide side,
        DrawingCurve? exclude = null,
        DrawingCurve? exclude2 = null)
    {
        DrawingCurve? best = null;
        double bestScore = (side == EdgeSide.Left || side == EdgeSide.Bottom) ? double.MaxValue : double.MinValue;

        foreach (DrawingCurve curve in view.DrawingCurves)
        {
            try
            {
                if (ReferenceEquals(curve, exclude) || ReferenceEquals(curve, exclude2)) continue;
                if (curve.CurveType != CurveTypeEnum.kLineSegmentCurve) continue;
                if (curve.EdgeType == DrawingEdgeTypeEnum.kTangentEdge) continue;
                if (curve.StartPoint is null || curve.EndPoint is null) continue;

                double len = double.Hypot(curve.EndPoint.X - curve.StartPoint.X, curve.EndPoint.Y - curve.StartPoint.Y);
                if (len < 0.20) continue;

                double mx = (curve.StartPoint.X + curve.EndPoint.X) * 0.5;
                double my = (curve.StartPoint.Y + curve.EndPoint.Y) * 0.5;

                if (side == EdgeSide.Bottom && my < bestScore) { bestScore = my; best = curve; }
                else if (side == EdgeSide.Top && my > bestScore) { bestScore = my; best = curve; }
                else if (side == EdgeSide.Left && mx < bestScore) { bestScore = mx; best = curve; }
                else if (side == EdgeSide.Right && mx > bestScore) { bestScore = mx; best = curve; }
            }
            catch { }
        }

        return best;
    }

    private enum EdgeSide { Left, Right, Top, Bottom }

    private static DrawingCurve? FindOuterEdge(DrawingView view, EdgeSide side)
    {
        DrawingCurve? best = null;
        double bestCoord = (side == EdgeSide.Left || side == EdgeSide.Bottom) ? double.MaxValue : double.MinValue;
        double bestLen = 0.0;

        foreach (DrawingCurve curve in view.DrawingCurves)
        {
            try
            {
                if (curve.CurveType != CurveTypeEnum.kLineSegmentCurve) continue;
                if (curve.EdgeType == DrawingEdgeTypeEnum.kBendUpEdge ||
                    curve.EdgeType == DrawingEdgeTypeEnum.kBendDownEdge ||
                    curve.EdgeType == DrawingEdgeTypeEnum.kTangentEdge) continue;
                if (curve.StartPoint is null || curve.EndPoint is null) continue;

                double dx = Math.Abs(curve.EndPoint.X - curve.StartPoint.X);
                double dy = Math.Abs(curve.EndPoint.Y - curve.StartPoint.Y);
                double len = double.Hypot(dx, dy);
                if (len < 0.25) continue;

                if (side == EdgeSide.Bottom || side == EdgeSide.Top)
                {
                    if (dx < dy * 2.0) continue; // want horizontal edge
                    double y = (curve.StartPoint.Y + curve.EndPoint.Y) * 0.5;
                    bool better = side == EdgeSide.Bottom
                        ? (y < bestCoord - 0.05 || (Math.Abs(y - bestCoord) <= 0.05 && len > bestLen))
                        : (y > bestCoord + 0.05 || (Math.Abs(y - bestCoord) <= 0.05 && len > bestLen));
                    if (better) { bestCoord = y; bestLen = len; best = curve; }
                }
                else
                {
                    if (dy < dx * 2.0) continue; // want vertical edge
                    double x = (curve.StartPoint.X + curve.EndPoint.X) * 0.5;
                    bool better = side == EdgeSide.Left
                        ? (x < bestCoord - 0.05 || (Math.Abs(x - bestCoord) <= 0.05 && len > bestLen))
                        : (x > bestCoord + 0.05 || (Math.Abs(x - bestCoord) <= 0.05 && len > bestLen));
                    if (better) { bestCoord = x; bestLen = len; best = curve; }
                }
            }
            catch { }
        }

        return best;
    }

    private static DrawingCurve? FindBestRightmostHoleCurve(DrawingView flatView)
    {
        DrawingCurve? best = null;
        double maxX = double.MinValue;
        foreach (DrawingCurve curve in flatView.DrawingCurves)
        {
            try
            {
                if (curve.CurveType != CurveTypeEnum.kCircleCurve || curve.CenterPoint is null) continue;
                if (curve.CenterPoint.X > maxX)
                {
                    maxX = curve.CenterPoint.X;
                    best = curve;
                }
            }
            catch { }
        }
        return best;
    }

    // -------------------------------------------------------------------------
    // Sheet & View Helpers (1:1-First Scaling + Labels Placed BELOW Views!)
    // -------------------------------------------------------------------------

    private static string ResolveTemplatePath(Inventor.Application app, string preferredPath)
    {
        if (!string.IsNullOrWhiteSpace(preferredPath) && System.IO.File.Exists(preferredPath))
            return preferredPath;

        List<string> discovered = DiscoverDrawingTemplates(app);
        if (discovered.Count > 0) return discovered[0];

        try
        {
            return app.FileManager.GetTemplateFile(
                DocumentTypeEnum.kDrawingDocumentObject,
                SystemOfMeasureEnum.kMetricSystemOfMeasure);
        }
        catch { return ""; }
    }

    private static void ApplyProjectionStandard(DrawingDocument drawingDoc, ProjectionStandardMode mode)
    {
        if (mode == ProjectionStandardMode.TemplateDefault) return;
        try
        {
            DrawingStandardStyle std = drawingDoc.StylesManager.ActiveStandardStyle;
            if (std.StyleLocation == StyleLocationEnum.kLibraryStyleLocation) std.ConvertToLocal();
            std.FirstAngleProjection = mode == ProjectionStandardMode.FirstAngle;
        }
        catch { }
    }

    private static DrawingSheetSizeEnum ToSheetSizeEnum(PreferredSheetSize size) => size switch
    {
        PreferredSheetSize.A4 => DrawingSheetSizeEnum.kA4DrawingSheetSize,
        PreferredSheetSize.A3 => DrawingSheetSizeEnum.kA3DrawingSheetSize,
        PreferredSheetSize.A2 => DrawingSheetSizeEnum.kA2DrawingSheetSize,
        PreferredSheetSize.A1 => DrawingSheetSizeEnum.kA1DrawingSheetSize,
        _ => DrawingSheetSizeEnum.kA3DrawingSheetSize
    };

    private static void ApplySheetSize(Sheet sheet, PreferredSheetSize size)
    {
        try
        {
            sheet.Orientation = PageOrientationTypeEnum.kLandscapePageOrientation;
            sheet.Size = ToSheetSizeEnum(size);
        }
        catch (Exception ex)
        {
            AddinLogger.Warn($"Sheet size change warning (using template sheet size): {ex.Message}");
        }
    }

    private static void ConfigureView(
        DrawingView view,
        string labelTitle,
        bool showScale,
        bool showTangentEdges,
        BarlowStyleSet styles,
        string fontName,
        bool enforceBarlow)
    {
        try { view.DisplayTangentEdges = showTangentEdges; } catch { }
        try
        {
            view.Name = labelTitle;
            view.ShowLabel = true;
            if (view.Label is not null)
            {
                if (styles.ViewLabelTextStyle is not null)
                {
                    try { view.Label.TextStyle = styles.ViewLabelTextStyle; } catch { }
                }
                string scalePart = showScale ? $"  ({DrawingLayoutCalculator.FormatScaleLabel(view.Scale)})" : "";
                string text = labelTitle + scalePart;
                view.Label.FormattedText = enforceBarlow
                    ? BarlowFontEnforcer.BuildBarlowFormattedText(text, fontName, fontSizeCm: 0.26, bold: true)
                    : text;
            }
        }
        catch { }
    }

    /// <summary>
    /// Updates view label with the final refitted scale and explicitly positions it BELOW the view
    /// (and below any bottom dimensions) so it NEVER collides with top overall dimensions!
    /// </summary>
    private static void UpdateViewLabelBelow(
        DrawingView view,
        string labelTitle,
        bool showScale,
        double bottomClearanceCm,
        BarlowStyleSet styles,
        string fontName,
        bool enforceBarlow,
        TransientGeometry tg)
    {
        try
        {
            view.ShowLabel = true;
            if (view.Label is null) return;

            if (styles.ViewLabelTextStyle is not null)
            {
                try { view.Label.TextStyle = styles.ViewLabelTextStyle; } catch { }
            }

            string scalePart = showScale ? $"  ({DrawingLayoutCalculator.FormatScaleLabel(view.Scale)})" : "";
            string text = labelTitle + scalePart;
            view.Label.FormattedText = enforceBarlow
                ? BarlowFontEnforcer.BuildBarlowFormattedText(text, fontName, fontSizeCm: 0.26, bold: true)
                : text;

            double viewBottom = view.Top - view.Height;
            double labelY = Math.Max(1.0, viewBottom - bottomClearanceCm);
            view.Label.Position = tg.CreatePoint2d(view.Center.X, labelY);
        }
        catch { }
    }

    private static void RefitSingleView(
        DrawingView view,
        SheetRectCm zone,
        TransientGeometry tg,
        double marginFactorW,
        double marginFactorH,
        double yBiasCm = 0.65)
    {
        try
        {
            double curW = view.Width;
            double curH = view.Height;
            if (curW > 0.05 && curH > 0.05)
            {
                double modelW = curW / Math.Max(1e-6, view.Scale);
                double modelH = curH / Math.Max(1e-6, view.Scale);
                double maxW = zone.Width * marginFactorW;
                double maxH = zone.Height * marginFactorH;
                // Always try 1:1 first, reducing only if model exceeds available margin box
                double bestScale = DrawingLayoutCalculator.PickStandardScale(modelW, modelH, maxW, maxH);
                if (Math.Abs(view.Scale - bestScale) > 1e-4)
                {
                    view.Scale = bestScale;
                }
            }
            view.Center = tg.CreatePoint2d(zone.CenterX + 0.25, zone.CenterY + yBiasCm);
        }
        catch { }
    }

    private static void RefitOrthographicTriplet(
        DrawingView front,
        DrawingView? top,
        DrawingView? right,
        SheetRectCm zone,
        TransientGeometry tg)
    {
        try
        {
            double gapX = 3.2; // Generous room for Right-edge GD&T Datum B between Front & Right views
            double gapY = 2.6; // Generous room for Front top dim + Top view label between Front & Top views

            double curScale = Math.Max(1e-6, front.Scale);
            double modelFW = front.Width / curScale;
            double modelFH = front.Height / curScale;
            double modelTH = (top?.Height ?? 0.0) / curScale;
            double modelRW = (right?.Width ?? 0.0) / curScale;

            double availW = Math.Max(3.0, zone.Width - 2.6 - (right is not null ? gapX : 0.0));
            double availH = Math.Max(3.0, zone.Height - 2.4 - (top is not null ? gapY : 0.0));

            // Always try 1:1 first, then step down cleanly!
            double bestScale = DrawingLayoutCalculator.PickStandardScale(
                modelFW + modelRW,
                modelFH + modelTH,
                availW,
                availH);

            if (Math.Abs(front.Scale - bestScale) > 1e-4)
            {
                front.Scale = bestScale;
            }

            double fW = front.Width;
            double fH = front.Height;
            double tH = top?.Height ?? 0.0;
            double rW = right?.Width ?? 0.0;

            double totalW = fW + (right is not null ? gapX + rW : 0.0);
            double totalH = fH + (top is not null ? gapY + tH : 0.0);

            double startX = zone.Left + Math.Max(1.6, (zone.Width - totalW) * 0.5);
            double startY = zone.Bottom + Math.Max(1.2, (zone.Height - totalH) * 0.5);

            double frontCx = startX + fW * 0.5;
            double frontCy = startY + fH * 0.5;
            front.Center = tg.CreatePoint2d(frontCx, frontCy);

            if (top is not null)
            {
                top.Center = tg.CreatePoint2d(frontCx, frontCy + fH * 0.5 + gapY + tH * 0.5);
            }
            if (right is not null)
            {
                right.Center = tg.CreatePoint2d(frontCx + fW * 0.5 + gapX + rW * 0.5, frontCy);
            }
        }
        catch { }
    }

    // -------------------------------------------------------------------------
    // Clash-Free Overall Dimensions, Bend-Line Dimensions, Centermarks & Hole Callouts
    // -------------------------------------------------------------------------

    private static int AddOverallViewDimensions(
        Sheet sheet,
        DrawingView view,
        TransientGeometry tg,
        BarlowStyleSet styles,
        bool addHorizontal,
        bool addVertical,
        double topOffsetCm,
        double leftOffsetCm)
    {
        int count = 0;
        try
        {
            DrawingCurve? leftMost = null, rightMost = null, bottomMost = null, topMost = null;
            PointIntentEnum leftIntent = PointIntentEnum.kStartPointIntent;
            PointIntentEnum rightIntent = PointIntentEnum.kStartPointIntent;
            PointIntentEnum bottomIntent = PointIntentEnum.kStartPointIntent;
            PointIntentEnum topIntent = PointIntentEnum.kStartPointIntent;

            double minX = double.MaxValue, maxX = double.MinValue;
            double minY = double.MaxValue, maxY = double.MinValue;

            foreach (DrawingCurve curve in view.DrawingCurves)
            {
                if (curve.EdgeType == DrawingEdgeTypeEnum.kBendUpEdge ||
                    curve.EdgeType == DrawingEdgeTypeEnum.kBendDownEdge ||
                    curve.EdgeType == DrawingEdgeTypeEnum.kBendExtentEdge ||
                    curve.EdgeType == DrawingEdgeTypeEnum.kTangentEdge)
                {
                    continue;
                }

                CheckCurveExtremes(curve, ref leftMost, ref leftIntent, ref minX,
                    ref rightMost, ref rightIntent, ref maxX,
                    ref bottomMost, ref bottomIntent, ref minY,
                    ref topMost, ref topIntent, ref maxY);
            }

            GeneralDimensions genDims = sheet.DrawingDimensions.GeneralDimensions;
            object dimStyle = styles.PrimaryDimensionStyle is not null ? styles.PrimaryDimensionStyle : Type.Missing;

            if (addHorizontal && leftMost is not null && rightMost is not null && (maxX - minX) > 0.3)
            {
                try
                {
                    GeometryIntent i1 = sheet.CreateGeometryIntent(leftMost, leftIntent);
                    GeometryIntent i2 = sheet.CreateGeometryIntent(rightMost, rightIntent);
                    Point2d textPt = tg.CreatePoint2d((minX + maxX) * 0.5, maxY + topOffsetCm);
                    genDims.AddLinear(textPt, i1, i2, DimensionTypeEnum.kHorizontalDimensionType, true, dimStyle);
                    count++;
                }
                catch { }
            }

            if (addVertical && bottomMost is not null && topMost is not null && (maxY - minY) > 0.3)
            {
                try
                {
                    GeometryIntent i1 = sheet.CreateGeometryIntent(bottomMost, bottomIntent);
                    GeometryIntent i2 = sheet.CreateGeometryIntent(topMost, topIntent);
                    Point2d textPt = tg.CreatePoint2d(minX - leftOffsetCm, (minY + maxY) * 0.5);
                    genDims.AddLinear(textPt, i1, i2, DimensionTypeEnum.kVerticalDimensionType, true, dimStyle);
                    count++;
                }
                catch { }
            }
        }
        catch { }

        return count;
    }

    private static void CheckCurveExtremes(
        DrawingCurve curve,
        ref DrawingCurve? leftMost, ref PointIntentEnum leftIntent, ref double minX,
        ref DrawingCurve? rightMost, ref PointIntentEnum rightIntent, ref double maxX,
        ref DrawingCurve? bottomMost, ref PointIntentEnum bottomIntent, ref double minY,
        ref DrawingCurve? topMost, ref PointIntentEnum topIntent, ref double maxY)
    {
        try
        {
            if (curve.CurveType == CurveTypeEnum.kCircleCurve)
            {
                UpdateExtremes(curve, curve.CenterPoint, PointIntentEnum.kCircularLeftPointIntent,
                    ref leftMost, ref leftIntent, ref minX,
                    ref rightMost, ref rightIntent, ref maxX,
                    ref bottomMost, ref bottomIntent, ref minY,
                    ref topMost, ref topIntent, ref maxY);
                return;
            }
            if (curve.StartPoint is not null)
            {
                UpdateExtremes(curve, curve.StartPoint, PointIntentEnum.kStartPointIntent,
                    ref leftMost, ref leftIntent, ref minX,
                    ref rightMost, ref rightIntent, ref maxX,
                    ref bottomMost, ref bottomIntent, ref minY,
                    ref topMost, ref topIntent, ref maxY);
            }
            if (curve.EndPoint is not null)
            {
                UpdateExtremes(curve, curve.EndPoint, PointIntentEnum.kEndPointIntent,
                    ref leftMost, ref leftIntent, ref minX,
                    ref rightMost, ref rightIntent, ref maxX,
                    ref bottomMost, ref bottomIntent, ref minY,
                    ref topMost, ref topIntent, ref maxY);
            }
        }
        catch { }
    }

    private static void UpdateExtremes(
        DrawingCurve curve,
        Point2d? pt,
        PointIntentEnum intent,
        ref DrawingCurve? leftMost, ref PointIntentEnum leftIntent, ref double minX,
        ref DrawingCurve? rightMost, ref PointIntentEnum rightIntent, ref double maxX,
        ref DrawingCurve? bottomMost, ref PointIntentEnum bottomIntent, ref double minY,
        ref DrawingCurve? topMost, ref PointIntentEnum topIntent, ref double maxY)
    {
        if (pt is null) return;
        if (pt.X < minX) { minX = pt.X; leftMost = curve; leftIntent = intent; }
        if (pt.X > maxX) { maxX = pt.X; rightMost = curve; rightIntent = intent; }
        if (pt.Y < minY) { minY = pt.Y; bottomMost = curve; bottomIntent = intent; }
        if (pt.Y > maxY) { maxY = pt.Y; topMost = curve; topIntent = intent; }
    }

    private static (int Count, double LowestBottomOffsetCm) AddFlatPatternBendLineDimensions(
        Sheet sheet,
        DrawingView flatView,
        TransientGeometry tg,
        BarlowStyleSet styles)
    {
        int count = 0;
        double maxBottomDrop = 0.0;
        try
        {
            DrawingCurve? leftDatum = null;
            PointIntentEnum leftDatumIntent = PointIntentEnum.kStartPointIntent;
            double minOuterX = double.MaxValue;

            DrawingCurve? bottomDatum = null;
            PointIntentEnum bottomDatumIntent = PointIntentEnum.kStartPointIntent;
            double minOuterY = double.MaxValue;

            var verticalBends = new List<(DrawingCurve Curve, double X)>();
            var horizontalBends = new List<(DrawingCurve Curve, double Y)>();

            foreach (DrawingCurve curve in flatView.DrawingCurves)
            {
                try
                {
                    if (curve.EdgeType == DrawingEdgeTypeEnum.kBendUpEdge ||
                        curve.EdgeType == DrawingEdgeTypeEnum.kBendDownEdge)
                    {
                        if (curve.StartPoint is null || curve.EndPoint is null) continue;
                        double dx = Math.Abs(curve.EndPoint.X - curve.StartPoint.X);
                        double dy = Math.Abs(curve.EndPoint.Y - curve.StartPoint.Y);
                        if (dy > dx * 3.0)
                        {
                            double x = (curve.StartPoint.X + curve.EndPoint.X) * 0.5;
                            if (!verticalBends.Any(v => Math.Abs(v.X - x) < 0.2))
                                verticalBends.Add((curve, x));
                        }
                        else if (dx > dy * 3.0)
                        {
                            double y = (curve.StartPoint.Y + curve.EndPoint.Y) * 0.5;
                            if (!horizontalBends.Any(h => Math.Abs(h.Y - y) < 0.2))
                                horizontalBends.Add((curve, y));
                        }
                    }
                    else if (curve.EdgeType != DrawingEdgeTypeEnum.kBendExtentEdge &&
                             curve.EdgeType != DrawingEdgeTypeEnum.kTangentEdge)
                    {
                        if (curve.StartPoint is not null)
                        {
                            if (curve.StartPoint.X < minOuterX) { minOuterX = curve.StartPoint.X; leftDatum = curve; leftDatumIntent = PointIntentEnum.kStartPointIntent; }
                            if (curve.StartPoint.Y < minOuterY) { minOuterY = curve.StartPoint.Y; bottomDatum = curve; bottomDatumIntent = PointIntentEnum.kStartPointIntent; }
                        }
                        if (curve.EndPoint is not null)
                        {
                            if (curve.EndPoint.X < minOuterX) { minOuterX = curve.EndPoint.X; leftDatum = curve; leftDatumIntent = PointIntentEnum.kEndPointIntent; }
                            if (curve.EndPoint.Y < minOuterY) { minOuterY = curve.EndPoint.Y; bottomDatum = curve; bottomDatumIntent = PointIntentEnum.kEndPointIntent; }
                        }
                    }
                }
                catch { }
            }

            GeneralDimensions genDims = sheet.DrawingDimensions.GeneralDimensions;
            object dimStyle = styles.PrimaryDimensionStyle is not null ? styles.PrimaryDimensionStyle : Type.Missing;
            double viewBottom = flatView.Top - flatView.Height;
            double viewRight = flatView.Left + flatView.Width;

            if (leftDatum is not null && verticalBends.Count > 0)
            {
                int tier = 0;
                foreach (var vb in verticalBends.OrderBy(v => v.X).Take(5))
                {
                    if (Math.Abs(vb.X - minOuterX) < 0.25) continue;
                    try
                    {
                        double drop = 0.72 + tier * 0.62;
                        GeometryIntent i1 = sheet.CreateGeometryIntent(leftDatum, leftDatumIntent);
                        GeometryIntent i2 = sheet.CreateGeometryIntent(vb.Curve, PointIntentEnum.kMidPointIntent);
                        Point2d textPt = tg.CreatePoint2d((minOuterX + vb.X) * 0.5, viewBottom - drop);
                        genDims.AddLinear(textPt, i1, i2, DimensionTypeEnum.kHorizontalDimensionType, true, dimStyle);
                        count++;
                        tier++;
                        maxBottomDrop = Math.Max(maxBottomDrop, drop);
                    }
                    catch { }
                }
            }

            if (bottomDatum is not null && horizontalBends.Count > 0)
            {
                int tier = 0;
                foreach (var hb in horizontalBends.OrderBy(h => h.Y).Take(4))
                {
                    if (Math.Abs(hb.Y - minOuterY) < 0.25) continue;
                    try
                    {
                        GeometryIntent i1 = sheet.CreateGeometryIntent(bottomDatum, bottomDatumIntent);
                        GeometryIntent i2 = sheet.CreateGeometryIntent(hb.Curve, PointIntentEnum.kMidPointIntent);
                        Point2d textPt = tg.CreatePoint2d(viewRight + 0.90 + tier * 0.80, (minOuterY + hb.Y) * 0.5);
                        genDims.AddLinear(textPt, i1, i2, DimensionTypeEnum.kVerticalDimensionType, true, dimStyle);
                        count++;
                        tier++;
                    }
                    catch { }
                }
            }
        }
        catch { }
        return (count, maxBottomDrop);
    }

    private static int AddFlatPatternCentermarks(Sheet sheet, DrawingView flatView)
    {
        int count = 0;
        try
        {
            foreach (DrawingCurve curve in flatView.DrawingCurves)
            {
                try
                {
                    if (curve.CurveType == CurveTypeEnum.kCircleCurve)
                    {
                        GeometryIntent intent = sheet.CreateGeometryIntent(curve);
                        sheet.Centermarks.Add(intent);
                        count++;
                        if (count >= 40) break;
                    }
                }
                catch { }
            }
        }
        catch { }
        return count;
    }

    /// <summary>
    /// Places Bend Callouts on the Flat Pattern routed cleanly OUTSIDE the part in a dedicated TOP annotation band
    /// with horizontal collision-avoidance spacing so NO two tags ever touch each other or overlap the geometry.
    /// When the Bend Sequence Table is present (idOnlyMode=true), displays ONLY the Bend ID ("B1", "B2", ...).
    /// </summary>
    private static int AddCleanBendCallouts(
        Inventor.Application app,
        Sheet sheet,
        DrawingView flatView,
        BendSequencePlan plan,
        BarlowStyleSet styles,
        string fontName,
        bool enforceBarlow,
        bool idOnlyMode,
        List<SheetRectCm> occupiedBoxes)
    {
        int count = 0;
        TransientGeometry tg = app.TransientGeometry;

        var bendCurves = new List<(DrawingCurve Curve, Point2d AttachPt, Point2D ModelMidMm, bool IsUp)>();
        Matrix? sheetToModel = null;
        try { sheetToModel = flatView.SheetToModelTransform; } catch { }

        foreach (DrawingCurve curve in flatView.DrawingCurves)
        {
            if (curve.EdgeType != DrawingEdgeTypeEnum.kBendUpEdge &&
                curve.EdgeType != DrawingEdgeTypeEnum.kBendDownEdge)
            {
                continue;
            }

            try
            {
                Point2d? mid = curve.MidPoint;
                if (mid is null && curve.StartPoint is not null && curve.EndPoint is not null)
                {
                    mid = tg.CreatePoint2d(
                        (curve.StartPoint.X + curve.EndPoint.X) * 0.5,
                        (curve.StartPoint.Y + curve.EndPoint.Y) * 0.5);
                }
                if (mid is null) continue;

                // Attach near upper end of bend line so leader leaves upward cleanly without crossing the whole part!
                Point2d attachPt = mid;
                if (curve.StartPoint is not null && curve.EndPoint is not null)
                {
                    attachPt = curve.StartPoint.Y >= curve.EndPoint.Y ? curve.StartPoint : curve.EndPoint;
                    // Nudge slightly inward along the bend line (85% toward top end) so anchor stays squarely on the bend line
                    attachPt = tg.CreatePoint2d(
                        mid.X + (attachPt.X - mid.X) * 0.65,
                        mid.Y + (attachPt.Y - mid.Y) * 0.65);
                }

                Point2D modelMidMm = new(0, 0);
                if (sheetToModel is not null)
                {
                    Inventor.Point p = tg.CreatePoint(mid.X, mid.Y, 0);
                    p.TransformBy(sheetToModel);
                    modelMidMm = new Point2D(p.X * 10.0, p.Y * 10.0);
                }

                bendCurves.Add((curve, attachPt, modelMidMm, curve.EdgeType == DrawingEdgeTypeEnum.kBendUpEdge));
            }
            catch { }
        }

        if (bendCurves.Count == 0) return 0;

        // Match and sort left-to-right along X so leaders NEVER cross each other!
        var matchedSteps = new HashSet<int>();
        var items = new List<(DrawingCurve Curve, Point2d AttachPt, string Label)>();
        foreach (var bc in bendCurves.OrderBy(b => b.AttachPt.X))
        {
            PredictedBendStep? step = MatchBendStep(bc.ModelMidMm, bc.IsUp, plan.Steps, matchedSteps);
            string labelText;
            if (step is not null)
            {
                labelText = BuildFlatPatternBendLabel(step, idOnlyMode);
            }
            else
            {
                labelText = idOnlyMode ? $"B{items.Count + 1}" : (bc.IsUp ? "UP" : "DOWN");
            }
            items.Add((bc.Curve, bc.AttachPt, labelText));
        }

        object dimStyle = styles.PrimaryDimensionStyle is not null ? styles.PrimaryDimensionStyle : Type.Missing;
        double bandY = flatView.Top + 0.78;
        double minSpacingX = idOnlyMode ? 1.15 : 2.8;
        double labelW = idOnlyMode ? 0.85 : 2.6;
        double lastX = double.MinValue;

        foreach (var item in items)
        {
            double targetX = item.AttachPt.X;
            if (targetX < lastX + minSpacingX)
            {
                targetX = lastX + minSpacingX;
            }
            lastX = targetX;

            string formatted = enforceBarlow
                ? BarlowFontEnforcer.BuildBarlowFormattedText(item.Label, fontName, fontSizeCm: 0.24, bold: true)
                : item.Label;

            try
            {
                ObjectCollection pts = app.TransientObjects.CreateObjectCollection();
                Point2d textPt = tg.CreatePoint2d(targetX, bandY);
                GeometryIntent attachIntent = sheet.CreateGeometryIntent(item.Curve, PointIntentEnum.kMidPointIntent);

                pts.Add(textPt);
                pts.Add(attachIntent);

                sheet.DrawingNotes.LeaderNotes.Add(pts, formatted, dimStyle);
                occupiedBoxes.Add(new SheetRectCm(targetX - labelW * 0.5, bandY - 0.25, labelW, 0.55));
                count++;
            }
            catch
            {
                try
                {
                    BendNote bn = sheet.DrawingNotes.BendNotes.Add(item.Curve, dimStyle);
                    bn.FormattedText = formatted;
                    count++;
                }
                catch { }
            }
        }

        return count;
    }

    public static string BuildFlatPatternBendLabel(PredictedBendStep step, bool idOnlyMode)
    {
        if (idOnlyMode)
        {
            return step.BendId;
        }

        string dirText = step.Bend.Direction == BendDirection.Up ? "UP" : "DOWN";
        return string.Format(
            CultureInfo.InvariantCulture,
            "#{0} ({1}): {2} {3:0.#}° R{4:0.##}",
            step.StepNumber,
            step.BendId,
            dirText,
            step.Bend.AngleDeg,
            step.Bend.InnerRadiusMm);
    }

    /// <summary>
    /// Groups circular holes in the Flat Pattern by identical diameter and places clean, collision-free
    /// Barlow leader callouts (e.g., "2× Ø8 THRU") well clear of Bend IDs and baseline dimensions.
    /// </summary>
    private static int AddGroupedHoleCallouts(
        Inventor.Application app,
        Sheet sheet,
        DrawingView flatView,
        BarlowStyleSet styles,
        string fontName,
        bool enforceBarlow,
        List<SheetRectCm> occupiedBoxes,
        bool hasBendTopBand,
        double bottomDimOffsetCm)
    {
        int created = 0;
        try
        {
            double viewScale = Math.Max(1e-6, flatView.Scale);
            var holeGroups = new Dictionary<string, (double DiaMm, List<(DrawingCurve Curve, Point2d Center)> Holes)>();

            foreach (DrawingCurve curve in flatView.DrawingCurves)
            {
                try
                {
                    if (curve.CurveType != CurveTypeEnum.kCircleCurve) continue;
                    Point2d? center = curve.CenterPoint;
                    if (center is null) continue;

                    double diaMm = 0.0;
                    try
                    {
                        if (curve.ModelGeometry is Edge edge && edge.Geometry is Circle modelCircle)
                        {
                            diaMm = modelCircle.Radius * 20.0;
                        }
                    }
                    catch { }

                    if (diaMm <= 0.3 && curve.Evaluator2D is not null)
                    {
                        curve.Evaluator2D.GetLengthAtParam(0, 2 * Math.PI, out double circumCm);
                        if (circumCm > 0.01) diaMm = (circumCm / Math.PI) / viewScale * 10.0;
                    }

                    if (diaMm < 0.5 || diaMm > 500.0) continue;

                    double rounded = Math.Round(diaMm * 10.0) / 10.0;
                    string key = rounded.ToString("0.0", CultureInfo.InvariantCulture);
                    if (!holeGroups.TryGetValue(key, out var group))
                    {
                        group = (rounded, new List<(DrawingCurve, Point2d)>());
                        holeGroups[key] = group;
                    }
                    group.Holes.Add((curve, center));
                }
                catch { }
            }

            if (holeGroups.Count == 0) return 0;

            TransientGeometry tg = app.TransientGeometry;
            object dimStyle = styles.PrimaryDimensionStyle is not null ? styles.PrimaryDimensionStyle : Type.Missing;
            double vRight = flatView.Left + flatView.Width;
            double vTop = flatView.Top;
            double vBottom = flatView.Top - flatView.Height;

            // Place grouped hole callouts in a clean vertical column on the RIGHT side of the flat pattern (or upper-right),
            // completely clear of the top Bend IDs and bottom baseline dimensions!
            double colX = vRight + 1.05;
            double nextY = vTop + (hasBendTopBand ? 0.55 : 0.35);

            foreach (var kvp in holeGroups.Values.OrderBy(g => g.DiaMm).Take(6))
            {
                // Pick the rightmost hole in this diameter group so the leader is short and never crosses bend lines!
                var best = kvp.Holes.OrderByDescending(h => h.Center.X).First();

                string calloutText = kvp.Holes.Count > 1
                    ? string.Format(CultureInfo.InvariantCulture, "{0}× Ø{1:0.##} THRU", kvp.Holes.Count, kvp.DiaMm)
                    : string.Format(CultureInfo.InvariantCulture, "Ø{0:0.##} THRU", kvp.DiaMm);

                string formatted = enforceBarlow
                    ? BarlowFontEnforcer.BuildBarlowFormattedText(calloutText, fontName, fontSizeCm: 0.22, bold: false)
                    : calloutText;

                // Resolve collision against occupiedBoxes
                double targetY = nextY;
                var candidateBox = new SheetRectCm(colX, targetY - 0.25, 2.6, 0.52);
                int guard = 0;
                while (OverlapsAny(candidateBox, occupiedBoxes) && guard < 12)
                {
                    targetY -= 0.62;
                    candidateBox = new SheetRectCm(colX, targetY - 0.25, 2.6, 0.52);
                    guard++;
                }
                nextY = targetY - 0.65;

                try
                {
                    Point2d textPt = tg.CreatePoint2d(colX, targetY);
                    GeometryIntent holeIntent = sheet.CreateGeometryIntent(best.Curve, PointIntentEnum.kCircularRightPointIntent);

                    ObjectCollection pts = app.TransientObjects.CreateObjectCollection();
                    pts.Add(textPt);
                    pts.Add(holeIntent);

                    sheet.DrawingNotes.LeaderNotes.Add(pts, formatted, dimStyle);
                    occupiedBoxes.Add(candidateBox);
                    created++;
                }
                catch { }
            }

            _ = vBottom;
            _ = bottomDimOffsetCm;
        }
        catch { }
        return created;
    }

    private static bool OverlapsAny(SheetRectCm box, List<SheetRectCm> others)
    {
        foreach (SheetRectCm o in others)
        {
            bool sep = box.Right < o.Left || o.Right < box.Left || box.Top < o.Bottom || o.Top < box.Bottom;
            if (!sep) return true;
        }
        return false;
    }

    private static PredictedBendStep? MatchBendStep(
        Point2D modelMidMm,
        bool isUp,
        List<PredictedBendStep> steps,
        HashSet<int> usedIndices)
    {
        int bestIdx = -1;
        double bestScore = double.MaxValue;

        for (int i = 0; i < steps.Count; i++)
        {
            if (usedIndices.Contains(i)) continue;
            double dist = steps[i].Bend.MidpointMm.DistanceTo(modelMidMm);
            bool dirMatch = (steps[i].Bend.Direction == BendDirection.Up) == isUp;
            double score = dist + (dirMatch ? 0.0 : 50.0);
            if (score < bestScore)
            {
                bestScore = score;
                bestIdx = i;
            }
        }

        if (bestIdx >= 0)
        {
            usedIndices.Add(bestIdx);
            return steps[bestIdx];
        }
        return null;
    }

    // -------------------------------------------------------------------------
    // Bend Sequence Table & Non-Clipping Manufacturing Notes
    // -------------------------------------------------------------------------

    private static CustomTable? AddBendSequenceTable(
        Sheet sheet,
        BendSequencePlan plan,
        Point2D topLeftCm,
        double maxWidthCm,
        TransientGeometry tg,
        BarlowStyleSet styles)
    {
        if (plan.Steps.Count == 0) return null;

        string[] headers = { "SEQ", "ID", "DIR", "ANGLE", "RAD", "LEN", "V-DIE", "TONS", "OPERATOR NOTE" };
        int cols = headers.Length;
        int rows = plan.Steps.Count;

        double[] rawWidths = { 1.0, 0.95, 1.25, 1.45, 1.25, 1.45, 1.30, 1.20, 4.45 };
        double rawSum = rawWidths.Sum();
        double scale = Math.Min(1.0, maxWidthCm / rawSum);
        double[] colWidths = rawWidths.Select(w => Math.Round(w * scale, 3)).ToArray();

        string[] contents = new string[rows * cols];
        int k = 0;
        foreach (PredictedBendStep s in plan.Steps)
        {
            contents[k++] = s.StepNumber.ToString(CultureInfo.InvariantCulture);
            contents[k++] = s.BendId;
            contents[k++] = s.Bend.Direction == BendDirection.Up ? "UP" : "DOWN";
            contents[k++] = string.Format(CultureInfo.InvariantCulture, "{0:0.#}°", s.Bend.AngleDeg);
            contents[k++] = string.Format(CultureInfo.InvariantCulture, "R{0:0.##}", s.Bend.InnerRadiusMm);
            contents[k++] = string.Format(CultureInfo.InvariantCulture, "{0:0.#}", s.Bend.LengthMm);
            contents[k++] = string.Format(CultureInfo.InvariantCulture, "V{0:0.#}", s.RecommendedVDieMm);
            contents[k++] = string.Format(CultureInfo.InvariantCulture, "{0:0.#}", s.EstimatedTonnageMetricTons);
            contents[k++] = s.OperatorNote;
        }

        Point2d pt = tg.CreatePoint2d(topLeftCm.X, topLeftCm.Y);
        CustomTable table = sheet.CustomTables.Add(
            "BEND SEQUENCE TABLE (PRESS BRAKE)",
            pt,
            cols,
            rows,
            ref headers,
            contents,
            colWidths);

        try
        {
            if (styles.TableTitleTextStyle is not null) table.TitleTextStyle = styles.TableTitleTextStyle;
            if (styles.TableHeaderTextStyle is not null) table.ColumnHeaderTextStyle = styles.TableHeaderTextStyle;
            if (styles.TableDataTextStyle is not null) table.DataTextStyle = styles.TableDataTextStyle;
        }
        catch { }

        return table;
    }

    private static void AddManufacturingNotes(
        Sheet sheet,
        BendSequencePlan plan,
        BendSequenceSettings settings,
        int quantity,
        Point2D topLeftCm,
        TransientGeometry tg,
        BarlowStyleSet styles,
        string fontName,
        bool enforceBarlow)
    {
        double maxSpan = Math.Max(plan.Part.FlatWidthMm, plan.Part.FlatHeightMm);
        var (_, _, _, profileTol) = ComputeSheetMetalGdtTolerances(plan.Part.ThicknessMm, maxSpan);

        string brakeText = plan.MaxStepTonnageMetricTons >= 3.0
            ? string.Format(CultureInfo.InvariantCulture, "MAX {0:0.#}t (MIN {1:0}t BRAKE)", plan.MaxStepTonnageMetricTons, plan.RecommendedPressBrakeCapacityTons)
            : string.Format(CultureInfo.InvariantCulture, "MAX BEND FORCE: {0:0.#}t", plan.MaxStepTonnageMetricTons);

        var sb = new StringBuilder();
        bool isSimpleShopNote = settings.ToleranceMode == DrawingToleranceMode.NormalManufacturing ||
                                settings.ToleranceMode == DrawingToleranceMode.FlatPatternIsoAndBendTable;

        sb.AppendLine(isSimpleShopNote
            ? "MANUFACTURING NOTES:"
            : "MANUFACTURING & GD&T NOTES:");
        sb.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "• MATERIAL: {0}  |  THICKNESS: {1:0.###} mm  |  QTY: {2}",
            plan.Part.MaterialName,
            plan.Part.ThicknessMm,
            quantity));
        sb.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "• BLANK: {0:0.#} × {1:0.#} mm  |  MASS: {2:0.###} kg  |  K = {3:0.###}",
            plan.Part.FlatWidthMm,
            plan.Part.FlatHeightMm,
            plan.Part.MassKg,
            plan.Part.KFactor));
        sb.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "• PRESS BRAKE: V{0:0.#} DIE  |  {1} BENDS ({2} OPS)  |  {3}",
            plan.RecommendedPrimaryVDieMm,
            plan.Steps.Count,
            plan.TotalOperationSteps,
            brakeText));
        sb.AppendLine($"• FINISH: {settings.SurfaceFinish.ToUpperInvariant()}  |  DRAWN BY: {settings.MadeBy.ToUpperInvariant()}");
        sb.AppendLine("1. ALL DIMENSIONS IN MM (DECIMAL POINT '.'). DO NOT SCALE.");

        if (isSimpleShopNote)
        {
            sb.AppendLine($"2. GENERAL TOLERANCES: {settings.GeneralToleranceStandard}.");
            sb.AppendLine("3. FOLLOW BEND SEQUENCE TABLE (B1..BN) FOR PRESS-BRAKE FORMING.");
            sb.Append("4. DEBURR ALL LASER-CUT EDGES AND SHARP CORNERS BEFORE BENDING.");
        }
        else if (settings.ToleranceMode == DrawingToleranceMode.ManufacturingWithTolerancesOnly)
        {
            sb.AppendLine("2. FORM & PROFILE TOLERANCES PER [ASME Y14.5-2018] & ISO GPS (NO DATUMS).");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "3. GENERAL FORM PROFILE: UNSPECIFIED SURFACES {0:0.0}. LINEAR/ANGULAR: {1}.",
                profileTol, settings.GeneralToleranceStandard));
            sb.Append("4. FOLLOW BEND SEQUENCE TABLE (B1..BN). DEBURR ALL EDGES BEFORE BENDING.");
        }
        else
        {
            sb.AppendLine("2. GD&T PER [ASME Y14.5-2018] & ISO GPS (ISO 1101 / 5459 / 22081).");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "3. GENERAL PROFILE (ISO 22081 / ASME Y14.5): UNSPECIFIED SURFACES {0:0.0} | A | B | C.",
                profileTol));
            sb.AppendLine(settings.IncludeDatumReferenceView
                ? "4. DATUM REFERENCE FRAME [A|B|C] DEFINED ON DATUM REFERENCE VIEW."
                : "4. DATUM REFERENCE FRAME [A|B|C] DEFINED ON ORTHOGRAPHIC VIEWS.");
            sb.Append("5. FOLLOW BEND SEQUENCE TABLE (B1..BN). DEBURR ALL EDGES BEFORE BENDING.");
        }

        string formatted = enforceBarlow
            ? BarlowFontEnforcer.BuildBarlowFormattedText(sb.ToString(), fontName, fontSizeCm: 0.20, bold: false)
            : sb.ToString();

        // Use AddFitted instead of AddByRectangle so text NEVER clips or overflows!
        Point2d origin = tg.CreatePoint2d(topLeftCm.X, topLeftCm.Y);
        object styleArg = styles.NoteTextStyle is not null ? styles.NoteTextStyle : Type.Missing;
        sheet.DrawingNotes.GeneralNotes.AddFitted(origin, formatted, styleArg);
    }

    // -------------------------------------------------------------------------
    // Optional Step-by-Step Sheet 2
    // -------------------------------------------------------------------------

    private static bool CreateStepByStepBendSheet2(
        Inventor.Application app,
        DrawingDocument drawingDoc,
        Sheet sheet1,
        BendSequencePlan plan,
        BendSequenceSettings settings,
        PreferredSheetSize resolvedSize,
        double tbHeightCm,
        BarlowStyleSet styles,
        string fontName,
        int quantity,
        string scaleLabel)
    {
        Sheet sheet2 = AddBlankSheet(drawingDoc, sheet1, resolvedSize, $"{plan.Part.PartName}_SEQ");

        if (settings.UseCustomBarlowTitleBlock)
        {
            var tbValues = new TitleBlockSheetValues
            {
                MadeBy = string.IsNullOrWhiteSpace(settings.MadeBy) ? "Ajay Oli" : settings.MadeBy.Trim(),
                DateText = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                PartName = $"{plan.Part.PartName} — BEND SEQUENCE GUIDE",
                PartNumber = plan.Part.PartNumber,
                Material = plan.Part.MaterialName,
                ThicknessText = string.Format(CultureInfo.InvariantCulture, "{0:0.###} mm", plan.Part.ThicknessMm),
                QuantityText = BarlowTitleBlockBuilder.FormatQuantityN(quantity),
                Finish = settings.SurfaceFinish,
                ScaleText = "NTS",
                Tolerance = settings.GeneralToleranceStandard,
                MassText = string.Format(CultureInfo.InvariantCulture, "{0:0.###} kg", plan.Part.MassKg),
                SheetText = $"{drawingDoc.Sheets.Count} of {drawingDoc.Sheets.Count}",
                RevisionNumber = string.IsNullOrWhiteSpace(settings.RevisionNumber) ? "0" : settings.RevisionNumber.Trim(),
                ConfidentialityNotice = settings.ConfidentialityNotice
            };
            BarlowTitleBlockBuilder.ApplyToSheet(app, drawingDoc, sheet2, tbValues, styles, fontName);
        }
        else
        {
            try { if (sheet1.TitleBlock is not null) sheet2.AddTitleBlock(sheet1.TitleBlock.Definition); } catch { }
        }

        TransientGeometry tg = app.TransientGeometry;
        double sheetW = sheet2.Width;
        double sheetH = sheet2.Height;

        double leftM = sheetW >= 40.0 ? 2.2 : 1.6;
        double rightM = 1.6;
        double topM = 1.8;
        double bottomM = Math.Max(tbHeightCm + 1.4, 6.0);

        string headerText = string.Format(
            CultureInfo.InvariantCulture,
            "STEP-BY-STEP PRESS-BRAKE BEND SEQUENCE GUIDE  —  {0}  ({1}, t = {2:0.###} mm, QTY {3}, V{4:0.#} DIE)",
            plan.Part.PartName.ToUpperInvariant(),
            plan.Part.MaterialName.ToUpperInvariant(),
            plan.Part.ThicknessMm,
            quantity,
            plan.RecommendedPrimaryVDieMm);

        string headerFmt = settings.EnforceBarlowFontEverywhere
            ? BarlowFontEnforcer.BuildBarlowFormattedText(headerText, fontName, fontSizeCm: 0.32, bold: true)
            : headerText;

        sheet2.DrawingNotes.GeneralNotes.AddFitted(
            tg.CreatePoint2d(leftM, sheetH - topM),
            headerFmt,
            styles.BoldHeadingTextStyle is not null ? styles.BoldHeadingTextStyle : Type.Missing);

        var stages = plan.SimulationStages.Take(12).ToList();
        int count = stages.Count;
        int cols = count <= 2 ? 2 : (count <= 6 ? 3 : 4);
        int rows = (int)Math.Ceiling(count / (double)cols);

        double gridLeft = leftM;
        double gridTop = sheetH - topM - 1.1;
        double gridWidth = sheetW - leftM - rightM;
        double gridHeight = Math.Max(8.0, gridTop - bottomM);

        double gapX = 0.7;
        double gapY = 0.7;
        double cellW = (gridWidth - (cols - 1) * gapX) / cols;
        double cellH = (gridHeight - (rows - 1) * gapY) / rows;

        DrawingSketch sketch = sheet2.Sketches.Add();
        sketch.Name = "BendSequenceStepDiagrams";
        sketch.Edit();

        try
        {
            const double yaw = 0.65;
            const double pitch = 0.58;
            double cyaw = Math.Cos(yaw), syaw = Math.Sin(yaw);
            double cpitch = Math.Cos(pitch), spitch = Math.Sin(pitch);

            Inventor.Color activeBendColor = app.TransientObjects.CreateColor(215, 92, 16);
            Inventor.Color frameColor = app.TransientObjects.CreateColor(120, 138, 160);
            Inventor.Color metalColor = app.TransientObjects.CreateColor(24, 56, 98);

            for (int i = 0; i < count; i++)
            {
                int r = i / cols;
                int c = i % cols;
                double x0 = gridLeft + c * (cellW + gapX);
                double yTop = gridTop - r * (cellH + gapY);
                double y0 = yTop - cellH;

                SketchEntitiesEnumerator rectLines = sketch.SketchLines.AddAsTwoPointRectangle(
                    tg.CreatePoint2d(x0, y0),
                    tg.CreatePoint2d(x0 + cellW, yTop));
                foreach (SketchEntity se in rectLines)
                {
                    if (se is SketchLine sl)
                    {
                        try { sl.OverrideColor = frameColor; sl.LineWeight = 0.018; } catch { }
                    }
                }

                FoldStage3D stage = stages[i];
                string cellTitleFmt = settings.EnforceBarlowFontEverywhere
                    ? BarlowFontEnforcer.BuildBarlowFormattedText(stage.StageTitle, fontName, fontSizeCm: 0.20, bold: true)
                    : stage.StageTitle;
                try
                {
                    sketch.TextBoxes.AddFitted(
                        tg.CreatePoint2d(x0 + 0.25, yTop - 0.22),
                        cellTitleFmt,
                        styles.TableHeaderTextStyle is not null ? styles.TableHeaderTextStyle : Type.Missing);
                }
                catch { }

                var allPts = stage.PlatePolygons3D.Values.SelectMany(v => v).ToList();
                if (allPts.Count == 0) continue;

                double minX = allPts.Min(p => p.X), maxX = allPts.Max(p => p.X);
                double minY = allPts.Min(p => p.Y), maxY = allPts.Max(p => p.Y);
                double minZ = allPts.Min(p => p.Z), maxZ = allPts.Max(p => p.Z);
                var center3D = new Point3D((minX + maxX) * 0.5, (minY + maxY) * 0.5, (minZ + maxZ) * 0.5);

                Point2D ProjectToCam2D(Point3D p)
                {
                    Point3D d = p - center3D;
                    double x1 = d.X * cyaw - d.Y * syaw;
                    double y1 = d.X * syaw + d.Y * cyaw;
                    double z1 = d.Z;
                    double z2 = y1 * spitch + z1 * cpitch;
                    return new Point2D(x1, z2);
                }

                var projPts = allPts.Select(ProjectToCam2D).ToList();
                double pMinX = projPts.Min(p => p.X), pMaxX = projPts.Max(p => p.X);
                double pMinY = projPts.Min(p => p.Y), pMaxY = projPts.Max(p => p.Y);
                double spanX = Math.Max(1.0, pMaxX - pMinX);
                double spanY = Math.Max(1.0, pMaxY - pMinY);

                double drawW = Math.Max(1.0, cellW - 1.0);
                double drawH = Math.Max(1.0, cellH - 1.35);
                double sc = Math.Min(drawW / spanX, drawH / spanY);
                double pMidX = (pMinX + pMaxX) * 0.5;
                double pMidY = (pMinY + pMaxY) * 0.5;
                double cellCx = x0 + cellW * 0.5;
                double cellCy = y0 + (cellH - 0.6) * 0.5;

                Point2d MapPt(Point3D pt)
                {
                    Point2D pr = ProjectToCam2D(pt);
                    return tg.CreatePoint2d(cellCx + (pr.X - pMidX) * sc, cellCy + (pr.Y - pMidY) * sc);
                }

                foreach (var kvp in stage.PlatePolygons3D)
                {
                    List<Point3D> poly = kvp.Value;
                    if (poly.Count < 3) continue;
                    for (int k = 0; k < poly.Count; k++)
                    {
                        Point2d a = MapPt(poly[k]);
                        Point2d b = MapPt(poly[(k + 1) % poly.Count]);
                        if (double.Hypot(b.X - a.X, b.Y - a.Y) < 0.03) continue;
                        try
                        {
                            SketchLine sl = sketch.SketchLines.AddByTwoPoints(a, b);
                            sl.OverrideColor = metalColor;
                            sl.LineWeight = 0.025;
                        }
                        catch { }
                    }
                }

                var activeSet = new HashSet<int>(stage.ActiveStepIndices);
                foreach (var kvp in stage.BendLines3D)
                {
                    if (!activeSet.Contains(kvp.Key)) continue;
                    Point2d a = MapPt(kvp.Value.Start);
                    Point2d b = MapPt(kvp.Value.End);
                    if (double.Hypot(b.X - a.X, b.Y - a.Y) < 0.03) continue;
                    try
                    {
                        SketchLine sl = sketch.SketchLines.AddByTwoPoints(a, b);
                        sl.OverrideColor = activeBendColor;
                        sl.LineWeight = 0.06;
                    }
                    catch { }
                }
            }
        }
        finally
        {
            sketch.ExitEdit();
        }

        _ = scaleLabel;
        return true;
    }

    // -------------------------------------------------------------------------
    // iProperties, Sheet Naming & PDF Export
    // -------------------------------------------------------------------------

    private static string SanitizeSheetName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Sheet";
        string clean = raw.Replace(":", "_").Replace("\\", "_").Replace("/", "_").Trim();
        return clean.Length > 32 ? clean.Substring(0, 32) : clean;
    }

    private static void CopyPartPropertiesToDrawing(
        PartDocument partDoc,
        DrawingDocument drawingDoc,
        BendSequencePlan plan,
        string scaleLabel,
        int quantity,
        BendSequenceSettings settings)
    {
        void SetProp(string setName, string propName, object value)
        {
            try { drawingDoc.PropertySets[setName][propName].Value = value; } catch { }
        }

        string title = string.IsNullOrWhiteSpace(plan.Part.Description)
            ? plan.Part.PartName
            : plan.Part.Description;

        string author = string.IsNullOrWhiteSpace(settings.MadeBy) ? "Ajay Oli" : settings.MadeBy.Trim();

        SetProp("Inventor Summary Information", "Title", title);
        SetProp("Inventor Summary Information", "Author", author);
        SetProp("Design Tracking Properties", "Designer", author);
        SetProp("Design Tracking Properties", "Engineer", author);
        SetProp("Design Tracking Properties", "Part Number", plan.Part.PartNumber);
        SetProp("Design Tracking Properties", "Description", title);
        SetProp("Design Tracking Properties", "Material", plan.Part.MaterialName);
        SetProp("Design Tracking Properties", "Creation Time", DateTime.Now);

        try
        {
            PropertySet custom = drawingDoc.PropertySets["Inventor User Defined Properties"];
            UpsertCustomProp(custom, "MadeBy", author);
            UpsertCustomProp(custom, "Quantity", quantity.ToString(CultureInfo.InvariantCulture));
            UpsertCustomProp(custom, "Thickness", string.Format(CultureInfo.InvariantCulture, "{0:0.###} mm", plan.Part.ThicknessMm));
            UpsertCustomProp(custom, "FlatSize", string.Format(CultureInfo.InvariantCulture, "{0:0.#} x {1:0.#} mm", plan.Part.FlatWidthMm, plan.Part.FlatHeightMm));
            UpsertCustomProp(custom, "BendCount", plan.Steps.Count.ToString(CultureInfo.InvariantCulture));
            UpsertCustomProp(custom, "RecommendedVDie", string.Format(CultureInfo.InvariantCulture, "V{0:0.#}", plan.RecommendedPrimaryVDieMm));
            UpsertCustomProp(custom, "MaxBendTonnage", string.Format(CultureInfo.InvariantCulture, "{0:0.#} t", plan.MaxStepTonnageMetricTons));
            UpsertCustomProp(custom, "SurfaceFinish", settings.SurfaceFinish);
            UpsertCustomProp(custom, "GeneralTolerance", settings.GeneralToleranceStandard);
            UpsertCustomProp(custom, "DrawingScale", scaleLabel);
            UpsertCustomProp(custom, "Confidentiality", settings.ConfidentialityNotice);
        }
        catch { }

        _ = partDoc;
    }

    private static void UpsertCustomProp(PropertySet customSet, string name, object value)
    {
        try { customSet[name].Value = value; }
        catch { try { customSet.Add(value, name); } catch { } }
    }

    public static bool TryExportPdf(
        Inventor.Application inventorApp,
        DrawingDocument drawingDoc,
        string pdfPath,
        out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            if (inventorApp.ApplicationAddIns.ItemById[PdfTranslatorAddInId] is not TranslatorAddIn pdfAddIn)
            {
                errorMessage = "Inventor PDF Translator Add-in not found.";
                return false;
            }

            TranslationContext context = inventorApp.TransientObjects.CreateTranslationContext();
            context.Type = IOMechanismEnum.kFileBrowseIOMechanism;

            NameValueMap options = inventorApp.TransientObjects.CreateNameValueMap();
            DataMedium medium = inventorApp.TransientObjects.CreateDataMedium();
            medium.FileName = pdfPath;

            if (pdfAddIn.HasSaveCopyAsOptions[drawingDoc, context, options])
            {
                options.Value["All_Color_AS_Black"] = 0;
                options.Value["Remove_Line_Weights"] = 0;
                options.Value["Vector_Resolution"] = 400;
                options.Value["Sheet_Range"] = PrintRangeEnum.kPrintAllSheets;
            }

            pdfAddIn.SaveCopyAs(drawingDoc, context, options, medium);
            return System.IO.File.Exists(pdfPath);
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            AddinLogger.Warn($"PDF export failed for '{pdfPath}': {ex.Message}");
            return false;
        }
    }
}
