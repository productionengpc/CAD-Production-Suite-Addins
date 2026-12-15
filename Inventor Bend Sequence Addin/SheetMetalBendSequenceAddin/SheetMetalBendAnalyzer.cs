using System.Globalization;
using System.Text;
using Inventor;

namespace SheetMetalBendSequenceAddin;

/// <summary>
/// Extracts Sheet Metal flat-pattern plates, bend features, outer profiles, holes, and iProperties
/// from an Inventor PartDocument, and writes predicted bend orders back to FlatPattern.FlatBendResults.
/// </summary>
public static class SheetMetalBendAnalyzer
{
    public static PartBendAnalysis AnalyzePart(PartDocument partDoc)
    {
        if (partDoc.ComponentDefinition is not SheetMetalComponentDefinition smDef)
        {
            throw new InvalidOperationException($"Part '{partDoc.DisplayName}' is not a Sheet Metal part.");
        }

        string partName = GetCleanPartName(partDoc);
        double thicknessMm = GetThicknessMm(smDef);
        string material = GetMaterialName(partDoc, smDef);
        string ruleName = GetSheetMetalRuleName(smDef);
        double massKg = GetMassKg(smDef);
        string partNumber = GetIProperty(partDoc, "Design Tracking Properties", "Part Number", partName);
        string description = GetIProperty(partDoc, "Design Tracking Properties", "Description", "");

        // Measure folded 3D bounding box BEFORE entering flat pattern
        (double foldedLenMm, double foldedWidMm, double foldedHgtMm) = MeasureFoldedExtentsMm(smDef);

        bool wasInFlatPattern = IsCurrentlyInFlatPattern(partDoc, smDef);
        bool enteredFlatPattern = false;

        try
        {
            if (!smDef.HasFlatPattern)
            {
                smDef.Unfold();
                enteredFlatPattern = true;
            }
            else if (!wasInFlatPattern)
            {
                try
                {
                    smDef.FlatPattern.Edit();
                    enteredFlatPattern = true;
                }
                catch (Exception ex)
                {
                    AddinLogger.Warn($"FlatPattern.Edit() skipped for '{partName}', reading existing flat pattern directly: {ex.Message}");
                }
            }

            FlatPattern flatPattern = smDef.FlatPattern;

            // Bounding box of flat pattern (Inventor internal units are cm -> *10 for mm)
            Box box = flatPattern.RangeBox;
            double flatMinX = box.MinPoint.X * 10.0;
            double flatMinY = box.MinPoint.Y * 10.0;
            double flatMaxX = box.MaxPoint.X * 10.0;
            double flatMaxY = box.MaxPoint.Y * 10.0;

            // Extract flat outer contour segments & circular holes from top face(s)
            var outerEdges = new List<Segment2D>();
            var holes = new List<Circle2D>();
            ExtractFlatProfileGeometry(flatPattern, outerEdges, holes);

            // Extract rigid plates and map faces -> plate IDs
            var plates = new List<PlateNode>();
            var faceToPlateId = new Dictionary<int, int>(); // Face internal transient key -> PlateId
            var bendPlateAdjacency = new Dictionary<string, (int PlateA, int PlateB)>(StringComparer.OrdinalIgnoreCase);
            ExtractPlatesAndTopology(flatPattern, plates, faceToPlateId, bendPlateAdjacency);

            // Extract bends from FlatBendResults (filtering out bottom-face mirrors)
            var bends = new List<BendFeatureData>();
            var allResults = new List<FlatBendResult>();
            foreach (FlatBendResult fbr in flatPattern.FlatBendResults)
            {
                allResults.Add(fbr);
            }

            var topResults = allResults.Where(r => !SafeIsOnBottomFace(r)).ToList();
            if (topResults.Count == 0 && allResults.Count > 0)
            {
                topResults = allResults;
            }

            double kFactorSum = 0.0;
            int kFactorCount = 0;

            for (int i = 0; i < topResults.Count; i++)
            {
                FlatBendResult fbr = topResults[i];
                double angleDeg = Math.Round(Math.Abs(fbr.Angle) * 180.0 / Math.PI, 2);
                double radiusMm = Math.Round(Math.Max(0.0, fbr.InnerRadius * 10.0), 3);
                BendDirection dir = fbr.IsDirectionUp ? BendDirection.Up : BendDirection.Down;

                double kFactor = 0.44;
                try
                {
                    if (fbr.kFactor > 0.0 && fbr.kFactor < 1.0)
                    {
                        kFactor = Math.Round(fbr.kFactor, 4);
                        kFactorSum += kFactor;
                        kFactorCount++;
                    }
                }
                catch
                {
                    // Use default K-factor
                }

                (Point2D startMm, Point2D endMm) = ExtractBendEdgeEndpointsMm(fbr);
                if (startMm.DistanceTo(endMm) < 0.05) continue;

                int existingOrder = 0;
                try
                {
                    fbr.GetBendOrder(out int order, out _);
                    existingOrder = order;
                }
                catch
                {
                    // Unset
                }

                string internalName = SafeGetInternalName(fbr, i);
                int plateA = -1, plateB = -1;
                if (bendPlateAdjacency.TryGetValue(internalName, out var adj))
                {
                    plateA = adj.PlateA;
                    plateB = adj.PlateB;
                }

                bends.Add(new BendFeatureData
                {
                    InternalName = internalName,
                    BendId = $"B{bends.Count + 1}",
                    Index = bends.Count,
                    AngleDeg = angleDeg,
                    InnerRadiusMm = radiusMm,
                    Direction = dir,
                    KFactor = kFactor,
                    StartMm = startMm,
                    EndMm = endMm,
                    PlateAId = plateA,
                    PlateBId = plateB,
                    ExistingInventorOrder = existingOrder
                });
            }

            double avgKFactor = kFactorCount > 0 ? Math.Round(kFactorSum / kFactorCount, 4) : 0.44;

            return new PartBendAnalysis
            {
                PartName = partName,
                FullFilePath = partDoc.FullFileName ?? "",
                PartNumber = partNumber,
                Description = description,
                MaterialName = material,
                SheetMetalRuleName = ruleName,
                ThicknessMm = thicknessMm,
                KFactor = avgKFactor,
                MassKg = massKg,
                FlatMinXMm = Math.Round(flatMinX, 3),
                FlatMinYMm = Math.Round(flatMinY, 3),
                FlatMaxXMm = Math.Round(flatMaxX, 3),
                FlatMaxYMm = Math.Round(flatMaxY, 3),
                FoldedLengthMm = Math.Round(foldedLenMm, 2),
                FoldedWidthMm = Math.Round(foldedWidMm, 2),
                FoldedHeightMm = Math.Round(foldedHgtMm, 2),
                FlatOuterEdges = outerEdges,
                FlatHoles = holes,
                Plates = plates,
                Bends = bends
            };
        }
        finally
        {
            if (enteredFlatPattern && !wasInFlatPattern && smDef.HasFlatPattern)
            {
                try
                {
                    smDef.FlatPattern.ExitEdit();
                }
                catch (Exception ex)
                {
                    AddinLogger.Warn($"Could not restore folded state after bend analysis for '{partName}': {ex.Message}");
                }
            }
        }
    }

    /// <summary>
    /// Writes the predicted/edited bend sequence step numbers directly into Inventor's native
    /// FlatPattern.FlatBendResults via FlatBendResult.SetBendOrder(stepNumber, allowDuplicate).
    /// </summary>
    public static bool ApplyBendSequenceToPart(PartDocument partDoc, BendSequencePlan plan)
    {
        if (partDoc.ComponentDefinition is not SheetMetalComponentDefinition smDef)
            return false;

        if (plan.Steps.Count == 0) return true;

        bool wasInFlatPattern = IsCurrentlyInFlatPattern(partDoc, smDef);
        bool enteredFlatPattern = false;

        try
        {
            if (!smDef.HasFlatPattern)
            {
                smDef.Unfold();
                enteredFlatPattern = true;
            }
            else if (!wasInFlatPattern)
            {
                smDef.FlatPattern.Edit();
                enteredFlatPattern = true;
            }

            FlatPattern flatPattern = smDef.FlatPattern;

            // Map bend internalName -> target step
            var stepByInternalName = new Dictionary<string, PredictedBendStep>(StringComparer.OrdinalIgnoreCase);
            foreach (PredictedBendStep step in plan.Steps)
            {
                if (!string.IsNullOrWhiteSpace(step.Bend.InternalName))
                {
                    stepByInternalName[step.Bend.InternalName] = step;
                }
            }

            int updatedCount = 0;
            // Apply in step order so Inventor's internal bend-order table stays tidy
            var orderedFbrs = new List<(FlatBendResult Result, PredictedBendStep Step)>();

            foreach (FlatBendResult fbr in flatPattern.FlatBendResults)
            {
                if (SafeIsOnBottomFace(fbr)) continue;

                string internalName = SafeGetInternalName(fbr, -1);
                PredictedBendStep? matched = null;
                if (!string.IsNullOrEmpty(internalName) && stepByInternalName.TryGetValue(internalName, out var exact))
                {
                    matched = exact;
                }
                else
                {
                    // Geometric midpoint fallback match
                    (Point2D s, Point2D e) = ExtractBendEdgeEndpointsMm(fbr);
                    Point2D mid = Point2D.Midpoint(s, e);
                    matched = plan.Steps
                        .OrderBy(st => st.Bend.MidpointMm.DistanceTo(mid))
                        .FirstOrDefault(st => st.Bend.MidpointMm.DistanceTo(mid) < 3.0);
                }

                if (matched is not null)
                {
                    orderedFbrs.Add((fbr, matched));
                }
            }

            foreach ((FlatBendResult fbr, PredictedBendStep step) in orderedFbrs.OrderBy(x => x.Step.StepNumber))
            {
                try
                {
                    fbr.SetBendOrder(step.StepNumber, AllowDuplicate: true);
                    updatedCount++;
                }
                catch (Exception ex)
                {
                    AddinLogger.Warn($"SetBendOrder({step.StepNumber}) failed for bend '{step.BendId}': {ex.Message}");
                }
            }

            AddinLogger.Info($"Applied bend sequence to Inventor FlatPattern '{plan.Part.PartName}': {updatedCount}/{plan.Steps.Count} bends updated.");
            return updatedCount > 0;
        }
        catch (Exception ex)
        {
            AddinLogger.Error($"Failed writing bend sequence to part '{plan.Part.PartName}'.", ex);
            return false;
        }
        finally
        {
            if (enteredFlatPattern && !wasInFlatPattern && smDef.HasFlatPattern)
            {
                try
                {
                    smDef.FlatPattern.ExitEdit();
                }
                catch (Exception ex)
                {
                    AddinLogger.Warn($"Could not restore folded state after SetBendOrder for '{plan.Part.PartName}': {ex.Message}");
                }
            }
        }
    }

    // -------------------------------------------------------------------------
    // Geometry & Topology Extraction Helpers
    // -------------------------------------------------------------------------

    private static void ExtractFlatProfileGeometry(
        FlatPattern flatPattern,
        List<Segment2D> outerEdges,
        List<Circle2D> holes)
    {
        try
        {
            Faces topFaces = flatPattern.TopFaces;
            var seenEdges = new HashSet<int>();

            foreach (Face face in topFaces)
            {
                foreach (EdgeLoop loop in face.EdgeLoops)
                {
                    // Detect circular holes on inner loops
                    if (!loop.IsOuterEdgeLoop && loop.Edges.Count == 1)
                    {
                        Edge e = loop.Edges[1];
                        if (e.GeometryType == CurveTypeEnum.kCircleCurve && e.Geometry is Circle circle)
                        {
                            double rMm = circle.Radius * 10.0;
                            if (rMm > 0.25)
                            {
                                holes.Add(new Circle2D(
                                    new Point2D(circle.Center.X * 10.0, circle.Center.Y * 10.0),
                                    Math.Round(rMm, 3)));
                            }
                            continue;
                        }
                    }

                    foreach (Edge edge in loop.Edges)
                    {
                        // Skip internal bend/tangent edges shared between two top faces
                        if (IsSharedTopFaceEdge(edge, topFaces)) continue;

                        int key = edge.TransientKey;
                        if (!seenEdges.Add(key)) continue;

                        SampleEdgeToSegmentsMm(edge, outerEdges);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AddinLogger.Warn($"Partial flat profile extraction warning: {ex.Message}");
        }
    }

    private static bool IsSharedTopFaceEdge(Edge edge, Faces topFaces)
    {
        try
        {
            if (edge.Faces.Count < 2) return false;
            int topCount = 0;
            foreach (Face f in edge.Faces)
            {
                if (f.SurfaceType == SurfaceTypeEnum.kPlaneSurface)
                {
                    // Check normal pointing roughly +Z
                    double[] pt = { f.PointOnFace.X, f.PointOnFace.Y, f.PointOnFace.Z };
                    double[] normal = new double[3];
                    f.Evaluator.GetNormalAtPoint(ref pt, ref normal);
                    if (normal[2] > 0.85) topCount++;
                }
            }
            return topCount >= 2;
        }
        catch
        {
            return false;
        }
    }

    private static void SampleEdgeToSegmentsMm(Edge edge, List<Segment2D> segments)
    {
        try
        {
            CurveEvaluator eval = edge.Evaluator;
            eval.GetParamExtents(out double pMin, out double pMax);

            int subdivisions = edge.GeometryType == CurveTypeEnum.kLineSegmentCurve ? 1 : 12;
            var pts = new Point2D[subdivisions + 1];

            for (int i = 0; i <= subdivisions; i++)
            {
                double t = pMin + (pMax - pMin) * i / subdivisions;
                double[] param = { t };
                double[] coords = new double[3];
                eval.GetPointAtParam(ref param, ref coords);
                pts[i] = new Point2D(coords[0] * 10.0, coords[1] * 10.0);
            }

            for (int i = 0; i < subdivisions; i++)
            {
                if (pts[i].DistanceTo(pts[i + 1]) > 0.05)
                {
                    segments.Add(new Segment2D(pts[i], pts[i + 1]));
                }
            }
        }
        catch
        {
            // Fallback straight chord between vertices
            try
            {
                if (edge.StartVertex is not null && edge.StopVertex is not null)
                {
                    var a = new Point2D(edge.StartVertex.Point.X * 10.0, edge.StartVertex.Point.Y * 10.0);
                    var b = new Point2D(edge.StopVertex.Point.X * 10.0, edge.StopVertex.Point.Y * 10.0);
                    if (a.DistanceTo(b) > 0.05) segments.Add(new Segment2D(a, b));
                }
            }
            catch
            {
                // Ignore degenerate edge
            }
        }
    }

    private static void ExtractPlatesAndTopology(
        FlatPattern flatPattern,
        List<PlateNode> plates,
        Dictionary<int, int> faceToPlateId,
        Dictionary<string, (int PlateA, int PlateB)> bendPlateAdjacency)
    {
        try
        {
            Face? baseFace = null;
            try { baseFace = flatPattern.BaseFace; } catch { }
            int baseFaceKey = baseFace is not null ? baseFace.TransientKey : -1;

            FlatPatternPlates fpPlates = flatPattern.Plates;
            var bendPlates = new List<FlatPatternPlate>();

            // Pass 1: collect rigid plates
            int nextPlateId = 0;
            foreach (FlatPatternPlate plate in fpPlates)
            {
                if (!plate.IsRigid)
                {
                    bendPlates.Add(plate);
                    continue;
                }

                double areaMm2 = 0.0;
                double minX = double.MaxValue, maxX = double.MinValue;
                double minY = double.MaxValue, maxY = double.MinValue;
                bool isBase = false;
                var outline = new List<Point2D>();

                Faces faces = plate.FrontFaces;
                if (faces.Count == 0) faces = plate.BackFaces;

                foreach (Face f in faces)
                {
                    faceToPlateId[f.TransientKey] = nextPlateId;
                    if (f.TransientKey == baseFaceKey) isBase = true;
                    try
                    {
                        areaMm2 += f.Evaluator.Area * 100.0; // cm^2 -> mm^2
                    }
                    catch { }

                    try
                    {
                        Box fb = f.Evaluator.RangeBox;
                        minX = Math.Min(minX, fb.MinPoint.X * 10.0);
                        maxX = Math.Max(maxX, fb.MaxPoint.X * 10.0);
                        minY = Math.Min(minY, fb.MinPoint.Y * 10.0);
                        maxY = Math.Max(maxY, fb.MaxPoint.Y * 10.0);
                    }
                    catch { }

                    // Extract outer loop vertices from the primary face for 3D fold rendering
                    if (outline.Count == 0)
                    {
                        ExtractFaceOuterPolygonMm(f, outline);
                    }
                }

                if (minX > maxX)
                {
                    minX = maxX = minY = maxY = 0.0;
                }

                Point2D centroid = outline.Count >= 3
                    ? new Point2D(outline.Average(p => p.X), outline.Average(p => p.Y))
                    : new Point2D((minX + maxX) * 0.5, (minY + maxY) * 0.5);

                plates.Add(new PlateNode
                {
                    Id = nextPlateId,
                    AreaMm2 = Math.Round(areaMm2, 2),
                    Centroid = centroid,
                    IsInventorBaseFace = isBase,
                    OutlinePolygon = outline,
                    MinX = minX,
                    MaxX = maxX,
                    MinY = minY,
                    MaxY = maxY
                });

                nextPlateId++;
            }

            // Pass 2: link each non-rigid bend plate to its two neighboring rigid plates
            foreach (FlatPatternPlate bendPlate in bendPlates)
            {
                FlatBendResult? fbr = null;
                try { fbr = bendPlate.GetBendResult(FrontBendResult: true); } catch { }
                if (fbr is null)
                {
                    try { fbr = bendPlate.GetBendResult(FrontBendResult: false); } catch { }
                }
                if (fbr is null) continue;

                var neighborPlates = new HashSet<int>();
                try
                {
                    Faces bFaces = bendPlate.FrontFaces;
                    if (bFaces.Count == 0) bFaces = bendPlate.BackFaces;

                    foreach (Face bf in bFaces)
                    {
                        foreach (Edge e in bf.Edges)
                        {
                            foreach (Face adjFace in e.Faces)
                            {
                                if (faceToPlateId.TryGetValue(adjFace.TransientKey, out int pid))
                                {
                                    neighborPlates.Add(pid);
                                }
                            }
                        }
                    }
                }
                catch { }

                if (neighborPlates.Count >= 2)
                {
                    var list = neighborPlates.Take(2).ToList();
                    string key = SafeGetInternalName(fbr, -1);
                    if (!string.IsNullOrEmpty(key))
                    {
                        bendPlateAdjacency[key] = (list[0], list[1]);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AddinLogger.Warn($"FlatPattern.Plates topology extraction fell back to geometric inference: {ex.Message}");
        }
    }

    private static void ExtractFaceOuterPolygonMm(Face face, List<Point2D> polygon)
    {
        try
        {
            EdgeLoop? outer = null;
            foreach (EdgeLoop loop in face.EdgeLoops)
            {
                if (loop.IsOuterEdgeLoop)
                {
                    outer = loop;
                    break;
                }
            }
            if (outer is null) return;

            var segments = new List<(Point2D A, Point2D B)>();
            foreach (Edge edge in outer.Edges)
            {
                var sampled = new List<Segment2D>();
                SampleEdgeToSegmentsMm(edge, sampled);
                foreach (Segment2D s in sampled)
                {
                    segments.Add((s.Start, s.End));
                }
            }

            if (segments.Count < 3) return;

            // Chain segments into ordered loop
            var used = new bool[segments.Count];
            polygon.Add(segments[0].A);
            Point2D curr = segments[0].B;
            polygon.Add(curr);
            used[0] = true;

            for (int iter = 1; iter < segments.Count; iter++)
            {
                int bestIdx = -1;
                bool reverse = false;
                double bestDist = 2.0;

                for (int j = 0; j < segments.Count; j++)
                {
                    if (used[j]) continue;
                    double dA = curr.DistanceTo(segments[j].A);
                    if (dA < bestDist)
                    {
                        bestDist = dA;
                        bestIdx = j;
                        reverse = false;
                    }
                    double dB = curr.DistanceTo(segments[j].B);
                    if (dB < bestDist)
                    {
                        bestDist = dB;
                        bestIdx = j;
                        reverse = true;
                    }
                }

                if (bestIdx < 0) break;
                used[bestIdx] = true;
                curr = reverse ? segments[bestIdx].A : segments[bestIdx].B;
                if (curr.DistanceTo(polygon[0]) > 0.2)
                {
                    polygon.Add(curr);
                }
            }
        }
        catch
        {
            polygon.Clear();
        }
    }

    private static (Point2D StartMm, Point2D EndMm) ExtractBendEdgeEndpointsMm(FlatBendResult fbr)
    {
        try
        {
            Edge? edge = fbr.Edge;
            if (edge is not null && edge.StartVertex is not null && edge.StopVertex is not null)
            {
                Inventor.Point p1 = edge.StartVertex.Point;
                Inventor.Point p2 = edge.StopVertex.Point;
                return (new Point2D(p1.X * 10.0, p1.Y * 10.0), new Point2D(p2.X * 10.0, p2.Y * 10.0));
            }
        }
        catch
        {
            // Fallback below
        }

        return (new Point2D(0, 0), new Point2D(0, 0));
    }

    private static bool SafeIsOnBottomFace(FlatBendResult fbr)
    {
        try { return fbr.IsOnBottomFace; }
        catch { return false; }
    }

    private static string SafeGetInternalName(FlatBendResult fbr, int fallbackIdx)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(fbr.InternalName)) return fbr.InternalName;
        }
        catch { }
        return fallbackIdx >= 0 ? $"Bend_{fallbackIdx}" : "";
    }

    // -------------------------------------------------------------------------
    // Metadata & Property Helpers (matching SheetMetalDxfAddin conventions)
    // -------------------------------------------------------------------------

    public static (double LengthMm, double WidthMm, double HeightMm) MeasureFoldedExtentsMm(SheetMetalComponentDefinition smDef)
    {
        try
        {
            Box b = smDef.RangeBox;
            double dx = Math.Abs(b.MaxPoint.X - b.MinPoint.X) * 10.0;
            double dy = Math.Abs(b.MaxPoint.Y - b.MinPoint.Y) * 10.0;
            double dz = Math.Abs(b.MaxPoint.Z - b.MinPoint.Z) * 10.0;
            return (dx, dy, dz);
        }
        catch
        {
            return (100.0, 100.0, 50.0);
        }
    }

    public static double GetThicknessMm(SheetMetalComponentDefinition smDef)
    {
        try
        {
            double cm = Convert.ToDouble(smDef.Thickness.Value, CultureInfo.InvariantCulture);
            return Math.Round(cm * 10.0, 3);
        }
        catch
        {
            return 0.0;
        }
    }

    public static double GetMassKg(SheetMetalComponentDefinition smDef)
    {
        try
        {
            return Math.Round(smDef.MassProperties.Mass, 3);
        }
        catch
        {
            return 0.0;
        }
    }

    public static string GetMaterialName(PartDocument partDoc, SheetMetalComponentDefinition smDef)
    {
        try
        {
            if (partDoc.ActiveMaterial is not null && !string.IsNullOrWhiteSpace(partDoc.ActiveMaterial.DisplayName))
                return partDoc.ActiveMaterial.DisplayName;
        }
        catch { }

        try
        {
            if (smDef.Material is not null && !string.IsNullOrWhiteSpace(smDef.Material.Name))
                return smDef.Material.Name;
        }
        catch { }

        return "Mild Steel";
    }

    public static string GetSheetMetalRuleName(SheetMetalComponentDefinition smDef)
    {
        try
        {
            return smDef.ActiveSheetMetalStyle?.Name ?? "Default";
        }
        catch
        {
            return "Default";
        }
    }

    public static string GetIProperty(PartDocument doc, string propertySetName, string propertyName, string fallback = "")
    {
        try
        {
            PropertySet set = doc.PropertySets[propertySetName];
            Property prop = set[propertyName];
            string? val = prop.Value?.ToString();
            return string.IsNullOrWhiteSpace(val) ? fallback : val.Trim();
        }
        catch
        {
            return fallback;
        }
    }

    public static string GetCleanPartName(PartDocument partDoc)
    {
        string raw = !string.IsNullOrWhiteSpace(partDoc.FullFileName)
            ? System.IO.Path.GetFileNameWithoutExtension(partDoc.FullFileName)
            : System.IO.Path.GetFileNameWithoutExtension(partDoc.DisplayName);
        return SanitizeFileName(string.IsNullOrWhiteSpace(raw) ? "SheetMetalPart" : raw);
    }

    public static string GetDefaultOutputDirectory(PartDocument partDoc)
    {
        if (!string.IsNullOrWhiteSpace(partDoc.FullFileName))
        {
            string? dir = System.IO.Path.GetDirectoryName(partDoc.FullFileName);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                return dir;
            }
        }
        return System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);
    }

    public static string SanitizeFileName(string name)
    {
        char[] invalid = System.IO.Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            sb.Append(invalid.Contains(c) ? '_' : c);
        }
        return sb.ToString().Trim();
    }

    private static bool IsCurrentlyInFlatPattern(PartDocument partDoc, SheetMetalComponentDefinition smDef)
    {
        try
        {
            return smDef.HasFlatPattern && partDoc.ActivatedObject is FlatPattern;
        }
        catch
        {
            return false;
        }
    }
}
