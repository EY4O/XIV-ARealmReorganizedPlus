using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace ARealmReorganized.UI;

// The settings window. For now it holds the look only; the automation settings join it
// when the automation does.
public sealed class ConfigWindow : ThemedWindow
{
    private readonly Plugin plugin;

    public ConfigWindow(Plugin plugin) : base("A Realm Reorganized+ Settings###ARRPlusConfig", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(460, 300),
            MaximumSize = new Vector2(900, 1200),
        };
    }

    public override void Draw()
    {
        var changed = DrawInterface();
        if (changed) plugin.Config.Save();
    }

    private bool DrawInterface()
    {
        var c = plugin.Config;
        var changed = false;

        Theme.Section("Interface");
        using (var grid = ImRaii.Table("##interfaceGrid", 2, ImGuiTableFlags.SizingStretchProp))
        {
            if (grid)
            {
                ImGui.TableSetupColumn("##label", ImGuiTableColumnFlags.WidthStretch, 0.45f);
                ImGui.TableSetupColumn("##control", ImGuiTableColumnFlags.WidthStretch, 0.55f);

                changed |= Row("Use the plugin theme",
                    "Dark panels, rounded corners, and one accent colour on each window's main button, the checkmarks " +
                    "and the selected tab. Off returns the plugin's windows to Dalamud's own styling. STOP stays red " +
                    "either way.",
                    () =>
                    {
                        var on = c.UseTheme;
                        if (!ImGui.Checkbox("##useTheme", ref on)) return false;
                        c.UseTheme = on;
                        return true;
                    });
                changed |= Row("Accent colour",
                    "The colour of main buttons, checkmarks and the selected tab. Moogle violet is the default.",
                    () => AccentPicker(c));
                if (c.Accent == AccentChoice.Custom)
                    changed |= Row("Custom colour",
                        "Any colour you like. Text on it turns dark or light by itself so it stays readable.",
                        () =>
                        {
                            var rgb = Theme.Rgb(c.CustomAccent);
                            var color = new Vector3(rgb.X, rgb.Y, rgb.Z);
                            if (!ImGui.ColorEdit3("##customAccent", ref color, ImGuiColorEditFlags.DisplayHex)) return false;
                            c.CustomAccent = Theme.ToRgb(color);
                            return true;
                        });
            }
        }

        // Every style side by side. The buttons do nothing: they only show how the real ones look.
        Theme.Section("Preview");
        Theme.PrimaryButton("Main action##preview");
        ImGui.SameLine();
        ImGui.Button("Other action##preview");
        ImGui.SameLine();
        Theme.DangerButton("Stop##preview");
        foreach (var (text, tone) in new[] { ("Idle", Tone.Neutral), ("Running", Tone.Accent), ("Done", Tone.Success),
                     ("Not scanned", Tone.Warning), ("Halted", Tone.Danger) })
        {
            Theme.Pill(text, tone);
            ImGui.SameLine();
        }
        ImGui.NewLine();
        if (!c.UseTheme) ImGui.TextDisabled("The theme is off: this is Dalamud's own styling, with STOP kept red.");

        return changed;
    }

    private static bool AccentPicker(Configuration c)
    {
        var names = Theme.Accents.Select(a => a.Name).ToArray();
        var index = Math.Max(0, Array.FindIndex(Theme.Accents, a => a.Choice == c.Accent));
        if (!ImGui.Combo("##accent", ref index, names)) return false;
        c.Accent = Theme.Accents[index].Choice;
        return true;
    }

    private static bool Row(string label, string help, Func<bool> control)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        ImGui.SameLine();
        ImGuiComponents.HelpMarker(help);
        ImGui.TableNextColumn();
        ImGui.SetNextItemWidth(-1);
        return control();
    }
}
