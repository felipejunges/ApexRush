using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using ApexRush.Models;

namespace ApexRush.Controls;

/// <summary>Draws a scaled overview of a track (used in the track selection menu).</summary>
public sealed class TrackPreview : Control
{
    public static readonly StyledProperty<TrackDefinition?> TrackProperty =
        AvaloniaProperty.Register<TrackPreview, TrackDefinition?>(nameof(Track));

    static TrackPreview()
    {
        AffectsRender<TrackPreview>(TrackProperty);
    }

    public TrackDefinition? Track
    {
        get => GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    public override void Render(DrawingContext ctx)
    {
        var def = Track;
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (def == null || w < 10 || h < 10) return;
        var t = def.Build();
        ctx.FillRectangle(new ImmutableSolidColorBrush(def.GrassColor), new Rect(0, 0, w, h), 10);

        var spanX = t.MaxX - t.MinX;
        var spanY = t.MaxY - t.MinY;
        var scale = Math.Min((w - 40) / spanX, (h - 40) / spanY);
        var ox = (w - spanX * scale) / 2 - t.MinX * scale;
        var oy = (h - spanY * scale) / 2 - t.MinY * scale;
        var centre = TrackVisual.Polyline(i => t.Points[i], t.Count, true);
        var boost = TrackVisual.Polyline(i => t.PointAt(t.DrsZoneStart + i * 4), (int)(t.DrsZoneLength / 4), false);
        using (ctx.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(ox, oy)))
        {
            var min = 1 / scale;
            ctx.DrawGeometry(null, new ImmutablePen(Brushes.White, Math.Max(t.Width + 2, 9 * min), lineJoin: PenLineJoin.Round), centre);
            ctx.DrawGeometry(null, new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(55, 56, 62)), Math.Max(t.Width, 7 * min), lineJoin: PenLineJoin.Round), centre);
            ctx.DrawGeometry(null, new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(80, 210, 255)), 2.5 * min), boost);
            var s = t.PointAt(0, -t.HalfWidth - 4 * min);
            var e = t.PointAt(0, t.HalfWidth + 4 * min);
            ctx.DrawLine(new ImmutablePen(Brushes.Yellow, 3 * min), new Point(s.X, s.Y), new Point(e.X, e.Y));
            // Direction arrow
            var a = t.PointAt(60);
            var dir = t.TangentAt(60);
            var tip = a + dir * (14 * min);
            var l = a + dir.Perp * (6 * min);
            var r = a - dir.Perp * (6 * min);
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(new Point(tip.X, tip.Y), true);
                g.LineTo(new Point(l.X, l.Y));
                g.LineTo(new Point(r.X, r.Y));
                g.EndFigure(true);
            }

            ctx.DrawGeometry(Brushes.Yellow, null, geo);
        }
    }
}
