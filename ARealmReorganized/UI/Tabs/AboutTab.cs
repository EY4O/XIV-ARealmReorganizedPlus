using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace ARealmReorganized.UI.Tabs;

// What the plugin is, its version and its commands. The support button is not here: it
// sits at the right end of the main window's tab row.
internal sealed class AboutTab(Plugin plugin)
{
    private static readonly (string Command, string Effect)[] Commands =
    [
        ("/arr", "Open or close this window."),
        ("/arr config", "Open or close the settings."),
        ("/arr collection", "Open or close the collection."),
        ("/arr stop", "Halt a run at once."),
        ("/arr resume", "Clear the halt."),
    ];

    private const string WhatsNewLabel = "What's new";

    public string TabLabel => "About###about";

    public void Draw()
    {
        var manifest = Service.PluginInterface.Manifest;

        ImGui.Spacing();
        ImGui.SetWindowFontScale(1.5f);
        Centered(manifest.Name, disabled: false);
        ImGui.SetWindowFontScale(1f);
        var version = $"Version {manifest.AssemblyVersion}";
        ImGui.SetCursorPosX(
            Math.Max(0, (ImGui.GetContentRegionAvail().X - Theme.PillWidth(version)) / 2) + ImGui.GetCursorPosX());
        Theme.Pill(version, Tone.Accent);
        Centered("Tidy up your glam collection.", disabled: true);
        ImGui.Dummy(new System.Numerics.Vector2(0, 4 * ImGuiHelpers.GlobalScale));
        var buttonWidth = ImGui.CalcTextSize(WhatsNewLabel).X + ImGui.GetStyle().FramePadding.X * 2;
        ImGui.SetCursorPosX(Math.Max(0, (ImGui.GetContentRegionAvail().X - buttonWidth) / 2) + ImGui.GetCursorPosX());
        if (ImGui.Button(WhatsNewLabel)) plugin.WhatsNewWindow.Show();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("What changed in this version, and in the versions before it.");
        Gap();

        MainWindow.TextDisabledWrapped(
            "Scans your Glamour Dresser for items that can be moved to the Armoire, detects sets that can be " +
            "regrouped, and helps you free inventory, retainer and chocobo saddlebag space.");
        Gap();

        Theme.Section("Commands");
        foreach (var (command, effect) in Commands)
        {
            using var row = Theme.Row();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.AccentText, command);
            ImGui.SameLine(140 * ImGuiHelpers.GlobalScale);
            MainWindow.TextDisabledWrapped(effect);
        }
    }

    private static void Gap() => ImGui.Dummy(new System.Numerics.Vector2(0, 8 * ImGuiHelpers.GlobalScale));

    private static void Centered(string text, bool disabled)
    {
        ImGui.SetCursorPosX(
            Math.Max(0, (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X) / 2) + ImGui.GetCursorPosX());
        if (disabled) ImGui.TextDisabled(text);
        else ImGui.TextUnformatted(text);
    }
}
