using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Tests;

// Whatever a saved config file holds, a limit read through Limits is inside its range.
public class LimitsTests
{
    [Theory]
    [InlineData(5, 5)]
    [InlineData(0, 0)]
    [InlineData(-3, 0)]
    [InlineData(100, 100)]
    [InlineData(5000, 100)]
    public void FreeBagSlotsStayInRange(int saved, int effective) =>
        Assert.Equal(effective, Limits.FreeBagSlots(saved));

    [Theory]
    [InlineData(2, 2)]
    [InlineData(-1, 0)]
    [InlineData(99, 20)]
    public void FreeArmourySlotsStayInRange(int saved, int effective) =>
        Assert.Equal(effective, Limits.FreeArmourySlots(saved));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(250, 250)]
    [InlineData(-10, 0)]
    [InlineData(1_000_000, 9999)]
    public void ThePrismReserveStaysInRange(int saved, int effective) =>
        Assert.Equal(effective, Limits.PrismReserve(saved));

    [Theory]
    [InlineData(1000, 2000, 1000, 2000)]
    [InlineData(2500, 4000, 2500, 4000)]
    [InlineData(0, 0, 1000, 1000)]
    [InlineData(200, 600, 1000, 1000)]
    [InlineData(3000, 1500, 3000, 3000)]
    [InlineData(9000, 9000, 5000, 5000)]
    public void ThePaceIsNeverFasterThanOneSecondAndNeverUpsideDown(int savedMin, int savedMax, int min, int max) =>
        Assert.Equal((min, max), Limits.Pace(savedMin, savedMax));

    [Fact]
    public void TheDefaultsAreOneToTwoSecondsAndFiveBagSlots()
    {
        Assert.Equal((1000, 2000), Limits.Pace(Limits.DefaultPaceMinMilliseconds, Limits.DefaultPaceMaxMilliseconds));
        Assert.Equal(5, Limits.DefaultFreeBagSlots);
        Assert.Equal(2, Limits.DefaultFreeArmourySlots);
    }

    [Fact]
    public void EveryWaitIsDrawnFromTheRangeAsItIsAtThatMoment()
    {
        var range = (Min: 1000, Max: 2000);
        var draw = Limits.PaceSource(() => range, new Random(7));

        for (var i = 0; i < 2000; i++) Assert.InRange(draw(), 1000, 2000);

        // A change in the settings takes effect on the very next wait.
        range = (3000, 3500);
        for (var i = 0; i < 2000; i++) Assert.InRange(draw(), 3000, 3500);
    }

    [Fact]
    public void ARangeOfOneValueAlwaysGivesThatValue()
    {
        var draw = Limits.PaceSource(() => (1500, 1500), new Random(1));

        for (var i = 0; i < 100; i++) Assert.Equal(1500, draw());
    }

    [Fact]
    public void AWaitFromTheSettingsIsWhatThePacerEnforces()
    {
        var halt = new HaltSwitch();
        var time = TimeSpan.Zero;
        var pacer = new ActionPacer(halt, Limits.PaceSource(() => Limits.Pace(3000, 3000)), () => time);

        Assert.True(pacer.TryAcquire("first"));
        time = TimeSpan.FromMilliseconds(2999);
        Assert.False(pacer.TryAcquire("too soon"));
        time = TimeSpan.FromMilliseconds(3000);
        Assert.True(pacer.TryAcquire("second"));
    }
}
