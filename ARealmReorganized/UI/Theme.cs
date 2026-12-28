using System;
using System.Linq;
using System.Numerics;
using Dalamud;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.ManagedFontAtlas;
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

    // The large text, as a multiple of the normal text size.
    private const float LargeScale = 1.6f;

    // The icon of an empty list, as a multiple of the normal icon size, and the icons that are
    // made at that size. One that isn't here still shows, but stretched and so a little soft.
    private const float EmptyIconScale = 2.4f;

    private static readonly FontAwesomeIcon[] EmptyIcons =
    [
        FontAwesomeIcon.Search, FontAwesomeIcon.CheckCircle, FontAwesomeIcon.Star, FontAwesomeIcon.LayerGroup, FontAwesomeIcon.Users,
    ];

    private static IFontHandle? largeFont;
    private static IFontHandle? emptyIconFont;

    // The player's own Dalamud font and the icon font, made at the large sizes. Stretching the
    // normal ones instead leaves their edges soft. A size below zero is a multiple of the player's font size.
    public static void LoadFonts(IFontAtlas atlas)
    {
        largeFont = atlas.NewDelegateFontHandle(e => e.OnPreBuild(
            toolkit => toolkit.AddDalamudDefaultFont(-LargeScale)));
        emptyIconFont = atlas.NewDelegateFontHandle(e => e.OnPreBuild(
            toolkit => toolkit.AddDalamudAssetFont(DalamudAsset.FontAwesomeFreeSolid, new SafeFontConfig
            {
                SizePx = UiBuilder.DefaultFontSizePx * EmptyIconScale,
                GlyphRanges = [.. EmptyIcons.SelectMany(icon => new[] { (ushort)icon, (ushort)icon }), 0],
            })));
    }

    public static void UnloadFonts()
    {
        largeFont?.Dispose();
        emptyIconFont?.Dispose();
        largeFont = emptyIconFont = null;
    }

    // Large text until it is disposed. The normal font stays while the large one is not ready.
    public static IDisposable? PushLarge() => largeFont?.Push();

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

    // ---------------------------------------------------------------- building blocks
    //
    // Each of these has a plain form for when the theme is off, so a window is written
    // once and reads the same either way.

    // A short word about a row, such as "Dyed": a tinted label as tall as the row's tick.
    public static void Tag(string text, Tone tone, string? tooltip = null)
    {
        var color = Color(tone);
        if (!On)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, color)) ImGui.TextUnformatted(text);
        }
        else
        {
            var scale = ImGuiHelpers.GlobalScale;
            var pad = new Vector2(6 * scale, ImGui.GetStyle().FramePadding.Y);
            var size = new Vector2(ImGui.CalcTextSize(text).X + pad.X * 2, ImGui.GetFrameHeight());
            var start = ImGui.GetCursorScreenPos();
            var inset = new Vector2(0, 2 * scale);
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(start + inset, start + size - inset, ImGui.GetColorU32(color with { W = 0.15f }), 4 * scale);
            draw.AddText(start + pad, ImGui.GetColorU32(color), text);
            ImGui.Dummy(size);
        }
        if (tooltip != null && ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
    }

    // Something to read before going on: an icon and the text in a tinted box across the
    // window, with a bar in the same colour at its left edge.
    public static void Callout(string text, Tone tone)
    {
        var color = Color(tone);
        if (!On)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, color))
            using (ImRaii.TextWrapPos(0f))
                ImGui.TextUnformatted(text);
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var pad = new Vector2(10 * scale, 7 * scale);
        var iconWidth = ImGui.GetFontSize() * 1.6f;
        var width = ImGui.GetContentRegionAvail().X;
        var wrap = Math.Max(60 * scale, width - pad.X * 2 - iconWidth);
        var size = new Vector2(width, ImGui.CalcTextSize(text, false, wrap).Y + pad.Y * 2);
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var tint = ImGui.GetColorU32(color);
        draw.AddRectFilled(start, start + size, ImGui.GetColorU32(color with { W = 0.10f }), 5 * scale);
        draw.AddRectFilled(start, start + new Vector2(3 * scale, size.Y), tint, 2 * scale);
        DrawIcon(draw, IconOf(tone), start + pad, ImGui.GetFontSize(), tint);
        draw.AddText(
            ImGui.GetFont(), ImGui.GetFontSize(), start + pad + new Vector2(iconWidth, 0),
            ImGui.GetColorU32(ImGuiCol.Text), text, wrap);
        ImGui.Dummy(size);
    }

    // A list with nothing in it: a large dim icon, what that means, and what to do next.
    public static void EmptyState(FontAwesomeIcon icon, string title, string text = "")
    {
        if (!On)
        {
            MainWindow.TextDisabledWrapped(text.Length == 0 ? title : $"{title} {text}");
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var room = ImGui.GetContentRegionAvail();
        ImGui.Dummy(new Vector2(0, Math.Max(12 * scale, room.Y * 0.18f)));

        DrawEmptyIcon(icon, ImGui.GetCursorScreenPos(), room.X, ImGui.GetColorU32(Muted with { W = 0.55f }));
        ImGui.Dummy(new Vector2(room.X, ImGui.GetFontSize() * EmptyIconScale + 6 * scale));

        CenteredBlock(title, room.X, null);
        if (text.Length > 0) CenteredBlock(text, room.X, Muted);
    }

    // One number of a result, large, over what it counts.
    public static void StatTile(string value, string label, Tone tone)
    {
        if (!On)
        {
            ImGui.BulletText($"{value} {label}");
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var pad = new Vector2(12 * scale, 8 * scale);
        var large = ImGui.GetFontSize() * LargeScale;
        var size = StatTileSize(value, label);
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(start, start + size, ImGui.GetColorU32(Surface), 6 * scale);
        using (PushLarge()) draw.AddText(start + pad, ImGui.GetColorU32(Color(tone)), value);
        draw.AddText(start + pad + new Vector2(0, large + 2 * scale), ImGui.GetColorU32(Muted), label);
        ImGui.Dummy(size);
    }

    public static Vector2 StatTileSize(string value, string label)
    {
        var scale = ImGuiHelpers.GlobalScale;
        float valueWidth;
        using (PushLarge()) valueWidth = ImGui.CalcTextSize(value).X;
        return new Vector2(
            Math.Max(valueWidth, ImGui.CalcTextSize(label).X) + 24 * scale,
            ImGui.GetFontSize() * (LargeScale + 1) + 18 * scale);
    }

    // A small count in the status bar. fraction, when there is one, is how full the thing
    // is, as a line along the bottom that turns yellow and then red near the end.
    public static void StatChip(string label, string value, float? fraction, bool dim)
    {
        if (!On)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Muted, dim)) ImGui.TextUnformatted($"{label} {value}");
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var pad = new Vector2(8 * scale, ImGui.GetStyle().FramePadding.Y);
        var labelWidth = ImGui.CalcTextSize(label).X;
        var gap = 5 * scale;
        var size = new Vector2(labelWidth + gap + ImGui.CalcTextSize(value).X + pad.X * 2, ImGui.GetFrameHeight());
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(start, start + size, ImGui.GetColorU32(Frame), 5 * scale);
        draw.AddText(start + pad, ImGui.GetColorU32(Muted), label);
        draw.AddText(
            start + pad + new Vector2(labelWidth + gap, 0),
            dim ? ImGui.GetColorU32(Muted) : ImGui.GetColorU32(ImGuiCol.Text), value);
        if (fraction is { } full)
        {
            var tone = full >= 0.97f ? Tone.Danger : full >= 0.85f ? Tone.Warning : Tone.Accent;
            FillLine(draw, start + new Vector2(pad.X, size.Y - 3 * scale), size.X - pad.X * 2, full, Color(tone));
        }
        ImGui.Dummy(size);
    }

    // How much of a group is done, as a thin line along the bottom of the header that was
    // just drawn. Its text says the same in numbers, so without the theme there is no line.
    public static void HeaderProgress(float fraction)
    {
        if (!On) return;
        var scale = ImGuiHelpers.GlobalScale;
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        FillLine(
            ImGui.GetWindowDrawList(), new Vector2(min.X, max.Y - 2 * scale), max.X - min.X, fraction,
            fraction >= 1f ? Success : Accent);
    }

    // The stages of a plan, one block each: the ones behind it filled, the current one
    // brighter than the ones to come. The text above it has the numbers.
    public static void StageBar(int current, int count)
    {
        if (!On || count <= 0) return;
        var scale = ImGuiHelpers.GlobalScale;
        var gap = 4 * scale;
        var height = 5 * scale;
        var width = ImGui.GetContentRegionAvail().X;
        var block = Math.Max(1, (width - gap * (count - 1)) / count);
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        for (var i = 0; i < count; i++)
        {
            var color = i + 1 < current ? Accent : i + 1 == current ? Lighter(Accent) : Frame;
            var left = start + new Vector2(i * (block + gap), 0);
            draw.AddRectFilled(left, left + new Vector2(block, height), ImGui.GetColorU32(color), 2 * scale);
        }
        ImGui.Dummy(new Vector2(width, height));
    }

    // Puts the next thing beside the last one when it still fits in the window.
    public static void SameLineIfFits(float width)
    {
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width <= right) ImGui.SameLine();
    }

    // ---------------------------------------------------------------- rows

    private static int rowsDrawn;

    // Every window starts its stripes anew, or they would swap from one frame to the next.
    public static void RestartRows() => rowsDrawn = 0;

    // One row of a list, for as long as the result is not disposed. With the theme every
    // second row has a faint background, and so has the one under the mouse. The
    // background goes behind the row's own content, and is as tall as the row turned out.
    // wrapAt is where the row's text wraps, in the window, or null for the window's edge.
    // Do not open a table or another row inside a row.
    public static IDisposable Row(float? wrapAt = null) => new RowScope(wrapAt);

    private sealed class RowScope : IDisposable
    {
        private readonly IDisposable wrap;
        private readonly bool striped = On;
        private readonly bool even;
        private readonly Vector2 start;
        private readonly float width;

        public RowScope(float? wrapAt)
        {
            wrap = ImRaii.TextWrapPos(wrapAt ?? 0f);
            if (!striped) return;
            even = rowsDrawn++ % 2 == 0;
            start = ImGui.GetCursorScreenPos();
            width = ImGui.GetContentRegionAvail().X;
            var draw = ImGui.GetWindowDrawList();
            draw.ChannelsSplit(2);
            draw.ChannelsSetCurrent(1);
        }

        public void Dispose()
        {
            wrap.Dispose();
            if (!striped) return;

            var spacing = ImGui.GetStyle().ItemSpacing.Y;
            var min = start - new Vector2(0, spacing / 2);
            var max = new Vector2(start.X + width, ImGui.GetCursorScreenPos().Y - spacing / 2);
            var hovered = ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(min, max);
            var draw = ImGui.GetWindowDrawList();
            draw.ChannelsSetCurrent(0);
            if (hovered || even)
                draw.AddRectFilled(
                    min, max,
                    ImGui.GetColorU32(hovered ? Accent with { W = 0.10f } : White with { W = 0.025f }),
                    3 * ImGuiHelpers.GlobalScale);
            draw.ChannelsMerge();
        }
    }

    // ---------------------------------------------------------------- drawing helpers

    private static FontAwesomeIcon IconOf(Tone tone) => tone switch
    {
        Tone.Success => FontAwesomeIcon.CheckCircle,
        Tone.Warning => FontAwesomeIcon.ExclamationTriangle,
        Tone.Danger => FontAwesomeIcon.ExclamationTriangle,
        _ => FontAwesomeIcon.InfoCircle,
    };

    private static void DrawIcon(ImDrawListPtr draw, FontAwesomeIcon icon, Vector2 position, float size, uint color) =>
        draw.AddText(UiBuilder.IconFont, size, position, color, icon.ToIconString());

    // In the middle of this width.
    private static void DrawEmptyIcon(FontAwesomeIcon icon, Vector2 start, float width, uint color)
    {
        var ready = emptyIconFont is { Available: true } && EmptyIcons.Contains(icon);
        using var font = (ready ? emptyIconFont! : Service.PluginInterface.UiBuilder.IconFontHandle).Push();
        var stretch = ready ? 1f : EmptyIconScale;
        var text = icon.ToIconString();
        var left = Math.Max(0, (width - ImGui.CalcTextSize(text).X * stretch) / 2);
        ImGui.GetWindowDrawList().AddText(
            ImGui.GetFont(), ImGui.GetFontSize() * stretch, start + new Vector2(left, 0), color, text);
    }

    private static void FillLine(ImDrawListPtr draw, Vector2 start, float width, float fraction, Vector4 color)
    {
        var height = 2 * ImGuiHelpers.GlobalScale;
        draw.AddRectFilled(start, start + new Vector2(width, height), ImGui.GetColorU32(White with { W = 0.08f }), height / 2);
        var filled = width * Math.Clamp(fraction, 0f, 1f);
        if (filled >= 1f)
            draw.AddRectFilled(start, start + new Vector2(filled, height), ImGui.GetColorU32(color), height / 2);
    }

    // Text in the middle of the window, wrapped to a width that is easy to read.
    private static void CenteredBlock(string text, float room, Vector4? color)
    {
        var wrap = Math.Min(room, 420 * ImGuiHelpers.GlobalScale);
        var width = Math.Min(wrap, ImGui.CalcTextSize(text, false, wrap).X + 1);
        var left = ImGui.GetCursorPosX() + Math.Max(0, (room - width) / 2);
        ImGui.SetCursorPosX(left);
        using (ImRaii.PushColor(ImGuiCol.Text, color ?? White, color != null))
        using (ImRaii.TextWrapPos(left + width + 1))
            ImGui.TextUnformatted(text);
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
    public override void PreDraw()
    {
        pushed = Theme.Push();
        Theme.RestartRows();
    }

    public override void PostDraw()
    {
        Theme.Pop(pushed);
        pushed = default;
    }
}
