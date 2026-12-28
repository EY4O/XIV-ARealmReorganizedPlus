using System;
using System.Collections.Generic;
using System.Linq;
using ARealmReorganized.Automation.Batches;
using ARealmReorganized.UI;

namespace ARealmReorganized;

// The "tidy all" plan: the batches one after another on one approval. Each stage starts
// from a fresh scan and through the same preview a player would open for it, so every
// check a single batch makes before it starts is made here too.
public sealed partial class Plugin
{
    private const string TidyAction = "Tidy";

    // The plan that is under way, or null.
    public TidyPlan? Tidy { get; private set; }

    // The plan has put the discard list on screen and waits for the player's answer.
    public bool TidyAwaitsApproval { get; private set; }

    // The current stage has a run going, or had one that has just ended.
    private bool tidyStageStarted;

    // What the preview window shows, and starts, for "Tidy all".
    public BatchPreview PreviewTidy() => PreviewPlan(
        new TidyPlan(),
        "Six stages run one after the other, each from a new scan: dresser to armoire, retrieve materia, " +
        "bags to armoire, duplicates out, discard copies, sets into outfits. Each stage takes every item " +
        "in its list, but a gear set's items stay, items on your keep list stay, one copy of each duplicate " +
        "stays in the dresser, and a copy with materia, a dye or a glamour is not discarded. " +
        "The plugin opens and closes the dresser and the armoire. Nothing is discarded without a second " +
        "approval.");

    // The same for the collection's button: the armoire stages only, and only for the
    // pieces of the listed outfits that are owned but not in the armoire yet.
    public BatchPreview PreviewStoreOwned(IReadOnlySet<uint> pieces)
    {
        // The lists come from a scan, and the collection may be open with none made yet.
        if (!Runner.Running && Tidy == null) MainWindow.ScanNow();
        return PreviewPlan(
            new TidyPlan("Store owned pieces", TidyPlan.IntoArmoire, pieces),
            "Three stages run one after the other, each from a new scan: dresser to armoire, retrieve materia, " +
            "bags to armoire. They take the pieces of the collection's outfits that you own outside the armoire. " +
            "An outfit in the dresser is taken apart for its pieces. A gear set's items stay, and so do items on your " +
            "keep list and pieces on a " +
            "retainer or in the saddlebag. The plugin opens and closes the dresser and the armoire. Nothing is " +
            "discarded.");
    }

    // The lists are what the last scan saw; the later stages scan again and may find more.
    private BatchPreview PreviewPlan(TidyPlan plan, string summary)
    {
        var rows = new List<PreviewRow>();
        var total = 0;
        var number = 0;

        void Stage(TidyStage stage, Func<IReadOnlyList<PreviewRow>> items, string note)
        {
            if (!plan.Stages.Contains(stage)) return;
            var list = items();
            number++;
            total += list.Count;
            rows.Add(new PreviewRow($"{number}. {TidyPlan.StageName(stage)}: {list.Count} now", note, false));
            rows.AddRange(list.Select(item => item with { Name = "      " + item.Name }));
        }

        Stage(TidyStage.DresserToArmoire,
            () => plan.TransferPicks(MainWindow.TransferCandidates, MainWindow.OpenOutfitCandidates)
                .Select(p => new PreviewRow(MainWindow.ResolveItemName(p.ItemId), p.Note, p.IsDyed)).ToList(),
            "Loose pieces, and every outfit the armoire can replace, taken apart.");
        Stage(TidyStage.RetrieveMateria,
            () => plan.MateriaPicks(MainWindow.OpenStoreCandidates)
                .Select(p => new PreviewRow(MainWindow.ResolveItemName(p.Item.ItemId), $"{p.Item.MateriaCount} materia", true)).ToList(),
            "Before the armoire strips it.");
        Stage(TidyStage.BagsToArmoire,
            () => plan.StorePicks(MainWindow.OpenStoreCandidates)
                .Select(p => new PreviewRow(MainWindow.ResolveItemName(p.Item.ItemId), p.Note, !p.Item.IsSafe)).ToList(),
            "Also what the stages before it bring.");
        Stage(TidyStage.DuplicatesOut,
            () => plan.DuplicatePicks(MainWindow.RestoreCandidates)
                .Select(p => new PreviewRow(MainWindow.ResolveItemName(p.ItemId), p.Note, false)).ToList(),
            "One copy of each item stays in the dresser.");
        Stage(TidyStage.Discard,
            () => plan.DiscardPicks(MainWindow.DiscardCandidates)
                .Select(p => new PreviewRow(MainWindow.ResolveItemName(p.Item.ItemId), p.Note, p.Note.Length > 0)).ToList(),
            "The plan stops here and shows the list of that moment for your approval.");
        Stage(TidyStage.SetsIntoOutfits,
            () => plan.SetPicks(MainWindow.OpenSetCandidates)
                .Select(p => new PreviewRow(p.Name, DescribeSet(p), p.DyedPieces > 0)).ToList(),
            "From what is still loose in the dresser by then.");

        return new BatchPreview
        {
            Title = plan.Name.ToLowerInvariant(),
            Summary = summary,
            Rows = rows,
            Check = () => CheckTidy(plan, total),
            Start = () => StartTidy(plan),
        };
    }

    private PreviewState CheckTidy(TidyPlan plan, int total)
    {
        var caution =
            "Dyed items lose their dye in the armoire. The game can fail a materia retrieval, and a failure destroys " +
            "that materia. An outfit that the armoire can replace is taken apart." +
            (plan.Stages.Contains(TidyStage.SetsIntoOutfits)
                ? " Each piece that goes into an outfit costs one glamour prism, and an outfit keeps no dye."
                : "");

        string info;
        try
        {
            info = $"Glamour prisms: {SetActions.GlamourPrisms()}. Free inventory slots: {DresserActions.FreeInventorySlots()}.";
        }
        catch (InvalidOperationException)
        {
            return new(Caution: caution, Blocker: "The inventory is not loaded yet.");
        }

        var blocker = !OpensWindows ? "Set \"Open the dresser and the armoire\" to on in the settings. The plan needs it."
            : Halt.IsHalted ? "Halted. Clear the halt with Resume first."
            : Runner.Running || Tidy != null ? "Another run is active."
            : RoomSteps.ReachBlocker(RoomActions, RoomObject.Dresser)
              ?? RoomSteps.ReachBlocker(RoomActions, RoomObject.Armoire)
              ?? (!RoomActions.IsDresserLoaded || !RoomActions.IsArmoireLoaded
                  ? "Click Scan first. The game has not loaded the dresser or the armoire in this session."
                  : total == 0 ? "The scan found nothing that this plan can move."
                  : null);
        return new(info, caution, blocker);
    }

    private bool StartTidy(TidyPlan plan)
    {
        if (Halt.IsHalted || Runner.Running || Tidy != null) return false;
        Tidy = plan;
        tidyStageStarted = false;
        TidyAwaitsApproval = false;
        // The summary covers the whole plan, from this line on.
        summaryStart = ActionLog.Record(TidyAction, "Started", $"{plan.Count} stages.", plan.Name);
        return true;
    }

    // Ends the plan where it is. A run that is going finishes by itself, or stops with STOP.
    public void EndTidy(string? reason)
    {
        if (Tidy is not { } ended) return;
        Tidy = null;
        tidyStageStarted = false;
        ActionLog.Record(TidyAction, reason == null ? "Plan done" : "Plan ended", reason ?? "All stages are behind.");
        Service.ChatGui.Print(reason == null ? $"{ended.Name} is done." : $"{ended.Name} ended: {reason}", Name, null);

        if (!TidyAwaitsApproval) return;
        TidyAwaitsApproval = false;
        BatchPreview.IsOpen = false;
    }

    // Framework calls this again on the next frame whatever happens, so an error in it
    // would come back sixty times a second. It ends the plan instead.
    private void ContinueTidySafely()
    {
        try
        {
            ContinueTidy();
        }
        catch (Exception ex)
        {
            Service.Log.Error(ex, "Tidy plan failed.");
            EndTidy($"An error stopped it: {ex.Message}");
        }
    }

    // Called every frame. Between runs it moves the plan on: the stage whose run has
    // ended is behind, and the next one that has something to do is started.
    private void ContinueTidy()
    {
        if (Tidy is not { } plan) return;
        if (Halt.IsHalted)
        {
            if (!Runner.Running) EndTidy("A halt stopped it. Start it again after Resume; it begins from a new scan.");
            return;
        }
        if (Runner.Running || nextStage != PlanStage.None) return;
        if (!Service.ClientState.IsLoggedIn)
        {
            EndTidy("Logged out.");
            return;
        }
        if (TidyAwaitsApproval) return;

        if (tidyStageStarted)
        {
            tidyStageStarted = false;

            // A dresser-to-armoire move that stopped short would leave its guide waiting.
            // The plan goes on instead: what is in the bags is the next stages' to store.
            if (TransferPlan != null || pendingArmoire.Count > 0) EndTransferPlan();
            plan.Advance();
        }

        // One scan serves every stage up to the next one that runs: a stage that is
        // skipped moved nothing, so the lists are still those of this moment.
        var scanned = false;
        while (plan.Current is { } stage)
        {
            if (!scanned) MainWindow.ScanNow();
            scanned = true;
            if (StartTidyStage(plan, stage)) return;
            plan.Advance();
        }
        EndTidy(null);
    }

    // Starts the stage, or puts its approval on screen. False when the stage has nothing
    // to do or cannot start, in which case the plan goes on to the next one.
    private bool StartTidyStage(TidyPlan plan, TidyStage stage)
    {
        var name = TidyPlan.StageName(stage);
        BatchPreview? preview = null;
        switch (stage)
        {
            case TidyStage.DresserToArmoire:
            {
                var picks = plan.TransferPicks(MainWindow.TransferCandidates, MainWindow.OpenOutfitCandidates);
                if (picks.Count > 0) preview = PreviewDresserToArmoire(picks);
                break;
            }
            case TidyStage.RetrieveMateria:
            {
                var picks = plan.MateriaPicks(MainWindow.OpenStoreCandidates);
                if (picks.Count > 0) preview = PreviewMateriaRetrieve(picks);
                break;
            }
            case TidyStage.BagsToArmoire:
            {
                var picks = plan.StorePicks(MainWindow.OpenStoreCandidates);
                if (picks.Count > 0) preview = PreviewArmoireStore(picks);
                break;
            }
            case TidyStage.DuplicatesOut:
            {
                var picks = plan.DuplicatePicks(MainWindow.RestoreCandidates);
                if (picks.Count > 0) preview = PreviewDuplicateRestore(picks);
                break;
            }
            case TidyStage.Discard:
            {
                var picks = plan.DiscardPicks(MainWindow.DiscardCandidates);
                if (picks.Count > 0)
                    preview = PreviewArmoireDiscard(picks, started: OnTidyDiscardApproved, cancelled: OnTidyDiscardDeclined);
                break;
            }
            default:
            {
                var picks = plan.SetPicks(MainWindow.OpenSetCandidates);
                if (picks.Count > 0) preview = PreviewSetRegroup(picks);
                break;
            }
        }

        if (preview == null)
        {
            ActionLog.Record(TidyAction, "Stage skipped", "Nothing to do.", name);
            return false;
        }

        var blocker = preview.Check().Blocker;
        if (blocker != null)
        {
            ActionLog.Record(TidyAction, "Stage skipped", blocker, name);
            return false;
        }

        var position = $"Stage {plan.Number} of {plan.Count}.";
        if (stage == TidyStage.Discard)
        {
            TidyAwaitsApproval = true;
            BatchPreview.Show(preview);
            ActionLog.Record(TidyAction, "Waiting", $"{position} The discard list waits for your approval.", name);
            Service.ChatGui.Print($"{plan.Name} waits for your approval of the discard list.", Name, null);
            return true;
        }

        if (!preview.Start())
        {
            EndTidy($"{name} did not start.");
            return true;
        }
        tidyStageStarted = true;
        ActionLog.Record(TidyAction, "Stage started", position, name);
        return true;
    }

    private void OnTidyDiscardApproved()
    {
        if (!TidyAwaitsApproval) return;
        TidyAwaitsApproval = false;
        tidyStageStarted = true;
    }

    // Cancel, or a closed window, skips the discard stage; the plan goes on.
    private void OnTidyDiscardDeclined()
    {
        if (!TidyAwaitsApproval || Tidy is not { } plan) return;
        TidyAwaitsApproval = false;
        ActionLog.Record(TidyAction, "Stage skipped", "The discard list was not approved. Nothing was discarded.",
            TidyPlan.StageName(TidyStage.Discard));
        plan.Advance();
    }
}
