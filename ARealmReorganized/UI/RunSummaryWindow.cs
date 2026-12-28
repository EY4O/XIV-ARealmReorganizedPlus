using System.Numerics;
using ARealmReorganized.Automation.Engine;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace ARealmReorganized.UI;

// What the last run or plan did, on one page: how it ended, what moved, and every item
// that did not go as asked, with the reason. It only reports; nothing here starts anything.
public sealed class RunSummaryWindow : ThemedWindow
{
    private const string WindowId = "###ARRPlusRunSummary";

    private readonly Plugin plugin;
    private RunSummary? summary;

    public RunSummaryWindow(Plugin plugin) : base($"Run summary{WindowId}", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        Size = new Vector2(520, 420);
        SizeCondition = ImGuiCond.Appearing;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(420, 260),
            MaximumSize = new Vector2(900, 1200),
        };
    }

    public void Show(RunSummary result)
    {
        summary = result;
        WindowName = $"Run summary: {result.Title}{WindowId}";
        IsOpen = true;
    }

    public override void Draw()
    {
        if (summary is not { } result) return;

        // Yellow for a run that went to its end and still left something to look at.
        Theme.Callout(result.Outcome, result.Halted ? Tone.Danger : result.HasProblem ? Tone.Warning : Tone.Success);
        ImGui.Spacing();

        if (result.Totals.Count > 0)
        {
            for (var i = 0; i < result.Totals.Count; i++)
            {
                var total = result.Totals[i];
                var count = total.Count.ToString();
                if (i > 0 && Theme.On) Theme.SameLineIfFits(Theme.StatTileSize(count, total.Label).X);
                Theme.StatTile(count, total.Label, total.Label == RunSummary.LostLabel ? Tone.Danger : Tone.Success);
            }
        }
        else
        {
            MainWindow.TextDisabledWrapped("Nothing was moved.");
        }
        ImGui.Spacing();

        var footerHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
        using (var list = ImRaii.Child("##summaryList", new Vector2(0, -footerHeight), true))
        {
            if (list) DrawSections(result);
        }

        if (ImGui.Button("Close", new Vector2(120 * ImGuiHelpers.GlobalScale, 0))) IsOpen = false;
        ImGui.SameLine();
        var show = plugin.Config.ShowRunSummary;
        if (ImGui.Checkbox("Show this after each run", ref show))
        {
            plugin.Config.ShowRunSummary = show;
            plugin.Config.Save();
        }
    }

    private static void DrawSections(RunSummary result)
    {
        foreach (var section in result.Sections)
        {
            Theme.Section(section.Title);
            if (section.Result.Length > 0) ImGui.TextWrapped(section.Result);

            foreach (var note in section.Notes)
            {
                using var row = Theme.Row();
                using (ImRaii.PushColor(ImGuiCol.Text, Theme.Warning))
                    ImGui.TextUnformatted(note.Item.Length == 0 ? note.Outcome : $"{note.Outcome}: {note.Item}");
                if (note.Detail.Length == 0 && note.GameSaid.Length == 0) continue;
                ImGui.Indent();
                if (note.Detail.Length > 0) MainWindow.TextDisabledWrapped(note.Detail);
                if (note.GameSaid.Length > 0) MainWindow.TextDisabledWrapped($"The game said: {note.GameSaid}");
                ImGui.Unindent();
            }
        }
    }
}
