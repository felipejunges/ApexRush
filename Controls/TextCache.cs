using System.Collections.Generic;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace ApexRush.Controls;

/// <summary>
/// Keeps laid-out text between frames: laying it out is far slower than drawing it. (A FormattedText does not help,
/// it lays the text out again on every draw.) UI thread only.
/// </summary>
public static class TextCache
{
    private const int MaxEntries = 512;
    private static readonly Typeface Normal = new(FontFamily.Default);
    private static readonly Typeface Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);

    // Two generations: when the current one is full it becomes the old one, and only texts still in use move back.
    // So texts that change all the time (lap time, rpm) are dropped without laying everything out again.
    private static Dictionary<(string, double, IBrush, bool), TextLayout> _current = new();
    private static Dictionary<(string, double, IBrush, bool), TextLayout> _old = new();

    public static TextLayout Get(string text, double size, IBrush brush, bool bold)
    {
        var key = (text, size, brush, bold);
        if (_current.TryGetValue(key, out var layout)) return layout;
        if (!_old.TryGetValue(key, out layout)) layout = new TextLayout(text, bold ? Bold : Normal, size, brush);
        if (_current.Count >= MaxEntries) (_current, _old) = (new(), _current);
        return _current[key] = layout;
    }
}
