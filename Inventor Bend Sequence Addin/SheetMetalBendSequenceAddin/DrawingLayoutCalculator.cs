namespace SheetMetalBendSequenceAddin;

public readonly record struct SheetRectCm(double Left, double Bottom, double Width, double Height)
{
    public double Right => Left + Width;
    public double Top => Bottom + Height;
    public double CenterX => Left + Width * 0.5;
    public double CenterY => Bottom + Height * 0.5;
}

public sealed class DrawingLayoutPlan
{
    public PreferredSheetSize ResolvedSheetSize { get; init; }
    public double SheetWidthCm { get; init; }
    public double SheetHeightCm { get; init; }

    public double OrthoScale { get; init; }
    public double IsoScale { get; init; }
    public double DatumScale { get; init; }
    public double FlatScale { get; init; }

    public Point2D FrontViewCenterCm { get; init; }
    public Point2D TopViewCenterCm { get; init; }
    public Point2D RightViewCenterCm { get; init; }
    public Point2D IsoViewCenterCm { get; init; }
    public Point2D DatumViewCenterCm { get; init; }
    public Point2D FlatViewCenterCm { get; init; }

    public Point2D BendTableTopLeftCm { get; init; }
    public double BendTableMaxWidthCm { get; init; }

    public Point2D ManufacturingNotesTopLeftCm { get; init; }
    public double ManufacturingNotesWidthCm { get; init; }

    public bool IsFlatIsoRightColumnLayout { get; init; }
    public SheetRectCm OrthoZoneCm { get; init; }
    public SheetRectCm IsoZoneCm { get; init; }
    public SheetRectCm DatumZoneCm { get; init; }
    public SheetRectCm FlatZoneCm { get; init; }
    public SheetRectCm RightInfoZoneCm { get; init; }
}

/// <summary>
/// Pure-C# non-overlapping engineering drawing sheet layout &amp; standard scale calculator (in Inventor sheet cm).
/// </summary>
public static class DrawingLayoutCalculator
{
    // Standard ISO/ANSI engineering scales: ALWAYS try 1:1 first, then reduce cleanly until everything fits!
    private static readonly double[] StandardScales =
    {
        1.0, 1.0 / 1.5, 0.5, 0.4, 1.0 / 3.0, 0.25, 0.2, 0.125, 0.1, 1.0 / 15.0, 0.05, 0.04, 0.02, 0.01
    };

    public static (double WidthCm, double HeightCm) GetLandscapeSheetDimensionsCm(PreferredSheetSize size) => size switch
    {
        PreferredSheetSize.A4 => (29.7, 21.0),
        PreferredSheetSize.A3 => (42.0, 29.7),
        PreferredSheetSize.A2 => (59.4, 42.0),
        PreferredSheetSize.A1 => (84.1, 59.4),
        _ => (42.0, 29.7)
    };

    public static PreferredSheetSize ResolveSheetSize(PreferredSheetSize preferred, PartBendAnalysis part, int bendCount)
    {
        if (preferred != PreferredSheetSize.Auto) return preferred;

        double maxFlatMm = Math.Max(part.FlatWidthMm, part.FlatHeightMm);
        double maxFoldedMm = Math.Max(part.FoldedLengthMm, Math.Max(part.FoldedWidthMm, part.FoldedHeightMm));
        double largestMm = Math.Max(maxFlatMm, maxFoldedMm);

        if (largestMm <= 160.0 && bendCount <= 4) return PreferredSheetSize.A4;
        if (largestMm <= 850.0 && bendCount <= 12) return PreferredSheetSize.A3;
        if (largestMm <= 1800.0) return PreferredSheetSize.A2;
        return PreferredSheetSize.A1;
    }

    public static double PickStandardScale(double modelWidthCm, double modelHeightCm, double availWidthCm, double availHeightCm)
    {
        double mw = Math.Max(0.5, modelWidthCm);
        double mh = Math.Max(0.5, modelHeightCm);
        double aw = Math.Max(1.0, availWidthCm);
        double ah = Math.Max(1.0, availHeightCm);

        // Try 1:1 first; if it fits within available zone, use 1:1 immediately!
        if (mw <= aw && mh <= ah)
        {
            return 1.0;
        }

        double rawScale = Math.Min(aw / mw, ah / mh);
        foreach (double s in StandardScales)
        {
            if (s <= rawScale * 1.005)
            {
                return s;
            }
        }
        return Math.Max(0.005, rawScale);
    }

    public static string FormatScaleLabel(double scale)
    {
        if (scale >= 0.995 && scale <= 1.005)
        {
            return "1:1";
        }
        if (scale > 1.005)
        {
            double ratio = Math.Round(scale, 1);
            return $"{ratio:0.#}:1";
        }
        double inv = Math.Round(1.0 / Math.Max(1e-6, scale), 1);
        return $"1:{inv:0.#}";
    }

    /// <summary>
    /// Computes clean, non-overlapping view centers, engineering scales, and table/note anchors
    /// given actual sheet dimensions and optional title block reservation height/width (in cm).
    /// </summary>
    public static DrawingLayoutPlan CalculateLayout(
        PartBendAnalysis part,
        int bendCount,
        BendSequenceSettings settings,
        double actualSheetWidthCm = 0,
        double actualSheetHeightCm = 0,
        double titleBlockHeightCm = 4.5,
        double titleBlockWidthCm = 18.5)
    {
        PreferredSheetSize resolvedSize = ResolveSheetSize(settings.SheetSize, part, bendCount);
        (double defW, double defH) = GetLandscapeSheetDimensionsCm(resolvedSize);
        double sheetW = actualSheetWidthCm > 5.0 ? actualSheetWidthCm : defW;
        double sheetH = actualSheetHeightCm > 5.0 ? actualSheetHeightCm : defH;

        // Safe inner drawable frame inside border
        double marginLeft = sheetW >= 40.0 ? 2.2 : 1.6;
        double marginRight = 1.4;
        double marginTop = 1.6;
        double marginBottom = 1.6;

        double workLeft = marginLeft;
        double workBottom = marginBottom;
        double workWidth = sheetW - marginLeft - marginRight;
        double workHeight = sheetH - marginTop - marginBottom;

        // Right-hand info column reserved for Bend Sequence Table + Manufacturing Notes + Title Block
        // Ensure min <= max on every sheet size (including A4 = 29.7 cm where workWidth * 0.45 ≈ 12.0 cm)
        double maxRightW = Math.Max(8.0, Math.Min(21.0, workWidth * 0.45));
        double minRightW = Math.Min(14.5, maxRightW);
        double rightColW = Math.Clamp(Math.Max(titleBlockWidthCm, workWidth * 0.35), minRightW, maxRightW);
        double mainAreaW = Math.Max(6.0, workWidth - rightColW - 1.4);

        // Split main area according to active views:
        // Special ultra-clean shop layout when Ortho & Datum views are OFF and Flat + Iso are ON
        // (i.e. "Flat Pattern + Dimensions + Bend Sequence Table + Isometric View" mode):
        //   - Left Main Zone (FULL HEIGHT!): Dedicated 100% to the Flat Pattern + Dimensions + Bend IDs
        //   - Right Column: Bend Sequence Table (top) -> Shaded Isometric View (middle) -> Compact Notes & Yatri Title Block (bottom)
        bool hasOrtho = settings.IncludeOrthographicViews && !settings.IsFlatIsoBendTableOnlyMode;
        bool hasIso = settings.IncludeIsometricView;
        bool hasDatum = settings.IncludeDatumReferenceView && settings.IncludeDatums;
        bool hasSideTop = hasIso || hasDatum;
        bool hasFlat = settings.IncludeFlatPatternView;
        bool flatIsoOnlyLayout = !hasOrtho && !hasDatum && hasFlat && hasIso;

        double rightColLeft = workLeft + mainAreaW + 1.4;
        double infoBottom = workBottom + Math.Max(titleBlockHeightCm + 0.5, 2.5);
        double infoHeight = Math.Max(6.0, (workBottom + workHeight) - infoBottom);
        var rightInfoZone = new SheetRectCm(rightColLeft, infoBottom, rightColW, infoHeight);

        SheetRectCm orthoZone;
        SheetRectCm isoZone;
        SheetRectCm datumZone;
        SheetRectCm flatZone;

        if (flatIsoOnlyLayout)
        {
            orthoZone = new SheetRectCm(workLeft, workBottom, 0, 0);
            datumZone = new SheetRectCm(workLeft, workBottom, 0, 0);
            flatZone = new SheetRectCm(workLeft, workBottom, mainAreaW, workHeight);

            // Place Isometric View cleanly inside the middle of the right column (between Bend Table and Notes/Title Block)
            double estTableH = bendCount > 0 ? Math.Min(infoHeight * 0.42, 1.5 + Math.Max(1, bendCount) * 0.58) : 0.0;
            double notesReserveH = settings.IncludeManufacturingNotes ? 3.2 : 0.4;
            double isoBottom = rightInfoZone.Bottom + notesReserveH;
            double isoTop = Math.Max(isoBottom + 2.5, rightInfoZone.Top - estTableH - (bendCount > 0 ? 0.6 : 0.0));
            isoZone = new SheetRectCm(rightInfoZone.Left, isoBottom, rightInfoZone.Width, Math.Max(2.5, isoTop - isoBottom));
        }
        else
        {
            double topRowH = (hasOrtho || hasSideTop)
                ? (hasFlat ? workHeight * 0.48 : workHeight)
                : 0.0;
            double bottomRowH = hasFlat
                ? (hasOrtho || hasSideTop ? workHeight - topRowH - 1.2 : workHeight)
                : 0.0;

            double topRowBottom = workBottom + (hasFlat ? bottomRowH + 1.2 : 0.0);

            double orthoW = hasSideTop ? mainAreaW * 0.62 : mainAreaW;
            double sideW = hasSideTop ? (hasOrtho ? mainAreaW - orthoW - 0.9 : mainAreaW) : 0.0;
            double sideLeft = workLeft + (hasOrtho ? orthoW + 0.9 : 0.0);

            orthoZone = new SheetRectCm(workLeft, topRowBottom, orthoW, topRowH);

            if (hasIso && hasDatum)
            {
                double subGap = 0.7;
                double subH = Math.Max(2.0, (topRowH - subGap) * 0.5);
                datumZone = new SheetRectCm(sideLeft, topRowBottom, sideW, subH);
                isoZone = new SheetRectCm(sideLeft, topRowBottom + subH + subGap, sideW, subH);
            }
            else if (hasIso)
            {
                isoZone = new SheetRectCm(sideLeft, topRowBottom, sideW, topRowH);
                datumZone = new SheetRectCm(sideLeft, topRowBottom, 0, 0);
            }
            else
            {
                isoZone = new SheetRectCm(sideLeft, topRowBottom, 0, 0);
                datumZone = new SheetRectCm(sideLeft, topRowBottom, sideW, topRowH);
            }

            flatZone = new SheetRectCm(workLeft, workBottom, mainAreaW, bottomRowH);
        }

        // Convert model dimensions from mm -> cm
        double fLenCm = Math.Max(1.0, part.FoldedLengthMm / 10.0);
        double fWidCm = Math.Max(1.0, part.FoldedWidthMm / 10.0);
        double fHgtCm = Math.Max(1.0, part.FoldedHeightMm / 10.0);
        double flatWCm = Math.Max(1.0, part.FlatWidthMm / 10.0);
        double flatHCm = Math.Max(1.0, part.FlatHeightMm / 10.0);

        // Orthographic view triplet fits: Width = Front(L) + gap + Right(W); Height = Front(H) + gap + Top(W)
        // Reserve ~35% inside orthoZone for dimensions, view labels, and gaps
        double orthoScale = PickStandardScale(
            fLenCm + fWidCm,
            fHgtCm + fWidCm,
            Math.Max(4.0, orthoZone.Width * 0.66),
            Math.Max(4.0, orthoZone.Height * 0.64));

        // Isometric view fits diagonal bounding sphere
        double isoSpanCm = Math.Sqrt(fLenCm * fLenCm + fWidCm * fWidCm + fHgtCm * fHgtCm);
        double isoScale = PickStandardScale(
            isoSpanCm * 0.9,
            isoSpanCm * 0.9,
            Math.Max(3.0, isoZone.Width * 0.78),
            Math.Max(2.0, isoZone.Height * 0.70));

        // Dedicated Datum-Only Reference View (uncluttered folded view showing ONLY Datums [A][B][C])
        double datumScale = PickStandardScale(
            fLenCm,
            fHgtCm,
            Math.Max(3.0, datumZone.Width * 0.62),
            Math.Max(2.0, datumZone.Height * 0.56));

        // Flat pattern fits inside flatZone leaving space on all sides for overall dims + bend callout leaders
        double flatScale = PickStandardScale(
            flatWCm,
            flatHCm,
            Math.Max(5.0, flatZone.Width * 0.74),
            Math.Max(5.0, flatZone.Height * 0.70));

        // Compute orthographic view centers inside orthoZone (Third-Angle default: Front bottom-left, Top above Front, Right beside Front)
        double scaledFrontW = fLenCm * orthoScale;
        double scaledFrontH = fHgtCm * orthoScale;
        double scaledSideW = fWidCm * orthoScale;
        double gap = Math.Clamp(orthoZone.Width * 0.14, 2.0, 3.6);

        bool firstAngle = settings.ProjectionMode == ProjectionStandardMode.FirstAngle;
        double frontCx = orthoZone.Left + Math.Max(scaledFrontW * 0.5 + 1.8, orthoZone.Width * 0.34);
        double frontCy = firstAngle
            ? orthoZone.Top - Math.Max(scaledFrontH * 0.5 + 1.8, orthoZone.Height * 0.34)
            : orthoZone.Bottom + Math.Max(scaledFrontH * 0.5 + 1.8, orthoZone.Height * 0.32);

        double topCy = firstAngle
            ? Math.Max(orthoZone.Bottom + 1.8, frontCy - (scaledFrontH * 0.5 + scaledSideW * 0.5 + gap))
            : Math.Min(orthoZone.Top - 1.8, frontCy + (scaledFrontH * 0.5 + scaledSideW * 0.5 + gap));

        double rightCx = Math.Min(orthoZone.Right - 1.8, frontCx + (scaledFrontW * 0.5 + scaledSideW * 0.5 + gap));

        // Bend sequence table starts at top-left of rightInfoZone
        var bendTableTopLeft = new Point2D(rightInfoZone.Left, rightInfoZone.Top);

        // Estimate Bend Table height: Title + Header + N rows (~0.62 cm per row)
        double estTableHeight = bendCount > 0 ? Math.Min(rightInfoZone.Height * 0.62, 1.5 + Math.Max(1, bendCount) * 0.65) : 0.0;
        double notesTopY = Math.Max(
            rightInfoZone.Bottom + 3.2,
            rightInfoZone.Top - estTableHeight - (bendCount > 0 ? 1.0 : 0.0));

        return new DrawingLayoutPlan
        {
            ResolvedSheetSize = resolvedSize,
            SheetWidthCm = sheetW,
            SheetHeightCm = sheetH,
            OrthoScale = orthoScale,
            IsoScale = isoScale,
            DatumScale = datumScale,
            FlatScale = flatScale,
            FrontViewCenterCm = new Point2D(frontCx, frontCy),
            TopViewCenterCm = new Point2D(frontCx, topCy),
            RightViewCenterCm = new Point2D(rightCx, frontCy),
            IsoViewCenterCm = new Point2D(isoZone.CenterX, isoZone.CenterY),
            DatumViewCenterCm = new Point2D(datumZone.CenterX, datumZone.CenterY),
            FlatViewCenterCm = new Point2D(flatZone.CenterX, flatZone.CenterY + 0.35),
            BendTableTopLeftCm = bendTableTopLeft,
            BendTableMaxWidthCm = rightInfoZone.Width,
            ManufacturingNotesTopLeftCm = new Point2D(rightInfoZone.Left, notesTopY),
            ManufacturingNotesWidthCm = rightInfoZone.Width,
            OrthoZoneCm = orthoZone,
            IsoZoneCm = isoZone,
            DatumZoneCm = datumZone,
            FlatZoneCm = flatZone,
            RightInfoZoneCm = rightInfoZone,
            IsFlatIsoRightColumnLayout = flatIsoOnlyLayout
        };
    }
}
