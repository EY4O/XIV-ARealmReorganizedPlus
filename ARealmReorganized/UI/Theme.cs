using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace ARealmReorganized.UI;

// Accent colours offered in the settings. Moogle violet is the default; Custom is the
// player's own. The order is saved in the config as a number, so new entries go at the end.
public enum AccentChoice { GilGold, TataruRose, AetherBlue, Jade, MoogleViolet, Custom }

// What a coloured label or text means. The meaning picks the colour, with or without the theme.
public enum Tone { Neutral, Accent, Success, Warning, Danger, Info }

// The plugin's look: dark surfaces, rounded frames, and one accent colour on checkmarks,
// the selected tab, sliders and each view's main button. It is pushed only around this
// plugin's own windows, and not at all when switched off, which leaves Dalamud's styling
// exactly as it was. ImGui, so game thread only.
internal static class Theme
{
    private const uint DefaultAccentRgb = 0xA58BE8;

    private static Configuration? config;

    // Called once at startup: the theme reads its switch and accent from the live config.
    public static void Use(Configuration configuration) => config = configuration;

    public static bool On => config?.UseTheme ?? false;

    public static readonly (AccentChoice Choice, string Name, uint Rgb)[] Accents =
    [
        (AccentChoice.MoogleViolet, "Moogle violet", 0xA58BE8),
        (AccentChoice.GilGold, "Gil gold", 0xE0A63A),
        (AccentChoice.TataruRose, "Tataru rose", 0xE07A8C),
        (AccentChoice.AetherBlue, "Aether blue", 0x5AA9E6),
        (AccentChoice.Jade, "Jade", 0x4FBF8F),
        (AccentChoice.Custom, "Custom", 0),
    ];

    // The accent in force; an unknown saved choice falls back to the default.
    public static Vector4 Accent => config is not { } c ? Rgb(DefaultAccentRgb)
        : c.Accent == AccentChoice.Custom ? Rgb(c.CustomAccent)
        : Rgb(Accents.FirstOrDefault(a => a.Choice == c.Accent && a.Choice != AccentChoice.Custom).Rgb is var rgb and not 0
            ? rgb : DefaultAccentRgb);

    // Neutral dark surfaces shared by every accent.
    private static readonly Vector4 Background = Rgb(0x15161B, 0.98f), Surface = Rgb(0x1D1E25), Frame = Rgb(0x24252D),
        FrameHover = Rgb(0x2E2F39), FramePress = Rgb(0x383A45), Line = Rgb(0x2C2D36), ButtonFill = Rgb(0x2A2B34),
        ButtonHover = Rgb(0x353642), ButtonPress = Rgb(0x404150), DangerFill = Rgb(0xC9433F), White = new(1, 1, 1, 1);

    // The colour for a meaning: tuned to the dark palette with the theme, Dalamud's own colours without.
    public static Vector4 Color(Tone tone) => tone switch
    {
        Tone.Accent => On ? Accent : ImGuiColors.DalamudOrange,
        Tone.Success => On ? Rgb(0x8FD19E) : ImGuiColors.HealerGreen,
        Tone.Warning => On ? Rgb(0xF0C36B) : ImGuiColors.DalamudYellow,
        Tone.Danger => On ? Rgb(0xE5605C) : ImGuiColors.DalamudRed,
        Tone.Info => On ? Rgb(0x7FB7E8) : ImGuiColors.ParsedBlue,
        _ => On ? Rgb(0x9A9BA3) : ImGuiColors.DalamudGrey,
    };

    public static Vector4 AccentText => Color(Tone.Accent);
    public static Vector4 Success => Color(Tone.Success);
    public static Vector4 Warning => Color(Tone.Warning);
    public static Vector4 Danger => Color(Tone.Danger);
    public static Vector4 Info => Color(Tone.Info);
    public static Vector4 Muted => Color(Tone.Neutral);

    // What Push put on ImGui's stacks, so that exactly that is taken off again.
    public readonly record struct Pushed(int Colors, int Vars);

    // Wears the theme until Pop. Pushes nothing when the theme is off.
    public static Pushed Push()
    {
        if (!On) return default;
        var accent = Accent;
        (ImGuiCol, Vector4)[] colors =
        [
            (ImGuiCol.WindowBg, Background), (ImGuiCol.ChildBg, new(0, 0, 0, 0)), (ImGuiCol.PopupBg, Surface with { W = 0.98f }),
            (ImGuiCol.Border, Line), (ImGuiCol.BorderShadow, new(0, 0, 0, 0)),
            (ImGuiCol.FrameBg, Frame), (ImGuiCol.FrameBgHovered, FrameHover), (ImGuiCol.FrameBgActive, FramePress),
            (ImGuiCol.TitleBg, Background), (ImGuiCol.TitleBgActive, Surface), (ImGuiCol.TitleBgCollapsed, Background),
            (ImGuiCol.MenuBarBg, Surface),
            (ImGuiCol.ScrollbarBg, Background with { W = 0.6f }), (ImGuiCol.ScrollbarGrab, FrameHover),
            (ImGuiCol.ScrollbarGrabHovered, FramePress), (ImGuiCol.ScrollbarGrabActive, accent with { W = 0.8f }),
            (ImGuiCol.CheckMark, accent), (ImGuiCol.SliderGrab, accent), (ImGuiCol.SliderGrabActive, Lighter(accent)),
            (ImGuiCol.Button, ButtonFill), (ImGuiCol.ButtonHovered, ButtonHover), (ImGuiCol.ButtonActive, ButtonPress),
            (ImGuiCol.Header, accent with { W = 0.22f }), (ImGuiCol.HeaderHovered, accent with { W = 0.32f }),
            (ImGuiCol.HeaderActive, accent with { W = 0.45f }),
            (ImGuiCol.Separator, Line), (ImGuiCol.SeparatorHovered, accent with { W = 0.6f }), (ImGuiCol.SeparatorActive, accent),
            (ImGuiCol.ResizeGrip, accent with { W = 0.2f }), (ImGuiCol.ResizeGripHovered, accent with { W = 0.55f }),
            (ImGuiCol.ResizeGripActive, accent with { W = 0.85f }),
            (ImGuiCol.Tab, Surface), (ImGuiCol.TabHovered, accent with { W = 0.4f }), (ImGuiCol.TabActive, Mix(Surface, accent, 0.35f)),
            (ImGuiCol.TabUnfocused, Background), (ImGuiCol.TabUnfocusedActive, Mix(Surface, accent, 0.2f)),
            (ImGuiCol.PlotLines, accent), (ImGuiCol.PlotLinesHovered, Lighter(accent)),
            (ImGuiCol.PlotHistogram, accent), (ImGuiCol.PlotHistogramHovered, Lighter(accent)),
            (ImGuiCol.TableHeaderBg, Surface), (ImGuiCol.TableBorderStrong, Line), (ImGuiCol.TableBorderLight, Frame),
            (ImGuiCol.TableRowBg, new(0, 0, 0, 0)), (ImGuiCol.TableRowBgAlt, new(1, 1, 1, 0.025f)),
            (ImGuiCol.TextSelectedBg, accent with { W = 0.35f }), (ImGuiCol.DragDropTarget, accent), (ImGuiCol.NavHighlight, accent),
        ];
        foreach (var (column, value) in colors) ImGui.PushStyleColor(column, value);
        var scale = ImGuiHelpers.GlobalScale;
        (ImGuiStyleVar, float)[] vars =
        [
            (ImGuiStyleVar.WindowRounding, 8 * scale), (ImGuiStyleVar.ChildRounding, 6 * scale),
            (ImGuiStyleVar.FrameRounding, 5 * scale), (ImGuiStyleVar.PopupRounding, 6 * scale),
            (ImGuiStyleVar.ScrollbarRounding, 8 * scale), (ImGuiStyleVar.GrabRounding, 4 * scale),
            (ImGuiStyleVar.TabRounding, 5 * scale), (ImGuiStyleVar.FrameBorderSize, 0),
        ];
        foreach (var (variable, value) in vars) ImGui.PushStyleVar(variable, value);
        return new(colors.Length, vars.Length);
    }

    public static void Pop(Pushed pushed)
    {
        if (pushed.Vars > 0) ImGui.PopStyleVar(pushed.Vars);
        if (pushed.Colors > 0) ImGui.PopStyleColor(pushed.Colors);
    }

    // ---------------------------------------------------------------- buttons

    // A view's main action, filled with the accent. A plain Dalamud button when the theme is off.
    public static bool PrimaryButton(string label, Vector2 size = default)
    {
        using var colors = Filled(Accent, OnAccent, On);
        return ImGui.Button(label, size);
    }

    public static bool PrimaryIconButton(string id, FontAwesomeIcon icon)
    {
        using var colors = Filled(Accent, OnAccent, On);
        return ImGuiComponents.IconButton(id, icon);
    }

    // STOP and anything that removes something: filled red with the theme and red text
    // without, so it stands out in both styles.
    public static bool DangerButton(string label, Vector2 size = default)
    {
        using var colors = DangerColors();
        return ImGui.Button(label, size);
    }

    public static bool DangerIconButton(string id, FontAwesomeIcon icon)
    {
        using var colors = DangerColors();
        return ImGuiComponents.IconButton(id, icon);
    }

    // A link to another service, in that service's own colour, with or without the theme.
    public static bool BrandButton(FontAwesomeIcon icon, string text, uint rgb)
    {
        var fill = Rgb(rgb);
        var dark = 0.2126f * fill.X + 0.7152f * fill.Y + 0.0722f * fill.Z <= 0.5f;
        using var colors = Filled(fill, dark ? White : Rgb(0x1E1606), true);
        return ImGuiComponents.IconButtonWithText(icon, text);
    }

    private static ImRaii.ColorDisposable DangerColors() => On
        ? Filled(DangerFill, White, true)
        : ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudRed);

    private static ImRaii.ColorDisposable Filled(Vector4 fill, Vector4 text, bool condition) =>
        ImRaii.PushColor(ImGuiCol.Button, fill, condition)
            .Push(ImGuiCol.ButtonHovered, Lighter(fill), condition)
            .Push(ImGuiCol.ButtonActive, Darker(fill), condition)
            .Push(ImGuiCol.Text, text, condition);

    // Dark text on a light accent and white on a dark one, so a player's own colour stays readable.
    private static Vector4 OnAccent
    {
        get
        {
            var a = Accent;
            return 0.2126f * a.X + 0.7152f * a.Y + 0.0722f * a.Z > 0.5f ? Rgb(0x1E1606) : White;
        }
    }

    // ---------------------------------------------------------------- labels

    // A short status in a rounded, tinted pill with the theme, as tall as a frame so it
    // sits beside buttons. Without the theme it is coloured text.
    public static void Pill(string text, Tone tone)
    {
        var color = Color(tone);
        if (!On)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, color)) ImGui.TextUnformatted(text);
            return;
        }
        var pad = new Vector2(8 * ImGuiHelpers.GlobalScale, ImGui.GetStyle().FramePadding.Y);
        var size = ImGui.CalcTextSize(text) + pad * 2;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(start, start + size, ImGui.GetColorU32(color with { W = 0.16f }), size.Y / 2);
        draw.AddText(start + pad, ImGui.GetColorU32(color), text);
        ImGui.Dummy(size);
    }

    // How wide Pill draws the text, for layouts that reserve space.
    public static float PillWidth(string text) => ImGui.CalcTextSize(text).X + (On ? 16 * ImGuiHelpers.GlobalScale : 0);

    // A settings group heading: small, dim and upper case with the theme, and a plain title without.
    public static void Section(string title)
    {
        ImGui.Spacing();
        using (ImRaii.PushColor(ImGuiCol.Text, Muted, On)) ImGui.TextUnformatted(On ? title.ToUpperInvariant() : title);
        ImGui.Separator();
    }

    // ---------------------------------------------------------------- colour maths

    public static Vector4 Rgb(uint rgb, float alpha = 1f) =>
        new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);

    public static uint ToRgb(Vector3 color) =>
        ((uint)Math.Round(Math.Clamp(color.X, 0, 1) * 255) << 16) | ((uint)Math.Round(Math.Clamp(color.Y, 0, 1) * 255) << 8) |
        (uint)Math.Round(Math.Clamp(color.Z, 0, 1) * 255);

    private static Vector4 Mix(Vector4 from, Vector4 to, float amount) => (from + (to - from) * amount) with { W = 1 };
    private static Vector4 Lighter(Vector4 color) => Mix(color, White, 0.15f);
    private static Vector4 Darker(Vector4 color) => Mix(color, new Vector4(0, 0, 0, 1), 0.15f);
}

// A window of this plugin: wears the theme while it draws, when the theme is on.
public abstract class ThemedWindow(string name, ImGuiWindowFlags flags = ImGuiWindowFlags.None) : Window(name, flags)
{
    private Theme.Pushed pushed;

    // Dalamud calls PostDraw after every PreDraw, once the window has ended, so the pushes
    // always balance. The counts are kept, so switching the theme off mid-frame still pops
    // exactly what was pushed.
    public override void PreDraw() => pushed = Theme.Push();

    public override void PostDraw()
    {
        Theme.Pop(pushed);
        pushed = default;
    }
}
