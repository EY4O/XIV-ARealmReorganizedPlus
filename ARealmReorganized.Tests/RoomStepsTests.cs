using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;

namespace ARealmReorganized.Tests;

public class RoomStepsTests
{
    // An inn room that behaves like the recorded one: a click on the dresser opens it, a
    // click on the armoire opens its menu, "Store an item." opens the store window, and a
    // window that is closed frees the character a little later.
    private sealed class FakeRoom : IRoomActions
    {
        public readonly Dictionary<RoomObject, float?> Distances = new()
        {
            [RoomObject.Dresser] = 1.88f,
            [RoomObject.Armoire] = 1.84f,
        };
        public readonly List<string> Sent = [];
        public bool OtherWindowOpen;
        public bool CloseWorks = true;
        public int FramesUntilFree = 3;
        private int closing;

        public bool IsDresserOpen { get; set; }
        public bool IsDresserReady => IsDresserOpen;
        public bool IsArmoireStoreOpen { get; set; }
        public bool IsArmoireMenuOpen { get; set; }
        public bool IsDresserLoaded { get; set; }
        public bool IsArmoireLoaded { get; set; }

        public bool IsOccupied =>
            OtherWindowOpen || IsDresserOpen || IsArmoireStoreOpen || IsArmoireMenuOpen || closing > 0;

        public float? DistanceTo(RoomObject target) => Distances[target];

        public void Interact(RoomObject target)
        {
            Sent.Add($"interact {target}");
            if (target == RoomObject.Dresser)
            {
                IsDresserOpen = true;
                IsDresserLoaded = true;
            }
            else IsArmoireMenuOpen = true;
        }

        public void ChooseStore()
        {
            Sent.Add("choose store");
            IsArmoireMenuOpen = false;
            IsArmoireStoreOpen = true;
            IsArmoireLoaded = true;
        }

        public bool CloseDresser()
        {
            if (!CloseWorks || !IsDresserOpen) return false;
            Sent.Add("close Dresser");
            IsDresserOpen = false;
            closing = FramesUntilFree;
            return true;
        }

        public bool CloseArmoireStore()
        {
            if (!CloseWorks || !IsArmoireStoreOpen) return false;
            Sent.Add("close Armoire");
            IsArmoireStoreOpen = false;
            closing = FramesUntilFree;
            return true;
        }

        // The game letting go of the character, one frame at a time.
        public void Frame()
        {
            if (closing > 0) closing--;
        }
    }

    private sealed class Rig
    {
        public readonly FakeRoom Room = new();
        public readonly HaltSwitch Halt = new();
        public readonly ActionLog Log = new();
        public readonly TaskRunner Runner;
        public readonly RoomSteps Steps;
        public TimeSpan Time = TimeSpan.Zero;
        public DateTimeOffset Wall = DateTimeOffset.UnixEpoch;

        public Rig()
        {
            Runner = new TaskRunner(Halt, () => Wall);
            Steps = new RoomSteps(Room, new ActionPacer(Halt, () => 1000, () => Time), Log);
        }

        public void Run(params IReadOnlyList<RunStep>[] parts)
        {
            Runner.Start(parts.SelectMany(p => p));
            for (var frame = 0; frame < 6000 && Runner.Running; frame++)
            {
                Runner.Tick();
                Room.Frame();
                Time += TimeSpan.FromMilliseconds(250);
                Wall += TimeSpan.FromMilliseconds(20);
            }
            Assert.False(Runner.Running);
        }
    }

    [Fact]
    public void OpensTheDresserWithOneClick()
    {
        var rig = new Rig();

        rig.Run(rig.Steps.OpenDresser());

        Assert.Equal(["interact Dresser"], rig.Room.Sent);
        Assert.True(rig.Room.IsDresserOpen);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void OpensTheArmoireAndChoosesStoreAnItem()
    {
        var rig = new Rig();

        rig.Run(rig.Steps.OpenArmoireStore());

        Assert.Equal(["interact Armoire", "choose store"], rig.Room.Sent);
        Assert.True(rig.Room.IsArmoireStoreOpen);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void AWindowThatIsAlreadyOpenIsNotClickedAgain()
    {
        var rig = new Rig();
        rig.Room.IsDresserOpen = true;

        rig.Run(rig.Steps.OpenDresser());

        Assert.Empty(rig.Room.Sent);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void AnArmoireMenuThatIsAlreadyOpenIsUsedAsItIs()
    {
        var rig = new Rig();
        rig.Room.IsArmoireMenuOpen = true;

        rig.Run(rig.Steps.OpenArmoireStore());

        Assert.Equal(["choose store"], rig.Room.Sent);
        Assert.True(rig.Room.IsArmoireStoreOpen);
    }

    [Fact]
    public void TheOtherWindowIsClosedFirstAndTheCharacterIsFreeBeforeTheClick()
    {
        var rig = new Rig();
        rig.Room.IsDresserOpen = true;

        rig.Run(rig.Steps.OpenArmoireStore());

        Assert.Equal(["close Dresser", "interact Armoire", "choose store"], rig.Room.Sent);
        Assert.False(rig.Room.IsDresserOpen);
        Assert.True(rig.Room.IsArmoireStoreOpen);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void TheArmoireIsClosedBeforeTheDresserOpens()
    {
        var rig = new Rig();
        rig.Room.IsArmoireStoreOpen = true;

        rig.Run(rig.Steps.OpenDresser());

        Assert.Equal(["close Armoire", "interact Dresser"], rig.Room.Sent);
        Assert.True(rig.Room.IsDresserOpen);
    }

    [Fact]
    public void CloseClosesWhatTheStepsOpened()
    {
        var rig = new Rig();

        rig.Run(rig.Steps.OpenDresser(), rig.Steps.Close());

        Assert.Equal(["interact Dresser", "close Dresser"], rig.Room.Sent);
        Assert.False(rig.Room.IsDresserOpen);
        Assert.False(rig.Room.IsOccupied);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void CloseLeavesAWindowThePlayerOpened()
    {
        var rig = new Rig();
        rig.Room.IsDresserOpen = true;

        rig.Run(rig.Steps.OpenDresser(), rig.Steps.Close());

        Assert.Empty(rig.Room.Sent);
        Assert.True(rig.Room.IsDresserOpen);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void LoadingDataOpensEachObjectOnceAndLeavesBothClosed()
    {
        var rig = new Rig();

        rig.Run(rig.Steps.LoadData(dresser: true, armoire: true));

        Assert.Equal(
            ["interact Dresser", "close Dresser", "interact Armoire", "choose store", "close Armoire"], rig.Room.Sent);
        Assert.True(rig.Room.IsDresserLoaded);
        Assert.True(rig.Room.IsArmoireLoaded);
        Assert.False(rig.Room.IsOccupied);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void LoadingDataOpensOnlyWhatWasAskedFor()
    {
        var rig = new Rig();

        rig.Run(rig.Steps.LoadData(dresser: false, armoire: true));

        Assert.Equal(["interact Armoire", "choose store", "close Armoire"], rig.Room.Sent);
        Assert.False(rig.Room.IsDresserLoaded);
        Assert.False(rig.Room.IsOccupied);
    }

    [Fact]
    public void CloseAllClosesAWindowThePlayerOpened()
    {
        var rig = new Rig();
        rig.Room.IsArmoireStoreOpen = true;

        rig.Run(rig.Steps.CloseAll());

        Assert.Equal(["close Armoire"], rig.Room.Sent);
        Assert.False(rig.Room.IsOccupied);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void CloseAllDoesNothingWhenBothAreClosed()
    {
        var rig = new Rig();

        rig.Run(rig.Steps.CloseAll());

        Assert.Empty(rig.Room.Sent);
        Assert.False(rig.Halt.IsHalted);
    }

    [Fact]
    public void TheRunHaltsWhenTheObjectIsOutOfReach()
    {
        var rig = new Rig();
        rig.Room.Distances[RoomObject.Dresser] = 6.2f;

        rig.Run(rig.Steps.OpenDresser());

        Assert.Empty(rig.Room.Sent);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("Stand nearer to the Glamour Dresser", rig.Halt.Reason);
        Assert.Contains("6.2", rig.Halt.Reason);
    }

    [Fact]
    public void TheRunHaltsWhenTheRoomHasNoSuchObject()
    {
        var rig = new Rig();
        rig.Room.Distances[RoomObject.Armoire] = null;

        rig.Run(rig.Steps.OpenArmoireStore());

        Assert.Empty(rig.Room.Sent);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("no armoire near your character", rig.Halt.Reason);
    }

    [Fact]
    public void TheRunHaltsWhenTheCharacterIsBusyWithAnotherWindow()
    {
        var rig = new Rig();
        rig.Room.OtherWindowOpen = true;

        rig.Run(rig.Steps.OpenDresser());

        Assert.Empty(rig.Room.Sent);
        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("busy with another window", rig.Halt.Reason);
    }

    [Fact]
    public void TheRunHaltsWhenAWindowCannotBeClosed()
    {
        var rig = new Rig();
        rig.Room.IsDresserOpen = true;
        rig.Room.CloseWorks = false;

        rig.Run(rig.Steps.OpenArmoireStore());

        Assert.True(rig.Halt.IsHalted);
        Assert.Contains("could not be closed", rig.Halt.Reason);
        Assert.Empty(rig.Room.Sent);
    }

    [Fact]
    public void OpeningAndClosingAddNothingToTheItemCount()
    {
        var rig = new Rig();

        var steps = rig.Steps.OpenDresser().Concat(rig.Steps.OpenArmoireStore()).Concat(rig.Steps.Close());

        Assert.DoesNotContain(steps, s => s.EndsItem);
    }

    [Theory]
    [InlineData(1.9f, true)]
    [InlineData(3.0f, true)]
    [InlineData(3.1f, false)]
    public void TheObjectMustBeWithinReach(float distance, bool reachable)
    {
        var room = new FakeRoom();
        room.Distances[RoomObject.Dresser] = distance;

        Assert.Equal(reachable, RoomSteps.ReachBlocker(room, RoomObject.Dresser) == null);
    }
}
