using System.Globalization;
using System.Text;

namespace SheetMetalDxfAddin;

public sealed class DxfNotchOptions
{
    public bool EnableNotches { get; set; } = true;
    public NotchShape Shape { get; set; } = NotchShape.Triangle;
    public double NotchWidthMm { get; set; } = 2.0;
    public double NotchDepthMm { get; set; } = 1.5;
    public bool IncludeBendLines { get; set; } = false;
    /// <summary>
    /// Conversion factor from millimeters to DXF file units (e.g., 1.0 for mm, 1/25.4 for inches, 0.1 for cm).
    /// </summary>
    public double UnitsPerMm { get; set; } = 1.0;
    /// <summary>
    /// Optional sheet thickness in mm used for laser small-hole warnings (hole diameter &lt; thickness).
    /// </summary>
    public double PartThicknessMm { get; set; } = 0.0;
    /// <summary>
    /// When true, rotates the flat pattern 90 degrees CCW and rebases to (0,0) if Height &gt; Width.
    /// </summary>
    public bool OrientLongestSideHorizontal { get; set; } = false;
    /// <summary>
    /// When true, applies standard laser CAM ACI colors (group code 62):
    /// Outer=7 (White), Interior=4 (Cyan), BendUp=2 (Yellow), BendDown=6 (Magenta), FeatureEtch=5 (Blue).
    /// </summary>
    public bool ApplyLaserLayerColors { get; set; } = true;
    /// <summary>
    /// When true (and concentric hole circles are detected), keeps only the smallest through-hole for cutting
    /// and optionally moves the larger countersink ring to IV_FEATURE_ETCH.
    /// </summary>
    public bool CleanConcentricCountersinks { get; set; } = true;
    /// <summary>
    /// When true, removes duplicate / overlapping profile segments caused by beveled or non-normal edges.
    /// </summary>
    public bool RemoveDuplicateEdges { get; set; } = true;
    /// <summary>
    /// When true and upper/lower face mismatch is detected, puts opposite-side feature/bevel/countersink marks
    /// on a dedicated IV_FEATURE_ETCH layer instead of hiding them completely.
    /// </summary>
    public bool MarkMismatchedFeaturesAsEtch { get; set; } = true;
}

public sealed class DxfProcessResult
{
    public int BendLinesFound { get; set; }
    public int NotchesCut { get; set; }
    public int PolylinesEmitted { get; set; }
    public int GapsClosed { get; set; }
    public int SkippedEndpoints { get; set; }
    public double PartWidthMm { get; set; }
    public double PartHeightMm { get; set; }
    public int PierceCount { get; set; }
    public double TotalCutLengthMm { get; set; }
    public int OpenLoopsRemaining { get; set; }
    public int SmallHoleCount { get; set; }
    public bool WasRotatedHorizontal { get; set; }

    // Top/Bottom face mismatch diagnostics (only populated when upper & lower faces differ)
    public bool FaceMismatchDetected { get; set; }
    public int CountersinksCleaned { get; set; }
    public int DuplicateEdgesRemoved { get; set; }
    public int FeatureEtchEntitiesEmitted { get; set; }

    public string BuildWarningsSummary()
    {
        var list = new List<string>();
        if (FaceMismatchDetected)
        {
            var details = new List<string>();
            if (CountersinksCleaned > 0) details.Add($"{CountersinksCleaned} countersink(s) cleaned");
            if (DuplicateEdgesRemoved > 0) details.Add($"{DuplicateEdgesRemoved} dup edge(s) removed");
            if (FeatureEtchEntitiesEmitted > 0) details.Add($"{FeatureEtchEntitiesEmitted} etch mark(s)");
            string detailStr = details.Count > 0 ? $" ({string.Join(", ", details)})" : "";
            list.Add($"Top/Bottom faces differ{detailStr}");
        }
        if (OpenLoopsRemaining > 0) list.Add($"{OpenLoopsRemaining} open contour(s)");
        if (SmallHoleCount > 0) list.Add($"{SmallHoleCount} hole(s) < thickness");
        if (SkippedEndpoints > 0) list.Add($"{SkippedEndpoints} skipped bend endpoint(s)");
        return string.Join("; ", list);
    }
}

/// <summary>
/// Laser-ready DXF post-processor for Inventor flat patterns:
/// - Extracts bend lines (IV_BEND, IV_BEND_DOWN) and removes them unless kept
/// - Extracts profile geometry (IV_OUTER_PROFILE, IV_INTERIOR_PROFILES, and layer "0" remapped to IV_OUTER_PROFILE)
/// - Converts LINE, ARC, LWPOLYLINE, and heavy 2D POLYLINE+VERTEX+SEQEND into continuous closed LWPOLYLINE loops
/// - Closes small gaps using progressive tolerances up to 2.0 mm
/// - Cuts bend-line notches (Triangle, Circle, U-Slot, Rectangle) into both straight edges and curved arc reliefs
/// - Updates $HANDSEED in HEADER so all handles remain valid hex and strictly less than $HANDSEED
/// </summary>
public static class DxfVNotchProcessor
{
    private const string OuterProfileLayer = "IV_OUTER_PROFILE";
    private const string InteriorProfilesLayer = "IV_INTERIOR_PROFILES";
    private const string BendUpLayer = "IV_BEND";
    private const string BendDownLayer = "IV_BEND_DOWN";
    private const string FeatureProfilesLayer = "IV_FEATURE_PROFILES";
    private const string FeatureProfilesDownLayer = "IV_FEATURE_PROFILES_DOWN";
    private const string FeatureEtchLayer = "IV_FEATURE_ETCH";

    private static readonly double[] ProgressiveTolerancesMm = { 1e-4, 0.01, 0.10, 0.50, 1.00, 2.00 };
    private const double ExactToleranceMm = 1e-4;
    private const double SnapThresholdMm = 0.05;
    private const double BendEndpointMatchToleranceMm = 1.0;

    public static DxfProcessResult ProcessFile(string dxfPath, DxfNotchOptions options)
    {
        string content = File.ReadAllText(dxfPath);
        (string processedContent, DxfProcessResult result) = ProcessContent(content, options);
        File.WriteAllText(dxfPath, processedContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return result;
    }

    public static (string ProcessedDxf, DxfProcessResult Result) ProcessContent(string dxfContent, DxfNotchOptions options)
    {
        if (options.UnitsPerMm <= 0 || double.IsNaN(options.UnitsPerMm))
        {
            options.UnitsPerMm = 1.0;
        }

        string newline = dxfContent.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<DxfPair> allPairs = ParsePairs(dxfContent);
        var result = new DxfProcessResult();

        // Locate ENTITIES section boundaries and collect existing handles / $HANDSEED / ModelSpace owner (330).
        int entitiesContentStart = -1;
        int entitiesContentEnd = -1;
        int headerStart = -1;
        int headerEnd = -1;
        int handseedValueIndex = -1;

        ulong maxHandle = 0x100;
        ulong existingHandseed = 0;

        for (int i = 0; i < allPairs.Count; i++)
        {
            DxfPair p = allPairs[i];

            if (p.Code == 0 && p.ValueTrimmed.Equals("SECTION", StringComparison.OrdinalIgnoreCase) &&
                i + 1 < allPairs.Count && allPairs[i + 1].Code == 2)
            {
                string secName = allPairs[i + 1].ValueTrimmed.ToUpperInvariant();
                int endIdx = FindSectionEnd(allPairs, i + 2);
                if (secName == "HEADER")
                {
                    headerStart = i + 2;
                    headerEnd = endIdx;
                }
                else if (secName == "ENTITIES")
                {
                    entitiesContentStart = i + 2;
                    entitiesContentEnd = endIdx;
                }
            }

            if (p.Code == 9 && p.ValueTrimmed.Equals("$HANDSEED", StringComparison.OrdinalIgnoreCase) &&
                i + 1 < allPairs.Count && allPairs[i + 1].Code == 5)
            {
                handseedValueIndex = i + 1;
                if (TryParseHex(allPairs[i + 1].ValueTrimmed, out ulong hs))
                {
                    existingHandseed = hs;
                }
            }
            else if (p.Code == 5 || p.Code == 105)
            {
                if (TryParseHex(p.ValueTrimmed, out ulong h) && h > maxHandle)
                {
                    maxHandle = h;
                }
            }
        }

        if (entitiesContentStart < 0 || entitiesContentEnd < 0)
        {
            return (dxfContent, result);
        }

        ulong nextHandle = Math.Max(maxHandle + 1, Math.Max(existingHandseed, 0x200UL));

        // Parse ENTITIES into structured entity blocks (grouping heavy POLYLINE + VERTEX + SEQEND).
        List<DxfPair> entitySectionPairs = allPairs.GetRange(entitiesContentStart, entitiesContentEnd - entitiesContentStart);
        List<RawEntity> rawEntities = ParseEntities(entitySectionPairs);

        string? modelSpaceOwnerHandle = FindModelSpaceOwnerHandle(rawEntities);

        var bendRawSegments = new List<LineSegment>();
        var outerSegments = new List<ProfileSegment>();
        var interiorSegments = new List<ProfileSegment>();
        var keptEntities = new List<RawEntity>();
        var preservedCircles = new List<(Point2D Center, double Radius)>();

        // Staging lists for conditional top/bottom face mismatch detection & cleanup
        var candidateCircles = new List<(RawEntity Entity, Point2D Center, double Radius, bool IsFromFeatureLayer)>();
        var featureNonCircleEntities = new List<RawEntity>();

        foreach (RawEntity ent in rawEntities)
        {
            string layer = ent.Layer;
            bool isBend = IsBendLayer(layer);
            bool isProfile = IsProfileLayer(layer);
            bool isFeature = IsFeatureProfileLayer(layer);

            if (isBend)
            {
                ExtractBendSegments(ent, bendRawSegments);
                if (options.IncludeBendLines)
                {
                    keptEntities.Add(ent);
                }
                continue;
            }

            if (isFeature)
            {
                result.FaceMismatchDetected = true;
                if (ent.Type == "CIRCLE" && TryExtractCircle(ent, out Point2D fCenter, out double fRadius))
                {
                    candidateCircles.Add((ent, fCenter, fRadius, IsFromFeatureLayer: true));
                }
                else
                {
                    featureNonCircleEntities.Add(ent);
                }
                continue;
            }

            if (isProfile)
            {
                if (ent.Type == "CIRCLE")
                {
                    if (TryExtractCircle(ent, out Point2D center, out double radius))
                    {
                        candidateCircles.Add((ent, center, radius, IsFromFeatureLayer: false));
                    }
                    else
                    {
                        keptEntities.Add(ent);
                    }
                    continue;
                }

                if (ent.Type is "LINE" or "ARC" or "LWPOLYLINE" or "POLYLINE")
                {
                    List<ProfileSegment> targetList = layer.Equals(InteriorProfilesLayer, StringComparison.OrdinalIgnoreCase)
                        ? interiorSegments
                        : outerSegments; // Layer "0" and IV_OUTER_PROFILE both emit on IV_OUTER_PROFILE
                    ExtractProfileSegments(ent, targetList);
                    continue;
                }
            }

            // Keep any other entity untouched (e.g., tangent lines, text, etc.)
            keptEntities.Add(ent);
        }

        // 1. Conditional Concentric Countersink Cleanup (only activates when concentric double circles exist!).
        ProcessCandidateCircles(candidateCircles, keptEntities, preservedCircles, options, result);

        // 2. Conditional Opposite-Side Feature Profiles -> IV_FEATURE_ETCH (only when mismatch exists!).
        if (featureNonCircleEntities.Count > 0 && options.MarkMismatchedFeaturesAsEtch)
        {
            foreach (RawEntity featEnt in featureNonCircleEntities)
            {
                keptEntities.Add(CloneEntityWithLayer(featEnt, FeatureEtchLayer));
                result.FeatureEtchEntitiesEmitted++;
            }
        }

        // 3. Conditional Duplicate / Overlapping Edge Cleanup (only removes genuine duplicates from beveled/angled cuts).
        if (options.RemoveDuplicateEdges)
        {
            int dupOuter = RemoveDuplicateProfileSegments(outerSegments, options.UnitsPerMm);
            int dupInner = RemoveDuplicateProfileSegments(interiorSegments, options.UnitsPerMm);
            int totalDups = dupOuter + dupInner;
            if (totalDups > 0)
            {
                result.DuplicateEdgesRemoved = totalDups;
                result.FaceMismatchDetected = true;
            }
        }

        // Merge collinear touching bend segments so segmented bend lines don't create spurious interior notches.
        List<LineSegment> bendLines = MergeCollinearBendLines(bendRawSegments, options.UnitsPerMm);
        result.BendLinesFound = bendLines.Count;

        // Chain profile segments into continuous closed loops per layer.
        int gapsClosed = 0;
        var allLoops = new List<ProfileLoop>();

        if (outerSegments.Count > 0)
        {
            List<ProfileLoop> outerLoops = BuildClosedLoops(outerSegments, OuterProfileLayer, options.UnitsPerMm, ref gapsClosed);
            allLoops.AddRange(outerLoops);
        }

        if (interiorSegments.Count > 0)
        {
            List<ProfileLoop> interiorLoops = BuildClosedLoops(interiorSegments, InteriorProfilesLayer, options.UnitsPerMm, ref gapsClosed);
            allLoops.AddRange(interiorLoops);
        }

        result.GapsClosed = gapsClosed;

        // Cut bend notches into closed loops.
        if (options.EnableNotches && bendLines.Count > 0 && options.NotchWidthMm > 0 && options.NotchDepthMm > 0)
        {
            (int notchesCut, int skipped) = CutBendNotches(allLoops, bendLines, options);
            result.NotchesCut = notchesCut;
            result.SkippedEndpoints = skipped;
        }

        // Compute flat pattern bounding box (mm) over all profile loops + preserved circles.
        ComputeBoundingBoxBounds(allLoops, preservedCircles, out double minX, out double minY, out double maxX, out double maxY);

        // Optional: rotate 90° CCW + rebase to (0,0) when Height > Width so longest edge is horizontal.
        if (options.OrientLongestSideHorizontal &&
            !double.IsInfinity(minX) &&
            (maxY - minY) > (maxX - minX) + 1e-4 * options.UnitsPerMm)
        {
            RotateAllGeometry90CcwAndRebase(allLoops, preservedCircles, keptEntities, minX, minY, maxX, maxY);
            result.WasRotatedHorizontal = true;
            ComputeBoundingBoxBounds(allLoops, preservedCircles, out minX, out minY, out maxX, out maxY);
        }

        if (!double.IsInfinity(minX) && !double.IsInfinity(maxX))
        {
            result.PartWidthMm = (maxX - minX) / options.UnitsPerMm;
            result.PartHeightMm = (maxY - minY) / options.UnitsPerMm;
        }

        // Compute laser cutting metrics & fabrication quality warnings.
        ComputeLaserMetrics(allLoops, preservedCircles, options, result);

        // Build new ENTITIES section pairs.
        var newEntitiesPairs = new List<DxfPair>();

        foreach (RawEntity kept in keptEntities)
        {
            if (options.ApplyLaserLayerColors && TryGetLaserAciColor(kept.Layer, out int aci))
            {
                AppendEntityWithAciColor(newEntitiesPairs, kept.AllPairs, aci);
            }
            else
            {
                newEntitiesPairs.AddRange(kept.AllPairs);
            }
        }

        foreach (ProfileLoop loop in allLoops)
        {
            if (loop.Segments.Count == 0) continue;
            ulong handle = nextHandle++;
            int? aciColor = options.ApplyLaserLayerColors && TryGetLaserAciColor(loop.Layer, out int aci) ? aci : null;
            AppendLwPolylinePairs(newEntitiesPairs, loop, handle, modelSpaceOwnerHandle, aciColor);
            result.PolylinesEmitted++;
        }

        // Reconstruct full DXF pairs list and update $HANDSEED.
        var outputPairs = new List<DxfPair>(allPairs.Count - entitySectionPairs.Count + newEntitiesPairs.Count + 4);

        string newHandseedHex = nextHandle.ToString("X", CultureInfo.InvariantCulture);
        bool handseedUpdated = false;

        for (int i = 0; i < allPairs.Count; i++)
        {
            if (i == entitiesContentStart)
            {
                outputPairs.AddRange(newEntitiesPairs);
                i = entitiesContentEnd - 1;
                continue;
            }

            if (i == handseedValueIndex)
            {
                outputPairs.Add(new DxfPair(5, newHandseedHex));
                handseedUpdated = true;
                continue;
            }

            if (!handseedUpdated && headerEnd >= 0 && i == headerEnd)
            {
                outputPairs.Add(new DxfPair(9, "$HANDSEED"));
                outputPairs.Add(new DxfPair(5, newHandseedHex));
                handseedUpdated = true;
            }

            outputPairs.Add(allPairs[i]);
        }

        string serialized = SerializePairs(outputPairs, newline);
        return (serialized, result);
    }

    #region DXF Parsing & Serialization

    private readonly struct DxfPair
    {
        public int Code { get; }
        public string Value { get; }
        public string ValueTrimmed => Value.Trim();

        public DxfPair(int code, string value)
        {
            Code = code;
            Value = value;
        }
    }

    private sealed class RawEntity
    {
        public string Type { get; init; } = "";
        public string Layer { get; init; } = "0";
        public List<DxfPair> HeaderPairs { get; init; } = new();
        public List<List<DxfPair>> Vertices { get; init; } = new();
        public List<DxfPair> AllPairs { get; init; } = new();
    }

    private static List<DxfPair> ParsePairs(string content)
    {
        string[] lines = content.Replace("\r\n", "\n").Split('\n');
        int count = lines.Length;
        // Strip trailing empty line from final newline.
        while (count > 0 && string.IsNullOrEmpty(lines[count - 1]))
        {
            count--;
        }

        var pairs = new List<DxfPair>(count / 2 + 1);
        for (int i = 0; i + 1 < count; i += 2)
        {
            if (int.TryParse(lines[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
            {
                pairs.Add(new DxfPair(code, lines[i + 1]));
            }
        }
        return pairs;
    }

    private static string SerializePairs(List<DxfPair> pairs, string newline)
    {
        var sb = new StringBuilder(pairs.Count * 16);
        foreach (DxfPair p in pairs)
        {
            sb.Append(p.Code.ToString(CultureInfo.InvariantCulture).PadLeft(3));
            sb.Append(newline);
            sb.Append(p.Value);
            sb.Append(newline);
        }
        return sb.ToString();
    }

    private static int FindSectionEnd(List<DxfPair> pairs, int startIndex)
    {
        for (int i = startIndex; i < pairs.Count; i++)
        {
            if (pairs[i].Code == 0 && pairs[i].ValueTrimmed.Equals("ENDSEC", StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return pairs.Count;
    }

    private static List<RawEntity> ParseEntities(List<DxfPair> sectionPairs)
    {
        var entities = new List<RawEntity>();
        int i = 0;
        while (i < sectionPairs.Count)
        {
            if (sectionPairs[i].Code != 0)
            {
                i++;
                continue;
            }

            string type = sectionPairs[i].ValueTrimmed.ToUpperInvariant();
            int nextEntity = FindNextEntityStart(sectionPairs, i + 1);
            List<DxfPair> headerPairs = sectionPairs.GetRange(i, nextEntity - i);
            string layer = GetStringValue(headerPairs, 8) ?? "0";

            if (type == "POLYLINE")
            {
                var vertices = new List<List<DxfPair>>();
                var allPairs = new List<DxfPair>(headerPairs);
                int j = nextEntity;

                while (j < sectionPairs.Count)
                {
                    if (sectionPairs[j].Code != 0)
                    {
                        j++;
                        continue;
                    }

                    string subType = sectionPairs[j].ValueTrimmed.ToUpperInvariant();
                    int subEnd = FindNextEntityStart(sectionPairs, j + 1);
                    List<DxfPair> subPairs = sectionPairs.GetRange(j, subEnd - j);

                    if (subType == "VERTEX")
                    {
                        vertices.Add(subPairs);
                        allPairs.AddRange(subPairs);
                        j = subEnd;
                    }
                    else if (subType == "SEQEND")
                    {
                        allPairs.AddRange(subPairs);
                        j = subEnd;
                        break;
                    }
                    else
                    {
                        break;
                    }
                }

                entities.Add(new RawEntity
                {
                    Type = "POLYLINE",
                    Layer = layer,
                    HeaderPairs = headerPairs,
                    Vertices = vertices,
                    AllPairs = allPairs
                });

                i = j;
            }
            else
            {
                entities.Add(new RawEntity
                {
                    Type = type,
                    Layer = layer,
                    HeaderPairs = headerPairs,
                    AllPairs = headerPairs
                });
                i = nextEntity;
            }
        }

        return entities;
    }

    private static int FindNextEntityStart(List<DxfPair> pairs, int startIndex)
    {
        for (int i = startIndex; i < pairs.Count; i++)
        {
            if (pairs[i].Code == 0)
            {
                return i;
            }
        }
        return pairs.Count;
    }

    private static string? FindModelSpaceOwnerHandle(List<RawEntity> entities)
    {
        foreach (RawEntity ent in entities)
        {
            string? owner = GetStringValue(ent.HeaderPairs, 330);
            if (!string.IsNullOrWhiteSpace(owner))
            {
                return owner;
            }
        }
        return null;
    }

    private static string? GetStringValue(List<DxfPair> pairs, int code)
    {
        foreach (DxfPair p in pairs)
        {
            if (p.Code == code) return p.ValueTrimmed;
        }
        return null;
    }

    private static double GetDoubleValue(List<DxfPair> pairs, int code, double defaultValue = 0.0)
    {
        foreach (DxfPair p in pairs)
        {
            if (p.Code == code && double.TryParse(p.ValueTrimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            {
                return v;
            }
        }
        return defaultValue;
    }

    private static int GetIntValue(List<DxfPair> pairs, int code, int defaultValue = 0)
    {
        foreach (DxfPair p in pairs)
        {
            if (p.Code == code && int.TryParse(p.ValueTrimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
            {
                return v;
            }
        }
        return defaultValue;
    }

    private static bool TryParseHex(string s, out ulong value) =>
        ulong.TryParse(s.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);

    private static bool IsBendLayer(string layer) =>
        layer.Equals(BendUpLayer, StringComparison.OrdinalIgnoreCase) ||
        layer.Equals(BendDownLayer, StringComparison.OrdinalIgnoreCase);

    private static bool IsProfileLayer(string layer) =>
        layer.Equals(OuterProfileLayer, StringComparison.OrdinalIgnoreCase) ||
        layer.Equals(InteriorProfilesLayer, StringComparison.OrdinalIgnoreCase) ||
        layer.Equals("0", StringComparison.OrdinalIgnoreCase);

    private static bool IsFeatureProfileLayer(string layer) =>
        layer.Equals(FeatureProfilesLayer, StringComparison.OrdinalIgnoreCase) ||
        layer.Equals(FeatureProfilesDownLayer, StringComparison.OrdinalIgnoreCase);

    private static RawEntity CloneEntityWithLayer(RawEntity source, string newLayer)
    {
        var newHeader = new List<DxfPair>(source.HeaderPairs.Count);
        foreach (DxfPair p in source.HeaderPairs)
        {
            newHeader.Add(p.Code == 8 ? new DxfPair(8, newLayer) : p);
        }

        var newAll = new List<DxfPair>(source.AllPairs.Count);
        foreach (DxfPair p in source.AllPairs)
        {
            newAll.Add(p.Code == 8 ? new DxfPair(8, newLayer) : p);
        }

        return new RawEntity
        {
            Type = source.Type,
            Layer = newLayer,
            HeaderPairs = newHeader,
            Vertices = source.Vertices,
            AllPairs = newAll
        };
    }

    private static void ProcessCandidateCircles(
        List<(RawEntity Entity, Point2D Center, double Radius, bool IsFromFeatureLayer)> candidates,
        List<RawEntity> keptEntities,
        List<(Point2D Center, double Radius)> preservedCircles,
        DxfNotchOptions options,
        DxfProcessResult result)
    {
        if (candidates.Count == 0) return;

        double centerTol = 0.10 * options.UnitsPerMm;
        double radiusDiffTol = 0.05 * options.UnitsPerMm;
        var visited = new bool[candidates.Count];

        for (int i = 0; i < candidates.Count; i++)
        {
            if (visited[i]) continue;
            visited[i] = true;

            var group = new List<int> { i };
            for (int j = i + 1; j < candidates.Count; j++)
            {
                if (visited[j]) continue;
                if (Point2D.Distance(candidates[i].Center, candidates[j].Center) <= centerTol)
                {
                    visited[j] = true;
                    group.Add(j);
                }
            }

            if (group.Count == 1)
            {
                var single = candidates[i];
                if (!single.IsFromFeatureLayer)
                {
                    keptEntities.Add(single.Entity);
                    preservedCircles.Add((single.Center, single.Radius));
                }
                else if (options.MarkMismatchedFeaturesAsEtch)
                {
                    keptEntities.Add(CloneEntityWithLayer(single.Entity, FeatureEtchLayer));
                    result.FeatureEtchEntitiesEmitted++;
                }
                continue;
            }

            // Multiple concentric circles at the same center!
            group.Sort((a, b) => candidates[a].Radius.CompareTo(candidates[b].Radius));
            double minR = candidates[group[0]].Radius;
            double maxR = candidates[group[^1]].Radius;
            bool hasDistinctRadii = (maxR - minR) > radiusDiffTol;
            bool hasProfileCircle = group.Any(idx => !candidates[idx].IsFromFeatureLayer);

            if (hasDistinctRadii)
            {
                result.FaceMismatchDetected = true;
            }

            if (options.CleanConcentricCountersinks && hasDistinctRadii && hasProfileCircle)
            {
                // Keep ONLY the smallest-radius circle (the true through-hole) on IV_INTERIOR_PROFILES for cutting!
                var smallest = candidates[group[0]];
                RawEntity cutCircle = smallest.IsFromFeatureLayer
                    ? CloneEntityWithLayer(smallest.Entity, InteriorProfilesLayer)
                    : smallest.Entity;
                keptEntities.Add(cutCircle);
                preservedCircles.Add((smallest.Center, smallest.Radius));
                result.CountersinksCleaned++;

                // Move larger countersink ring(s) to IV_FEATURE_ETCH if etch marking is enabled.
                if (options.MarkMismatchedFeaturesAsEtch)
                {
                    double lastEtchedR = smallest.Radius;
                    for (int k = 1; k < group.Count; k++)
                    {
                        var larger = candidates[group[k]];
                        if (Math.Abs(larger.Radius - lastEtchedR) <= radiusDiffTol) continue;
                        keptEntities.Add(CloneEntityWithLayer(larger.Entity, FeatureEtchLayer));
                        result.FeatureEtchEntitiesEmitted++;
                        lastEtchedR = larger.Radius;
                    }
                }
            }
            else if (options.RemoveDuplicateEdges && !hasDistinctRadii && hasProfileCircle)
            {
                // Identical duplicate circles stacked at the same center & radius -> keep one!
                int keepIdx = group.First(idx => !candidates[idx].IsFromFeatureLayer);
                var kept = candidates[keepIdx];
                keptEntities.Add(kept.Entity);
                preservedCircles.Add((kept.Center, kept.Radius));
                int extraProfileCircles = group.Count(idx => !candidates[idx].IsFromFeatureLayer) - 1;
                if (extraProfileCircles > 0)
                {
                    result.DuplicateEdgesRemoved += extraProfileCircles;
                    result.FaceMismatchDetected = true;
                }
            }
            else
            {
                // Cleanup disabled or feature-only concentric rings
                foreach (int idx in group)
                {
                    var item = candidates[idx];
                    if (!item.IsFromFeatureLayer)
                    {
                        keptEntities.Add(item.Entity);
                        preservedCircles.Add((item.Center, item.Radius));
                    }
                    else if (options.MarkMismatchedFeaturesAsEtch)
                    {
                        keptEntities.Add(CloneEntityWithLayer(item.Entity, FeatureEtchLayer));
                        result.FeatureEtchEntitiesEmitted++;
                    }
                }
            }
        }
    }

    private static int RemoveDuplicateProfileSegments(List<ProfileSegment> segments, double unitsPerMm)
    {
        if (segments.Count <= 1) return 0;

        double tol = 0.02 * unitsPerMm;
        var remove = new bool[segments.Count];
        int removedCount = 0;

        for (int i = 0; i < segments.Count; i++)
        {
            if (remove[i]) continue;
            ProfileSegment a = segments[i];

            for (int j = i + 1; j < segments.Count; j++)
            {
                if (remove[j]) continue;
                ProfileSegment b = segments[j];

                if (AreDuplicateSegments(a, b, tol))
                {
                    remove[j] = true;
                    removedCount++;
                    continue;
                }

                // Check collinear overlapping straight segments where one lies completely inside the other.
                if (!a.IsArc && !b.IsArc)
                {
                    if (IsStraightContainedIn(b, a, tol))
                    {
                        remove[j] = true;
                        removedCount++;
                    }
                    else if (IsStraightContainedIn(a, b, tol))
                    {
                        remove[i] = true;
                        removedCount++;
                        break;
                    }
                }
            }
        }

        if (removedCount > 0)
        {
            var filtered = new List<ProfileSegment>(segments.Count - removedCount);
            for (int i = 0; i < segments.Count; i++)
            {
                if (!remove[i]) filtered.Add(segments[i]);
            }
            segments.Clear();
            segments.AddRange(filtered);
        }

        return removedCount;
    }

    private static bool AreDuplicateSegments(ProfileSegment a, ProfileSegment b, double tol)
    {
        if (a.IsArc != b.IsArc) return false;

        bool sameDir = Point2D.Distance(a.Start, b.Start) <= tol && Point2D.Distance(a.End, b.End) <= tol;
        if (sameDir && Math.Abs(a.Bulge - b.Bulge) <= 1e-3) return true;

        bool revDir = Point2D.Distance(a.Start, b.End) <= tol && Point2D.Distance(a.End, b.Start) <= tol;
        if (revDir && Math.Abs(a.Bulge + b.Bulge) <= 1e-3) return true;

        return false;
    }

    private static bool IsStraightContainedIn(ProfileSegment inner, ProfileSegment outer, double tol)
    {
        Point2D ab = outer.End - outer.Start;
        double outerLen = ab.Length;
        double innerLen = (inner.End - inner.Start).Length;
        if (outerLen < 1e-6 || innerLen > outerLen + tol) return false;

        Point2D dir = ab * (1.0 / outerLen);
        Point2D vStart = inner.Start - outer.Start;
        Point2D vEnd = inner.End - outer.Start;

        // Perpendicular distance to outer line must be within tol
        if (Math.Abs(Point2D.Cross(dir, vStart)) > tol) return false;
        if (Math.Abs(Point2D.Cross(dir, vEnd)) > tol) return false;

        // Both endpoints must project within [0, outerLen]
        double p1 = Point2D.Dot(vStart, dir);
        double p2 = Point2D.Dot(vEnd, dir);
        return p1 >= -tol && p1 <= outerLen + tol && p2 >= -tol && p2 <= outerLen + tol;
    }

    private static void AppendLwPolylinePairs(
        List<DxfPair> output,
        ProfileLoop loop,
        ulong handle,
        string? ownerHandle,
        int? aciColor = null)
    {
        int n = loop.Segments.Count;
        bool closed = loop.IsClosed;
        int vertexCount = closed ? n : n + 1;

        output.Add(new DxfPair(0, "LWPOLYLINE"));
        output.Add(new DxfPair(5, handle.ToString("X", CultureInfo.InvariantCulture)));
        if (!string.IsNullOrEmpty(ownerHandle))
        {
            output.Add(new DxfPair(330, ownerHandle));
        }
        output.Add(new DxfPair(100, "AcDbEntity"));
        output.Add(new DxfPair(8, loop.Layer));
        if (aciColor.HasValue)
        {
            output.Add(new DxfPair(62, aciColor.Value.ToString(CultureInfo.InvariantCulture)));
        }
        output.Add(new DxfPair(100, "AcDbPolyline"));
        output.Add(new DxfPair(90, vertexCount.ToString(CultureInfo.InvariantCulture)));
        output.Add(new DxfPair(70, closed ? "1" : "0"));
        output.Add(new DxfPair(43, "0.0"));

        for (int i = 0; i < n; i++)
        {
            ProfileSegment seg = loop.Segments[i];
            output.Add(new DxfPair(10, FormatCoord(seg.Start.X)));
            output.Add(new DxfPair(20, FormatCoord(seg.Start.Y)));
            if (Math.Abs(seg.Bulge) > 1e-9)
            {
                output.Add(new DxfPair(42, FormatCoord(seg.Bulge)));
            }
        }

        if (!closed && n > 0)
        {
            Point2D last = loop.Segments[n - 1].End;
            output.Add(new DxfPair(10, FormatCoord(last.X)));
            output.Add(new DxfPair(20, FormatCoord(last.Y)));
        }
    }

    private static bool TryGetLaserAciColor(string layer, out int aciColor)
    {
        if (layer.Equals(OuterProfileLayer, StringComparison.OrdinalIgnoreCase))
        {
            aciColor = 7; // White/Black (standard primary cut)
            return true;
        }
        if (layer.Equals(InteriorProfilesLayer, StringComparison.OrdinalIgnoreCase))
        {
            aciColor = 4; // Cyan (interior holes / cutouts)
            return true;
        }
        if (layer.Equals(BendUpLayer, StringComparison.OrdinalIgnoreCase))
        {
            aciColor = 2; // Yellow (bend up etch/mark)
            return true;
        }
        if (layer.Equals(BendDownLayer, StringComparison.OrdinalIgnoreCase))
        {
            aciColor = 6; // Magenta (bend down etch/mark)
            return true;
        }
        if (layer.Equals(FeatureEtchLayer, StringComparison.OrdinalIgnoreCase))
        {
            aciColor = 5; // Blue (opposite-side feature / countersink etch mark)
            return true;
        }
        aciColor = 0;
        return false;
    }

    private static void AppendEntityWithAciColor(List<DxfPair> output, List<DxfPair> entityPairs, int aciColor)
    {
        string aciStr = aciColor.ToString(CultureInfo.InvariantCulture);
        bool replaced = false;
        int layerIdx = -1;

        for (int i = 0; i < entityPairs.Count; i++)
        {
            if (entityPairs[i].Code == 62)
            {
                output.Add(new DxfPair(62, aciStr));
                replaced = true;
            }
            else
            {
                output.Add(entityPairs[i]);
                if (entityPairs[i].Code == 8 && layerIdx < 0)
                {
                    layerIdx = output.Count;
                }
            }
        }

        if (!replaced && layerIdx >= 0)
        {
            output.Insert(layerIdx, new DxfPair(62, aciStr));
        }
    }

    private static string FormatCoord(double value)
    {
        if (Math.Abs(value) < 1e-11) value = 0.0;
        return value.ToString("0.########", CultureInfo.InvariantCulture);
    }

    #endregion

    #region Geometry Primitives & Entity Extraction

    private readonly struct Point2D
    {
        public double X { get; }
        public double Y { get; }

        public Point2D(double x, double y)
        {
            X = x;
            Y = y;
        }

        public static Point2D operator +(Point2D a, Point2D b) => new(a.X + b.X, a.Y + b.Y);
        public static Point2D operator -(Point2D a, Point2D b) => new(a.X - b.X, a.Y - b.Y);
        public static Point2D operator *(double s, Point2D p) => new(s * p.X, s * p.Y);
        public static Point2D operator *(Point2D p, double s) => new(s * p.X, s * p.Y);

        public double Length => Math.Sqrt(X * X + Y * Y);
        public double LengthSquared => X * X + Y * Y;

        public Point2D Normalized()
        {
            double len = Length;
            return len > 1e-12 ? new Point2D(X / len, Y / len) : new Point2D(0, 0);
        }

        public static double Distance(Point2D a, Point2D b) => (a - b).Length;
        public static double Dot(Point2D a, Point2D b) => a.X * b.X + a.Y * b.Y;
        public static double Cross(Point2D a, Point2D b) => a.X * b.Y - a.Y * b.X;
        public static Point2D Midpoint(Point2D a, Point2D b) => new((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
    }

    private readonly struct LineSegment
    {
        public Point2D Start { get; }
        public Point2D End { get; }

        public LineSegment(Point2D start, Point2D end)
        {
            Start = start;
            End = end;
        }

        public double Length => Point2D.Distance(Start, End);
    }

    private struct ProfileSegment
    {
        public Point2D Start;
        public Point2D End;
        public double Bulge;

        public ProfileSegment(Point2D start, Point2D end, double bulge = 0.0)
        {
            Start = start;
            End = end;
            Bulge = Math.Abs(bulge) < 1e-10 ? 0.0 : bulge;
        }

        public bool IsArc => Math.Abs(Bulge) > 1e-9;

        public ProfileSegment Reversed() => new(End, Start, -Bulge);

        public double ArcLength
        {
            get
            {
                double chord = Point2D.Distance(Start, End);
                if (!IsArc || chord < 1e-12) return chord;
                double absTheta = Math.Abs(4.0 * Math.Atan(Bulge));
                double sinHalf = Math.Sin(absTheta * 0.5);
                if (sinHalf < 1e-12) return chord;
                double radius = chord / (2.0 * sinHalf);
                return radius * absTheta;
            }
        }

        public void GetArcParameters(out Point2D center, out double radius, out double startAngle, out double sweepAngle)
        {
            double chord = Point2D.Distance(Start, End);
            sweepAngle = 4.0 * Math.Atan(Bulge);
            double absTheta = Math.Abs(sweepAngle);
            radius = chord / (2.0 * Math.Sin(absTheta * 0.5));

            Point2D mid = Point2D.Midpoint(Start, End);
            Point2D dir = (End - Start).Normalized();
            Point2D leftNormal = new(-dir.Y, dir.X);
            double k = (1.0 - Bulge * Bulge) / (2.0 * Bulge);
            center = mid + leftNormal * (k * chord * 0.5);
            startAngle = Math.Atan2(Start.Y - center.Y, Start.X - center.X);
        }

        public Point2D PointAt(double t)
        {
            t = Math.Clamp(t, 0.0, 1.0);
            if (!IsArc)
            {
                return new Point2D(
                    Start.X + (End.X - Start.X) * t,
                    Start.Y + (End.Y - Start.Y) * t);
            }

            GetArcParameters(out Point2D center, out double radius, out double startAngle, out double sweepAngle);
            double angle = startAngle + t * sweepAngle;
            return new Point2D(
                center.X + radius * Math.Cos(angle),
                center.Y + radius * Math.Sin(angle));
        }

        public ProfileSegment SubSegment(double t0, double t1)
        {
            t0 = Math.Clamp(t0, 0.0, 1.0);
            t1 = Math.Clamp(t1, 0.0, 1.0);
            Point2D p0 = PointAt(t0);
            Point2D p1 = PointAt(t1);
            if (!IsArc)
            {
                return new ProfileSegment(p0, p1, 0.0);
            }

            double sweepAngle = 4.0 * Math.Atan(Bulge);
            double subSweep = (t1 - t0) * sweepAngle;
            double subBulge = Math.Tan(subSweep * 0.25);
            return new ProfileSegment(p0, p1, subBulge);
        }

        public void ClosestPoint(Point2D query, out Point2D closest, out double t, out double dist)
        {
            if (!IsArc)
            {
                Point2D ab = End - Start;
                double lenSq = ab.LengthSquared;
                if (lenSq < 1e-18)
                {
                    t = 0.0;
                    closest = Start;
                    dist = Point2D.Distance(query, Start);
                    return;
                }

                t = Math.Clamp(Point2D.Dot(query - Start, ab) / lenSq, 0.0, 1.0);
                closest = PointAt(t);
                dist = Point2D.Distance(query, closest);
                return;
            }

            GetArcParameters(out Point2D center, out double radius, out double startAngle, out double sweepAngle);
            double qAngle = Math.Atan2(query.Y - center.Y, query.X - center.X);

            double delta;
            double absSweep = Math.Abs(sweepAngle);
            if (sweepAngle > 0)
            {
                delta = NormalizePositiveAngle(qAngle - startAngle);
            }
            else
            {
                delta = NormalizePositiveAngle(startAngle - qAngle);
            }

            if (delta <= absSweep + 1e-9)
            {
                t = Math.Clamp(delta / absSweep, 0.0, 1.0);
                closest = PointAt(t);
                dist = Point2D.Distance(query, closest);
                return;
            }

            double dStart = Point2D.Distance(query, Start);
            double dEnd = Point2D.Distance(query, End);
            if (dStart <= dEnd)
            {
                t = 0.0;
                closest = Start;
                dist = dStart;
            }
            else
            {
                t = 1.0;
                closest = End;
                dist = dEnd;
            }
        }
    }

    private sealed class ProfileLoop
    {
        public string Layer { get; set; }
        public bool IsClosed { get; set; }
        public List<ProfileSegment> Segments { get; set; }

        public ProfileLoop(string layer, List<ProfileSegment> segments, bool isClosed)
        {
            Layer = layer;
            Segments = segments;
            IsClosed = isClosed;
        }

        public Point2D StartPoint => Segments[0].Start;
        public Point2D EndPoint => Segments[^1].End;

        public void ReverseInPlace()
        {
            Segments.Reverse();
            for (int i = 0; i < Segments.Count; i++)
            {
                Segments[i] = Segments[i].Reversed();
            }
        }
    }

    private static double NormalizePositiveAngle(double rad)
    {
        double twoPi = 2.0 * Math.PI;
        double r = rad % twoPi;
        if (r < 0) r += twoPi;
        return r;
    }

    private static bool TryExtractCircle(RawEntity ent, out Point2D center, out double radius)
    {
        double cx = GetDoubleValue(ent.HeaderPairs, 10);
        double cy = GetDoubleValue(ent.HeaderPairs, 20);
        radius = GetDoubleValue(ent.HeaderPairs, 40);
        center = new Point2D(cx, cy);
        return radius > 0;
    }

    private static void ExtractBendSegments(RawEntity ent, List<LineSegment> bendSegments)
    {
        if (ent.Type == "LINE")
        {
            var p1 = new Point2D(GetDoubleValue(ent.HeaderPairs, 10), GetDoubleValue(ent.HeaderPairs, 20));
            var p2 = new Point2D(GetDoubleValue(ent.HeaderPairs, 11), GetDoubleValue(ent.HeaderPairs, 21));
            if (Point2D.Distance(p1, p2) > 1e-7)
            {
                bendSegments.Add(new LineSegment(p1, p2));
            }
        }
        else if (ent.Type == "LWPOLYLINE")
        {
            List<(Point2D Pt, double Bulge)> verts = ExtractLwPolylineVertices(ent.HeaderPairs, out bool closed);
            AppendBendVertices(verts, closed, bendSegments);
        }
        else if (ent.Type == "POLYLINE")
        {
            List<(Point2D Pt, double Bulge)> verts = ExtractHeavyPolylineVertices(ent, out bool closed);
            AppendBendVertices(verts, closed, bendSegments);
        }
    }

    private static void AppendBendVertices(List<(Point2D Pt, double Bulge)> verts, bool closed, List<LineSegment> bendSegments)
    {
        if (verts.Count < 2) return;
        for (int i = 0; i < verts.Count - 1; i++)
        {
            if (Point2D.Distance(verts[i].Pt, verts[i + 1].Pt) > 1e-7)
            {
                bendSegments.Add(new LineSegment(verts[i].Pt, verts[i + 1].Pt));
            }
        }
        if (closed && Point2D.Distance(verts[^1].Pt, verts[0].Pt) > 1e-7)
        {
            bendSegments.Add(new LineSegment(verts[^1].Pt, verts[0].Pt));
        }
    }

    private static void ExtractProfileSegments(RawEntity ent, List<ProfileSegment> target)
    {
        if (ent.Type == "LINE")
        {
            var p1 = new Point2D(GetDoubleValue(ent.HeaderPairs, 10), GetDoubleValue(ent.HeaderPairs, 20));
            var p2 = new Point2D(GetDoubleValue(ent.HeaderPairs, 11), GetDoubleValue(ent.HeaderPairs, 21));
            if (Point2D.Distance(p1, p2) > 1e-9)
            {
                target.Add(new ProfileSegment(p1, p2, 0.0));
            }
        }
        else if (ent.Type == "ARC")
        {
            double cx = GetDoubleValue(ent.HeaderPairs, 10);
            double cy = GetDoubleValue(ent.HeaderPairs, 20);
            double r = GetDoubleValue(ent.HeaderPairs, 40);
            double startDeg = GetDoubleValue(ent.HeaderPairs, 50);
            double endDeg = GetDoubleValue(ent.HeaderPairs, 51);
            if (r <= 1e-9) return;

            double startRad = startDeg * Math.PI / 180.0;
            double endRad = endDeg * Math.PI / 180.0;
            double sweepRad = NormalizePositiveAngle(endRad - startRad);
            if (sweepRad < 1e-7) sweepRad = 2.0 * Math.PI;

            if (sweepRad >= 2.0 * Math.PI - 1e-4)
            {
                // Full circle encoded as ARC -> two 180° semicircles
                double midRad = startRad + Math.PI;
                var p0 = new Point2D(cx + r * Math.Cos(startRad), cy + r * Math.Sin(startRad));
                var p1 = new Point2D(cx + r * Math.Cos(midRad), cy + r * Math.Sin(midRad));
                target.Add(new ProfileSegment(p0, p1, 1.0));
                target.Add(new ProfileSegment(p1, p0, 1.0));
            }
            else
            {
                var pStart = new Point2D(cx + r * Math.Cos(startRad), cy + r * Math.Sin(startRad));
                var pEnd = new Point2D(cx + r * Math.Cos(endRad), cy + r * Math.Sin(endRad));
                double bulge = Math.Tan(sweepRad * 0.25);
                if (Point2D.Distance(pStart, pEnd) > 1e-9)
                {
                    target.Add(new ProfileSegment(pStart, pEnd, bulge));
                }
            }
        }
        else if (ent.Type == "LWPOLYLINE")
        {
            List<(Point2D Pt, double Bulge)> verts = ExtractLwPolylineVertices(ent.HeaderPairs, out bool closed);
            AppendProfileVertices(verts, closed, target);
        }
        else if (ent.Type == "POLYLINE")
        {
            List<(Point2D Pt, double Bulge)> verts = ExtractHeavyPolylineVertices(ent, out bool closed);
            AppendProfileVertices(verts, closed, target);
        }
    }

    private static List<(Point2D Pt, double Bulge)> ExtractLwPolylineVertices(List<DxfPair> pairs, out bool closed)
    {
        int flags = GetIntValue(pairs, 70);
        closed = (flags & 1) != 0;

        var verts = new List<(Point2D Pt, double Bulge)>();
        bool hasCurrent = false;
        double curX = 0, curY = 0, curBulge = 0;

        foreach (DxfPair p in pairs)
        {
            if (p.Code == 10)
            {
                if (hasCurrent)
                {
                    verts.Add((new Point2D(curX, curY), curBulge));
                }
                double.TryParse(p.ValueTrimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out curX);
                curY = 0;
                curBulge = 0;
                hasCurrent = true;
            }
            else if (p.Code == 20 && hasCurrent)
            {
                double.TryParse(p.ValueTrimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out curY);
            }
            else if (p.Code == 42 && hasCurrent)
            {
                double.TryParse(p.ValueTrimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out curBulge);
            }
        }

        if (hasCurrent)
        {
            verts.Add((new Point2D(curX, curY), curBulge));
        }

        return verts;
    }

    private static List<(Point2D Pt, double Bulge)> ExtractHeavyPolylineVertices(RawEntity ent, out bool closed)
    {
        int flags = GetIntValue(ent.HeaderPairs, 70);
        closed = (flags & 1) != 0;

        var verts = new List<(Point2D Pt, double Bulge)>();
        foreach (List<DxfPair> vPairs in ent.Vertices)
        {
            int vFlags = GetIntValue(vPairs, 70);
            if ((vFlags & 16) != 0) continue; // Skip spline control frame vertices

            double x = GetDoubleValue(vPairs, 10);
            double y = GetDoubleValue(vPairs, 20);
            double bulge = GetDoubleValue(vPairs, 42);
            verts.Add((new Point2D(x, y), bulge));
        }

        return verts;
    }

    private static void AppendProfileVertices(List<(Point2D Pt, double Bulge)> verts, bool closed, List<ProfileSegment> target)
    {
        if (verts.Count < 2) return;

        for (int i = 0; i < verts.Count - 1; i++)
        {
            if (Point2D.Distance(verts[i].Pt, verts[i + 1].Pt) > 1e-9)
            {
                target.Add(new ProfileSegment(verts[i].Pt, verts[i + 1].Pt, verts[i].Bulge));
            }
        }

        if (closed && Point2D.Distance(verts[^1].Pt, verts[0].Pt) > 1e-9)
        {
            target.Add(new ProfileSegment(verts[^1].Pt, verts[0].Pt, verts[^1].Bulge));
        }
    }

    private static List<LineSegment> MergeCollinearBendLines(List<LineSegment> raw, double unitsPerMm)
    {
        if (raw.Count <= 1) return new List<LineSegment>(raw);

        double tol = 0.05 * unitsPerMm;
        var list = new List<LineSegment>(raw);
        bool merged = true;

        while (merged)
        {
            merged = false;
            for (int i = 0; i < list.Count && !merged; i++)
            {
                for (int j = i + 1; j < list.Count && !merged; j++)
                {
                    LineSegment a = list[i];
                    LineSegment b = list[j];
                    Point2D da = (a.End - a.Start).Normalized();
                    Point2D db = (b.End - b.Start).Normalized();

                    // Collinear if |cross(da, db)| < sin(1°)
                    if (Math.Abs(Point2D.Cross(da, db)) > 0.0175) continue;

                    LineSegment? combined = null;
                    if (Point2D.Distance(a.End, b.Start) <= tol)
                        combined = new LineSegment(a.Start, b.End);
                    else if (Point2D.Distance(a.End, b.End) <= tol)
                        combined = new LineSegment(a.Start, b.Start);
                    else if (Point2D.Distance(a.Start, b.End) <= tol)
                        combined = new LineSegment(b.Start, a.End);
                    else if (Point2D.Distance(a.Start, b.Start) <= tol)
                        combined = new LineSegment(b.End, a.End);

                    if (combined.HasValue && combined.Value.Length > Math.Max(a.Length, b.Length) - tol)
                    {
                        list[i] = combined.Value;
                        list.RemoveAt(j);
                        merged = true;
                    }
                }
            }
        }

        return list;
    }

    #endregion

    #region Chaining & Progressive Gap Closing

    private static List<ProfileLoop> BuildClosedLoops(
        List<ProfileSegment> segments,
        string layer,
        double unitsPerMm,
        ref int gapsClosed)
    {
        double exactTol = ExactToleranceMm * unitsPerMm;
        double snapTol = SnapThresholdMm * unitsPerMm;

        // Stage 1: Exact chaining at 1e-4 mm (no gap counted).
        var used = new bool[segments.Count];
        var closedLoops = new List<ProfileLoop>();
        var openChains = new List<ProfileLoop>();

        for (int i = 0; i < segments.Count; i++)
        {
            if (used[i]) continue;
            used[i] = true;

            var chain = new List<ProfileSegment> { segments[i] };

            // Extend forward from chain end
            bool extended = true;
            while (extended)
            {
                extended = false;

                // Prioritize closing the current loop before jumping to another segment
                if (IsValidLoopForClosure(chain) && Point2D.Distance(chain[^1].End, chain[0].Start) <= exactTol)
                {
                    SnapLoopClosure(chain);
                    closedLoops.Add(new ProfileLoop(layer, chain, isClosed: true));
                    chain = null!;
                    break;
                }

                int bestIdx = -1;
                bool bestRev = false;
                double bestDist = exactTol;
                Point2D tail = chain[^1].End;

                for (int j = 0; j < segments.Count; j++)
                {
                    if (used[j]) continue;
                    double dStart = Point2D.Distance(tail, segments[j].Start);
                    if (dStart <= bestDist)
                    {
                        bestDist = dStart;
                        bestIdx = j;
                        bestRev = false;
                    }
                    double dEnd = Point2D.Distance(tail, segments[j].End);
                    if (dEnd <= bestDist)
                    {
                        bestDist = dEnd;
                        bestIdx = j;
                        bestRev = true;
                    }
                }

                if (bestIdx >= 0)
                {
                    used[bestIdx] = true;
                    ProfileSegment next = bestRev ? segments[bestIdx].Reversed() : segments[bestIdx];
                    SnapJunction(chain, next);
                    extended = true;
                }
            }

            if (chain is null) continue;

            // Extend backward from chain start (prepend)
            extended = true;
            while (extended)
            {
                extended = false;

                if (IsValidLoopForClosure(chain) && Point2D.Distance(chain[^1].End, chain[0].Start) <= exactTol)
                {
                    SnapLoopClosure(chain);
                    closedLoops.Add(new ProfileLoop(layer, chain, isClosed: true));
                    chain = null!;
                    break;
                }

                int bestIdx = -1;
                bool bestRev = false;
                double bestDist = exactTol;
                Point2D head = chain[0].Start;

                for (int j = 0; j < segments.Count; j++)
                {
                    if (used[j]) continue;
                    double dEnd = Point2D.Distance(head, segments[j].End);
                    if (dEnd <= bestDist)
                    {
                        bestDist = dEnd;
                        bestIdx = j;
                        bestRev = false;
                    }
                    double dStart = Point2D.Distance(head, segments[j].Start);
                    if (dStart <= bestDist)
                    {
                        bestDist = dStart;
                        bestIdx = j;
                        bestRev = true;
                    }
                }

                if (bestIdx >= 0)
                {
                    used[bestIdx] = true;
                    ProfileSegment prev = bestRev ? segments[bestIdx].Reversed() : segments[bestIdx];
                    PrependWithSnap(chain, prev);
                    extended = true;
                }
            }

            if (chain is not null)
            {
                if (IsValidLoopForClosure(chain) && Point2D.Distance(chain[^1].End, chain[0].Start) <= exactTol)
                {
                    SnapLoopClosure(chain);
                    closedLoops.Add(new ProfileLoop(layer, chain, isClosed: true));
                }
                else
                {
                    openChains.Add(new ProfileLoop(layer, chain, isClosed: false));
                }
            }
        }

        // Stage 2: Progressive gap closing across 0.01, 0.10, 0.50, 1.00, 2.00 mm.
        for (int tIdx = 1; tIdx < ProgressiveTolerancesMm.Length && openChains.Count > 0; tIdx++)
        {
            double tol = ProgressiveTolerancesMm[tIdx] * unitsPerMm;
            bool progress = true;

            while (progress && openChains.Count > 0)
            {
                progress = false;

                // Priority 1: Always prioritize closing the current loop before jumping to another loop!
                int bestSelfIdx = -1;
                double bestSelfDist = tol;
                for (int i = 0; i < openChains.Count; i++)
                {
                    ProfileLoop c = openChains[i];
                    if (!IsValidLoopForClosure(c.Segments)) continue;
                    double d = Point2D.Distance(c.EndPoint, c.StartPoint);
                    if (d <= bestSelfDist)
                    {
                        bestSelfDist = d;
                        bestSelfIdx = i;
                    }
                }

                if (bestSelfIdx >= 0)
                {
                    ProfileLoop c = openChains[bestSelfIdx];
                    double gap = Point2D.Distance(c.EndPoint, c.StartPoint);
                    if (gap <= snapTol)
                    {
                        SnapLoopClosure(c.Segments);
                    }
                    else
                    {
                        c.Segments.Add(new ProfileSegment(c.EndPoint, c.StartPoint, 0.0));
                    }

                    if (gap > exactTol) gapsClosed++;
                    c.IsClosed = true;
                    closedLoops.Add(c);
                    openChains.RemoveAt(bestSelfIdx);
                    progress = true;
                    continue;
                }

                // Priority 2: Merge the closest pair of distinct open chains within tol.
                int bestA = -1, bestB = -1, bestMode = -1;
                double bestPairDist = tol;

                for (int i = 0; i < openChains.Count; i++)
                {
                    for (int j = i + 1; j < openChains.Count; j++)
                    {
                        ProfileLoop a = openChains[i];
                        ProfileLoop b = openChains[j];

                        // Mode 0: A.End -> B.Start
                        double d0 = Point2D.Distance(a.EndPoint, b.StartPoint);
                        if (d0 <= bestPairDist) { bestPairDist = d0; bestA = i; bestB = j; bestMode = 0; }

                        // Mode 1: A.End -> B.End (reverse B)
                        double d1 = Point2D.Distance(a.EndPoint, b.EndPoint);
                        if (d1 <= bestPairDist) { bestPairDist = d1; bestA = i; bestB = j; bestMode = 1; }

                        // Mode 2: A.Start -> B.Start (reverse A)
                        double d2 = Point2D.Distance(a.StartPoint, b.StartPoint);
                        if (d2 <= bestPairDist) { bestPairDist = d2; bestA = i; bestB = j; bestMode = 2; }

                        // Mode 3: A.Start -> B.End (B followed by A -> reverse both or swap)
                        double d3 = Point2D.Distance(a.StartPoint, b.EndPoint);
                        if (d3 <= bestPairDist) { bestPairDist = d3; bestA = i; bestB = j; bestMode = 3; }
                    }
                }

                if (bestA >= 0)
                {
                    ProfileLoop a = openChains[bestA];
                    ProfileLoop b = openChains[bestB];

                    switch (bestMode)
                    {
                        case 1:
                            b.ReverseInPlace();
                            break;
                        case 2:
                            a.ReverseInPlace();
                            break;
                        case 3:
                            a.ReverseInPlace();
                            b.ReverseInPlace();
                            break;
                    }

                    double gap = Point2D.Distance(a.EndPoint, b.StartPoint);
                    if (gap <= snapTol)
                    {
                        SnapTwoChains(a.Segments, b.Segments);
                    }
                    else
                    {
                        a.Segments.Add(new ProfileSegment(a.EndPoint, b.StartPoint, 0.0));
                        a.Segments.AddRange(b.Segments);
                    }

                    if (gap > exactTol) gapsClosed++;
                    openChains.RemoveAt(bestB);
                    progress = true;
                }
            }
        }

        // Preserve any remaining unclosed chains as open polylines rather than silently dropping geometry.
        closedLoops.AddRange(openChains);
        return closedLoops;
    }

    private static bool IsValidLoopForClosure(List<ProfileSegment> chain)
    {
        if (chain.Count >= 3) return true;
        if (chain.Count == 0) return false;
        foreach (ProfileSegment seg in chain)
        {
            if (seg.IsArc) return true;
        }
        return false;
    }

    private static void SnapJunction(List<ProfileSegment> chain, ProfileSegment next)
    {
        ProfileSegment prev = chain[^1];
        Point2D joint = ChooseSnapPoint(prev, next);
        prev.End = joint;
        next.Start = joint;
        chain[^1] = prev;
        chain.Add(next);
    }

    private static void PrependWithSnap(List<ProfileSegment> chain, ProfileSegment prev)
    {
        ProfileSegment first = chain[0];
        Point2D joint = ChooseSnapPoint(prev, first);
        prev.End = joint;
        first.Start = joint;
        chain[0] = first;
        chain.Insert(0, prev);
    }

    private static void SnapTwoChains(List<ProfileSegment> a, List<ProfileSegment> b)
    {
        ProfileSegment prev = a[^1];
        ProfileSegment next = b[0];
        Point2D joint = ChooseSnapPoint(prev, next);
        prev.End = joint;
        next.Start = joint;
        a[^1] = prev;
        b[0] = next;
        a.AddRange(b);
    }

    private static void SnapLoopClosure(List<ProfileSegment> chain)
    {
        ProfileSegment last = chain[^1];
        ProfileSegment first = chain[0];
        Point2D joint = ChooseSnapPoint(last, first);
        last.End = joint;
        first.Start = joint;
        chain[^1] = last;
        chain[0] = first;
    }

    private static Point2D ChooseSnapPoint(ProfileSegment incoming, ProfileSegment outgoing)
    {
        // Preserve arc endpoints when an arc meets a straight line so curved geometry stays exact.
        if (incoming.IsArc && !outgoing.IsArc) return incoming.End;
        if (!incoming.IsArc && outgoing.IsArc) return outgoing.Start;
        return Point2D.Midpoint(incoming.End, outgoing.Start);
    }

    #endregion

    #region Bend-Line Notch Cutting

    private readonly struct NotchPlacement
    {
        public double ArcPos { get; }
        public Point2D ContactPoint { get; }
        public Point2D InwardDir { get; }

        public NotchPlacement(double arcPos, Point2D contactPoint, Point2D inwardDir)
        {
            ArcPos = arcPos;
            ContactPoint = contactPoint;
            InwardDir = inwardDir;
        }
    }

    private static (int NotchesCut, int SkippedEndpoints) CutBendNotches(
        List<ProfileLoop> loops,
        List<LineSegment> bendLines,
        DxfNotchOptions options)
    {
        double matchTol = BendEndpointMatchToleranceMm * options.UnitsPerMm;
        double notchW = options.NotchWidthMm * options.UnitsPerMm;
        double notchD = options.NotchDepthMm * options.UnitsPerMm;
        double halfW = notchW * 0.5;

        // Precompute segment cumulative arc lengths for all closed loops.
        var loopLengths = new double[loops.Count][];
        var totalLengths = new double[loops.Count];

        for (int li = 0; li < loops.Count; li++)
        {
            if (!loops[li].IsClosed || loops[li].Segments.Count == 0) continue;
            var cum = new double[loops[li].Segments.Count + 1];
            double acc = 0.0;
            for (int si = 0; si < loops[li].Segments.Count; si++)
            {
                cum[si] = acc;
                acc += loops[li].Segments[si].ArcLength;
            }
            cum[^1] = acc;
            loopLengths[li] = cum;
            totalLengths[li] = acc;
        }

        var placementsByLoop = new Dictionary<int, List<NotchPlacement>>();
        int skipped = 0;

        foreach (LineSegment bend in bendLines)
        {
            if (bend.Length < 1e-6 * options.UnitsPerMm) continue;

            Point2D dirFromStart = (bend.End - bend.Start).Normalized();
            Point2D dirFromEnd = (bend.Start - bend.End).Normalized();

            (Point2D Endpoint, Point2D InwardDir)[] endpoints =
            {
                (bend.Start, dirFromStart),
                (bend.End, dirFromEnd)
            };

            foreach (var (ep, inwardDir) in endpoints)
            {
                int bestLoop = -1;
                int bestSeg = -1;
                double bestT = 0.0;
                double bestDist = matchTol;
                Point2D bestContact = ep;

                for (int li = 0; li < loops.Count; li++)
                {
                    if (!loops[li].IsClosed || loopLengths[li] is null) continue;
                    List<ProfileSegment> segs = loops[li].Segments;

                    for (int si = 0; si < segs.Count; si++)
                    {
                        segs[si].ClosestPoint(ep, out Point2D closest, out double t, out double dist);
                        if (dist <= bestDist)
                        {
                            bestDist = dist;
                            bestLoop = li;
                            bestSeg = si;
                            bestT = t;
                            bestContact = closest;
                        }
                    }
                }

                if (bestLoop < 0)
                {
                    skipped++;
                    continue;
                }

                double segLen = loops[bestLoop].Segments[bestSeg].ArcLength;
                double arcPos = loopLengths[bestLoop][bestSeg] + bestT * segLen;

                if (!placementsByLoop.TryGetValue(bestLoop, out List<NotchPlacement>? list))
                {
                    list = new List<NotchPlacement>();
                    placementsByLoop[bestLoop] = list;
                }
                list.Add(new NotchPlacement(arcPos, bestContact, inwardDir));
            }
        }

        int notchesCut = 0;

        foreach (var kvp in placementsByLoop)
        {
            int li = kvp.Key;
            ProfileLoop loop = loops[li];
            double totalLen = totalLengths[li];
            List<NotchPlacement> rawPlacements = kvp.Value;

            if (totalLen < notchW * 2.0)
            {
                skipped += rawPlacements.Count;
                continue;
            }

            rawPlacements.Sort((a, b) => a.ArcPos.CompareTo(b.ArcPos));

            // Filter overlapping placements around the circular perimeter.
            var valid = new List<NotchPlacement>();
            double minSpacing = notchW * 1.02;

            foreach (NotchPlacement candidate in rawPlacements)
            {
                bool overlaps = false;
                foreach (NotchPlacement existing in valid)
                {
                    double diff = Math.Abs(candidate.ArcPos - existing.ArcPos);
                    double circDist = Math.Min(diff, totalLen - diff);
                    if (circDist < minSpacing)
                    {
                        overlaps = true;
                        break;
                    }
                }

                if (overlaps)
                {
                    skipped++;
                }
                else
                {
                    valid.Add(candidate);
                }
            }

            if (valid.Count == 0) continue;

            // Find the largest gap between consecutive notches and rotate loop origin to its midpoint
            // so NO notch interval [s - halfW, s + halfW] wraps around s = 0 / totalLen.
            double maxGap = -1.0;
            double rotateOrigin = 0.0;

            for (int k = 0; k < valid.Count; k++)
            {
                double s1 = valid[k].ArcPos;
                double s2 = (k + 1 < valid.Count) ? valid[k + 1].ArcPos : valid[0].ArcPos + totalLen;
                double gap = s2 - s1;
                if (gap > maxGap)
                {
                    maxGap = gap;
                    rotateOrigin = (s1 + gap * 0.5) % totalLen;
                }
            }

            List<ProfileSegment> rotatedSegments = RotateLoopStart(loop.Segments, loopLengths[li], rotateOrigin);
            double[] rotatedCum = BuildCumulativeLengths(rotatedSegments);
            double rotatedTotal = rotatedCum[^1];

            var shiftedPlacements = new List<NotchPlacement>(valid.Count);
            foreach (NotchPlacement p in valid)
            {
                double shiftedS = (p.ArcPos - rotateOrigin + rotatedTotal) % rotatedTotal;
                shiftedPlacements.Add(new NotchPlacement(shiftedS, p.ContactPoint, p.InwardDir));
            }
            shiftedPlacements.Sort((a, b) => a.ArcPos.CompareTo(b.ArcPos));

            // Rebuild loop segments with notches spliced cleanly between entryS and exitS.
            var rebuilt = new List<ProfileSegment>();
            double cursorS = 0.0;

            foreach (NotchPlacement np in shiftedPlacements)
            {
                double entryS = np.ArcPos - halfW;
                double exitS = np.ArcPos + halfW;

                if (entryS < cursorS - 1e-7 || exitS > rotatedTotal + 1e-7)
                {
                    skipped++;
                    continue;
                }

                entryS = Math.Clamp(entryS, cursorS, rotatedTotal);
                exitS = Math.Clamp(exitS, entryS, rotatedTotal);

                AppendSlice(rotatedSegments, rotatedCum, cursorS, entryS, rebuilt);

                Point2D e1 = SampleLoopAt(rotatedSegments, rotatedCum, entryS);
                Point2D e2 = SampleLoopAt(rotatedSegments, rotatedCum, exitS);

                List<ProfileSegment> notchSegs = BuildNotchSegments(e1, np.ContactPoint, e2, np.InwardDir, notchW, notchD, options.Shape);
                rebuilt.AddRange(notchSegs);

                notchesCut++;
                cursorS = exitS;
            }

            AppendSlice(rotatedSegments, rotatedCum, cursorS, rotatedTotal, rebuilt);

            // Clean tiny floating-point gaps between adjacent segments and remove degenerate segments.
            CleanClosedLoopContinuity(rebuilt);
            if (rebuilt.Count > 0)
            {
                loop.Segments = rebuilt;
            }
        }

        return (notchesCut, skipped);
    }

    private static double[] BuildCumulativeLengths(List<ProfileSegment> segs)
    {
        var cum = new double[segs.Count + 1];
        double acc = 0.0;
        for (int i = 0; i < segs.Count; i++)
        {
            cum[i] = acc;
            acc += segs[i].ArcLength;
        }
        cum[^1] = acc;
        return cum;
    }

    private static List<ProfileSegment> RotateLoopStart(List<ProfileSegment> segs, double[] cum, double originS)
    {
        double total = cum[^1];
        originS = ((originS % total) + total) % total;

        var result = new List<ProfileSegment>(segs.Count + 1);
        AppendSlice(segs, cum, originS, total, result);
        AppendSlice(segs, cum, 0.0, originS, result);
        return result;
    }

    private static Point2D SampleLoopAt(List<ProfileSegment> segs, double[] cum, double s)
    {
        double total = cum[^1];
        s = Math.Clamp(s, 0.0, total);

        for (int i = 0; i < segs.Count; i++)
        {
            if (s <= cum[i + 1] + 1e-9 || i == segs.Count - 1)
            {
                double len = cum[i + 1] - cum[i];
                double t = len > 1e-12 ? Math.Clamp((s - cum[i]) / len, 0.0, 1.0) : 0.0;
                return segs[i].PointAt(t);
            }
        }

        return segs[^1].End;
    }

    private static void AppendSlice(
        List<ProfileSegment> segs,
        double[] cum,
        double sStart,
        double sEnd,
        List<ProfileSegment> dest)
    {
        if (sEnd - sStart <= 1e-9) return;

        for (int i = 0; i < segs.Count; i++)
        {
            double a = cum[i];
            double b = cum[i + 1];
            if (b <= sStart + 1e-10) continue;
            if (a >= sEnd - 1e-10) break;

            double segLen = b - a;
            if (segLen <= 1e-12) continue;

            double lo = Math.Max(a, sStart);
            double hi = Math.Min(b, sEnd);
            if (hi - lo <= 1e-9) continue;

            double t0 = (lo - a) / segLen;
            double t1 = (hi - a) / segLen;

            ProfileSegment piece = (t0 <= 1e-9 && t1 >= 1.0 - 1e-9)
                ? segs[i]
                : segs[i].SubSegment(t0, t1);

            if (Point2D.Distance(piece.Start, piece.End) > 1e-8)
            {
                dest.Add(piece);
            }
        }
    }

    private static List<ProfileSegment> BuildNotchSegments(
        Point2D e1,
        Point2D contactQ,
        Point2D e2,
        Point2D inwardDir,
        double width,
        double depth,
        NotchShape shape)
    {
        var segs = new List<ProfileSegment>(4);
        Point2D chord = e2 - e1;
        double chordLen = chord.Length;

        // Universal right-hand-rule semicircle bulge sign so arc always bulges INTO the material (inwardDir).
        double cross = Point2D.Cross(chord, inwardDir);
        double semiBulge = cross >= 0.0 ? -1.0 : 1.0;

        // Compute effective base along inwardDir so notches on curved arc reliefs always penetrate cleanly inward.
        double proj1 = Point2D.Dot(e1 - contactQ, inwardDir);
        double proj2 = Point2D.Dot(e2 - contactQ, inwardDir);
        double baseOffset = Math.Max(0.0, Math.Max(proj1, proj2));
        Point2D effectiveBase = contactQ + inwardDir * baseOffset;

        // Project E1 and E2 onto the plane through effectiveBase perpendicular to inwardDir.
        Point2D e1Proj = e1 + inwardDir * Point2D.Dot(effectiveBase - e1, inwardDir);
        Point2D e2Proj = e2 + inwardDir * Point2D.Dot(effectiveBase - e2, inwardDir);

        switch (shape)
        {
            case NotchShape.Triangle:
            {
                Point2D tip = effectiveBase + inwardDir * depth;
                segs.Add(new ProfileSegment(e1, tip, 0.0));
                segs.Add(new ProfileSegment(tip, e2, 0.0));
                break;
            }

            case NotchShape.Circle:
            {
                // Exact ±1.0 LWPOLYLINE semicircle bulge curving into the material.
                segs.Add(new ProfileSegment(e1, e2, semiBulge));
                break;
            }

            case NotchShape.USlot:
            {
                double slotWidth = Point2D.Distance(e1Proj, e2Proj);
                if (slotWidth < 1e-6) slotWidth = chordLen > 1e-6 ? chordLen : width;
                double radius = slotWidth * 0.5;
                double straightDepth = Math.Max(0.0, depth - radius);

                Point2D s1 = e1Proj + inwardDir * straightDepth;
                Point2D s2 = e2Proj + inwardDir * straightDepth;

                double slotCross = Point2D.Cross(s2 - s1, inwardDir);
                double slotSemiBulge = slotCross >= 0.0 ? -1.0 : 1.0;

                if (Point2D.Distance(e1, s1) > 1e-7)
                {
                    segs.Add(new ProfileSegment(e1, s1, 0.0));
                }
                segs.Add(new ProfileSegment(s1, s2, slotSemiBulge));
                if (Point2D.Distance(s2, e2) > 1e-7)
                {
                    segs.Add(new ProfileSegment(s2, e2, 0.0));
                }
                break;
            }

            case NotchShape.Rectangle:
            {
                Point2D c1 = e1Proj + inwardDir * depth;
                Point2D c2 = e2Proj + inwardDir * depth;
                segs.Add(new ProfileSegment(e1, c1, 0.0));
                segs.Add(new ProfileSegment(c1, c2, 0.0));
                segs.Add(new ProfileSegment(c2, e2, 0.0));
                break;
            }
        }

        return segs;
    }

    private static void CleanClosedLoopContinuity(List<ProfileSegment> segs)
    {
        segs.RemoveAll(s => Point2D.Distance(s.Start, s.End) <= 1e-8);
        if (segs.Count == 0) return;

        for (int i = 0; i < segs.Count; i++)
        {
            int next = (i + 1) % segs.Count;
            if (Point2D.Distance(segs[i].End, segs[next].Start) < 1e-5)
            {
                ProfileSegment sNext = segs[next];
                sNext.Start = segs[i].End;
                segs[next] = sNext;
            }
        }

        // Merge redundant collinear straight segments (such as the temporary loop-rotation seam).
        int idx = 0;
        while (idx < segs.Count - 1)
        {
            if (CanMergeCollinearStraight(segs[idx], segs[idx + 1]))
            {
                segs[idx] = new ProfileSegment(segs[idx].Start, segs[idx + 1].End, 0.0);
                segs.RemoveAt(idx + 1);
            }
            else
            {
                idx++;
            }
        }

        while (segs.Count >= 2 && CanMergeCollinearStraight(segs[^1], segs[0]))
        {
            segs[0] = new ProfileSegment(segs[^1].Start, segs[0].End, 0.0);
            segs.RemoveAt(segs.Count - 1);
        }
    }

    private static bool CanMergeCollinearStraight(ProfileSegment a, ProfileSegment b)
    {
        if (a.IsArc || b.IsArc) return false;
        if (Point2D.Distance(a.End, b.Start) > 1e-5) return false;
        Point2D da = (a.End - a.Start).Normalized();
        Point2D db = (b.End - b.Start).Normalized();
        return Point2D.Dot(da, db) > 1.0 - 1e-8 && Math.Abs(Point2D.Cross(da, db)) < 1e-6;
    }

    #endregion

    #region Bounding Box, Orientation & Laser Metrics

    private static void ComputeBoundingBoxBounds(
        List<ProfileLoop> loops,
        List<(Point2D Center, double Radius)> circles,
        out double minX,
        out double minY,
        out double maxX,
        out double maxY)
    {
        double loX = double.PositiveInfinity;
        double loY = double.PositiveInfinity;
        double hiX = double.NegativeInfinity;
        double hiY = double.NegativeInfinity;

        void Expand(double x, double y)
        {
            if (x < loX) loX = x;
            if (y < loY) loY = y;
            if (x > hiX) hiX = x;
            if (y > hiY) hiY = y;
        }

        foreach (ProfileLoop loop in loops)
        {
            foreach (ProfileSegment seg in loop.Segments)
            {
                Expand(seg.Start.X, seg.Start.Y);
                Expand(seg.End.X, seg.End.Y);

                if (seg.IsArc)
                {
                    seg.GetArcParameters(out Point2D center, out double radius, out double startAngle, out double sweepAngle);
                    double absSweep = Math.Abs(sweepAngle);
                    double[] cardinals = { 0.0, Math.PI * 0.5, Math.PI, 1.5 * Math.PI };

                    foreach (double cAng in cardinals)
                    {
                        double delta = sweepAngle > 0
                            ? NormalizePositiveAngle(cAng - startAngle)
                            : NormalizePositiveAngle(startAngle - cAng);

                        if (delta > 1e-9 && delta < absSweep - 1e-9)
                        {
                            Expand(center.X + radius * Math.Cos(cAng), center.Y + radius * Math.Sin(cAng));
                        }
                    }
                }
            }
        }

        foreach (var (center, radius) in circles)
        {
            Expand(center.X - radius, center.Y - radius);
            Expand(center.X + radius, center.Y + radius);
        }

        minX = loX;
        minY = loY;
        maxX = hiX;
        maxY = hiY;
    }

    private static void RotateAllGeometry90CcwAndRebase(
        List<ProfileLoop> loops,
        List<(Point2D Center, double Radius)> circles,
        List<RawEntity> keptEntities,
        double minX,
        double minY,
        double maxX,
        double maxY)
    {
        // 90° CCW rotation (x, y) -> (-y, x), then shift so new minX = 0, new minY = 0:
        // x' = maxY - y, y' = x - minX. Rigid rotation preserves arc bulges and circle radii exactly!
        Point2D Transform(Point2D p) => new(maxY - p.Y, p.X - minX);

        foreach (ProfileLoop loop in loops)
        {
            for (int i = 0; i < loop.Segments.Count; i++)
            {
                ProfileSegment seg = loop.Segments[i];
                loop.Segments[i] = new ProfileSegment(Transform(seg.Start), Transform(seg.End), seg.Bulge);
            }
        }

        for (int i = 0; i < circles.Count; i++)
        {
            circles[i] = (Transform(circles[i].Center), circles[i].Radius);
        }

        foreach (RawEntity ent in keptEntities)
        {
            TransformRawEntityPairs90Ccw(ent.AllPairs, minX, maxY);
        }
    }

    private static void TransformRawEntityPairs90Ccw(List<DxfPair> pairs, double minX, double maxY)
    {
        // Pair each (10,20) and (11,21) coordinate group and rotate angles (50,51) by +90° for ARCs.
        for (int i = 0; i < pairs.Count; i++)
        {
            int code = pairs[i].Code;
            if ((code == 10 || code == 11) &&
                double.TryParse(pairs[i].ValueTrimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double x))
            {
                int yCode = code + 10; // 20 or 21
                for (int j = i + 1; j < Math.Min(pairs.Count, i + 4); j++)
                {
                    if (pairs[j].Code == yCode &&
                        double.TryParse(pairs[j].ValueTrimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
                    {
                        double nx = maxY - y;
                        double ny = x - minX;
                        pairs[i] = new DxfPair(code, FormatCoord(nx));
                        pairs[j] = new DxfPair(yCode, FormatCoord(ny));
                        break;
                    }
                }
            }
            else if ((code == 50 || code == 51) &&
                     double.TryParse(pairs[i].ValueTrimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double deg))
            {
                double nDeg = (deg + 90.0) % 360.0;
                if (nDeg < 0) nDeg += 360.0;
                pairs[i] = new DxfPair(code, FormatCoord(nDeg));
            }
        }
    }

    private static void ComputeLaserMetrics(
        List<ProfileLoop> loops,
        List<(Point2D Center, double Radius)> circles,
        DxfNotchOptions options,
        DxfProcessResult result)
    {
        double totalLengthUnits = 0.0;
        int pierces = 0;
        int openLoops = 0;
        int smallHoles = 0;

        foreach (ProfileLoop loop in loops)
        {
            if (loop.Segments.Count == 0) continue;
            pierces++;
            if (!loop.IsClosed) openLoops++;

            foreach (ProfileSegment seg in loop.Segments)
            {
                totalLengthUnits += seg.ArcLength;
            }
        }

        foreach (var (_, radius) in circles)
        {
            pierces++;
            totalLengthUnits += 2.0 * Math.PI * radius;
            double diameterMm = (2.0 * radius) / options.UnitsPerMm;
            if (options.PartThicknessMm > 0 && diameterMm < options.PartThicknessMm - 0.01)
            {
                smallHoles++;
            }
        }

        result.PierceCount = pierces;
        result.TotalCutLengthMm = totalLengthUnits / options.UnitsPerMm;
        result.OpenLoopsRemaining = openLoops;
        result.SmallHoleCount = smallHoles;
    }

    #endregion
}
