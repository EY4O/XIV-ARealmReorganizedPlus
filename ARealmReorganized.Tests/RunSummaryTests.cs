using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Tests;

public class RunSummaryTests
{
    private static ActionLog Log(params (string Action, string Outcome, string Detail, string? Item)[] lines)
    {
        var log = new ActionLog();
        foreach (var line in lines) log.Record(line.Action, line.Outcome, line.Detail, line.Item);
        return log;
    }

    [Fact]
    public void ASingleRunSaysWhatItMovedAndHowItEnded()
    {
        var log = Log(
            ("Run", "Started", "", "Bags to armoire"),
            ("Store", "Asked", "Asked the armoire window to store it (key 5).", "Orison Skirt"),
            ("Store", "Confirmed", "Pressed Yes on the game's confirmation.", "Orison Skirt"),
            ("Store", "Done", "In the armoire.", "Orison Skirt"),
            ("Store", "Done", "In the armoire.", "Bihu Boots"),
            ("Store", "Batch done", "2 stored in the armoire, 0 skipped, 0 not started.", null),
            ("Run", "Ended", "Complete", null));

        var summary = RunSummary.From(log.Snapshot());

        Assert.Equal("Bags to armoire", summary.Title);
        Assert.False(summary.Halted);
        Assert.Equal("Complete", summary.Outcome);
        Assert.Equal([new SummaryTotal("stored in the armoire", 2)], summary.Totals);
        var section = Assert.Single(summary.Sections);
        Assert.Equal("Bags to armoire", section.Title);
        Assert.Equal("2 stored in the armoire, 0 skipped, 0 not started.", section.Result);
        Assert.Empty(section.Notes);
    }

    [Fact]
    public void EveryItemThatDidNotGoAsAskedIsListedWithItsReason()
    {
        var log = Log(
            ("Run", "Started", "", "Discard copies"),
            ("Discard", "Kept", "This item has a sell value, so the Grand Company may take it in an Expert Delivery. It stays in your inventory.", "Vanguard Halfgloves"),
            ("Discard", "Discarded", "The armoire keeps its copy.", "Orison Skirt"),
            ("Discard", "Batch done", "1 discarded, 1 kept, 0 not started.", null));

        var summary = RunSummary.From(log.Snapshot());

        var note = Assert.Single(Assert.Single(summary.Sections).Notes);
        Assert.Equal("Kept", note.Outcome);
        Assert.Equal("Vanguard Halfgloves", note.Item);
        Assert.Contains("Grand Company", note.Detail);
        Assert.Equal([new SummaryTotal("copies discarded", 1)], summary.Totals);
    }

    [Fact]
    public void PiecesOfAnOutfitThatWasNotMadeAreNamedAndThoseOfAFinishedOneAreNot()
    {
        var log = Log(
            ("Run", "Started", "", "Sets into outfits"),
            ("Outfit", "Taken out", "Dresser slot 1 to the inventory, for Set A.", "Piece A"),
            ("Outfit", "Done", "2 pieces stored, 2 glamour prisms used.", "Set A"),
            ("Outfit", "Taken out", "Dresser slot 2 to the inventory, for Set B.", "Piece B"),
            ("Run", "Halted", "STOP button", null));

        var notes = RunSummary.From(log.Snapshot()).Sections.SelectMany(s => s.Notes)
            .Where(n => n.Outcome == "In your inventory").ToList();

        Assert.Equal("Piece B", Assert.Single(notes).Item);
    }

    [Fact]
    public void APlanHasASectionForEachStageAlsoForTheStagesThatWereSkipped()
    {
        var log = Log(
            ("Tidy", "Started", "6 stages.", null),
            ("Tidy", "Stage skipped", "Nothing to do.", "Dresser to armoire"),
            ("Tidy", "Stage skipped", "Nothing to do.", "Retrieve materia"),
            ("Run", "Started", "", "Sets into outfits"),
            ("Tidy", "Stage started", "Stage 6 of 6.", "Sets into outfits"),
            ("Room", "Opened", "Interacted with the Glamour Dresser.", null),
            ("Outfit", "Left out", "Unique item, and you already carry one. It stays loose in the dresser.", "Makai Priest's Coronet"),
            ("Outfit", "Skipped", "No piece of this set could be used.", "Makai Priest's Attire"),
            ("Outfit", "Batch done", "0 outfits, 0 pieces and glamour prisms, 1 sets skipped, 0 not started.", null),
            ("Run", "Ended", "Complete", null),
            ("Tidy", "Plan done", "All stages are behind.", null));

        var summary = RunSummary.From(log.Snapshot());

        Assert.Equal("Tidy all", summary.Title);
        Assert.Equal("Complete", summary.Outcome);
        Assert.Empty(summary.Totals);
        Assert.Equal(["Dresser to armoire", "Retrieve materia", "Sets into outfits"], summary.Sections.Select(s => s.Title));
        Assert.Equal("Skipped: Nothing to do.", summary.Sections[0].Result);
        Assert.Equal(["Left out", "Skipped"], summary.Sections[2].Notes.Select(n => n.Outcome));
    }

    [Fact]
    public void AMoveInSeveralRunsCountsAcrossAllOfThem()
    {
        var log = Log(
            ("Run", "Started", "", "Dresser to armoire, stage 1"),
            ("Restore", "Done", "Left dresser slot 4.", "A"),
            ("Restore", "Done", "Left dresser slot 5.", "B"),
            ("Restore", "Ended early", "No room left in your bags. 2 moved to the inventory, 0 skipped, 1 not started.", null),
            ("Run", "Ended", "Complete", null),
            ("Run", "Started", "", "Dresser to armoire, stage 2"),
            ("Store", "Done", "In the armoire.", "A"),
            ("Store", "Done", "In the armoire.", "B"),
            ("Store", "Batch done", "2 stored in the armoire, 0 skipped, 0 not started.", null),
            ("Run", "Ended", "Complete", null));

        var summary = RunSummary.From(log.Snapshot());

        Assert.Equal("Dresser to armoire, stage 1", summary.Title);
        Assert.Equal(
            [new SummaryTotal("taken out of the dresser", 2), new SummaryTotal("stored in the armoire", 2)], summary.Totals);
        Assert.Equal(2, summary.Sections.Count);
        Assert.StartsWith("Ended early: No room left", summary.Sections[0].Result);
    }

    [Fact]
    public void AHaltIsSaidFirstWithItsReason()
    {
        var log = Log(
            ("Run", "Started", "", "Duplicates out of dresser"),
            ("Restore", "Done", "Left dresser slot 4.", "A"),
            ("Run", "Ended", "Failed: Timed out: Confirm B. Check the game before you resume.", null),
            ("Stop", "Halted", "Failed: Timed out: Confirm B. Check the game before you resume.", null));

        var summary = RunSummary.From(log.Snapshot());

        Assert.True(summary.Halted);
        Assert.StartsWith("Halted: Failed: Timed out: Confirm B.", summary.Outcome);
        Assert.Equal([new SummaryTotal("taken out of the dresser", 1)], summary.Totals);
    }

    [Fact]
    public void APlanThatWasEndedSaysWhy()
    {
        var log = Log(
            ("Tidy", "Started", "6 stages.", null),
            ("Tidy", "Stage skipped", "Nothing to do.", "Dresser to armoire"),
            ("Tidy", "Plan ended", "You ended it.", null));

        Assert.Equal("Ended: You ended it.", RunSummary.From(log.Snapshot()).Outcome);
    }

    [Fact]
    public void WhatTheGameSaidJustBeforeAnItemDidNotMoveIsThatItemsReason()
    {
        var log = Log(
            ("Run", "Started", "", "Duplicates out of dresser"),
            ("Game", "ErrorMessage", "Unable to retrieve item.", null),
            ("Game", "ErrorMessage", "Unable to retrieve item.", null),
            ("Restore", "Refused", "The game refused 5 times to take it out, and does not say why.", "Orison Skirt"),
            ("Restore", "Skipped", "Unique item, and you already carry one. It stays in the dresser.", "Bihu Boots"),
            ("Restore", "Batch done", "0 moved to the inventory, 2 skipped (1 refused by the game), 0 not started.", null));

        var notes = Assert.Single(RunSummary.From(log.Snapshot()).Sections).Notes;

        Assert.Equal(["Refused", "Skipped"], notes.Select(n => n.Outcome));
        Assert.Equal("Unable to retrieve item.", notes[0].GameSaid);
        Assert.Equal("", notes[1].GameSaid);
    }

    [Fact]
    public void WhatTheGameSaidAtAnyOtherTimeIsNotInTheSummary()
    {
        var log = Log(
            ("Run", "Started", "", "Bags to armoire"),
            ("Game", "ErrorMessage", "You cannot do that while occupied.", null),
            ("Store", "Done", "In the armoire.", "Orison Skirt"),
            ("Store", "Skipped", "The armoire already holds this item.", "Bihu Boots"),
            ("Game", "ErrorMessage", "Unable to store item.", null),
            ("Store", "Batch done", "1 stored in the armoire, 1 skipped, 0 not started.", null));

        var note = Assert.Single(Assert.Single(RunSummary.From(log.Snapshot()).Sections).Notes);

        Assert.Equal("Skipped", note.Outcome);
        Assert.Equal("", note.GameSaid);
    }

    [Fact]
    public void WhatTheGameSaidJustBeforeAStepFailedIsSaidWithTheFailure()
    {
        var log = Log(
            ("Run", "Started", "", "Bags to armoire"),
            ("Store", "Asked", "Asked the armoire window to store it (key 5).", "Orison Skirt"),
            ("Game", "ErrorMessage", "Unable to store item.", null),
            ("Run", "Ended", "Failed: Timed out: Confirm Orison Skirt. Check the game before you resume.", null),
            ("Stop", "Halted", "Failed: Timed out: Confirm Orison Skirt. Check the game before you resume.", null));

        var summary = RunSummary.From(log.Snapshot());
        var note = Assert.Single(Assert.Single(summary.Sections).Notes);

        Assert.True(summary.Halted);
        Assert.Equal("Failed", note.Outcome);
        Assert.StartsWith("Failed: Timed out: Confirm Orison Skirt.", note.Detail);
        Assert.Equal("Unable to store item.", note.GameSaid);
    }

    [Fact]
    public void ARunThatFailedWithoutAGameLineHasNoFailureNote()
    {
        var log = Log(
            ("Run", "Started", "", "Bags to armoire"),
            ("Run", "Ended", "Failed: Timed out: Confirm B. Check the game before you resume.", null),
            ("Stop", "Halted", "Failed: Timed out: Confirm B. Check the game before you resume.", null));

        Assert.Empty(Assert.Single(RunSummary.From(log.Snapshot()).Sections).Notes);
    }

    [Fact]
    public void ARunHasAProblemWhenItHaltedEndedEarlyOrLeftAnItem()
    {
        var clean = Log(
            ("Run", "Started", "", "Bags to armoire"),
            ("Store", "Done", "In the armoire.", "A"),
            ("Store", "Batch done", "1 stored in the armoire, 0 skipped, 0 not started.", null),
            ("Run", "Ended", "Complete", null));
        var leftAnItem = Log(
            ("Run", "Started", "", "Bags to armoire"),
            ("Store", "Skipped", "The armoire already holds this item.", "A"),
            ("Store", "Batch done", "0 stored in the armoire, 1 skipped, 0 not started.", null));
        var endedEarly = Log(
            ("Run", "Started", "", "Duplicates out of dresser"),
            ("Restore", "Ended early", "No room left in your bags. 0 moved to the inventory, 0 skipped, 1 not started.", null));
        var halted = Log(
            ("Run", "Started", "", "Duplicates out of dresser"),
            ("Stop", "Halted", "/arr stop", null));
        var endedByThePlayer = Log(
            ("Tidy", "Started", "6 stages.", null),
            ("Tidy", "Stage skipped", "Nothing to do.", "Dresser to armoire"),
            ("Tidy", "Plan ended", "You ended it.", null));

        Assert.False(RunSummary.From(clean.Snapshot()).HasProblem);
        Assert.True(RunSummary.From(leftAnItem.Snapshot()).HasProblem);
        Assert.True(RunSummary.From(endedEarly.Snapshot()).HasProblem);
        Assert.True(RunSummary.From(halted.Snapshot()).HasProblem);
        Assert.False(RunSummary.From(endedByThePlayer.Snapshot()).HasProblem);
    }

    [Fact]
    public void TheSummaryStartsAtTheLineThatOpenedTheRun()
    {
        var log = new ActionLog();
        log.Record("Run", "Started", "", "An older run");
        log.Record("Store", "Done", "In the armoire.", "Old item");
        var start = log.Record("Run", "Started", "", "Bags to armoire");
        log.Record("Store", "Done", "In the armoire.", "New item");

        var summary = RunSummary.From(RunSummary.Since(log.Snapshot(), start));

        Assert.Equal("Bags to armoire", summary.Title);
        Assert.Equal([new SummaryTotal("stored in the armoire", 1)], summary.Totals);
    }

    [Fact]
    public void WhenTheLogHasDroppedTheOpeningLineTheSummaryUsesWhatIsLeft()
    {
        var log = new ActionLog(capacity: 2);
        var start = log.Record("Run", "Started", "", "A long run");
        log.Record("Store", "Done", "In the armoire.", "A");
        log.Record("Store", "Done", "In the armoire.", "B");

        var entries = RunSummary.Since(log.Snapshot(), start);

        Assert.Equal(2, entries.Count);
        Assert.Equal("Run", RunSummary.From(entries).Title);
    }
}
