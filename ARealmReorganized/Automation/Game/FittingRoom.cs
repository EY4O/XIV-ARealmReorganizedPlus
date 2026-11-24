using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace ARealmReorganized.Automation.Game;

// The game's Try On window. Showing an item there changes nothing: it is the same preview
// the game's own item menus open. Items are shown undyed.
//
// A whole set is fed in one piece at a time over a few frames, since the window takes
// each piece as its own request.
internal sealed unsafe class FittingRoom
{
    private const int FramesBetweenPieces = 6;

    private readonly Queue<uint> waiting = new();
    private int framesUntilNext;

    public void TryOn(uint itemId)
    {
        waiting.Clear();
        if (itemId != 0) Show(itemId);
    }

    public void TryOn(IEnumerable<uint> itemIds)
    {
        waiting.Clear();
        foreach (var itemId in itemIds)
        {
            if (itemId != 0) waiting.Enqueue(itemId);
        }
        framesUntilNext = 0;
    }

    // Called every frame on the game thread.
    public void Tick()
    {
        if (waiting.Count == 0) return;
        if (framesUntilNext-- > 0) return;
        Show(waiting.Dequeue());
        framesUntilNext = FramesBetweenPieces;
    }

    private static void Show(uint itemId) => AgentTryon.TryOn(0, itemId, 0, 0, 0, false);
}
