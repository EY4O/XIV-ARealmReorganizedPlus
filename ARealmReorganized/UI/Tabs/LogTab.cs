using System;
using System.Linq;
using System.Numerics;
using ARealmReorganized.Automation.Engine;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace ARealmReorganized.UI.Tabs;

internal sealed class LogTab
{
    private readonly Plugin plugin;
    private string filter = string.Empty;

    public LogTab(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public string TabLabel => "Log###log";

    public void Draw()
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextItemWidth(260 * scale);
        ImGui.InputTextWithHint("##logFilter", "Filter (action, item, result, detail)", ref filter, 128);
        ImGui.SameLine();
        if (ImGui.Button("Save log")) plugin.SaveLog();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Write the whole log to a text file in a \"logs\" folder beside the plugin's settings.");
        ImGui.SameLine();
        if (ImGui.Button("Clear log")) plugin.ActionLog.Clear();
        ImGui.SameLine();
        using (ImRaii.Disabled(plugin.LastSummary == null))
        {
            if (ImGui.Button("Last summary")) plugin.ShowLastSummary();
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(plugin.LastSummary == null
                ? "No run has ended in this session yet."
                : "Open the summary of the last run or plan again.");
        ImGui.SameLine();
        ImGui.TextDisabled($"{plugin.ActionLog.Count} entries (newest first, in memory only)");

        var entries = plugin.ActionLog.Snapshot().AsEnumerable().Reverse();
        if (filter.Length > 0) entries = entries.Where(Matches);

        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.Borders | ImGuiTableFlags.Resizable |
                                      ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp;
        using var table = ImRaii.Table("##actionLog", 5, flags, new Vector2(0, 0));
        if (!table) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthFixed, 70 * scale);
        ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed, 110 * scale);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthFixed, 180 * scale);
        ImGui.TableSetupColumn("Result", ImGuiTableColumnFlags.WidthFixed, 110 * scale);
        ImGui.TableSetupColumn("Detail", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableHeadersRow();

        foreach (var entry in entries)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(entry.Time.ToLocalTime().ToString("HH:mm:ss"));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(entry.Action);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(entry.Item ?? "");
            ImGui.TableNextColumn();
            var tone = ToneOf(entry);
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.Color(tone), tone != Tone.Neutral))
                ImGui.TextUnformatted(entry.Outcome);
            ImGui.TableNextColumn();
            ImGui.TextWrapped(entry.Detail);
        }
    }

    // What a line is to the player: something that worked, something to look at, or a stop.
    // The steps on the way to a result keep the plain text colour.
    private static Tone ToneOf(LogEntry entry) => entry.Outcome switch
    {
        "Done" or "Discarded" or "Retrieved" or "Batch done" or "Plan complete" or "Plan done" => Tone.Success,
        "Skipped" or "Left out" or "Kept" or "Refused" or "No room" or "Finished" or "Ended early"
            or "Plan paused" or "Plan ended" or "Stage skipped" or "Cancelled" => Tone.Warning,
        "Halted" or "Lost" or "Not started" => Tone.Danger,
        "Ended" when entry.Detail.StartsWith("Failed", StringComparison.Ordinal) => Tone.Danger,
        "Started" or "Stage started" => Tone.Accent,
        _ => Tone.Neutral,
    };

    private bool Matches(LogEntry entry) =>
        Contains(entry.Action) || Contains(entry.Item) || Contains(entry.Outcome) || Contains(entry.Detail);

    private bool Contains(string? text) => text != null && text.Contains(filter, StringComparison.OrdinalIgnoreCase);
}
