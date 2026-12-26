using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using ApexRush.Models;

namespace ApexRush.Controls;

/// <summary>The tow trucks: cab in front, flat bed behind it, and a flashing amber beacon. The car on the bed is drawn on top.</summary>
public static class TowTruckVisual
{
    private static readonly IBrush Shadow = new ImmutableSolidColorBrush(Color.FromArgb(80, 0, 0, 0));
    private static readonly IBrush Tyre = new ImmutableSolidColorBrush(Color.FromRgb(20, 20, 20));
    private static readonly IBrush Cab = new ImmutableSolidColorBrush(Color.FromRgb(255, 170, 20));
    private static readonly IBrush Glass = new ImmutableSolidColorBrush(Color.FromRgb(40, 50, 65));
    private static readonly IBrush Bed = new ImmutableSolidColorBrush(Color.FromRgb(120, 124, 132));
    private static readonly IBrush Rail = new ImmutableSolidColorBrush(Color.FromRgb(80, 84, 92));
    private static readonly IBrush Beacon = new ImmutableSolidColorBrush(Color.FromRgb(255, 200, 40));
    private static readonly IBrush Glow = new ImmutableSolidColorBrush(Color.FromArgb(70, 255, 180, 0));
    private static readonly IPen Outline = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(170, 0, 0, 0)), 0.15);
    private static readonly IPen Rope = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(30, 30, 34)), 0.15);

    public static void Draw(DrawingContext ctx, TowTruck truck, Rect view, double time)
    {
        var at = new Point(truck.Position.X, truck.Position.Y);
        if (!truck.Visible || !view.Contains(at)) return;
        using var opacity = ctx.PushOpacity(truck.Opacity);
        if (truck is { Phase: TruckPhase.Loading, Client: { } car })
        {
            var winch = truck.Position + truck.Forward * 1.2;
            ctx.DrawLine(Rope, new Point(winch.X, winch.Y), new Point(car.Position.X, car.Position.Y));
        }

        using (ctx.PushTransform(Matrix.CreateRotation(truck.Heading) * Matrix.CreateTranslation(at.X, at.Y)))
        {
            ctx.FillRectangle(Shadow, new Rect(-3.8, -1.05, 8, 2.6), 0.4f);
            foreach (var x in new[] { -3.0, -1.8, 2.2 })
            foreach (var y in new[] { -1.4, 1.0 })
                ctx.FillRectangle(Tyre, new Rect(x, y, 1.0, 0.4));
            ctx.DrawRectangle(Bed, Outline, new Rect(-3.95, -1.25, 5.5, 2.5));
            ctx.FillRectangle(Rail, new Rect(-3.95, -1.25, 5.5, 0.22));
            ctx.FillRectangle(Rail, new Rect(-3.95, 1.03, 5.5, 0.22));
            ctx.DrawRectangle(Cab, Outline, new Rect(1.75, -1.2, 2.2, 2.4), 0.35, 0.35);
            ctx.FillRectangle(Glass, new Rect(3.0, -0.95, 0.5, 1.9), 0.15f);
            if (truck.Available) return; // beacon off
            var left = (int)(time * 5) % 2 == 0;
            var beacon = new Point(2.3, left ? -0.6 : 0.6);
            ctx.DrawEllipse(Glow, null, beacon, 1.5, 1.5);
            ctx.DrawEllipse(Beacon, null, beacon, 0.3, 0.3);
        }
    }
}
