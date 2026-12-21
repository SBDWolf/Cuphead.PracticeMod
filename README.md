# Cuphead.DebugMod
![screenshot](Screenshots/preview1.png)
![screenshot](Screenshots/preview2.png)
Cuphead.DebugMod is a [BepInEx](https://github.com/BepInEx/BepInEx) plugin for practicing [Cuphead](https://store.steampowered.com/app/268910/Cuphead/), ported from the [Cuphead Speedruning discord](https://discord.gg/2BcMwEd)'s DebugMod and fixed some minor bugs, thanks to the original authors.

The original DebugMod is implemented by modifying Assembly-CSharp.dll,
which does not work with different versions and is not easy to maintain.
Porting to BepInEx avoids modifying the game files,
and benefits from the built-in config manager it is easy to change hotkeys and settings via the GUI

## Features
* Level Selector
* Quick Retry
* Info HUD
* Show Hitboxes
* Mute in Background
* Run in Background
* Tweak Game Speed
* Camera Zoom in/out
* etc...

## In-game RNG, stage loader, Equipment, and Globals menu
Press `F7` to open the in-game RNG menu built on uGUI.

* **Search** has focus when the menu opens. Type a stage, setting, option, form name, item, or shortcut. Combine terms such as `cala p1 fish` or `king dice hp`. Use Up/Down and Enter to open a result, or click a difficulty to jump directly to that version of the setting. If a fight has multiple forms, select the form to inspect. Click **Back to results** or press Ctrl+F to resume your search. Esc clears the query, then closes the menu.
* **Load Stage** in search uses the highlighted difficulty and the stage's current load options. Hover to preview them. Use the All/Simple/Regular/Expert filter to narrow matches and choose the load difficulty. With All selected, search prefers your current difficulty, then Regular, Expert, and Simple in that order. Opening a result with Enter only navigates.
* To name a pattern form, click its name or **Rename** and type a description such as `Ghosts then yellow fish`. Press Enter, click **Done**, or click outside the field to save. Escape cancels the edit. Blank names keep the previous name. You can search for the new name while Pattern Forms is enabled.
* The sidebar groups stages into collapsible **Isle 1**, **Isle 2**, **Isle 3**, **Hell**, **DLC**, and **Others** sections. Every page supports **Load Stage**, including load-only pages for **Treetop Trouble**, **Funhouse Frazzle**, **Rugged Ridge**, **Perilous Piers**, **Mausoleum I/II/III**, **Demon and Angel**, the Chess bosses, Tutorials, shops, overworld maps, **Elder Kettle's House**, **Die House**, and **King of Games' Castle**. Pages without RNG controls show an empty-state note until controls are added.
* **Others** contains dedicated fixed-bar controls for **Scoreboard** and **Die House**. Scoreboard supports Boss/Run & Gun variants, integer Time/HP/Parries/Super/Coin values, selectable difficulty, and New Best; its goal time is fixed at 120 seconds. Die House supports Isle 1/Isle 2 and Blocked/Open passage, defaulting to Isle 1 and Open. These options are F7-load-only and are not part of Pattern Forms.
* King Dice has ten pages: **King Dice**, then **Tipsy Troop**, **Chips Bettigan**, **Mr. Wheezy**, **Pip and Dot**, **Hopus Pocus**, **Phear Lap**, **Pirouletta**, **Mangosteen**, and **Mr. Chimes**. DicePalace pages provide compact starting **HP** (`1–9`) and **Super Meter** (`0–50`, two decimals) tickers immediately left of Load Stage; each page keeps its own HP/Super selections, and Quick Restart reloads the current King Dice/miniboss scene with that state. Normal in-game retry still returns minibosses to the board. The main King Dice page also has a **Spot** cycler for the fifteen board positions.
* Run 'n gun stages, the three Mausoleum variants, Demon and Angel, the Chess bosses, Tutorials, Die House, Elder Kettle's House, King of Games' Castle, shops, and overworld maps have fixed or irrelevant difficulty. Their difficulty tabs stay in place but are uniformly dimmed and non-interactive. The last difficulty selected on a flexible stage is preserved when returning from one of these pages. Mausoleum I/II/III temporarily select the corresponding Isle during loading, then restore the player's actual current map; normal map-based Mausoleum loading is unchanged.
* **Globals**, **Equipment**, and **Controls** sit above Stages in the sidebar. Globals contains the mod's non-hotkey settings: general behavior, gameplay toggles, Fast Forward, Info HUD fields, Level Select options, DLC relic selection, and Savestates. **Pause Game While Menu Is Open** freezes `Time.timeScale` while F7 is open and restores the previous speed afterward. All mod hotkeys are suppressed while the menu is open except F7/Escape for closing it. **Loop Last Scene** reloads the current scene whenever normal gameplay attempts to transition elsewhere, preserving the original transition and delay; F7 and legacy debug stage loads bypass it. These settings save automatically to the existing BepInEx config.
* **Controls** edits the existing BepInEx shortcuts. Click a bind, hold the desired keys or controller buttons together, then release to save. Keep keyboard and controller inputs separate. Escape cancels capture. **Clear** unbinds an action and **Default** restores its original shortcut. Blue means unbound. Red warns of a duplicate, which you can keep. The shortcut for opening the menu itself stays in BepInEx ConfigurationManager (F1).
* **Equipment** edits Weapon 1, Weapon 2, Super, and Charm independently for **Player 1** or **Player 2** using the game's valid equipment icons. Each slot includes **None**, and changes save to the current save file. This page always uses the valid equipment catalog; **Show Unused Levels / Items** only affects the legacy level-select menu.
* Pattern spots are shown as expandable cards: **random by default, or one forced value** — the UI only offers values the vanilla game can roll, so configured fights stay 100% faithful to what can happen unmodified. Sally Stage Play's phase-2 **Overall Pattern** is a per-difficulty StartPool over the exact starting positions in her Umbrella/Jump/Teleport cycle; the window attackers remain independent.
* **Randomness kinds, told apart by a colored badge** in each card's top right corner (hover it for a tooltip): skip-to-start badges mark lists whose *start position* is rolled once (forcing one value picks where the fixed cycle begins), refresh-arrow badges mark *cycle starts re-rolled on every round* of the attack (each round plays the cycle from the new position), die badges mark spots the game *re-rolls independently on every attack*, gem badges mark one-off decisions, the stacked-list badge marks compound spots where the game picks **one attack order per fight and then walks it** — the pitchfork card pins that order and, once one is selected, which attack comes first inside it (switching to an order without the pinned attack resets it to random), the padlock badge marks lists the game can only start from part of (the rest is grayed out), and the die-over-list badge marks per-pass pattern picks that are paired with a once-per-fight walked index (the candy corn's turns).
* **Per-attack spots** use a dedicated editor instead of the radio list: a cycler with flanking arrows plus a separate **Random** checkbox (random is never part of the cycle), option pips under every value, and plan steps below — the `+` button appends further steps played in order on each occurrence, every step can itself be marked random again, and the **Repeat?** checkbox on the last entry makes that value repeat forever (the classic constant pin) instead of handing back to natural randomness. Ordered cyclic lists (start positions) do not get plans.
* **Numeric delays** (clap/spider/ring delays, ...) are expandable cards too: the first value and every sequence step carry the same Random checkbox, the **Repeat?** flag marks the last entry, and the spot only counts as active while at least one value in the list is not random. Numeric boxes and the Missing Platforms paste field show a caret and support arrow keys, Home/End, Delete, and click-to-position editing.
* On any stage page, check **Pattern Forms** beside the profile selector in the F7 header to enable forms-only editing. With this enabled, every spot is then edited inside named bundles covering the whole fight (phases are subdivisions inside a form), weighed per fight and difficulty with the slider system, and can be enabled/disabled per form without deleting. Each fight draws one form (weighted) and that form is authoritative: its pins apply throughout and its unpinned spots are naturally random — simple-mode pins never leak into a drawn form's fight. With the toggle off, forms are hidden, do not apply, and every pattern spot is simply random-or-pinned.
* Options and labels are read live from the game's own `LevelProperties` data (or the scene, for Forest Follies and Funfair Fever spawner strings), so they can never drift from the version you are playing.
* Funfair Fever's balloon controls select the starting entry of each spawner's fixed delay, height, and color cycles. v1.0/v1.1 expose separate **Trampoline Tent Balloons** and **Fairground Balloons** groups; v1.2/v1.3 expose only **Trampoline Tent Balloons**.
* Profiles: **Vanilla**, **Perfect RNG (1.1+ Any%)** and an editable **Custom** profile, stored in `BepInEx/config/Cuphead.DebugMod/rng_profiles.cfg` (a missing line always means vanilla).
* **The Root Pack → Carrot Position** sets how far from center each homing carrot spawns. Plan steps advance once per carrot across rounds. Sides alternate automatically. Use **Carrots Per Round** to make the round boundaries predictable.
* **Hilda Berg → Minion Spawn Position** picks the first height in each phase's repeating sequence. Smaller numbers are closer to the top. A pair such as **50 + 250** spawns together. Horizontal stopping positions stay random.
* **Beppi the Clown → Phase 2** lets you choose where the dog spawn, delay and type patterns begin. Pipes listed together spawn at the same time. Each dog advances the type pattern in listed order, and each group uses one delay before the next spawn.
* **Beppi the Clown → Phases 2–4** lets you set the coaster's initial delay and plan repeat delays on Regular and Expert. Delays end when the train starts in the background. The previous phase's train can still finish its pass. Phase 4 waits for the carousel intro and has a fixed initial delay on Expert.
* **Werner Werman → Phase 2** lets you pick a shared bottlecap set and choose each wall's first cap in attack order. Full Wall Attack Delay controls when the game checks the player's side. That wall waits for any moving caps to finish, attacks, then resumes its cycle.
* **Werner Werman → Phase 3** lets you choose the first cat attack and falling tile direction, then plan ghost spawn orders, height offsets, firing orders and delays. Expert uses FL (Far Left), L (Left), R (Right) and FR (Far Right). Each firing step covers one shuffled round. Unavailable ghosts skip their turns. Every attack is pink on Regular and every second attack is pink on Expert.
* **Glumstone the Giant** has three Phase 1 Cauldron controls. Pick the first height row and later attacks advance through the rows in order. Choose where each attack begins in the **Normal** and **Parry** list. Shots follow the list downward and wrap to the top. Set horizontal spawn offsets from −15 to +14 per shot, continuing across attacks.
* In **Glumstone Phase 2**, choose the starting positions in the gnome spawn, parry, jump height and delay cycles. If a gnome hasn't returned to its slot, the game tries the next position one frame later without advancing the other three cycles.
* **Pip and Dot** lets you choose the first attack and independent starting positions for diamond angle, direction and parry patterns. Bird attacks leave the diamond cycles unchanged. Each attack type has one recovery delay for the whole fight. Simple has a fixed diamond delay, and version 1.0 has no Simple controls for this fight.
* **Djimmi the Great → Phase 4 → Puppet Shot Pattern** picks the first row in the puppet's firing cycle. For example, **3, 5** means three shots, an extra pause, then five shots. Identical rows can lead to different patterns on the next attack.
* **Rumor Honeybottoms → Phase 1 → Police Bee Attack Delay** controls how long the guard moves before each bomb attack. Each plan step sets one movement duration in seconds. Turns and hit pauses can change where he stops.
* RNG controls are available for the migrated boss pages; Glumstone The Giant, Esther Winchester, Mortimer Freeze, The Howling Aces, The Moonshine Mob and Chef Saltbaker are wired for the 1.3+ build only (DLC stages).

## Savestates
Ten in-memory savestate slots, usable mid-fight in boss and Run & Gun levels. Hotkeys (rebindable under **F7 → Controls → Savestates**):

- `F8` / `F9` - decrement / increment the active slot (1-10).
- `F10` - **Save State**: captures the full live game state (every scene object's fields and Unity-side properties, the RNG stream, all coroutine positions, audio, and the mod's own session state) at a frame boundary.
- `F11` - **Load State**: restores the captured world in place and continues exactly from that moment: same RNG stream, same coroutine cursors, same timers, same in-flight effects.

Semantics and caveats:

- Savestates live in memory for the current session and are **invalidated by any scene change** (including Quick Restart and normal retry). Loading works any time while still in the captured scene: mid-fight, right after dying (before retrying), and after a boss knockout / Run & Gun bravo - up to the moment the fade-out begins. Loading in those end-of-level windows also rewrites the save file with the restored pre-KO/pre-death state (the KO/death already persisted its own data); the KO sting and death music are not rewound.
- Saving requires a live, running world: saving is blocked while the game is paused or time-frozen (pauses, hitstop freezes, 0% slow-mo), since a frozen capture would restore into a stuck world. Loading stays available mid-fight and in the end-of-level windows described above.
- While a savestate is armed, the mod defers object destruction (objects park instead of dying) so the captured world can be rebuilt on load. Armed play may behave slightly differently from vanilla in edge cases (destroyed-object checks never fire); `Quick Restart` or leaving the level unarms immediately.
- **Re-randomize Hotdog RNG** (off by default, under **Globals → Savestates**): when enabled, loading a savestate in Funfair Fever re-rolls the hotdog's four controlled cycle starts (condiment height, type, side, and shot delay) the way a fresh level start does, so saving before engaging the hotdog and reloading then yields new luck instead of replaying the captured sequence. RNG-profile pins still apply, and the re-roll never touches the game's RNG stream, so every later load of the same slot can land on different hotdog luck.
- Best-effort areas: in-flight animator crossfades driven from the controller asset (code-issued crossfades and pending triggers are restored), particle visuals, and `Time.frameCount`-based cosmetics.
## How to use
1. [Download](https://github.com/DemoJameson/Cuphead.DebugMod/releases) the zip then unzip all files into the game folder (the folder where Cuphead.exe/Cuphead.app is located).
2. (Windows) Run `Cuphead.exe` start the game with plugin. Run `Cuphead_Vanilla.bat` start the game without plugin.
3. (macOS) Launch `Terminal`, run `chmod +x run_bepinex.sh` (only once), then run `./run_bepinex.sh` start the game with plugin.
4. Press **F7** for Controls, RNG settings, Equipment, and Globals. Use **F1** to change the menu shortcut.
5. (Windows) If the game seemingly launches without the plugin active, try downloading [this](https://github.com/DemoJameson/Cuphead.DebugMod/blob/master/Misc/steam_appid.txt) text file, place it in the same directory where Cuphead.exe is located, then try starting the game again.

## Credits
* [BepInEx](https://github.com/BepInEx/BepInEx)
* [BepInEx.ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager)
* [BepInEx.ScriptEngine](https://github.com/BepInEx/BepInEx.Debug#scriptengine)
* [BepInEx.NStrip](https://github.com/BepInEx/NStrip)
* [UnityExplorer](https://github.com/sinai-dev/UnityExplorer)
