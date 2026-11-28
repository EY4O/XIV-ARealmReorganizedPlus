using ARealmReorganized.Logic;

namespace ARealmReorganized.Tests;

public class WhatsNewTests
{
    private static readonly IReadOnlyList<VersionNotes> Notes =
    [
        new(new Version(1, 2, 0), ["Third."]),
        new(new Version(1, 1, 0), ["Second."]),
        new(new Version(1, 0, 0), ["First."]),
    ];

    [Fact]
    public void AVersionReadsAsThreeNumbers()
    {
        Assert.Equal("1.1.0", WhatsNew.Text(new Version(1, 1, 0, 0)));
        Assert.Equal("1.1.0", WhatsNew.Text(new Version(1, 1)));
    }

    [Fact]
    public void AnUpdateToAVersionWithNotesIsDueOneTime()
    {
        var installed = new Version(1, 1, 0, 0);

        Assert.True(WhatsNew.IsDue(firstInstall: false, lastSeen: "1.0.0", installed, Notes));
        Assert.False(WhatsNew.IsDue(firstInstall: false, lastSeen: "1.1.0", installed, Notes));
    }

    [Fact]
    public void SettingsFromBeforeTheNotesExistedCountAsAnUpdate()
    {
        Assert.True(WhatsNew.IsDue(firstInstall: false, lastSeen: "", new Version(1, 1, 0, 0), Notes));
        Assert.True(WhatsNew.IsDue(firstInstall: false, lastSeen: null, new Version(1, 1, 0, 0), Notes));
    }

    [Fact]
    public void AFirstInstallHasNothingNew()
    {
        Assert.False(WhatsNew.IsDue(firstInstall: true, lastSeen: "", new Version(1, 1, 0, 0), Notes));
    }

    [Fact]
    public void AVersionWithoutNotesIsNotDue()
    {
        Assert.False(WhatsNew.IsDue(firstInstall: false, lastSeen: "1.2.0", new Version(1, 3, 0, 0), Notes));
    }

    [Fact]
    public void TheWindowListsTheVersionsUpToTheInstalledOneNewestFirst()
    {
        var shown = WhatsNew.UpTo(new Version(1, 1, 0, 0), Notes);

        Assert.Equal(["1.1.0", "1.0.0"], shown.Select(n => WhatsNew.Text(n.Version)));
    }

    [Fact]
    public void EveryVersionOfThePluginHasNotesWithText()
    {
        Assert.NotEmpty(WhatsNew.All);
        Assert.All(WhatsNew.All, notes =>
        {
            Assert.NotEmpty(notes.Changes);
            Assert.All(notes.Changes, change => Assert.False(string.IsNullOrWhiteSpace(change)));
        });
        Assert.Equal(WhatsNew.All.OrderByDescending(n => n.Version).Select(n => n.Version), WhatsNew.All.Select(n => n.Version));
    }
}
