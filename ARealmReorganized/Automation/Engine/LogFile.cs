using System;
using System.Collections.Generic;
using System.Linq;

namespace ARealmReorganized.Automation.Engine;

// How the log is written to a text file, and which of the files the plugin wrote by
// itself are old enough to go. It only makes text and names; the plugin does the writing.
public static class LogFile
{
    // A file the player asked for, and a file the plugin wrote by itself after a run
    // with a problem. Only the second kind is ever deleted.
    public const string ManualPrefix = "arr-log-";
    public const string AutoPrefix = "arr-auto-";
    private const string Extension = ".txt";

    // How many of its own files the plugin keeps.
    public const int AutoKept = 20;

    // The time is in the name, most significant part first, so names sort by age.
    public static string Name(string prefix, DateTime time) => $"{prefix}{time:yyyyMMdd-HHmmss}{Extension}";

    // One line per entry, oldest first, with tabs between the columns.
    public static IEnumerable<string> Lines(IEnumerable<LogEntry> entries) =>
        entries.Select(e => $"{e.Time.ToLocalTime():HH:mm:ss}\t{e.Action}\t{e.Outcome}\t{e.Item}\t{e.Detail}");

    // What stands above the lines of a file the plugin wrote by itself.
    public static IEnumerable<string> Header(string version, DateTime time, RunSummary summary) =>
    [
        $"# A Realm Reorganized+ {version}, {time:yyyy-MM-dd HH:mm:ss}",
        $"# {summary.Title}: {summary.Outcome}",
        "# time\taction\tresult\titem\tdetail",
    ];

    // Of the files in the log folder, the plugin's own that are beyond the newest ones it
    // keeps. A file with any other name is never in this list.
    public static IReadOnlyList<string> Outdated(IEnumerable<string> fileNames, int keep = AutoKept) =>
        fileNames
            .Where(name => name.StartsWith(AutoPrefix, StringComparison.OrdinalIgnoreCase) &&
                           name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(name => name, StringComparer.OrdinalIgnoreCase)
            .Skip(Math.Max(0, keep))
            .ToList();
}
