namespace SheetMetalBendSequenceAddin;

public readonly record struct Point2D(double X, double Y)
{
    public double DistanceTo(Point2D other)
    {
        double dx = X - other.X;
        double dy = Y - other.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    public static Point2D Midpoint(Point2D a, Point2D b) => new((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
}

public readonly record struct Point3D(double X, double Y, double Z)
{
    public static Point3D operator +(Point3D a, Point3D b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Point3D operator -(Point3D a, Point3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Point3D operator *(Point3D v, double s) => new(v.X * s, v.Y * s, v.Z * s);

    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

    public Point3D Normalized()
    {
        double len = Length;
        return len > 1e-12 ? new Point3D(X / len, Y / len, Z / len) : new Point3D(0, 0, 1);
    }

    public static double Dot(Point3D a, Point3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    public static Point3D Cross(Point3D a, Point3D b) => new(
        a.Y * b.Z - a.Z * b.Y,
        a.Z * b.X - a.X * b.Z,
        a.X * b.Y - a.Y * b.X);
}

public readonly record struct Segment2D(Point2D Start, Point2D End)
{
    public double Length => Start.DistanceTo(End);
    public Point2D Midpoint => Point2D.Midpoint(Start, End);
}

public readonly record struct Circle2D(Point2D Center, double Radius);

public enum BendDirection
{
    Up = 0,
    Down = 1
}

public enum BendWarningSeverity
{
    Info = 0,
    Caution = 1,
    Critical = 2
}

public sealed class BendWarning
{
    public BendWarningSeverity Severity { get; init; }
    public string Code { get; init; } = "";
    public string Message { get; init; } = "";
    public string? BendId { get; init; }
}

/// <summary>
/// Represents a rigid planar sheet-metal face/plate in the flat pattern plate-bend graph.
/// </summary>
public sealed class PlateNode
{
    public int Id { get; init; }
    public double AreaMm2 { get; init; }
    public Point2D Centroid { get; init; }
    public bool IsInventorBaseFace { get; init; }
    public List<Point2D> OutlinePolygon { get; init; } = new();
    public double MinX { get; init; }
    public double MaxX { get; init; }
    public double MinY { get; init; }
    public double MaxY { get; init; }
    public double ExtentSpanMm => Math.Max(MaxX - MinX, MaxY - MinY);
}

/// <summary>
/// Extracted geometric and manufacturing attributes of a single bend line from the FlatPattern.
/// </summary>
public sealed class BendFeatureData
{
    public string InternalName { get; init; } = "";
    public string BendId { get; set; } = "";
    public int Index { get; init; }

    /// <summary>Bend angle in degrees (positive deflection angle, e.g. 90 deg, 45 deg, 180 deg hem).</summary>
    public double AngleDeg { get; init; }

    /// <summary>Inner bend radius in millimeters.</summary>
    public double InnerRadiusMm { get; init; }

    /// <summary>Bend direction relative to the A-Side / Top Face of the flat pattern.</summary>
    public BendDirection Direction { get; init; }

    /// <summary>K-Factor associated with this bend.</summary>
    public double KFactor { get; init; } = 0.44;

    /// <summary>Bend centerline start point in flat pattern coordinates (mm).</summary>
    public Point2D StartMm { get; init; }

    /// <summary>Bend centerline end point in flat pattern coordinates (mm).</summary>
    public Point2D EndMm { get; init; }

    /// <summary>Bend line length in millimeters.</summary>
    public double LengthMm => StartMm.DistanceTo(EndMm);

    /// <summary>Bend line midpoint in flat pattern coordinates (mm).</summary>
    public Point2D MidpointMm => Point2D.Midpoint(StartMm, EndMm);

    /// <summary>Normalized 2D direction vector of the bend line (canonicalized so Dx > 0 or (Dx==0 && Dy > 0)).</summary>
    public Point2D UnitDirection
    {
        get
        {
            double dx = EndMm.X - StartMm.X;
            double dy = EndMm.Y - StartMm.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-9) return new Point2D(1, 0);
            dx /= len;
            dy /= len;
            if (dx < -1e-6 || (Math.Abs(dx) <= 1e-6 && dy < 0))
            {
                dx = -dx;
                dy = -dy;
            }
            return new Point2D(dx, dy);
        }
    }

    /// <summary>IDs of the two rigid plates joined by this bend (-1 if topology could not link).</summary>
    public int PlateAId { get; set; } = -1;
    public int PlateBId { get; set; } = -1;

    /// <summary>Existing bend order read from Inventor's FlatBendResult (0 if unset).</summary>
    public int ExistingInventorOrder { get; init; }

    /// <summary>Whether this bend is a hem (>= 165 deg).</summary>
    public bool IsHem => AngleDeg >= 165.0;

    /// <summary>Whether this bend is an acute bend (> 95 deg deflection).</summary>
    public bool IsAcute => AngleDeg > 95.0 && !IsHem;

    public BendFeatureData Clone() => new()
    {
        InternalName = InternalName,
        BendId = BendId,
        Index = Index,
        AngleDeg = AngleDeg,
        InnerRadiusMm = InnerRadiusMm,
        Direction = Direction,
        KFactor = KFactor,
        StartMm = StartMm,
        EndMm = EndMm,
        PlateAId = PlateAId,
        PlateBId = PlateBId,
        ExistingInventorOrder = ExistingInventorOrder
    };
}

/// <summary>
/// Complete sheet metal part analysis snapshot extracted from Inventor (or constructed in unit tests).
/// </summary>
public sealed class PartBendAnalysis
{
    public string PartName { get; init; } = "";
    public string FullFilePath { get; init; } = "";
    public string PartNumber { get; init; } = "";
    public string Description { get; init; } = "";
    public string MaterialName { get; init; } = "Mild Steel";
    public string SheetMetalRuleName { get; init; } = "";
    public double ThicknessMm { get; init; }
    public double KFactor { get; init; } = 0.44;
    public double MassKg { get; init; }

    // Flat pattern bounding box in mm
    public double FlatMinXMm { get; init; }
    public double FlatMinYMm { get; init; }
    public double FlatMaxXMm { get; init; }
    public double FlatMaxYMm { get; init; }
    public double FlatWidthMm => Math.Max(0.0, FlatMaxXMm - FlatMinXMm);
    public double FlatHeightMm => Math.Max(0.0, FlatMaxYMm - FlatMinYMm);

    // Folded 3D bounding box extents in mm
    public double FoldedLengthMm { get; init; }
    public double FoldedWidthMm { get; init; }
    public double FoldedHeightMm { get; init; }

    public List<Segment2D> FlatOuterEdges { get; init; } = new();
    public List<Circle2D> FlatHoles { get; init; } = new();
    public List<PlateNode> Plates { get; init; } = new();
    public List<BendFeatureData> Bends { get; init; } = new();
}

/// <summary>
/// A single bend entry in the predicted (or user-adjusted) bend sequence plan.
/// </summary>
public sealed class PredictedBendStep
{
    /// <summary>1-based press-brake operation number. Collinear bends share the same StepNumber.</summary>
    public int StepNumber { get; set; }

    /// <summary>Human-readable Bend ID (e.g. "B1", "B2").</summary>
    public string BendId { get; set; } = "";

    public BendFeatureData Bend { get; init; } = null!;

    /// <summary>Topological depth from stationary base plate (1 = attached to base, 2 = child flange, etc.).</summary>
    public int TreeDepth { get; set; }

    /// <summary>Parent plate ID (closer to stationary base) and moving child plate ID.</summary>
    public int ParentPlateId { get; set; } = -1;
    public int MovingPlateId { get; set; } = -1;

    /// <summary>Estimated length of the moving flange perpendicular to the bend line (mm).</summary>
    public double FlangeLengthMm { get; set; }

    /// <summary>Recommended standard V-Die opening width (mm).</summary>
    public double RecommendedVDieMm { get; set; }

    /// <summary>Minimum safe flange length for the recommended V-die (mm).</summary>
    public double MinSafeFlangeMm { get; set; }

    /// <summary>Estimated press-brake air-bending force in metric tons.</summary>
    public double EstimatedTonnageMetricTons { get; set; }

    /// <summary>Whether this bend requires flipping the part relative to the previous step.</summary>
    public bool RequiresPartFlip { get; set; }

    /// <summary>Whether this bend is collinear with another bend performed in the same press stroke.</summary>
    public bool IsCollinearGroup { get; set; }

    /// <summary>Whether 3D kinematic simulation flagged tight punch/box clearance.</summary>
    public bool HasClearanceRisk { get; set; }

    /// <summary>Whether 3D punch/die envelope geometric check detected an overhanging plate collision.</summary>
    public bool HasGeometricPunchCollision { get; set; }

    /// <summary>Short flange warning (flange shorter than minimum V-die support).</summary>
    public bool HasShortFlangeWarning { get; set; }

    /// <summary>Concise shop-floor operator note for the drawing table and dialog.</summary>
    public string OperatorNote { get; set; } = "";

    /// <summary>Rationale explaining why the predictor placed this bend here.</summary>
    public string PredictionReason { get; set; } = "";

    public PredictedBendStep Clone() => new()
    {
        StepNumber = StepNumber,
        BendId = BendId,
        Bend = Bend.Clone(),
        TreeDepth = TreeDepth,
        ParentPlateId = ParentPlateId,
        MovingPlateId = MovingPlateId,
        FlangeLengthMm = FlangeLengthMm,
        RecommendedVDieMm = RecommendedVDieMm,
        MinSafeFlangeMm = MinSafeFlangeMm,
        EstimatedTonnageMetricTons = EstimatedTonnageMetricTons,
        RequiresPartFlip = RequiresPartFlip,
        IsCollinearGroup = IsCollinearGroup,
        HasClearanceRisk = HasClearanceRisk,
        HasGeometricPunchCollision = HasGeometricPunchCollision,
        HasShortFlangeWarning = HasShortFlangeWarning,
        OperatorNote = OperatorNote,
        PredictionReason = PredictionReason
    };
}

/// <summary>
/// Represents the 3D folded geometry of all plates at a specific bend simulation stage (0 = flat, k = after step k).
/// </summary>
public sealed class FoldStage3D
{
    public int StageIndex { get; init; }
    public string StageTitle { get; init; } = "";
    public List<int> ActiveStepIndices { get; init; } = new();
    public Dictionary<int, List<Point3D>> PlatePolygons3D { get; init; } = new();
    public Dictionary<int, (Point3D Start, Point3D End)> BendLines3D { get; init; } = new();
}

/// <summary>
/// Full bend sequence prediction result ready for UI inspection, Inventor writeback, and manufacturing drawings.
/// </summary>
public sealed class BendSequencePlan
{
    public PartBendAnalysis Part { get; init; } = new();
    public int BasePlateId { get; set; } = -1;
    public double MaterialUtsMpa { get; set; } = 420.0;
    public double RecommendedPrimaryVDieMm { get; set; }
    public List<PredictedBendStep> Steps { get; init; } = new();
    public List<BendWarning> Warnings { get; init; } = new();
    public List<FoldStage3D> SimulationStages { get; init; } = new();

    public int TotalOperationSteps => Steps.Count == 0 ? 0 : Steps.Max(s => s.StepNumber);
    public int EstimatedPartFlips => Steps.Count(s => s.RequiresPartFlip);
    public double MaxStepTonnageMetricTons
    {
        get
        {
            if (Steps.Count == 0) return 0.0;
            return Steps
                .GroupBy(s => s.StepNumber)
                .Max(g => g.Sum(x => x.EstimatedTonnageMetricTons));
        }
    }

    /// <summary>Recommended press-brake machine tonnage rating including a 25% shop-floor safety margin.</summary>
    public double RecommendedPressBrakeCapacityTons => Math.Ceiling(MaxStepTonnageMetricTons * 1.25 / 5.0) * 5.0;
}

public sealed class DrawingGenerationResult
{
    public bool Success { get; init; }
    public string DrawingPath { get; init; } = "";
    public string PdfPath { get; init; } = "";
    public string HtmlSetupSheetPath { get; init; } = "";
    public string SheetSizeLabel { get; init; } = "";
    public string AppliedFont { get; init; } = "Barlow";
    public int ViewsCreated { get; init; }
    public int BendNotesCreated { get; init; }
    public int DimensionsCreated { get; init; }
    public int CentermarksCreated { get; init; }
    public int HoleCalloutsCreated { get; init; }
    public int TextStylesConvertedToBarlow { get; init; }
    public bool BendTableCreated { get; init; }
    public bool Sheet2Created { get; init; }
    public bool BendOrderWrittenToPart { get; init; }
    public List<string> Warnings { get; init; } = new();
}
