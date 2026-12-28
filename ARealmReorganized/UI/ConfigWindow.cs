using System;
using System.Linq;
using System.Numerics;
using ARealmReorganized.Automation.Engine;
using ARealmReorganized.Services;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace ARealmReorganized.UI;

// The settings window: the limits the batches keep to, the stop hotkey, and the look.
public sealed class ConfigWindow : ThemedWindow
{
    private readonly Plugin plugin;
    private bool capturingHotkey;

    // A change that is in the settings but not in the file yet.
    private bool unsaved;

    public ConfigWindow(Plugin plugin) : base("A Realm Reorganized+ Settings###ARRPlusConfig", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(500, 420),
            MaximumSize = new Vector2(900, 1200),
        };
    }

    // Closing the window while it waits for a key must not leave the next key press bound.
    public override void OnClose()
    {
        plugin.Input.CancelCapture();
        capturingHotkey = false;
        SaveChanges();
    }

    public override void Draw()
    {
        var changed = DrawLimits();
        changed |= DrawPace();
        changed |= DrawRoom();
        DrawKeepList();
        DrawStopHotkey();
        changed |= DrawInterface();
        unsaved |= changed;

        // A slider or the colour picker changes its value on every frame of a drag. The file
        // is written once, when the mouse or the field lets go.
        if (!ImGui.IsAnyItemActive()) SaveChanges();
    }

    private void SaveChanges()
    {
        if (!unsaved) return;
        unsaved = false;
        plugin.Config.Save();
    }

    // A run reads its limits when it starts, so they are locked while one is going.
    private bool DrawLimits()
    {
        var c = plugin.Config;
        var changed = false;

        Theme.Section("Limits");
        using var locked = ImRaii.Disabled(plugin.Runner.Running);
        using var grid = Grid("##limitsGrid");
        if (!grid.Success) return false;

        changed |= Row("Free bag slots",
            "How many inventory bag slots a batch leaves free. A batch that takes items out of the dresser, or " +
            "retrieves materia, ends cleanly when it gets down to this.",
            () => IntField("##freeBags", Limits.FreeBagSlots(c.FreeBagSlots), 0, Limits.MaxFreeBagSlots, v => c.FreeBagSlots = v));
        changed |= Row("Free Armoury Chest slots",
            "How many slots a batch leaves free in each Armoury Chest section. It only counts when your game puts " +
            "gear from the dresser there instead of in the bags.",
            () => IntField("##freeArmoury", Limits.FreeArmourySlots(c.FreeArmourySlots), 0, Limits.MaxFreeArmourySlots,
                v => c.FreeArmourySlots = v));
        changed |= Row("Glamour prisms to keep",
            "How many glamour prisms the set batch leaves in your inventory. Each piece that goes into an outfit " +
            "costs one, and the batch ends cleanly rather than go under this.",
            () => IntField("##prisms", Limits.PrismReserve(c.PrismReserve), 0, Limits.MaxPrismReserve, v => c.PrismReserve = v));
        return changed;
    }

    private bool DrawPace()
    {
        var c = plugin.Config;
        var changed = false;
        var (min, max) = Limits.Pace(c.PaceMinMilliseconds, c.PaceMaxMilliseconds);

        Theme.Section("Pace");
        using var locked = ImRaii.Disabled(plugin.Runner.Running);
        using var grid = Grid("##paceGrid");
        if (!grid.Success) return false;

        changed |= Row("Shortest wait between moves",
            "Every move waits a fresh, random time between the shortest and the longest. It cannot be set under " +
            "one second.",
            () => SecondsField("##paceMin", min, Limits.FastestPaceMilliseconds, Limits.SlowestPaceMilliseconds, v =>
            {
                c.PaceMinMilliseconds = v;
                if (c.PaceMaxMilliseconds < v) c.PaceMaxMilliseconds = v;
            }));
        changed |= Row("Longest wait between moves",
            "The longest a move waits. A wider range makes the rhythm less even.",
            () => SecondsField("##paceMax", max, min, Limits.SlowestPaceMilliseconds, v => c.PaceMaxMilliseconds = v));
        return changed;
    }

    private bool DrawRoom()
    {
        var c = plugin.Config;

        Theme.Section("Inn room");
        using var locked = ImRaii.Disabled(plugin.Runner.Running);
        using var grid = Grid("##roomGrid");
        if (!grid.Success) return false;

        return Row("Open the dresser and the armoire",
            "A batch opens the Glamour Dresser or the armoire by itself and closes it when it is done, and a dresser " +
            "to armoire move goes through all its cycles after one approval. Scan opens them once too, when the game " +
            "has not loaded them in this session. Your character does not move: stand where the two are in reach. " +
            "This is for an inn room. Off, you open them yourself.",
            () =>
            {
                var on = c.OpenWindowsAutomatically;
                if (!ImGui.Checkbox("##openWindows", ref on)) return false;
                c.OpenWindowsAutomatically = on;
                return true;
            });
    }

    // What the player locked with the lock buttons of the main window, and the way to
    // unlock an item that no tab lists any more. A change is saved at once.
    private void DrawKeepList()
    {
        var keep = plugin.Keep;
        Theme.Section($"Keep list ({keep.Count})");
        MainWindow.TextDisabledWrapped(
            "No batch and no plan moves or discards these items. To add one, click the lock at the end of its row " +
            "in the main window.");
        if (keep.Count == 0) return;

        var frozen = plugin.MainWindow.KeepFrozen;
        uint removed = 0;
        var height = Math.Min(keep.Count, 6) * ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().WindowPadding.Y * 2;
        using (var list = ImRaii.Child("##keepList", new Vector2(0, height), true))
        {
            if (list)
            {
                var entries = keep.Items
                    .Select(id => (Id: id, Name: plugin.MainWindow.ResolveItemName(id)))
                    .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                foreach (var (id, name) in entries)
                {
                    using (ImRaii.Disabled(frozen))
                    {
                        if (ImGuiComponents.IconButton($"unkeep{id}", FontAwesomeIcon.Times)) removed = id;
                    }
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip(frozen
                            ? "The keep list is locked while a run or a plan is active."
                            : "Take this item off the keep list.");
                    ImGui.SameLine();
                    ImGui.TextUnformatted(name);
                }
            }
        }
        if (removed != 0 && keep.Remove(removed)) plugin.MainWindow.KeepChanged();
    }

    private void DrawStopHotkey()
    {
        var c = plugin.Config;

        Theme.Section("Stop");
        using var grid = Grid("##stopGrid");
        if (!grid.Success) return;

        Row("Stop hotkey",
            "Halts a run at once, wherever the cursor is and even with this plugin's windows closed. The same as the " +
            "STOP button and /arr stop.",
            () =>
            {
                if (capturingHotkey && plugin.Input.IsCapturing)
                {
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted("Press a key combination... (Esc cancels)");
                    return false;
                }
                capturingHotkey = false;

                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(StopHotkeyWatcher.Describe(c.StopHotkey));
                ImGui.SameLine();
                if (ImGui.Button("Set##stopHotkey"))
                {
                    capturingHotkey = true;
                    plugin.Input.BeginCapture(hotkey =>
                    {
                        c.StopHotkey = hotkey;
                        c.Save();
                    });
                }
                ImGui.SameLine();
                if (ImGui.Button("Clear##stopHotkey"))
                {
                    c.StopHotkey = new Hotkey();
                    c.Save();
                }
                return false;
            });
    }

    private bool DrawInterface()
    {
        var c = plugin.Config;
        var changed = false;

        Theme.Section("Interface");
        using (var grid = Grid("##interfaceGrid"))
        {
            if (grid.Success)
            {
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
                changed |= Row("Show a summary after each run",
                    "When a batch or a Tidy all plan ends, also after a halt, a window says how it went: what moved, " +
                    "and every item that did not go as asked, with the reason.",
                    () =>
                    {
                        var on = c.ShowRunSummary;
                        if (!ImGui.Checkbox("##showSummary", ref on)) return false;
                        c.ShowRunSummary = on;
                        return true;
                    });
                if (Plugin.BadgesLive)
                changed |= Row("Show armoire badges on item icons",
                    "A badge on the corner of an item's icon: a green check mark when the armoire holds the item, an " +
                    "amber dot when the armoire can hold it but does not hold it yet. It shows in the game's own " +
                    "windows (bags, Armoury Chest, saddlebag, retainer, Glamour Dresser) and in this plugin's lists.",
                    () =>
                    {
                        var on = c.ShowCollectBadges;
                        if (!ImGui.Checkbox("##showCollectBadges", ref on)) return false;
                        c.ShowCollectBadges = on;
                        return true;
                    });
                changed |= Row("Show owned state on item tooltips",
                    "The game's item tooltip gets one line for an item the armoire can hold or that is a piece of an " +
                    "outfit set: in the armoire (green), owned in another place and where (blue), or not owned (amber). " +
                    "It shows wherever the game shows the tooltip: shops, the market board, chat links.",
                    () =>
                    {
                        var on = c.ShowOwnedOnTooltips;
                        if (!ImGui.Checkbox("##showOwnedOnTooltips", ref on)) return false;
                        c.ShowOwnedOnTooltips = on;
                        return true;
                    });
                changed |= Row("Save the log after a problem",
                    "When a run halts, ends early or leaves an item that did not move, the plugin writes that run's " +
                    $"log to a text file in the plugin's own folder. It keeps the {LogFile.AutoKept} newest of these files. " +
                    "A file from the Save log button is never deleted.",
                    () =>
                    {
                        var on = c.SaveLogAfterProblem;
                        if (!ImGui.Checkbox("##saveLogAfterProblem", ref on)) return false;
                        c.SaveLogAfterProblem = on;
                        return true;
                    });
                changed |= Row("Show what's new after an update",
                    "After an update, a window says what changed, one time, when you open the main window. " +
                    "The About tab opens it again.",
                    () =>
                    {
                        var on = c.ShowWhatsNew;
                        if (!ImGui.Checkbox("##showWhatsNew", ref on)) return false;
                        c.ShowWhatsNew = on;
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
        Theme.Tag("Dyed", Tone.Warning);
        ImGui.SameLine();
        Theme.Tag("Kept by you", Tone.Info);
        ImGui.SameLine();
        Theme.StatChip("Dresser", "390 / 800", 390f / 800f, dim: false);
        Theme.Callout("A message to read before you start looks like this.", Tone.Info);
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

    private static bool IntField(string id, int value, int min, int max, Action<int> set)
    {
        var edited = value;
        if (!ImGui.InputInt(id, ref edited)) return false;
        edited = Math.Clamp(edited, min, max);
        if (edited == value) return false;
        set(edited);
        return true;
    }

    // A wait shown in seconds and stored in milliseconds, to the nearest tenth of a second.
    private static bool SecondsField(string id, int milliseconds, int minMilliseconds, int maxMilliseconds, Action<int> set)
    {
        var seconds = milliseconds / 1000f;
        if (!ImGui.SliderFloat(id, ref seconds, minMilliseconds / 1000f, maxMilliseconds / 1000f, "%.1f s")) return false;
        var edited = Math.Clamp((int)MathF.Round(seconds * 10) * 100, minMilliseconds, maxMilliseconds);
        if (edited == milliseconds) return false;
        set(edited);
        return true;
    }

    // Two columns: the label with its help marker, then the control.
    private static ImRaii.TableDisposable Grid(string id)
    {
        var grid = ImRaii.Table(id, 2, ImGuiTableFlags.SizingStretchProp);
        if (!grid.Success) return grid;
        ImGui.TableSetupColumn("##label", ImGuiTableColumnFlags.WidthStretch, 0.45f);
        ImGui.TableSetupColumn("##control", ImGuiTableColumnFlags.WidthStretch, 0.55f);
        return grid;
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
