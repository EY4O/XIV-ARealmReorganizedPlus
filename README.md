<p align="center"><img src="docs/images/icon.png" width="112" alt="A Realm Reorganized+"></p>

<h1 align="center">A Realm Reorganized+</h1>

<p align="center"><b>Tidy your glamour collection in batches: one scan, one approval, and the items move themselves.</b></p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-AGPL--3.0-blue" alt="License: AGPL-3.0"></a>
  <a href="https://ko-fi.com/looneth"><img src="https://img.shields.io/badge/Ko--fi-Support-FF813F?logo=ko-fi&logoColor=white" alt="Support on Ko-fi"></a>
</p>

A Realm Reorganized+ is a Dalamud plugin for FFXIV, forked from [A Realm Reorganized](https://github.com/Nepharyas/a_realm_reorganized). The original finds what you can clean up in the Glamour Dresser, the Armoire, your bags and your retainers, and lights it up in the game's windows. This fork adds the part that takes the time: it moves the items for you, in batches that you preview and approve. Type `/arr` in game to open it.

![A batch storing carried gear in the armoire, with its progress in the status bar](docs/images/hero.png)

> **⚠ This fork automates item moves.** That is against the game's terms of service, and the official Dalamud plugin repository does not accept plugins that do it. It comes from a custom repository or from your own build, and you use it at your own risk. It is tested on the English game client only.

---

## ✨ Key Features

- 🔍 **One scan** — reads the dresser, armoire, bags, Armoury Chest, saddlebag and retainer data, lists everything that can be tidied, and rings it in colour in the game's own windows, as the original does.
- 🧹 **Tidy all** — one plan runs every batch in the right order, each from a fresh scan, on one approval, and stops for a second one before anything is discarded.
- 🗄️ **Into the armoire** — moves loose dresser pieces, whole outfits the armoire can replace and carried items into the armoire, and tries to retrieve materia before the armoire strips it.
- 👗 **Sets into outfits** — regroups the pieces of a set into one outfit, so a whole set takes one dresser slot.
- ♻️ **Duplicates** — takes spare dresser copies out, and discards a carried copy of an item the armoire already holds, but never one the Grand Company might take or a gear set uses.
- 🚪 **Opens the room's furniture for you** — in an inn room a batch opens the Glamour Dresser or the armoire itself and closes it after, so a whole move runs with no click from you.
- 🛡️ **Nothing without your say** — every batch shows its full list first, runs one move at a time at a human pace, stops at once on **STOP**, and a summary and a log say afterwards what moved and why anything did not.
- 📚 **Collection** — every outfit the armoire can hold in full, with what you have of it marked and, for what is missing, where the game's data says to get it.
- 🪞 **Try On** — right-click an item or a set in any list to see it in the game's fitting room before you move it.

## 📸 Screenshots

| | |
|---|---|
| ![The Sets tab](docs/images/sets.png) **Sets into outfits** — the sets that can become one outfit each, with what every one costs and loses | ![The Duplicates tab](docs/images/duplicates.png) **Duplicates** — spare copies to take out or discard, and the copies that are kept, with the reason |
| ![The Tidy all preview](docs/images/preview.png) **Tidy all** — the one preview before a plan runs: every stage, its items, and what could go wrong | ![The Collection window](docs/images/collection.png) **Collection** — every outfit the armoire can hold, what you have of it, and what you can store now |

---

## 📦 Installation

### Option 1: **Custom repository** (Recommended)

1. In game, open `/xlsettings`.
2. Under **Experimental → Custom Plugin Repositories**, add this URL and save:

   ```text
   https://xiv.eternalpose.io/repo.json
   ```

3. Open `/xlplugins`, search for **A Realm Reorganized+**, and install it. Updates arrive the same way.

### Option 2: **Build it yourself**

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download) and [XIVLauncher](https://goatcorp.github.io/) with Dalamud. Start the game once so Dalamud's files exist.
2. Build the plugin from the repository folder:

   ```powershell
   dotnet build ARealmReorganized.sln -c Release
   ```

3. In game, open `/xlsettings`, go to **Experimental**, and add the full path of `ARealmReorganized\bin\Release\ARealmReorganizedPlus.dll` to **Dev Plugin Locations**.
4. Open `/xlplugins`, go to **Dev Tools**, and enable **A Realm Reorganized+**.

The fork and the original plugin both use the `/arr` command, so enable only one of them at a time.

## 🚀 Getting Started

1. Go to an inn room and stand between the Glamour Dresser and the armoire, within reach of both. Type `/arr`.
2. Click **Scan**. The first time in a session the plugin opens the dresser and the armoire once each to read what they hold. Each tab now lists what it can do, with a tick beside every item. A tab's two numbers, such as **Dresser → Armoire (12 / 192)**, are what its batch can move, of what the tab lists.
3. Pick a tab, for example **Dresser → Armoire**, and adjust the ticks. **Check all**, **Uncheck all** and **Defaults** work on the whole list.
4. Click **Preview batch**, read the list and the warnings, then click **Start**. The plugin opens the window it needs and closes it when the batch is done.
5. **Dresser → Armoire** then runs by itself: dresser, armoire, and back to the dresser for the rest, until the list is done. If it pauses, a guide under the status bar says why and has the button for the next step.
6. To stop at any time, click the red **STOP** button or type `/arr stop`. Nothing moves again until you click **Resume**.

---

## 📖 How It Works

<details>
<summary><b>🛡️ Safety</b></summary>

- Every batch but one only moves items between the dresser, the armoire and your bags. The one exception is **Discard copies** in the **Duplicates** tab, which discards carried copies of items the armoire already holds. It has its own red button, its own preview and its own guards (see below). The plugin has no function that sells or desynthesizes an item.
- Every batch opens a preview with the full list of moves. Nothing is sent to the game until you click **Start** there. **Tidy all** has one preview for all its stages, and a second one for the discard.
- Each move is sent once. The next one starts only after the game itself shows that the last one landed: the dresser slot is empty, the item is in the armoire, the outfit holds the piece.
- The game now and then says no to taking an item out of the dresser and yes a moment later. A no sends nothing, so the batch asks again, up to five times, before it leaves the item where it is. The **Log** tab's **Save log** button writes the whole log to a text file in a `logs` folder beside the plugin's settings.
- When a run halts, ends early or leaves an item that did not move, the plugin writes that run's log to a text file by itself and says in chat where it is. It keeps the 20 newest of these files; a file you saved yourself is never deleted. The summary shows a game error message only as the reason for an item that did not move, or for a step that failed. Every other game message stays in the log.
- A run halts when something is not as expected: the game window was closed, an item is no longer where the scan saw it, the game gave no answer in time, you changed zone or logged out. A halt stays until you click **Resume**.
- Moves are spaced by a random wait, one to two seconds unless you set it slower, and only one batch runs at a time. The wait cannot be set under one second.
- Batches that fill your inventory keep bag slots free, 5 unless you change it, and end cleanly when they reach that limit.
- Items that would lose something are not ticked by default and say why: a dyed copy, a piece in a gear set, an item with melded materia or a cast glamour. The same goes for a plain item when you carry a second copy in the same place that would lose something, since the game chooses which of the two it stores.
- The lock at the end of a row puts that item on your **keep list**. No batch and no plan moves or discards a kept item: its row stays in the list with no tick and the text *Kept by you*. One kept piece locks its whole outfit or set, since an outfit comes apart, and a set goes in, as a whole. **Settings → Keep list** shows the list and takes items off it.
</details>

<details>
<summary><b>📚 The Collection window</b></summary>

The book button beside the settings cog, or `/arr collection`, opens a list of every outfit the armoire can hold in full, grouped under the armoire's own category names. A progress bar at the top counts the outfits whose pieces are all in the armoire.

Each outfit opens to its pieces, and each piece is in one of three states:

- **in the armoire** — collected.
- **owned** — you have it, but somewhere else: the dresser, an outfit, your bags, the Armoury Chest or a retainer. The row says where. The batches in the main window can store it.
- **missing** — with what the game's data says about getting it: an achievement that awards it, a quest that gives it, a shop that sells it for gil or trades it for something else. A **Database** button opens the item's page in Garland Tools in your browser; the link holds only the item's number.

The game has no single field for how an item is obtained, so for many items, seasonal event and store items above all, the data says nothing and the row says so. A filter shows all outfits, those not collected, those owned in full but not stored yet, those collected, or your wish list, and the search finds an outfit or a piece by name. Inside a category the outfits nearest to complete come first, and the collected ones last. Right-click an outfit or a piece to try it on.

- **Wish list** — tick the box of each outfit you want. The **Shopping list** tab then shows every piece still missing for them, once each, with its sources.
- **Store owned pieces** — opens a plan, with its own preview, that moves the pieces you own outside the armoire into it: from the dresser, from outfits in the dresser, and from your bags, with materia retrieved first. It discards nothing, and a gear set's items stay.
- **Export** — writes the collection to a text file in a `collection` folder beside the plugin's settings, in `%AppData%\XIVLauncher\pluginConfigs`.

The marks come from the same data as a scan: the armoire and the retainers as last seen.
</details>

<details>
<summary><b>🧹 Tidy all, stage by stage</b></summary>

**Tidy all**, beside **Scan**, opens one preview for every tab and then runs the batches one after another. Each stage starts from a new scan, because what one stage moves is what the next one finds.

1. **Dresser to armoire** — a piece in the armoire takes no dresser slot, so this comes first. It includes every outfit the armoire can replace, taken apart.
2. **Retrieve materia** — from carried items that are about to be stored, before the armoire strips it.
3. **Bags to armoire** — what you carry, and what stage 1 could not finish.
4. **Duplicates out** — spare dresser copies, now that the armoire covers more of them. One copy of each item stays in the dresser.
5. **Discard copies** — the plan stops here and shows the list of that moment in its own preview. **Discard** carries on; **Cancel** skips the stage. Copies the Grand Company might take, and anything a gear set uses, are never on that list.
6. **Sets into outfits** — from what is still loose in the dresser.

Each stage takes every item in its list, so dyed pieces lose their dye in the armoire or an outfit. These things are held back: an item a gear set uses, an item that still has materia after stage 2, the last dresser copy of a duplicate, a plain item that the game could mix up with a more valuable copy in the same place, and, from the discard, any copy with materia, a dye or a cast glamour.

A stage with nothing to do, or one that cannot start (no room, no prisms), is skipped and logged. A halt or **STOP** ends the plan; start it again after **Resume** and it begins from a new scan. **End plan** lets the run that is going finish and starts no further stage. It needs **Open the dresser and the armoire** switched on.
</details>

<details>
<summary><b>🚪 Opening the dresser and the armoire</b></summary>

With **Settings → Inn room → Open the dresser and the armoire** on, which is the default, a batch does what you would do before and after it: it clicks the Glamour Dresser, or clicks the armoire and chooses *Store an item.*, waits for the window, and closes it again at the end.

- **Your character does not move.** Stand where both are within 3 yalms. A preview will not start, and a run halts, when the one it needs is out of reach.
- Only one of the two can be open, so the batch closes the other one first.
- At the end it closes what it opened. A window you opened yourself is left as it is.
- It is built for an inn room, which is where the Glamour Dresser and the armoire stand together.
- **Scan** uses it too: when the game has not loaded the dresser or the armoire in this session, a click on **Scan** opens it once, lets the game load it, closes it, and then scans. Out of reach, the scan runs at once with the data saved from last time. That data is kept for each of your characters on its own, so a character you play for the first time since this was added starts with nothing saved: open its dresser, armoire and retainers once.
- The batches that need both closed, **Discard copies** and **Retrieve materia**, close them first.
- The armoire's menu entry is found by its text. On a client that is not English the plugin looks the text up in the game's own text table, and falls back to the English text when the table does not have it. That lookup is not tested.

Off, nothing is opened for you, and the batches wait for the window as before.
</details>

<details>
<summary><b>🗄️ Dresser → Armoire, in two stages</b></summary>

The game never shows the dresser and the armoire together, so the move is two runs with a walk between them.

- **Stage 1** runs at the open Glamour Dresser and takes out as many of the ticked items as your bags have room for.
- The main window then shows a guide with the number of items waiting. Its **Store N items** button unlocks when the armoire's *Store an item.* window is open.
- **Stage 2** stores exactly those items. One that turns out to be used by a gear set, to have materia, or to sit beside a more valuable copy in the same place stays in your bags, and the log says why. If stage 1 was stopped part way, stage 2 covers what did come out.
- When items are still left in the dresser, the guide offers **Take out the next N items** for the next cycle, with no new preview: the list was approved once, at the start. A progress bar shows how much of it is in the armoire, and **End plan** stops it where it is.
- When the plugin opens the windows itself, each stage starts the next one, with no click. It goes on only while it gets somewhere: a stage that moves nothing, a halt or **STOP** ends the chain, and the guide's buttons take over.

One copy per item is offered, an undyed one when there is one. Items used in a glamour plate are ticked and say so. An item a gear set uses is listed, but it stays in the dresser, and so does an outfit with such a piece.

**Outfits the armoire can replace.** An outfit takes one dresser slot however many pieces it holds, so moving one piece out of it frees nothing. But when the armoire can hold *every* piece in an outfit, taking the whole outfit apart frees its slot. Those outfits are listed at the top of the tab, ticked, with one tick each; the batch takes their pieces out one at a time and stores them like any other. A piece the armoire holds already cannot go in again: it stays in your bags as a spare copy, and the **Duplicates** tab offers it for discarding. To make an outfit again costs one glamour prism for each piece. Pieces of any other outfit are listed and left alone.
</details>

<details>
<summary><b>🎒 How the armoire batch stores an item</b></summary>

The batch works through the armoire's own *Store an item.* window, the way you would, so that window must stay open.

For each item it selects the right location in the window's list (Inventory or one of the Armoury Chest groups), asks the window to store the item, and waits for the game's confirmation. It presses **Yes** only when that confirmation names the item it asked for, and when the bag slot still holds the copy the scan saw, with the same dyes, materia and glamour. Anything else is answered **No** and the run halts.

The window is told which item to store and from which location, not from which bag slot. So when two copies of one item are in the same location, the game chooses. A plain copy beside one with materia, a dye or a glamour is therefore not ticked, and its row says so.

The armoire window cannot take items from the chocobo saddlebag. Those stay a plain list in the tab, for you to move by hand.
</details>

<details>
<summary><b>👗 Sets into outfits, and what it costs</b></summary>

The game builds an outfit only from pieces you are carrying. So for each set the batch takes the loose pieces out of the dresser, then stores them again as one outfit, and waits until the dresser shows the outfit holding them.

- **Each piece costs one glamour prism.** The preview shows what the ticked sets need against what you carry, and the batch ends cleanly when the prisms run out, or when it reaches the number you told it to keep.
- Partial sets work too: a new outfit needs at least two pieces, and pieces can be added to an outfit that already exists.
- Carried pieces that complete a set go in as well, unless they have materia, a cast glamour, or belong to a gear set.
- When only one piece of a new outfit is left to use, the set is skipped: an outfit of one piece costs a prism and frees no slot.
- A set with nothing in the dresser yet can become a new outfit too, from two or more pieces you carry. For that only the inventory bags count, not the Armoury Chest, and pieces the armoire can hold are left for the armoire.
- The game keeps a unique item in the dresser while you carry one. For such a piece the carried copy goes into the outfit, and the dresser's loose copy stays, as a duplicate for the **Duplicates** tab.
- **An outfit keeps no dye.** Dyed pieces are included, and the set says how many will lose their dye.
- The game can refuse an outfit, and it does not say why. A refusal sends nothing, so the batch asks again, up to five times. If the game still refuses and every piece was carried already, the set is skipped and the batch goes on. If pieces came out of the dresser for that set, the run halts and says that they are in your inventory.
</details>

<details>
<summary><b>♻️ Which duplicate copies are ticked</b></summary>

Only loose dresser copies are offered. A copy starts ticked when something else already covers the item: the armoire holds it, a dyed copy or an outfit in the dresser has it, or an earlier undyed copy stays. A dyed copy is never ticked by default.

The game refuses to take out a unique item when you already hold one. The scan sees that: such a copy has no tick, and its row says where you carry the other one. If you tick it anyway, the batch leaves that copy in the dresser, logs it, and carries on.
</details>

<details>
<summary><b>🗑️ Discarding copies the armoire already holds</b></summary>

The armoire keeps one of each item forever, so a second copy in your bags only takes up space. In the **Duplicates** tab, each plain carried copy of such an item has a red tick, and a red **Discard copies** button appears beside the batch. It runs with the dresser and the armoire closed, and does what you would do by hand: the item's menu, *Discard*, then **Yes** on the game's confirmation. A copy with materia, a dye or a cast glamour is listed with what it would lose, but only you can tick it. The game opens an item's menu only from the Inventory window, so the plugin opens that window when it is closed, and closes it again after the batch.

**A discard is permanent.** So a copy is discarded only when all of this holds, checked again while the batch runs:

- The game itself shows the item in the armoire at that moment. If the game has not loaded the armoire in this session, the batch opens it once first.
- The bag slot still holds the copy the scan saw: same item, dyes, materia, glamour and quality. This is checked once more right before **Yes**.
- The open item menu is the one of that bag slot.
- The Grand Company could not take it in an Expert Delivery. Any gear with a vendor sell value is kept for that, whatever its icon colour, and its row says so. That is wider than the game's own rule on purpose: it can only keep more, never less.
- No gear set uses the item, and it is not on your keep list.
- The game's confirmation asks to discard that very item. Anything else is answered **No** and the run halts.

For a unique or untradable item the game adds a tick box to that confirmation, *Discard unique/untradable item.*, and keeps **Yes** disabled until the box has a tick. Most items the armoire holds are of this kind. The preview says how many of the copies are, and the batch sets the tick for each, after the checks above, before it presses **Yes**. If **Yes** stays disabled, the confirmation is answered **No** and the run halts.

A copy that fails a guard stays in your inventory, and the log says why. Copies inside an outfit, on a retainer or in the saddlebag are never offered. What is left to discard is gear with no sell value, which is mostly job gear the Calamity Salvager sells back.

On the English client the guard looks for the word *discard* in the confirmation. On any other client it looks the question up in the game's own text table and reads the confirmation by the fixed words of that language, and the menu entry is found the same way. When the table has no such text, the preview says so and nothing is discarded. The log's **Text check** line shows what the table gave. None of this is tested on a client that is not English.
</details>

<details>
<summary><b>💎 Materia retrieval and its risk</b></summary>

The armoire removes melded materia from anything stored in it. When a ticked item in **Inventory → Armoire** has materia, a **Retrieve materia** button appears beside the batch. It runs with the dresser and the armoire closed, and does what you would do by hand: the item's menu, *Retrieve Materia*, then **Begin** in the game's Materia Retrieval window, once for each materia. The plugin opens the Inventory window for this when it is closed.

**The game decides each retrieval, and a failure destroys that materia.** The success rate depends on the materia; the game showed 40% for a grade XII. The log records the materia and the game's success rate before each attempt, then whether it reached your bags or was lost.

The menu entry is found by its text. On a client that is not English the plugin looks the text up in the game's own text table; that lookup is not tested.
</details>

<details>
<summary><b>⌨️ Commands and settings</b></summary>

| Command | What it does |
|---|---|
| `/arr` | Opens or closes the main window. |
| `/arr config` | Opens or closes the settings. |
| `/arr collection` | Opens or closes the outfit collection. |
| `/arr stop` | Halts a run at once. |
| `/arr resume` | Clears the halt. |
| `/arr probe` | Starts or stops a read-only recording of the game's windows (see [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)). |

The settings window has these parts:

- **Limits** — **Free bag slots**, **Free Armoury Chest slots**, and **Glamour prisms to keep**.
- **Keep list** — the items you locked, each with a button that takes it off the list.
- **Pace** — the **Shortest** and **Longest wait between moves**, from one to five seconds.
- **Stop** — a **Stop hotkey** that halts a run from the keyboard, even with the plugin's windows closed.
- **Interface** — **Use the plugin theme**, **Show a summary after each run**, **Show owned state on item tooltips**, **Save the log after a problem**, **Show what's new after an update**, the **Accent colour**, and a **Custom colour**. With the theme off, the windows use Dalamud's own styling and **STOP** stays red.

After an update, a **What's new** window says what changed, one time, when you open the main window. The **About** tab's **What's new** button opens it again.

**Tooltip line.** The game's item tooltip gets one line for an item the armoire can hold, or that is a piece of an outfit set: *in the armoire* (green), *owned* with the place (blue), or *not owned* (amber). It shows wherever the game shows the tooltip, so also for an item you do not carry: in a shop, on the market board, in the Item Search List, on a chat link. The places are the armoire, the Glamour Dresser and its outfits, your bags, the Armoury Chest, the saddlebag and your retainers, each as the plugin last saw it.

Limits and pace are locked while a run is going.
</details>

---

## 🧪 Development

Building, tests, the probe and keeping up with the original plugin are described in **[docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)**.

## 🙏 Credits

- [A Realm Reorganized](https://github.com/Nepharyas/a_realm_reorganized) by Nepharyas — the plugin this is forked from: the scan, the set and duplicate detection, and the in-game highlights
- [AutoTataru](https://xiv.eternalpose.io/) — the theme and the task engine design
- [Dalamud](https://github.com/goatcorp/Dalamud) — the plugin framework
- [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs) — the game's data structures and functions
- [KamiToolKit](https://github.com/MidoriKami/KamiToolKit) — the in-game highlight nodes

## ☕ Support

If A Realm Reorganized+ saves you an evening of dragging gear between windows, you can support its development:

[![Support me on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/looneth)

## 📄 License

[AGPL-3.0](LICENSE)

## 📜 Changelog

<details>
<summary><b>Every version, newest first</b></summary>

- **1.2.2** — Item icons and the large icons of empty lists are sharp now.
- **1.2.1** — The large numbers in the run summary and the name on the About tab are sharp now.
- **1.2.0** — Every move checks the exact copy again right before it is confirmed, items in a gear set stay in the dresser, valuable copies are never discarded by Tidy all, each character has its own data, and the windows have a new look.
- **1.1.0** — A keep list that locks items out of every batch, a discard that opens the Inventory window itself and sets the game's tick for unique or untradable items, a log file after a run with a problem, and a What's new window after an update.
- **1.0.0** — The first version of the fork: batches that move gear between the dresser, the armoire and your bags on one approval, a Tidy all plan, outfits, a guarded discard of spare copies, and a Collection window.

</details>
