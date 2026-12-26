using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using ApexRush.Models;

namespace ApexRush.Controls;

/// <summary>
/// The pit crews: they come out of the garage one by one while they get ready (<see cref="Car.CrewReady"/>), wait in line
/// beside the box, run to the car when it has stopped (<see cref="Car.CrewAtCar"/>) and step back when it leaves.
/// </summary>
public static class PitCrewVisual
{
    private enum Role { Gun, Tyre, Jack, Fuel, Sign }

    /// <summary>
    /// Seen from the middle of the box: X forward, Y towards the garage (the lane is at negative Y; a passing car's side is
    /// about 2.1 m away, so nobody stands further out than that).
    /// </summary>
    private readonly record struct Member(Role Role, Point Wait, Point Work);

    // In the order they come out.
    private static readonly Member[] Members =
    [
        new(Role.Sign, new(3.6, 3.0), new(3.4, 1.6)),
        new(Role.Gun, new(1.4, 3.0), new(1.35, 1.65)),
        new(Role.Gun, new(-1.4, 3.0), new(-1.5, 1.65)),
        new(Role.Gun, new(2.5, 3.0), new(1.35, -1.6)),
        new(Role.Gun, new(-2.5, 3.0), new(-1.5, -1.6)),
        new(Role.Jack, new(3.0, 4.0), new(3.0, 0)),
        new(Role.Jack, new(-3.6, 3.0), new(-3.1, 0)),
        new(Role.Fuel, new(0, 3.0), new(-0.1, 1.75)),
        new(Role.Tyre, new(0.8, 4.0), new(2.3, 1.75)),
        new(Role.Tyre, new(-0.8, 4.0), new(-2.45, 1.75)),
        new(Role.Tyre, new(1.9, 4.0), new(2.3, -1.6)),
        new(Role.Tyre, new(-1.9, 4.0), new(-2.45, -1.6))
    ];

    private const double GarageDoor = 7;
    private const double WalkShare = 0.3; // part of the preparation time that one member needs to walk out

    private static readonly IBrush Shadow = new ImmutableSolidColorBrush(Color.FromArgb(70, 0, 0, 0));
    private static readonly IBrush Helmet = new ImmutableSolidColorBrush(Color.FromRgb(240, 240, 240));
    private static readonly IBrush Rubber = new ImmutableSolidColorBrush(Color.FromRgb(20, 20, 20));
    private static readonly IBrush SoftMark = new ImmutableSolidColorBrush(Color.FromRgb(235, 50, 50));
    private static readonly IBrush InterMark = new ImmutableSolidColorBrush(Color.FromRgb(70, 220, 90));
    private static readonly IBrush WetMark = new ImmutableSolidColorBrush(Color.FromRgb(70, 140, 255));
    private static readonly IBrush HardMark = new ImmutableSolidColorBrush(Color.FromRgb(240, 240, 240));
    private static readonly IBrush WornMark = new ImmutableSolidColorBrush(Color.FromRgb(90, 90, 95));
    private static readonly IBrush Stop = new ImmutableSolidColorBrush(Color.FromRgb(235, 50, 50));
    private static readonly IBrush Go = new ImmutableSolidColorBrush(Color.FromRgb(70, 220, 90));
    private static readonly IPen Outline = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(170, 0, 0, 0)), 0.08);
    private static readonly IPen Tool = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(190, 190, 200)), 0.16);
    private static readonly IPen Hose = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(30, 30, 34)), 0.2);

    public static void Draw(DrawingContext ctx, Race race, Rect view)
    {
        foreach (var car in race.Cars)
        {
            if (car.CrewReady <= 0) continue;
            var box = race.PitBoxOf(car);
            var track = race.Track;
            var c = track.PointAt(track.PitBoxS(box), track.PitBoxLateral);
            if (!view.Contains(new Point(c.X, c.Y)) || !IsShown(race, car, box)) continue;
            using (ctx.PushTransform(Matrix.CreateRotation(track.TangentAt(track.PitBoxS(box)).Angle) * Matrix.CreateTranslation(c.X, c.Y)))
                DrawCrew(ctx, car, track.PitSign);
        }
    }

    /// <summary>Several cars may share a box: only one crew is drawn there, that of the car being served or next to arrive.</summary>
    private static bool IsShown(Race race, Car car, int box)
    {
        foreach (var other in race.Cars)
            if (other != car && other.CrewReady > 0 && race.PitBoxOf(other) == box &&
                (Priority(other), -other.Number).CompareTo((Priority(car), -car.Number)) > 0) return false;
        return true;
    }

    private static double Priority(Car car) => car.CrewReady + car.Pit switch
    {
        PitPhase.Service or PitPhase.TowPenalty => 4,
        PitPhase.ToBox => 2,
        _ => 0
    };

    private static void DrawCrew(DrawingContext ctx, Car car, int garageSide)
    {
        var suit = new ImmutableSolidColorBrush(car.Color);
        var working = car.Pit == PitPhase.Service && car.PitTimer >= car.CrewDelay;
        var changing = working && car.PitTimer < car.TyresDoneAt;
        var tyresOn = car.Pit == PitPhase.ToExit || working && !changing;
        for (var i = 0; i < Members.Length; i++)
        {
            var m = Members[i];
            var t = Math.Clamp((car.CrewReady - i * (1 - WalkShare) / (Members.Length - 1)) / WalkShare, 0, 1);
            if (t <= 0) continue;
            var door = new Point(m.Wait.X * 0.5, GarageDoor);
            var at = t < 1 ? Lerp(door, m.Wait, t) : ToCar(m, car.CrewAtCar);
            var p = new Point(at.X, at.Y * garageSide);
            // Everybody looks at the middle of the car.
            var look = new Point(Math.Clamp(p.X, -1.5, 1.4), 0) - p;
            var angle = Math.Atan2(look.Y, look.X);
            using (ctx.PushOpacity(Math.Min(1, t * 4))) // out of the garage
            {
                if (m.Role == Role.Fuel && working && !car.PitReleaseRequested && car.Fuel < car.PitRefuelTarget - 1e-6)
                    ctx.DrawLine(Hose, new Point(-0.4, GarageDoor * 0.7 * garageSide), new Point(p.X, 0.6 * garageSide));
                using (ctx.PushTransform(Matrix.CreateRotation(angle) * Matrix.CreateTranslation(p.X, p.Y)))
                    DrawMember(ctx, m.Role, suit, car, changing, tyresOn);
            }
        }
    }

    /// <summary>Facing +X.</summary>
    private static void DrawMember(DrawingContext ctx, Role role, IBrush suit, Car car, bool changing, bool tyresOn)
    {
        ctx.DrawEllipse(Shadow, null, new Point(0.1, 0.12), 0.34, 0.46);
        switch (role)
        {
            case Role.Gun:
                ctx.DrawLine(Tool, new Point(0.2, 0.2), new Point(changing ? 0.75 : 0.55, 0.1));
                break;
            case Role.Jack:
                ctx.DrawLine(Tool, new Point(0.2, 0), new Point(0.95, 0));
                break;
            case Role.Fuel:
                ctx.DrawLine(Hose, new Point(0.1, 0.25), new Point(0.6, 0.1));
                break;
            case Role.Tyre when car.PitChangeTyresPlanned:
                ctx.DrawRectangle(Rubber, null, new Rect(0.25, -0.42, 0.45, 0.84), 0.12, 0.12);
                ctx.FillRectangle(tyresOn ? WornMark : car.NextCompound switch { TyreCompound.Soft => SoftMark, TyreCompound.Hard => HardMark, TyreCompound.Intermediate => InterMark, _ => WetMark }, new Rect(0.42, -0.42, 0.12, 0.84));
                break;
        }

        ctx.DrawEllipse(suit, Outline, new Point(0, 0), 0.28, 0.42);
        ctx.DrawEllipse(Helmet, Outline, new Point(0.03, 0), 0.2, 0.2);
        if (role != Role.Sign) return;
        ctx.DrawLine(Tool, new Point(0.2, 0), new Point(1.0, 0));
        ctx.DrawEllipse(car.PitCanLeave || car.Pit == PitPhase.ToExit ? Go : Stop, Outline, new Point(1.1, 0), 0.34, 0.34);
    }

    /// <summary>From the line to the car; those who work on the lane side or at the ends go round the nose or the tail.</summary>
    private static Point ToCar(Member m, double t)
    {
        if (m.Work.Y >= 1) return Lerp(m.Wait, m.Work, t);
        var corner = new Point(Math.Sign(m.Work.X) * 3.1, 1.2);
        if (t < 0.4) return Lerp(m.Wait, corner, t / 0.4);
        if (m.Work.Y >= 0) return Lerp(corner, m.Work, (t - 0.4) / 0.6);
        var far = new Point(corner.X, -1.0);
        return t < 0.75 ? Lerp(corner, far, (t - 0.4) / 0.35) : Lerp(far, m.Work, (t - 0.75) / 0.25);
    }

    private static Point Lerp(Point a, Point b, double t) => a + (b - a) * t;
}
