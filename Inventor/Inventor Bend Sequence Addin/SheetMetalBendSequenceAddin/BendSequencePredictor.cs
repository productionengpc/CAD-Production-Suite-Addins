using System.Globalization;

namespace SheetMetalBendSequenceAddin;

/// <summary>
/// Pure-C# Press-Brake Bend Sequence Prediction Engine &amp; 3D Kinematic Fold Simulator.
/// Zero Inventor COM dependencies so every heuristic and geometric calculation is unit-tested.
/// </summary>
public static class BendSequencePredictor
{
    // Default shop V-die openings: 12 mm and 20 mm only (overridable via settings.AvailableVDiesMm)
    private static readonly double[] DefaultShopVDiesMm = { 12.0, 20.0 };

    /// <summary>
    /// Predicts the optimal press-brake bend sequence for a Sheet Metal part and runs
    /// 3D kinematic fold simulation and manufacturing checks.
    /// </summary>
    public static BendSequencePlan Predict(
        PartBendAnalysis part,
        BendSequenceSettings settings,
        int? basePlateOverrideId = null)
    {
        double utsMpa = ResolveMaterialUtsMpa(part.MaterialName, settings.DefaultMaterialUtsMpa);
        double thicknessMm = Math.Max(0.1, part.ThicknessMm);
        double[] shopVDies = settings.GetAvailableVDiesMm();
        double primaryVDie = RecommendVDieMm(thicknessMm, part.Bends.FirstOrDefault()?.InnerRadiusMm ?? thicknessMm, settings.VDieMultiplier, shopVDies);

        var plan = new BendSequencePlan
        {
            Part = part,
            MaterialUtsMpa = utsMpa,
            RecommendedPrimaryVDieMm = primaryVDie
        };

        if (part.Bends.Count == 0)
        {
            plan.Warnings.Add(new BendWarning
            {
                Severity = BendWarningSeverity.Info,
                Code = "NO_BENDS",
                Message = "No bends were found in this sheet metal part (flat blank only)."
            });
            plan.SimulationStages.Add(BuildFlatStage(part));
            return plan;
        }

        // 1. Build plate-bend topology (real plates from Inventor or synthesized fallback plates)
        (List<PlateNode> plates, int basePlateId, Dictionary<int, (int Parent, int Moving, int Depth, List<int> SubtreePlates)> bendTopology) =
            BuildPlateTopology(part, basePlateOverrideId);
        plan.BasePlateId = basePlateId;

        // 2. Construct initial step metadata for every bend
        var initialSteps = new List<PredictedBendStep>(part.Bends.Count);
        for (int i = 0; i < part.Bends.Count; i++)
        {
            BendFeatureData bend = part.Bends[i].Clone();
            if (string.IsNullOrWhiteSpace(bend.BendId))
            {
                bend.BendId = $"B{i + 1}";
            }

            (int parentId, int movingId, int depth, List<int> subtreePlates) =
                bendTopology.TryGetValue(i, out var topo)
                    ? topo
                    : (basePlateId, -1, 1, new List<int>());

            double flangeLen = EstimateFlangeLengthMm(part, plates, bend, subtreePlates, movingId);
            double vDie = RecommendVDieMm(thicknessMm, bend.InnerRadiusMm, settings.VDieMultiplier, shopVDies);
            double minFlange = ComputeMinSafeFlangeMm(vDie, bend.AngleDeg, thicknessMm);
            double tonnage = EstimateAirBendingTonnageMetricTons(utsMpa, thicknessMm, bend.LengthMm, vDie);

            initialSteps.Add(new PredictedBendStep
            {
                BendId = bend.BendId,
                Bend = bend,
                TreeDepth = depth,
                ParentPlateId = parentId,
                MovingPlateId = movingId,
                FlangeLengthMm = Math.Round(flangeLen, 2),
                RecommendedVDieMm = vDie,
                MinSafeFlangeMm = Math.Round(minFlange, 2),
                EstimatedTonnageMetricTons = Math.Round(tonnage, 2),
                HasShortFlangeWarning = flangeLen > 0.1 && flangeLen < minFlange * 0.96
            });
        }

        // 3. Group collinear bends that can be formed in a single press-brake stroke
        List<BendGroup> groups = GroupBends(initialSteps, thicknessMm, settings.GroupCollinearBends);

        // 4. Identify box / opposing wall geometry for enclosure scoring
        Dictionary<int, int> perpendicularNeighborCount = ComputePerpendicularInteractionCounts(groups);

        // 5. Order bend groups using multi-criteria press-brake sequence optimization
        List<BendGroup> orderedGroups = OptimizeGroupSequence(
            groups,
            perpendicularNeighborCount,
            settings);

        // 6. Assign 1-based operation StepNumbers and populate plan.Steps
        int stepNumber = 1;
        int bendSeqLabel = 1;
        foreach (BendGroup grp in orderedGroups)
        {
            bool isMulti = grp.Members.Count > 1;
            foreach (PredictedBendStep member in grp.Members)
            {
                member.StepNumber = stepNumber;
                member.BendId = $"B{bendSeqLabel}";
                member.Bend.BendId = member.BendId;
                member.IsCollinearGroup = isMulti;
                member.PredictionReason = grp.Reason;
                plan.Steps.Add(member);
                bendSeqLabel++;
            }
            stepNumber++;
        }

        // 7. Recompute handling notes, 3D kinematic stages, clearance checks, and warnings
        RefreshDerivedSequenceData(plan, plates, settings);
        return plan;
    }

    /// <summary>
    /// Recomputes operator handling notes, flip counts, 3D fold simulation stages, and warnings
    /// after the user manually reorders, groups, or edits steps in the dialog.
    /// </summary>
    public static void RefreshDerivedSequenceData(
        BendSequencePlan plan,
        List<PlateNode>? platesOverride = null,
        BendSequenceSettings? settings = null)
    {
        settings ??= new BendSequenceSettings();
        plan.Warnings.Clear();
        plan.SimulationStages.Clear();

        List<PlateNode> plates = platesOverride ?? (plan.Part.Plates.Count > 0
            ? plan.Part.Plates
            : SynthesizePlatesFromBends(plan.Part));

        if (plan.Steps.Count == 0)
        {
            plan.SimulationStages.Add(BuildFlatStage(plan.Part));
            return;
        }

        // Normalize step numbers to contiguous 1..K while preserving relative ordering
        var orderedStepGroups = plan.Steps
            .GroupBy(s => s.StepNumber)
            .OrderBy(g => g.Key)
            .ToList();

        int normalizedStep = 1;
        BendDirection? previousDir = null;
        Point2D? previousAxisDir = null;

        // Track already-bent step axes to detect box-closing operations
        var completedDirections = new List<Point2D>();

        foreach (var group in orderedStepGroups)
        {
            var members = group.ToList();
            bool isCollinear = members.Count > 1;
            BendDirection dir = members[0].Bend.Direction;
            Point2D axisDir = members[0].Bend.UnitDirection;

            bool requiresFlip = previousDir.HasValue && previousDir.Value != dir;
            bool requiresRotate90 = false;
            bool requiresRotate180 = false;

            if (previousAxisDir.HasValue)
            {
                double dot = Math.Abs(axisDir.X * previousAxisDir.Value.X + axisDir.Y * previousAxisDir.Value.Y);
                if (dot < 0.35)
                {
                    requiresRotate90 = true;
                }
                else if (dot > 0.95 && !requiresFlip)
                {
                    // Parallel bend in same direction usually means rotating part 180° in horizontal plane
                    requiresRotate180 = true;
                }
            }

            // Check if two perpendicular walls are already folded (forming a 3/4-sided box closure)
            int alreadyFoldedPerpCount = completedDirections.Count(d =>
                Math.Abs(d.X * axisDir.X + d.Y * axisDir.Y) < 0.35);
            bool isBoxClosingBend = alreadyFoldedPerpCount >= 2;

            foreach (PredictedBendStep step in members)
            {
                step.StepNumber = normalizedStep;
                step.IsCollinearGroup = isCollinear;
                step.RequiresPartFlip = requiresFlip;

                // Clearance check: deep box closing bend or flange taller than punch clearance
                bool punchHeightRisk = step.FlangeLengthMm > settings.PunchClearanceHeightMm * 0.95 &&
                                       step.TreeDepth > 1;
                step.HasClearanceRisk = isBoxClosingBend || punchHeightRisk;

                // Build concise shop-floor operator note
                var notes = new List<string>();
                if (normalizedStep == 1)
                {
                    notes.Add(dir == BendDirection.Up ? "Start A-Side UP" : "Start A-Side DOWN");
                }
                else if (requiresFlip && requiresRotate90)
                {
                    notes.Add("Flip + Rotate 90°");
                }
                else if (requiresFlip)
                {
                    notes.Add("Flip part");
                }
                else if (requiresRotate90)
                {
                    notes.Add("Rotate 90°");
                }
                else if (requiresRotate180)
                {
                    notes.Add("Rotate 180°");
                }

                if (isCollinear)
                {
                    notes.Add("Bend collinear together");
                }
                if (step.Bend.IsHem)
                {
                    notes.Add("Flatten hem");
                }
                if (isBoxClosingBend)
                {
                    notes.Add("Use segmented/horn punch");
                }
                if (step.HasShortFlangeWarning)
                {
                    notes.Add($"Short flange (<{step.MinSafeFlangeMm:0.#}mm)");
                }
                if (punchHeightRisk)
                {
                    notes.Add("Check gooseneck punch clearance");
                }

                step.OperatorNote = notes.Count > 0 ? string.Join("; ", notes) : "Standard air bend";

                if (step.HasShortFlangeWarning)
                {
                    plan.Warnings.Add(new BendWarning
                    {
                        Severity = BendWarningSeverity.Caution,
                        Code = "SHORT_FLANGE",
                        BendId = step.BendId,
                        Message = $"Step {step.StepNumber} ({step.BendId}): Flange {step.FlangeLengthMm:0.#} mm is below minimum {step.MinSafeFlangeMm:0.#} mm for V{step.RecommendedVDieMm:0.#} die."
                    });
                }

                if (isBoxClosingBend)
                {
                    plan.Warnings.Add(new BendWarning
                    {
                        Severity = BendWarningSeverity.Info,
                        Code = "BOX_CLEARANCE",
                        BendId = step.BendId,
                        Message = $"Step {step.StepNumber} ({step.BendId}): Closing bend between folded side walls — verify segmented/horn punch width."
                    });
                }

                if (step.Bend.InnerRadiusMm < plan.Part.ThicknessMm * 0.5 && !step.Bend.IsHem)
                {
                    plan.Warnings.Add(new BendWarning
                    {
                        Severity = BendWarningSeverity.Caution,
                        Code = "TIGHT_RADIUS",
                        BendId = step.BendId,
                        Message = $"Step {step.StepNumber} ({step.BendId}): Tight inner radius R{step.Bend.InnerRadiusMm:0.##} mm (< 0.5×t) may risk outer-fiber cracking."
                    });
                }
            }

            completedDirections.Add(axisDir);
            previousDir = dir;
            previousAxisDir = axisDir;
            normalizedStep++;
        }

        // Verify outside-in ordering (warn if user manually placed an inner bend before its outer child flange)
        CheckDepthOrderViolations(plan);

        // Warn if part thickness exceeds the largest available shop V-die capacity
        double[] shopVDies = settings.GetAvailableVDiesMm();
        double maxShopV = shopVDies.Length > 0 ? shopVDies[^1] : 20.0;
        double idealV = plan.Part.ThicknessMm * settings.VDieMultiplier;
        if (idealV > maxShopV * 1.25 && plan.Steps.Count > 0)
        {
            plan.Warnings.Add(new BendWarning
            {
                Severity = BendWarningSeverity.Caution,
                Code = "VDIE_CAPACITY",
                Message = string.Format(
                    CultureInfo.InvariantCulture,
                    "Thickness {0:0.##} mm ideally needs ~V{1:0.#}, but shop max V-die is V{2:0.#} — verify press-brake tonnage & die rating.",
                    plan.Part.ThicknessMm,
                    idealV,
                    maxShopV)
            });
        }

        // Build step-by-step 3D fold simulation stages (also detects 3D geometric punch/die collisions)
        List<FoldStage3D> stages = SimulateFoldStages3D(plan, plates, settings);
        plan.SimulationStages.AddRange(stages);
    }

    public static double ResolveMaterialUtsMpa(string? materialName, double fallbackUtsMpa = 420.0)
    {
        if (string.IsNullOrWhiteSpace(materialName)) return fallbackUtsMpa;
        string m = materialName.ToUpperInvariant();

        if (m.Contains("HARDOX") || m.Contains("AR400") || m.Contains("DOMEX") || m.Contains("SPRING"))
            return 750.0;
        if (m.Contains("TITANIUM"))
            return 900.0;
        if (m.Contains("STAINLESS") || m.Contains("SS304") || m.Contains("SS316") || m.Contains("304") || m.Contains("316") || m.Contains("INOX"))
            return 600.0;
        if (m.Contains("GALVAN") || m.Contains("SGCC") || m.Contains("GI") || m.Contains("ZINC"))
            return 380.0;
        if (m.Contains("6061") || m.Contains("7075"))
            return 310.0;
        if (m.Contains("ALUMIN") || m.Contains("5052") || m.Contains("3003") || m.Contains("1050") || m.Contains("1100"))
            return 215.0;
        if (m.Contains("COPPER") || m.Contains("BRASS") || m.Contains("BRONZE"))
            return 300.0;
        if (m.Contains("STEEL") || m.Contains("SPCC") || m.Contains("CRCA") || m.Contains("MS") || m.Contains("A36") || m.Contains("S235") || m.Contains("S355"))
            return 420.0;

        return fallbackUtsMpa;
    }

    public static double RecommendVDieMm(
        double thicknessMm,
        double innerRadiusMm,
        double multiplier = 8.0,
        double[]? availableVDiesMm = null)
    {
        double[] dies = (availableVDiesMm is not null && availableVDiesMm.Length > 0)
            ? availableVDiesMm
            : DefaultShopVDiesMm;

        double t = Math.Max(0.2, thicknessMm);
        double effMult = multiplier;
        if (t >= 6.0 && effMult < 10.0) effMult = 10.0;
        if (t >= 12.0 && effMult < 12.0) effMult = 12.0;

        double targetV = Math.Max(t * effMult, innerRadiusMm * 5.5);

        // Pick the smallest available shop V-die that satisfies targetV (with 8% tolerance),
        // or clamp to the largest available shop V-die (e.g. V20 when shop has only 12 and 20 mm).
        foreach (double v in dies.OrderBy(x => x))
        {
            if (v >= targetV * 0.92)
            {
                return v;
            }
        }

        return dies.Max();
    }

    public static double ComputeMinSafeFlangeMm(double vDieMm, double bendAngleDeg, double thicknessMm)
    {
        // Standard press-brake rule: for 90 deg bend b_min ≈ 0.7 * V.
        // For more acute/obtuse angles, adjust by die shoulder contact geometry.
        double clampedAngle = Math.Clamp(bendAngleDeg, 15.0, 165.0);
        double includedHalfRad = (180.0 - clampedAngle) * 0.5 * Math.PI / 180.0;
        double sinHalf = Math.Max(0.35, Math.Sin(includedHalfRad));
        double geometricMin = (vDieMm * 0.5) / sinHalf + 0.5 * thicknessMm;
        return Math.Max(0.68 * vDieMm, geometricMin);
    }

    /// <summary>
    /// Standard press-brake air-bending force formula in metric tons:
    /// F_N = (1.42 * UTS_MPa * t_mm^2 * L_mm) / V_mm; F_ton = F_N / 9806.65
    /// </summary>
    public static double EstimateAirBendingTonnageMetricTons(
        double utsMpa,
        double thicknessMm,
        double bendLengthMm,
        double vDieMm)
    {
        if (thicknessMm <= 0 || bendLengthMm <= 0 || vDieMm <= 0 || utsMpa <= 0)
            return 0.0;

        double forceNewtons = (1.42 * utsMpa * thicknessMm * thicknessMm * bendLengthMm) / vDieMm;
        return forceNewtons / 9806.65;
    }

    // -------------------------------------------------------------------------
    // Topology & Flange Geometry
    // -------------------------------------------------------------------------

    private static (List<PlateNode> Plates, int BasePlateId, Dictionary<int, (int Parent, int Moving, int Depth, List<int> SubtreePlates)> Topology)
        BuildPlateTopology(PartBendAnalysis part, int? basePlateOverrideId = null)
    {
        List<PlateNode> plates = part.Plates.Count > 0
            ? part.Plates
            : SynthesizePlatesFromBends(part);

        if (plates.Count == 0)
        {
            return (plates, -1, new Dictionary<int, (int, int, int, List<int>)>());
        }

        // Pick stationary Base Plate: user override if valid, otherwise largest rigid plate (15% preference for Inventor BaseFace)
        PlateNode? overridden = basePlateOverrideId.HasValue
            ? plates.FirstOrDefault(p => p.Id == basePlateOverrideId.Value)
            : null;
        PlateNode basePlate = overridden ?? plates
            .OrderByDescending(p => p.AreaMm2 * (p.IsInventorBaseFace ? 1.15 : 1.0))
            .ThenBy(p => p.Id)
            .First();

        // Build adjacency list: plateId -> list of (bendIndex, neighborPlateId)
        var adj = new Dictionary<int, List<(int BendIdx, int NeighborPlateId)>>();
        foreach (PlateNode p in plates)
        {
            adj[p.Id] = new List<(int, int)>();
        }

        for (int i = 0; i < part.Bends.Count; i++)
        {
            BendFeatureData b = part.Bends[i];
            int pa = b.PlateAId;
            int pb = b.PlateBId;

            if (pa < 0 || pb < 0 || pa == pb || !adj.ContainsKey(pa) || !adj.ContainsKey(pb))
            {
                (pa, pb) = InferAdjacentPlatesForBend(b, plates);
                b.PlateAId = pa;
                b.PlateBId = pb;
            }

            if (pa >= 0 && pb >= 0 && pa != pb && adj.ContainsKey(pa) && adj.ContainsKey(pb))
            {
                adj[pa].Add((i, pb));
                adj[pb].Add((i, pa));
            }
        }

        // BFS from basePlate to establish parent->child tree and depth
        var plateDepth = new Dictionary<int, int> { [basePlate.Id] = 0 };
        var childrenOfPlate = new Dictionary<int, List<int>>();
        var bendParentChild = new Dictionary<int, (int Parent, int Child, int Depth)>();
        var queue = new Queue<int>();
        queue.Enqueue(basePlate.Id);

        while (queue.Count > 0)
        {
            int curr = queue.Dequeue();
            int currDepth = plateDepth[curr];

            foreach ((int bendIdx, int nextPlate) in adj[curr])
            {
                if (!plateDepth.ContainsKey(nextPlate))
                {
                    plateDepth[nextPlate] = currDepth + 1;
                    if (!childrenOfPlate.TryGetValue(curr, out var list))
                    {
                        list = new List<int>();
                        childrenOfPlate[curr] = list;
                    }
                    list.Add(nextPlate);
                    bendParentChild[bendIdx] = (curr, nextPlate, currDepth + 1);
                    queue.Enqueue(nextPlate);
                }
                else if (!bendParentChild.ContainsKey(bendIdx))
                {
                    // Cycle or second collinear bend joining same two plates
                    int dA = plateDepth[curr];
                    int dB = plateDepth[nextPlate];
                    if (dA <= dB)
                        bendParentChild[bendIdx] = (curr, nextPlate, Math.Max(1, dB));
                    else
                        bendParentChild[bendIdx] = (nextPlate, curr, Math.Max(1, dA));
                }
            }
        }

        // Handle any disconnected component bends gracefully
        for (int i = 0; i < part.Bends.Count; i++)
        {
            if (!bendParentChild.ContainsKey(i))
            {
                int pa = part.Bends[i].PlateAId >= 0 ? part.Bends[i].PlateAId : basePlate.Id;
                int pb = part.Bends[i].PlateBId >= 0 ? part.Bends[i].PlateBId : -1;
                bendParentChild[i] = (pa, pb, 1);
            }
        }

        // Compute downstream subtree plates for every bend
        var topology = new Dictionary<int, (int Parent, int Moving, int Depth, List<int> SubtreePlates)>();
        foreach (var kvp in bendParentChild)
        {
            var subtree = new List<int>();
            if (kvp.Value.Child >= 0)
            {
                CollectSubtree(kvp.Value.Child, childrenOfPlate, subtree);
            }
            topology[kvp.Key] = (kvp.Value.Parent, kvp.Value.Child, kvp.Value.Depth, subtree);
        }

        return (plates, basePlate.Id, topology);
    }

    private static void CollectSubtree(int plateId, Dictionary<int, List<int>> childrenOfPlate, List<int> result)
    {
        var visited = new HashSet<int>();
        var stack = new Stack<int>();
        stack.Push(plateId);
        while (stack.Count > 0)
        {
            int curr = stack.Pop();
            if (!visited.Add(curr)) continue;
            result.Add(curr);
            if (childrenOfPlate.TryGetValue(curr, out var kids))
            {
                foreach (int k in kids) stack.Push(k);
            }
        }
    }

    /// <summary>
    /// Fallback synthetic plate builder when Inventor Plate objects are unavailable:
    /// partitions the flat bounding box by bend lines so flange lengths and 3D simulation still work cleanly.
    /// </summary>
    private static List<PlateNode> SynthesizePlatesFromBends(PartBendAnalysis part)
    {
        var plates = new List<PlateNode>();
        double minX = part.FlatMinXMm;
        double maxX = part.FlatMaxXMm;
        double minY = part.FlatMinYMm;
        double maxY = part.FlatMaxYMm;

        if (maxX <= minX || maxY <= minY)
        {
            return plates;
        }

        // Start with one rectangle covering the whole flat pattern, then split along every bend line
        var polygons = new List<List<Point2D>>
        {
            new()
            {
                new Point2D(minX, minY),
                new Point2D(maxX, minY),
                new Point2D(maxX, maxY),
                new Point2D(minX, maxY)
            }
        };

        foreach (BendFeatureData bend in part.Bends)
        {
            var nextPolys = new List<List<Point2D>>();
            Point2D dir = bend.UnitDirection;
            Point2D normal = new(-dir.Y, dir.X);

            foreach (List<Point2D> poly in polygons)
            {
                // Only split polygon if bend midpoint lies near/inside polygon bbox
                (double pMinX, double pMaxX, double pMinY, double pMaxY) = ComputeBounds(poly);
                Point2D mid = bend.MidpointMm;
                bool overlapsPoly = mid.X >= pMinX - 2.0 && mid.X <= pMaxX + 2.0 &&
                                    mid.Y >= pMinY - 2.0 && mid.Y <= pMaxY + 2.0;

                if (!overlapsPoly)
                {
                    nextPolys.Add(poly);
                    continue;
                }

                (List<Point2D> pos, List<Point2D> neg) = SplitPolygonByLine(poly, bend.StartMm, normal);
                if (ComputePolygonArea(pos) > 4.0 && ComputePolygonArea(neg) > 4.0)
                {
                    nextPolys.Add(pos);
                    nextPolys.Add(neg);
                }
                else
                {
                    nextPolys.Add(poly);
                }
            }

            polygons = nextPolys;
        }

        for (int i = 0; i < polygons.Count; i++)
        {
            List<Point2D> poly = polygons[i];
            (double x0, double x1, double y0, double y1) = ComputeBounds(poly);
            plates.Add(new PlateNode
            {
                Id = i,
                AreaMm2 = ComputePolygonArea(poly),
                Centroid = ComputePolygonCentroid(poly),
                OutlinePolygon = poly,
                MinX = x0,
                MaxX = x1,
                MinY = y0,
                MaxY = y1
            });
        }

        return plates;
    }

    private static (int PlateA, int PlateB) InferAdjacentPlatesForBend(BendFeatureData bend, List<PlateNode> plates)
    {
        if (plates.Count < 2) return (plates.FirstOrDefault()?.Id ?? -1, -1);

        Point2D mid = bend.MidpointMm;
        Point2D dir = bend.UnitDirection;
        Point2D normal = new(-dir.Y, dir.X);

        int bestPos = -1;
        double bestPosDist = double.MaxValue;
        int bestNeg = -1;
        double bestNegDist = double.MaxValue;

        foreach (PlateNode p in plates)
        {
            double dx = p.Centroid.X - mid.X;
            double dy = p.Centroid.Y - mid.Y;
            double signedDist = dx * normal.X + dy * normal.Y;
            double alongDist = Math.Abs(dx * dir.X + dy * dir.Y);
            double metric = Math.Abs(signedDist) + alongDist * 0.35;

            if (signedDist >= 0 && metric < bestPosDist)
            {
                bestPosDist = metric;
                bestPos = p.Id;
            }
            else if (signedDist < 0 && metric < bestNegDist)
            {
                bestNegDist = metric;
                bestNeg = p.Id;
            }
        }

        if (bestPos >= 0 && bestNeg >= 0) return (bestPos, bestNeg);

        var twoClosest = plates
            .OrderBy(p => p.Centroid.DistanceTo(mid))
            .Take(2)
            .ToList();
        return twoClosest.Count == 2 ? (twoClosest[0].Id, twoClosest[1].Id) : (plates[0].Id, -1);
    }

    private static double EstimateFlangeLengthMm(
        PartBendAnalysis part,
        List<PlateNode> plates,
        BendFeatureData bend,
        List<int> subtreePlateIds,
        int movingPlateId)
    {
        Point2D dir = bend.UnitDirection;
        Point2D normal = new(-dir.Y, dir.X);

        double maxPerpDist = 0.0;

        // First try vertices of the moving plate(s)
        var targetIds = subtreePlateIds.Count > 0
            ? new HashSet<int>(subtreePlateIds)
            : (movingPlateId >= 0 ? new HashSet<int> { movingPlateId } : new HashSet<int>());

        foreach (PlateNode plate in plates)
        {
            if (!targetIds.Contains(plate.Id)) continue;
            if (plate.OutlinePolygon.Count > 0)
            {
                foreach (Point2D pt in plate.OutlinePolygon)
                {
                    double d = Math.Abs((pt.X - bend.StartMm.X) * normal.X + (pt.Y - bend.StartMm.Y) * normal.Y);
                    if (d > maxPerpDist) maxPerpDist = d;
                }
            }
            else
            {
                Point2D[] corners =
                {
                    new(plate.MinX, plate.MinY), new(plate.MaxX, plate.MinY),
                    new(plate.MaxX, plate.MaxY), new(plate.MinX, plate.MaxY)
                };
                foreach (Point2D pt in corners)
                {
                    double d = Math.Abs((pt.X - bend.StartMm.X) * normal.X + (pt.Y - bend.StartMm.Y) * normal.Y);
                    if (d > maxPerpDist) maxPerpDist = d;
                }
            }
        }

        if (maxPerpDist > 0.5) return maxPerpDist;

        // Fallback: distance from bend line to nearer flat-pattern bounding box edge
        double d1 = Math.Abs((part.FlatMinXMm - bend.MidpointMm.X) * normal.X + (part.FlatMinYMm - bend.MidpointMm.Y) * normal.Y);
        double d2 = Math.Abs((part.FlatMaxXMm - bend.MidpointMm.X) * normal.X + (part.FlatMaxYMm - bend.MidpointMm.Y) * normal.Y);
        double d3 = Math.Abs((part.FlatMinXMm - bend.MidpointMm.X) * normal.X + (part.FlatMaxYMm - bend.MidpointMm.Y) * normal.Y);
        double d4 = Math.Abs((part.FlatMaxXMm - bend.MidpointMm.X) * normal.X + (part.FlatMinYMm - bend.MidpointMm.Y) * normal.Y);
        double posMax = 0, negMax = 0;
        Point2D[] bboxPts =
        {
            new(part.FlatMinXMm, part.FlatMinYMm), new(part.FlatMaxXMm, part.FlatMinYMm),
            new(part.FlatMaxXMm, part.FlatMaxYMm), new(part.FlatMinXMm, part.FlatMaxYMm)
        };
        foreach (Point2D pt in bboxPts)
        {
            double s = (pt.X - bend.MidpointMm.X) * normal.X + (pt.Y - bend.MidpointMm.Y) * normal.Y;
            if (s > posMax) posMax = s;
            if (-s > negMax) negMax = -s;
        }
        _ = d1 + d2 + d3 + d4;
        return Math.Min(posMax, negMax);
    }

    // -------------------------------------------------------------------------
    // Collinear Grouping & Sequence Optimization
    // -------------------------------------------------------------------------

    private sealed class BendGroup
    {
        public int GroupId { get; init; }
        public List<PredictedBendStep> Members { get; } = new();
        public int MaxDepth => Members.Max(m => m.TreeDepth);
        public BendDirection Direction => Members[0].Bend.Direction;
        public Point2D AxisDir => Members[0].Bend.UnitDirection;
        public double TotalBendLengthMm => Members.Sum(m => m.Bend.LengthMm);
        public double MinFlangeLengthMm => Members.Min(m => m.FlangeLengthMm);
        public bool HasHem => Members.Any(m => m.Bend.IsHem);
        public bool HasAcute => Members.Any(m => m.Bend.IsAcute);
        public double TotalTonnage => Members.Sum(m => m.EstimatedTonnageMetricTons);
        public string Reason { get; set; } = "";
    }

    private static List<BendGroup> GroupBends(
        List<PredictedBendStep> steps,
        double thicknessMm,
        bool groupCollinear)
    {
        var groups = new List<BendGroup>();
        double lineTol = Math.Max(1.5, thicknessMm * 0.6);

        if (!groupCollinear)
        {
            for (int i = 0; i < steps.Count; i++)
            {
                var g = new BendGroup { GroupId = i };
                g.Members.Add(steps[i]);
                groups.Add(g);
            }
            return groups;
        }

        var assigned = new bool[steps.Count];
        int groupId = 0;

        for (int i = 0; i < steps.Count; i++)
        {
            if (assigned[i]) continue;
            assigned[i] = true;

            var grp = new BendGroup { GroupId = groupId++ };
            grp.Members.Add(steps[i]);
            BendFeatureData b1 = steps[i].Bend;

            for (int j = i + 1; j < steps.Count; j++)
            {
                if (assigned[j]) continue;
                if (steps[j].TreeDepth != steps[i].TreeDepth) continue;

                BendFeatureData b2 = steps[j].Bend;
                if (b1.Direction != b2.Direction) continue;
                if (Math.Abs(b1.AngleDeg - b2.AngleDeg) > 1.0) continue;
                if (Math.Abs(b1.InnerRadiusMm - b2.InnerRadiusMm) > 0.5) continue;

                if (AreCollinear(b1, b2, lineTol))
                {
                    assigned[j] = true;
                    grp.Members.Add(steps[j]);
                }
            }

            groups.Add(grp);
        }

        return groups;
    }

    public static bool AreCollinear(BendFeatureData a, BendFeatureData b, double lineTolMm = 1.5)
    {
        Point2D da = a.UnitDirection;
        Point2D db = b.UnitDirection;
        double dot = Math.Abs(da.X * db.X + da.Y * db.Y);
        if (dot < 0.9985) return false; // > ~3 degrees apart

        Point2D normal = new(-da.Y, da.X);
        double distStart = Math.Abs((b.StartMm.X - a.StartMm.X) * normal.X + (b.StartMm.Y - a.StartMm.Y) * normal.Y);
        double distEnd = Math.Abs((b.EndMm.X - a.StartMm.X) * normal.X + (b.EndMm.Y - a.StartMm.Y) * normal.Y);
        return distStart <= lineTolMm && distEnd <= lineTolMm;
    }

    private static Dictionary<int, int> ComputePerpendicularInteractionCounts(List<BendGroup> groups)
    {
        var counts = new Dictionary<int, int>();
        foreach (BendGroup g in groups)
        {
            int perp = 0;
            foreach (BendGroup other in groups)
            {
                if (other.GroupId == g.GroupId) continue;
                double dot = Math.Abs(g.AxisDir.X * other.AxisDir.X + g.AxisDir.Y * other.AxisDir.Y);
                if (dot < 0.35) perp++;
            }
            counts[g.GroupId] = perp;
        }
        return counts;
    }

    private static List<BendGroup> OptimizeGroupSequence(
        List<BendGroup> allGroups,
        Dictionary<int, int> perpCounts,
        BendSequenceSettings settings)
    {
        var remaining = new List<BendGroup>(allGroups);
        var ordered = new List<BendGroup>(allGroups.Count);

        // Map plateId -> BendGroup that bends that plate (so we enforce child-before-parent when outside-in is enabled)
        var plateToGroup = new Dictionary<int, int>();
        foreach (BendGroup g in allGroups)
        {
            foreach (PredictedBendStep m in g.Members)
            {
                if (m.MovingPlateId >= 0)
                {
                    plateToGroup[m.MovingPlateId] = g.GroupId;
                }
            }
        }

        BendDirection? currentDir = null;
        Point2D? currentAxis = null;

        while (remaining.Count > 0)
        {
            // Determine eligible candidates (when PrioritizeOuterFlangesFirst is true, a group cannot run while any
            // child bend attached to its MovingPlateId is still unbent)
            List<BendGroup> eligible;
            if (settings.PrioritizeOuterFlangesFirst)
            {
                var remainingIds = new HashSet<int>(remaining.Select(r => r.GroupId));
                eligible = remaining.Where(cand =>
                {
                    var movingPlates = new HashSet<int>(cand.Members.Where(m => m.MovingPlateId >= 0).Select(m => m.MovingPlateId));
                    bool hasUnbentChild = remaining.Any(other =>
                        other.GroupId != cand.GroupId &&
                        other.Members.Any(om => movingPlates.Contains(om.ParentPlateId)));
                    return !hasUnbentChild;
                }).ToList();

                if (eligible.Count == 0) eligible = remaining;
            }
            else
            {
                eligible = remaining;
            }

            // Pick the maximum depth among eligible groups first (strict outside-in tiering)
            int maxEligibleDepth = eligible.Max(g => g.MaxDepth);
            List<BendGroup> tierCandidates = settings.PrioritizeOuterFlangesFirst
                ? eligible.Where(g => g.MaxDepth == maxEligibleDepth).ToList()
                : eligible;

            // Score each candidate in the active tier (higher score = bend earlier)
            BendGroup best = tierCandidates[0];
            double bestScore = double.NegativeInfinity;
            string bestReason = "";

            // Precompute how many bends in this tier share each direction (helps pick optimal starting direction to minimize flips)
            int upCount = tierCandidates.Count(c => c.Direction == BendDirection.Up);
            int downCount = tierCandidates.Count - upCount;

            foreach (BendGroup cand in tierCandidates)
            {
                double score = 0.0;
                var reasons = new List<string>();

                if (cand.MaxDepth > 1)
                {
                    score += cand.MaxDepth * 100.0;
                    reasons.Add($"Outer return flange (depth {cand.MaxDepth})");
                }

                // 1. Hems and acute bends first (before adjacent walls restrict tooling)
                if (cand.HasHem)
                {
                    score += 80.0;
                    reasons.Add("Hem bend first");
                }
                else if (cand.HasAcute)
                {
                    score += 45.0;
                    reasons.Add("Acute bend clearance");
                }

                // 2. Part-flip minimization (strong bonus to keep same UP/DOWN orientation)
                if (settings.MinimizePartFlips)
                {
                    if (currentDir.HasValue)
                    {
                        if (cand.Direction == currentDir.Value)
                        {
                            score += 55.0;
                            reasons.Add("Minimizes part flip");
                        }
                        else
                        {
                            score -= 20.0;
                        }
                    }
                    else
                    {
                        // First bend overall: prefer starting with UP (or minority direction if all deeper bends align)
                        if (cand.Direction == BendDirection.Up) score += 6.0;
                        if ((cand.Direction == BendDirection.Up && upCount >= downCount) ||
                            (cand.Direction == BendDirection.Down && downCount > upCount))
                        {
                            score += 4.0;
                        }
                    }
                }

                // 3. Parallel pair continuation (finish opposing walls of a box/U-channel together before switching 90°)
                if (currentAxis.HasValue)
                {
                    double dot = Math.Abs(cand.AxisDir.X * currentAxis.Value.X + cand.AxisDir.Y * currentAxis.Value.Y);
                    if (dot > 0.92 && (!currentDir.HasValue || cand.Direction == currentDir.Value))
                    {
                        score += 28.0;
                        reasons.Add("Completes parallel flange pair");
                    }
                }

                // 4. Box / tray strategy: bend shorter-bend-line / shorter-flange pair before longer enclosing walls
                int perp = perpCounts.TryGetValue(cand.GroupId, out int pc) ? pc : 0;
                if (perp >= 2)
                {
                    // Shorter bend line gets slightly higher score so shorter side walls bend first,
                    // leaving wider punch opening for longer closing walls (or vice-versa for narrow trays)
                    double lenTerm = 15.0 / (1.0 + cand.TotalBendLengthMm / 100.0);
                    score += lenTerm;
                    reasons.Add("Box/enclosure clearance");
                }

                // 5. Shorter flange first (better backgauge stability on large remaining flat blank)
                double flangeTerm = 22.0 / (1.0 + Math.Max(1.0, cand.MinFlangeLengthMm) / 40.0);
                score += flangeTerm;

                // 6. Collinear group bonus (efficient multi-tab hit)
                if (cand.Members.Count > 1)
                {
                    score += 5.0;
                    reasons.Add($"{cand.Members.Count} collinear bends grouped");
                }

                // Deterministic tie-breaker by geometric position (left-to-right, bottom-to-top)
                Point2D mid = cand.Members[0].Bend.MidpointMm;
                score -= (mid.X * 1e-5 + mid.Y * 1e-6);

                if (score > bestScore)
                {
                    bestScore = score;
                    best = cand;
                    bestReason = reasons.Count > 0 ? string.Join("; ", reasons) : "Shortest flange / backgauge stability";
                }
            }

            best.Reason = bestReason;
            ordered.Add(best);
            remaining.Remove(best);
            currentDir = best.Direction;
            currentAxis = best.AxisDir;
        }

        return ordered;
    }

    private static void CheckDepthOrderViolations(BendSequencePlan plan)
    {
        // Map movingPlateId -> stepNumber when it is bent
        var plateStep = new Dictionary<int, int>();
        foreach (PredictedBendStep s in plan.Steps)
        {
            if (s.MovingPlateId >= 0)
            {
                plateStep[s.MovingPlateId] = s.StepNumber;
            }
        }

        foreach (PredictedBendStep s in plan.Steps)
        {
            if (s.ParentPlateId >= 0 && plateStep.TryGetValue(s.ParentPlateId, out int parentStep))
            {
                if (parentStep < s.StepNumber)
                {
                    plan.Warnings.Add(new BendWarning
                    {
                        Severity = BendWarningSeverity.Critical,
                        Code = "INSIDE_OUT_ORDER",
                        BendId = s.BendId,
                        Message = $"Step {s.StepNumber} ({s.BendId}) is an outer return flange bent AFTER its parent flange (Step {parentStep}) — high collision risk!"
                    });
                }
            }
        }
    }

    // -------------------------------------------------------------------------
    // 3D Kinematic Fold Simulator (Rodrigues Rotation)
    // -------------------------------------------------------------------------

    private static FoldStage3D BuildFlatStage(PartBendAnalysis part)
    {
        var stage = new FoldStage3D
        {
            StageIndex = 0,
            StageTitle = "Stage 0: Flat Laser Blank"
        };

        List<PlateNode> plates = part.Plates.Count > 0 ? part.Plates : SynthesizePlatesFromBends(part);
        foreach (PlateNode p in plates)
        {
            List<Point2D> poly = p.OutlinePolygon.Count >= 3
                ? p.OutlinePolygon
                : new List<Point2D>
                {
                    new(p.MinX, p.MinY), new(p.MaxX, p.MinY),
                    new(p.MaxX, p.MaxY), new(p.MinX, p.MaxY)
                };
            stage.PlatePolygons3D[p.Id] = poly.Select(pt => new Point3D(pt.X, pt.Y, 0.0)).ToList();
        }

        for (int i = 0; i < part.Bends.Count; i++)
        {
            BendFeatureData b = part.Bends[i];
            stage.BendLines3D[i] = (
                new Point3D(b.StartMm.X, b.StartMm.Y, 0.0),
                new Point3D(b.EndMm.X, b.EndMm.Y, 0.0));
        }

        return stage;
    }

    private static List<FoldStage3D> SimulateFoldStages3D(
        BendSequencePlan plan,
        List<PlateNode> plates,
        BendSequenceSettings settings)
    {
        var stages = new List<FoldStage3D>();

        // Build child map from plan.Steps
        var childrenOfPlate = new Dictionary<int, List<int>>();
        foreach (PredictedBendStep step in plan.Steps)
        {
            step.HasGeometricPunchCollision = false;
            if (step.ParentPlateId >= 0 && step.MovingPlateId >= 0)
            {
                if (!childrenOfPlate.TryGetValue(step.ParentPlateId, out var list))
                {
                    list = new List<int>();
                    childrenOfPlate[step.ParentPlateId] = list;
                }
                if (!list.Contains(step.MovingPlateId))
                {
                    list.Add(step.MovingPlateId);
                }
            }
        }

        // Mutable 3D state of all plate polygons and bend line endpoints
        var currentPlates = new Dictionary<int, List<Point3D>>();
        var plateCenters = new Dictionary<int, Point3D>();
        foreach (PlateNode p in plates)
        {
            List<Point2D> poly2D = p.OutlinePolygon.Count >= 3
                ? p.OutlinePolygon
                : new List<Point2D>
                {
                    new(p.MinX, p.MinY), new(p.MaxX, p.MinY),
                    new(p.MaxX, p.MaxY), new(p.MinX, p.MaxY)
                };
            currentPlates[p.Id] = poly2D.Select(pt => new Point3D(pt.X, pt.Y, 0.0)).ToList();
            plateCenters[p.Id] = new Point3D(p.Centroid.X, p.Centroid.Y, 0.0);
        }

        var currentBendLines = new Dictionary<int, (Point3D Start, Point3D End)>();
        for (int i = 0; i < plan.Steps.Count; i++)
        {
            BendFeatureData b = plan.Steps[i].Bend;
            currentBendLines[i] = (
                new Point3D(b.StartMm.X, b.StartMm.Y, 0.0),
                new Point3D(b.EndMm.X, b.EndMm.Y, 0.0));
        }

        // Stage 0: Flat blank
        stages.Add(CloneStage(0, "Stage 0: Flat Laser Blank", new List<int>(), currentPlates, currentBendLines));

        var stepGroups = plan.Steps
            .Select((step, idx) => (Step: step, FlatIdx: idx))
            .GroupBy(x => x.Step.StepNumber)
            .OrderBy(g => g.Key)
            .ToList();

        foreach (var grp in stepGroups)
        {
            var activeFlatIndices = grp.Select(x => x.FlatIdx).ToList();
            var stepList = grp.Select(x => x.Step).ToList();

            foreach (var item in grp)
            {
                PredictedBendStep step = item.Step;
                if (step.MovingPlateId < 0) continue;

                var movingSubtree = new List<int>();
                CollectSubtree(step.MovingPlateId, childrenOfPlate, movingSubtree);
                var movingSet = new HashSet<int>(movingSubtree);

                (Point3D axisStart, Point3D axisEnd) = currentBendLines[item.FlatIdx];
                Point3D axisVec = axisEnd - axisStart;
                double axisLen = axisVec.Length;
                Point3D axisDir = axisVec.Normalized();

                // Determine consistent local plate normal and rotation sign so UP folds toward local +normal and DOWN toward -normal
                Point3D parentNormal = EstimatePlateNormal(currentPlates, step.ParentPlateId);

                // --- 3D Geometric Punch / Die Envelope Collision Check BEFORE executing bend ---
                if (axisLen > 1.0 && DetectPunchEnvelopeCollision(
                    currentPlates,
                    step.ParentPlateId,
                    movingSet,
                    axisStart,
                    axisDir,
                    axisLen,
                    parentNormal,
                    step.Bend.Direction,
                    step.RecommendedVDieMm,
                    settings.PunchClearanceHeightMm))
                {
                    step.HasGeometricPunchCollision = true;
                    step.HasClearanceRisk = true;
                    if (!step.OperatorNote.Contains("collision", StringComparison.OrdinalIgnoreCase))
                    {
                        step.OperatorNote = string.IsNullOrEmpty(step.OperatorNote)
                            ? "Punch collision risk — use gooseneck/reorder"
                            : $"{step.OperatorNote}; Punch collision risk";
                    }
                    plan.Warnings.Add(new BendWarning
                    {
                        Severity = BendWarningSeverity.Critical,
                        Code = "PUNCH_COLLISION",
                        BendId = step.BendId,
                        Message = $"Step {step.StepNumber} ({step.BendId}): 3D simulation detected an already-folded flange overhanging the punch corridor — verify gooseneck punch or reorder!"
                    });
                }

                Point3D movingCenter = plateCenters.TryGetValue(step.MovingPlateId, out var mc)
                    ? mc
                    : axisStart;
                Point3D toMoving = movingCenter - axisStart;
                // Cross(axisDir, toMoving) aligns with +parentNormal or -parentNormal
                double handedness = Point3D.Dot(Point3D.Cross(axisDir, toMoving), parentNormal);
                double angleRad = step.Bend.AngleDeg * Math.PI / 180.0;
                double sign = handedness >= 0 ? 1.0 : -1.0;
                if (step.Bend.Direction == BendDirection.Down) sign = -sign;

                double signedAngle = sign * angleRad;

                // Rotate all plates in movingSubtree around (axisStart, axisDir)
                foreach (int pid in movingSet)
                {
                    if (currentPlates.TryGetValue(pid, out var poly))
                    {
                        for (int k = 0; k < poly.Count; k++)
                        {
                            poly[k] = RotatePointAroundAxis(poly[k], axisStart, axisDir, signedAngle);
                        }
                    }
                    if (plateCenters.TryGetValue(pid, out var c))
                    {
                        plateCenters[pid] = RotatePointAroundAxis(c, axisStart, axisDir, signedAngle);
                    }
                }

                // Also rotate bend lines whose parent & moving plates belong to movingSubtree
                for (int bi = 0; bi < plan.Steps.Count; bi++)
                {
                    if (bi == item.FlatIdx) continue;
                    PredictedBendStep other = plan.Steps[bi];
                    if (movingSet.Contains(other.ParentPlateId) && movingSet.Contains(other.MovingPlateId))
                    {
                        (Point3D s0, Point3D e0) = currentBendLines[bi];
                        currentBendLines[bi] = (
                            RotatePointAroundAxis(s0, axisStart, axisDir, signedAngle),
                            RotatePointAroundAxis(e0, axisStart, axisDir, signedAngle));
                    }
                }
            }

            string ids = string.Join("+", stepList.Select(s => s.BendId));
            string dirLabel = stepList[0].Bend.Direction == BendDirection.Up ? "UP" : "DOWN";
            string title = string.Format(
                CultureInfo.InvariantCulture,
                "Step {0}: {1} ({2} {3:0.#}° | V{4:0.#} | {5:0.#}t)",
                grp.Key,
                ids,
                dirLabel,
                stepList[0].Bend.AngleDeg,
                stepList[0].RecommendedVDieMm,
                stepList.Sum(s => s.EstimatedTonnageMetricTons));

            stages.Add(CloneStage(grp.Key, title, activeFlatIndices, currentPlates, currentBendLines));
        }

        return stages;
    }

    /// <summary>
    /// Checks whether any already-folded rigid plate (excluding the bend's parent and moving subtree)
    /// overhangs into the vertical punch descent corridor above the active bend centerline.
    /// </summary>
    private static bool DetectPunchEnvelopeCollision(
        Dictionary<int, List<Point3D>> currentPlates,
        int parentPlateId,
        HashSet<int> movingSubtree,
        Point3D axisStart,
        Point3D axisDir,
        double axisLen,
        Point3D parentNormal,
        BendDirection direction,
        double vDieMm,
        double punchHeightMm)
    {
        // Punch descends along -punchUp (so plates located at positive height along punchUp obstruct the punch)
        Point3D punchUp = direction == BendDirection.Up ? parentNormal : (parentNormal * -1.0);
        Point3D perpDir = Point3D.Cross(punchUp, axisDir).Normalized();

        double corridorHalfWidth = Math.Max(7.0, vDieMm * 0.55);
        double minOverhangHeight = 4.0;
        double maxOverhangHeight = Math.Max(40.0, punchHeightMm);

        foreach (var kvp in currentPlates)
        {
            if (kvp.Key == parentPlateId || movingSubtree.Contains(kvp.Key)) continue;
            List<Point3D> poly = kvp.Value;
            if (poly.Count < 3) continue;

            // Check exact closest point along every polygon edge to the punch plane (v = 0),
            // so wide overhanging flanges that span completely across the punch corridor are always caught!
            for (int i = 0; i < poly.Count; i++)
            {
                Point3D a = poly[i];
                Point3D b = poly[(i + 1) % poly.Count];

                if (PointInsidePunchCorridor(a, axisStart, axisDir, axisLen, perpDir, punchUp, corridorHalfWidth, minOverhangHeight, maxOverhangHeight) ||
                    PointInsidePunchCorridor(b, axisStart, axisDir, axisLen, perpDir, punchUp, corridorHalfWidth, minOverhangHeight, maxOverhangHeight))
                {
                    return true;
                }

                double va = Point3D.Dot(a - axisStart, perpDir);
                double vb = Point3D.Dot(b - axisStart, perpDir);
                double dv = vb - va;
                if (Math.Abs(dv) > 1e-6)
                {
                    double t = Math.Clamp(-va / dv, 0.0, 1.0);
                    Point3D closest = a + (b - a) * t;
                    if (PointInsidePunchCorridor(closest, axisStart, axisDir, axisLen, perpDir, punchUp, corridorHalfWidth, minOverhangHeight, maxOverhangHeight))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool PointInsidePunchCorridor(
        Point3D pt,
        Point3D axisStart,
        Point3D axisDir,
        double axisLen,
        Point3D perpDir,
        Point3D punchUp,
        double corridorHalfWidth,
        double minHeight,
        double maxHeight)
    {
        Point3D rel = pt - axisStart;
        double u = Point3D.Dot(rel, axisDir);
        if (u < -2.0 || u > axisLen + 2.0) return false;

        double v = Math.Abs(Point3D.Dot(rel, perpDir));
        if (v > corridorHalfWidth) return false;

        double h = Point3D.Dot(rel, punchUp);
        return h > minHeight && h < maxHeight;
    }

    private static Point3D EstimatePlateNormal(Dictionary<int, List<Point3D>> currentPlates, int plateId)
    {
        if (plateId >= 0 && currentPlates.TryGetValue(plateId, out var poly) && poly.Count >= 3)
        {
            Point3D p0 = poly[0];
            for (int i = 1; i < poly.Count - 1; i++)
            {
                Point3D n = Point3D.Cross(poly[i] - p0, poly[i + 1] - p0);
                if (n.Length > 1e-6)
                {
                    Point3D unit = n.Normalized();
                    return unit;
                }
            }
        }
        return new Point3D(0, 0, 1);
    }

    /// <summary>
    /// Rotates a 3D point around an arbitrary axis (origin, unitAxis) by angleRad using Rodrigues' rotation formula.
    /// </summary>
    public static Point3D RotatePointAroundAxis(Point3D point, Point3D axisOrigin, Point3D unitAxis, double angleRad)
    {
        Point3D v = point - axisOrigin;
        double cosA = Math.Cos(angleRad);
        double sinA = Math.Sin(angleRad);
        Point3D cross = Point3D.Cross(unitAxis, v);
        double dot = Point3D.Dot(unitAxis, v);

        Point3D rotated = v * cosA + cross * sinA + unitAxis * (dot * (1.0 - cosA));
        return axisOrigin + rotated;
    }

    private static FoldStage3D CloneStage(
        int stageIdx,
        string title,
        List<int> activeStepIndices,
        Dictionary<int, List<Point3D>> plates,
        Dictionary<int, (Point3D Start, Point3D End)> bendLines)
    {
        var stage = new FoldStage3D
        {
            StageIndex = stageIdx,
            StageTitle = title
        };
        stage.ActiveStepIndices.AddRange(activeStepIndices);

        foreach (var kvp in plates)
        {
            stage.PlatePolygons3D[kvp.Key] = new List<Point3D>(kvp.Value);
        }
        foreach (var kvp in bendLines)
        {
            stage.BendLines3D[kvp.Key] = kvp.Value;
        }
        return stage;
    }

    // -------------------------------------------------------------------------
    // 2D Polygon Helpers
    // -------------------------------------------------------------------------

    private static (List<Point2D> Pos, List<Point2D> Neg) SplitPolygonByLine(
        List<Point2D> poly,
        Point2D lineOrigin,
        Point2D lineNormal)
    {
        var pos = new List<Point2D>();
        var neg = new List<Point2D>();
        if (poly.Count < 3) return (pos, neg);

        double SignedDist(Point2D p) => (p.X - lineOrigin.X) * lineNormal.X + (p.Y - lineOrigin.Y) * lineNormal.Y;

        for (int i = 0; i < poly.Count; i++)
        {
            Point2D a = poly[i];
            Point2D b = poly[(i + 1) % poly.Count];
            double da = SignedDist(a);
            double db = SignedDist(b);

            if (da >= -1e-6) pos.Add(a);
            if (da <= 1e-6) neg.Add(a);

            if ((da > 1e-6 && db < -1e-6) || (da < -1e-6 && db > 1e-6))
            {
                double t = da / (da - db);
                var inter = new Point2D(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y));
                pos.Add(inter);
                neg.Add(inter);
            }
        }

        return (pos, neg);
    }

    private static (double MinX, double MaxX, double MinY, double MaxY) ComputeBounds(List<Point2D> poly)
    {
        if (poly.Count == 0) return (0, 0, 0, 0);
        double minX = double.MaxValue, maxX = double.MinValue;
        double minY = double.MaxValue, maxY = double.MinValue;
        foreach (Point2D p in poly)
        {
            if (p.X < minX) minX = p.X;
            if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
        }
        return (minX, maxX, minY, maxY);
    }

    private static double ComputePolygonArea(List<Point2D> poly)
    {
        if (poly.Count < 3) return 0.0;
        double sum = 0.0;
        for (int i = 0; i < poly.Count; i++)
        {
            Point2D a = poly[i];
            Point2D b = poly[(i + 1) % poly.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(sum) * 0.5;
    }

    private static Point2D ComputePolygonCentroid(List<Point2D> poly)
    {
        if (poly.Count == 0) return new Point2D(0, 0);
        double sx = 0, sy = 0;
        foreach (Point2D p in poly)
        {
            sx += p.X;
            sy += p.Y;
        }
        return new Point2D(sx / poly.Count, sy / poly.Count);
    }
}
