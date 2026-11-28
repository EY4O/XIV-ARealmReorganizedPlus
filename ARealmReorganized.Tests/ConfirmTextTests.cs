using ARealmReorganized.Automation.Batches;

namespace ARealmReorganized.Tests;

public class ConfirmTextTests
{
    [Fact]
    public void ATextWithAllFixedWordsInTheirOrderAsksTheQuestion()
    {
        Assert.True(ConfirmText.Says("Discard the pair of boots?", ["Discard", "?"]));
        Assert.True(ConfirmText.Says("Stiefel wegwerfen?", ["wegwerfen?"]));
        Assert.True(ConfirmText.Says("Jeter les bottes ?", ["Jeter", "?"]));
    }

    [Fact]
    public void CaseDoesNotCount()
    {
        Assert.True(ConfirmText.Says("DISCARD the boots?", ["discard", "?"]));
    }

    [Fact]
    public void ATextThatLacksAFixedWordDoesNotAskTheQuestion()
    {
        Assert.False(ConfirmText.Says("Sell the pair of boots for 12 gil?", ["Discard", "?"]));
        Assert.False(ConfirmText.Says("Discard the pair of boots", ["Discard", "?"]));
    }

    [Fact]
    public void TheFixedWordsMustComeInTheirOrder()
    {
        Assert.False(ConfirmText.Says("? Discard the boots", ["Discard", "?"]));
    }

    [Fact]
    public void NoFixedWordsMeansNoQuestion()
    {
        Assert.False(ConfirmText.Says("Discard the boots?", []));
        Assert.False(ConfirmText.Says("Discard the boots?", [""]));
        Assert.False(ConfirmText.SaysAny("Discard the boots?", []));
    }

    [Fact]
    public void OneOfSeveralWaysIsEnough()
    {
        IReadOnlyList<string>[] ways = [["Abandon", "?"], ["Discard", "?"]];

        Assert.True(ConfirmText.SaysAny("Discard the boots?", ways));
        Assert.False(ConfirmText.SaysAny("Sell the boots?", ways));
    }
}

public class UniqueCopyTests
{
    private static readonly IReadOnlySet<uint> NoPlates = new HashSet<uint>();

    private static ARealmReorganized.Models.DresserItem Loose(uint itemId, ushort slot) => new(itemId, slot, 0, 0);

    private static string? CarriedIn(uint itemId) => itemId == 100 ? "your bags" : null;

    [Fact]
    public void ADresserCopyOfAUniqueItemThatIsCarriedHasNoTickForTheArmoireAndSaysWhy()
    {
        var plan = DresserToArmoirePlan.Candidates([Loose(100, 1), Loose(200, 2)], _ => true, NoPlates, CarriedIn);

        Assert.Equal([false, true], plan.Select(c => c.SelectedByDefault));
        Assert.Contains("you carry a copy in your bags", plan[0].Note);
        Assert.Equal("", plan[1].Note);
    }

    [Fact]
    public void ADuplicateOfAUniqueItemThatIsCarriedHasNoTickAndSaysWhy()
    {
        var item = new ARealmReorganized.Logic.DuplicateDetection.DuplicatedItem
        {
            ItemId = 100,
            InArmoire = true,
            DresserCopies = [Loose(100, 7)],
            BagCopies = new Dictionary<ARealmReorganized.Models.InventorySource, int>(),
            RetainerCopies = [],
            TotalCopies = 2,
        };
        var result = new ARealmReorganized.Logic.DuplicateDetection.Result { ArmoireRedundant = [item], MultipleCopies = [] };

        var withCopy = Assert.Single(DuplicateRestorePlan.Candidates(result, CarriedIn));
        var without = Assert.Single(DuplicateRestorePlan.Candidates(result));

        Assert.False(withCopy.SelectedByDefault);
        Assert.Equal(UniqueCopy.Note("your bags"), withCopy.Note);
        Assert.True(without.SelectedByDefault);
    }
}
