using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using ApexRush.Models;

namespace ApexRush.Controls;

/// <summary>Small weather symbols for the HUD, drawn in a square of <see cref="Size"/> pixels.</summary>
public static class WeatherIcon
{
    public const double Size = 24;

    private static readonly IBrush Sun = new ImmutableSolidColorBrush(Color.FromRgb(255, 215, 60));
    private static readonly IBrush LightCloud = new ImmutableSolidColorBrush(Color.FromRgb(225, 230, 238));
    private static readonly IBrush GreyCloud = new ImmutableSolidColorBrush(Color.FromRgb(170, 178, 192));
    private static readonly IBrush DarkCloud = new ImmutableSolidColorBrush(Color.FromRgb(120, 128, 146));
    private static readonly IBrush Water = new ImmutableSolidColorBrush(Color.FromRgb(90, 155, 255));
    private static readonly IPen SunPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(255, 215, 60)), 2, lineCap: PenLineCap.Round);
    private static readonly IPen RainPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(90, 155, 255)), 2, lineCap: PenLineCap.Round);
    private static readonly IPen DropPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(170, 175, 185)), 1.3);

    private static readonly Geometry Cloud = Geometry.Parse("M6,15 A4,4 0 0 1 6,7 A6,6 0 0 1 17,6 A4.5,4.5 0 0 1 18,15 Z");
    private static readonly Geometry Bolt = Geometry.Parse("M13,11 L8,18 L11.5,18 L10,24 L16,16 L12.5,16 L15,11 Z");
    private static readonly Geometry Drop = Geometry.Parse("M12,2 C14,6 18.5,10.5 18.5,15 A6.5,6.5 0 0 1 5.5,15 C5.5,10.5 10,6 12,2 Z");

    public static void Draw(DrawingContext ctx, WeatherStage stage, Point at)
    {
        using var _ = ctx.PushTransform(Matrix.CreateTranslation(at.X, at.Y));
        switch (stage)
        {
            case WeatherStage.Sunny:
                ctx.DrawEllipse(Sun, null, new Point(12, 12), 5, 5);
                for (var i = 0; i < 8; i++)
                {
                    var (sin, cos) = Math.SinCos(i * Math.PI / 4);
                    ctx.DrawLine(SunPen, new Point(12 + cos * 8, 12 + sin * 8), new Point(12 + cos * 10, 12 + sin * 10));
                }

                break;
            case WeatherStage.Cloudy:
                using (ctx.PushTransform(Matrix.CreateTranslation(0, 3))) ctx.DrawGeometry(LightCloud, null, Cloud);
                break;
            case WeatherStage.LightRain:
                ctx.DrawGeometry(LightCloud, null, Cloud);
                Streak(ctx, 12.5);
                break;
            case WeatherStage.Rain:
                ctx.DrawGeometry(GreyCloud, null, Cloud);
                Streak(ctx, 7.5);
                Streak(ctx, 12.5);
                Streak(ctx, 17.5);
                break;
            default:
                ctx.DrawGeometry(DarkCloud, null, Cloud);
                Streak(ctx, 6);
                Streak(ctx, 19);
                ctx.DrawGeometry(Sun, null, Bolt);
                break;
        }
    }

    /// <summary>The water on the track: a drop that fills up, from empty (dry) to full (soaked).</summary>
    public static void DrawWetness(DrawingContext ctx, double wetness, Point at)
    {
        const double top = 2, bottom = 21.5;
        using var _ = ctx.PushTransform(Matrix.CreateTranslation(at.X, at.Y));
        var level = bottom - (bottom - top) * Math.Clamp(wetness, 0, 1);
        using (ctx.PushGeometryClip(Drop)) ctx.FillRectangle(Water, new Rect(0, level, Size, Size - level));
        ctx.DrawGeometry(null, DropPen, Drop);
    }

    private static void Streak(DrawingContext ctx, double x) => ctx.DrawLine(RainPen, new Point(x, 18), new Point(x - 1.5, 22));
}
