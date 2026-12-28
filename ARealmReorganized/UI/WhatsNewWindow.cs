using System;
using System.Collections.Generic;
using System.Numerics;
using ARealmReorganized.Logic;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace ARealmReorganized.UI;

// What changed in the installed version, and in the ones before it. The plugin opens it
// one time after an update; the About tab opens it again. It only reports.
public sealed class WhatsNewWindow : ThemedWindow
{
    private readonly Plugin plugin;
    private IReadOnlyList<VersionNotes> versions = Array.Empty<VersionNotes>();

    public WhatsNewWindow(Plugin plugin) : base("What's new in A Realm Reorganized+###ARRPlusWhatsNew", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        Size = new Vector2(520, 360);
        SizeCondition = ImGuiCond.Appearing;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(420, 240),
            MaximumSize = new Vector2(900, 1200),
        };
    }

    public void Show()
    {
        versions = WhatsNew.UpTo(Service.PluginInterface.Manifest.AssemblyVersion);
        IsOpen = true;
    }

    public override void Draw()
    {
        var footerHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
        using (var list = ImRaii.Child("##whatsNewList", new Vector2(0, -footerHeight), true))
        {
            if (list) DrawVersions();
        }

        if (ImGui.Button("Close", new Vector2(120 * ImGuiHelpers.GlobalScale, 0))) IsOpen = false;
        ImGui.SameLine();
        var show = plugin.Config.ShowWhatsNew;
        if (ImGui.Checkbox("Show this after an update", ref show))
        {
            plugin.Config.ShowWhatsNew = show;
            plugin.Config.Save();
        }
    }

    // The newest version is open; the older ones are folded below it.
    private void DrawVersions()
    {
        if (versions.Count == 0)
        {
            MainWindow.TextDisabledWrapped("There are no notes for this version.");
            return;
        }

        for (var i = 0; i < versions.Count; i++)
        {
            var notes = versions[i];
            var title = $"Version {WhatsNew.Text(notes.Version)}";
            if (i == 0)
            {
                Theme.Pill(title, Tone.Accent);
                ImGui.Spacing();
                DrawChanges(notes);
                continue;
            }

            if (i == 1) ImGui.Spacing();
            if (ImGui.CollapsingHeader($"{title}##older{i}")) DrawChanges(notes);
        }
    }

    private static void DrawChanges(VersionNotes notes)
    {
        foreach (var change in notes.Changes)
        {
            ImGui.Bullet();
            ImGui.SameLine();
            ImGui.TextWrapped(change);
        }
    }
}
