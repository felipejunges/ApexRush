using System;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using ApexRush.Models;

namespace ApexRush.Controls;

/// <summary>Pre-built geometry and brushes used to draw a track in world coordinates.</summary>
public sealed class TrackVisual
{
    private readonly Track _track;
    private readonly Geometry _kerbRed;
    private readonly Geometry _kerbWhite;
    private readonly Geometry _checkerBlack;
    private readonly Geometry _checkerWhite;
    private readonly Geometry _pitLane;
    private readonly Geometry _gridMarks;
    private readonly Geometry _pitBoxes;
    private readonly Geometry _pitWall;
    private readonly Geometry _pitEntryLine;
    private readonly Geometry? _walls;
    private readonly IPen _wallPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(196, 198, 204)), 1.0, lineCap: PenLineCap.Flat);
    private readonly IPen _wallShadowPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(90, 0, 0, 0)), 1.6, lineCap: PenLineCap.Flat);
    private readonly IPen _pitWallPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(200, 200, 205)), 1.2);
    private readonly IPen _pitEntryPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(255, 220, 60)), 0.6);
    private readonly IPen _playerBoxPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(255, 220, 60)), 0.5);
    private readonly IBrush _chevronBrush = new ImmutableSolidColorBrush(Color.FromRgb(70, 230, 110));

    private readonly IPen _vergePen;
    private readonly IPen _edgePen;
    private readonly IPen _asphaltPen;
    private readonly IPen _runOffPen;
    private readonly IPen _pitLanePen;
    private readonly IPen _pitEdgePen;
    private readonly IPen _markPen = new ImmutablePen(Brushes.White, 0.3);
    private readonly IPen _drsPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(80, 210, 255)), 1.0);
    private readonly IPen _drsEdgePen;
    private readonly IBrush _sceneryBrush;
    private readonly IBrush _sceneryLight;
    private readonly IBrush _sceneryShadow = new ImmutableSolidColorBrush(Color.FromArgb(60, 0, 0, 0));

    public IBrush GrassBrush { get; }
    public IPen GridPen { get; }
    public Geometry CentreLine { get; }
    public Geometry DrsLine { get; }

    public TrackVisual(Track track)
    {
        _track = track;
        var def = track.Definition;
        GrassBrush = new ImmutableSolidColorBrush(def.GrassColor);
        GridPen = new ImmutablePen(new ImmutableSolidColorBrush(Shade(def.GrassColor, 0.93)), 0.5);
        _sceneryBrush = new ImmutableSolidColorBrush(def.SceneryColor);
        _sceneryLight = new ImmutableSolidColorBrush(Shade(def.SceneryColor, 1.35));

        var w = track.Width;
        _vergePen = new ImmutablePen(new ImmutableSolidColorBrush(Shade(def.GrassColor, 0.82)), w + 9, lineJoin: PenLineJoin.Round);
        _runOffPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(150, 138, 112)), w + 2 * Physics.RunOffWidth,
            lineJoin: PenLineJoin.Round);
        _edgePen = new ImmutablePen(Brushes.White, w + 1.0, lineJoin: PenLineJoin.Round);
        _asphaltPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(62, 63, 70)), w, lineJoin: PenLineJoin.Round);
        _pitLanePen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(78, 79, 86)), 8, lineJoin: PenLineJoin.Round, lineCap: PenLineCap.Round);
        _pitEdgePen = new ImmutablePen(Brushes.White, 8.8, lineJoin: PenLineJoin.Round, lineCap: PenLineCap.Round);
        _drsEdgePen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(150, 80, 210, 255)), 0.6, new ImmutableDashStyle([3, 3], 0));

        CentreLine = Polyline(i => track.Points[i], track.Count, true);
        DrsLine = Polyline(i => track.PointAt(track.DrsZoneStart + i * 4), (int)(track.DrsZoneLength / 4), false);

        // Kerbs on both edges wherever the track bends.
        _kerbRed = new StreamGeometry();
        _kerbWhite = new StreamGeometry();
        using (var red = ((StreamGeometry)_kerbRed).Open())
        using (var white = ((StreamGeometry)_kerbWhite).Open())
        {
            const int seg = 2; // samples per stripe (4 m)
            for (var i = 0; i < track.Count; i += seg)
            {
                if (Math.Abs(track.Curvature[i]) < 1.0 / 220) continue;
                var target = (i / seg) % 2 == 0 ? red : white;
                foreach (var side in new[] { -1.0, 1.0 })
                {
                    var hw = track.HalfWidth;
                    var a = track.Points[i] + track.Normals[i] * (side * (hw - 0.6));
                    var b = track.Points[i] + track.Normals[i] * (side * (hw + 0.6));
                    var j = (i + seg) % track.Count;
                    var c = track.Points[j] + track.Normals[j] * (side * (hw + 0.6));
                    var d = track.Points[j] + track.Normals[j] * (side * (hw - 0.6));
                    Quad(target, a, b, c, d);
                }
            }
        }

        // Start/finish chequered line.
        _checkerBlack = new StreamGeometry();
        _checkerWhite = new StreamGeometry();
        using (var black = ((StreamGeometry)_checkerBlack).Open())
        using (var white = ((StreamGeometry)_checkerWhite).Open())
        {
            const double sq = 1.0;
            var n = (int)(track.Width / sq);
            for (var row = 0; row < 2; row++)
            for (var k = 0; k < n; k++)
            {
                var l0 = -track.HalfWidth + k * sq;
                var s0 = -sq + row * sq;
                Quad((row + k) % 2 == 0 ? black : white,
                    track.PointAt(s0, l0), track.PointAt(s0, l0 + sq), track.PointAt(s0 + sq, l0 + sq), track.PointAt(s0 + sq, l0));
            }
        }

        // Pit road: branches off the track edge at the entry, runs beside the straight, merges at the exit.
        var sign = track.PitSign;
        var off = track.PitOffset;
        var pts = new System.Collections.Generic.List<Vec2>();
        for (var s = track.PitEntryS; s <= track.PitExitS; s += 2) pts.Add(track.PointAt(s, track.PitRoadLateral(s, off)));
        _pitLane = Polyline(i => pts[i], pts.Count, false);

        // Pit wall between the track and the pit lane.
        var wallLat = sign * (track.HalfWidth + 3.6);
        _pitWall = Polyline(i => track.PointAt(track.PitLaneStartS - 8 + i * 2, wallLat),
            (int)((track.PitLaneEndS - track.PitLaneStartS + 16) / 2), false);

        _pitBoxes = new StreamGeometry();
        using (var g = ((StreamGeometry)_pitBoxes).Open())
        {
            for (var slot = 0; slot <= track.PitBoxCount; slot++)
            {
                var s = track.PitBoxS(0) - Track.PitBoxSpacing / 2 + slot * Track.PitBoxSpacing;
                Line(g, track.PointAt(s, off), track.PointAt(s, off + sign * 4));
            }

            // Fast-lane separation line
            Line(g, track.PointAt(track.PitBoxS(0) - Track.PitBoxSpacing / 2, off),
                track.PointAt(track.PitBoxS(0) - Track.PitBoxSpacing / 2 + track.PitBoxCount * Track.PitBoxSpacing, off));
        }

        // Entry gate: dashed line along the track edge where cars may turn into the pit road.
        _pitEntryLine = new StreamGeometry();
        using (var g = ((StreamGeometry)_pitEntryLine).Open())
        {
            for (var s = track.PitEntryS - 4; s < track.PitEntryS + 32; s += 4)
                Line(g, track.PointAt(s, sign * (track.HalfWidth + 0.2)), track.PointAt(s + 2, sign * (track.HalfWidth + 0.2)));
        }

        // Barriers of a street circuit: 1 m thick, their face at the wall offset. A new piece wherever the wall
        // has a gap or steps (pit wall).
        if (track.HasWalls)
        {
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                foreach (var side in new[] { -1, 1 })
                {
                    var open = false;
                    var start = 0;
                    while (start < track.Count && !double.IsNaN(track.WallAt(start, side))) start++; // begin in a gap
                    if (start == track.Count) start = 0;
                    for (var k = 0; k <= track.Count; k++)
                    {
                        var i = (start + k) % track.Count;
                        var lat = track.WallAt(i, side);
                        var prev = track.WallAt(i - 1, side);
                        var step = !double.IsNaN(lat) && !double.IsNaN(prev) && Math.Abs(lat - prev) > 0.3;
                        if (open && (double.IsNaN(lat) || step))
                        {
                            if (step) g.LineTo(P(track.Points[i] + track.Normals[i] * (prev + side * 0.5)));
                            g.EndFigure(false);
                            open = false;
                        }

                        if (double.IsNaN(lat)) continue;
                        var pt = P(track.Points[i] + track.Normals[i] * (lat + side * 0.5));
                        if (!open)
                        {
                            g.BeginFigure(pt, false);
                            open = true;
                        }
                        else g.LineTo(pt);
                    }

                    if (open) g.EndFigure(false);
                }
            }

            _walls = geo;
        }

        _gridMarks = new StreamGeometry();
        using (var g = ((StreamGeometry)_gridMarks).Open())
        {
            for (var k = 0; k < 12; k++)
            {
                var s = -(14 + k * 8.5) + 2.6;
                var lat = (k % 2 == 0 ? -1 : 1) * Math.Min(3.5, track.HalfWidth - 2.5);
                Line(g, track.PointAt(s, lat - 1.6), track.PointAt(s, lat + 1.6));
            }
        }
    }

    private static Color Shade(Color c, double f) =>
        Color.FromRgb((byte)Math.Clamp(c.R * f, 0, 255), (byte)Math.Clamp(c.G * f, 0, 255), (byte)Math.Clamp(c.B * f, 0, 255));

    private static Point P(Vec2 v) => new(v.X, v.Y);

    private static void Quad(StreamGeometryContext g, Vec2 a, Vec2 b, Vec2 c, Vec2 d)
    {
        g.BeginFigure(P(a), true);
        g.LineTo(P(b));
        g.LineTo(P(c));
        g.LineTo(P(d));
        g.EndFigure(true);
    }

    private static void Line(StreamGeometryContext g, Vec2 a, Vec2 b)
    {
        g.BeginFigure(P(a), false);
        g.LineTo(P(b));
        g.EndFigure(false);
    }

    public static Geometry Polyline(Func<int, Vec2> point, int count, bool closed)
    {
        var geo = new StreamGeometry();
        using var g = geo.Open();
        g.BeginFigure(P(point(0)), false);
        for (var i = 1; i < count; i++) g.LineTo(P(point(i)));
        g.EndFigure(closed);
        return geo;
    }

    public void DrawTrack(DrawingContext ctx, int playerBox)
    {
        var tr = _track;
        ctx.DrawGeometry(null, _vergePen, CentreLine);
        ctx.DrawGeometry(null, _runOffPen, CentreLine); // under the pit road, so its junctions stay clean
        ctx.DrawGeometry(null, _pitEdgePen, _pitLane);
        ctx.DrawGeometry(null, _pitLanePen, _pitLane);
        ctx.DrawGeometry(null, _markPen, _pitBoxes);
        ctx.DrawGeometry(null, _pitWallPen, _pitWall);

        // The player's own pit box.
        var bs = tr.PitBoxS(playerBox);
        var hb = Track.PitBoxSpacing / 2 - 0.4;
        var box = new StreamGeometry();
        using (var g = box.Open())
        {
            var o = tr.PitOffset + tr.PitSign * 0.3;
            var o2 = tr.PitOffset + tr.PitSign * 3.7;
            Quad(g, tr.PointAt(bs - hb, o), tr.PointAt(bs - hb, o2), tr.PointAt(bs + hb, o2), tr.PointAt(bs + hb, o));
        }

        ctx.DrawGeometry(null, _playerBoxPen, box);
        ctx.DrawGeometry(null, _edgePen, CentreLine);
        ctx.DrawGeometry(null, _asphaltPen, CentreLine);
        ctx.DrawGeometry(Brushes.White, null, _kerbWhite);
        ctx.DrawGeometry(new ImmutableSolidColorBrush(Color.FromRgb(210, 30, 30)), null, _kerbRed);
        ctx.DrawGeometry(Brushes.White, null, _checkerWhite);
        ctx.DrawGeometry(Brushes.Black, null, _checkerBlack);
        ctx.DrawGeometry(null, _markPen, _gridMarks);
        ctx.DrawGeometry(null, _pitEntryPen, _pitEntryLine);
        if (_walls != null)
        {
            using (ctx.PushTransform(Matrix.CreateTranslation(0.5, 0.7))) ctx.DrawGeometry(null, _wallShadowPen, _walls);
            ctx.DrawGeometry(null, _wallPen, _walls);
        }

        DrawJunction(ctx);
        PaintLabel(ctx, "PIT IN", tr.PitEntryS + 18, tr.PitRoadLateral(tr.PitEntryS + 18, tr.PitOffset), 3.2, Color.FromArgb(200, 255, 220, 60));
        PaintLabel(ctx, "PIT OUT", tr.PitExitS - 22, tr.PitRoadLateral(tr.PitExitS - 22, tr.PitOffset), 3.2, Color.FromArgb(200, 255, 255, 255));

        // DRS: dashed detection line before the zone, then zone start/end lines, dashed edges and painted labels.
        var t = _track;
        var det = t.DrsDetectionS;
        for (var l = -t.HalfWidth; l < t.HalfWidth; l += 2)
            ctx.DrawLine(_drsPen, P(t.PointAt(det, l)), P(t.PointAt(det, Math.Min(l + 1, t.HalfWidth))));
        PaintLabel(ctx, "DRS DETECTION", det - 16, 0, 2.6, Color.FromArgb(170, 255, 255, 255));
        foreach (var s in new[] { t.DrsZoneStart, t.DrsZoneStart + t.DrsZoneLength })
            ctx.DrawLine(_drsPen, P(t.PointAt(s, -t.HalfWidth)), P(t.PointAt(s, t.HalfWidth)));
        foreach (var side in new[] { -1.0, 1.0 })
        {
            var lat = side * (t.HalfWidth - 1.2);
            for (var s = 0.0; s < t.DrsZoneLength; s += 12)
                ctx.DrawLine(_drsEdgePen, P(t.PointAt(t.DrsZoneStart + s, lat)), P(t.PointAt(t.DrsZoneStart + s + 6, lat)));
        }

        var labelS = t.DrsZoneStart + 14;
        var lp = t.PointAt(labelS);
        var ang = t.TangentAt(labelS).Angle;
        using (ctx.PushTransform(Matrix.CreateRotation(ang + Math.PI / 2) * Matrix.CreateTranslation(lp.X, lp.Y)))
        {
            var ft = new FormattedText("DRS", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), 5, new ImmutableSolidColorBrush(Color.FromArgb(150, 80, 210, 255)));
            ctx.DrawText(ft, new Point(-ft.Width / 2, -ft.Height / 2));
        }
    }

    private void PaintLabel(DrawingContext ctx, string text, double s, double lateral, double size, Color color)
    {
        var p = _track.PointAt(s, lateral);
        var ang = _track.TangentAt(s).Angle;
        using (ctx.PushTransform(Matrix.CreateRotation(ang) * Matrix.CreateTranslation(p.X, p.Y)))
        {
            var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), size, new ImmutableSolidColorBrush(color));
            ctx.DrawText(ft, new Point(-ft.Width / 2, -ft.Height / 2));
        }
    }

    /// <summary>Animated green chevrons guiding the car from the track into the pit road.</summary>
    public void DrawPitEntryHint(DrawingContext ctx, double time)
    {
        var t = _track;
        var phase = time * 1.5 % 1.0;
        using (ctx.PushOpacity(0.75 + 0.25 * Math.Sin(time * 8)))
        {
            for (var k = 0; k < 8; k++)
            {
                var s = t.PitEntryS - 35 + (k + phase) * 9;
                var lat = s < t.PitEntryS
                    ? t.PitSign * (t.HalfWidth - 2.5)
                    : t.PitRoadLateral(s, t.PitOffset);
                var p = t.PointAt(s, lat);
                var ahead = t.PointAt(s + 3, s + 3 < t.PitEntryS ? lat : t.PitRoadLateral(s + 3, t.PitOffset));
                var dir = (ahead - p).Normalized();
                var side = dir.Perp * 2.8;
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(P(p + dir * 2.4), true);
                    g.LineTo(P(p - dir * 1.2 + side));
                    g.LineTo(P(p - dir * 0.2));
                    g.LineTo(P(p - dir * 1.2 - side));
                    g.EndFigure(true);
                }

                ctx.DrawGeometry(_chevronBrush, null, geo);
            }
        }
    }

    private static readonly ImmutableSolidColorBrush BridgeShadowBrush = new(Color.FromArgb(90, 0, 0, 0));
    private static readonly IPen ParapetPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(150, 150, 160)), 0.9, lineCap: PenLineCap.Flat);
    private static readonly IPen ParapetDarkPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(70, 70, 80)), 0.4, lineCap: PenLineCap.Flat);

    /// <summary>
    /// Bridge deck over the lower section of a figure-of-eight track: shadow on the road below, asphalt deck with
    /// edge lines, and concrete parapets. Draw it after the cars underneath and before the cars on top.
    /// </summary>
    public void DrawBridge(DrawingContext ctx)
    {
        var t = _track;
        if (!t.HasBridge) return;
        var hl = t.BridgeHalfLength;
        var hw = t.HalfWidth;
        var deck = Polyline(i => t.PointAt(t.BridgeS - hl + i * 2), (int)(hl * 2 / 2) + 1, false);

        // Shadow cast on the road below (offset a little, like the sun is up-left).
        using (ctx.PushTransform(Matrix.CreateTranslation(2.2, 2.6)))
            ctx.DrawGeometry(null, new ImmutablePen(BridgeShadowBrush, t.Width + 4, lineCap: PenLineCap.Flat), deck);

        ctx.DrawGeometry(null, new ImmutablePen(Brushes.White, t.Width + 1.0, lineCap: PenLineCap.Flat), deck);
        ctx.DrawGeometry(null, new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(66, 67, 74)), t.Width, lineCap: PenLineCap.Flat), deck);

        foreach (var side in new[] { -1.0, 1.0 })
        {
            var lat = side * (hw + 1.1);
            var wall = Polyline(i => t.PointAt(t.BridgeS - hl + i * 2, lat), (int)(hl * 2 / 2) + 1, false);
            ctx.DrawGeometry(null, ParapetPen, wall);
            var inner = Polyline(i => t.PointAt(t.BridgeS - hl + i * 2, lat - side * 0.45), (int)(hl * 2 / 2) + 1, false);
            ctx.DrawGeometry(null, ParapetDarkPen, inner);
        }

        // Deck ends (expansion joints)
        foreach (var e in new[] { -hl, hl })
            ctx.DrawLine(ParapetDarkPen, P(t.PointAt(t.BridgeS + e, -hw - 1.5)), P(t.PointAt(t.BridgeS + e, hw + 1.5)));
    }

    private static readonly IPen JunctionPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(210, 255, 210, 0)), 0.35);
    private static readonly IPen JunctionEdgePen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(230, 255, 210, 0)), 0.6);

    /// <summary>Level crossing: yellow box-junction grid where the two sections overlap.</summary>
    private void DrawJunction(DrawingContext ctx)
    {
        var t = _track;
        if (!t.HasLevelCrossing) return;
        var hw = t.HalfWidth;
        var sin = Math.Max(0.3, Math.Sqrt(1 - Math.Pow(Vec2.Dot(t.TangentAt(t.CrossingS1), t.TangentAt(t.CrossingS2)), 2)));
        var half = hw / sin; // length of each section inside the other one
        foreach (var c in new[] { t.CrossingS1, t.CrossingS2 })
        {
            for (var d = -half; d <= half + 0.01; d += 2.5)
                ctx.DrawLine(JunctionPen, P(t.PointAt(c + d, -hw)), P(t.PointAt(c + d, hw)));
            foreach (var e in new[] { -half, half })
                ctx.DrawLine(JunctionEdgePen, P(t.PointAt(c + e, -hw)), P(t.PointAt(c + e, hw)));
        }
    }

    public void DrawScenery(DrawingContext ctx, Rect view)
    {
        var kind = _track.Definition.Scenery;
        foreach (var item in _track.Scenery)
        {
            var p = P(item.Position);
            if (p.X < view.Left - 20 || p.X > view.Right + 20 || p.Y < view.Top - 20 || p.Y > view.Bottom + 20) continue;
            var r = item.Size;
            switch (kind)
            {
                case SceneryKind.Trees:
                case SceneryKind.Snow:
                    ctx.DrawEllipse(_sceneryShadow, null, new Point(p.X + r * 0.3, p.Y + r * 0.3), r, r);
                    ctx.DrawEllipse(_sceneryBrush, null, p, r, r);
                    ctx.DrawEllipse(kind == SceneryKind.Snow ? Brushes.White : _sceneryLight, null,
                        new Point(p.X - r * 0.25, p.Y - r * 0.25), r * 0.45, r * 0.45);
                    break;
                case SceneryKind.Rocks:
                    using (ctx.PushTransform(Matrix.CreateRotation(item.Rotation) * Matrix.CreateTranslation(p.X, p.Y)))
                    {
                        ctx.DrawEllipse(_sceneryShadow, null, new Point(r * 0.2, r * 0.25), r, r * 0.65);
                        ctx.DrawEllipse(_sceneryBrush, null, new Point(0, 0), r, r * 0.65);
                        ctx.DrawEllipse(_sceneryLight, null, new Point(-r * 0.2, -r * 0.15), r * 0.5, r * 0.3);
                    }

                    break;
                case SceneryKind.Buildings:
                    using (ctx.PushTransform(Matrix.CreateRotation(item.Rotation) * Matrix.CreateTranslation(p.X, p.Y)))
                    {
                        var size = r * 1.6;
                        ctx.FillRectangle(_sceneryShadow, new Rect(-size + 2, -size * 0.7 + 2, size * 2, size * 1.4));
                        ctx.FillRectangle(_sceneryBrush, new Rect(-size, -size * 0.7, size * 2, size * 1.4));
                        ctx.FillRectangle(_sceneryLight, new Rect(-size * 0.7, -size * 0.4, size * 1.4, size * 0.8));
                    }

                    break;
                case SceneryKind.Cactus:
                    ctx.DrawEllipse(_sceneryShadow, null, new Point(p.X + 1, p.Y + 1), r * 0.5, r * 0.5);
                    ctx.FillRectangle(_sceneryBrush, new Rect(p.X - r * 0.6, p.Y - r * 0.15, r * 1.2, r * 0.3), 1);
                    ctx.FillRectangle(_sceneryBrush, new Rect(p.X - r * 0.15, p.Y - r * 0.6, r * 0.3, r * 1.2), 1);
                    break;
            }
        }
    }
}
