using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace ARealmReorganized.UI;

public sealed record PreviewRow(string Name, string Note, bool Warn);

// What may stand between the preview and Start, looked at afresh every frame since the
// game can change under the window: a line of plain information, a caution that still
// lets the batch start, and a blocker that does not.
public sealed record PreviewState(string? Info = null, string? Caution = null, string? Blocker = null);

// Everything the preview needs to describe one batch and to start it.
public sealed class BatchPreview
{
    public required string Title { get; init; }
    public required string Summary { get; init; }
    public required IReadOnlyList<PreviewRow> Rows { get; init; }
    public required Func<PreviewState> Check { get; init; }

    // Starts the run; false when it could not start.
    public required Func<bool> Start { get; init; }

    // What the button that starts the run says. A batch that destroys something names it.
    public string StartLabel { get; init; } = "Start";

    // True for a batch that cannot be undone; its start button is drawn as a danger.
    public bool Destructive { get; init; }

    // For a preview that something else is waiting on: called once the run has started,
    // or when the window was closed, or its preview replaced, without a start.
    public Action? Started { get; init; }
    public Action? Cancelled { get; init; }
}

// The one approval before a batch runs: the full list of moves, what could stop it, and
// Start. Nothing is sent to the game until Start is pressed here.
public sealed class BatchPreviewWindow : ThemedWindow
{
    private const string WindowId = "###ARRPlusBatchPreview";

    private BatchPreview? preview;
    private bool started;

    // Closed by Cancel, by its own close button or from outside: not approved, unless
    // the close is the one that follows a start.
    public override void OnClose()
    {
        if (!started) preview?.Cancelled?.Invoke();
    }

    public BatchPreviewWindow() : base($"Batch preview{WindowId}", ImGuiWindowFlags.NoCollapse)
    {
        Size = new Vector2(500, 440);
        SizeCondition = ImGuiCond.Appearing;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(420, 300),
            MaximumSize = new Vector2(900, 1200),
        };
    }

    public void Show(BatchPreview batch)
    {
        // A preview that is replaced while still open was not approved.
        if (IsOpen && !started) preview?.Cancelled?.Invoke();
        started = false;
        preview = batch;
        WindowName = $"Batch preview: {batch.Title}{WindowId}";
        IsOpen = true;
    }

    public override void Draw()
    {
        if (preview is not { } batch) return;
        var state = batch.Check();

        ImGui.TextWrapped(batch.Summary);
        ImGui.Spacing();
        if (state.Info != null) MainWindow.TextDisabledWrapped(state.Info);
        if (state.Caution != null) Colored(Theme.Danger, state.Caution);
        if (state.Blocker != null) Colored(Theme.Warning, state.Blocker);
        ImGui.Spacing();

        var footerHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
        using (var list = ImRaii.Child("##previewList", new Vector2(0, -footerHeight), true))
        {
            if (list) DrawRows(batch.Rows);
        }

        var buttonSize = new Vector2(120 * ImGuiHelpers.GlobalScale, 0);
        using (ImRaii.Disabled(state.Blocker != null || batch.Rows.Count == 0))
        {
            var label = $"{batch.StartLabel}###start";
            var pressed = batch.Destructive ? Theme.DangerButton(label, buttonSize) : Theme.PrimaryButton(label, buttonSize);
            if (pressed && batch.Start())
            {
                started = true;
                IsOpen = false;
                batch.Started?.Invoke();
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel", buttonSize)) IsOpen = false;
    }

    private static void DrawRows(IReadOnlyList<PreviewRow> rows)
    {
        foreach (var row in rows)
        {
            ImGui.TextUnformatted(row.Name);
            if (row.Note.Length == 0) continue;
            ImGui.SameLine();
            if (row.Warn)
            {
                using (ImRaii.PushColor(ImGuiCol.Text, Theme.Warning))
                using (ImRaii.TextWrapPos(0f))
                    ImGui.TextUnformatted(row.Note);
            }
            else
            {
                MainWindow.TextDisabledWrapped(row.Note);
            }
        }
    }

    private static void Colored(Vector4 color, string text)
    {
        using (ImRaii.TextWrapPos(0f)) ImGui.TextColored(color, text);
    }
}
