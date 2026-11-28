using ARealmReorganized.Logic;

namespace ARealmReorganized.Tests;

public class PickListTests
{
    private sealed record Candidate(int Key, bool TickedByScan);

    private static PickList<Candidate, int> List(params Candidate[] candidates)
    {
        var list = new PickList<Candidate, int>(c => c.Key, c => c.TickedByScan);
        list.Load(candidates);
        return list;
    }

    [Fact]
    public void AFreshListStartsWithTheScansOwnTicks()
    {
        var list = List(new(1, true), new(2, false), new(3, true));

        Assert.Equal(2, list.Count);
        Assert.True(list.IsPicked(1));
        Assert.False(list.IsPicked(2));
        Assert.Equal([1, 3], list.Picked.Select(c => c.Key));
    }

    [Fact]
    public void OneTickCanBeSetAndRemoved()
    {
        var list = List(new(1, true), new(2, false));

        list.Set(2, true);
        list.Set(1, false);

        Assert.Equal([2], list.Picked.Select(c => c.Key));
    }

    [Fact]
    public void AllNoneAndDefaultsSetEveryTickAtOnce()
    {
        var list = List(new(1, true), new(2, false), new(3, false));

        list.All();
        Assert.Equal(3, list.Count);

        list.None();
        Assert.Equal(0, list.Count);
        Assert.Empty(list.Picked);

        list.Defaults();
        Assert.Equal([1], list.Picked.Select(c => c.Key));
    }

    [Fact]
    public void ANewListForgetsTheTicksOfTheOldOne()
    {
        var list = List(new(1, false), new(2, false));
        list.All();

        list.Load([new Candidate(2, false), new Candidate(5, true)]);

        Assert.Equal([5], list.Picked.Select(c => c.Key));
        Assert.False(list.IsPicked(1));
        Assert.False(list.IsPicked(2));
    }

    [Fact]
    public void ThePickedCandidatesKeepTheListsOrder()
    {
        var list = List(new(3, false), new(1, false), new(2, false));

        list.Set(2, true);
        list.Set(3, true);

        Assert.Equal([3, 2], list.Picked.Select(c => c.Key));
    }

    [Fact]
    public void AnEmptyListHasNothingPicked()
    {
        var list = new PickList<Candidate, int>(c => c.Key, c => c.TickedByScan);

        Assert.Empty(list.Candidates);
        Assert.Equal(0, list.Count);
        list.All();
        Assert.Empty(list.Picked);
    }
}
