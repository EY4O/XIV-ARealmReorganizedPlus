using ARealmReorganized.Logic;

namespace ARealmReorganized.Tests;

public class CollectStateTests
{
    private const CollectState None = CollectState.None;
    private const CollectState Collected = CollectState.Collected;
    private const CollectState NotCollected = CollectState.NotCollected;

    [Fact]
    public void AnItemTheArmoireHoldsIsCollectedAndOneItCanHoldButDoesNotIsNotCollected()
    {
        Assert.Equal(Collected, CollectStates.Of(armoireKnown: true, armoireCanHold: true, armoireHolds: true));
        Assert.Equal(NotCollected, CollectStates.Of(armoireKnown: true, armoireCanHold: true, armoireHolds: false));
    }

    [Fact]
    public void AnItemTheArmoireCannotHoldHasNoState()
    {
        Assert.Equal(None, CollectStates.Of(armoireKnown: true, armoireCanHold: false, armoireHolds: false));
    }

    [Fact]
    public void WhileTheArmoireIsNotKnownNoItemHasAState()
    {
        Assert.Equal(None, CollectStates.Of(armoireKnown: false, armoireCanHold: true, armoireHolds: false));
        Assert.Equal(None, CollectStates.Of(armoireKnown: false, armoireCanHold: true, armoireHolds: true));
    }

    [Fact]
    public void AnOutfitIsCollectedWhenTheArmoireHoldsEveryPiece()
    {
        Assert.Equal(Collected, CollectStates.OfGroup([Collected, Collected, Collected]));
        Assert.Equal(NotCollected, CollectStates.OfGroup([Collected, NotCollected, Collected]));
    }

    [Fact]
    public void AnOutfitWithAPieceTheArmoireCannotHoldHasNoState()
    {
        Assert.Equal(None, CollectStates.OfGroup([Collected, None]));
        Assert.Equal(None, CollectStates.OfGroup([NotCollected, None]));
        Assert.Equal(None, CollectStates.OfGroup([]));
    }

    [Fact]
    public void ItemsThatShareAnIconGetABadgeOnlyWhenTheyAgree()
    {
        Assert.Equal(Collected, CollectStates.Shared([Collected]));
        Assert.Equal(NotCollected, CollectStates.Shared([NotCollected, NotCollected]));
        Assert.Equal(None, CollectStates.Shared([Collected, NotCollected]));
        Assert.Equal(None, CollectStates.Shared([]));
    }

    [Fact]
    public void OnlyAStateWithABadgeHasATip()
    {
        Assert.Equal("", CollectStates.Tip(None));
        Assert.Equal("", CollectStates.GroupTip(None));
        Assert.NotEqual("", CollectStates.Tip(Collected));
        Assert.NotEqual(CollectStates.Tip(Collected), CollectStates.Tip(NotCollected));
        Assert.NotEqual(CollectStates.GroupTip(Collected), CollectStates.GroupTip(NotCollected));
    }
}
