using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Tests;

public class LogFileTests
{
    private static string Auto(int day) => LogFile.Name(LogFile.AutoPrefix, new DateTime(2026, 11, day, 20, 15, 0));

    [Fact]
    public void AFileNameHasItsTimeMostSignificantPartFirst()
    {
        Assert.Equal("arr-auto-20261128-070509.txt", LogFile.Name(LogFile.AutoPrefix, new DateTime(2026, 11, 28, 7, 5, 9)));
        Assert.Equal("arr-log-20261128-070509.txt", LogFile.Name(LogFile.ManualPrefix, new DateTime(2026, 11, 28, 7, 5, 9)));
    }

    [Fact]
    public void OnlyTheOldestOfThePluginsOwnFilesAreOutdated()
    {
        var files = Enumerable.Range(1, 5).Select(Auto).ToList();

        Assert.Equal([Auto(2), Auto(1)], LogFile.Outdated(files, keep: 3));
        Assert.Empty(LogFile.Outdated(files, keep: 5));
        Assert.Empty(LogFile.Outdated(files));
    }

    [Fact]
    public void AFileThePlayerSavedOrAnyOtherFileIsNeverOutdated()
    {
        string[] files =
        [
            Auto(1), Auto(2),
            LogFile.Name(LogFile.ManualPrefix, new DateTime(2020, 1, 1)),
            "notes.txt", "arr-auto-20200101-000000.bak",
        ];

        Assert.Equal([Auto(2), Auto(1)], LogFile.Outdated(files, keep: 0));
    }

    [Fact]
    public void ALineHasTabsBetweenItsColumnsAndTheHeaderSaysHowTheRunWent()
    {
        var log = new ActionLog(clock: () => new DateTimeOffset(2026, 11, 28, 20, 15, 30, TimeSpan.Zero));
        log.Record("Run", "Started", "", "Bags to armoire");
        log.Record("Store", "Skipped", "The armoire already holds this item.", "Orison Skirt");
        var entries = log.Snapshot();

        var lines = LogFile.Lines(entries).ToList();
        var header = LogFile.Header("1.0.0", new DateTime(2026, 11, 28, 20, 16, 0), RunSummary.From(entries)).ToList();

        Assert.Equal(2, lines.Count);
        Assert.EndsWith("\tStore\tSkipped\tOrison Skirt\tThe armoire already holds this item.", lines[1]);
        Assert.Equal("# A Realm Reorganized+ 1.0.0, 2026-11-28 20:16:00", header[0]);
        Assert.Equal("# Bags to armoire: Complete", header[1]);
    }
}
