using System;
using System.Collections.Generic;
using System.Numerics;
using System.Linq;
using System.Threading.Tasks;
using ARealmReorganized.Logic;
using Dalamud.Plugin;
using KamiToolKit;
using LuminaItem = Lumina.Excel.Sheets.Item;

namespace ARealmReorganized.Services;

// Coordinates the in-game slot highlights. Holds the id sets each scan produces and
// answers "what color should this slot be" for the per-window listeners that draw the
// actual outlines (see AddonHighlightListener). green = in the dresser, can move to
// armoire. magenta = in bags/armoury/saddlebag/retainer, can move to armoire. gold =
// would complete a partial dresser set if put in the dresser (gold wins over magenta on
// the same icon).
//
// Windows that only expose a slot's icon match by icon id, so NQ/HQ pairs sharing an
// icon both light up; fine for glam gear where icons are unique enough. The bags know
// exact item ids and match those directly.
//
// It also answers "which badge does this slot get": a check mark for an item the armoire
// holds, a dot for one the armoire can hold and does not. That needs no scan: it is
// asked of the armoire itself each time, so a badge follows a store or a discard at once.
internal sealed class InventoryHighlighter : IDisposable
{
    // The legend in the main window draws swatches in these same colors, so they're
    // internal rather than private. Magenta for the bags because blue was too hard to
    // tell apart from the blue rarity background most gear has.
    internal static readonly Vector4 DresserToArmoireColor = new(0.4f, 1.0f, 0.4f, 1.0f); // green
    internal static readonly Vector4 OutsideToArmoireColor = new(1.0f, 0.25f, 1.0f, 1.0f); // magenta
    internal static readonly Vector4 SetCompletionColor    = new(1.0f, 0.85f, 0.3f, 1.0f); // gold

    private readonly HashSet<int> dresserToArmoireIcons = [];
    private readonly HashSet<int> outsideToArmoireIcons = [];
    private readonly HashSet<int> setCompletionIcons = [];
    private readonly HashSet<uint> outsideToArmoireItems = [];
    private readonly HashSet<uint> setCompletionItems = [];
    private readonly List<AddonHighlightListener> listeners;

    // The items the armoire can hold, by their icon, for the windows that only show an
    // icon; what the armoire has to do with an item; and whether badges are wanted.
    private readonly Dictionary<int, List<uint>> armoireItemsByIcon = [];
    private Func<uint, CollectState> collectStateOf = _ => CollectState.None;
    private Func<bool> badgesWanted = () => false;

    // The outline nodes come from KamiToolKit, which finishes setting itself up a few
    // frames after load. Until then the listeners draw nothing rather than half-set-up nodes.
    private readonly Task toolkitSetup;

    internal bool OutlinesReady => toolkitSetup.IsCompletedSuccessfully;

    // For the check command.
    internal string ToolkitState =>
        toolkitSetup.IsCompletedSuccessfully ? "ready"
        : toolkitSetup.IsFaulted ? $"failed ({toolkitSetup.Exception?.GetBaseException().Message})"
        : "not ready yet";

    internal int ArmoireIcons => armoireItemsByIcon.Count;

    public InventoryHighlighter(IDalamudPluginInterface pluginInterface)
    {
        toolkitSetup = KamiToolKitLibrary.InitializeAsync(pluginInterface);
        toolkitSetup.ContinueWith(
            task => Service.Log.Error(task.Exception!, "KamiToolKit failed to set up, slot outlines are off."),
            TaskContinuationOptions.OnlyOnFaulted);

        listeners =
        [
            new DresserHighlightListener(this),
            new ArmouryHighlightListener(this),
            new SaddlebagHighlightListener(this),
            new RetainerHighlightListener(this),
            new PlayerBagHighlightListener(this),
        ];
    }

    // Must run on the game thread: the listeners free their native nodes here.
    public void Dispose()
    {
        foreach (var listener in listeners) listener.Dispose();
        KamiToolKitLibrary.Dispose();
    }

    public void SetHighlightSets(
        IEnumerable<uint> dresserToArmoireItemIds,
        IEnumerable<uint> outsideToArmoireItemIds,
        IEnumerable<uint> setCompletionItemIds)
    {
        outsideToArmoireItems.Clear();
        outsideToArmoireItems.UnionWith(outsideToArmoireItemIds);
        setCompletionItems.Clear();
        setCompletionItems.UnionWith(setCompletionItemIds);

        BuildIconSet(dresserToArmoireIcons, dresserToArmoireItemIds);
        BuildIconSet(outsideToArmoireIcons, outsideToArmoireItems);
        BuildIconSet(setCompletionIcons, setCompletionItems);
    }

    public void UseBadges(IEnumerable<uint> armoireItemIds, Func<uint, CollectState> stateOf, Func<bool> wanted)
    {
        armoireItemsByIcon.Clear();
        var itemSheet = Service.DataManager.GetExcelSheet<LuminaItem>();
        if (itemSheet is not null)
        {
            foreach (var itemId in armoireItemIds)
            {
                var row = itemSheet.GetRowOrDefault(itemId);
                if (row is null || row.Value.Icon == 0) continue;
                var iconId = (int)row.Value.Icon;
                if (!armoireItemsByIcon.TryGetValue(iconId, out var items)) armoireItemsByIcon[iconId] = items = [];
                items.Add(itemId);
            }
        }
        collectStateOf = stateOf;
        badgesWanted = wanted;
    }

    // For the windows that only show a slot's icon.
    internal CollectState ResolveBadge(int iconId)
    {
        if (iconId == 0 || !badgesWanted() || !armoireItemsByIcon.TryGetValue(iconId, out var items)) return CollectState.None;
        return items.Count == 1 ? collectStateOf(items[0]) : CollectStates.Shared(items.Select(collectStateOf));
    }

    // For the player bags, which know the exact item.
    internal CollectState ResolveBadgeByItemId(uint itemId) =>
        itemId == 0 || !badgesWanted() ? CollectState.None : collectStateOf(itemId);

    internal Vector4? ResolveDresserColor(int iconId)
    {
        if (iconId == 0) return null;
        return dresserToArmoireIcons.Contains(iconId) ? DresserToArmoireColor : null;
    }

    internal Vector4? ResolveOutsideColor(int iconId)
    {
        if (iconId == 0) return null;
        // Set-completion is more specific (the item finishes a set, not just "could go
        // to the armoire"), so it wins when both match the same icon.
        if (setCompletionIcons.Contains(iconId)) return SetCompletionColor;
        if (outsideToArmoireIcons.Contains(iconId)) return OutsideToArmoireColor;
        return null;
    }

    // For the player bags, where detection hands us the exact item. Same precedence as
    // the icon path.
    internal Vector4? ResolveOutsideColorByItemId(uint itemId)
    {
        if (itemId == 0) return null;
        if (setCompletionItems.Contains(itemId)) return SetCompletionColor;
        if (outsideToArmoireItems.Contains(itemId)) return OutsideToArmoireColor;
        return null;
    }

    private static void BuildIconSet(HashSet<int> destination, IEnumerable<uint> itemIds)
    {
        destination.Clear();
        var itemSheet = Service.DataManager.GetExcelSheet<LuminaItem>();
        if (itemSheet is null) return;
        foreach (var itemId in itemIds)
        {
            var row = itemSheet.GetRowOrDefault(itemId);
            if (row is null) continue;
            var iconId = (int)row.Value.Icon;
            if (iconId != 0) destination.Add(iconId);
        }
    }
}
