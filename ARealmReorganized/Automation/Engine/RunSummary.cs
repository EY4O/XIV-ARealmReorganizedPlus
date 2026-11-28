using System;
using System.Collections.Generic;
using System.Linq;

namespace ARealmReorganized.Automation.Engine;

// One thing the player should look at after a run: an item that did not move, and why.
public sealed record SummaryNote(string Outcome, string Item, string Detail);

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
        ("Materia", "Lost", "materia lost"),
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

        void Close()
        {
            if (sectionTitle == null) return;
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

            if (entry.Outcome is "Batch done" or "Ended early")
                results.Add(entry.Outcome == "Ended early" ? $"Ended early: {entry.Detail}" : entry.Detail);
            else if (entry.Action == RunAction && entry.Outcome == "Plan paused")
                results.Add($"Paused: {entry.Detail}");
            else if (entry.Action == GameAction)
                notes.Add(new SummaryNote("Game message", "", entry.Detail));
            else if (NoteOutcomes.Contains(entry.Outcome) && entry.Action is not (RunAction or TidyAction or StopAction))
                notes.Add(new SummaryNote(entry.Outcome, entry.Item ?? "", entry.Detail));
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
