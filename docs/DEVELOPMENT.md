# Development

The repository keeps the original plugin's layout. Everything this fork adds for automation lives under `ARealmReorganized/Automation`, so that changes from the original merge cleanly.

```
ARealmReorganized/                 the plugin
  Automation/Engine/               task runner, halt switch, pacer, log; no game references
  Automation/Batches/              what each batch moves and in which order; no game references
  Automation/Game/                 every call into the live game, and the probe
  Logic/, Services/, Models/       the original plugin's scan and highlights
  UI/                              windows, tabs and the theme
ARealmReorganized.Tests/           unit tests
tools/                             the release script
docs/                              this file, README images
```

`Engine` and `Batches` never touch the game. Each batch talks to it through a small interface (`IDresserActions`, `IArmoireActions`, `ISetActions`, `IMateriaActions`, `IDiscardActions`, `IRoomActions`), which the tests replace with a fake that behaves like the recorded game.

## Run it locally

Requirements: the .NET 10 SDK, and XIVLauncher with Dalamud started once (the build reads Dalamud's dev libraries from `%AppData%\XIVLauncher\addon\Hooks\dev`).

```powershell
dotnet build ARealmReorganized.sln -c Debug
```

Add `ARealmReorganized\bin\Debug\ARealmReorganizedPlus.dll` to **Dev Plugin Locations** in `/xlsettings` → **Experimental**, then enable the plugin in `/xlplugins` → **Dev Tools**. After a rebuild, reload it there.

## Tests

```powershell
dotnet test ARealmReorganized.sln
```

| Suite | Covers |
|---|---|
| `EngineTests` | Task runner, halt switch, pacer, log and a paced run |
| `PickListTests` | The ticks of a tab: the scan's own, one at a time, and all at once |
| `RunSummaryTests` | The summary of a run or a plan, read off its log lines: totals, a section per run or stage, the items that did not go as asked, which game messages belong to them, and when a run counts as one with a problem |
| `CollectStateTests` | Which badge an item gets from what the armoire can hold and holds, the badge of an outfit from its pieces, and items that share one icon |
| `OwnMarkTests` | The line an item's tooltip gets: in the armoire, owned and where, or not owned; which items get none; the item number of a tooltip |
| `LogFileTests` | The lines and names of a saved log, and which of the plugin's own files are old enough to delete |
| `WhatsNewTests` | When the notes of a version are due, which versions the window lists, and that every version has notes |
| `RunProgressTests` | Progress counted in items, the estimate of the time left and how it is worded |
| `LimitsTests` | The player's limits and pace stay inside their safe ranges, whatever the config file holds |
| `CarriedCopyTests` | Two unlike copies in one place, what stays in the bags in stage 2, gear sets that cannot be read, and the data kept for each character |
| `DresserRestoreBatchTests` | Which duplicate copies are ticked; taking copies out of the dresser, refusals, the free-slot limit |
| `RestoreRoomTests` | Room for dresser gear by where it lands: the bags or an Armoury Chest section, each with its own free slots |
| `ArmoireStoreBatchTests` | Which carried items are ticked; the armoire's item keys; the store sequence and its confirmation check |
| `DresserToArmoirePlanTests` | Which dresser copies go to the armoire; what stage 1 hands to stage 2 |
| `TransferPlanTests` | The approved list behind a dresser-to-armoire move across its cycles: what is left, taken out, kept by the game |
| `SetRegroupTests` | Which sets become outfits and from which pieces; the outfit sequence, prisms and halts |
| `OutfitToArmoirePlanTests`, `OutfitRestoreTests` | Which outfits the armoire can replace; taking their pieces out one at a time, refusals, halts, and what waits for the next cycle |
| `TidyPlanTests` | The order of the tidy plan's stages, which items each stage takes, and a narrower plan with fewer stages and named items |
| `RoomStepsTests` | Opening and closing the Glamour Dresser and the armoire: one click each, the other window closed first, reach, and halts |
| `ArmoireDiscardTests` | Which carried copies of armoire-held items are offered for discarding; the discard sequence and every guard that keeps a copy; the Grand Company rule; the Inventory window that the batch opens first when it is closed |
| `MateriaRetrieveBatchTests` | The retrieval sequence, its window check, and the retrieved or lost result |
| `OutfitCollectionTests` | Which outfits the collection lists, the state of each piece, when an outfit counts as collected, the order inside a category, the shopping list and the export |
| `DuplicateDetectionTests`, `InventoryGroupingTests`, `OutfitSetsTests` | The original plugin's logic |

GitHub runs the same build and tests on every push and pull request (`.github/workflows/build.yml`).

The tests cannot start the game. Anything that touches it needs a manual check in game after a change.

## Armoire badges, on hold

The code for a badge on item icons is in the repository but switched off: `Plugin.BadgesLive` is `false`. With it off there is no badge in a game window (`SlotBadge`), no icon in the plugin's lists (`ItemIcon`), no legend line, no setting and no `/arr badges` command. Set it to `true` to work on them again. `CollectStateTests` covers the rule for the badge. The tooltip line (`ItemTooltipMarker`, `OwnMark`) is a different function and is on.

## The probe

`/arr probe` starts and stops a read-only recording. While it runs it writes down which game windows open, what they hold, what each click sends, which dresser functions the game calls, which objects stand near the character, which one is interacted with, and how the character's condition flags change. At a Grand Company's delivery window it also writes down the game's Expert Delivery list, and every piece of carried gear for which the plugin's own rule disagrees with it. It sends nothing to the game. It leaves out the names of other players, and of companions and retainers. The file is saved in a `probe` folder beside the plugin's settings (`%AppData%\XIVLauncher\pluginConfigs\ARealmReorganizedPlus`).

Use it when a game patch changes a window and a batch starts to halt: do the action once by hand while recording, then compare the recording with what `Automation/Game` sends. The armoire's location and store messages, the outfit function's arguments, the materia path and the way the dresser and the armoire open and close were all read off such recordings.

The start of a recording also says how many rows of the game's text table hold each menu text the plugin looks for (`Discard`, `Retrieve Materia`, `Store an item.`). A text with no row there can only be found on an English client.

## Versions

The version is in `ARealmReorganized/ARealmReorganized.csproj`. When it changes, do these two things in the same commit:

- Add one line for it to the **Changelog** at the end of the README: newest first, one plain sentence on what changed for the player.
- Add an entry for it at the top of `ARealmReorganized/Logic/WhatsNew.cs`: one string on one line for each change. The plugin shows these one time after the update, and the release script reads them.

## Releasing

```powershell
python tools/release.py
```

The script only prepares a release on this computer. It publishes nothing.

1. It checks that the branch is `plus`, that no file is changed or new without a commit, that the version's tag is new, that the manifest's `RepoUrl` is the `release` remote, and that the README changelog and `WhatsNew.cs` have the version. A failed check stops it before the build. It also warns when the commit is not on the `release` remote yet.
2. It builds the `Release` configuration from scratch, which must have no warnings, and runs the tests.
3. It writes `latest.zip`, a `notes.md` draft and `feed-entry.json` to `publish/<version>/`. Git ignores that folder.
4. It prints the commands that are left: the push, the GitHub release, and the feed entry on the plugin site. A person runs those.

`python tools/release.py --trial` runs the same steps with a failed check as a warning only, and writes to `publish/trial-<version>/`. Use it to try the script; do not publish its files.

## Keeping up with the original

The fork's work is on the `plus` branch. `master` stays a clean copy of the original plugin.

```powershell
git fetch upstream
```

```powershell
git checkout master
```

```powershell
git merge --ff-only upstream/master
```

```powershell
git checkout plus
```

```powershell
git merge master
```

`ARealmReorganized/UI/MainWindow.cs` is the one original file with large changes, so that is where a merge is most likely to conflict. Never push to `upstream`; its push address is disabled in this checkout.
