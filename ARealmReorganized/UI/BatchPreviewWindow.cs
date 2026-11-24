using System;
using System.Collections.Generic;
using System.Numerics;
using ARealmReorganized.Automation.Batches;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace ARealmReorganized.UI;

// The one approval before a batch runs: the full list of moves, what could stop it, and
// Start. Nothing is sent to the game until Start is pressed here.
public sealed class BatchPreviewWindow : ThemedWindow
{
    private readonly Plugin plugin;
    private IReadOnlyList<RestoreCandidate> picks = Array.Empty<RestoreCandidate>();

    public BatchPreviewWindow(Plugin plugin)
        : base("Batch preview: duplicates out of the dresser###ARRPlusBatchPreview", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        Size = new Vector2(480, 420);
        SizeCondition = ImGuiCond.Appearing;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(400, 300),
            MaximumSize = new Vector2(900, 1200),
        };
    }

    public void Show(IReadOnlyList<RestoreCandidate> selected)
    {
        picks = selected;
        IsOpen = true;
    }

    public override void Draw()
    {
        var game = plugin.DresserActions;
        var reserve = Plugin.FreeSlotReserve;
        var dresserOpen = game.IsDresserOpen;
        var free = FreeSlotsOrNull();
        var room = free is { } f ? Math.Max(0, f - reserve) : 0;

        ImGui.TextWrapped(
            $"{picks.Count} {(picks.Count == 1 ? "item moves" : "items move")} from the Glamour Dresser to your inventory. " +
            "Nothing is discarded.");
        ImGui.Spacing();

        if (free is { } freeNow)
            MainWindow.TextDisabledWrapped(
                $"Free inventory slots: {freeNow}. The batch keeps {reserve} free, so this run can move up to {room}.");

        string? blocker = null;
        if (!dresserOpen) blocker = "Open the Glamour Dresser first. It must stay open during the batch.";
        else if (free is null) blocker = "The inventory is not loaded yet.";
        else if (room == 0) blocker = $"The inventory has {free} free slots, and the batch keeps {reserve} free.";
        else if (plugin.Halt.IsHalted) blocker = "Halted. Clear the halt with Resume first.";
        else if (plugin.Runner.Running) blocker = "Another run is active.";

        if (blocker != null)
        {
            using (ImRaii.TextWrapPos(0f)) ImGui.TextColored(Theme.Warning, blocker);
        }
        else if (picks.Count > room)
        {
            using (ImRaii.TextWrapPos(0f))
                ImGui.TextColored(Theme.Warning,
                    $"Only {room} of the {picks.Count} items fit. The batch ends when {reserve} free slots are left.");
        }
        ImGui.Spacing();

        var footerHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
        using (var list = ImRaii.Child("##previewList", new Vector2(0, -footerHeight), true))
        {
            if (list) DrawList();
        }

        using (ImRaii.Disabled(blocker != null || picks.Count == 0))
        {
            if (Theme.PrimaryButton("Start", new Vector2(120 * ImGuiHelpers.GlobalScale, 0)))
            {
                if (plugin.StartDuplicateRestore(picks)) IsOpen = false;
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel", new Vector2(120 * ImGuiHelpers.GlobalScale, 0))) IsOpen = false;
    }

    private void DrawList()
    {
        foreach (var pick in picks)
        {
            ImGui.TextUnformatted(plugin.MainWindow.ResolveItemName(pick.ItemId));
            ImGui.SameLine();
            if (pick.IsDyed)
            {
                using (ImRaii.PushColor(ImGuiCol.Text, Theme.Warning)) ImGui.TextUnformatted("dyed copy");
            }
            else
            {
                MainWindow.TextDisabledWrapped(pick.Note);
            }
        }
    }

    private int? FreeSlotsOrNull()
    {
        try { return plugin.DresserActions.FreeInventorySlots(); }
        catch (InvalidOperationException) { return null; }
    }
}
