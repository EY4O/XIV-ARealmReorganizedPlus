using System;
using System.Collections.Generic;
using System.Numerics;
using ARealmReorganized.Logic;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using LuminaItem = Lumina.Excel.Sheets.Item;

namespace ARealmReorganized.UI;

// An item's own game icon in one of the plugin's windows, with the badge that says what
// the armoire has to do with the item: a green check mark when the armoire holds it, an
// amber dot when the armoire can hold it and does not. No badge for anything else.
internal static class ItemIcon
{
    // The same two colours with and without the theme, so the badge always means the same.
    internal static readonly Vector4 CollectedColor = new(0.30f, 0.78f, 0.38f, 1f);
    internal static readonly Vector4 NotCollectedColor = new(0.96f, 0.68f, 0.18f, 1f);
    private static readonly Vector4 Rim = new(0.05f, 0.05f, 0.07f, 0.9f);
    private static readonly Vector4 Mark = new(1f, 1f, 1f, 1f);

    private static readonly Dictionary<uint, uint> IconIds = new();

    // Draws the icon as one item of this size, then the badge over its top left corner.
    // tip: what a mouse over the icon says, when there is a badge.
    public static void Draw(uint itemId, CollectState state, float size, string tip)
    {
        var start = ImGui.GetCursorScreenPos();
        var iconId = IconOf(itemId);
        var wrap = iconId == 0 ? null : Service.TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrDefault();
        if (wrap != null) ImGui.Image(wrap.Handle, new Vector2(size, size));
        else ImGui.Dummy(new Vector2(size, size));
        var hovered = ImGui.IsItemHovered();

        DrawBadge(start, size, state);
        if (hovered && tip.Length > 0) ImGui.SetTooltip(tip);
    }

    // The badge alone, for the legend.
    public static void DrawBadge(Vector2 iconStart, float iconSize, CollectState state)
    {
        if (state == CollectState.None) return;

        var radius = MathF.Max(4f, iconSize * 0.24f);
        var center = iconStart + new Vector2(radius, radius);
        var draw = ImGui.GetWindowDrawList();
        draw.AddCircleFilled(center, radius + 1f, ImGui.GetColorU32(Rim));
        draw.AddCircleFilled(center, radius, ImGui.GetColorU32(state == CollectState.Collected ? CollectedColor : NotCollectedColor));
        if (state != CollectState.Collected) return;

        // The check mark: a short stroke down, then a long one up.
        var thickness = MathF.Max(1.5f, radius * 0.32f);
        var low = center + new Vector2(-radius * 0.12f, radius * 0.42f);
        draw.AddLine(center + new Vector2(-radius * 0.52f, 0f), low, ImGui.GetColorU32(Mark), thickness);
        draw.AddLine(low, center + new Vector2(radius * 0.56f, -radius * 0.42f), ImGui.GetColorU32(Mark), thickness);
    }

    private static uint IconOf(uint itemId)
    {
        if (IconIds.TryGetValue(itemId, out var known)) return known;
        var row = Service.DataManager.GetExcelSheet<LuminaItem>()?.GetRowOrDefault(itemId);
        var iconId = row is null ? 0u : row.Value.Icon;
        IconIds[itemId] = iconId;
        return iconId;
    }
}
