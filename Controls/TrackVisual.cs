using System;
using System.Linq;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using ApexRush.Models;

namespace ApexRush.Controls;

/// <summary>Pre-built geometry and brushes used to draw a track in world coordinates.</summary>
public sealed class TrackVisual
{
    private readonly Track _track;
    // Cut into pieces, so that only those in view are drawn.
    private const int PieceLength = 40; // track samples
    private readonly RibbonMesh _verge = new();
    private readonly RibbonMesh _runOff = new();
    private readonly RibbonMesh _edge = new();
    private readonly RibbonMesh _asphalt = new();
    private readonly RibbonMesh _kerbRed = new();
    private readonly RibbonMesh _kerbWhite = new();
    private readonly RibbonMesh _walls = new();
    private readonly RibbonMesh _wallShadows = new();
    private readonly RibbonMesh _pitEdge = new();
    private readonly RibbonMesh _pitRoad = new();
    private Geometry? _playerBox;
    private int _playerBoxIndex = -1;
    private readonly Geometry _checkerBlack;
    private readonly Geometry _checkerWhite;
    private readonly Geometry _gridMarks;
    private readonly Geometry _pitBoxes;
    private readonly Geometry _pitWall;
    private readonly Geometry _pitEntryLine;
    private readonly Geometry _pitExitLine;
    private readonly IPen _pitExitPen = new ImmutablePen(Brushes.White, 0.4);
    private readonly IPen _pitWallPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(200, 200, 205)), 1.2);
    private readonly IPen _pitEntryPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(255, 220, 60)), 0.6);
    private readonly IPen _playerBoxPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(255, 220, 60)), 0.5);
    private readonly IBrush _chevronBrush = new ImmutableSolidColorBrush(Color.FromRgb(70, 230, 110));

    private readonly Color _vergeColor;
    private static readonly Color RunOffColor = Color.FromRgb(150, 138, 112);
    private static readonly Color AsphaltColor = Color.FromRgb(62, 63, 70);
    private static readonly Color PitLaneColor = Color.FromRgb(78, 79, 86);
    private static readonly Color WallColor = Color.FromRgb(196, 198, 204);
    private static readonly Color WallShadowColor = Color.FromArgb(90, 0, 0, 0);
    private static readonly Color KerbRedColor = Color.FromRgb(210, 30, 30);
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

    /// <summary>Centre line of each sector (<see cref="Track.SectorAt"/>), for the minimap.</summary>
    public Geometry[] SectorLines { get; }

    private static readonly IPen _pitLimitPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(80, 230, 110)), 0.8);
    private readonly RibbonMesh _runOffArea = new();
    private static readonly Color RunOffAreaColor = Color.FromRgb(92, 93, 100); // a little lighter than the track

    public TrackVisual(Track track)
    {
        _track = track;
        var def = track.Definition;
        GrassBrush = new ImmutableSolidColorBrush(def.GrassColor);
        GridPen = new ImmutablePen(new ImmutableSolidColorBrush(Shade(def.GrassColor, 0.93)), 0.5);
        _sceneryBrush = new ImmutableSolidColorBrush(def.SceneryColor);
        _sceneryLight = new ImmutableSolidColorBrush(Shade(def.SceneryColor, 1.35));

        var w = track.Width;
        _vergeColor = Shade(def.GrassColor, 0.82);
        _drsEdgePen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(150, 80, 210, 255)), 0.6, new ImmutableDashStyle([3, 3], 0));

        CentreLine = Polyline(i => track.Points[i], track.Count, true);
        DrsLine = Polyline(i => track.PointAt(track.DrsZoneStart + i * 4), (int)(track.DrsZoneLength / 4), false);

        SectorLines = Enumerable.Range(0, track.SectorCount)
            .Select(n => Polyline(i => track.PointAt(n * track.SectorLength + i * 4), (int)(track.SectorLength / 4) + 1, false)).ToArray();

        // The road: layers on top of each other, each piece ending exactly where the next one starts.
        for (var from = 0; from < track.Count; from += PieceLength)
        {
            var sections = Math.Min(PieceLength, track.Count - from) + 1;
            foreach (var (mesh, half) in new[] { (_verge, w / 2 + 4.5), (_runOff, w / 2 + Physics.RunOffWidth), (_edge, w / 2 + 0.5), (_asphalt, w / 2) })
                mesh.Add(Strip(from, sections, -half, half));
        }

        // Asphalt run-off areas, under the white line and the kerbs.
        foreach (var (side, points) in track.Definition.RunOffs)
        {
            var strip = new List<(Vec2, Vec2)>();
            for (var at = points[0].S; at <= points[^1].S; at += Track.Spacing)
            {
                Vec2 inner = track.PointAt(at, side * (track.HalfWidth - 1)), outer = track.PointAt(at, side * (track.HalfWidth + track.RunOffWidth(side, at)));
                strip.Add(side < 0 ? (outer, inner) : (inner, outer));
            }

            _runOffArea.Add(strip.ToArray());
        }

        // Kerbs on both edges wherever the track bends: red stripes on a white strip.
        const int seg = 2; // samples per stripe (4 m)
        for (var from = 0; from < track.Count; from += PieceLength)
        {
            var red = new List<(Vec2, Vec2)[]>();
            var white = new List<(Vec2, Vec2)[]>();
            for (var i = from; i < Math.Min(from + PieceLength, track.Count); i += seg)
            {
                if (Math.Abs(track.Curvature[i]) < 1.0 / 220) continue;
                foreach (var side in new[] { -1.0, 1.0 })
                {
                    var stripe = Strip(i, seg + 1, side * track.HalfWidth - 0.6, side * track.HalfWidth + 0.6);
                    white.Add(stripe);
                    if (i / seg % 2 == 0) red.Add(stripe);
                }
            }

            _kerbRed.Add(red);
            _kerbWhite.Add(white);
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
        var pts = new List<Vec2>();
        for (var s = track.PitEntryS; s <= track.PitExitS; s += 2) pts.Add(track.PitPointAt(s, track.PitRoadLateral(s, off)));
        AddLine(_pitEdge, pts, 8.8, true);
        AddLine(_pitRoad, pts, 8, true);

        // Pit wall between the track and the pit lane.
        var wallLat = sign * (track.HalfWidth + 3.6);
        // Only where the pit lane runs beside the straight: grass lies between them where it goes its own way.
        double wallFrom = track.PitWallFromS, wallTo = track.PitWallToS;
        _pitWall = Polyline(i => track.PointAt(wallFrom + i * 2, wallLat), (int)((wallTo - wallFrom) / 2), false);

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

        // Exit line: cars coming out of the pits cannot cross it.
        _pitExitLine = Polyline(i => track.PointAt(track.PitExitLineStartS + i * 2, track.PitExitLineLateral(track.PitExitLineStartS + i * 2)),
            (int)((track.PitExitLineEndS - track.PitExitLineStartS) / 2) + 1, false);

        // Entry gate: dashed line along the track edge where cars may turn into the pit road.
        _pitEntryLine = new StreamGeometry();
        using (var g = ((StreamGeometry)_pitEntryLine).Open())
        {
            for (var s = track.PitEntryS - 4; s < track.PitEntryS + 32; s += 4)
                Line(g, track.PointAt(s, sign * (track.HalfWidth + 0.2)), track.PointAt(s + 2, sign * (track.HalfWidth + 0.2)));
        }

        // Barriers of a street circuit: 1 m thick, their face at the wall offset. A new run wherever the wall has a gap.
        if (track.HasWalls)
        {
            foreach (var side in new[] { -1, 1 })
            {
                var run = new List<Vec2>();
                var start = 0;
                while (start < track.Count && !double.IsNaN(track.WallAt(start, side))) start++; // begin in a gap
                if (start == track.Count) start = 0;
                for (var k = 0; k <= track.Count; k++)
                {
                    var i = (start + k) % track.Count;
                    var lat = track.WallAt(i, side);
                    var prev = track.WallAt(i - 1, side);
                    var step = !double.IsNaN(lat) && !double.IsNaN(prev) && Math.Abs(lat - prev) > 0.3 && track.Definition.WallSections.Length == 0; // a wall on part of the track angles in instead
                    if (run.Count > 0 && (double.IsNaN(lat) || step))
                    {
                        if (step) run.Add(track.Points[i] + track.Normals[i] * (prev + side * 0.5));
                        AddWall(run);
                        run.Clear();
                    }

                    if (!double.IsNaN(lat)) run.Add(track.Points[i] + track.Normals[i] * (lat + side * 0.5));
                }

                AddWall(run);
            }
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

    /// <summary>Cross-sections of the track from sample <paramref name="from"/>, between two distances from the centre line.</summary>
    private (Vec2 Left, Vec2 Right)[] Strip(int from, int sections, double left, double right)
    {
        var strip = new (Vec2, Vec2)[sections];
        for (var k = 0; k < sections; k++)
        {
            var i = (from + k) % _track.Count;
            strip[k] = (_track.Points[i] + _track.Normals[i] * left, _track.Points[i] + _track.Normals[i] * right);
        }

        return strip;
    }

    /// <summary>A line of the given width through the points, with flat or round ends, cut into pieces that end exactly where the next one starts.</summary>
    private static void AddLine(RibbonMesh mesh, List<Vec2> points, double width, bool round = false)
    {
        var sections = new (Vec2, Vec2)[points.Count];
        for (var i = 0; i < points.Count; i++)
        {
            var side = (points[Math.Min(i + 1, points.Count - 1)] - points[Math.Max(i - 1, 0)]).Normalized().Perp * (width / 2);
            sections[i] = (points[i] - side, points[i] + side);
        }

        for (var from = 0; from < points.Count - 1; from += PieceLength)
            mesh.Add(sections[from..Math.Min(from + PieceLength + 1, points.Count)]);
        if (!round || points.Count < 2) return;
        mesh.Add(RoundEnd(points[0], (points[0] - points[1]).Normalized(), width / 2));
        mesh.Add(RoundEnd(points[^1], (points[^1] - points[^2]).Normalized(), width / 2));
    }

    /// <summary>Half a disc at the end of a line, on the side of <paramref name="outward"/>.</summary>
    private static (Vec2, Vec2)[] RoundEnd(Vec2 centre, Vec2 outward, double radius)
    {
        var sections = new (Vec2, Vec2)[13];
        for (var i = 0; i < sections.Length; i++)
        {
            var angle = Math.PI / 2 * Math.Min(i / 12.0, 0.995); // not quite to the tip: a section needs a width
            var middle = centre + outward * (radius * Math.Sin(angle));
            var side = outward.Perp * (radius * Math.Cos(angle));
            sections[i] = (middle - side, middle + side);
        }

        return sections;
    }

    /// <summary>One run of a barrier, and its shadow.</summary>
    private void AddWall(List<Vec2> run)
    {
        AddLine(_wallShadows, run, 1.6);
        AddLine(_walls, run, 1.0);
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

    public void DrawTrack(DrawingContext ctx, Rect view, int playerBox)
    {
        var tr = _track;
        ctx.Custom(new RibbonMesh.Drawing(view, Zoom).Add(_verge, _vergeColor).Add(_runOff, RunOffColor).Add(_runOffArea, RunOffAreaColor) // under the pit road, so its junctions stay clean
            .Add(_pitEdge, Colors.White).Add(_pitRoad, Wet(PitLaneColor)));
        ctx.DrawGeometry(null, _markPen, _pitBoxes);
        ctx.DrawGeometry(null, _pitWallPen, _pitWall);

        // The player's own pit box.
        if (_playerBox == null || _playerBoxIndex != playerBox)
        {
            var bs = tr.PitBoxS(playerBox);
            var hb = Track.PitBoxSpacing / 2 - 0.4;
            var box = new StreamGeometry();
            using (var g = box.Open())
            {
                var o = tr.PitOffset + tr.PitSign * 0.3;
                var o2 = tr.PitOffset + tr.PitSign * 3.7;
                Quad(g, tr.PointAt(bs - hb, o), tr.PointAt(bs - hb, o2), tr.PointAt(bs + hb, o2), tr.PointAt(bs + hb, o));
            }

            _playerBox = box;
            _playerBoxIndex = playerBox;
        }

        ctx.DrawGeometry(null, _playerBoxPen, _playerBox);
        ctx.Custom(new RibbonMesh.Drawing(view, Zoom).Add(_edge, Colors.White).Add(_asphalt, Wet(AsphaltColor)));
        DrawPuddles(ctx, view);
        ctx.Custom(new RibbonMesh.Drawing(view, Zoom).Add(_kerbWhite, Colors.White).Add(_kerbRed, KerbRedColor));
        ctx.DrawGeometry(Brushes.White, null, _checkerWhite);
        ctx.DrawGeometry(Brushes.Black, null, _checkerBlack);
        ctx.DrawGeometry(null, _markPen, _gridMarks);
        ctx.DrawGeometry(null, _pitEntryPen, _pitEntryLine);
        ctx.DrawGeometry(null, _pitExitPen, _pitExitLine);
        if (tr.HasWalls)
        {
            using (ctx.PushTransform(Matrix.CreateTranslation(0.5, 0.7))) ctx.Custom(new RibbonMesh.Drawing(view, Zoom).Add(_wallShadows, WallShadowColor));
            ctx.Custom(new RibbonMesh.Drawing(view, Zoom).Add(_walls, WallColor));
        }

        DrawJunction(ctx);
        PaintLabel(ctx, view, "PIT IN", tr.PitEntryS + 18, tr.PitRoadLateral(tr.PitEntryS + 18, tr.PitOffset), 3.2, Color.FromArgb(200, 255, 220, 60), inPits: true);
        if (tr.PitLimitEndS < tr.PitReleaseS) // end of the speed limit: a line across the pit road
            ctx.DrawLine(_pitLimitPen, P(tr.PitPointAt(tr.PitLimitEndS, tr.PitOffset - 4)), P(tr.PitPointAt(tr.PitLimitEndS, tr.PitOffset + 4)));
        PaintLabel(ctx, view, "PIT OUT", tr.PitExitS - 22, tr.PitRoadLateral(tr.PitExitS - 22, tr.PitOffset), 3.2, Color.FromArgb(200, 255, 255, 255), inPits: true);

        // DRS: dashed detection line before the zone, then zone start/end lines, dashed edges and painted labels.
        var t = _track;
        var det = t.DrsDetectionS;
        for (var l = -t.HalfWidth; l < t.HalfWidth; l += 2)
            ctx.DrawLine(_drsPen, P(t.PointAt(det, l)), P(t.PointAt(det, Math.Min(l + 1, t.HalfWidth))));
        PaintLabel(ctx, view, "DRS DETECTION", det - 16, 0, 2.6, Color.FromArgb(170, 255, 255, 255));
        foreach (var s in new[] { t.DrsZoneStart, t.DrsZoneStart + t.DrsZoneLength })
            ctx.DrawLine(_drsPen, P(t.PointAt(s, -t.HalfWidth)), P(t.PointAt(s, t.HalfWidth)));
        foreach (var side in new[] { -1.0, 1.0 })
        {
            var lat = side * (t.HalfWidth - 1.2);
            for (var s = 0.0; s < t.DrsZoneLength; s += 12)
            {
                var a = P(t.PointAt(t.DrsZoneStart + s, lat));
                if (view.Contains(a)) ctx.DrawLine(_drsEdgePen, a, P(t.PointAt(t.DrsZoneStart + s + 6, lat)));
            }
        }

        PaintLabel(ctx, view, "DRS", t.DrsZoneStart + 14, 0, 5, Color.FromArgb(150, 80, 210, 255), Math.PI / 2);
    }

    /// <summary>Water on the asphalt, 0..1: it gets darker, and puddles shine once it is well wet.</summary>
    public double Wetness { get; set; }

    /// <summary>Pixels per metre, for the width of the soft edges.</summary>
    public double Zoom { get; set; } = 6;

    private static readonly IBrush PuddleBrush = new ImmutableSolidColorBrush(Color.FromRgb(150, 185, 225));
    private readonly List<(Vec2 Position, double Angle, double Length, double Width)> _puddles = new();

    private static ImmutableSolidColorBrush WaterBrush(double wetness) => new ImmutableSolidColorBrush(Color.FromArgb((byte)(165 * wetness), 14, 22, 42));

    /// <summary>The colour of asphalt with the water on it.</summary>
    private Color Wet(Color dry)
    {
        var a = 165 / 255.0 * Wetness;
        static byte Mix(byte dry, byte wet, double a) => (byte)(dry + (wet - dry) * a);
        return Color.FromRgb(Mix(dry.R, 14, a), Mix(dry.G, 22, a), Mix(dry.B, 42, a));
    }

    private void DrawPuddles(DrawingContext ctx, Rect view)
    {
        var shine = Math.Clamp((Wetness - 0.35) / 0.65, 0, 1);
        if (shine <= 0) return;
        if (_puddles.Count == 0)
        {
            var rnd = new Random(7); // always the same puddles
            for (var s = 0.0; s < _track.Length; s += 5 + 9 * rnd.NextDouble())
                _puddles.Add((_track.PointAt(s, (rnd.NextDouble() * 2 - 1) * (_track.HalfWidth - 1.5)), _track.TangentAt(s).Angle,
                    1 + 2.6 * rnd.NextDouble(), 0.3 + 0.6 * rnd.NextDouble()));
        }

        using (ctx.PushOpacity(0.3 * shine))
            foreach (var (position, angle, length, width) in _puddles)
            {
                if (!view.Contains(P(position))) continue;
                using (ctx.PushTransform(Matrix.CreateRotation(angle) * Matrix.CreateTranslation(position.X, position.Y)))
                    ctx.DrawEllipse(PuddleBrush, null, new Point(0, 0), length, width);
            }
    }

    private void PaintLabel(DrawingContext ctx, Rect view, string text, double s, double lateral, double size, Color color, double turn = 0, bool inPits = false)
    {
        var p = inPits ? _track.PitPointAt(s, lateral) : _track.PointAt(s, lateral);
        if (!view.Contains(P(p))) return; // the view has a 20 m margin, more than half a label
        var ang = (inPits ? _track.PitTangentAt(s) : _track.TangentAt(s)).Angle + turn;
        using (ctx.PushTransform(Matrix.CreateRotation(ang) * Matrix.CreateTranslation(p.X, p.Y)))
        {
            var ft = TextCache.Get(text, size, new ImmutableSolidColorBrush(color), true);
            ft.Draw(ctx, new Point(-ft.Width / 2, -ft.Height / 2));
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
                var p = t.PitPointAt(s, lat);
                var ahead = t.PitPointAt(s + 3, s + 3 < t.PitEntryS ? lat : t.PitRoadLateral(s + 3, t.PitOffset));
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
        if (Wetness > 0) ctx.DrawGeometry(null, new ImmutablePen(WaterBrush(Wetness), t.Width, lineCap: PenLineCap.Flat), deck);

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
