using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace SheetMetalBendSequenceAddin;

/// <summary>
/// Interactive double-buffered GDI+ Sheet Metal Bend Sequence Preview control (styled in Barlow).
/// Supports:
/// - 2D Flat Pattern mode: zoom/pan, UP/DOWN color-coded bend lines, numbered sequence badges, hole outlines, active step highlight.
/// - 3D Fold Simulation mode: interactive rotatable 3D shaded step-by-step folding animation from Stage 0 (flat) to Stage N (formed).
/// </summary>
public sealed class BendPreviewControl : UserControl
{
    private BendSequencePlan? _plan;
    private int _currentStage;
    private int _highlightedStepNumber = -1;
    private bool _is3DMode;

    // 2D viewport state
    private float _zoom2D = 1.0f;
    private PointF _pan2D = PointF.Empty;

    // 3D viewport state (orbit angles in radians)
    private double _yaw3D = 0.65;
    private double _pitch3D = 0.55;
    private float _zoom3D = 1.0f;

    private bool _isDragging;
    private Point _lastMouse;
    private Point _mouseDownPoint;
    private readonly List<(int StepNumber, PointF Start, PointF End, PointF BadgeCenter)> _last2DBendHitTargets = new();

    private readonly Panel _canvas;
    private readonly Button _btn2D;
    private readonly Button _btn3D;
    private readonly Button _btnFit;
    private readonly Button _btnFirst;
    private readonly Button _btnPrev;
    private readonly Button _btnPlay;
    private readonly Button _btnNext;
    private readonly Button _btnLast;
    private readonly Label _lblStageInfo;
    private readonly System.Windows.Forms.Timer _playTimer;

    public event Action<int>? StageChanged;
    public event Action<int>? BendClicked;

    public BendPreviewControl()
    {
        Font = new Font("Barlow", 9f);
        BackColor = Color.FromArgb(24, 28, 36);

        // Top Toolbar
        var topBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 36,
            BackColor = Color.FromArgb(34, 39, 49),
            Padding = new Padding(6, 4, 6, 4)
        };

        _btn2D = CreateBarButton("2D Flat", 6, 68);
        _btn3D = CreateBarButton("3D Fold Sim", 78, 86);
        _btnFit = CreateBarButton("Fit View", 170, 68);

        _btnFirst = CreateBarButton("|<", 252, 32);
        _btnPrev = CreateBarButton("<", 287, 30);
        _btnPlay = CreateBarButton("Play", 320, 50);
        _btnNext = CreateBarButton(">", 373, 30);
        _btnLast = CreateBarButton(">|", 406, 32);

        _btn2D.Click += (_, _) => SetViewMode(is3D: false);
        _btn3D.Click += (_, _) => SetViewMode(is3D: true);
        _btnFit.Click += (_, _) => ResetCamera();
        _btnFirst.Click += (_, _) => SetStage(0);
        _btnPrev.Click += (_, _) => SetStage(_currentStage - 1);
        _btnNext.Click += (_, _) => SetStage(_currentStage + 1);
        _btnLast.Click += (_, _) => SetStage(MaxStageIndex);
        _btnPlay.Click += (_, _) => TogglePlayback();

        topBar.Controls.AddRange(new Control[]
        {
            _btn2D, _btn3D, _btnFit, _btnFirst, _btnPrev, _btnPlay, _btnNext, _btnLast
        });

        // Bottom Stage Status Banner
        var bottomBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 32,
            BackColor = Color.FromArgb(30, 35, 44),
            Padding = new Padding(8, 5, 8, 5)
        };

        _lblStageInfo = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(230, 238, 248),
            Font = new Font("Barlow", 9f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            Text = "Stage 0: Flat Laser Blank"
        };
        bottomBar.Controls.Add(_lblStageInfo);

        // Main Drawing Canvas
        _canvas = new DoubleBufferedCanvas
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(22, 26, 34),
            Cursor = Cursors.Hand
        };
        _canvas.Paint += OnCanvasPaint;
        _canvas.MouseDown += OnCanvasMouseDown;
        _canvas.MouseMove += OnCanvasMouseMove;
        _canvas.MouseUp += OnCanvasMouseUp;
        _canvas.MouseWheel += OnCanvasMouseWheel;

        Controls.Add(_canvas);
        Controls.Add(topBar);
        Controls.Add(bottomBar);

        _playTimer = new System.Windows.Forms.Timer { Interval = 1100 };
        _playTimer.Tick += (_, _) =>
        {
            if (_plan is null || MaxStageIndex <= 0)
            {
                StopPlayback();
                return;
            }
            int next = _currentStage >= MaxStageIndex ? 0 : _currentStage + 1;
            SetStage(next);
        };

        UpdateModeButtons();
    }

    private int MaxStageIndex => _plan is null || _plan.SimulationStages.Count == 0
        ? 0
        : _plan.SimulationStages.Count - 1;

    public void LoadPlan(BendSequencePlan plan, bool preserveStage = false)
    {
        _plan = plan;
        if (!preserveStage)
        {
            _currentStage = _is3DMode ? MaxStageIndex : 0;
            ResetCamera();
        }
        else
        {
            _currentStage = Math.Clamp(_currentStage, 0, MaxStageIndex);
        }
        UpdateStageLabel();
        _canvas.Invalidate();
    }

    public void HighlightStep(int stepNumber)
    {
        _highlightedStepNumber = stepNumber;
        if (_plan is not null && stepNumber >= 0 && stepNumber <= MaxStageIndex)
        {
            _currentStage = stepNumber;
            UpdateStageLabel();
        }
        _canvas.Invalidate();
    }

    public void SetViewMode(bool is3D)
    {
        _is3DMode = is3D;
        UpdateModeButtons();
        _canvas.Invalidate();
    }

    public void SetStage(int stageIndex)
    {
        _currentStage = Math.Clamp(stageIndex, 0, MaxStageIndex);
        _highlightedStepNumber = _currentStage > 0 ? _currentStage : -1;
        UpdateStageLabel();
        StageChanged?.Invoke(_currentStage);
        _canvas.Invalidate();
    }

    private void TogglePlayback()
    {
        if (_playTimer.Enabled)
        {
            StopPlayback();
        }
        else
        {
            if (!_is3DMode) SetViewMode(true);
            _playTimer.Start();
            _btnPlay.Text = "Stop";
        }
    }

    private void StopPlayback()
    {
        _playTimer.Stop();
        _btnPlay.Text = "Play";
    }

    private void ResetCamera()
    {
        _zoom2D = 1.0f;
        _pan2D = PointF.Empty;
        _zoom3D = 1.0f;
        _yaw3D = 0.65;
        _pitch3D = 0.55;
        _canvas.Invalidate();
    }

    private void UpdateModeButtons()
    {
        _btn2D.BackColor = !_is3DMode ? Color.FromArgb(46, 128, 212) : Color.FromArgb(52, 59, 72);
        _btn3D.BackColor = _is3DMode ? Color.FromArgb(46, 128, 212) : Color.FromArgb(52, 59, 72);
    }

    private void UpdateStageLabel()
    {
        if (_plan is null || _plan.SimulationStages.Count == 0)
        {
            _lblStageInfo.Text = "No sheet metal geometry loaded.";
            return;
        }

        int idx = Math.Clamp(_currentStage, 0, _plan.SimulationStages.Count - 1);
        FoldStage3D st = _plan.SimulationStages[idx];
        _lblStageInfo.Text = $"{st.StageTitle}   [{idx}/{MaxStageIndex}]";
    }

    private static Button CreateBarButton(string text, int left, int width) => new()
    {
        Text = text,
        Location = new Point(left, 5),
        Size = new Size(width, 26),
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.FromArgb(52, 59, 72),
        ForeColor = Color.White,
        Font = new Font("Barlow", 8.5f, FontStyle.Bold),
        Cursor = Cursors.Hand
    };

    private void OnCanvasMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Middle)
        {
            _isDragging = true;
            _lastMouse = e.Location;
            _mouseDownPoint = e.Location;
            _canvas.Focus();
        }
    }

    private void OnCanvasMouseUp(object? sender, MouseEventArgs e)
    {
        _isDragging = false;
        if (e.Button == MouseButtons.Left && !_is3DMode && _last2DBendHitTargets.Count > 0)
        {
            int moveDist = Math.Abs(e.X - _mouseDownPoint.X) + Math.Abs(e.Y - _mouseDownPoint.Y);
            if (moveDist <= 5)
            {
                int hitStep = HitTest2DBend(e.Location);
                if (hitStep > 0)
                {
                    HighlightStep(hitStep);
                    BendClicked?.Invoke(hitStep);
                }
            }
        }
    }

    private int HitTest2DBend(Point pt)
    {
        int bestStep = -1;
        float bestDist = 18f;
        foreach (var t in _last2DBendHitTargets)
        {
            float dBadge = (float)double.Hypot(pt.X - t.BadgeCenter.X, pt.Y - t.BadgeCenter.Y);
            if (dBadge < bestDist)
            {
                bestDist = dBadge;
                bestStep = t.StepNumber;
            }
            float dSeg = DistancePointToSegment(pt, t.Start, t.End);
            if (dSeg < bestDist)
            {
                bestDist = dSeg;
                bestStep = t.StepNumber;
            }
        }
        return bestStep;
    }

    private static float DistancePointToSegment(PointF p, PointF a, PointF b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y;
        float lenSq = dx * dx + dy * dy;
        if (lenSq < 1e-4f) return (float)double.Hypot(p.X - a.X, p.Y - a.Y);
        float t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq, 0f, 1f);
        float px = a.X + t * dx, py = a.Y + t * dy;
        return (float)double.Hypot(p.X - px, p.Y - py);
    }

    private void OnCanvasMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_isDragging) return;
        int dx = e.X - _lastMouse.X;
        int dy = e.Y - _lastMouse.Y;
        _lastMouse = e.Location;

        if (_is3DMode)
        {
            _yaw3D += dx * 0.01;
            _pitch3D = Math.Clamp(_pitch3D + dy * 0.01, -1.45, 1.45);
        }
        else
        {
            _pan2D = new PointF(_pan2D.X + dx, _pan2D.Y + dy);
        }
        _canvas.Invalidate();
    }

    private void OnCanvasMouseWheel(object? sender, MouseEventArgs e)
    {
        float factor = e.Delta > 0 ? 1.15f : 0.87f;
        if (_is3DMode)
        {
            _zoom3D = Math.Clamp(_zoom3D * factor, 0.35f, 5.0f);
        }
        else
        {
            _zoom2D = Math.Clamp(_zoom2D * factor, 0.35f, 8.0f);
        }
        _canvas.Invalidate();
    }

    private void OnCanvasPaint(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        DrawSubtleGrid(g, _canvas.ClientRectangle);

        if (_plan is null)
        {
            using var f = new Font("Barlow", 11f);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("Open a Sheet Metal part to preview bend sequence.", f, Brushes.LightGray, _canvas.ClientRectangle, sf);
            return;
        }

        if (_is3DMode)
        {
            Paint3DFoldSimulation(g, _canvas.ClientRectangle, _plan);
        }
        else
        {
            Paint2DFlatPattern(g, _canvas.ClientRectangle, _plan);
        }
    }

    private static void DrawSubtleGrid(Graphics g, Rectangle rect)
    {
        using var pen = new Pen(Color.FromArgb(30, 255, 255, 255), 1f);
        const int step = 32;
        for (int x = 0; x < rect.Width; x += step) g.DrawLine(pen, x, 0, x, rect.Height);
        for (int y = 0; y < rect.Height; y += step) g.DrawLine(pen, 0, y, rect.Width, y);
    }

    private void Paint2DFlatPattern(Graphics g, Rectangle rect, BendSequencePlan plan)
    {
        PartBendAnalysis part = plan.Part;
        double spanW = Math.Max(10.0, part.FlatWidthMm);
        double spanH = Math.Max(10.0, part.FlatHeightMm);

        float margin = 44f;
        float availW = Math.Max(40f, rect.Width - margin * 2f);
        float availH = Math.Max(40f, rect.Height - margin * 2f);
        float baseScale = (float)Math.Min(availW / spanW, availH / spanH);
        float scale = baseScale * _zoom2D;

        double midX = (part.FlatMinXMm + part.FlatMaxXMm) * 0.5;
        double midY = (part.FlatMinYMm + part.FlatMaxYMm) * 0.5;
        float cx = rect.Width * 0.5f + _pan2D.X;
        float cy = rect.Height * 0.5f + _pan2D.Y;

        PointF ToScreen(Point2D p) => new(
            cx + (float)((p.X - midX) * scale),
            cy - (float)((p.Y - midY) * scale));

        // 1. Fill plate polygons with subtle metallic slate tint (highlight stationary base plate)
        if (plan.SimulationStages.Count > 0)
        {
            FoldStage3D flatStage = plan.SimulationStages[0];
            foreach (var kvp in flatStage.PlatePolygons3D)
            {
                if (kvp.Value.Count < 3) continue;
                PointF[] pts = kvp.Value.Select(p => ToScreen(new Point2D(p.X, p.Y))).ToArray();
                bool isBase = kvp.Key == plan.BasePlateId;
                using var fill = new SolidBrush(isBase
                    ? Color.FromArgb(72, 68, 128, 198)
                    : Color.FromArgb(46, 130, 152, 180));
                g.FillPolygon(fill, pts);
            }
        }

        // 2. Draw outer contour edges (or fallback bounding box)
        using (var edgePen = new Pen(Color.FromArgb(235, 224, 232, 242), 1.8f))
        {
            if (part.FlatOuterEdges.Count > 0)
            {
                foreach (Segment2D seg in part.FlatOuterEdges)
                {
                    g.DrawLine(edgePen, ToScreen(seg.Start), ToScreen(seg.End));
                }
            }
            else
            {
                PointF p1 = ToScreen(new Point2D(part.FlatMinXMm, part.FlatMaxYMm));
                PointF p2 = ToScreen(new Point2D(part.FlatMaxXMm, part.FlatMinYMm));
                g.DrawRectangle(edgePen, p1.X, p1.Y, p2.X - p1.X, p2.Y - p1.Y);
            }
        }

        // 3. Draw circular holes
        using (var holePen = new Pen(Color.FromArgb(200, 175, 200, 225), 1.3f))
        using (var holeFill = new SolidBrush(Color.FromArgb(22, 26, 34)))
        {
            foreach (Circle2D hole in part.FlatHoles)
            {
                PointF hc = ToScreen(hole.Center);
                float r = Math.Max(2f, (float)(hole.Radius * scale));
                g.FillEllipse(holeFill, hc.X - r, hc.Y - r, r * 2f, r * 2f);
                g.DrawEllipse(holePen, hc.X - r, hc.Y - r, r * 2f, r * 2f);
            }
        }

        // 4. Draw bend lines & sequence badges (and record hit targets for click-to-select)
        _last2DBendHitTargets.Clear();
        using var badgeFont = new Font("Barlow", 8.5f, FontStyle.Bold);
        using var dirFont = new Font("Barlow", 7.5f, FontStyle.Regular);

        foreach (PredictedBendStep step in plan.Steps)
        {
            PointF s = ToScreen(step.Bend.StartMm);
            PointF e = ToScreen(step.Bend.EndMm);
            PointF mid = new((s.X + e.X) * 0.5f, (s.Y + e.Y) * 0.5f);
            _last2DBendHitTargets.Add((step.StepNumber, s, e, mid));

            bool isActive = step.StepNumber == _highlightedStepNumber;
            bool isCompleted = _currentStage > 0 && step.StepNumber < _currentStage;

            Color lineColor = isActive
                ? Color.FromArgb(255, 255, 188, 42)
                : isCompleted
                    ? Color.FromArgb(230, 56, 208, 138)
                    : (step.Bend.Direction == BendDirection.Up
                        ? Color.FromArgb(245, 76, 176, 255)
                        : Color.FromArgb(245, 255, 102, 102));

            if (isActive)
            {
                using var glowPen = new Pen(Color.FromArgb(95, 255, 188, 42), 7f);
                g.DrawLine(glowPen, s, e);
            }

            using (var bendPen = new Pen(lineColor, isActive ? 3.0f : 2.1f) { DashStyle = DashStyle.Dash })
            {
                g.DrawLine(bendPen, s, e);
            }

            // Numbered Step Pill
            float r = isActive ? 12.5f : 10.5f;
            var badgeRect = new RectangleF(mid.X - r, mid.Y - r, r * 2f, r * 2f);
            using (var pillBrush = new SolidBrush(lineColor))
            using (var pillPen = new Pen(Color.FromArgb(24, 28, 36), 1.6f))
            {
                g.FillEllipse(pillBrush, badgeRect);
                g.DrawEllipse(pillPen, badgeRect);
            }

            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(step.StepNumber.ToString(CultureInfo.InvariantCulture), badgeFont, Brushes.Black, badgeRect, sf);

            // Compact direction & angle tag next to badge
            string tag = $"{(step.Bend.Direction == BendDirection.Up ? "UP" : "DN")} {step.Bend.AngleDeg:0.#}°";
            g.DrawString(tag, dirFont, Brushes.WhiteSmoke, mid.X + r + 3, mid.Y - 6);
        }

        // 5. Legend & Flat Blank Extents overlay (top-left)
        Draw2DLegend(g, part, plan);
    }

    private static void Draw2DLegend(Graphics g, PartBendAnalysis part, BendSequencePlan plan)
    {
        using var font = new Font("Barlow", 8.5f);
        using var bold = new Font("Barlow", 8.5f, FontStyle.Bold);
        using var bg = new SolidBrush(Color.FromArgb(185, 22, 26, 34));

        var box = new RectangleF(10, 10, 235, 62);
        g.FillRectangle(bg, box);
        g.DrawRectangle(Pens.DimGray, box.X, box.Y, box.Width, box.Height);

        g.DrawString(
            string.Format(CultureInfo.InvariantCulture, "Blank: {0:0.#} × {1:0.#} mm  |  t = {2:0.##} mm", part.FlatWidthMm, part.FlatHeightMm, part.ThicknessMm),
            bold, Brushes.WhiteSmoke, 18, 16);

        // Swatches
        g.FillEllipse(new SolidBrush(Color.FromArgb(76, 176, 255)), 18, 38, 9, 9);
        g.DrawString("UP", font, Brushes.LightGray, 30, 35);

        g.FillEllipse(new SolidBrush(Color.FromArgb(255, 102, 102)), 62, 38, 9, 9);
        g.DrawString("DOWN", font, Brushes.LightGray, 74, 35);

        g.FillEllipse(new SolidBrush(Color.FromArgb(255, 188, 42)), 122, 38, 9, 9);
        g.DrawString("Active", font, Brushes.LightGray, 134, 35);

        g.FillEllipse(new SolidBrush(Color.FromArgb(56, 208, 138)), 180, 38, 9, 9);
        g.DrawString("Done", font, Brushes.LightGray, 192, 35);

        g.DrawString("Click bend to select  |  Scroll: Zoom  |  Drag: Pan", font, Brushes.DarkGray, 18, 52);
        _ = plan;
    }

    private void Paint3DFoldSimulation(Graphics g, Rectangle rect, BendSequencePlan plan)
    {
        if (plan.SimulationStages.Count == 0) return;

        int stageIdx = Math.Clamp(_currentStage, 0, plan.SimulationStages.Count - 1);
        FoldStage3D stage = plan.SimulationStages[stageIdx];

        // Compute 3D bounding center and extent across all points in stage
        var allPts = stage.PlatePolygons3D.Values.SelectMany(v => v).ToList();
        if (allPts.Count == 0) return;

        double minX = allPts.Min(p => p.X), maxX = allPts.Max(p => p.X);
        double minY = allPts.Min(p => p.Y), maxY = allPts.Max(p => p.Y);
        double minZ = allPts.Min(p => p.Z), maxZ = allPts.Max(p => p.Z);

        var center = new Point3D((minX + maxX) * 0.5, (minY + maxY) * 0.5, (minZ + maxZ) * 0.5);
        double radius = Math.Max(20.0, Math.Sqrt(
            Math.Pow(maxX - minX, 2) + Math.Pow(maxY - minY, 2) + Math.Pow(maxZ - minZ, 2)) * 0.55);

        float scale = (float)(Math.Min(rect.Width, rect.Height) * 0.40 / radius) * _zoom3D;
        float cx = rect.Width * 0.5f;
        float cy = rect.Height * 0.52f;

        double cyaw = Math.Cos(_yaw3D), syaw = Math.Sin(_yaw3D);
        double cpitch = Math.Cos(_pitch3D), spitch = Math.Sin(_pitch3D);

        Point3D ToCamera(Point3D p)
        {
            Point3D d = p - center;
            double x1 = d.X * cyaw - d.Y * syaw;
            double y1 = d.X * syaw + d.Y * cyaw;
            double z1 = d.Z;

            double y2 = y1 * cpitch - z1 * spitch;
            double z2 = y1 * spitch + z1 * cpitch;
            return new Point3D(x1, y2, z2);
        }

        PointF Project(Point3D cam) => new(
            cx + (float)(cam.X * scale),
            cy - (float)(cam.Z * scale));

        // Painter's algorithm: depth-sort plates by average camera Y (depth)
        var renderList = new List<(int PlateId, double AvgDepth, PointF[] ScreenPts, double Shade)>();
        var lightDir = new Point3D(0.4, -0.5, 0.77).Normalized();

        foreach (var kvp in stage.PlatePolygons3D)
        {
            if (kvp.Value.Count < 3) continue;
            var camPts = kvp.Value.Select(ToCamera).ToList();
            double avgDepth = camPts.Average(p => p.Y);

            Point3D n = Point3D.Cross(camPts[1] - camPts[0], camPts[2] - camPts[0]).Normalized();
            double shade = 0.48 + 0.52 * Math.Abs(Point3D.Dot(n, lightDir));

            renderList.Add((kvp.Key, avgDepth, camPts.Select(Project).ToArray(), shade));
        }

        foreach (var item in renderList.OrderByDescending(r => r.AvgDepth))
        {
            bool isBase = item.PlateId == plan.BasePlateId;
            int r = (int)Math.Clamp((isBase ? 78 : 138) * item.Shade, 25, 240);
            int gr = (int)Math.Clamp((isBase ? 148 : 168) * item.Shade, 35, 245);
            int b = (int)Math.Clamp((isBase ? 220 : 198) * item.Shade, 45, 250);

            using var brush = new SolidBrush(Color.FromArgb(232, r, gr, b));
            using var pen = new Pen(Color.FromArgb(255, 26, 34, 48), 1.4f);
            g.FillPolygon(brush, item.ScreenPts);
            g.DrawPolygon(pen, item.ScreenPts);
        }

        // Draw bend hinge lines (glowing amber on active step)
        var activeSet = new HashSet<int>(stage.ActiveStepIndices);
        foreach (var kvp in stage.BendLines3D)
        {
            PointF p1 = Project(ToCamera(kvp.Value.Start));
            PointF p2 = Project(ToCamera(kvp.Value.End));
            bool isActive = activeSet.Contains(kvp.Key);

            if (isActive)
            {
                using var glow = new Pen(Color.FromArgb(140, 255, 185, 32), 6f);
                g.DrawLine(glow, p1, p2);

                // Subtle press-brake punch wedge descending onto active bend hinge midpoint
                PointF midH = new((p1.X + p2.X) * 0.5f, (p1.Y + p2.Y) * 0.5f);
                PointF[] punchWedge =
                {
                    new(midH.X, midH.Y - 3f),
                    new(midH.X - 11f, midH.Y - 26f),
                    new(midH.X + 11f, midH.Y - 26f)
                };
                using var punchBrush = new SolidBrush(Color.FromArgb(165, 245, 130, 32));
                using var punchPen = new Pen(Color.FromArgb(240, 255, 224, 150), 1.2f);
                g.FillPolygon(punchBrush, punchWedge);
                g.DrawPolygon(punchPen, punchWedge);
            }
            using var hingePen = new Pen(
                isActive ? Color.FromArgb(255, 255, 200, 48) : Color.FromArgb(180, 255, 255, 255),
                isActive ? 2.6f : 1.2f)
            {
                DashStyle = isActive ? DashStyle.Solid : DashStyle.Dot
            };
            g.DrawLine(hingePen, p1, p2);
        }

        using var hintFont = new Font("Barlow", 8.5f);
        g.DrawString("3D Kinematic Fold Preview  |  Drag: Orbit  |  Scroll: Zoom  |  Use < > or Play", hintFont, Brushes.LightGray, 12, 12);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _playTimer.Stop();
            _playTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class DoubleBufferedCanvas : Panel
    {
        public DoubleBufferedCanvas()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
    }
}
