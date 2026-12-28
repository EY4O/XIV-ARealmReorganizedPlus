using ARealmReorganized.Automation.Batches;

namespace ARealmReorganized.Tests;

// Which of several copies of one item is meant, and what follows when that is not sure.
public class CarriedCopyTests
{
    private static CarriedItem Copy(
        int slot, StoreLocation location = StoreLocation.Inventory, bool dyed = false, int materia = 0,
        bool glamour = false, bool gearSet = false, CopyDetails details = default) =>
        new(101, location == StoreLocation.Inventory ? 0 : 3200, slot, location, dyed, materia, glamour, gearSet,
            CabinetId: 5101, StoreKey: 9101, Details: details);

    private static StoreCandidate Offer(params CarriedItem[] copies) => Assert.Single(ArmoireStorePlan.Candidates(copies));

    [Fact]
    public void APlainCopyBesideAValuableOneInTheSamePlaceIsNotTicked()
    {
        var offer = Offer(Copy(1), Copy(2, materia: 2));

        Assert.Equal(1, offer.Item.Slot);
        Assert.True(offer.IsAmbiguous);
        Assert.False(offer.SelectedByDefault);
        Assert.Contains(ArmoireStorePlan.AmbiguousNote, offer.Note);
    }

    // The armoire window is told the place, so a copy elsewhere cannot be taken instead.
    [Fact]
    public void AValuableCopyInAnotherPlaceDoesNotMatter()
    {
        var offer = Offer(Copy(1), Copy(2, StoreLocation.ArmouryWeapons, materia: 2));

        Assert.False(offer.IsAmbiguous);
        Assert.True(offer.SelectedByDefault);
    }

    [Fact]
    public void APlainCopyWithoutAValuableTwinIsPreferred()
    {
        var offer = Offer(Copy(1), Copy(2, materia: 2), Copy(3, StoreLocation.ArmouryWeapons));

        Assert.Equal(3, offer.Item.Slot);
        Assert.True(offer.SelectedByDefault);
    }

    [Fact]
    public void TwoPlainCopiesAreTheSameToThePlayer()
    {
        var offer = Offer(Copy(1), Copy(2));

        Assert.False(offer.IsAmbiguous);
        Assert.True(offer.SelectedByDefault);
    }

    [Fact]
    public void TwoCopiesWithDifferentDyesAreNotTheSame()
    {
        var red = new CopyDetails(5, 0, 0, "", false);
        var blue = new CopyDetails(9, 0, 0, "", false);

        Assert.True(Offer(Copy(1, dyed: true, details: red), Copy(2, dyed: true, details: blue)).IsAmbiguous);
        Assert.False(Offer(Copy(1, dyed: true, details: red), Copy(2, dyed: true, details: red)).IsAmbiguous);
    }

    // ---------------------------------------------------------------- stage 2 of a dresser move

    [Fact]
    public void OnlyACertainCopyThatLosesNothingUnseenLeavesTheBags()
    {
        Assert.Null(ArmoireStorePlan.StaysInBags(Offer(Copy(1))));
        Assert.Null(ArmoireStorePlan.StaysInBags(Offer(Copy(1, dyed: true))));
        Assert.Contains("gear set", ArmoireStorePlan.StaysInBags(Offer(Copy(1, gearSet: true))));
        Assert.Contains("materia", ArmoireStorePlan.StaysInBags(Offer(Copy(1, materia: 1))));
        Assert.Contains("glamour", ArmoireStorePlan.StaysInBags(Offer(Copy(1, glamour: true))));
        Assert.Equal(ArmoireStorePlan.AmbiguousNote, ArmoireStorePlan.StaysInBags(Offer(Copy(1), Copy(2, materia: 1))));
    }

    [Fact]
    public void WhatStaysInTheBagsIsNotCountedAsStored()
    {
        var plan = new TransferPlan(
            [new RestoreCandidate(101, 1, 0, 0, true, ""), new RestoreCandidate(202, 2, 0, 0, true, "")]);
        plan.DresserRunEnded(plan.Remaining.ToList(), []);
        plan.KeepInBags(1);

        Assert.Equal(1, plan.Stored(0));
        Assert.Equal(0, plan.Stored(1));
    }

    // ---------------------------------------------------------------- gear sets

    [Fact]
    public void WithoutTheGearSetsEveryItemCountsAsUsed()
    {
        Assert.True(KeepRules.UsedByGearSet(null, 101));
        Assert.True(KeepRules.UsedByGearSet(new HashSet<uint> { 101 }, 101));
        Assert.False(KeepRules.UsedByGearSet(new HashSet<uint> { 202 }, 101));
    }

    [Fact]
    public void OnePieceAGearSetUsesKeepsTheWholeOutfit()
    {
        var outfit = new OutfitCandidate(9000, "Set", 40,
            [new OutfitPiece(101, 0, false), new OutfitPiece(202, 1, false)], true, "");

        Assert.True(KeepRules.UsedByGearSet(new HashSet<uint> { 202 }, outfit));
        Assert.False(KeepRules.UsedByGearSet(new HashSet<uint> { 303 }, outfit));
    }

    // ---------------------------------------------------------------- one set of data per character

    [Fact]
    public void TheFirstCharacterTakesOverTheOldDataAndTheNextStartsEmpty()
    {
        var known = new Dictionary<ulong, CharacterCaches>();
        CharacterCaches? old = new CharacterCaches();
        old.Retainers[7] = new RetainerInventoryCache { Name = "Old" };

        CharacterCaches TakeOld()
        {
            var taken = old ?? new CharacterCaches();
            old = null;
            return taken;
        }

        var first = CharacterCaches.Of(known, 1, TakeOld);
        var second = CharacterCaches.Of(known, 2, TakeOld);

        Assert.True(first.Retainers.ContainsKey(7));
        Assert.Empty(second.Retainers);
        Assert.Same(first, CharacterCaches.Of(known, 1, TakeOld));
        Assert.Equal(2, known.Count);
    }
}
