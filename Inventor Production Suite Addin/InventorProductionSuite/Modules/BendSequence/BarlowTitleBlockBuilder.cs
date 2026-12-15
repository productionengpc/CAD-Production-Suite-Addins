using System.Globalization;
using Inventor;

namespace SheetMetalBendSequenceAddin;

public sealed class TitleBlockSheetValues
{
    public string MadeBy { get; init; } = "Ajay Oli";
    public string DateText { get; init; } = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string PartName { get; init; } = "";
    public string PartNumber { get; init; } = "";
    public string Material { get; init; } = "";
    public string ThicknessText { get; init; } = "";
    public string QuantityText { get; init; } = "1N";
    public string Finish { get; init; } = "";
    public string ScaleText { get; init; } = "1:1";
    public string Tolerance { get; init; } = "+/-0.5mm, +/-0.5 degrees";
    public string MassText { get; init; } = "";
    public string SheetText { get; init; } = "1 of 1";
    public string RevisionNumber { get; init; } = "0";
    public string ConfidentialityNotice { get; init; } =
        "ALL INFORMATION CONTAINED HEREIN IS PROPRIETARY, AND AS SUCH, MAY NOT BE REPRODUCED IN WHOLE OR PART, OR DISCLOSED TO OTHERS, WITHOUT THE PRIOR WRITTEN CONSENT OF YATRI DESIGN STUDIO PVT. LTD.";
}

/// <summary>
/// Builds and attaches an ultra-compact Yatri Design Studio Pvt. Ltd. Barlow Title Block (7.0 × 2.0 cm)
/// with larger inline Barlow typography so every field stays crisp and legible while maximizing drawing area:
/// - Left Column (2.75 cm):
///     1. Yatri Design Studio Pvt. Ltd. Proprietary Notice
///     2. Notes (a. Tolerance, b. Quantity N / M)
///     3. YATRI DESIGN STUDIO mark
/// - Right Column (4.25 cm, 4 inline rows of 0.50 cm each):
///     Row 1: Part: [Part Name]
///     Row 2: By: [Ajay Oli] | [Date]
///     Row 3: QTY: [1N] | T: [3 mm] | [Material]
///     Row 4: Sc: [1:1] | Sht: [1 of N] | Rev: [0]
/// </summary>
public static class BarlowTitleBlockBuilder
{
    public const string DefinitionName = "Yatri_Barlow_Compact20_TitleBlock";
    public const double WidthCm = 7.0;
    public const double HeightCm = 2.0;

    public static TitleBlockDefinition GetOrCreateDefinition(
        Inventor.Application app,
        DrawingDocument drawingDoc,
        BarlowStyleSet styles,
        string fontName,
        string confidentialityNotice,
        string toleranceNote)
    {
        foreach (TitleBlockDefinition existing in drawingDoc.TitleBlockDefinitions)
        {
            if (string.Equals(existing.Name, DefinitionName, StringComparison.OrdinalIgnoreCase))
            {
                return existing;
            }
        }

        TitleBlockDefinition def = drawingDoc.TitleBlockDefinitions.Add(DefinitionName);
        def.Edit(out DrawingSketch sketch);

        try
        {
            TransientGeometry tg = app.TransientGeometry;
            Inventor.Color outerLineColor = app.TransientObjects.CreateColor(15, 22, 32);
            Inventor.Color innerLineColor = app.TransientObjects.CreateColor(38, 48, 64);

            // Ultra-compact outer border (7.0 cm x 2.0 cm)
            DrawLine(sketch, tg, 0.0, 0.0, WidthCm, 0.0, 0.038, outerLineColor);
            DrawLine(sketch, tg, WidthCm, 0.0, WidthCm, HeightCm, 0.038, outerLineColor);
            DrawLine(sketch, tg, WidthCm, HeightCm, 0.0, HeightCm, 0.038, outerLineColor);
            DrawLine(sketch, tg, 0.0, HeightCm, 0.0, 0.0, 0.038, outerLineColor);

            // Main vertical divider: Left (0..2.75) = Confidentiality + Notes + Yatri; Right (2.75..7.00) = Fields
            const double splitX = 2.75;
            DrawLine(sketch, tg, splitX, 0.0, splitX, HeightCm, 0.030, outerLineColor);

            // --- Left Column Horizontal Dividers ---
            // Top box (1.12..2.00): Confidentiality Notice
            // Mid box (0.44..1.12): Notes (a. Tolerance, b. Quantity N / M)
            // Bottom box (0.00..0.44): YATRI DESIGN STUDIO brand strip
            DrawLine(sketch, tg, 0.0, 1.12, splitX, 1.12, 0.020, innerLineColor);
            DrawLine(sketch, tg, 0.0, 0.44, splitX, 0.44, 0.020, innerLineColor);

            // --- Right Column Grid (X = 2.75 .. 7.00, width 4.25 cm, 4 inline rows of 0.50 cm) ---
            // Row 1 (1.50..2.00): Part Name (full width 4.25 cm)
            // Row 2 (1.00..1.50): Drawn By (2.75..5.10) | Date (5.10..7.00)
            // Row 3 (0.50..1.00): QTY (2.75..3.92) | Thick (3.92..5.20) | Mat (5.20..7.00)
            // Row 4 (0.00..0.50): Scale (2.75..4.15) | Sheet (4.15..5.80) | Rev (5.80..7.00)
            DrawLine(sketch, tg, splitX, 1.50, WidthCm, 1.50, 0.020, innerLineColor);
            DrawLine(sketch, tg, splitX, 1.00, WidthCm, 1.00, 0.020, innerLineColor);
            DrawLine(sketch, tg, splitX, 0.50, WidthCm, 0.50, 0.020, innerLineColor);

            // Vertical cell dividers in Right Column
            DrawLine(sketch, tg, 5.10, 1.00, 5.10, 1.50, 0.020, innerLineColor); // Row 2: Drawn By | Date
            DrawLine(sketch, tg, 3.92, 0.50, 3.92, 1.00, 0.020, innerLineColor); // Row 3: QTY | Thick
            DrawLine(sketch, tg, 5.20, 0.50, 5.20, 1.00, 0.020, innerLineColor); // Row 3: Thick | Mat
            DrawLine(sketch, tg, 4.15, 0.00, 4.15, 0.50, 0.020, innerLineColor); // Row 4: Scale | Sheet
            DrawLine(sketch, tg, 5.80, 0.00, 5.80, 0.50, 0.020, innerLineColor); // Row 4: Sheet | Rev

            object styleArg = styles.NoteTextStyle is not null ? styles.NoteTextStyle : Type.Missing;

            // --- Left Column Static Content (Larger Barlow text!) ---
            // 1. Confidentiality Notice (Yatri Design Studio Pvt. Ltd.)
            string confText = "PROPRIETARY: YATRI DESIGN STUDIO PVT. LTD. DO NOT REPRODUCE OR DISCLOSE WITHOUT WRITTEN CONSENT.";
            if (!string.IsNullOrWhiteSpace(confidentialityNotice) && confidentialityNotice.Length <= 110)
            {
                confText = confidentialityNotice;
            }
            AddWrappedText(sketch, tg, 0.05, 1.98, splitX - 0.05, 1.14, confText, fontName, 0.092, bold: true, centered: true, styleArg);

            // 2. Notes (a. Tolerance, b. Quantity N / M)
            string tolVal = string.IsNullOrWhiteSpace(toleranceNote) ? "+/-0.5mm, +/-0.5°" : toleranceNote.Replace("degrees", "°", StringComparison.OrdinalIgnoreCase);
            string notesText = $"Notes: a. Tol: {tolVal}\nb. Qty: N=shown, M=mirrored.";
            AddWrappedText(sketch, tg, 0.05, 1.10, splitX - 0.05, 0.46, notesText, fontName, 0.095, bold: false, centered: false, styleArg);

            // 3. YATRI DESIGN STUDIO Brand Strip
            AddWrappedText(sketch, tg, 0.05, 0.42, splitX - 0.05, 0.02, "YATRI  DESIGN STUDIO", fontName, 0.145, bold: true, centered: true, styleArg);

            // --- Right Column Inline Prompted Entries (LARGER font sizes! Exact order MUST match BuildPromptStrings!) ---
            // 0: PART_NAME
            AddInlinePromptField(sketch, tg, splitX + 0.06, 1.98, WidthCm - 0.05, 1.52, "Part: ", "PART_NAME", fontName, 0.175, bold: true, styleArg);
            // 1: DRAWN_BY
            AddInlinePromptField(sketch, tg, splitX + 0.06, 1.48, 5.06, 1.02, "By: ", "DRAWN_BY", fontName, 0.175, bold: true, styleArg);
            // 2: DATE
            AddInlinePromptField(sketch, tg, 5.14, 1.48, WidthCm - 0.05, 1.02, "", "DATE", fontName, 0.155, bold: false, styleArg);
            // 3: QTY (e.g. "1N" or "4N")
            AddInlinePromptField(sketch, tg, splitX + 0.06, 0.98, 3.88, 0.52, "QTY: ", "QTY", fontName, 0.165, bold: true, styleArg);
            // 4: THICKNESS
            AddInlinePromptField(sketch, tg, 3.96, 0.98, 5.16, 0.52, "T: ", "THICKNESS", fontName, 0.165, bold: true, styleArg);
            // 5: MATERIAL
            AddInlinePromptField(sketch, tg, 5.24, 0.98, WidthCm - 0.05, 0.52, "", "MATERIAL", fontName, 0.150, bold: true, styleArg);
            // 6: SCALE
            AddInlinePromptField(sketch, tg, splitX + 0.06, 0.48, 4.11, 0.02, "Sc: ", "SCALE", fontName, 0.165, bold: true, styleArg);
            // 7: SHEET ("1 of 2")
            AddInlinePromptField(sketch, tg, 4.19, 0.48, 5.76, 0.02, "Sht: ", "SHEET", fontName, 0.155, bold: true, styleArg);
            // 8: REV_NO
            AddInlinePromptField(sketch, tg, 5.84, 0.48, WidthCm - 0.05, 0.02, "Rev: ", "REV_NO", fontName, 0.165, bold: true, styleArg);
        }
        finally
        {
            def.ExitEdit(SaveChanges: true);
        }

        return def;
    }

    public static void ApplyToSheet(
        Inventor.Application app,
        DrawingDocument drawingDoc,
        Sheet sheet,
        TitleBlockSheetValues values,
        BarlowStyleSet styles,
        string fontName)
    {
        try
        {
            TitleBlockDefinition def = GetOrCreateDefinition(
                app, drawingDoc, styles, fontName, values.ConfidentialityNotice, values.Tolerance);

            try
            {
                if (sheet.TitleBlock is not null)
                {
                    sheet.TitleBlock.Delete();
                }
            }
            catch { }

            string[] prompts = BuildPromptStrings(values);
            sheet.AddTitleBlock(def, TitleBlockLocationEnum.kBottomRightPosition, prompts);
        }
        catch (Exception ex)
        {
            AddinLogger.Warn($"Could not attach Yatri Barlow Title Block: {ex.Message}");
        }
    }

    /// <summary>
    /// Updates the SHEET prompt (e.g. "2 of 5") on every sheet of a multi-sheet drawing after all sheets are created.
    /// </summary>
    public static void RefreshSheetNumbers(DrawingDocument drawingDoc)
    {
        int total = drawingDoc.Sheets.Count;
        int current = 1;
        foreach (Sheet s in drawingDoc.Sheets)
        {
            try
            {
                if (s.TitleBlock is not null &&
                    string.Equals(s.TitleBlock.Definition.Name, DefinitionName, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (Inventor.TextBox tb in s.TitleBlock.Definition.Sketch.TextBoxes)
                    {
                        if (tb.FormattedText.Contains("<Prompt>SHEET</Prompt>", StringComparison.OrdinalIgnoreCase))
                        {
                            s.TitleBlock.SetPromptResultText(tb, $"{current} of {total}");
                            break;
                        }
                    }
                }
            }
            catch { }
            current++;
        }
    }

    /// <summary>
    /// Formats numeric quantity using Yatri Design Studio's "N" convention (e.g., 4 -> "4N").
    /// </summary>
    public static string FormatQuantityN(int qty) =>
        $"{Math.Max(1, qty).ToString(CultureInfo.InvariantCulture)}N";

    public static string[] BuildPromptStrings(TitleBlockSheetValues v) => new[]
    {
        TruncateClean(v.PartName, 28),
        TruncateClean(v.MadeBy, 16),
        TruncateClean(v.DateText, 12),
        TruncateClean(v.QuantityText, 6),
        TruncateClean(v.ThicknessText, 8),
        TruncateClean(v.Material, 14),
        TruncateClean(v.ScaleText, 7),
        TruncateClean(v.SheetText, 9),
        TruncateClean(v.RevisionNumber, 5)
    };

    public static string TruncateClean(string? text, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(text)) return "-";
        string s = text.Trim();
        return s.Length <= maxLen ? s : s.Substring(0, Math.Max(1, maxLen - 1)) + "…";
    }

    private static void DrawLine(
        DrawingSketch sketch,
        TransientGeometry tg,
        double x1, double y1, double x2, double y2,
        double weightCm,
        Inventor.Color color)
    {
        SketchLine ln = sketch.SketchLines.AddByTwoPoints(tg.CreatePoint2d(x1, y1), tg.CreatePoint2d(x2, y2));
        try
        {
            ln.LineWeight = weightCm;
            ln.OverrideColor = color;
        }
        catch { }
    }

    private static void AddWrappedText(
        DrawingSketch sketch, TransientGeometry tg,
        double x1, double yTop, double x2, double yBot,
        string text, string fontName, double sizeCm, bool bold, bool centered, object styleArg)
    {
        string fmt = BarlowFontEnforcer.BuildBarlowFormattedText(text, fontName, fontSizeCm: sizeCm, bold: bold);
        Inventor.TextBox tb = sketch.TextBoxes.AddByRectangle(tg.CreatePoint2d(x1, yTop), tg.CreatePoint2d(x2, yBot), fmt, styleArg);
        try
        {
            tb.VerticalJustification = VerticalTextAlignmentEnum.kAlignTextMiddle;
            tb.HorizontalJustification = centered ? HorizontalTextAlignmentEnum.kAlignTextCenter : HorizontalTextAlignmentEnum.kAlignTextLeft;
        }
        catch { }
    }

    private static void AddInlinePromptField(
        DrawingSketch sketch, TransientGeometry tg,
        double x1, double yTop, double x2, double yBot,
        string inlinePrefix, string promptName, string fontName, double sizeCm, bool bold, object styleArg)
    {
        string attrs = $"Font='{fontName}' FontSize='{sizeCm.ToString("0.###", CultureInfo.InvariantCulture)}'";
        if (bold) attrs += " Bold='True'";
        string prefixXml = string.IsNullOrEmpty(inlinePrefix)
            ? ""
            : $"<StyleOverride Font='{fontName}' FontSize='{(sizeCm * 0.86).ToString("0.###", CultureInfo.InvariantCulture)}'>{inlinePrefix}</StyleOverride>";
        string fmt = $"{prefixXml}<StyleOverride {attrs}><Prompt>{promptName}</Prompt></StyleOverride>";
        Inventor.TextBox tb = sketch.TextBoxes.AddByRectangle(tg.CreatePoint2d(x1, yTop), tg.CreatePoint2d(x2, yBot), fmt, styleArg);
        try { tb.VerticalJustification = VerticalTextAlignmentEnum.kAlignTextMiddle; } catch { }
    }
}
