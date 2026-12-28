using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;
using ARealmReorganized.Automation.Game;
using ARealmReorganized.Logic;
using ARealmReorganized.Models;
using ARealmReorganized.Services;
using ARealmReorganized.UI;
using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Game.Text;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace ARealmReorganized;

public sealed partial class Plugin : IDalamudPlugin
{
    public const string Name = "A Realm Reorganized+";
    private const string MainCommand = "/arr";

    // A batch that fills the inventory stops while this many slots are still free.
    public int FreeSlotReserve => Limits.FreeBagSlots(Config.FreeBagSlots);

    // The same for each Armoury Chest section, when that is where dresser gear arrives.
    public int ArmouryFreeSlotReserve => Limits.FreeArmourySlots(Config.FreeArmourySlots);

    // How many glamour prisms the set batch leaves alone.
    public int PrismReserve => Limits.PrismReserve(Config.PrismReserve);

    // The keyboard: the stop hotkey, and the capture of a new one for the settings window.
    public StopHotkeyWatcher Input { get; }

    public Configuration Config { get; }

    // What is remembered of the character that is logged in. Empty, and never saved, while
    // no character is.
    public CharacterCaches Caches { get; private set; } = new();
    private ulong characterId;

    // The items the player locked. No batch moves or discards them.
    public KeepList Keep { get; }

    public WindowSystem Windows { get; } = new("ARealmReorganizedPlus");
    public MainWindow MainWindow { get; }
    public ConfigWindow ConfigWindow { get; }
    public BatchPreviewWindow BatchPreview { get; }
    public RunSummaryWindow RunSummaryWindow { get; }
    public CollectionWindow CollectionWindow { get; }
    public WhatsNewWindow WhatsNewWindow { get; }

    public ICabinetService Cabinet { get; }
    public IGlamourDresserService Dresser { get; }
    public ArmoireEligibility Eligibility { get; }
    internal RetainerCacheService Retainers { get; }
    internal InventoryHighlighter Highlighter { get; }
    internal ItemTooltipMarker TooltipMarker { get; }

    // One of each for the whole plugin: a single stop, a single rhythm and a single run
    // at a time, whichever batch is asking.
    public HaltSwitch Halt { get; } = new();
    public ActionPacer Pacing { get; }
    public ActionLog ActionLog { get; } = new();
    public TaskRunner Runner { get; }
    internal DresserActions DresserActions { get; }
    internal ArmoireActions ArmoireActions { get; }
    internal SetActions SetActions { get; }
    internal MateriaActions MateriaActions { get; }
    internal DiscardActions DiscardActions { get; }
    internal RoomActions RoomActions { get; }
    internal FittingRoom FittingRoom { get; } = new();
    internal GameProbe Probe { get; }

    private uint lastTerritory;

    // The dresser-to-armoire move is two runs with a walk between them. While the first
    // is going this holds it; once it ends, what it took out waits here for the second.
    private DresserRestoreBatch? dresserStage;

    // The approved list behind a dresser-to-armoire move, kept across its cycles.
    public TransferPlan? TransferPlan { get; private set; }
    private readonly HashSet<uint> pendingArmoire = new();

    // With the dresser and the armoire opened by the plugin, a dresser-to-armoire move
    // goes from one stage to the next by itself. This is the stage that is due, started
    // on the next frame, and whether the run that is going is the plan's armoire stage.
    private enum PlanStage { None, Dresser, Armoire }
    private PlanStage nextStage;
    private bool armoireStageRunning;

    // What the runner calls a run that reached its last step.
    private const string CompleteStatus = "Complete";

    public Plugin(IDalamudPluginInterface pi)
    {
        pi.Create<Service>();

        // No settings file means a first install: nothing is new to this player, so the
        // installed version counts as seen. Anything else is checked against the notes.
        var saved = Service.PluginInterface.GetPluginConfig() as Configuration;
        Config = saved ?? new Configuration();
        Config.KeptItems ??= new HashSet<uint>();
        Config.Characters ??= new Dictionary<ulong, CharacterCaches>();
        var installed = Service.PluginInterface.Manifest.AssemblyVersion;
        if (saved == null)
        {
            Config.LastSeenVersion = WhatsNew.Text(installed);
            Config.Save();
        }
        whatsNewDue = WhatsNew.IsDue(saved == null, Config.LastSeenVersion, installed);
        Keep = new KeepList(Config.KeptItems);
        Theme.Use(Config);
        Theme.LoadFonts(pi.UiBuilder.FontAtlas);
        DresserActions = new DresserActions(Config);

        Eligibility = new ArmoireEligibility();
        Service.Log.Information("Loaded {Count} armoire-eligible items.", Eligibility.Count);
        Cabinet = new CabinetService(this, Eligibility);
        Dresser = new GlamourDresserService(this);
        Retainers = new RetainerCacheService(this);
        Highlighter = new InventoryHighlighter(pi);
        Highlighter.UseBadges(Eligibility.AllItemIds(), CollectStateOf, () => BadgesOn);
        TooltipMarker = new ItemTooltipMarker(this);
        DresserActions.CopyReport = DescribeOtherCopies;

        Pacing = new ActionPacer(
            Halt, Limits.PaceSource(() => Limits.Pace(Config.PaceMinMilliseconds, Config.PaceMaxMilliseconds)));
        Input = new StopHotkeyWatcher(Service.Framework, Service.KeyState, () => Config.StopHotkey);
        Input.StopPressed += OnStopHotkey;
        Runner = new TaskRunner(Halt);
        Probe = new GameProbe(this);
        ArmoireActions = new ArmoireActions(this);
        SetActions = new SetActions(DresserActions);
        MateriaActions = new MateriaActions(DresserActions);
        DiscardActions = new DiscardActions(ArmoireActions, itemId => Keep.Holds(itemId));
        RoomActions = new RoomActions(() => Dresser.IsLive);
        Runner.Changed += OnRunChanged;
        Halt.Halted += OnHalted;

        MainWindow = new MainWindow(this);
        ConfigWindow = new ConfigWindow(this);
        BatchPreview = new BatchPreviewWindow();
        RunSummaryWindow = new RunSummaryWindow(this);
        Windows.AddWindow(MainWindow);
        Windows.AddWindow(ConfigWindow);
        Windows.AddWindow(BatchPreview);
        CollectionWindow = new CollectionWindow(this);
        WhatsNewWindow = new WhatsNewWindow(this);
        Windows.AddWindow(RunSummaryWindow);
        Windows.AddWindow(CollectionWindow);
        Windows.AddWindow(WhatsNewWindow);

        Service.CommandManager.AddHandler(MainCommand, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open A Realm Reorganized+. \"/arr config\" opens the settings, \"/arr collection\" the collection, " +
                          "\"/arr stop\" halts a run at once and \"/arr resume\" clears the halt.",
        });

        Service.PluginInterface.UiBuilder.Draw += Windows.Draw;
        Service.PluginInterface.UiBuilder.OpenMainUi += OpenMain;
        Service.PluginInterface.UiBuilder.OpenConfigUi += ToggleConfig;
        Service.Framework.Update += OnFrameworkUpdate;
        Service.ChatGui.ChatMessage += OnChatMessage;
    }

    public void Dispose()
    {
        Service.Framework.Update -= OnFrameworkUpdate;
        Service.ChatGui.ChatMessage -= OnChatMessage;
        TooltipMarker.Dispose();
        Input.StopPressed -= OnStopHotkey;
        Input.Dispose();
        Runner.Stop("Plugin unloaded");
        Probe.Dispose();
        Runner.Changed -= OnRunChanged;
        Halt.Halted -= OnHalted;
        Service.PluginInterface.UiBuilder.Draw -= Windows.Draw;
        Service.PluginInterface.UiBuilder.OpenMainUi -= OpenMain;
        Service.PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfig;
        Service.CommandManager.RemoveHandler(MainCommand);
        DisposeOnGameThread(Highlighter);
        Windows.RemoveAllWindows();
        MainWindow.Dispose();
        Theme.UnloadFonts();
        SharpImages.Clear();
    }

    // The highlighter owns nodes inside the game's windows, which only the game thread
    // may free. Unload normally happens there already; this covers the case where it doesn't.
    private static void DisposeOnGameThread(IDisposable disposable)
    {
        if (Service.Framework.IsInFrameworkUpdateThread)
        {
            disposable.Dispose();
            return;
        }
        Service.Framework.RunOnFrameworkThread(disposable.Dispose).Wait();
    }

    private void OpenMain() => MainWindow.IsOpen = true;
    public void ToggleConfig() => ConfigWindow.Toggle();

    private void OnCommand(string _, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "config":
            case "settings":
                ToggleConfig();
                break;
            case "stop":
                EmergencyStop("/arr stop");
                break;
            case "resume":
                Resume();
                break;
            case "collection":
                CollectionWindow.Toggle();
                break;
            case "probe":
                Probe.Toggle();
                break;
            case "badges" when BadgesLive:
                ReportBadges();
                break;
            default:
                MainWindow.Toggle();
                break;
        }
    }

    // Every other place the plugin knows a copy of this item to be, in words. It reads
    // what a scan reads, plus the gear being worn, so it is as fresh as those are: the
    // armoire and the retainers only as last seen.
    internal string DescribeOtherCopies(uint itemId, ushort exceptDresserSlot)
    {
        var places = new List<string>();

        var dresser = Dresser.Snapshot();
        var facts = DescribeDresserCopy(itemId, exceptDresserSlot, dresser);
        var loose = dresser.Count(i => i.ItemId == itemId && !i.IsInOutfit && i.SlotIndex != exceptDresserSlot);
        if (loose > 0) places.Add($"{loose} more loose in the dresser");
        foreach (var outfitId in dresser.Where(i => i.ItemId == itemId && i.IsInOutfit).Select(i => i.OutfitItemId).Distinct())
            places.Add($"the outfit {MainWindow.ResolveItemName(outfitId)} in the dresser");

        if (Eligibility.IsEligible(itemId) && Cabinet.IsAlreadyStored(itemId))
            places.Add(Cabinet.IsFresh ? "the armoire" : "the armoire (as last seen)");

        foreach (var group in InventoryReader.ReadAll().Entries.Where(e => e.ItemId == itemId).GroupBy(e => e.Source))
        {
            var place = group.Key switch
            {
                InventorySource.Inventory => "your bags",
                InventorySource.Armoury => "the Armoury Chest",
                InventorySource.Saddlebag => "the saddlebag",
                _ => "a retainer",
            };
            places.Add(group.Count() == 1 ? place : $"{place} x{group.Count()}");
        }

        if (DresserActions.IsEquipped(itemId)) places.Add("your equipped gear");

        foreach (var retainer in Caches.Retainers.Values.Where(r => r.Entries.Any(e => e.ItemId == itemId)))
            places.Add(string.IsNullOrEmpty(retainer.Name) ? "a retainer (as last seen)" : $"retainer {retainer.Name} (as last seen)");

        return facts + (places.Count == 0
            ? " No other copy is known: not in the dresser, the armoire, your bags, Armoury Chest, saddlebag, " +
              "equipped gear, or on the retainers the plugin has seen."
            : $" Other copies known: {string.Join("; ", places)}.");
    }

    // What could matter about the copy itself: whether the item is unique, whether this
    // copy is dyed, and whether a glamour plate uses the item.
    private string DescribeDresserCopy(uint itemId, ushort dresserSlot, IReadOnlyList<DresserItem> dresser)
    {
        var unique = DresserActions.IsUnique(itemId) ? "yes" : "no";

        var copy = dresser.FirstOrDefault(i => i.SlotIndex == dresserSlot && i.ItemId == itemId && !i.IsInOutfit);
        var dyed = copy.ItemId == 0 ? "not known" : copy.Stain0 != 0 || copy.Stain1 != 0 ? "yes" : "no";

        var plates = DresserActions.PlateItemIds();
        var inPlate = plates.Count == 0 ? "not known (plates not loaded)" : plates.Contains(itemId) ? "yes" : "no";

        return $"Facts: dresser slot {dresserSlot}; unique item {unique}; this copy dyed {dyed}; " +
               $"used in a glamour plate {inPlate}.";
    }

    // The armoire badges on item icons are on hold (the player's decision of 2026-11-28):
    // the code stays, but nothing of it shows or runs in the plugin. No badge in a game
    // window, no icon in the plugin's lists, no legend line, no setting, no check command.
    // Set this to true to work on them again. The tooltip line is a different function
    // and stays on.
    internal static readonly bool BadgesLive = false;

    // True when the badges are to show: they are live, and the player has them on.
    internal bool BadgesOn => BadgesLive && Config.ShowCollectBadges;

    // True once the game has told the plugin what the armoire holds, now or in an earlier
    // session. Before that no item has a badge: every one would look not collected.
    private bool ArmoireKnown => Cabinet.IsLive || Caches.Cabinet.RefreshedAt != DateTime.MinValue;

    // What the armoire has to do with this item, for the badge on its icon.
    public CollectState CollectStateOf(uint itemId) =>
        CollectStates.Of(ArmoireKnown, Eligibility.IsEligible(itemId), Cabinet.IsAlreadyStored(itemId));

    // The same for an outfit, from its pieces.
    public CollectState CollectStateOfSet(uint setItemId) =>
        OutfitSets.TryGetPieceIds(setItemId, out var pieceIds)
            ? CollectStates.OfGroup(pieceIds.Where(id => id != 0).Select(CollectStateOf))
            : CollectState.None;

    // The installed version's notes are due: the main window shows them when it opens.
    private bool whatsNewDue;

    // Called when the main window opens. After an update it shows what changed, one time.
    // The version counts as seen also when the player turned the window off.
    public void ShowWhatsNewIfDue()
    {
        if (!whatsNewDue) return;
        whatsNewDue = false;
        Config.LastSeenVersion = WhatsNew.Text(Service.PluginInterface.Manifest.AssemblyVersion);
        Config.Save();
        if (Config.ShowWhatsNew) WhatsNewWindow.Show();
    }

    // A folder for files the plugin writes, beside its settings. The folder the plugin
    // itself is in goes with every update, and the files would go with it.
    internal static string DataFolder(string name) =>
        Path.Combine(Service.PluginInterface.GetPluginConfigDirectory(), name);

    private static string LogFolder => DataFolder("logs");

    // Writes the log to a text file, oldest line first, and says where.
    public void SaveLog()
    {
        try
        {
            Directory.CreateDirectory(LogFolder);
            var path = Path.Combine(LogFolder, LogFile.Name(LogFile.ManualPrefix, DateTime.Now));
            File.WriteAllLines(path, LogFile.Lines(ActionLog.Snapshot()), new UTF8Encoding(false));
            Service.ChatGui.Print($"Log saved ({ActionLog.Count} lines): {path}", Name, null);
        }
        catch (Exception ex)
        {
            Service.ChatGui.PrintError($"The log could not be saved: {ex.Message}", Name, null);
            Service.Log.Error(ex, "Log save failed.");
        }
    }

    // Writes the lines of one run or plan to a file of the plugin's own, and deletes the
    // oldest of those files beyond the ones it keeps. A file the player saved stays.
    private void SaveRunLog(IReadOnlyList<LogEntry> entries, RunSummary summary)
    {
        try
        {
            var folder = LogFolder;
            Directory.CreateDirectory(folder);
            var now = DateTime.Now;
            var path = Path.Combine(folder, LogFile.Name(LogFile.AutoPrefix, now));
            var version = WhatsNew.Text(Service.PluginInterface.Manifest.AssemblyVersion);
            File.WriteAllLines(path, LogFile.Header(version, now, summary).Concat(LogFile.Lines(entries)), new UTF8Encoding(false));

            var names = Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>().ToList();
            foreach (var old in LogFile.Outdated(names)) File.Delete(Path.Combine(folder, old));

            Service.ChatGui.Print($"This run had a problem. Its log is saved: {path}", Name, null);
        }
        catch (Exception ex)
        {
            Service.ChatGui.PrintError($"The log of this run could not be saved: {ex.Message}", Name, null);
            Service.Log.Error(ex, "Run log save failed.");
        }
    }

    // When the game stops a move it may say why in the chat, as one of its own error
    // lines. Those are copied into the log while a run is going, and for a moment after,
    // so a saved log carries the game's word for it.
    private DateTime lastRunActivity = DateTime.MinValue;

    private void OnChatMessage(IChatMessage message)
    {
        if (Runner.Running) lastRunActivity = DateTime.UtcNow;
        else if (DateTime.UtcNow - lastRunActivity > TimeSpan.FromSeconds(3)) return;

        if (message.LogKind is not (XivChatType.ErrorMessage or XivChatType.SystemError)) return;
        var text = message.Message.TextValue;
        if (string.IsNullOrWhiteSpace(text) || text.Contains(Name, StringComparison.Ordinal)) return;
        ActionLog.Record("Game", message.LogKind.ToString(), text);
    }

    // Shows an item in the game's Try On window. Only a preview: nothing moves.
    public void TryOn(uint itemId) => FittingRoom.TryOn(itemId);

    // Shows every piece of a set in the Try On window, owned or not.
    public void TryOnSet(uint setItemId)
    {
        if (OutfitSets.TryGetPieceIds(setItemId, out var pieceIds)) FittingRoom.TryOn(pieceIds);
    }

    // Halts at once, whether or not anything is running, and stays halted until Resume.
    public void EmergencyStop(string reason) => Halt.Halt(reason);

    private void OnStopHotkey() => EmergencyStop("Stop hotkey");

    public void Resume()
    {
        if (!Halt.IsHalted) return;
        ActionLog.Record("Stop", "Resumed", $"Halt cleared (was: {Halt.Reason}).");
        Halt.Reset();
        Service.ChatGui.Print("Halt cleared.", Name, null);
    }

    // The one way a run starts. Returns false, with the reason in chat and in the log,
    // when it could not.
    // summarise: the run moves items, so the summary window reports on it once it, and
    // whatever follows it by itself, has ended. A run that only reads does not.
    public bool StartRun(string name, IEnumerable<RunStep> steps, bool summarise = true)
    {
        var refusal = Halt.IsHalted ? "Halted. Check the game, then clear the halt with Resume."
            : Runner.Running ? "Another run is active."
            : !Service.ClientState.IsLoggedIn ? "Not logged in."
            : null;
        if (refusal != null)
        {
            ActionLog.Record("Run", "Not started", refusal, name);
            Service.ChatGui.PrintError($"{name} not started: {refusal}", Name, null);
            return false;
        }

        var started = ActionLog.Record("Run", "Started", "", name);
        if (summarise) summaryStart ??= started;
        Runner.Start(steps);
        return true;
    }

    // The log line that opened the run, or the plan, the summary will report on. Null
    // when nothing is waiting to be summed up.
    private LogEntry? summaryStart;

    // Called every frame. Once a run has ended and nothing follows it by itself, no next
    // stage of a move and no next stage of a plan, the summary of all of it is shown.
    private void ShowSummaryWhenDone()
    {
        if (summaryStart is not { } start) return;
        if (Runner.Running || nextStage != PlanStage.None || Tidy != null) return;
        summaryStart = null;

        // Kept whether or not it is shown now, so the Log tab can bring it back.
        var entries = RunSummary.Since(ActionLog.Snapshot(), start);
        LastSummary = RunSummary.From(entries);
        if (Config.SaveLogAfterProblem && LastSummary.HasProblem) SaveRunLog(entries, LastSummary);
        if (Config.ShowRunSummary) RunSummaryWindow.Show(LastSummary);
    }

    // The summary of the last run or plan of this session, or null when there was none.
    public RunSummary? LastSummary { get; private set; }

    public void ShowLastSummary()
    {
        if (LastSummary is { } summary) RunSummaryWindow.Show(summary);
    }

    // ---------------------------------------------------------------- the room's windows

    // The batches open and close the Glamour Dresser and the armoire themselves.
    public bool OpensWindows => Config.OpenWindowsAutomatically;

    // A batch that works at the open Glamour Dresser, with the opening before it and the
    // closing after it when the plugin does those.
    private IReadOnlyList<RunStep> AtDresser(IReadOnlyList<RunStep> steps)
    {
        if (!OpensWindows) return steps;
        var room = new RoomSteps(RoomActions, Pacing, ActionLog);
        return [.. room.OpenDresser(), .. steps, .. room.Close()];
    }

    // The same for a batch that works in the armoire's store window.
    private IReadOnlyList<RunStep> AtArmoire(IReadOnlyList<RunStep> steps)
    {
        if (!OpensWindows) return steps;
        var room = new RoomSteps(RoomActions, Pacing, ActionLog);
        return [.. room.OpenArmoireStore(), .. steps, .. room.Close()];
    }

    // A batch that needs the dresser and the armoire closed, with the closing before it
    // when the plugin does that. needsArmoireList: the batch must know from the game what
    // the armoire holds, so an armoire the game has not loaded yet is opened once first.
    private IReadOnlyList<RunStep> WithRoomClosed(IReadOnlyList<RunStep> steps, bool needsArmoireList = false)
    {
        if (!OpensWindows) return steps;
        var room = new RoomSteps(RoomActions, Pacing, ActionLog);
        return needsArmoireList && !RoomActions.IsArmoireLoaded
            ? [.. room.LoadData(dresser: false, armoire: true), .. steps]
            : [.. room.CloseAll(), .. steps];
    }

    // A scan was asked for. When the game has not loaded the dresser or the armoire in
    // this session and the plugin can open it from where the character stands, a short
    // run opens it, lets the game load it and closes it, and the scan follows that run.
    // False when there is nothing to load or no way to, in which case the caller scans at
    // once with what there is.
    public bool StartFreshScan()
    {
        if (!OpensWindows || Halt.IsHalted || Runner.Running || !Service.ClientState.IsLoggedIn) return false;

        // Busy with some other window: the scan does not get in its way.
        var roomWindowOpen = RoomActions.IsDresserOpen || RoomActions.IsArmoireStoreOpen || RoomActions.IsArmoireMenuOpen;
        if (RoomActions.IsOccupied && !roomWindowOpen) return false;

        var dresser = !RoomActions.IsDresserLoaded && RoomSteps.ReachBlocker(RoomActions, RoomObject.Dresser) == null;
        var armoire = !RoomActions.IsArmoireLoaded && RoomSteps.ReachBlocker(RoomActions, RoomObject.Armoire) == null;
        if (!dresser && !armoire) return false;

        var room = new RoomSteps(RoomActions, Pacing, ActionLog);
        if (!StartRun("Read the dresser and the armoire", room.LoadData(dresser, armoire), summarise: false)) return false;
        scanAfterRun = true;
        return true;
    }

    private bool scanAfterRun;

    // Why a batch at the dresser cannot start, or null. An open dresser is always enough;
    // a closed one is too when the plugin can open it from where the character stands.
    private string? DresserBlocker(string whenClosed) =>
        DresserActions.IsDresserOpen ? null
        : OpensWindows ? RoomSteps.ReachBlocker(RoomActions, RoomObject.Dresser)
        : whenClosed;

    private string? ArmoireBlocker(string whenClosed) =>
        ArmoireActions.IsStoreWindowOpen ? null
        : OpensWindows ? RoomSteps.ReachBlocker(RoomActions, RoomObject.Armoire)
        : whenClosed;

    // ---------------------------------------------------------------- batches

    // The keep list can change while a preview is open. The list on screen was made with
    // the locks of its own moment, so it may not start any more once one of its items is
    // locked; a new preview leaves that item out.
    private static Func<PreviewState> UnlessKept(Func<PreviewState> check, Func<bool> anyKept) => () =>
    {
        var state = check();
        return anyKept()
            ? state with { Blocker = "An item in this list is on your keep list now. Close this window and open the preview again." }
            : state;
    };

    // What the preview window shows, and starts, for taking duplicates out of the dresser.
    public BatchPreview PreviewDuplicateRestore(IReadOnlyList<RestoreCandidate> picks) => new()
    {
        Title = "duplicates out of the dresser",
        Summary = $"{Moves(picks.Count)} from the Glamour Dresser to your inventory. Nothing is discarded.",
        Rows = picks
            .Select(p => new PreviewRow(MainWindow.ResolveItemName(p.ItemId), p.IsDyed ? "dyed copy" : p.Note, p.IsDyed))
            .ToList(),
        Check = UnlessKept(
            () => CheckDresserRestore(picks.Select(p => p.ItemId).ToList()), () => picks.Any(p => KeepRules.Locks(Keep, p))),
        Start = () =>
        {
            var batch = new DresserRestoreBatch(DresserActions, Pacing, ActionLog);
            return StartRun("Duplicates out of dresser", AtDresser(batch.Build(picks)));
        },
    };

    private PreviewState CheckDresserRestore(IReadOnlyList<uint> itemIds)
    {
        if (Halt.IsHalted) return new(Blocker: "Halted. Clear the halt with Resume first.");
        if (Runner.Running) return new(Blocker: "Another run is active.");
        if (DresserBlocker("Open the Glamour Dresser first. It must stay open during the batch.") is { } closed)
            return new(Blocker: closed);

        (int Fit, string Where) room;
        try
        {
            room = DresserActions.FitFor(itemIds);
        }
        catch (InvalidOperationException)
        {
            return new(Blocker: "The inventory is not loaded yet.");
        }

        var info = $"Items from the dresser arrive in {room.Where}. This run can move {room.Fit} of the {itemIds.Count} " +
                   $"ticked items: the batch keeps {FreeSlotReserve} bag slots free, and {ArmouryFreeSlotReserve} in each " +
                   "Armoury Chest section.";
        return room.Fit == 0 ? new(info, Blocker: "There is no room for any of the ticked items.") : new(info);
    }

    // What the preview window shows, and starts, for the dresser half of the move to the
    // armoire. The armoire half is started from the main window once the player is there.
    public BatchPreview PreviewDresserToArmoire(IReadOnlyList<RestoreCandidate> picks)
    {
        var outfits = picks.Where(p => p.IsInOutfit).Select(p => p.SlotIndex).Distinct().Count();
        var outfitPieces = picks.Count(p => p.IsInOutfit);

        // Pieces out of an outfit that the armoire holds already: they cannot go in again.
        var spare = picks.Where(p => p.IsInOutfit && Cabinet.IsAlreadyStored(p.ItemId)).Select(p => p.Key).ToHashSet();
        var spareCaution = spare.Count == 0 ? null
            : $"{spare.Count} of these {(spare.Count == 1 ? "is a spare copy" : "are spare copies")}: the armoire holds " +
              $"{(spare.Count == 1 ? "it" : "them")} already. {(spare.Count == 1 ? "It stays" : "They stay")} in your bags, " +
              "for the Discard copies batch in the Duplicates tab.";

        return new BatchPreview
        {
        Title = OpensWindows ? "dresser to the armoire" : "dresser to the armoire, stage 1 of 2",
        Summary = $"{Moves(picks.Count)} from the Glamour Dresser to your inventory. " +
                  (outfits == 0 ? ""
                      : $"{outfitPieces} of them come out of {outfits} {(outfits == 1 ? "outfit" : "outfits")}, which " +
                        $"frees {(outfits == 1 ? "its dresser slot" : "their dresser slots")}; to make an outfit again " +
                        "costs one glamour prism for each piece. ") +
                  (OpensWindows
                      ? "Then the plugin closes the dresser, opens the armoire and stores them there. If they do not all " +
                        "fit in one go, it goes back to the dresser for the rest, cycle after cycle, with no further " +
                        "approval. Stay where both are in reach. Nothing is discarded."
                      : "Then you open the armoire, and the plugin stores them there. If they do not all fit in one go, " +
                        "the main window leads you through further cycles for the rest. Nothing is discarded."),
        Rows = picks
            .Select(p => new PreviewRow(MainWindow.ResolveItemName(p.ItemId), p.Note, p.IsDyed || spare.Contains(p.Key)))
            .ToList(),
        Check = UnlessKept(
            () =>
            {
                var state = CheckDresserRestore(picks.Select(p => p.ItemId).ToList());
                return spareCaution == null ? state : state with { Caution = spareCaution };
            },
            () => picks.Any(p => KeepRules.Locks(Keep, p))),
        Start = () =>
        {
            var batch = new DresserRestoreBatch(DresserActions, Pacing, ActionLog);
            if (!StartRun("Dresser to armoire, stage 1", AtDresser(batch.Build(picks)))) return false;
            dresserStage = batch;
            TransferPlan = new TransferPlan(picks);
            return true;
        },
        };
    }

    // How many items from the dresser stage are waiting in the bags for the armoire.
    public int PendingArmoireCount => pendingArmoire.Count;

    // Why the armoire stage cannot start right now, or null when it can.
    public string? ArmoireStageBlocker =>
        Halt.IsHalted ? "Halted. Clear the halt with Resume first."
        : Runner.Running ? "A run is active."
        : ArmoireBlocker("Open the armoire and select \"Store an item.\" first.");

    public bool StartArmoireStage()
    {
        var picks = new List<StoreCandidate>();
        var keptBack = 0;
        foreach (var candidate in ArmoireStorePlan.Candidates(ArmoireActions.ReadCarried()))
        {
            var itemId = candidate.Item.ItemId;
            if (!pendingArmoire.Contains(itemId)) continue;
            if (ArmoireStorePlan.StaysInBags(candidate) is not { } reason)
            {
                picks.Add(candidate);
                continue;
            }

            // It does not wait for the armoire any more, so the plan can end or go on.
            keptBack++;
            pendingArmoire.Remove(itemId);
            TransferPlan?.KeepInBags(1);
            ActionLog.Record(ArmoireStoreBatch.Action, "Left out", $"{reason} It stays in your bags.",
                MainWindow.ResolveItemName(itemId));
        }

        if (picks.Count == 0)
        {
            pendingArmoire.Clear();
            FinishPlanIfDone();

            // Nothing to store, but the bags hold no obstacle to the rest of the list. Every
            // cycle shortens that list, so this cannot go in circles.
            if (keptBack > 0 && OpensWindows && TransferPlan is { Remaining.Count: > 0 }) nextStage = PlanStage.Dresser;
            Service.ChatGui.PrintError(
                keptBack == 0
                    ? "No item from the dresser stage is in your bags any more."
                    : "The items from the dresser stage stay in your bags. The Log tab says why.",
                Name, null);
            return false;
        }

        var batch = new ArmoireStoreBatch(ArmoireActions, Pacing, ActionLog);
        if (!StartRun("Dresser to armoire, stage 2", AtArmoire(batch.Build(picks)))) return false;
        armoireStageRunning = true;
        return true;
    }

    // Why the next dresser run of the plan cannot start right now, or null when it can.
    public string? NextCycleBlocker =>
        Halt.IsHalted ? "Halted. Clear the halt with Resume first."
        : Runner.Running ? "A run is active."
        : DresserBlocker("Close the armoire and open the Glamour Dresser first.");

    // How many of the copies still in the dresser the next run could take out now.
    public int NextCycleFit()
    {
        if (TransferPlan is not { } plan) return 0;
        try
        {
            return DresserActions.FitFor(plan.Remaining.Select(r => r.ItemId).ToList()).Fit;
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    // Starts the plan's next run at the dresser, with what is still left of the approved
    // list. No new preview: the list was approved when the plan began.
    public bool StartNextCycle()
    {
        if (TransferPlan is not { } plan || plan.Remaining.Count == 0) return false;
        var batch = new DresserRestoreBatch(DresserActions, Pacing, ActionLog);
        if (!StartRun($"Dresser to armoire, stage 1 (cycle {plan.Cycle + 1})", AtDresser(batch.Build(plan.Remaining)))) return false;
        dresserStage = batch;
        plan.NextCycleStarted();
        return true;
    }

    // Stops the plan where it is. What is in the bags stays there, and in the Inventory
    // tab; what is in the dresser stays in the dresser.
    public void EndTransferPlan()
    {
        if (TransferPlan is { } plan)
            ActionLog.Record("Run", "Plan ended",
                $"{plan.Stored(pendingArmoire.Count)} of {plan.Total} in the armoire, {pendingArmoire.Count} in your bags, " +
                $"{plan.Remaining.Count} left in the dresser.");
        else if (pendingArmoire.Count > 0)
            ActionLog.Record("Run", "Cancelled", $"Armoire stage cancelled; {pendingArmoire.Count} items stay in your bags.");
        TransferPlan = null;
        pendingArmoire.Clear();
        nextStage = PlanStage.None;
    }

    // Decides, when a run of the plan has ended, whether the next stage starts by itself.
    // It does only when the plugin opens the windows, the run reached its end without a
    // halt, and it got somewhere: a dresser stage that took items out leads to the
    // armoire, and an armoire stage that stored all of them leads back to the dresser for
    // what is left. A stage that moved nothing ends the chain, so it cannot go in circles;
    // the guide in the main window then has the buttons.
    private void PlanNextStage(string status, bool endedDresserStage, bool endedArmoireStage)
    {
        nextStage = PlanStage.None;
        if (!OpensWindows || status != CompleteStatus || Halt.IsHalted) return;

        if (endedDresserStage && pendingArmoire.Count > 0) nextStage = PlanStage.Armoire;
        else if (endedArmoireStage && pendingArmoire.Count == 0 && TransferPlan is { Remaining.Count: > 0 })
            nextStage = PlanStage.Dresser;
    }

    // Starts the stage that is due. Called every frame; it acts once.
    private void ContinuePlan()
    {
        if (nextStage == PlanStage.None || Runner.Running) return;
        var stage = nextStage;
        nextStage = PlanStage.None;

        var blocker = stage == PlanStage.Armoire ? ArmoireStageBlocker
            : NextCycleBlocker ?? (NextCycleFit() == 0 ? "There is no room in your bags for the next item." : null);
        if (blocker != null)
        {
            ActionLog.Record("Run", "Plan paused", blocker);
            Service.ChatGui.Print($"Dresser to armoire paused: {blocker}", Name, null);
            return;
        }

        if (stage == PlanStage.Armoire) StartArmoireStage();
        else StartNextCycle();
    }

    // Called when any run ends. A dresser stage hands over what it took out, even when it
    // was stopped part way: those items are in the bags all the same. After anything else,
    // whatever is no longer in the bags waiting for the armoire is dropped from the list.
    private void UpdatePendingArmoire()
    {
        if (dresserStage is { } stage)
        {
            dresserStage = null;
            // Only what the armoire can still take waits for it. A piece out of an outfit
            // that the armoire holds already is a spare copy: it stays in the bags.
            foreach (var moved in stage.Restored)
            {
                if (Cabinet.IsStorable(moved.ItemId)) pendingArmoire.Add(moved.ItemId);
            }
            TransferPlan?.DresserRunEnded(stage.Restored, stage.LeftOut);
        }
        else if (pendingArmoire.Count > 0)
        {
            var stillCarried = ArmoireActions.ReadCarried().Select(c => c.ItemId).ToHashSet();
            pendingArmoire.IntersectWith(stillCarried);
        }

        FinishPlanIfDone();
    }

    private void FinishPlanIfDone()
    {
        if (TransferPlan is not { } plan || !plan.IsDone(pendingArmoire.Count)) return;
        ActionLog.Record("Run", "Plan complete",
            $"{plan.Stored(0)} of {plan.Total} in the armoire" +
            (plan.LeftOut == 0 ? "" : $", {plan.LeftOut} left in the dresser because the game would not take them out") +
            (plan.KeptInBags == 0 ? "." : $", {plan.KeptInBags} left in your bags."));
        TransferPlan = null;
    }

    // What the preview window shows, and starts, for storing carried items in the armoire.
    public BatchPreview PreviewArmoireStore(IReadOnlyList<StoreCandidate> picks)
    {
        var withMateria = picks.Count(p => p.Item.MateriaCount > 0);
        var ambiguous = picks.Count(p => p.IsAmbiguous);
        return new BatchPreview
        {
            Title = "bags to the armoire",
            Summary = $"{Moves(picks.Count)} from your inventory and Armoury Chest into the armoire. " +
                      "For each one the plugin reads the game's confirmation and presses Yes only when it names that item.",
            Rows = picks
                .Select(p => new PreviewRow(MainWindow.ResolveItemName(p.Item.ItemId), p.Note, !p.Item.IsSafe || p.IsAmbiguous))
                .ToList(),
            Check = UnlessKept(() => CheckArmoireStore(withMateria, ambiguous), () => picks.Any(p => KeepRules.Locks(Keep, p))),
            Start = () =>
            {
                var batch = new ArmoireStoreBatch(ArmoireActions, Pacing, ActionLog);
                return StartRun("Bags to armoire", AtArmoire(batch.Build(picks)));
            },
        };
    }

    private PreviewState CheckArmoireStore(int withMateria, int ambiguous)
    {
        var cautions = new List<string>();
        if (withMateria > 0)
            cautions.Add($"{withMateria} of these {(withMateria == 1 ? "has" : "have")} melded materia. " +
                         "The armoire removes it, and it cannot be recovered.");
        if (ambiguous > 0)
            cautions.Add($"For {ambiguous} of these you carry a second copy in the same place, with materia, a dye or a " +
                         "glamour. The game chooses which copy it stores.");
        var caution = cautions.Count == 0 ? null : string.Join(" ", cautions);
        if (Halt.IsHalted) return new(Caution: caution, Blocker: "Halted. Clear the halt with Resume first.");
        if (Runner.Running) return new(Caution: caution, Blocker: "Another run is active.");
        if (ArmoireBlocker("Open the armoire and choose \"Store an item.\" first. That window must stay open during the batch.") is { } closed)
            return new(Caution: caution, Blocker: closed);
        return new(Caution: caution);
    }

    // What the preview window shows, and starts, for regrouping sets into outfits.
    public BatchPreview PreviewSetRegroup(IReadOnlyList<SetCandidate> picks)
    {
        var pieces = picks.Sum(p => p.PrismCost);
        var dyed = picks.Sum(p => p.DyedPieces);
        return new BatchPreview
        {
            Title = "sets into outfits",
            Summary = $"{picks.Count} {(picks.Count == 1 ? "set becomes an outfit" : "sets become outfits")} in the Glamour Dresser, " +
                      $"from {pieces} pieces. Loose dresser pieces come out to your inventory first, then go back in as part " +
                      "of the outfit. Each piece costs one glamour prism. Nothing is discarded.",
            Rows = picks.Select(p => new PreviewRow(p.Name, DescribeSet(p), p.DyedPieces > 0)).ToList(),
            Check = UnlessKept(() => CheckSetRegroup(pieces, dyed), () => picks.Any(p => KeepRules.Locks(Keep, p))),
            Start = () =>
            {
                var batch = new SetRegroupBatch(SetActions, Pacing, ActionLog, prismReserve: PrismReserve);
                return StartRun("Sets into outfits", AtDresser(batch.Build(picks)));
            },
        };
    }

    internal static string DescribeSet(SetCandidate set)
    {
        var parts = new List<string>();
        if (set.DresserPieces.Count > 0) parts.Add($"{set.DresserPieces.Count} from the dresser");
        if (set.BagPieces.Count > 0) parts.Add($"{set.BagPieces.Count} from your bags");
        var into = set.OutfitSlot == null ? "new outfit" : "added to its outfit";
        var text = $"{string.Join(" and ", parts)}, {into} with {set.PiecesAfter} of {set.TotalPieces} pieces.";
        return set.Note.Length == 0 ? text : $"{text} {set.Note}";
    }

    private PreviewState CheckSetRegroup(int pieces, int dyed)
    {
        var caution = "Storing a piece resets its spiritbond and condition, and an outfit keeps no dye." +
                      (dyed == 0 ? "" : $" {dyed} dyed {(dyed == 1 ? "piece loses" : "pieces lose")} the dye.");
        if (Halt.IsHalted) return new(Caution: caution, Blocker: "Halted. Clear the halt with Resume first.");
        if (Runner.Running) return new(Caution: caution, Blocker: "Another run is active.");
        if (DresserBlocker("Open the Glamour Dresser first. It must stay open during the batch.") is { } closed)
            return new(Caution: caution, Blocker: closed);

        var prisms = SetActions.GlamourPrisms();
        var reserve = PrismReserve;
        var info = $"Glamour prisms: you have {prisms}, and the ticked sets need {pieces}." +
                   (reserve == 0 ? "" : $" The batch keeps {reserve}.");
        if (prisms <= reserve)
            return new(info, caution, reserve == 0
                ? "You have no glamour prisms in your inventory."
                : $"You have {prisms} glamour prisms, and the batch keeps {reserve}.");
        if (prisms - reserve < pieces) info += " The batch ends when it gets down to that.";
        return new(info, caution);
    }

    // What the preview window shows, and starts, for retrieving materia before storage.
    public BatchPreview PreviewMateriaRetrieve(IReadOnlyList<StoreCandidate> picks)
    {
        var materia = picks.Sum(p => p.Item.MateriaCount);
        return new BatchPreview
        {
            Title = "retrieve materia",
            Summary = $"The plugin tries to retrieve {materia} materia from {picks.Count} " +
                      $"{(picks.Count == 1 ? "item" : "items")}, one at a time, through the game's own Materia Retrieval " +
                      "window. The items stay in your bags, ready for the armoire afterwards.",
            Rows = picks
                .Select(p => new PreviewRow(
                    MainWindow.ResolveItemName(p.Item.ItemId), $"{p.Item.MateriaCount} materia", false))
                .ToList(),
            Check = UnlessKept(CheckMateriaRetrieve, () => picks.Any(p => KeepRules.Locks(Keep, p))),
            Start = () =>
            {
                var batch = new MateriaRetrieveBatch(MateriaActions, Pacing, ActionLog, FreeSlotReserve);
                return StartRun("Retrieve materia", WithRoomClosed(batch.Build(picks)));
            },
        };
    }

    private PreviewState CheckMateriaRetrieve()
    {
        const string caution =
            "The game decides each retrieval. A retrieval that fails destroys that materia, and the game showed a " +
            "success rate of only 40% for a grade XII. Storing the item with its materia would destroy it for certain.";
        if (Halt.IsHalted) return new(Caution: caution, Blocker: "Halted. Clear the halt with Resume first.");
        if (Runner.Running) return new(Caution: caution, Blocker: "Another run is active.");
        if (!OpensWindows && MateriaActions.IsBusyWindowOpen)
            return new(Caution: caution, Blocker: "Close the Glamour Dresser and the armoire first.");

        int free;
        try
        {
            free = DresserActions.FreeInventorySlots();
        }
        catch (InvalidOperationException)
        {
            return new(Caution: caution, Blocker: "The inventory is not loaded yet.");
        }

        var info = $"Free inventory slots: {free}. Each retrieved materia needs room, and the batch keeps {FreeSlotReserve} free.";
        if (free <= FreeSlotReserve)
            return new(info, caution, $"The inventory has {free} free slots, and the batch keeps {FreeSlotReserve} free.");
        return new(info, caution);
    }

    // What the preview window shows, and starts, for discarding carried copies of items
    // the armoire already holds. This is the one batch that destroys something.
    public BatchPreview PreviewArmoireDiscard(
        IReadOnlyList<DiscardCandidate> picks, Action? started = null, Action? cancelled = null)
    {
        var withMateria = picks.Count(p => p.Item.MateriaCount > 0);
        var dyed = picks.Count(p => p.Item.IsDyed);
        var needTick = picks.Count(p => DiscardActions.AsksForTick(p.Item.ItemId));
        return new BatchPreview
        {
            Title = "discard copies the armoire holds",
            Summary = $"{(picks.Count == 1 ? "1 copy is" : $"{picks.Count} copies are")} discarded from your inventory " +
                      "and Armoury Chest. The armoire keeps its own copy of each item. For each one the plugin reads the " +
                      "game's confirmation and presses Yes only when it asks to discard that item.",
            Rows = picks
                .Select(p => new PreviewRow(MainWindow.ResolveItemName(p.Item.ItemId), p.Note, p.Note.Length > 0))
                .ToList(),
            Check = UnlessKept(
                () => CheckArmoireDiscard(withMateria, dyed, needTick), () => picks.Any(p => KeepRules.Locks(Keep, p))),
            Start = () =>
            {
                var batch = new ArmoireDiscardBatch(DiscardActions, Pacing, ActionLog);
                if (!StartRun("Discard copies", WithRoomClosed(batch.Build(picks), needsArmoireList: true))) return false;
                // So that a saved log shows how the discard question is read on this client.
                ActionLog.Record(ArmoireDiscardBatch.Action, "Text check", DiscardActions.DescribeDiscardQuestion());
                return true;
            },
            StartLabel = "Discard",
            Destructive = true,
            Started = started,
            Cancelled = cancelled,
        };
    }

    private PreviewState CheckArmoireDiscard(int withMateria, int dyed, int needTick)
    {
        var caution = "A discard is permanent. The game cannot give a discarded copy back." +
                      (needTick == 0 ? "" : $" {needTick} of these {(needTick == 1 ? "is" : "are")} unique or untradable: the game asks " +
                                            "for an extra tick for each, and the plugin sets it.") +
                      (withMateria == 0 ? "" : $" {withMateria} of these {(withMateria == 1 ? "has" : "have")} melded materia, which is lost.") +
                      (dyed == 0 ? "" : $" {dyed} of these {(dyed == 1 ? "is" : "are")} dyed, and the armoire's copy has no dye.");
        const string info =
            "A copy stays in your inventory if the game does not show the item in the armoire at that moment, " +
            "if it has a sell value, since the Grand Company may then take it in an Expert Delivery, if a gear set uses it, " +
            "or if it is on your keep list.";
        if (Halt.IsHalted) return new(info, caution, "Halted. Clear the halt with Resume first.");
        if (Runner.Running) return new(info, caution, "Another run is active.");
        if (DiscardActions.ConfirmationBlocker is { } unreadable) return new(info, caution, unreadable);
        if (!OpensWindows && DiscardActions.IsBusyWindowOpen)
            return new(info, caution, "Close the Glamour Dresser and the armoire first.");
        if (!DiscardActions.IsArmoireLoaded)
        {
            // The batch can open the armoire once itself, when it is in reach.
            var unread = OpensWindows
                ? RoomSteps.ReachBlocker(RoomActions, RoomObject.Armoire)
                : "Open the armoire once in this session, then close it. The plugin must read from the game what the armoire holds.";
            if (unread != null) return new(info, caution, unread);
        }
        return new(info, caution);
    }

    private static string Moves(int count) => count == 1 ? "1 item moves" : $"{count} items move";

    // Every halt lands here, the runner's own included, so each one is logged and said in
    // chat where it is seen even with the window shut.
    private void OnHalted(string reason)
    {
        ActionLog.Record("Stop", "Halted", reason);
        Service.ChatGui.PrintError($"Halted: {reason}", Name, null);
    }

    // The runner reports every step; the log only wants how a run ended, since the steps
    // write their own lines.
    private void OnRunChanged(string status)
    {
        if (Runner.Running) return;
        ActionLog.Record("Run", "Ended", status);
        var endedDresserStage = dresserStage != null;
        var endedArmoireStage = armoireStageRunning;
        armoireStageRunning = false;
        UpdatePendingArmoire();
        PlanNextStage(status, endedDresserStage, endedArmoireStage);

        // Whatever the run moved, the lists on screen were drawn before it. A run that
        // only loaded data for a scan is followed by that scan, the first one included.
        if (scanAfterRun) MainWindow.ScanWhenIdle();
        else MainWindow.RequestScan();
        scanAfterRun = false;
        CollectionWindow.MarkStale();
    }

    // A run assumes the character stays where it started. Leaving the zone or the game
    // mid-run means the windows it was working in are gone.
    private void WatchForInterruptions()
    {
        var territory = (uint)Service.ClientState.TerritoryType;
        var zoneChanged = territory != lastTerritory;
        lastTerritory = territory;
        if (!Runner.Running) return;

        if (!Service.ClientState.IsLoggedIn) EmergencyStop("Logged out during a run.");
        else if (zoneChanged) EmergencyStop("Zone changed during a run.");
    }

    // Another character has another dresser, armoire and bags. What was read, planned or
    // ticked for the one before is dropped, so none of it can be carried out on this one.
    private void WatchCharacter()
    {
        ulong now = 0;
        if (Service.ClientState.IsLoggedIn)
        {
            // Logged in, but the game has not said as whom yet.
            if (!Service.PlayerState.IsLoaded || Service.PlayerState.ContentId == 0) return;
            now = Service.PlayerState.ContentId;
        }
        if (now == characterId) return;

        characterId = now;
        Caches = now == 0 ? new CharacterCaches() : Config.CachesOf(now);
        if (Tidy != null) EndTidy("Another character.");
        EndTransferPlan();
        dresserStage = null;
        armoireStageRunning = false;
        scanAfterRun = false;
        ownedPlaces = null;
        Cabinet.CharacterChanged();
        BatchPreview.IsOpen = false;
        MainWindow.ForgetScan();
        CollectionWindow.MarkStale();
    }

    private void OnFrameworkUpdate(IFramework _)
    {
        WatchForInterruptions();
        WatchCharacter();
        ContinuePlan();
        ContinueTidySafely();
        Runner.Tick();
        ShowSummaryWhenDone();
        Probe.Tick();
        FittingRoom.Tick();

        if (!Service.ClientState.IsLoggedIn || characterId == 0) return;
        Dresser.RefreshCacheIfLive();
        Cabinet.RefreshCacheIfLive();
        Retainers.RefreshCacheIfLive();
    }
}
