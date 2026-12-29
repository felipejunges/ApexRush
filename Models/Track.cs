using System;
using System.Collections.Generic;
using System.Linq;

namespace ApexRush.Models;

public readonly record struct SceneryItem(Vec2 Position, double Size, double Rotation);

/// <summary>
/// Runtime track: uniformly sampled centre line (s = 0 at the start/finish line),
/// an optimised racing line for the AI, the DRS zone and pit lane.
/// </summary>
public sealed class Track
{
    public const double Spacing = 2.0;

    public TrackDefinition Definition { get; }
    public double Width { get; }
    public double HalfWidth => Width / 2;
    public double Length { get; }
    public int Count { get; }

    public Vec2[] Points { get; }
    public Vec2[] Tangents { get; }
    public Vec2[] Normals { get; }

    /// <summary>Lateral offset of the racing line from the centre line (along Normals).</summary>
    public double[] LineOffset { get; }

    /// <summary>Absolute curvature radius of the racing line at each sample.</summary>
    public double[] LineRadius { get; }

    /// <summary>Signed curvature of the centre line (for kerbs).</summary>
    public double[] Curvature { get; }

    public double DrsZoneStart { get; }
    public double DrsZoneLength { get; }

    /// <summary>Distance before the DRS zone where the gap to the car ahead is measured.</summary>
    public const double DrsDetectionDistance = 110;

    /// <summary>DRS detection line: crossing it within <see cref="Race.DrsGapSeconds"/> of the car ahead allows DRS in the zone.</summary>
    public double DrsDetectionS => WrapS(DrsZoneStart - DrsDetectionDistance);

    /// <summary>Did a car moving from <paramref name="from"/> to <paramref name="to"/> cross point <paramref name="s"/> going forward?</summary>
    public bool CrossedForward(double from, double to, double s)
    {
        var moved = WrapS(to - from);
        return moved < Length / 2 && WrapS(s - from) < moved;
    }

    // Pit lane. Positions are signed distances relative to the start/finish line (negative = before it).
    public const double PitTransition = 45;
    public const double PitBoxSpacing = 9;

    /// <summary>Where the pit road leaves the track edge.</summary>
    public double PitEntryS { get; }

    /// <summary>Where the pit road rejoins the track.</summary>
    public double PitExitS { get; }

    public double PitLaneStartS => PitEntryS + PitTransition;
    public double PitLaneEndS => PitExitS - PitTransition;

    /// <summary>+1 / -1: side of the track (along the normals) the pit lane is on.</summary>
    public int PitSign { get; }

    /// <summary>Lateral offset of the pit lane centre.</summary>
    public double PitOffset { get; }

    /// <summary>Lateral offset of the fast lane cars drive along in the pit lane.</summary>
    public double PitDriveLateral => PitOffset - PitSign * 1.5;

    /// <summary>Lateral offset of the pit boxes (outer side of the lane).</summary>
    public double PitBoxLateral => PitOffset + PitSign * 1.8;

    /// <summary>Where the row of pit boxes begins: always on the main straight, even with an earlier pit entry.</summary>
    public double PitBoxesStartS { get; }

    /// <summary>End of the working area on the main straight; the safety car parks here.</summary>
    public double PitBoxesEndS { get; }

    public int PitBoxCount { get; }

    /// <summary>"LEFT" or "RIGHT" relative to the driving direction.</summary>
    public string PitSideText => PitSign > 0 ? "RIGHT" : "LEFT";

    public List<SceneryItem> Scenery { get; } = new();
    public double MinX { get; private set; }
    public double MinY { get; private set; }
    public double MaxX { get; private set; }
    public double MaxY { get; private set; }

    public int CornerCount { get; }

    public Track(TrackDefinition def)
    {
        Definition = def;
        Width = def.Width;
        var cps = def.ControlPoints;
        var n = cps.Length;

        // 1. Dense centripetal Catmull-Rom polyline.
        const int sub = 60;
        var dense = new List<Vec2>(n * sub);
        var cpDenseIndex = new int[n];
        for (var i = 0; i < n; i++)
        {
            cpDenseIndex[i] = dense.Count;
            var p0 = cps[(i - 1 + n) % n];
            var p1 = cps[i];
            var p2 = cps[(i + 1) % n];
            var p3 = cps[(i + 2) % n];
            for (var k = 0; k < sub; k++) dense.Add(CatmullRom(p0, p1, p2, p3, k / (double)sub));
        }

        var cum = new double[dense.Count + 1];
        for (var i = 0; i < dense.Count; i++)
            cum[i + 1] = cum[i] + (dense[(i + 1) % dense.Count] - dense[i]).Length;
        var rawLength = cum[^1];

        // Start line 40% along the main straight (control point 0 -> 1).
        var sP0 = cum[cpDenseIndex[0]];
        var sP1 = cum[cpDenseIndex[1]];
        var sLine = sP0 + 0.42 * (sP1 - sP0);

        Count = (int)Math.Round(rawLength / Spacing);
        Length = Count * Spacing;
        var scale = rawLength / Length;
        Points = new Vec2[Count];
        var j = 0;
        for (var i = 0; i < Count; i++)
        {
            var s = (sLine + i * Spacing * scale) % rawLength;
            if (i == 0 || s < cum[j]) j = 0;
            while (j < dense.Count - 1 && cum[j + 1] < s) j++;
            var a = dense[j];
            var b = dense[(j + 1) % dense.Count];
            var segLen = cum[j + 1] - cum[j];
            var t = segLen > 1e-9 ? (s - cum[j]) / segLen : 0;
            Points[i] = Vec2.Lerp(a, b, t);
        }

        Tangents = new Vec2[Count];
        Normals = new Vec2[Count];
        for (var i = 0; i < Count; i++)
        {
            var t = (Points[(i + 1) % Count] - Points[(i - 1 + Count) % Count]).Normalized();
            Tangents[i] = t;
            Normals[i] = t.Perp;
        }

        Curvature = ComputeCurvature(Points, 3);

        // DRS zone covers the main straight (with margins), pit lane sits beside it.
        var straightBefore = (sLine - sP0) / scale;
        var straightAfter = (sP1 - sLine) / scale;
        DrsZoneStart = Length - straightBefore + 30;
        DrsZoneLength = straightBefore + straightAfter - 90;
        PitSign = def.PitSide >= 0 ? 1 : -1;
        var entryOnStraight = -Math.Min(140, straightBefore * 0.78);
        PitEntryS = def.PitEntryBefore > 0 ? -def.PitEntryBefore : entryOnStraight;
        PitBoxesStartS = entryOnStraight + PitTransition + 15;
        var exitOnStraight = Math.Min(160, straightAfter * 0.7);
        PitExitS = def.PitExitAfter > 0 ? def.PitExitAfter : exitOnStraight;
        PitBoxesEndS = exitOnStraight - PitTransition;
        PitOffset = PitSign * (HalfWidth + 9);
        PitExitLineEndS = PitExitS + Math.Clamp(straightAfter - PitExitS, 40, 100);
        PitBoxCount = Math.Max(1, (int)((PitBoxesEndS - PitBoxesStartS - 15) / PitBoxSpacing));
        BuildPitShortcuts();
        BuildPitWalls();

        if (def.HasBridge || def.HasLevelCrossing) FindCrossover(def.HasBridge);

        // 2. Racing line: minimum curvature inside the track limits (outside - apex - outside).
        var maxOff = HalfWidth - 2.4;
        LineOffset = ComputeRacingLine(maxOff);
        var line = new Vec2[Count];
        for (var i = 0; i < Count; i++) line[i] = Points[i] + Normals[i] * LineOffset[i];
        var lineK = ComputeCurvature(line, 4);
        LineRadius = new double[Count];
        for (var i = 0; i < Count; i++) LineRadius[i] = 1.0 / Math.Max(Math.Abs(lineK[i]), 1e-4);

        // Corner count: contiguous regions of significant curvature of the track itself (not the racing line,
        // which straightens kinks and chicanes).
        var inCorner = false;
        for (var i = 0; i < Count; i++)
        {
            var c = Math.Abs(Curvature[i]) > 1.0 / 140;
            if (c && !inCorner) CornerCount++;
            inCorner = c;
        }

        FindBrakeBoards();
        BuildWalls(def.WallMargin > 0 || def.OuterWall ? def.WallMargin : double.NaN, def.OuterWall);
        ComputeBounds();
        GenerateScenery();
    }

    /// <summary>
    /// The minimum-curvature line: the path through the track limits whose curvature is as small as possible
    /// everywhere, which is what lets a car carry the most speed. It swings out wide before a corner, clips the
    /// apex and runs out wide again on the exit, and straightens chicanes. (A line that only minimises its
    /// length would hug the inside instead.)
    /// Solved by relaxation: each point moves to where it would make the bend through its neighbours smoothest
    /// (biharmonic stencil), clamped to the track. It starts on a coarse grid (16 m) so the long sweeps settle
    /// quickly, then refines down to the 2 m points.
    /// </summary>
    private double[] ComputeRacingLine(double maxOff)
    {
        var offsets = new double[Count];
        foreach (var (stride, iterations) in new[] { (8, 3000), (4, 1200), (2, 600), (1, 400) })
        {
            var m = Count / stride;
            var idx = new int[m];
            for (var j = 0; j < m; j++) idx[j] = (int)Math.Round((double)j * Count / m) % Count;
            var o = new double[m];
            for (var j = 0; j < m; j++) o[j] = offsets[idx[j]];
            var x = new Vec2[m];
            for (var j = 0; j < m; j++) x[j] = Points[idx[j]] + Normals[idx[j]] * o[j];
            for (var it = 0; it < iterations; it++)
            {
                for (var j = 0; j < m; j++)
                {
                    var a2 = x[(j - 2 + m) % m];
                    var a1 = x[(j - 1 + m) % m];
                    var b1 = x[(j + 1) % m];
                    var b2 = x[(j + 2) % m];
                    var target = (4 * (a1 + b1) - (a2 + b2)) / 6;
                    var p = idx[j];
                    o[j] = Math.Clamp(Vec2.Dot(target - Points[p], Normals[p]), -maxOff, maxOff);
                    x[j] = Points[p] + Normals[p] * o[j];
                }
            }

            // Back to every point (linear between the samples) for the next, finer pass.
            for (var j = 0; j < m; j++)
            {
                var i0 = idx[j];
                var i1 = idx[(j + 1) % m];
                var span = (i1 - i0 + Count) % Count;
                if (span == 0) span = Count;
                for (var k = 0; k < span; k++) offsets[(i0 + k) % Count] = o[j] + (o[(j + 1) % m] - o[j]) * k / span;
            }
        }

        return offsets;
    }

    private static double[] ComputeCurvature(Vec2[] pts, int span)
    {
        var count = pts.Length;
        var raw = new double[count];
        for (var i = 0; i < count; i++)
        {
            var a = pts[(i - span + count) % count];
            var b = pts[i];
            var c = pts[(i + span) % count];
            var ang1 = (b - a).Angle;
            var ang2 = (c - b).Angle;
            var d = MathUtil.WrapAngle(ang2 - ang1);
            var len = ((b - a).Length + (c - b).Length) * 0.5;
            raw[i] = d / Math.Max(len, 1e-6);
        }

        // Smooth
        var res = new double[count];
        const int w = 4;
        for (var i = 0; i < count; i++)
        {
            double sum = 0;
            for (var o = -w; o <= w; o++) sum += raw[(i + o + count) % count];
            res[i] = sum / (2 * w + 1);
        }

        return res;
    }

    private static Vec2 CatmullRom(Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3, double u)
    {
        static double Tj(double ti, Vec2 a, Vec2 b) => ti + Math.Max(Math.Sqrt((b - a).Length), 1e-4);
        const double t0 = 0;
        var t1 = Tj(t0, p0, p1);
        var t2 = Tj(t1, p1, p2);
        var t3 = Tj(t2, p2, p3);
        var t = t1 + (t2 - t1) * u;
        var a1 = (t1 - t) / (t1 - t0) * p0 + (t - t0) / (t1 - t0) * p1;
        var a2 = (t2 - t) / (t2 - t1) * p1 + (t - t1) / (t2 - t1) * p2;
        var a3 = (t3 - t) / (t3 - t2) * p2 + (t - t2) / (t3 - t2) * p3;
        var b1 = (t2 - t) / (t2 - t0) * a1 + (t - t0) / (t2 - t0) * a2;
        var b2 = (t3 - t) / (t3 - t1) * a2 + (t - t1) / (t3 - t1) * a3;
        return (t2 - t) / (t2 - t1) * b1 + (t - t1) / (t2 - t1) * b2;
    }

    private void ComputeBounds()
    {
        MinX = MinY = double.MaxValue;
        MaxX = MaxY = double.MinValue;
        foreach (var p in Points)
        {
            MinX = Math.Min(MinX, p.X);
            MinY = Math.Min(MinY, p.Y);
            MaxX = Math.Max(MaxX, p.X);
            MaxY = Math.Max(MaxY, p.Y);
        }
    }

    private void GenerateScenery()
    {
        var rnd = new Random(Definition.Name.Length * 7919 + (int)Length);
        var margin = 250;
        var target = (int)((MaxX - MinX + 2 * margin) * (MaxY - MinY + 2 * margin) / 2200);
        var attempts = 0;
        while (Scenery.Count < target && attempts++ < target * 6)
        {
            var p = new Vec2(MinX - margin + rnd.NextDouble() * (MaxX - MinX + 2 * margin),
                MinY - margin + rnd.NextDouble() * (MaxY - MinY + 2 * margin));
            var size = 3 + rnd.NextDouble() * 6;
            if (DistanceToCentre(p) < HalfWidth + 14 + size) continue;
            if (DistanceToPitLane(p) < 14 + size) continue;
            if (NearRunOff(p, 6 + size)) continue;
            Scenery.Add(new SceneryItem(p, size, rnd.NextDouble() * Math.PI));
        }
    }

    /// <summary>A distance board beside the track: <see cref="Distance"/> metres before a braking corner.</summary>
    public readonly record struct BrakeBoard(double S, int Side, int Distance)
    {
        public Vec2 Position(Track t) => t.PointAt(S, Side * (t.HalfWidth + 4.5));
    }

    /// <summary>150 / 100 / 50 m boards before every corner that needs real braking.</summary>
    public List<BrakeBoard> BrakeBoards { get; } = new();

    /// <summary>
    /// Finds the braking zones with a simple speed profile along the racing line (corner speed from a fresh tyre's
    /// grip, braking and acceleration limits) and puts boards before the end of each zone, i.e. where the car
    /// turns in. Only corners that need at least ~55 km/h of braking after a straight long enough for the boards.
    /// The boards stand on the outside of the corner, unless the pit lane is there.
    /// </summary>
    private void FindBrakeBoards()
    {
        const double accel = 9, decel = Physics.BrakeDecel * 0.85, minDrop = 15;
        var v = new double[Count];
        for (var i = 0; i < Count; i++) v[i] = Math.Min(Physics.TopSpeed, Math.Sqrt(Physics.BaseGrip * 0.95 * LineRadius[i]));
        for (var pass = 0; pass < 2; pass++) // two laps so the profile wraps around the start line
        {
            for (var i = Count - 1; i >= 0; i--) v[i] = Math.Min(v[i], Math.Sqrt(v[(i + 1) % Count] * v[(i + 1) % Count] + 2 * decel * Spacing));
            for (var i = 0; i < Count; i++)
            {
                var prev = v[(i - 1 + Count) % Count];
                v[i] = Math.Min(v[i], Math.Sqrt(prev * prev + 2 * accel * Spacing));
            }
        }

        // Braking zones: runs where the speed falls. The top of the run is the braking point, the bottom the corner.
        var start = 0;
        while (start < Count && (v[(start + 1) % Count] < v[start] || v[start] < v[(start - 1 + Count) % Count])) start++; // begin on a rise
        if (start >= Count) return;
        var top = -1;
        double lastCorner = double.NegativeInfinity;
        for (var k = 1; k <= Count; k++)
        {
            var i = (start + k) % Count;
            var falling = v[i] < v[(i - 1 + Count) % Count] - 1e-9;
            if (falling && top < 0) top = (i - 1 + Count) % Count;
            if (!falling && top >= 0)
            {
                var corner = (i - 1 + Count) % Count;
                var drop = v[top] - v[corner];
                var cornerS = corner * Spacing;
                var zone = ((corner - top + Count) % Count) * Spacing;
                var straightBefore = double.IsNegativeInfinity(lastCorner) ? double.MaxValue
                    : ((top - (int)(lastCorner / Spacing) + Count) % Count) * Spacing + zone;
                if (drop >= minDrop && straightBefore >= 160)
                {
                    // The apex is just after the end of braking: the racing line is on the inside there.
                    var apex = (corner + (int)(15 / Spacing)) % Count;
                    var side = LineOffset[apex] > 0 ? -1 : 1;
                    foreach (var dist in new[] { 150, 100, 50 })
                    {
                        var s = WrapS(cornerS - dist);
                        var sd = side;
                        if (DistanceToPitLane(PointAt(s, sd * (HalfWidth + 4.5))) < 10) sd = -sd;
                        BrakeBoards.Add(new BrakeBoard(s, sd, dist));
                    }
                }

                if (drop >= 6) lastCorner = cornerS; // a short lift in a fast bend is not a corner before this one
                top = -1;
            }
        }
    }

    private double[]? _referenceSpeed;

    /// <summary>
    /// Time (s) a quick car on fresh softs needs on the racing line for the next <paramref name="ds"/> metres of the lap from
    /// <paramref name="s"/> on; slower in the corners with less <paramref name="grip"/>. See <see cref="TrackLimits"/>.
    /// </summary>
    public double ReferenceTime(double s, double ds, double grip)
    {
        _referenceSpeed ??= ReferenceSpeeds();
        var time = 0.0;
        // Normally one short step; a long one only after a big shortcut.
        for (var done = 0.0; done < Math.Abs(ds); done += Spacing)
        {
            var i = Wrap((int)Math.Round((s - Math.Sign(ds) * done) / Spacing));
            var v = _referenceSpeed[i];
            if (v < 0.8 * Physics.TopSpeed) v *= Math.Sqrt(Math.Clamp(grip, 0.3, 1));
            time += Math.Min(Spacing, Math.Abs(ds) - done) / v;
        }

        return ds < 0 ? -time : time;
    }

    /// <summary>Speed along the lap (metres of centre line per second) of a car on the racing line.</summary>
    private double[] ReferenceSpeeds()
    {
        const double decel = Physics.BrakeDecel * 0.85;
        var v = new double[Count];
        for (var i = 0; i < Count; i++) v[i] = Math.Min(Physics.TopSpeed, Math.Sqrt(Physics.BaseGrip * 0.95 * LineRadius[i]));
        for (var pass = 0; pass < 2; pass++) // two laps so the profile wraps around the start line
        {
            for (var i = Count - 1; i >= 0; i--) v[i] = Math.Min(v[i], Math.Sqrt(v[(i + 1) % Count] * v[(i + 1) % Count] + 2 * decel * Spacing));
            for (var i = 0; i < Count; i++)
            {
                var prev = v[(i - 1 + Count) % Count];
                v[i] = Math.Min(v[i], Math.Sqrt(prev * prev + 2 * Physics.EngineAccel * Math.Max(0.02, 1 - prev / (Physics.TopSpeed * 1.05)) * Spacing));
            }
        }

        // The racing line is shorter than the centre line in the corners.
        var speeds = new double[Count];
        for (var i = 0; i < Count; i++)
        {
            int a = Wrap(i - 1), b = Wrap(i + 1);
            var line = (Points[b] + Normals[b] * LineOffset[b] - Points[a] - Normals[a] * LineOffset[a]).Length;
            speeds[i] = v[i] * 2 * Spacing / Math.Max(0.5, line);
        }

        return speeds;
    }

    // ---- Barriers: the pit wall on every track, more on street circuits
    /// <summary>Lateral offset of the wall face at each sample, on the left (-) and right (+) side; NaN where there is no wall.</summary>
    public double[] WallLeft { get; private set; } = [];

    public double[] WallRight { get; private set; } = [];

    /// <summary>Wall face (lateral offset) on side <paramref name="side"/> (-1 / +1) at sample <paramref name="i"/>; NaN: open.</summary>
    public double WallAt(int i, int side) => side < 0 ? WallLeft[Wrap(i)] : WallRight[Wrap(i)];

    /// <summary>
    /// Walls <paramref name="margin"/> metres beyond both edges (NaN: none; only the outer one with <paramref name="outerOnly"/>). Not on the pit side beside the pit road:
    /// <see cref="PitWalls"/> stand there, with openings where the pit road leaves and rejoins the track. No wall where it would
    /// stand on another part of the track (sections running side by side).
    /// </summary>
    private void BuildWalls(double margin, bool outerOnly)
    {
        var left = WallLeft = new double[Count];
        var right = WallRight = new double[Count];
        // Outside of the loop: the side whose normal points away from the centre on most of the lap.
        var centre = new Vec2(Points.Average(p => p.X), Points.Average(p => p.Y));
        var outer = Enumerable.Range(0, Count).Sum(i => Vec2.Dot(Points[i] - centre, Normals[i])) >= 0 ? 1 : -1;
        for (var i = 0; i < Count; i++)
        {
            var s = SignedS(i * Spacing);
            foreach (var side in new[] { -1, 1 })
            {
                var lat = outerOnly && side != outer ? double.NaN : side * (HalfWidth + (Definition.WallSections.Length > 0 ? SectionMargin(side, s) : margin)); // NaN: open
                if (side == PitSign && s > PitEntryS - 6 && s < PitExitS + 6)
                    lat = double.NaN; // the pit wall: PitWalls
                (side < 0 ? left : right)[i] = OnOtherPart(i, lat) ? double.NaN : lat;
            }
        }
    }

    /// <summary>Beside sample <paramref name="i"/>, at this lateral, is another part of the track.</summary>
    private bool OnOtherPart(int i, double lateral)
    {
        if (double.IsNaN(lateral)) return false;
        var p = Points[i] + Normals[i] * lateral;
        for (var j = 0; j < Count; j++)
            if (Math.Abs(i - j) >= 20 && Count - Math.Abs(i - j) >= 20 && (Points[j] - p).LengthSquared < (HalfWidth + 1.5) * (HalfWidth + 1.5)) return true;
        return false;
    }

    /// <summary>How far (m) beyond the edge the wall of <see cref="TrackDefinition.WallSections"/> stands here; NaN: no wall.</summary>
    private double SectionMargin(int side, double s) => Along(Definition.WallSections, side, s);

    /// <summary>Width (m) of the asphalt run-off beyond the edge of the track; 0: none.</summary>
    public double RunOffWidth(int side, double s) => Along(Definition.RunOffs, side, s) is var w && double.IsNaN(w) ? 0 : w;

    /// <summary>On an asphalt run-off (<see cref="TrackDefinition.RunOffs"/>).</summary>
    public bool OnRunOff(double s, double lateral) =>
        Definition.RunOffs.Length > 0 && RunOffWidth(Math.Sign(lateral), s) is > 0 and var width && Math.Abs(lateral) < HalfWidth + width + 1;

    /// <summary>The value at <paramref name="s"/> of a line of points beside the track, straight in between; NaN where there is none.</summary>
    private double Along((int Side, (double S, double Value)[] Points)[] lines, int side, double s)
    {
        foreach (var (wallSide, points) in lines)
        {
            if (wallSide != side) continue;
            var at = points[0].S + WrapS(s - points[0].S);
            for (var k = 1; k < points.Length; k++)
                if (at <= points[k].S)
                    return points[k - 1].Value + (points[k].Value - points[k - 1].Value) * (at - points[k - 1].S) / (points[k].S - points[k - 1].S);
        }
        return double.NaN;
    }

    /// <summary>
    /// The pit wall stands between the track and the pit lane here (signed distance from the start line): wherever the pit lane runs
    /// beside the track, not where it goes its own way with grass in between.
    /// </summary>
    public bool OnPitWall(double s) =>
        s > PitLaneStartS - 8 && s < PitLaneEndS + 8 && !Definition.PitShortcuts.Any(c => s >= c.From && (s <= c.To || c.To >= PitLaneEndS)); // (no stub of a wall after it)

    /// <summary>
    /// The pit walls: beside the pit lane, beside pit roads that go their own way (<see cref="TrackDefinition.PitShortcutWalls"/>), and
    /// before the pit entry and after the pit exit (<see cref="TrackDefinition.WallBeforePits"/>, <see cref="TrackDefinition.WallAfterPits"/>). They are no part of <see cref="WallAt"/>: a car hits them wherever it
    /// comes from, also across the infield, where its lap distance still belongs to another part of the track.
    /// </summary>
    public List<WallLine> PitWalls { get; } = new();

    /// <summary>A wall along a line of points (its middle).</summary>
    public sealed class WallLine(Vec2[] points)
    {
        public Vec2[] Points { get; } = points;
        private readonly Vec2 _min = new(points.Min(p => p.X), points.Min(p => p.Y)), _max = new(points.Max(p => p.X), points.Max(p => p.Y));

        /// <summary>The point of the wall closest to <paramref name="p"/>; null when it is more than about <paramref name="range"/> m away.</summary>
        public Vec2? Nearest(Vec2 p, double range)
        {
            if (p.X < _min.X - range || p.Y < _min.Y - range || p.X > _max.X + range || p.Y > _max.Y + range) return null;
            Vec2? nearest = null;
            var best = range * range;
            for (var i = 1; i < Points.Length; i++)
            {
                var (a, leg) = (Points[i - 1], Points[i] - Points[i - 1]);
                var q = a + leg * Math.Clamp(Vec2.Dot(p - a, leg) / Math.Max(1e-9, leg.LengthSquared), 0, 1);
                if ((q - p).LengthSquared is var d && d < best) (best, nearest) = (d, q);
            }

            return nearest;
        }
    }

    private void BuildPitWalls()
    {
        var offset = PitWallOffset + WallThickness / 2;
        var run = new List<Vec2>();
        void EndRun()
        {
            if (run.Count > 1) PitWalls.Add(new WallLine(run.ToArray()));
            run.Clear();
        }

        for (var k = -Count / 2; k < Count / 2; k++)
        {
            var s = k * Spacing;
            var i = Wrap(k);
            var beyondPits = s >= -Definition.WallBeforePits && s < PitEntryS - 6 || s > PitExitS + 6 && s <= Definition.WallAfterPits;
            if ((OnPitWall(s) || beyondPits) && !OnOtherPart(i, PitSign * offset)) run.Add(Points[i] + Normals[i] * (PitSign * offset));
            else EndRun();
        }

        EndRun();
        if (!Definition.PitShortcutWalls) return;
        foreach (var c in _pitShortcuts)
        {
            if (OnPitWall(c.From - 2)) run.Add(PointAt(c.From - 2, PitSign * offset));
            for (var i = 0; i < c.Points.Length; i++)
            {
                var along = (c.Points[Math.Min(i + 1, c.Points.Length - 1)] - c.Points[Math.Max(i - 1, 0)]).Normalized();
                run.Add(c.Points[i] - along.Perp * (PitSign * (Math.Abs(PitOffset) - offset)));
            }

            if (OnPitWall(c.To + 2)) run.Add(PointAt(c.To + 2, PitSign * offset));
            EndRun();
        }
    }

    /// <summary>A car can get behind the walls of this track: they do not go all the way round on both sides.</summary>
    public bool WallsHaveEnds => Definition.WallMargin <= 0 || Definition.OuterWall || Definition.WallSections.Length > 0;

    // ---- Pit road shortcuts: stretches where it has a path of its own (TrackDefinition.PitShortcuts). A place on it still has a lap
    // distance (spread evenly along the path) and a lateral (PitOffset = its middle), so everything in the pit lane works as elsewhere.
    private sealed record PitShortcut(double From, double To, Vec2[] Points);

    private readonly List<PitShortcut> _pitShortcuts = new();

    /// <summary>The pit road runs beside the track here, not on a path of its own.</summary>
    public bool PitBesideTrack(double s) => ShortcutAt(SignedS(s)) == null;

    private PitShortcut? ShortcutAt(double signed)
    {
        foreach (var c in _pitShortcuts)
            if (signed > c.From && signed < c.To) return c;
        return null;
    }

    private void BuildPitShortcuts()
    {
        foreach (var (from, to, via) in Definition.PitShortcuts)
        {
            // A smooth curve through the points, leaving and meeting the pit road beside the track in its direction.
            Vec2[] p = [PointAt(from, PitRoadLateral(from, PitOffset)), .. via.Select(v => new Vec2(v.X, v.Y)), PointAt(to, PitRoadLateral(to, PitOffset))];
            var legs = p.Length - 1;
            Vec2 Direction(int k)
            {
                if (k == 0 || k == legs) return LaneDirection(k == 0 ? from : to);
                double before = (p[k] - p[k - 1]).Length, after = (p[k + 1] - p[k]).Length;
                return ((p[k] - p[k - 1]) * (after / before) + (p[k + 1] - p[k]) * (before / after)) / (before + after);
            }

            var fine = new Vec2[401];
            var along = new double[401];
            for (var i = 0; i <= 400; i++)
            {
                var leg = Math.Min(i * legs / 400, legs - 1);
                Vec2 a = p[leg], b = p[leg + 1];
                var reach = (b - a).Length;
                Vec2 ta = Direction(leg) * reach, tb = Direction(leg + 1) * reach;
                double t = i * legs / 400.0 - leg, t2 = t * t, t3 = t2 * t;
                fine[i] = a * (2 * t3 - 3 * t2 + 1) + ta * (t3 - 2 * t2 + t) + b * (3 * t2 - 2 * t3) + tb * (t3 - t2);
                if (i > 0) along[i] = along[i - 1] + (fine[i] - fine[i - 1]).Length;
            }

            var points = new Vec2[(int)(along[400] / 2) + 1]; // evenly spaced, about 2 m
            for (int k = 0, j = 0; k < points.Length; k++)
            {
                var d = along[400] * k / (points.Length - 1);
                while (j < 399 && along[j + 1] < d) j++;
                points[k] = Vec2.Lerp(fine[j], fine[j + 1], Math.Clamp((d - along[j]) / Math.Max(1e-9, along[j + 1] - along[j]), 0, 1));
            }

            _pitShortcuts.Add(new PitShortcut(from, to, points));
        }
    }

    /// <summary>Direction of the pit road beside the track, which moves sideways in the entry and the exit.</summary>
    private Vec2 LaneDirection(double s) =>
        (PointAt(s + 1, PitRoadLateral(s + 1, PitOffset)) - PointAt(s - 1, PitRoadLateral(Math.Max(s - 1, PitEntryS), PitOffset))).Normalized();

    /// <summary>Position on the pit road: like <see cref="PointAt"/>, but on its own path where it has one.</summary>
    public Vec2 PitPointAt(double s, double lateral)
    {
        var signed = SignedS(s);
        if (ShortcutAt(signed) is not { } c) return PointAt(s, lateral);
        var at = (signed - c.From) / (c.To - c.From) * (c.Points.Length - 1);
        var i = Math.Min((int)at, c.Points.Length - 2);
        return Vec2.Lerp(c.Points[i], c.Points[i + 1], at - i) + PitTangentAt(s).Perp * (lateral - PitRoadLateral(signed, PitOffset));
    }

    /// <summary>Direction of the pit road.</summary>
    public Vec2 PitTangentAt(double s)
    {
        var signed = SignedS(s);
        if (ShortcutAt(signed) is not { } c) return TangentAt(s);
        var i = (int)Math.Round((signed - c.From) / (c.To - c.From) * (c.Points.Length - 1));
        return (c.Points[Math.Min(i + 1, c.Points.Length - 1)] - c.Points[Math.Max(i - 1, 0)]).Normalized();
    }

    /// <summary>Where a car in the pit lane is, on a stretch where the pit road has a path of its own; null anywhere else.</summary>
    public (double S, double Lateral)? ProjectOnPitShortcut(Vec2 p, double s)
    {
        if (ShortcutAt(SignedS(s)) is not { } c) return null;
        var best = 0;
        for (var i = 1; i < c.Points.Length; i++)
            if ((c.Points[i] - p).LengthSquared < (c.Points[best] - p).LengthSquared) best = i;
        var dir = (c.Points[Math.Min(best + 1, c.Points.Length - 1)] - c.Points[Math.Max(best - 1, 0)]).Normalized();
        var step = (c.Points[1] - c.Points[0]).Length;
        var at = best + Vec2.Dot(p - c.Points[best], dir) / step;
        if (at < 0 || at > c.Points.Length - 1) return null; // past the end: beside the track again
        var signed = c.From + at / (c.Points.Length - 1) * (c.To - c.From);
        return (WrapS(signed), PitRoadLateral(signed, PitOffset) + Vec2.Dot(p - c.Points[best], dir.Perp));
    }

    /// <summary>Lateral offset of the pit wall between the track and the pit lane (magnitude): its face on the track side.</summary>
    public double PitWallOffset => HalfWidth + 3.0;

    /// <summary>All walls are this thick (m).</summary>
    public const double WallThickness = 1;

    private double DistanceToCentre(Vec2 p)
    {
        var best = double.MaxValue;
        for (var i = 0; i < Count; i += 2) best = Math.Min(best, (Points[i] - p).LengthSquared);
        return Math.Sqrt(best);
    }

    private bool NearRunOff(Vec2 p, double distance)
    {
        foreach (var (side, points) in Definition.RunOffs)
            for (var s = points[0].S; s <= points[^1].S; s += 2)
            for (var w = 0.0; w <= RunOffWidth(side, s); w += 4)
                if ((PointAt(s, side * (HalfWidth + w)) - p).Length < distance) return true;
        return false;
    }

    private double DistanceToPitLane(Vec2 p)
    {
        var best = double.MaxValue;
        for (var s = PitEntryS; s <= PitExitS; s += 4)
            best = Math.Min(best, (PitPointAt(s, PitRoadLateral(s, PitOffset)) - p).LengthSquared);
        return Math.Sqrt(best);
    }

    public int Wrap(int i) => ((i % Count) + Count) % Count;

    // ---- Crossover bridge (figure-of-eight tracks)
    public bool HasBridge { get; private set; }

    /// <summary>Lap distance of the crossing on the upper (bridge) section and on the lower one.</summary>
    public double BridgeS { get; private set; }

    public double UnderS { get; private set; }

    /// <summary>Half the length of the bridge deck, along the upper section.</summary>
    public double BridgeHalfLength => Width + 8;

    /// <summary>Signed distance from <paramref name="from"/> to <paramref name="s"/> along the lap, in (-Length/2, Length/2].</summary>
    public double SignedDelta(double s, double from) => WrapS(s - from + Length / 2) - Length / 2;

    /// <summary>Is lap distance <paramref name="s"/> on the bridge deck (the upper level)?</summary>
    public bool OnBridge(double s) => HasBridge && Math.Abs(SignedDelta(s, BridgeS)) < BridgeHalfLength;

    /// <summary>Figure-of-eight crossing at ground level (no bridge): both sections meet, cars can collide.</summary>
    public bool HasLevelCrossing { get; private set; }

    /// <summary>Lap distance of the junction on the first and the second section of a level crossing.</summary>
    public double CrossingS1 => UnderS;

    public double CrossingS2 => BridgeS;

    /// <summary>Is <paramref name="s"/> within <paramref name="range"/> metres of either side of the level crossing?</summary>
    public bool NearCrossing(double s, double range) =>
        HasLevelCrossing && (Math.Abs(SignedDelta(s, CrossingS1)) < range || Math.Abs(SignedDelta(s, CrossingS2)) < range);

    /// <summary>Half the length of either section that lies inside the other one at the level crossing, plus a car length.</summary>
    public double CrossingZoneHalf { get; private set; }

    private void FindCrossover(bool bridge)
    {
        // Closest pair of centre-line points that are far apart along the lap.
        var best = double.MaxValue;
        int bi = 0, bj = 0;
        var minSep = (int)(200 / Spacing);
        for (var i = 0; i < Count; i += 2)
        for (var j = i + minSep; j < Count; j += 2)
        {
            if (Count - (j - i) < minSep) continue;
            var d = (Points[i] - Points[j]).LengthSquared;
            if (d < best)
            {
                best = d;
                bi = i;
                bj = j;
            }
        }

        if (best > Width * Width) return; // no actual crossing
        HasBridge = bridge;
        HasLevelCrossing = !bridge;
        var sin = Math.Sqrt(Math.Max(0.09, 1 - Math.Pow(Vec2.Dot(TangentAt(UnderS), TangentAt(BridgeS)), 2)));
        CrossingZoneHalf = HalfWidth / sin + 3.5;
        // The later section of the lap (lap distance from the start line) is the upper one; bi < bj.
        UnderS = bi * Spacing;
        BridgeS = bj * Spacing;
    }

    public double WrapS(double s)
    {
        s %= Length;
        return s < 0 ? s + Length : s;
    }

    public Vec2 PointAt(double s, double lateral = 0)
    {
        s = WrapS(s);
        var i = (int)(s / Spacing);
        var t = (s - i * Spacing) / Spacing;
        var i2 = (i + 1) % Count;
        var p = Vec2.Lerp(Points[i], Points[i2], t);
        var nrm = Vec2.Lerp(Normals[i], Normals[i2], t);
        return p + nrm * lateral;
    }

    public Vec2 TangentAt(double s)
    {
        s = WrapS(s);
        var i = (int)(s / Spacing);
        return Tangents[i % Count];
    }

    public double LineOffsetAt(double s)
    {
        s = WrapS(s);
        var i = (int)(s / Spacing);
        var t = (s - i * Spacing) / Spacing;
        return LineOffset[i % Count] * (1 - t) + LineOffset[(i + 1) % Count] * t;
    }

    public double LineRadiusAtIndex(int i) => LineRadius[Wrap(i)];

    /// <summary>
    /// Corner radius a human driver realistically uses: between the centre line and the ideal racing line.
    /// </summary>
    public double DrivingRadiusAtIndex(int i)
    {
        i = Wrap(i);
        var centre = 1.0 / Math.Max(Math.Abs(Curvature[i]), 1e-4);
        return 0.5 * (centre + LineRadius[i]);
    }

    /// <summary>Signed distance from the start/finish line in (-Length/2, Length/2].</summary>
    public double SignedS(double s)
    {
        s = WrapS(s);
        return s > Length / 2 ? s - Length : s;
    }

    // ---- Sectors: the lap in equal parts, each with its own yellow flag.
    private const double SectorTarget = 400;

    public int SectorCount => Math.Max(6, (int)Math.Round(Length / SectorTarget));
    public double SectorLength => Length / SectorCount;

    /// <summary>Sector (0-based, the first one starts at the line) at lap distance <paramref name="s"/>.</summary>
    public int SectorAt(double s) => Math.Min(SectorCount - 1, (int)(WrapS(s) / SectorLength));

    /// <summary>A checkpoint (the start of a sector) lies between these two progress values.</summary>
    public bool CheckpointBetween(double from, double to) => Math.Floor(to / SectorLength) > Math.Floor(from / SectorLength);

    private static double SmoothStep(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>
    /// Lateral offset of the pit road at signed position <paramref name="s"/>: it branches off the track
    /// edge at the entry, runs along <paramref name="laneLateral"/> and merges back at the exit.
    /// </summary>
    public double PitRoadLateral(double s, double laneLateral)
    {
        var edgeIn = PitSign * (HalfWidth - 1.0);
        var edgeOut = PitSign * (HalfWidth - ExitLaneOffset);
        if (s < PitLaneStartS) return edgeIn + (laneLateral - edgeIn) * SmoothStep((s - PitEntryS) / PitTransition);
        if (s > PitLaneEndS) return laneLateral + (edgeOut - laneLateral) * SmoothStep((s - PitLaneEndS) / PitTransition);
        return laneLateral;
    }

    // ---- Pit exit: a solid line keeps the cars that come out of the pits on the pit side of the track, beside the racing cars.
    /// <summary>A car leaving the pits drives this far (m) inside the edge of the track until the line ends.</summary>
    private const double ExitLaneOffset = 1.8;

    /// <summary>Distance (m) of the pit exit line from the edge of the track.</summary>
    public const double PitExitLineOffset = 3.9;

    /// <summary>The driver takes over here (signed distance from the start line): out of the pit lane, but still clear of the track.</summary>
    public double PitReleaseS => PitExitS - 22;

    /// <summary>The pit speed limit ends here: where the pit lane ends, or just after the last box when a long exit road follows (Canada).</summary>
    public double PitLimitEndS => Definition.PitExitAfter > 0 ? PitBoxesEndS + 6 : PitReleaseS;

    private double[]? _pitExitBend; // curvature of the way out, every 2 m from PitLimitEndS

    /// <summary>The speed for the way out of the pits after the limit, with this much sideways grip (m/s²), braking in time for the bends.</summary>
    public double PitExitSpeed(double s, double grip, double braking)
    {
        if (_pitExitBend == null)
        {
            var bend = new double[(int)((PitExitLineEndS - PitLimitEndS) / 2) + 1];
            for (var i = 0; i < bend.Length; i++)
            {
                var at = PitLimitEndS + i * 2;
                Vec2 a = PitPointAt(at - 6, PitExitPath(at - 6)), b = PitPointAt(at, PitExitPath(at)), c = PitPointAt(at + 6, PitExitPath(at + 6));
                bend[i] = Math.Abs(MathUtil.WrapAngle((c - b).Angle - (b - a).Angle)) / Math.Max(1, (c - a).Length / 2);
            }

            _pitExitBend = bend;
        }

        var speed = Physics.TopSpeed;
        var from = Math.Max(0, (int)((s - PitLimitEndS) / 2));
        for (var i = from; i < Math.Min(_pitExitBend.Length, from + 80); i++)
            speed = Math.Min(speed, Math.Sqrt(grip / Math.Max(_pitExitBend[i], 1e-4) + 2 * braking * (i - from) * 2));
        return speed;
    }

    /// <summary>
    /// Time (s) that driving through the pit lane costs compared with staying on the track: 6 to 17 s, by the length of the pit lane.
    /// The part at the pit limit, the exit road after it at a usual speed for it, and a second to get back up to speed.
    /// </summary>
    public double DriveThroughCost =>
        (PitLimitEndS - PitEntryS) / Physics.PitSpeedLimit + (PitReleaseS - PitLimitEndS) / 35 + 1 - ReferenceTime(PitReleaseS, PitReleaseS - PitEntryS, 1);

    /// <summary>The pit exit line begins at the end of the pit wall...</summary>
    public double PitExitLineStartS => PitLaneEndS + 8;

    /// <summary>...and ends here, on the straight: from here on the car may join the others.</summary>
    public double PitExitLineEndS { get; }

    /// <summary>Lateral offset of the way out of the pits: the pit road, then the lane between the line and the edge of the track.</summary>
    public double PitExitPath(double s) => PitRoadLateral(Math.Min(s, PitExitS), PitDriveLateral);

    /// <summary>Lateral offset of the pit exit line at signed position <paramref name="s"/>.</summary>
    public double PitExitLineLateral(double s) => PitExitPath(s) - PitSign * (PitExitLineOffset - ExitLaneOffset);

    /// <summary>On the asphalt of the pit road where it rejoins the track (not off the track).</summary>
    public bool OnPitExitRoad(double s, double lateral)
    {
        s = SignedS(s);
        return s > PitLaneEndS && s < PitExitS && lateral * PitSign > 0 && Math.Abs(lateral) < Math.Abs(PitRoadLateral(s, PitOffset)) + 4;
    }

    /// <summary>Signed position of the centre of pit box <paramref name="slot"/>.</summary>
    public double PitBoxS(int slot) => PitBoxesStartS + PitBoxSpacing / 2 + (slot % PitBoxCount) * PitBoxSpacing;

    /// <summary>Distance along the track until the pit entry.</summary>
    public double DistanceToPitEntry(double s) => WrapS(PitEntryS - s);

    /// <summary>The zone in which a car can turn into the pit road.</summary>
    public bool InPitEntryGate(double s)
    {
        var r = SignedS(s);
        return r >= PitEntryS - 4 && r <= PitEntryS + 32;
    }

    /// <summary>How far (m) past the edge of the track the middle of a car must be to have turned into the pit road: all of it over the line, and more.</summary>
    public const double PitTurnInDepth = 2.5;

    /// <summary>On the asphalt of the pit road beside the entry gate (not off the track).</summary>
    public bool OnPitEntryRoad(double s, double lateral, Vec2 at) =>
        !PitBesideTrack(s) ? InPitEntryGate(s) && ProjectOnPitShortcut(at, s) is { } road && Math.Abs(road.Lateral - PitRoadLateral(SignedS(road.S), PitOffset)) < 5 :
        InPitEntryGate(s) && lateral * PitSign > 0 && Math.Abs(lateral) < Math.Abs(PitRoadLateral(SignedS(s), PitOffset)) + 4;

    /// <summary>Is <paramref name="s"/> inside the DRS (main straight) zone?</summary>
    public bool InDrsZone(double s) => WrapS(s - DrsZoneStart) < DrsZoneLength;

    /// <summary>Finds the closest sample to <paramref name="p"/>, searching around <paramref name="hint"/>.</summary>
    public int FindNearest(Vec2 p, int hint, int window = 40, bool allowGlobal = true, bool everywhere = false)
    {
        var best = -1;
        var bestD = double.MaxValue;
        for (var o = -window; o <= window; o++)
        {
            var i = Wrap(hint + o);
            var d = (Points[i] - p).LengthSquared;
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }

        if (everywhere || allowGlobal && bestD > Width * Width * 9)
        {
            for (var i = 0; i < Count; i++)
            {
                var d = (Points[i] - p).LengthSquared;
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
        }

        return best;
    }

    /// <summary>Projects a position on the track: returns distance along the track and lateral offset.</summary>
    public (double s, double lateral) Project(Vec2 p, int index)
    {
        var d = p - Points[index];
        var along = Vec2.Dot(d, Tangents[index]);
        var lat = Vec2.Dot(d, Normals[index]);
        return (WrapS(index * Spacing + along), lat);
    }
}
