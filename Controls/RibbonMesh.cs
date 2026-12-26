using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using ApexRush.Models;
using SkiaSharp;

namespace ApexRush.Controls;

/// <summary>
/// Strips along the track (asphalt, kerbs...) as triangles that are built once. A geometry drawn with a wide pen is worked
/// out again by Skia whenever the camera moves or zooms: that took half of every frame. Triangles have no antialiasing of
/// their own, so the long edges fade out over about one pixel; there is a set of triangles for every zoom range.
/// </summary>
public sealed class RibbonMesh
{
    private const double BaseZoom = 6; // pixels per metre
    private const int MinLevel = -2, MaxLevel = 1;

    private readonly List<Piece> _pieces = new();

    /// <summary>A few strips next to each other, drawn only when their bounds are in view.</summary>
    private sealed record Piece(List<(Vec2 Left, Vec2 Right)[]> Strips, Rect Bounds)
    {
        public readonly SKVertices?[] Levels = new SKVertices?[MaxLevel - MinLevel + 1];
    }

    /// <summary>Each strip is a row of cross-sections, from its left to its right edge.</summary>
    public void Add(params List<(Vec2 Left, Vec2 Right)[]> strips)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var strip in strips)
        foreach (var (left, right) in strip)
        {
            minX = Math.Min(minX, Math.Min(left.X, right.X));
            minY = Math.Min(minY, Math.Min(left.Y, right.Y));
            maxX = Math.Max(maxX, Math.Max(left.X, right.X));
            maxY = Math.Max(maxY, Math.Max(left.Y, right.Y));
        }

        if (strips.Count > 0) _pieces.Add(new Piece(strips, new Rect(minX, minY, maxX - minX, maxY - minY).Inflate(1)));
    }

    private static SKVertices Build(Piece piece, int level)
    {
        var fade = 0.5 / (BaseZoom * Math.Pow(2, level)); // half a pixel to either side of the edge
        var points = new List<SKPoint>();
        var colours = new List<SKColor>();
        var triangles = new List<ushort>();
        foreach (var strip in piece.Strips)
        {
            for (var i = 0; i < strip.Length; i++)
            {
                var (left, right) = strip[i];
                var f = (right - left).Normalized() * fade;
                foreach (var (p, solid) in new[] { (left - f, false), (left + f, true), (right - f, true), (right + f, false) })
                {
                    points.Add(new SKPoint((float)p.X, (float)p.Y));
                    colours.Add(solid ? SKColors.White : SKColors.White.WithAlpha(0));
                }

                if (i == 0) continue;
                var b = points.Count - 4; // this cross-section
                var a = b - 4; // the one before
                for (var k = 0; k < 3; k++)
                    foreach (var v in new[] { a + k, a + k + 1, b + k, b + k, a + k + 1, b + k + 1 })
                        triangles.Add((ushort)v);
            }
        }

        return SKVertices.CreateCopy(SKVertexMode.Triangles, points.ToArray(), null, colours.ToArray(), triangles.ToArray());
    }

    /// <summary>One or more meshes, painted on top of each other in the order they are added.</summary>
    public sealed class Drawing(Rect view, double zoom) : ICustomDrawOperation
    {
        // Only used by the UI thread; the finished shaders are passed on.
        private static readonly Dictionary<Color, SKShader> Shaders = new();

        private readonly int _level = Math.Clamp((int)Math.Round(Math.Log2(zoom / BaseZoom)), MinLevel, MaxLevel);
        private readonly List<(SKVertices Vertices, SKShader Shader)> _parts = new();

        public Drawing Add(RibbonMesh mesh, Color colour)
        {
            if (!Shaders.TryGetValue(colour, out var shader))
                Shaders[colour] = shader = SKShader.CreateColor(new SKColor(colour.R, colour.G, colour.B, colour.A));
            foreach (var piece in mesh._pieces)
                if (piece.Bounds.Intersects(view))
                    _parts.Add((piece.Levels[_level - MinLevel] ??= Build(piece, _level), shader));
            return this;
        }

        public Rect Bounds => view;

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            using var paint = new SKPaint();
            foreach (var (vertices, shader) in _parts)
            {
                paint.Shader = shader;
                lease.SkCanvas.DrawVertices(vertices, SKBlendMode.Modulate, paint);
            }
        }

        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

        public void Dispose()
        {
            // The triangles and shaders are kept for the next frames.
        }
    }
}
