using System;
using System.Numerics;
using ARealmReorganized.Logic;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Enums;
using KamiToolKit.Nodes;

namespace ARealmReorganized.Services;

// The badge on one slot of a game window: a green check mark when the armoire holds the
// item, an amber dot when the armoire can hold it and does not. Like the outline, these
// are nodes of ours inside the slot, so the game places and clips them with it.
//
// Both marks are characters of the game's own font, so no texture has to be there for
// them: the root sign, which players use as a check mark because the font has no other,
// and the black circle. They are put after all the slot's other nodes, so that the item's
// icon cannot cover them: a first version, which sat right after the hover glow and drew
// the check mark from a texture, showed nothing in the game.
internal sealed unsafe class SlotBadge : IDisposable
{
    private const string Check = "√";
    private const string Dot = "●";
    private static readonly Vector4 CheckColor = new(0.35f, 0.95f, 0.45f, 1f);
    private static readonly Vector4 DotColor = new(1.0f, 0.72f, 0.20f, 1f);
    private static readonly Vector4 Edge = new(0.02f, 0.02f, 0.04f, 1f);

    // An item icon is 40 wide inside the 72 wide glow. The badge sits on the icon's top
    // left corner, where the game puts nothing of its own on gear that is not high quality.
    private const float IconSize = 40f;
    private const float BadgeSize = 20f;

    private readonly TextNode check;
    private readonly TextNode dot;

    public SlotBadge(AtkResNode* gameGlow)
    {
        var corner = new Vector2(
            gameGlow->X + (gameGlow->Width - IconSize) / 2f - 2f,
            gameGlow->Y + (gameGlow->Height - IconSize) / 2f - 4f);

        check = Mark(Check, CheckColor, 20, corner);
        dot = Mark(Dot, DotColor, 18, corner);

        try
        {
            check.AttachNode(gameGlow, NodePosition.AfterAllSiblings);
            dot.AttachNode(gameGlow, NodePosition.AfterAllSiblings);
        }
        catch
        {
            // Don't leave loose nodes in the window if they couldn't be linked in.
            check.Dispose();
            dot.Dispose();
            throw;
        }
    }

    private static TextNode Mark(string text, Vector4 color, int fontSize, Vector2 position) => new()
    {
        String = text,
        FontSize = (uint)fontSize,
        TextColor = color,
        TextOutlineColor = Edge,
        TextFlags = TextFlags.Edge,
        AlignmentType = AlignmentType.Center,
        Size = new Vector2(BadgeSize, BadgeSize),
        Position = position,
        NodeFlags = NodeFlags.Enabled | NodeFlags.AnchorTop | NodeFlags.AnchorLeft,
        Alpha = 1f,
    };

    public void Show(CollectState state)
    {
        check.IsVisible = state == CollectState.Collected;
        dot.IsVisible = state == CollectState.NotCollected;
    }

    public void Hide()
    {
        check.IsVisible = false;
        dot.IsVisible = false;
    }

    public void Dispose()
    {
        check.Dispose();
        dot.Dispose();
    }
}
