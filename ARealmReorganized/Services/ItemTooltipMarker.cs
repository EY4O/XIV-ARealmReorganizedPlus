using System;
using System.Linq;
using ARealmReorganized.Logic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Memory;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace ARealmReorganized.Services;

// Adds one line to the game's item tooltip: whether the armoire holds the item, whether
// it is owned in another place, or that it is not owned. The tooltip is the same window
// in a shop, on the market board, in the Item Search List and on a chat link, so the one
// line shows in all of them.
//
// The game fills the tooltip's texts into a string table just before the window reads
// them. The line is added to the description text there, in the way other plugins add
// theirs. Which entry of the table is the description (13), and the numbers of the three
// colours, are from memory and were not seen in the game when this was written.
internal sealed unsafe class ItemTooltipMarker : IDisposable
{
    private const string Addon = "ItemDetail";
    private const int DescriptionField = 13;

    // The game's own text colours, by their number in its colour table.
    private const ushort Green = 45;
    private const ushort Blue = 37;
    private const ushort Amber = 500;

    private readonly Plugin plugin;
    private bool failureLogged;

    // For the check command: how many lines were added, and the last reason one was not.
    internal int LinesAdded { get; private set; }
    internal string LastProblem { get; private set; } = "";

    public ItemTooltipMarker(Plugin plugin)
    {
        this.plugin = plugin;
        Service.AddonLifecycle.RegisterListener(AddonEvent.PreRequestedUpdate, Addon, OnUpdate);
    }

    public void Dispose() => Service.AddonLifecycle.UnregisterListener(OnUpdate);

    private void OnUpdate(AddonEvent type, AddonArgs args)
    {
        if (!plugin.Config.ShowOwnedOnTooltips) return;
        try
        {
            var itemId = OwnMarks.ItemIdOf(Service.GameGui.HoveredItem);
            if (itemId == 0) return;
            var mark = plugin.OwnMarkOf(itemId);
            if (mark.Kind == OwnKind.None) return;

            var stage = AtkStage.Instance();
            var table = stage == null ? null : stage->GetStringArrayData(StringArrayType.ItemDetail);
            if (table == null || table->Size <= DescriptionField)
            {
                LastProblem = "The tooltip's text table was not found.";
                return;
            }

            var address = (nint)table->StringArray[DescriptionField].Value;
            var text = address == nint.Zero ? new SeString() : MemoryHelper.ReadSeStringNullTerminated(address);
            if (text.TextValue.Contains(OwnMarks.Prefix, StringComparison.Ordinal)) return;

            if (text.Payloads.Count > 0) text.Payloads.Add(new NewLinePayload());
            text.Payloads.Add(new UIForegroundPayload(ColorOf(mark.Kind)));
            text.Payloads.Add(new TextPayload(mark.Text));
            text.Payloads.Add(UIForegroundPayload.UIForegroundOff);

            var bytes = text.Encode().Append((byte)0).ToArray();
            table->SetValue(DescriptionField, bytes, false, true, false);
            LinesAdded++;
        }
        catch (Exception exception)
        {
            LastProblem = exception.Message;
            if (!failureLogged) Service.Log.Error(exception, "Couldn't add the line to the item tooltip.");
            failureLogged = true;
        }
    }

    private static ushort ColorOf(OwnKind kind) => kind switch
    {
        OwnKind.InArmoire => Green,
        OwnKind.OwnedElsewhere => Blue,
        _ => Amber,
    };
}
