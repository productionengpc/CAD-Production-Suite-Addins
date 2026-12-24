using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace SheetMetalDxfAddin;

public sealed class PreviewPolyline
{
    public string Layer { get; init; } = "";
    public bool IsGhostBend { get; init; }
    public List<PointF> Points { get; } = new();
}

public sealed class PreviewCircle
{
    public string Layer { get; init; } = "";
    public float Cx { get; init; }
    public float Cy { get; init; }
    public float Radius { get; init; }
}

/// <summary>
/// Parsed 2D display geometry for rendering a processed DXF flat pattern in GDI+.
/// </summary>
public sealed class DxfPreviewGeometry
{
    public List<PreviewPolyline> Polylines { get; } = new();
    public List<PreviewCircle> Circles { get; } = new();
    public List<PointF> NotchFocusPoints { get; } = new();

    public float MinX { get; private set; }
    public float MinY { get; private set; }
    public float MaxX { get; private set; }
    public float MaxY { get; private set; }
    public bool HasGeometry { get; private set; }

    public static DxfPreviewGeometry Parse(
        string processedDxf,
        string? rawDxfForBendReference = null,
        bool wasRotatedHorizontal = false)
    {
        var geom = new DxfPreviewGeometry();
        bool hasBendInProcessed = ParseEntitiesInto(processedDxf, geom, onlyBendsAsGhost: false);

        if (!string.IsNullOrEmpty(rawDxfForBendReference))
        {
            if (wasRotatedHorizontal)
            {
                // Compute raw profile bounds so ghost bend lines & focus points rotate identically to the processed DXF.
                var rawGeom = new DxfPreviewGeometry();
                ParseEntitiesInto(rawDxfForBendReference, rawGeom, onlyBendsAsGhost: false);
                rawGeom.ComputeBounds();

                var bendOnly = new DxfPreviewGeometry();
                ParseEntitiesInto(rawDxfForBendReference, bendOnly, onlyBendsAsGhost: true, addGhostLines: !hasBendInProcessed);

                if (rawGeom.HasGeometry)
                {
                    float rMinX = rawGeom.MinX;
                    float rMaxY = rawGeom.MaxY;
                    foreach (PointF fp in bendOnly.NotchFocusPoints)
                    {
                        AddUniqueFocusPoint(geom.NotchFocusPoints, new PointF(rMaxY - fp.Y, fp.X - rMinX));
                    }
                    foreach (PreviewPolyline pl in bendOnly.Polylines)
                    {
                        var rotPl = new PreviewPolyline { Layer = pl.Layer, IsGhostBend = pl.IsGhostBend };
                        foreach (PointF pt in pl.Points)
                        {
                            rotPl.Points.Add(new PointF(rMaxY - pt.Y, pt.X - rMinX));
                        }
                        geom.Polylines.Add(rotPl);
                    }
                }
            }
            else
            {
                // Extract bend endpoints for "Zoom to Notch" navigation (and ghost reference lines if bends were removed).
                ParseEntitiesInto(rawDxfForBendReference, geom, onlyBendsAsGhost: true, addGhostLines: !hasBendInProcessed);
            }
        }

        geom.ComputeBounds();
        return geom;
    }

    private void ComputeBounds()
    {
        float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
        float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;

        foreach (PreviewPolyline pl in Polylines)
        {
            if (pl.IsGhostBend) continue;
            foreach (PointF pt in pl.Points)
            {
                if (pt.X < minX) minX = pt.X;
                if (pt.Y < minY) minY = pt.Y;
                if (pt.X > maxX) maxX = pt.X;
                if (pt.Y > maxY) maxY = pt.Y;
            }
        }

        foreach (PreviewCircle c in Circles)
        {
            if (c.Cx - c.Radius < minX) minX = c.Cx - c.Radius;
            if (c.Cy - c.Radius < minY) minY = c.Cy - c.Radius;
            if (c.Cx + c.Radius > maxX) maxX = c.Cx + c.Radius;
            if (c.Cy + c.Radius > maxY) maxY = c.Cy + c.Radius;
        }

        if (float.IsInfinity(minX) || float.IsInfinity(maxX))
        {
            HasGeometry = false;
            return;
        }

        MinX = minX;
        MinY = minY;
        MaxX = maxX;
        MaxY = maxY;
        HasGeometry = true;
    }

    private static bool ParseEntitiesInto(
        string dxf,
        DxfPreviewGeometry geom,
        bool onlyBendsAsGhost,
        bool addGhostLines = true)
    {
        string[] lines = dxf.Replace("\r\n", "\n").Split('\n');
        var pairs = new List<(int Code, string Val)>(lines.Length / 2 + 1);
        for (int i = 0; i + 1 < lines.Length; i += 2)
        {
            if (int.TryParse(lines[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int c))
            {
                pairs.Add((c, lines[i + 1].Trim()));
            }
        }

        int entStart = -1, entEnd = pairs.Count;
        for (int i = 0; i < pairs.Count - 1; i++)
        {
            if (pairs[i].Code == 0 && pairs[i].Val.Equals("SECTION", StringComparison.OrdinalIgnoreCase) &&
                pairs[i + 1].Code == 2 && pairs[i + 1].Val.Equals("ENTITIES", StringComparison.OrdinalIgnoreCase))
            {
                entStart = i + 2;
                for (int j = entStart; j < pairs.Count; j++)
                {
                    if (pairs[j].Code == 0 && pairs[j].Val.Equals("ENDSEC", StringComparison.OrdinalIgnoreCase))
                    {
                        entEnd = j;
                        break;
                    }
                }
                break;
            }
        }

        if (entStart < 0) return false;

        bool foundBendEntity = false;
        int idx = entStart;

        while (idx < entEnd)
        {
            if (pairs[idx].Code != 0)
            {
                idx++;
                continue;
            }

            string type = pairs[idx].Val.ToUpperInvariant();
            int next = idx + 1;
            while (next < entEnd && pairs[next].Code != 0) next++;

            string layer = GetStr(pairs, idx + 1, next, 8) ?? "0";
            bool isBend = layer.Equals("IV_BEND", StringComparison.OrdinalIgnoreCase) ||
                          layer.Equals("IV_BEND_DOWN", StringComparison.OrdinalIgnoreCase);

            if (onlyBendsAsGhost && !isBend)
            {
                idx = next;
                continue;
            }

            if (isBend) foundBendEntity = true;

            if (type == "LINE")
            {
                float x1 = (float)GetDbl(pairs, idx + 1, next, 10);
                float y1 = (float)GetDbl(pairs, idx + 1, next, 20);
                float x2 = (float)GetDbl(pairs, idx + 1, next, 11);
                float y2 = (float)GetDbl(pairs, idx + 1, next, 21);

                if (onlyBendsAsGhost)
                {
                    AddUniqueFocusPoint(geom.NotchFocusPoints, new PointF(x1, y1));
                    AddUniqueFocusPoint(geom.NotchFocusPoints, new PointF(x2, y2));
                    if (addGhostLines)
                    {
                        var pl = new PreviewPolyline { Layer = layer, IsGhostBend = true };
                        pl.Points.Add(new PointF(x1, y1));
                        pl.Points.Add(new PointF(x2, y2));
                        geom.Polylines.Add(pl);
                    }
                }
                else
                {
                    var pl = new PreviewPolyline { Layer = layer, IsGhostBend = false };
                    pl.Points.Add(new PointF(x1, y1));
                    pl.Points.Add(new PointF(x2, y2));
                    geom.Polylines.Add(pl);
                }
            }
            else if (type == "CIRCLE" && !onlyBendsAsGhost)
            {
                float cx = (float)GetDbl(pairs, idx + 1, next, 10);
                float cy = (float)GetDbl(pairs, idx + 1, next, 20);
                float r = (float)GetDbl(pairs, idx + 1, next, 40);
                if (r > 0)
                {
                    geom.Circles.Add(new PreviewCircle { Layer = layer, Cx = cx, Cy = cy, Radius = r });
                }
            }
            else if (type == "ARC" && !onlyBendsAsGhost)
            {
                double cx = GetDbl(pairs, idx + 1, next, 10);
                double cy = GetDbl(pairs, idx + 1, next, 20);
                double r = GetDbl(pairs, idx + 1, next, 40);
                double startDeg = GetDbl(pairs, idx + 1, next, 50);
                double endDeg = GetDbl(pairs, idx + 1, next, 51);
                if (r > 0)
                {
                    double a0 = startDeg * Math.PI / 180.0;
                    double a1 = endDeg * Math.PI / 180.0;
                    double sweep = a1 - a0;
                    while (sweep <= 0) sweep += 2.0 * Math.PI;
                    int steps = Math.Clamp((int)Math.Ceiling(sweep / (Math.PI / 24.0)), 6, 96);
                    var pl = new PreviewPolyline { Layer = layer };
                    for (int s = 0; s <= steps; s++)
                    {
                        double a = a0 + sweep * s / steps;
                        pl.Points.Add(new PointF((float)(cx + r * Math.Cos(a)), (float)(cy + r * Math.Sin(a))));
                    }
                    geom.Polylines.Add(pl);
                }
            }
            else if (type == "LWPOLYLINE")
            {
                int flags = (int)Math.Round(GetDbl(pairs, idx + 1, next, 70));
                bool closed = (flags & 1) != 0;

                var verts = new List<(double X, double Y, double Bulge)>();
                bool hasV = false;
                double vx = 0, vy = 0, vb = 0;

                for (int k = idx + 1; k < next; k++)
                {
                    int code = pairs[k].Code;
                    if (code == 10)
                    {
                        if (hasV) verts.Add((vx, vy, vb));
                        double.TryParse(pairs[k].Val, NumberStyles.Float, CultureInfo.InvariantCulture, out vx);
                        vy = 0;
                        vb = 0;
                        hasV = true;
                    }
                    else if (code == 20 && hasV)
                    {
                        double.TryParse(pairs[k].Val, NumberStyles.Float, CultureInfo.InvariantCulture, out vy);
                    }
                    else if (code == 42 && hasV)
                    {
                        double.TryParse(pairs[k].Val, NumberStyles.Float, CultureInfo.InvariantCulture, out vb);
                    }
                }
                if (hasV) verts.Add((vx, vy, vb));

                if (verts.Count >= 2)
                {
                    if (onlyBendsAsGhost)
                    {
                        AddUniqueFocusPoint(geom.NotchFocusPoints, new PointF((float)verts[0].X, (float)verts[0].Y));
                        AddUniqueFocusPoint(geom.NotchFocusPoints, new PointF((float)verts[^1].X, (float)verts[^1].Y));
                        if (!addGhostLines)
                        {
                            idx = next;
                            continue;
                        }
                    }

                    var pl = new PreviewPolyline { Layer = layer, IsGhostBend = onlyBendsAsGhost };
                    int segCount = closed ? verts.Count : verts.Count - 1;
                    for (int s = 0; s < segCount; s++)
                    {
                        var a = verts[s];
                        var b = verts[(s + 1) % verts.Count];
                        if (s == 0) pl.Points.Add(new PointF((float)a.X, (float)a.Y));
                        AppendSegmentPoints(pl.Points, a.X, a.Y, b.X, b.Y, a.Bulge);
                    }
                    geom.Polylines.Add(pl);
                }
            }
            else if (type == "POLYLINE")
            {
                int flags = (int)Math.Round(GetDbl(pairs, idx + 1, next, 70));
                bool closed = (flags & 1) != 0;
                var verts = new List<(double X, double Y, double Bulge)>();

                int j = next;
                while (j < entEnd)
                {
                    if (pairs[j].Code != 0) { j++; continue; }
                    string sub = pairs[j].Val.ToUpperInvariant();
                    int subEnd = j + 1;
                    while (subEnd < entEnd && pairs[subEnd].Code != 0) subEnd++;

                    if (sub == "VERTEX")
                    {
                        double vx = GetDbl(pairs, j + 1, subEnd, 10);
                        double vy = GetDbl(pairs, j + 1, subEnd, 20);
                        double vb = GetDbl(pairs, j + 1, subEnd, 42);
                        verts.Add((vx, vy, vb));
                        j = subEnd;
                    }
                    else if (sub == "SEQEND")
                    {
                        j = subEnd;
                        break;
                    }
                    else
                    {
                        break;
                    }
                }

                if (verts.Count >= 2)
                {
                    if (onlyBendsAsGhost)
                    {
                        AddUniqueFocusPoint(geom.NotchFocusPoints, new PointF((float)verts[0].X, (float)verts[0].Y));
                        AddUniqueFocusPoint(geom.NotchFocusPoints, new PointF((float)verts[^1].X, (float)verts[^1].Y));
                        if (!addGhostLines)
                        {
                            idx = j;
                            continue;
                        }
                    }

                    var pl = new PreviewPolyline { Layer = layer, IsGhostBend = onlyBendsAsGhost };
                    int segCount = closed ? verts.Count : verts.Count - 1;
                    for (int s = 0; s < segCount; s++)
                    {
                        var a = verts[s];
                        var b = verts[(s + 1) % verts.Count];
                        if (s == 0) pl.Points.Add(new PointF((float)a.X, (float)a.Y));
                        AppendSegmentPoints(pl.Points, a.X, a.Y, b.X, b.Y, a.Bulge);
                    }
                    geom.Polylines.Add(pl);
                }

                idx = j;
                continue;
            }

            idx = next;
        }

        return foundBendEntity;
    }

    private static void AppendSegmentPoints(List<PointF> pts, double x1, double y1, double x2, double y2, double bulge)
    {
        if (Math.Abs(bulge) < 1e-7)
        {
            pts.Add(new PointF((float)x2, (float)y2));
            return;
        }

        double dx = x2 - x1;
        double dy = y2 - y1;
        double chord = Math.Sqrt(dx * dx + dy * dy);
        if (chord < 1e-9) return;

        double sweep = 4.0 * Math.Atan(bulge);
        double absSweep = Math.Abs(sweep);
        double radius = chord / (2.0 * Math.Sin(absSweep * 0.5));
        double ux = dx / chord;
        double uy = dy / chord;
        double lnx = -uy;
        double lny = ux;
        double k = (1.0 - bulge * bulge) / (2.0 * bulge);
        double cx = (x1 + x2) * 0.5 + k * chord * 0.5 * lnx;
        double cy = (y1 + y2) * 0.5 + k * chord * 0.5 * lny;
        double startAngle = Math.Atan2(y1 - cy, x1 - cx);

        int steps = Math.Clamp((int)Math.Ceiling(absSweep / (Math.PI / 24.0)), 6, 72);
        for (int i = 1; i <= steps; i++)
        {
            double a = startAngle + sweep * i / steps;
            pts.Add(new PointF((float)(cx + radius * Math.Cos(a)), (float)(cy + radius * Math.Sin(a))));
        }
    }

    private static void AddUniqueFocusPoint(List<PointF> list, PointF pt)
    {
        foreach (PointF existing in list)
        {
            float dx = existing.X - pt.X;
            float dy = existing.Y - pt.Y;
            if (dx * dx + dy * dy < 1e-4f) return;
        }
        list.Add(pt);
    }

    private static string? GetStr(List<(int Code, string Val)> pairs, int start, int end, int code)
    {
        for (int i = start; i < end; i++)
        {
            if (pairs[i].Code == code) return pairs[i].Val;
        }
        return null;
    }

    private static double GetDbl(List<(int Code, string Val)> pairs, int start, int end, int code)
    {
        for (int i = start; i < end; i++)
        {
            if (pairs[i].Code == code &&
                double.TryParse(pairs[i].Val, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            {
                return v;
            }
        }
        return 0.0;
    }
}

/// <summary>
/// Interactive CAD-style flat pattern DXF preview canvas supporting mouse-wheel zoom,
/// drag pan, double-click Fit View, and notch-by-notch close-up inspection.
/// </summary>
public sealed class DxfPreviewControl : Panel
{
    private DxfPreviewGeometry? _geometry;
    private DxfProcessResult? _stats;
    private double _unitsPerMm = 1.0;
    private string _statusMessage = "Generating flat pattern preview...";

    // Viewport transform: screenX = offsetX + worldX * scale, screenY = offsetY - worldY * scale (Y-up CAD coords)
    private float _scale = 1.0f;
    private float _offsetX;
    private float _offsetY;
    private bool _hasFittedOnce;

    private bool _isPanning;
    private Point _lastMouse;
    private bool _hasHoverWorld;
    private PointF _hoverWorldMm;
    private int _notchFocusIndex = -1;

    public DxfPreviewControl()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(20, 24, 31);
        BorderStyle = BorderStyle.FixedSingle;
        Cursor = Cursors.Hand;
    }

    public int NotchFocusCount => _geometry?.NotchFocusPoints.Count ?? 0;

    public void SetStatusMessage(string message)
    {
        _geometry = null;
        _stats = null;
        _statusMessage = message;
        Invalidate();
    }

    public void LoadPreview(
        string processedDxf,
        string? rawDxfForReferenceBends,
        DxfProcessResult stats,
        double unitsPerMm,
        bool preserveViewIfPossible = true)
    {
        bool rotated = stats.WasRotatedHorizontal;
        _geometry = DxfPreviewGeometry.Parse(processedDxf, rawDxfForReferenceBends, rotated);
        _stats = stats;
        _unitsPerMm = unitsPerMm > 0 ? unitsPerMm : 1.0;
        _statusMessage = "";

        if (!preserveViewIfPossible || !_hasFittedOnce)
        {
            FitToView();
        }
        else
        {
            Invalidate();
        }
    }

    public void FitToView()
    {
        _notchFocusIndex = -1;
        if (_geometry is null || !_geometry.HasGeometry || ClientSize.Width < 20 || ClientSize.Height < 20)
        {
            Invalidate();
            return;
        }

        float worldW = Math.Max(1e-3f, _geometry.MaxX - _geometry.MinX);
        float worldH = Math.Max(1e-3f, _geometry.MaxY - _geometry.MinY);

        float padLeft = 28f;
        float padRight = 28f;
        float padTop = 32f;
        float padBottom = 38f;
        float availW = Math.Max(20f, ClientSize.Width - padLeft - padRight);
        float availH = Math.Max(20f, ClientSize.Height - padTop - padBottom);

        _scale = Math.Min(availW / worldW, availH / worldH);
        float cx = (_geometry.MinX + _geometry.MaxX) * 0.5f;
        float cy = (_geometry.MinY + _geometry.MaxY) * 0.5f;

        _offsetX = padLeft + availW * 0.5f - cx * _scale;
        _offsetY = padTop + availH * 0.5f + cy * _scale;
        _hasFittedOnce = true;
        Invalidate();
    }

    public void ZoomBy(float factor)
    {
        ZoomAt(new PointF(ClientSize.Width * 0.5f, ClientSize.Height * 0.5f), factor);
    }

    /// <summary>
    /// Cycles through each bend-line notch location zoomed in so the user can inspect exact cutout geometry.
    /// </summary>
    public bool ZoomToNextNotch()
    {
        if (_geometry is null || _geometry.NotchFocusPoints.Count == 0 || ClientSize.Width < 20 || ClientSize.Height < 20)
        {
            return false;
        }

        _notchFocusIndex = (_notchFocusIndex + 1) % _geometry.NotchFocusPoints.Count;
        PointF target = _geometry.NotchFocusPoints[_notchFocusIndex];

        // Show ~22 mm window around the notch
        float windowWorld = (float)(22.0 * _unitsPerMm);
        float minDim = Math.Min(ClientSize.Width, ClientSize.Height);
        _scale = Math.Clamp(minDim / Math.Max(1e-3f, windowWorld), 0.05f, 5000f);
        _offsetX = ClientSize.Width * 0.5f - target.X * _scale;
        _offsetY = ClientSize.Height * 0.5f + target.Y * _scale;
        _hasFittedOnce = true;
        Invalidate();
        return true;
    }

    private void ZoomAt(PointF screenPt, float factor)
    {
        if (_geometry is null || !_geometry.HasGeometry) return;

        float worldX = (screenPt.X - _offsetX) / _scale;
        float worldY = (_offsetY - screenPt.Y) / _scale;

        float newScale = Math.Clamp(_scale * factor, 0.01f, 20000f);
        _scale = newScale;
        _offsetX = screenPt.X - worldX * _scale;
        _offsetY = screenPt.Y + worldY * _scale;
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_geometry is not null && _geometry.HasGeometry && !_hasFittedOnce)
        {
            FitToView();
        }
        else
        {
            Invalidate();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        float factor = e.Delta > 0 ? 1.25f : 0.8f;
        ZoomAt(e.Location, factor);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Middle)
        {
            _isPanning = true;
            _lastMouse = e.Location;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_isPanning)
        {
            _offsetX += e.X - _lastMouse.X;
            _offsetY += e.Y - _lastMouse.Y;
            _lastMouse = e.Location;
        }

        if (_geometry is not null && _geometry.HasGeometry && _scale > 0)
        {
            float wx = (e.X - _offsetX) / _scale;
            float wy = (_offsetY - e.Y) / _scale;
            _hoverWorldMm = new PointF((float)(wx / _unitsPerMm), (float)(wy / _unitsPerMm));
            _hasHoverWorld = true;
            Invalidate();
        }
        else if (_isPanning)
        {
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hasHoverWorld)
        {
            _hasHoverWorld = false;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _isPanning = false;
    }

    protected override void OnDoubleClick(EventArgs e)
    {
        base.OnDoubleClick(e);
        FitToView();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        int w = ClientSize.Width;
        int h = ClientSize.Height;

        // Subtle CAD background grid
        using (var gridPen = new Pen(Color.FromArgb(30, 36, 46), 1f))
        {
            for (int x = 24; x < w; x += 24) g.DrawLine(gridPen, x, 0, x, h);
            for (int y = 24; y < h; y += 24) g.DrawLine(gridPen, 0, y, w, y);
        }

        if (_geometry is null || !_geometry.HasGeometry)
        {
            using var msgFont = new Font("Barlow", 10f);
            using var msgBrush = new SolidBrush(Color.FromArgb(180, 195, 215));
            string text = string.IsNullOrEmpty(_statusMessage) ? "No preview geometry available." : _statusMessage;
            SizeF sz = g.MeasureString(text, msgFont);
            g.DrawString(text, msgFont, msgBrush, (w - sz.Width) * 0.5f, (h - sz.Height) * 0.5f);
            return;
        }

        PointF ToScreen(float wx, float wy) => new(_offsetX + wx * _scale, _offsetY - wy * _scale);

        // Draw faint overall bounding box
        PointF bbTL = ToScreen(_geometry.MinX, _geometry.MaxY);
        PointF bbBR = ToScreen(_geometry.MaxX, _geometry.MinY);
        using (var bbPen = new Pen(Color.FromArgb(65, 110, 145, 185), 1f) { DashStyle = DashStyle.Dot })
        {
            g.DrawRectangle(bbPen, bbTL.X, bbTL.Y, Math.Max(1f, bbBR.X - bbTL.X), Math.Max(1f, bbBR.Y - bbTL.Y));
        }

        // Draw polylines in visual layer order: ghost bends / tangent first, then feature etch, then kept bends, then interior, then outer
        using var outerPen = new Pen(Color.FromArgb(72, 232, 145), 1.8f) { LineJoin = LineJoin.Round };
        using var interiorPen = new Pen(Color.FromArgb(56, 200, 255), 1.5f) { LineJoin = LineJoin.Round };
        using var bendUpPen = new Pen(Color.FromArgb(255, 208, 70), 1.3f) { DashStyle = DashStyle.Dash };
        using var bendDownPen = new Pen(Color.FromArgb(255, 145, 72), 1.3f) { DashStyle = DashStyle.DashDot };
        using var featureEtchPen = new Pen(Color.FromArgb(225, 130, 255), 1.3f) { DashStyle = DashStyle.Dash };
        using var ghostBendPen = new Pen(Color.FromArgb(90, 255, 208, 70), 1.0f) { DashStyle = DashStyle.Dot };
        using var otherPen = new Pen(Color.FromArgb(130, 145, 165), 1.0f) { DashStyle = DashStyle.Dash };

        void DrawPoly(PreviewPolyline pl, Pen pen)
        {
            if (pl.Points.Count < 2) return;
            var screenPts = new PointF[pl.Points.Count];
            for (int i = 0; i < pl.Points.Count; i++)
            {
                screenPts[i] = ToScreen(pl.Points[i].X, pl.Points[i].Y);
            }
            g.DrawLines(pen, screenPts);
        }

        bool hasEtchEntities = false;

        foreach (PreviewPolyline pl in _geometry.Polylines)
        {
            if (pl.IsGhostBend) DrawPoly(pl, ghostBendPen);
            else if (pl.Layer.Equals("IV_FEATURE_ETCH", StringComparison.OrdinalIgnoreCase))
            {
                hasEtchEntities = true;
                DrawPoly(pl, featureEtchPen);
            }
            else if (!IsKnownLayer(pl.Layer)) DrawPoly(pl, otherPen);
        }

        foreach (PreviewPolyline pl in _geometry.Polylines)
        {
            if (pl.IsGhostBend) continue;
            if (pl.Layer.Equals("IV_BEND", StringComparison.OrdinalIgnoreCase)) DrawPoly(pl, bendUpPen);
            else if (pl.Layer.Equals("IV_BEND_DOWN", StringComparison.OrdinalIgnoreCase)) DrawPoly(pl, bendDownPen);
        }

        foreach (PreviewPolyline pl in _geometry.Polylines)
        {
            if (pl.IsGhostBend) continue;
            if (pl.Layer.Equals("IV_INTERIOR_PROFILES", StringComparison.OrdinalIgnoreCase)) DrawPoly(pl, interiorPen);
        }

        foreach (PreviewCircle c in _geometry.Circles)
        {
            PointF center = ToScreen(c.Cx, c.Cy);
            float sr = c.Radius * _scale;
            if (sr >= 0.5f)
            {
                Pen pen;
                if (c.Layer.Equals("IV_FEATURE_ETCH", StringComparison.OrdinalIgnoreCase))
                {
                    hasEtchEntities = true;
                    pen = featureEtchPen;
                }
                else if (c.Layer.Equals("IV_OUTER_PROFILE", StringComparison.OrdinalIgnoreCase))
                {
                    pen = outerPen;
                }
                else
                {
                    pen = interiorPen;
                }
                g.DrawEllipse(pen, center.X - sr, center.Y - sr, sr * 2f, sr * 2f);
            }
        }

        foreach (PreviewPolyline pl in _geometry.Polylines)
        {
            if (pl.IsGhostBend) continue;
            if (pl.Layer.Equals("IV_OUTER_PROFILE", StringComparison.OrdinalIgnoreCase)) DrawPoly(pl, outerPen);
        }

        // Highlight focused notch marker when using "Zoom to Notch"
        if (_notchFocusIndex >= 0 && _notchFocusIndex < _geometry.NotchFocusPoints.Count)
        {
            PointF np = _geometry.NotchFocusPoints[_notchFocusIndex];
            PointF sp = ToScreen(np.X, np.Y);
            using var ringPen = new Pen(Color.FromArgb(200, 255, 110, 50), 1.5f) { DashStyle = DashStyle.Dash };
            g.DrawEllipse(ringPen, sp.X - 18f, sp.Y - 18f, 36f, 36f);
        }

        // Draw overall dimension badge (top-left) and legend/controls hint (bottom)
        using var hudFont = new Font("Barlow", 8.5f);
        using var hudBg = new SolidBrush(Color.FromArgb(185, 16, 20, 28));
        using var textBrush = new SolidBrush(Color.FromArgb(230, 238, 248));

        if (_stats is not null)
        {
            string topInfo = string.Format(
                CultureInfo.InvariantCulture,
                "Flat: {0:0.##} x {1:0.##} mm  |  Pierces: {2}  |  Cut: {3:0.#} mm  |  Bends: {4}  |  Notches: {5}  |  Gaps: {6}",
                _stats.PartWidthMm,
                _stats.PartHeightMm,
                _stats.PierceCount,
                _stats.TotalCutLengthMm,
                _stats.BendLinesFound,
                _stats.NotchesCut,
                _stats.GapsClosed);

            SizeF topSz = g.MeasureString(topInfo, hudFont);
            g.FillRectangle(hudBg, 6, 5, Math.Min(w - 12, topSz.Width + 10), topSz.Height + 4);
            g.DrawString(topInfo, hudFont, textBrush, 11, 7);

            string warnings = _stats.BuildWarningsSummary();
            if (!string.IsNullOrEmpty(warnings))
            {
                string warnText = $"Warning: {warnings}";
                SizeF warnSz = g.MeasureString(warnText, hudFont);
                using var warnBg = new SolidBrush(Color.FromArgb(210, 140, 72, 16));
                using var warnTextBrush = new SolidBrush(Color.FromArgb(255, 248, 225));
                float wy = 5 + topSz.Height + 7;
                g.FillRectangle(warnBg, 6, wy, Math.Min(w - 12, warnSz.Width + 10), warnSz.Height + 4);
                g.DrawString(warnText, hudFont, warnTextBrush, 11, wy + 2);
            }
        }

        // Bottom legend bar + live world coordinates
        string rightStatus = _hasHoverWorld
            ? string.Format(CultureInfo.InvariantCulture, "X: {0:0.0} mm   Y: {1:0.0} mm   |   Wheel: Zoom  Drag: Pan", _hoverWorldMm.X, _hoverWorldMm.Y)
            : "Wheel: Zoom   Drag: Pan   Dbl-Click: Fit";
        SizeF hintSz = g.MeasureString(rightStatus, hudFont);
        g.FillRectangle(hudBg, 0, h - 22, w, 22);

        float lx = 8f;
        float ly = h - 18f;
        lx = DrawLegendItem(g, hudFont, Color.FromArgb(72, 232, 145), "Outer", lx, ly);
        lx = DrawLegendItem(g, hudFont, Color.FromArgb(56, 200, 255), "Holes", lx, ly);
        lx = DrawLegendItem(g, hudFont, Color.FromArgb(255, 208, 70), "Bends", lx, ly);
        if (hasEtchEntities)
        {
            lx = DrawLegendItem(g, hudFont, Color.FromArgb(225, 130, 255), "Etch", lx, ly);
        }

        if (w - hintSz.Width - 10 > lx + 12)
        {
            using var hintBrush = new SolidBrush(Color.FromArgb(180, 196, 216));
            g.DrawString(rightStatus, hudFont, hintBrush, w - hintSz.Width - 8, ly);
        }
    }

    private static float DrawLegendItem(Graphics g, Font font, Color color, string label, float x, float y)
    {
        using var b = new SolidBrush(color);
        using var tb = new SolidBrush(Color.FromArgb(215, 225, 238));
        g.FillRectangle(b, x, y + 4, 10, 4);
        g.DrawString(label, font, tb, x + 13, y);
        return x + 13 + g.MeasureString(label, font).Width + 10;
    }

    private static bool IsKnownLayer(string layer) =>
        layer.Equals("IV_OUTER_PROFILE", StringComparison.OrdinalIgnoreCase) ||
        layer.Equals("IV_INTERIOR_PROFILES", StringComparison.OrdinalIgnoreCase) ||
        layer.Equals("IV_BEND", StringComparison.OrdinalIgnoreCase) ||
        layer.Equals("IV_BEND_DOWN", StringComparison.OrdinalIgnoreCase) ||
        layer.Equals("IV_FEATURE_ETCH", StringComparison.OrdinalIgnoreCase);
}
