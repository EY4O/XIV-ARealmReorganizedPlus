using System;
using System.Collections.Generic;
using System.Linq;

namespace ARealmReorganized.Automation.Engine;

// One thing the player should look at after a run: an item that did not move, and why.
// GameSaid is the game's own error line for it, when the game gave one just before.
public sealed record SummaryNote(string Outcome, string Item, string Detail, string GameSaid = "");

// One run, or one stage of a plan: its name, how it ended, and what did not go as asked.
public sealed record SummarySection(string Title, string Result, IReadOnlyList<SummaryNote> Notes);

// A count of things that did happen, such as "stored in the armoire".
public sealed record SummaryTotal(string Label, int Count);

// What a run or a plan did, read off the log lines it wrote. The batches already say in
// the log what they moved, what they left and why; this gathers that into one page, so
// nobody has to read the log to know how a run went.
public sealed record RunSummary(
    string Title,
    bool Halted,
    string Outcome,
    IReadOnlyList<SummaryTotal> Totals,
    IReadOnlyList<SummarySection> Sections)
{
    // The log's own words for the lines that carry a run's shape.
    private const string RunAction = "Run";
    private const string TidyAction = "Tidy";
    private const string StopAction = "Stop";
    private const string GameAction = "Game";

    // The lines a set writes for a piece that came out of the dresser to go into an
    // outfit, and for the outfit once the game holds it.
    private const string OutfitAction = "Outfit";
    private const string TakenOutOutcome = "Taken out";
    private const string OutfitDone = "Done";
    private const string SkippedOutcome = "Skipped";

    // The one total that counts a loss.
    public const string LostLabel = "materia lost";

    // What the runner's status starts with when a step failed or timed out.
    private const string FailedStatus = "Failed";

    // True when the player should look at this run: it halted, a batch ended early, or
    // an item did not go the way it was asked to.
    public bool HasProblem =>
        Halted || Sections.Any(s => s.Notes.Count > 0 || s.Result.Contains("Ended early", StringComparison.Ordinal));

    // Outcomes that mean an item did not go the way it was asked to.
    private static readonly HashSet<string> NoteOutcomes =
        ["Skipped", "Left out", "Kept", "Refused", "No room", "Lost", "Finished"];

    // What counts as done, by the action and outcome the batches log, in the order shown.
    private static readonly (string Action, string Outcome, string Label)[] Counted =
    [
        ("Restore", "Done", "taken out of the dresser"),
        ("Store", "Done", "stored in the armoire"),
        ("Outfit", "Done", "outfits made or added to"),
        ("Materia", "Retrieved", "materia retrieved"),
        ("Materia", "Lost", LostLabel),
        ("Discard", "Discarded", "copies discarded"),
    ];

    // entries: the log lines of one run or plan, oldest first.
    public static RunSummary From(IReadOnlyList<LogEntry> entries)
    {
        // A plan names itself on the line that opens it; a single run on its own.
        var planStart = entries.FirstOrDefault(e => e.Action == TidyAction && e.Outcome == "Started");
        var firstRun = entries.FirstOrDefault(e => e.Action == RunAction && e.Outcome == "Started");
        var title = planStart != null ? planStart.Item ?? "Tidy all" : firstRun?.Item ?? "Run";

        var sections = new List<SummarySection>();
        string? sectionTitle = null;
        var results = new List<string>();
        var notes = new List<SummaryNote>();

        // Pieces taken out of the dresser for a set whose outfit is not made yet. Sets are
        // worked through one at a time, so an outfit that is done accounts for all of them, and
        // the line of a skipped set says itself where its piece is.
        // What is left at the end of the run sits in the bags, however the run ended.
        var takenOut = new List<LogEntry>();

        // The game's error lines since the last log line that was not one. The game says
        // why it stopped a move before the batch writes that the item did not move, so
        // these belong to the very next line, when that line is about such an item or
        // about a failed step. Before any other line they have nothing to do with the
        // run's items, and stay in the log only.
        var gameSaid = new List<string>();

        string TakeGameSaid()
        {
            var said = string.Join(" ", gameSaid.Distinct());
            gameSaid.Clear();
            return said;
        }

        void Close()
        {
            gameSaid.Clear();
            if (sectionTitle == null)
            {
                takenOut.Clear();
                return;
            }
            foreach (var piece in takenOut)
                notes.Add(new SummaryNote("In your inventory", piece.Item ?? "",
                    "It came out of the dresser for an outfit that was not made. It is not lost."));
            takenOut.Clear();
            sections.Add(new SummarySection(sectionTitle, string.Join(" ", results), notes.ToList()));
            sectionTitle = null;
            results.Clear();
            notes.Clear();
        }

        foreach (var entry in entries)
        {
            if (entry.Action == RunAction && entry.Outcome == "Started")
            {
                Close();
                sectionTitle = entry.Item ?? "Run";
                continue;
            }

            // A stage of the plan that never ran is a section of its own.
            if (entry.Action == TidyAction && entry.Outcome == "Stage skipped")
            {
                Close();
                sections.Add(new SummarySection(entry.Item ?? "Stage", $"Skipped: {entry.Detail}", []));
                continue;
            }

            if (sectionTitle == null) continue;

            if (entry.Action == GameAction)
            {
                gameSaid.Add(entry.Detail);
                continue;
            }

            if (entry.Outcome is "Batch done" or "Ended early")
                results.Add(entry.Outcome == "Ended early" ? $"Ended early: {entry.Detail}" : entry.Detail);
            else if (entry.Action == RunAction && entry.Outcome == "Plan paused")
                results.Add($"Paused: {entry.Detail}");
            else if (entry.Action == RunAction && entry.Outcome == "Ended" && gameSaid.Count > 0 &&
                     entry.Detail.StartsWith(FailedStatus, StringComparison.Ordinal))
                notes.Add(new SummaryNote("Failed", "", entry.Detail, TakeGameSaid()));
            else if (NoteOutcomes.Contains(entry.Outcome) && entry.Action is not (RunAction or TidyAction or StopAction))
                notes.Add(new SummaryNote(entry.Outcome, entry.Item ?? "", entry.Detail, TakeGameSaid()));

            if (entry.Action == OutfitAction && entry.Outcome == TakenOutOutcome) takenOut.Add(entry);
            else if (entry.Action == OutfitAction && entry.Outcome is OutfitDone or SkippedOutcome) takenOut.Clear();

            // Whatever this line was, the game's lines before it are behind now.
            gameSaid.Clear();
        }
        Close();

        var totals = Counted
            .Select(c => new SummaryTotal(c.Label, entries.Count(e => e.Action == c.Action && e.Outcome == c.Outcome)))
            .Where(t => t.Count > 0)
            .ToList();

        var halt = entries.LastOrDefault(e => e.Action == StopAction && e.Outcome == "Halted");
        var planEnd = entries.LastOrDefault(e => e.Action == TidyAction && e.Outcome == "Plan ended");
        var outcome = halt != null ? $"Halted: {halt.Detail}"
            : planEnd != null ? $"Ended: {planEnd.Detail}"
            : "Complete";

        return new RunSummary(title, halt != null, outcome, totals, sections);
    }

    // The entries from this one on, oldest first. The marker is the very line that opened
    // the run; when the log has dropped it, the run was longer than the log, and what is
    // left of the log is all there is.
    public static IReadOnlyList<LogEntry> Since(IReadOnlyList<LogEntry> log, LogEntry marker)
    {
        for (var i = log.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(log[i], marker)) return log.Skip(i).ToList();
        }
        return log;
    }
}
