using ARealmReorganized.Logic;

namespace ARealmReorganized.Tests;

public class OwnMarkTests
{
    [Fact]
    public void AnItemThatIsNotPartOfAGlamourCollectionGetsNoLine()
    {
        var mark = OwnMarks.Of(tracked: false, armoireKnown: true, armoireCanHold: false, armoireHolds: false, whereOwned: "your bags");

        Assert.Equal(OwnKind.None, mark.Kind);
        Assert.Equal("", mark.Text);
    }

    [Fact]
    public void AnItemTheArmoireHoldsIsInTheArmoireWhereverElseItIs()
    {
        var mark = OwnMarks.Of(tracked: true, armoireKnown: true, armoireCanHold: true, armoireHolds: true, whereOwned: "your bags");

        Assert.Equal(OwnKind.InArmoire, mark.Kind);
        Assert.EndsWith("in the armoire.", mark.Text);
    }

    [Fact]
    public void AnOutfitPieceInTheDresserIsOwnedAndTheLineSaysWhere()
    {
        var mark = OwnMarks.Of(tracked: true, armoireKnown: true, armoireCanHold: false, armoireHolds: false, whereOwned: "the dresser");

        Assert.Equal(OwnKind.OwnedElsewhere, mark.Kind);
        Assert.EndsWith("owned, in the dresser.", mark.Text);
    }

    [Fact]
    public void AnOwnedItemTheArmoireCanHoldSaysThatItIsNotThereYet()
    {
        var mark = OwnMarks.Of(tracked: true, armoireKnown: true, armoireCanHold: true, armoireHolds: false, whereOwned: "your bags");

        Assert.Equal(OwnKind.OwnedElsewhere, mark.Kind);
        Assert.EndsWith("owned, in your bags. Not in the armoire yet.", mark.Text);
    }

    [Fact]
    public void AnItemThatIsNowhereIsNotOwned()
    {
        var piece = OwnMarks.Of(tracked: true, armoireKnown: true, armoireCanHold: false, armoireHolds: false, whereOwned: null);
        var armoireItem = OwnMarks.Of(tracked: true, armoireKnown: true, armoireCanHold: true, armoireHolds: false, whereOwned: null);

        Assert.Equal(OwnKind.NotOwned, piece.Kind);
        Assert.EndsWith("not owned.", piece.Text);
        Assert.Equal(OwnKind.NotOwned, armoireItem.Kind);
        Assert.EndsWith("not owned. The armoire can hold it.", armoireItem.Text);
    }

    [Fact]
    public void WhileTheArmoireIsNotReadAnItemItMayHoldIsNotCalledNotOwned()
    {
        var nowhere = OwnMarks.Of(tracked: true, armoireKnown: false, armoireCanHold: true, armoireHolds: false, whereOwned: null);
        var inBags = OwnMarks.Of(tracked: true, armoireKnown: false, armoireCanHold: true, armoireHolds: false, whereOwned: "your bags");

        Assert.Equal(OwnKind.None, nowhere.Kind);
        Assert.Equal(OwnKind.OwnedElsewhere, inBags.Kind);
        Assert.EndsWith("owned, in your bags.", inBags.Text);
    }

    [Fact]
    public void EveryLineStartsWithThePluginsName()
    {
        var mark = OwnMarks.Of(tracked: true, armoireKnown: true, armoireCanHold: false, armoireHolds: false, whereOwned: null);

        Assert.StartsWith(OwnMarks.Prefix, mark.Text);
    }

    [Fact]
    public void TheItemOfATooltipIsReadFromTheGamesNumber()
    {
        Assert.Equal(41535u, OwnMarks.ItemIdOf(41535));
        Assert.Equal(41535u, OwnMarks.ItemIdOf(1_041_535));
        Assert.Equal(41535u, OwnMarks.ItemIdOf(541_535));
        Assert.Equal(0u, OwnMarks.ItemIdOf(2_000_715));
        Assert.Equal(0u, OwnMarks.ItemIdOf(0));
    }
}
