using System;
using System.Collections.Generic;
using System.Linq;
using ARealmReorganized.Automation;
using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;
using ARealmReorganized.Automation.Game;
using ARealmReorganized.Logic;
using ARealmReorganized.Services;
using ARealmReorganized.UI;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace ARealmReorganized;

public sealed class Plugin : IDalamudPlugin
{
    public const string Name = "A Realm Reorganized+";
    private const string MainCommand = "/arr";

    // A batch that fills the inventory stops while this many slots are still free.
    public const int FreeSlotReserve = 5;

    public Configuration Config { get; }
    public WindowSystem Windows { get; } = new("ARealmReorganizedPlus");
    public MainWindow MainWindow { get; }
    public ConfigWindow ConfigWindow { get; }
    public BatchPreviewWindow BatchPreview { get; }

    public ICabinetService Cabinet { get; }
    public IGlamourDresserService Dresser { get; }
    public ArmoireEligibility Eligibility { get; }
    internal RetainerCacheService Retainers { get; }
    internal InventoryHighlighter Highlighter { get; }

    // One of each for the whole plugin: a single stop, a single rhythm and a single run
    // at a time, whichever batch is asking.
    public HaltSwitch Halt { get; } = new();
    public ActionPacer Pacing { get; }
    public ActionLog ActionLog { get; } = new();
    public TaskRunner Runner { get; }
    internal DresserActions DresserActions { get; } = new();
    internal ArmoireActions ArmoireActions { get; }
    internal ArmoireProbe Probe { get; }

    private uint lastTerritory;

    public Plugin(IDalamudPluginInterface pi)
    {
        pi.Create<Service>();

        Config = Service.PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Theme.Use(Config);

        Eligibility = new ArmoireEligibility();
        Service.Log.Information("Loaded {Count} armoire-eligible items.", Eligibility.Count);
        Cabinet = new CabinetService(this, Eligibility);
        Dresser = new GlamourDresserService(this);
        Retainers = new RetainerCacheService(this);
        Highlighter = new InventoryHighlighter(pi);

        Pacing = new ActionPacer(Halt, ActionPacer.HumanSpeed());
        Runner = new TaskRunner(Halt);
        Probe = new ArmoireProbe(this);
        ArmoireActions = new ArmoireActions(this);
        Runner.Changed += OnRunChanged;
        Halt.Halted += OnHalted;

        MainWindow = new MainWindow(this);
        ConfigWindow = new ConfigWindow(this);
        BatchPreview = new BatchPreviewWindow();
        Windows.AddWindow(MainWindow);
        Windows.AddWindow(ConfigWindow);
        Windows.AddWindow(BatchPreview);

        Service.CommandManager.AddHandler(MainCommand, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open A Realm Reorganized+. \"/arr config\" opens the settings, " +
                          "\"/arr stop\" halts a run at once and \"/arr resume\" clears the halt.",
        });

        Service.PluginInterface.UiBuilder.Draw += Windows.Draw;
        Service.PluginInterface.UiBuilder.OpenMainUi += OpenMain;
        Service.PluginInterface.UiBuilder.OpenConfigUi += ToggleConfig;
        Service.Framework.Update += OnFrameworkUpdate;
    }

    public void Dispose()
    {
        Service.Framework.Update -= OnFrameworkUpdate;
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
            case "probe":
                Probe.Toggle();
                break;
            case "test":
                StartRun("Test run", DryRun.Build(Pacing, ActionLog));
                break;
            default:
                MainWindow.Toggle();
                break;
        }
    }

    // Halts at once, whether or not anything is running, and stays halted until Resume.
    public void EmergencyStop(string reason) => Halt.Halt(reason);

    public void Resume()
    {
        if (!Halt.IsHalted) return;
        ActionLog.Record("Stop", "Resumed", $"Halt cleared (was: {Halt.Reason}).");
        Halt.Reset();
        Service.ChatGui.Print("Halt cleared.", Name, null);
    }

    // The one way a run starts. Returns false, with the reason in chat and in the log,
    // when it could not.
    public bool StartRun(string name, IEnumerable<RunStep> steps)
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

        ActionLog.Record("Run", "Started", "", name);
        Runner.Start(steps);
        return true;
    }

    // ---------------------------------------------------------------- batches

    // What the preview window shows, and starts, for taking duplicates out of the dresser.
    public BatchPreview PreviewDuplicateRestore(IReadOnlyList<RestoreCandidate> picks) => new()
    {
        Title = "duplicates out of the dresser",
        Summary = $"{Moves(picks.Count)} from the Glamour Dresser to your inventory. Nothing is discarded.",
        Rows = picks
            .Select(p => new PreviewRow(MainWindow.ResolveItemName(p.ItemId), p.IsDyed ? "dyed copy" : p.Note, p.IsDyed))
            .ToList(),
        Check = () => CheckDuplicateRestore(picks.Count),
        Start = () =>
        {
            var batch = new DresserRestoreBatch(DresserActions, Pacing, ActionLog, FreeSlotReserve);
            return StartRun("Duplicates out of dresser", batch.Build(picks));
        },
    };

    private PreviewState CheckDuplicateRestore(int picked)
    {
        if (Halt.IsHalted) return new(Blocker: "Halted. Clear the halt with Resume first.");
        if (Runner.Running) return new(Blocker: "Another run is active.");
        if (!DresserActions.IsDresserOpen)
            return new(Blocker: "Open the Glamour Dresser first. It must stay open during the batch.");

        int free;
        try
        {
            free = DresserActions.FreeInventorySlots();
        }
        catch (InvalidOperationException)
        {
            return new(Blocker: "The inventory is not loaded yet.");
        }

        var room = Math.Max(0, free - FreeSlotReserve);
        var info = $"Free inventory slots: {free}. The batch keeps {FreeSlotReserve} free, so this run can move up to {room}.";
        if (room == 0)
            return new(info, Blocker: $"The inventory has {free} free slots, and the batch keeps {FreeSlotReserve} free.");
        if (picked > room)
            info += $" Only {room} of the {picked} items fit; the batch ends when {FreeSlotReserve} free slots are left.";
        return new(info);
    }

    // What the preview window shows, and starts, for storing carried items in the armoire.
    public BatchPreview PreviewArmoireStore(IReadOnlyList<StoreCandidate> picks)
    {
        var withMateria = picks.Count(p => p.Item.MateriaCount > 0);
        return new BatchPreview
        {
            Title = "bags to the armoire",
            Summary = $"{Moves(picks.Count)} from your inventory and Armoury Chest into the armoire. " +
                      "For each one the plugin reads the game's confirmation and presses Yes only when it names that item.",
            Rows = picks
                .Select(p => new PreviewRow(MainWindow.ResolveItemName(p.Item.ItemId), p.Note, !p.Item.IsSafe))
                .ToList(),
            Check = () => CheckArmoireStore(withMateria),
            Start = () =>
            {
                var batch = new ArmoireStoreBatch(ArmoireActions, Pacing, ActionLog);
                return StartRun("Bags to armoire", batch.Build(picks));
            },
        };
    }

    private PreviewState CheckArmoireStore(int withMateria)
    {
        var caution = withMateria == 0 ? null
            : $"{withMateria} of these {(withMateria == 1 ? "has" : "have")} melded materia. " +
              "The armoire removes it, and it cannot be recovered.";
        if (Halt.IsHalted) return new(Caution: caution, Blocker: "Halted. Clear the halt with Resume first.");
        if (Runner.Running) return new(Caution: caution, Blocker: "Another run is active.");
        if (!ArmoireActions.IsStoreWindowOpen)
            return new(Caution: caution,
                Blocker: "Open the armoire and choose \"Store an item.\" first. That window must stay open during the batch.");
        return new(Caution: caution);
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

        // Whatever the run moved, the lists on screen were drawn before it.
        MainWindow.RequestScan();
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

    private void OnFrameworkUpdate(IFramework _)
    {
        WatchForInterruptions();
        Runner.Tick();
        Probe.Tick();

        if (!Service.ClientState.IsLoggedIn) return;
        Dresser.RefreshCacheIfLive();
        Cabinet.RefreshCacheIfLive();
        Retainers.RefreshCacheIfLive();
    }
}
