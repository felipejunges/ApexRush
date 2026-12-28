using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace ApexRush.Controls;

/// <summary>
/// Draws a keyboard with every key the game uses, coloured by what it does, plus a legend.
/// Used by the CONTROLS screen in the menu and by the F1 overlay during a session.
/// </summary>
public static class KeyboardGuide
{
    public enum Group
    {
        Driving,
        Gearbox,
        Power,
        Pits,
        View
    }

    private sealed record Binding(Group Group, string Short, string Long, string? Cap = null)
    {
        /// <summary>Text printed on the key itself (short enough for a 1-unit key).</summary>
        public string OnKey => Cap ?? Short;
    }

    private static readonly Dictionary<Group, (string Title, Color Color)> Groups = new()
    {
        [Group.Driving] = ("DRIVING", Color.FromRgb(70, 190, 100)),
        [Group.Gearbox] = ("GEARBOX (manual)", Color.FromRgb(80, 150, 240)),
        [Group.Power] = ("DRS & KERS", Color.FromRgb(240, 150, 40)),
        [Group.Pits] = ("PIT STOPS", Color.FromRgb(230, 200, 50)),
        [Group.View] = ("VIEW & GAME", Color.FromRgb(170, 120, 230))
    };

    /// <summary>Which key ids do what (ids match the keyboard layout below).</summary>
    private static Dictionary<string, Binding> Bindings(bool manual)
    {
        var b = new Dictionary<string, Binding>
        {
            ["Up"] = new(Group.Driving, "Throttle", "Accelerate (also leaves the garage in practice / qualifying)", "Gas"),
            ["W"] = new(Group.Driving, "Throttle", "Accelerate (same as UP)", "Gas"),
            ["Down"] = new(Group.Driving, "Brake", "Brake, with the pressure set by 1 and 2. Press it again once the car stands still: reverse gear, to get out of a wall (the throttle goes forwards again)"),
            ["S"] = new(Group.Driving, "Brake", "Brake and reverse (same as DOWN)"),
            ["1"] = new(Group.Driving, "Less brake", "Brake pressure down 5% (50% at least): longer stops, cooler tyres", "Brake -"),
            ["2"] = new(Group.Driving, "More brake", "Brake pressure up 5% (starts at 75%): shorter stops, but above 80% the tyres lock at speed (marks, heat and extra wear)", "Brake +"),
            ["Left"] = new(Group.Driving, "Steer", "Steer left"),
            ["Right"] = new(Group.Driving, "Steer", "Steer right"),
            ["Space"] = new(Group.Power, "Open DRS", "Open DRS in the DRS zone when it is enabled (+10% speed). Closes when you brake"),
            ["LShift"] = new(Group.Power, "KERS +", "KERS mode up (0 = save the battery ... 3 = maximum boost)"),
            ["RShift"] = new(Group.Power, "KERS +", "KERS mode up"),
            ["LCtrl"] = new(Group.Power, "KERS -", "KERS mode down (mode 0 = only charge)"),
            ["RCtrl"] = new(Group.Power, "KERS -", "KERS mode down"),
            ["C"] = new(Group.Power, "Auto charge", "Toggle KERS auto charge: also charges whenever you are off the throttle, braking included (and slows you when coasting)", "Auto"),
            ["P"] = new(Group.Pits, "Pit / Release", "Request a pit stop: the crew needs 10 s to get ready, and only starts when you drive into the pit lane if you forget. Tyres and fuel are set with T and < >; damage is always repaired. In the box: stop fuelling and release the car. Accelerate to skip the rest of the repairs once the tyres and fuel are done", "Pit"),
            ["T"] = new(Group.Pits, "Next tyre", "Tyres for the next stop: hard, soft, intermediate, wet or none (keep these). Until you choose, they follow the weather", "Tyre"),
            ["Comma"] = new(Group.Pits, "Less fuel", "Next stop: 5 L less fuel (starts on auto: just enough to finish)", "Fuel -"),
            ["Dot"] = new(Group.Pits, "More fuel", "Next stop: 5 L more fuel", "Fuel +"),
            ["Slash"] = new(Group.Pits, "Auto fuel", "Next stop: back to automatic, just enough fuel to finish", "Auto"),
            ["G"] = new(Group.Pits, "Tow", "Car stopped (stuck, too damaged or out of fuel): be towed to your pit box. After 6 s the car is moved there and waits 1.5x the time it would have needed to drive there; then the crew services it. Every further tow of your car adds 0.25x", "Tow"),
            ["9"] = new(Group.View, "Better weather", "Only with \"God mode\" track conditions: one stage better (thunderstorm, rain, light rain, cloudy, sunny). The track follows little by little", "Sky +"),
            ["0"] = new(Group.View, "Worse weather", "Only with \"God mode\" track conditions: one stage worse (sunny, cloudy, light rain, rain, thunderstorm)", "Sky -"),
            ["H"] = new(Group.View, "Hints", "Show / hide the corner braking hints"),
            ["Y"] = new(Group.View, "Tyre heat & wear", "What heats, cools and wears your tyres at this moment. Steps through: none, both, only the window (by cause), only the bar below the car (total heat: right heats, left cools)", "Heat"),
            ["L"] = new(Group.View, "Leaderboard gaps", "Race standings: time gaps to you or to the leader", "Gaps"),
            ["V"] = new(Group.View, "Ghost", "Ghost car and the gap to it: your fastest lap of all times on this track, your fastest of this session, or none (the menu sets it for practice / qualifying)"),
            ["B"] = new(Group.View, "Team radio", "How much your engineer talks: only necessary, normal, everything, off. The voice itself is switched in the menu", "Radio"),
            ["Plus"] = new(Group.View, "More radio", "The engineer talks more: off, only necessary, normal, everything (also numpad +)", "Radio +"),
            ["Minus"] = new(Group.View, "Less radio", "The engineer talks less (also numpad -)", "Radio -"),
            ["PgUp"] = new(Group.View, "Zoom in", "Zoom in", "Zoom +"),
            ["PgDn"] = new(Group.View, "Zoom out", "Zoom out", "Zoom -"),
            ["F1"] = new(Group.View, "This guide", "Show this keyboard guide (pauses the game)", "Help"),
            ["M"] = new(Group.View, "Sound", "Car sounds on / off (the radio voice has its own switch in the menu)", "Mute"),
            ["F3"] = new(Group.View, "Debug", "Speed window: everything affecting your speed right now, and the slipstream cone of every car"),
            ["Esc"] = new(Group.View, "Pause", "Pause / resume (on the results screen: back to the menu)"),
            ["Q"] = new(Group.View, "Quit", "While paused: quit to the menu"),
            ["E"] = new(Group.View, "Skip", "Qualifying, while paused: skip to the end. Your best lap stands, the others finish the session"),
            ["R"] = new(Group.View, "Restart", "While paused or at the end: restart the session"),
            ["Enter"] = new(Group.View, "Continue", "After qualifying: go to the race")
        };
        if (manual)
        {
            b["A"] = new(Group.Gearbox, "Gear up", "Manual gearbox: shift up (arrows steer)", "Gear +");
            b["Z"] = new(Group.Gearbox, "Gear down", "Manual gearbox: shift down (refused if it would over-rev)", "Gear -");
        }
        else
        {
            b["A"] = new(Group.Driving, "Steer", "Steer left (automatic gearbox only; with manual, A shifts up)");
            b["D"] = new(Group.Driving, "Steer", "Steer right (automatic gearbox only)");
        }

        return b;
    }

    private sealed record KeyCap(string Id, string Label, double X, double Y, double W, double H = 1);

    private static readonly List<KeyCap> Layout = BuildLayout();

    private static List<KeyCap> BuildLayout()
    {
        var keys = new List<KeyCap>();

        void Row(double y, double x, params (string id, string label, double w)[] row)
        {
            foreach (var (id, label, w) in row)
            {
                if (id != "") keys.Add(new KeyCap(id, label, x, y, w));
                x += w;
            }
        }

        static (string, string, double) K(string id, string label, double w = 1) => (id, label, w);
        static (string, string, double) Gap(double w) => ("", "", w);

        Row(0, 0, K("Esc", "Esc"), Gap(1), K("F1", "F1"), K("F2", "F2"), K("F3", "F3"), K("F4", "F4"), Gap(0.5),
            K("F5", "F5"), K("F6", "F6"), K("F7", "F7"), K("F8", "F8"), Gap(0.5), K("F9", "F9"), K("F10", "F10"), K("F11", "F11"), K("F12", "F12"));
        Row(1.3, 0, K("Grave", "`"), K("1", "1"), K("2", "2"), K("3", "3"), K("4", "4"), K("5", "5"), K("6", "6"), K("7", "7"), K("8", "8"),
            K("9", "9"), K("0", "0"), K("Minus", "-"), K("Plus", "= +"), K("Back", "Backspace", 2));
        Row(2.3, 0, K("Tab", "Tab", 1.5), K("Q", "Q"), K("W", "W"), K("E", "E"), K("R", "R"), K("T", "T"), K("Y", "Y"), K("U", "U"), K("I", "I"),
            K("O", "O"), K("P", "P"), K("LBr", "["), K("RBr", "]"), K("BSl", "\\", 1.5));
        Row(3.3, 0, K("Caps", "Caps", 1.75), K("A", "A"), K("S", "S"), K("D", "D"), K("F", "F"), K("G", "G"), K("H", "H"), K("J", "J"), K("K", "K"),
            K("L", "L"), K("Semi", ";"), K("Quote", "'"), K("Enter", "Enter", 2.25));
        Row(4.3, 0, K("LShift", "Shift", 2.25), K("Z", "Z"), K("X", "X"), K("C", "C"), K("V", "V"), K("B", "B"), K("N", "N"), K("M", "M"),
            K("Comma", ", <"), K("Dot", ". >"), K("Slash", "/"), K("RShift", "Shift", 2.75));
        Row(5.3, 0, K("LCtrl", "Ctrl", 1.25), K("LWin", "Win", 1.25), K("LAlt", "Alt", 1.25), K("Space", "Space", 6.25), K("RAlt", "Alt", 1.25),
            K("RWin", "Win", 1.25), K("Menu", "Menu", 1.25), K("RCtrl", "Ctrl", 1.25));
        keys.Add(new KeyCap("PgUp", "PgUp", 17.25, 1.3, 1));
        keys.Add(new KeyCap("PgDn", "PgDn", 17.25, 2.3, 1));
        // Arrow cluster
        keys.Add(new KeyCap("Up", "↑", 16.25, 4.3, 1));
        keys.Add(new KeyCap("Left", "←", 15.25, 5.3, 1));
        keys.Add(new KeyCap("Down", "↓", 16.25, 5.3, 1));
        keys.Add(new KeyCap("Right", "→", 17.25, 5.3, 1));
        return keys;
    }

    private const double LayoutWidth = 18.25, LayoutHeight = 6.3;

    private static readonly Typeface Normal = new(FontFamily.Default);
    private static readonly Typeface Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
    private static readonly IBrush KeyIdle = new ImmutableSolidColorBrush(Color.FromRgb(46, 49, 58));
    private static readonly IBrush KeyIdleText = new ImmutableSolidColorBrush(Color.FromRgb(110, 114, 126));
    private static readonly IBrush White = Brushes.White;
    private static readonly IBrush Grey = new ImmutableSolidColorBrush(Color.FromRgb(170, 174, 186));
    private static readonly IBrush Dark = new ImmutableSolidColorBrush(Color.FromRgb(20, 22, 28));
    private static readonly IPen HoverPen = new ImmutablePen(Brushes.White, 2.5);

    private static FormattedText Ft(string text, double size, IBrush brush, bool bold = false) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? Bold : Normal, size, brush);

    /// <summary>Key rectangles for the given drawing area (for hit testing).</summary>
    private static (Rect Keyboard, double Unit) Geometry(Rect area)
    {
        var unit = Math.Min(area.Width / LayoutWidth, area.Height * 0.62 / LayoutHeight);
        var kw = unit * LayoutWidth;
        return (new Rect(area.X + (area.Width - kw) / 2, area.Y, kw, unit * LayoutHeight), unit);
    }

    private static Rect KeyRect(KeyCap k, Rect kb, double unit) =>
        new(kb.X + k.X * unit + unit * 0.05, kb.Y + k.Y * unit + unit * 0.05, k.W * unit - unit * 0.1, k.H * unit - unit * 0.1);

    /// <summary>The id of the key under a point, if any.</summary>
    public static string? HitTest(Rect area, Point p)
    {
        var (kb, unit) = Geometry(area);
        return Layout.FirstOrDefault(k => KeyRect(k, kb, unit).Contains(p))?.Id;
    }

    public static void Draw(DrawingContext ctx, Rect area, bool manualGearbox, string? hoverId = null)
    {
        var bindings = Bindings(manualGearbox);
        var (kb, unit) = Geometry(area);

        foreach (var k in Layout)
        {
            var r = KeyRect(k, kb, unit);
            bindings.TryGetValue(k.Id, out var bnd);
            var fill = bnd == null ? KeyIdle : new ImmutableSolidColorBrush(Groups[bnd.Group].Color);
            ctx.FillRectangle(fill, r, (float)(unit * 0.12));
            if (k.Id == hoverId && bnd != null) ctx.DrawRectangle(null, HoverPen, r, unit * 0.12, unit * 0.12);

            // Key cap (top-left) and what it does (centre)
            var cap = Ft(k.Label, Math.Max(9, unit * 0.24), bnd == null ? KeyIdleText : Dark, true);
            ctx.DrawText(cap, new Point(r.X + unit * 0.1, r.Y + unit * 0.06));
            if (bnd != null)
            {
                // One line, shrunk to fit the key
                var size = Math.Max(8, unit * 0.22);
                var ft = Ft(bnd.OnKey, size, Dark, true);
                if (ft.Width > r.Width - unit * 0.12) ft = Ft(bnd.OnKey, size * (r.Width - unit * 0.12) / ft.Width, Dark, true);
                ctx.DrawText(ft, new Point(r.X + (r.Width - ft.Width) / 2, r.Bottom - ft.Height - unit * 0.08));
            }
        }

        // Hovered key: full explanation under the keyboard
        var y = kb.Bottom + unit * 0.3;
        if (hoverId != null && bindings.TryGetValue(hoverId, out var hb))
        {
            var key = Layout.First(k => k.Id == hoverId).Label;
            var ft = Ft($"{key}  -  {hb.Long}", Math.Max(12, unit * 0.3), new ImmutableSolidColorBrush(Groups[hb.Group].Color), true);
            ctx.DrawText(ft, new Point(area.X + (area.Width - ft.Width) / 2, y));
        }

        y += unit * 0.65;

        // Legend: one column per group
        var groups = Groups.Keys.Where(g => bindings.Values.Any(b => b.Group == g)).ToList();
        var colW = area.Width / groups.Count;
        var textSize = Math.Clamp(unit * 0.22, 10, 13);
        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            var x = area.X + i * colW;
            var (title, color) = Groups[g];
            var brush = new ImmutableSolidColorBrush(color);
            ctx.FillRectangle(brush, new Rect(x, y + 3, 10, 10), 2);
            ctx.DrawText(Ft(title, textSize + 1, brush, true), new Point(x + 16, y));
            var ly = y + textSize * 2;
            // One line per action, keys that do the same thing merged ("UP / W")
            foreach (var grp in bindings.Where(kv => kv.Value.Group == g).GroupBy(kv => kv.Value.Short))
            {
                var keys = string.Join(" / ", grp.Select(kv => Layout.First(k => k.Id == kv.Key).Label).Distinct());
                var ft = Ft($"{keys}  {grp.First().Value.Short}", textSize, White);
                ft.MaxTextWidth = colW - 20;
                ctx.DrawText(ft, new Point(x + 16, ly));
                ly += ft.Height + 3;
            }
        }

        var note = manualGearbox
            ? "Manual gearbox: arrows steer, A / Z shift gears."
            : "Automatic gearbox: arrows or A / D steer.";
        var nf = Ft(note + "  Hover a key for details.", textSize, Grey);
        ctx.DrawText(nf, new Point(area.X + (area.Width - nf.Width) / 2, area.Bottom - nf.Height));
    }
}

/// <summary>The keyboard guide as a control (menu CONTROLS screen), with hover explanations.</summary>
public class KeyboardGuideView : Control
{
    public static readonly StyledProperty<bool> ManualGearboxProperty =
        AvaloniaProperty.Register<KeyboardGuideView, bool>(nameof(ManualGearbox));

    public bool ManualGearbox
    {
        get => GetValue(ManualGearboxProperty);
        set => SetValue(ManualGearboxProperty, value);
    }

    private string? _hover;

    static KeyboardGuideView()
    {
        AffectsRender<KeyboardGuideView>(ManualGearboxProperty);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var id = KeyboardGuide.HitTest(new Rect(Bounds.Size), e.GetPosition(this));
        if (id == _hover) return;
        _hover = id;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // receive pointer events everywhere
        KeyboardGuide.Draw(context, new Rect(Bounds.Size).Deflate(4), ManualGearbox, _hover);
    }
}
