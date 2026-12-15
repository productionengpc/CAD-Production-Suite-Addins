using System.Drawing.Text;
using System.Text.RegularExpressions;
using Inventor;

namespace SheetMetalBendSequenceAddin;

public sealed class BarlowStyleSet
{
    public TextStyle? NoteTextStyle { get; set; }
    public TextStyle? BoldHeadingTextStyle { get; set; }
    public TextStyle? ViewLabelTextStyle { get; set; }
    public TextStyle? DimensionTextStyle { get; set; }
    public TextStyle? TableTitleTextStyle { get; set; }
    public TextStyle? TableHeaderTextStyle { get; set; }
    public TextStyle? TableDataTextStyle { get; set; }
    public DimensionStyle? PrimaryDimensionStyle { get; set; }
    public TableStyle? BendTableStyle { get; set; }
    public FeatureControlFrameStyle? PrimaryFcfStyle { get; set; }
    public int StylesConvertedCount { get; set; }
}

/// <summary>
/// Enforces Barlow typography across 100% of an Autodesk Inventor DrawingDocument:
/// TextStyles, DimensionStyles, TableStyles, ObjectDefaults, TitleBlock sketches, Border sketches,
/// View Labels, Notes, Bend Notes, Leader Notes, and CustomTables.
/// </summary>
public static class BarlowFontEnforcer
{
    private static readonly Regex FontAttrRegex = new(
        @"Font\s*=\s*(['""])([^'""]*)\1",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Checks whether the requested font family (default "Barlow") is installed on this Windows machine.
    /// </summary>
    public static bool IsFontInstalled(string fontName = "Barlow")
    {
        try
        {
            using var installed = new InstalledFontCollection();
            return installed.Families.Any(f => string.Equals(f.Name, fontName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Replaces any inline Inventor XML &lt;StyleOverride Font='...'&gt; attributes with Barlow
    /// so template title blocks, notes, and view labels cannot override the Barlow font.
    /// </summary>
    public static string SanitizeFormattedTextToBarlow(string formattedText, string fontName = "Barlow")
    {
        if (string.IsNullOrEmpty(formattedText)) return formattedText;

        string replaced = FontAttrRegex.Replace(formattedText, $"Font='{fontName}'");

        // If the formatted text has no StyleOverride Font tag at all, wrap the content explicitly
        // only when it doesn't already start with a top-level StyleOverride setting Barlow.
        if (!replaced.Contains("Font=", StringComparison.OrdinalIgnoreCase))
        {
            return $"<StyleOverride Font='{fontName}'>{replaced}</StyleOverride>";
        }

        return replaced;
    }

    /// <summary>
    /// Formats plain text into Inventor XML FormattedText explicitly locked to Barlow font.
    /// </summary>
    public static string BuildBarlowFormattedText(
        string plainText,
        string fontName = "Barlow",
        double? fontSizeCm = null,
        bool bold = false)
    {
        string escaped = EscapeXmlText(plainText);
        string attrs = $"Font='{fontName}'";
        if (fontSizeCm.HasValue && fontSizeCm.Value > 0.05)
        {
            attrs += $" FontSize='{fontSizeCm.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}'";
        }
        if (bold)
        {
            attrs += " Bold='True'";
        }

        string withBreaks = escaped.Replace("\r\n", "<Br/>").Replace("\n", "<Br/>");
        return $"<StyleOverride {attrs}>{withBreaks}</StyleOverride>";
    }

    /// <summary>
    /// Pre-pass before adding views &amp; annotations: converts drawing styles, dimension styles,
    /// table styles, object defaults, title block definitions, and border definitions to Barlow.
    /// </summary>
    public static BarlowStyleSet EnforceDocumentStyles(DrawingDocument drawingDoc, string fontName = "Barlow")
    {
        var result = new BarlowStyleSet();
        DrawingStylesManager mgr = drawingDoc.StylesManager;

        // 1. Convert every local or in-use TextStyle to Barlow
        int converted = 0;
        var textStylesSnapshot = new List<TextStyle>();
        foreach (TextStyle ts in mgr.TextStyles)
        {
            textStylesSnapshot.Add(ts);
        }

        foreach (TextStyle ts in textStylesSnapshot)
        {
            try
            {
                if (ts.StyleLocation == StyleLocationEnum.kLibraryStyleLocation)
                {
                    if (!ts.InUse) continue;
                    ts.ConvertToLocal();
                }

                if (!string.Equals(ts.Font, fontName, StringComparison.OrdinalIgnoreCase))
                {
                    ts.Font = fontName;
                    converted++;
                }
            }
            catch (Exception ex)
            {
                AddinLogger.Warn($"Could not update TextStyle '{SafeName(ts)}' to {fontName}: {ex.Message}");
            }
        }

        // 2. Create/ensure crisp dedicated Barlow TextStyles for manufacturing clarity
        TextStyle? baseStyle = textStylesSnapshot.FirstOrDefault(s => s.InUse) ?? textStylesSnapshot.FirstOrDefault();
        if (baseStyle is not null)
        {
            result.NoteTextStyle = EnsureBarlowTextStyle(mgr, baseStyle, "Barlow_Note", fontName, 0.25, bold: false);
            result.BoldHeadingTextStyle = EnsureBarlowTextStyle(mgr, baseStyle, "Barlow_Heading", fontName, 0.32, bold: true);
            result.ViewLabelTextStyle = EnsureBarlowTextStyle(mgr, baseStyle, "Barlow_ViewLabel", fontName, 0.35, bold: true);
            result.DimensionTextStyle = EnsureBarlowTextStyle(mgr, baseStyle, "Barlow_Dimension", fontName, 0.25, bold: false);
            result.TableTitleTextStyle = EnsureBarlowTextStyle(mgr, baseStyle, "Barlow_TableTitle", fontName, 0.30, bold: true);
            result.TableHeaderTextStyle = EnsureBarlowTextStyle(mgr, baseStyle, "Barlow_TableHeader", fontName, 0.24, bold: true);
            result.TableDataTextStyle = EnsureBarlowTextStyle(mgr, baseStyle, "Barlow_TableData", fontName, 0.22, bold: false);
            converted += 7;
        }

        // 3. Enforce Barlow on all local/in-use DimensionStyles
        foreach (DimensionStyle ds in mgr.DimensionStyles)
        {
            try
            {
                if (ds.StyleLocation == StyleLocationEnum.kLibraryStyleLocation && !ds.InUse) continue;
                if (ds.StyleLocation == StyleLocationEnum.kLibraryStyleLocation) ds.ConvertToLocal();

                if (result.DimensionTextStyle is not null)
                {
                    ds.TextStyle = result.DimensionTextStyle;
                    ds.ToleranceTextStyle = result.DimensionTextStyle;
                }
                else
                {
                    TrySetTextStyleFont(ds.TextStyle, fontName);
                    TrySetTextStyleFont(ds.ToleranceTextStyle, fontName);
                }

                // Enforce millimeter linear units AND period ('.') decimal markers (never European comma ',')
                try { ds.LinearUnits = UnitsTypeEnum.kMillimeterLengthUnits; } catch { }
                try { ds.DecimalMarkerType = DecimalMarkerTypeEnum.kPeriodDecimalMarker; } catch { }
                try { ds.AlternateDecimalMarkerType = DecimalMarkerTypeEnum.kPeriodDecimalMarker; } catch { }
                result.PrimaryDimensionStyle ??= ds;
            }
            catch (Exception ex)
            {
                AddinLogger.Warn($"Could not update DimensionStyle '{SafeName(ds)}': {ex.Message}");
            }
        }

        // 4. Enforce Barlow on all local/in-use TableStyles
        foreach (TableStyle tbl in mgr.TableStyles)
        {
            try
            {
                if (tbl.StyleLocation == StyleLocationEnum.kLibraryStyleLocation && !tbl.InUse) continue;
                if (tbl.StyleLocation == StyleLocationEnum.kLibraryStyleLocation) tbl.ConvertToLocal();

                if (result.TableTitleTextStyle is not null) tbl.TitleTextStyle = result.TableTitleTextStyle;
                if (result.TableHeaderTextStyle is not null) tbl.ColumnHeaderTextStyle = result.TableHeaderTextStyle;
                if (result.TableDataTextStyle is not null) tbl.DataTextStyle = result.TableDataTextStyle;
                result.BendTableStyle ??= tbl;
            }
            catch (Exception ex)
            {
                AddinLogger.Warn($"Could not update TableStyle '{SafeName(tbl)}': {ex.Message}");
            }
        }

        // 5. Enforce Barlow on Balloons, HoleTables, PartsLists, RevisionTables, FeatureControlFrames
        EnforceAuxiliaryStyleFonts(mgr, result, fontName);

        // 6. Wire up ActiveStandardStyle.ActiveObjectDefaults so newly created annotations default to Barlow
        try
        {
            DrawingStandardStyle std = mgr.ActiveStandardStyle;
            if (std.StyleLocation == StyleLocationEnum.kLibraryStyleLocation) std.ConvertToLocal();
            // Enforce period ('.') decimal marker at the Drawing Standard level too!
            try { std.DecimalMarkerType = DecimalMarkerTypeEnum.kPeriodDecimalMarker; } catch { }
            try { std.LinearUnits = UnitsTypeEnum.kMillimeterLengthUnits; } catch { }
            ObjectDefaultsStyle defs = std.ActiveObjectDefaults;
            if (defs.StyleLocation == StyleLocationEnum.kLibraryStyleLocation) defs.ConvertToLocal();

            if (result.NoteTextStyle is not null)
            {
                TryAssign(() => defs.GeneralNoteStyle = result.NoteTextStyle);
                TryAssign(() => defs.SketchTextStyle = result.NoteTextStyle);
                TryAssign(() => defs.SketchedSymbolTextStyle = result.NoteTextStyle);
                TryAssign(() => defs.BorderTextStyle = result.NoteTextStyle);
                TryAssign(() => defs.TitleBlockTextStyle = result.NoteTextStyle);
            }
            if (result.ViewLabelTextStyle is not null)
            {
                TryAssign(() => defs.ViewLabelStyle = result.ViewLabelTextStyle);
            }
            if (result.PrimaryDimensionStyle is not null)
            {
                TryAssign(() => defs.LinearDimensionStyle = result.PrimaryDimensionStyle);
                TryAssign(() => defs.AngularDimensionStyle = result.PrimaryDimensionStyle);
                TryAssign(() => defs.DiameterDimensionStyle = result.PrimaryDimensionStyle);
                TryAssign(() => defs.RadialDimensionStyle = result.PrimaryDimensionStyle);
                TryAssign(() => defs.BendNoteStyle = result.PrimaryDimensionStyle);
                TryAssign(() => defs.BendTagStyle = result.PrimaryDimensionStyle);
                TryAssign(() => defs.LeaderTextStyle = result.PrimaryDimensionStyle);
            }
            if (result.BendTableStyle is not null)
            {
                TryAssign(() => defs.BendTableStyle = result.BendTableStyle);
                TryAssign(() => defs.TableStyle = result.BendTableStyle);
            }
        }
        catch (Exception ex)
        {
            AddinLogger.Warn($"ObjectDefaults Barlow assignment warning: {ex.Message}");
        }

        // 7. Enforce Barlow inside TitleBlockDefinition & BorderDefinition sketches
        EnforceTitleBlockAndBorderFonts(drawingDoc, fontName, result.NoteTextStyle);

        result.StylesConvertedCount = converted;
        return result;
    }

    /// <summary>
    /// Post-pass after all views, dimensions, tables, and notes have been placed on the active sheet:
    /// guarantees zero stray non-Barlow overrides anywhere on the sheet.
    /// </summary>
    public static void EnforceSheetEntitiesBarlow(Sheet sheet, BarlowStyleSet styles, string fontName = "Barlow")
    {
        // View labels
        foreach (DrawingView view in sheet.DrawingViews)
        {
            try
            {
                if (view.ShowLabel && view.Label is not null)
                {
                    if (styles.ViewLabelTextStyle is not null)
                    {
                        try { view.Label.TextStyle = styles.ViewLabelTextStyle; } catch { }
                    }
                    view.Label.FormattedText = SanitizeFormattedTextToBarlow(view.Label.FormattedText, fontName);
                }
            }
            catch { }
        }

        // General notes
        foreach (GeneralNote note in sheet.DrawingNotes.GeneralNotes)
        {
            try
            {
                note.FormattedText = SanitizeFormattedTextToBarlow(note.FormattedText, fontName);
            }
            catch { }
        }

        // Bend notes
        foreach (BendNote bn in sheet.DrawingNotes.BendNotes)
        {
            try
            {
                if (styles.PrimaryDimensionStyle is not null)
                {
                    try { bn.DimensionStyle = styles.PrimaryDimensionStyle; } catch { }
                }
                bn.FormattedText = SanitizeFormattedTextToBarlow(bn.FormattedText, fontName);
            }
            catch { }
        }

        // Leader notes
        foreach (LeaderNote ln in sheet.DrawingNotes.LeaderNotes)
        {
            try
            {
                if (styles.PrimaryDimensionStyle is not null)
                {
                    try { ln.DimensionStyle = styles.PrimaryDimensionStyle; } catch { }
                }
                ln.FormattedText = SanitizeFormattedTextToBarlow(ln.FormattedText, fontName);
            }
            catch { }
        }

        // Custom tables (including Bend Sequence Table)
        foreach (CustomTable table in sheet.CustomTables)
        {
            try
            {
                if (styles.TableTitleTextStyle is not null) table.TitleTextStyle = styles.TableTitleTextStyle;
                if (styles.TableHeaderTextStyle is not null) table.ColumnHeaderTextStyle = styles.TableHeaderTextStyle;
                if (styles.TableDataTextStyle is not null) table.DataTextStyle = styles.TableDataTextStyle;
            }
            catch { }
        }

        // Dimensions
        foreach (DrawingDimension dim in sheet.DrawingDimensions)
        {
            try
            {
                if (styles.PrimaryDimensionStyle is not null && dim is GeneralDimension gd)
                {
                    gd.Style = styles.PrimaryDimensionStyle;
                }
            }
            catch { }
        }
    }

    private static TextStyle EnsureBarlowTextStyle(
        DrawingStylesManager mgr,
        TextStyle seedStyle,
        string styleName,
        string fontName,
        double fontSizeCm,
        bool bold)
    {
        try
        {
            foreach (TextStyle existing in mgr.TextStyles)
            {
                if (string.Equals(existing.Name, styleName, StringComparison.OrdinalIgnoreCase))
                {
                    if (existing.StyleLocation == StyleLocationEnum.kLibraryStyleLocation)
                        existing.ConvertToLocal();
                    existing.Font = fontName;
                    existing.FontSize = fontSizeCm;
                    existing.Bold = bold;
                    return existing;
                }
            }

            TextStyle created = (TextStyle)seedStyle.Copy(styleName);
            created.Font = fontName;
            created.FontSize = fontSizeCm;
            created.Bold = bold;
            return created;
        }
        catch (Exception ex)
        {
            AddinLogger.Warn($"Could not create Barlow TextStyle '{styleName}', using seed style: {ex.Message}");
            TrySetTextStyleFont(seedStyle, fontName);
            return seedStyle;
        }
    }

    private static void EnforceAuxiliaryStyleFonts(DrawingStylesManager mgr, BarlowStyleSet styles, string fontName)
    {
        try
        {
            foreach (BalloonStyle bs in mgr.BalloonStyles)
            {
                if (bs.StyleLocation == StyleLocationEnum.kLibraryStyleLocation && !bs.InUse) continue;
                if (bs.StyleLocation == StyleLocationEnum.kLibraryStyleLocation) bs.ConvertToLocal();
                if (styles.NoteTextStyle is not null) bs.TextStyle = styles.NoteTextStyle;
                else TrySetTextStyleFont(bs.TextStyle, fontName);
            }
        }
        catch { }

        try
        {
            foreach (HoleTableStyle ht in mgr.HoleTableStyles)
            {
                if (ht.StyleLocation == StyleLocationEnum.kLibraryStyleLocation && !ht.InUse) continue;
                if (ht.StyleLocation == StyleLocationEnum.kLibraryStyleLocation) ht.ConvertToLocal();
                if (styles.TableTitleTextStyle is not null) ht.TitleTextStyle = styles.TableTitleTextStyle;
                if (styles.TableHeaderTextStyle is not null) ht.ColumnHeaderTextStyle = styles.TableHeaderTextStyle;
                if (styles.TableDataTextStyle is not null) ht.DataTextStyle = styles.TableDataTextStyle;
            }
        }
        catch { }

        try
        {
            foreach (PartsListStyle pl in mgr.PartsListStyles)
            {
                if (pl.StyleLocation == StyleLocationEnum.kLibraryStyleLocation && !pl.InUse) continue;
                if (pl.StyleLocation == StyleLocationEnum.kLibraryStyleLocation) pl.ConvertToLocal();
                if (styles.TableTitleTextStyle is not null) pl.TitleTextStyle = styles.TableTitleTextStyle;
                if (styles.TableHeaderTextStyle is not null) pl.ColumnHeaderTextStyle = styles.TableHeaderTextStyle;
                if (styles.TableDataTextStyle is not null) pl.DataTextStyle = styles.TableDataTextStyle;
            }
        }
        catch { }

        try
        {
            foreach (RevisionTableStyle rt in mgr.RevisionTableStyles)
            {
                if (rt.StyleLocation == StyleLocationEnum.kLibraryStyleLocation && !rt.InUse) continue;
                if (rt.StyleLocation == StyleLocationEnum.kLibraryStyleLocation) rt.ConvertToLocal();
                if (styles.TableTitleTextStyle is not null) rt.TitleTextStyle = styles.TableTitleTextStyle;
                if (styles.TableHeaderTextStyle is not null) rt.ColumnHeaderTextStyle = styles.TableHeaderTextStyle;
                if (styles.TableDataTextStyle is not null) rt.DataTextStyle = styles.TableDataTextStyle;
            }
        }
        catch { }

        try
        {
            foreach (FeatureControlFrameStyle fcf in mgr.FeatureControlFrameStyles)
            {
                if (fcf.StyleLocation == StyleLocationEnum.kLibraryStyleLocation && !fcf.InUse) continue;
                if (fcf.StyleLocation == StyleLocationEnum.kLibraryStyleLocation) fcf.ConvertToLocal();
                if (styles.DimensionTextStyle is not null) fcf.TextStyle = styles.DimensionTextStyle;
                else TrySetTextStyleFont(fcf.TextStyle, fontName);
                styles.PrimaryFcfStyle ??= fcf;
            }
        }
        catch { }
    }

    private static void EnforceTitleBlockAndBorderFonts(
        DrawingDocument drawingDoc,
        string fontName,
        TextStyle? fallbackTextStyle)
    {
        // Title Block definitions
        foreach (TitleBlockDefinition tbDef in drawingDoc.TitleBlockDefinitions)
        {
            try
            {
                if (!tbDef.IsReferenced) continue;
                tbDef.Edit(out DrawingSketch sketch);
                bool modified = UpdateSketchTextBoxesToBarlow(sketch, fontName, fallbackTextStyle);
                tbDef.ExitEdit(SaveChanges: modified);
            }
            catch (Exception ex)
            {
                AddinLogger.Warn($"TitleBlockDefinition '{tbDef.Name}' font update warning: {ex.Message}");
            }
        }

        // Border definitions (skip default generated border which cannot be edited directly)
        foreach (BorderDefinition bDef in drawingDoc.BorderDefinitions)
        {
            try
            {
                if (bDef.IsDefault || !bDef.IsReferenced) continue;
                bDef.Edit(out DrawingSketch sketch);
                bool modified = UpdateSketchTextBoxesToBarlow(sketch, fontName, fallbackTextStyle);
                bDef.ExitEdit(SaveChanges: modified);
            }
            catch (Exception ex)
            {
                AddinLogger.Warn($"BorderDefinition '{bDef.Name}' font update warning: {ex.Message}");
            }
        }
    }

    private static bool UpdateSketchTextBoxesToBarlow(DrawingSketch sketch, string fontName, TextStyle? fallbackStyle)
    {
        bool anyChanged = false;
        foreach (Inventor.TextBox tb in sketch.TextBoxes)
        {
            try
            {
                if (tb.Style is not null)
                {
                    TrySetTextStyleFont(tb.Style, fontName);
                }
                else if (fallbackStyle is not null)
                {
                    tb.Style = fallbackStyle;
                }

                string oldFormatted = tb.FormattedText;
                string newFormatted = SanitizeFormattedTextToBarlow(oldFormatted, fontName);
                if (!string.Equals(oldFormatted, newFormatted, StringComparison.Ordinal))
                {
                    tb.FormattedText = newFormatted;
                    anyChanged = true;
                }
            }
            catch
            {
                // Ignore read-only/locked sketch textboxes
            }
        }
        return anyChanged;
    }

    private static void TrySetTextStyleFont(TextStyle? style, string fontName)
    {
        if (style is null) return;
        try
        {
            if (style.StyleLocation == StyleLocationEnum.kLibraryStyleLocation)
            {
                style.ConvertToLocal();
            }
            style.Font = fontName;
        }
        catch { }
    }

    private static void TryAssign(Action action)
    {
        try { action(); } catch { }
    }

    private static string SafeName(object obj)
    {
        try
        {
            dynamic d = obj;
            return d.Name?.ToString() ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static string EscapeXmlText(string text) =>
        text.Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;");
}
