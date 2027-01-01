# Cuphead.PracticeMod
![screenshot](Screenshots/preview1.png)
![screenshot](Screenshots/preview2.png)
Cuphead.PracticeMod is a [BepInEx](https://github.com/BepInEx/BepInEx) plugin for practicing [Cuphead](https://store.steampowered.com/app/268910/Cuphead/), ported from the [Cuphead Speedruning discord](https://discord.gg/2BcMwEd)'s DebugMod and fixed some minor bugs, thanks to the original authors.

The original DebugMod is implemented by modifying Assembly-CSharp.dll,
which does not work with different versions and is not easy to maintain.
Porting to BepInEx avoids modifying the game files,
and benefits from the built-in config manager it is easy to change hotkeys and settings via the GUI

## Features
* Level Selector
* Quick Retry
* **Lobber EX Crit** (F7 → Globals) controls the extra explosion when a shot hits an enemy and a floor together. Always gives one extra explosion per shot, Never gives none, and Random follows vanilla collision order. All three preserve overlapping floors and the double floor explosions in v1.0 and v1.1.
* Info HUD
  * **Mausoleum Victory Skip Feedback** (F7 → Globals → Info HUD, off by default) shows the chosen delay for each spawn group in all three waves. At the final spawn of each wave it counts down to the next ghost check, including ghost-specific waits, at an estimated 60 FPS. A separate line reports extra checks and their cost in active frames for 1.5 seconds, so the next wave's first delay stays visible. On Wave 3, SUCCESS means Victory began during the parry freeze. A miss shows the closer of the previous and upcoming checks in active frames.
  * **Lobber EX multiplier display** (Left Ctrl + J, off at launch, rebindable in F7 → Controls) counts explosions separately for each EX shot, receiver, and physics tick. Meter-only hits (yellow or dark yellow outlines) show no multiplier. Lingering explosions can score again on a replacement sprite. Each count rises from the impact and fades out.
* Show Hitboxes (Left Ctrl + H, off by default)
  * Outlines show the colliders active when the frame is drawn. Physics can run zero or several times between frames. A projectile can disappear on the frame it hits you, or visibly overlap you before the next collision check.
  * **Hitbox Info** (Left Ctrl + G, off by default, rebindable in F7 → Controls) toggles receiver IDs, current HP, and white symbols together. **▲** means contact damage, **+** means a hittable target, **=** means meter-only hits, and **◆** means parryable.
  * The mint HP tag shows current and maximum health (for example, **4.34/7 HP**) for the individual enemy, part, or shared boss pool. Hitboxes without a known HP pool show no HP tag.
  * A turquoise outline with **○** marks a collectible coin. In stages, the yellow dot marks the player's center. The coin is collected when that point is less than 100 game units from the coin. On the map, the outline follows the pickup collider.
  * To change the overlay colors, edit `HitboxColors` near the top of [MenuTheme.cs](Cuphead.PracticeMod/Menu/MenuTheme.cs).
  * Purple targets take hits. Gold targets can build meter without losing HP. Examples include the potato before it starts taking damage, Sally during her phase 2 transition, Hilda during her moon transformation, and Croaks in phase 1. Darker shades indicate contact damage.
  * Receiver colors and IDs follow ordinary shot collisions. Mortimer’s cones are contact hazards in flight and become hittable on landing. A target that rejects only lethal hits stays purple because weaker hits can still damage it. Parryable targets keep their pink outline and use **=** for meter-only hits when symbols are enabled.
  * Baroness’s shotgun pop-up is light gold. Hits can build meter and make her retreat early without reducing the boss HP pool.
  * Dr. Kahl’s hatch drones show remaining projectile contacts (7/7 Hits) in v1.0 and v1.1. A single projectile can register multiple contacts. From v1.2 onward the drones use normal damage (16/16 HP).
  * Bright red marks contact hazards like coins. Dark red with an underlined triangle marks hazards that also block shots, like the closed slot machine and hiding mushrooms in Forest Follies.
  * Gray means the overlay couldn't identify a specific role for the collider. Gray alone doesn't tell you whether touching it is safe.
  * Pink ranges from pale (parry only) to bubblegum (also hittable), rose (also hurts), and dark magenta (both). Read the symbols for the same information without relying on color.
  * These indicators describe the collider and recognized damage rules. Individual attacks can still have special conditions, and meter gain depends on the weapon.
  * Matching IDs share one damage receiver. A single Lobber EX explosion can hit each receiver once. Different receivers can still share HP, and boss-specific rules determine HP loss. IDs reset on scene changes.
* Mute in Background
* Run in Background
* Tweak Game Speed
* Camera Zoom in/out
* **Independent Player Camera (Rugged Ridge OoB Trainer)** (Left Ctrl + C, off by default). Enable it in F7 → Globals → Camera or rebind it in Controls. The normal view stays in place until the player's center goes more than 180 world units beyond any screen edge. The trainer then follows Player 1 (or Player 2 if Player 1 dies) until they return to within 140 units of the screen. The thin yellow outline marks the original viewport. While the trainer is enabled in a level, zoom controls affect only the training view. The game still uses its original camera for movement bounds, spawns and projectile lifetimes. Outside that viewport, backgrounds may end abruptly and inactive objects stay hidden.
* etc...

## In-game RNG, stage loader, Equipment, and Globals menu
Press `F7` to open the in-game RNG menu built on uGUI. Press `F7` or `Esc` again, click the **X**, or click outside the menu window to close it.

* **Show more RNG controls** reveals advanced settings with purple titles on boss pages and in pattern forms. Hidden settings remain active. Search includes all controls and turns this option on when you open an advanced result. The menu remembers your choice.
* To change which controls are advanced, edit [AdvancedRngControls.cs](Cuphead.PracticeMod/Menu/AdvancedRngControls.cs) and rebuild. Find the boss and change the first value on a card's line to `true` for advanced or `false` for always visible. Compound controls share one switch.

* **Search** has focus when the menu opens. Type a stage, setting, option, form name, item, or shortcut. Combine terms such as `cala p1 fish` or `king dice hp`. Use Up/Down and Enter to open a result, or click a difficulty to jump directly to that version of the setting. If a fight has multiple forms, select the form to inspect. Click **Back to results** or press Ctrl+F to resume your search. Esc clears the query, then closes the menu.
* The highlighted difficulty is the one that opens when you select a result. Use the All/Simple/Regular/Expert filter to narrow matches. With All selected, search prefers your current difficulty, then Regular, Expert, and Simple in that order. Use **Load Stage** on the stage page to start the fight.
* To name a pattern form, click its name or **Rename** and type a description such as `Ghosts then yellow fish`. Press Enter, click **Done**, or click outside the field to save. Escape cancels the edit. Blank names keep the previous name. You can search for the new name while Pattern Forms is enabled.
* The sidebar groups stages into collapsible **Isle 1**, **Isle 2**, **Isle 3**, **Hell**, **DLC**, and **Others** sections. Every page supports **Load Stage**, including load-only pages for **Treetop Trouble**, **Funhouse Frazzle**, **Rugged Ridge**, the Chess bosses, Tutorials, shops, overworld maps, **Elder Kettle's House**, **Chef Saltbaker's Bakery** (v1.3+), **Die House**, and **King of Games' Castle**. Pages without RNG controls show an empty-state note until controls are added.
* **Others** contains dedicated fixed-bar controls for **Scoreboard**, **Die House**, **Elder Kettle's House** and **Chef Saltbaker's Bakery** (v1.3+). Scoreboard supports Boss/Run & Gun variants, integer Time/HP/Parries/Super/Coin values, selectable difficulty, and New Best; its goal time is fixed at 120 seconds. Die House supports Isle 1/Isle 2 and Blocked/Open passage, defaulting to Isle 1 and Open. Elder Kettle's House has a Cutscene cycler (Without/With) choosing whether the scene plays the first-time Elder Kettle intro cutscene; it defaults to Without. The bakery's State selector offers With Cutscene (default), Without Cutscene and Trapdoor Open. These options are F7-load-only and are not part of Pattern Forms.
* King Dice has ten pages: **King Dice**, then **Tipsy Troop**, **Chips Bettigan**, **Mr. Wheezy**, **Pip and Dot**, **Hopus Pocus**, **Phear Lap**, **Pirouletta**, **Mangosteen**, and **Mr. Chimes**. DicePalace pages provide compact starting **HP** (`1–9`) and **Super Meter** (`0–50`, two decimals) tickers immediately left of Load Stage; each page keeps its own HP/Super selections, and Quick Restart reloads the current King Dice/miniboss scene with that state. Normal in-game retry still returns minibosses to the board. The main King Dice page also has a **Spot** cycler for the fifteen board positions.
* Run 'n gun stages, the three Mausoleum variants, Angel and Devil, the Chess bosses, Tutorials, Die House, Elder Kettle's House, Chef Saltbaker's Bakery, King of Games' Castle, shops, and overworld maps have fixed or irrelevant difficulty. Their difficulty tabs stay in place but are uniformly dimmed and non-interactive. The last difficulty selected on a flexible stage is preserved when returning from one of these pages. Mausoleum I/II/III temporarily select the corresponding Isle during loading, then restore the player's actual current map; normal map-based Mausoleum loading is unchanged.
* **Fast Forward** (F6 by default) checks the held shortcut continuously across scene changes. Enable **Toggle Fast Forward?** in Globals to switch it on and off with separate presses. **Use More Accurate (But Slower) Fast-Forward)** is off by default. Enable it to preserve attack spacing and speed up frame-based sequences. Above 1x, it temporarily disables VSync and raises the frame cap so each game frame advances by 1/60 second. For example, 5x needs 300 FPS. If your PC cannot keep up, the actual speed will be lower.
* **Globals**, **Equipment**, and **Controls** sit above Stages in the sidebar. Globals contains the mod's non-hotkey settings: general behavior, gameplay toggles, Fast Forward, Info HUD fields, Level Select options, DLC relic selection, and Savestates. **Pause Game While Menu Is Open** freezes `Time.timeScale` while F7 is open and restores the previous speed afterward. All mod hotkeys are suppressed while the menu is open except F7/Escape for closing it. **Loop Last Scene** reloads the current scene whenever normal gameplay attempts to transition elsewhere, preserving the original transition and delay; F7 and legacy debug stage loads bypass it, and the title and file select screens are never looped (so Skip Title Screen and loading a save file reach their destination). These settings save automatically to the existing BepInEx config.
* **Controls** edits the existing BepInEx shortcuts. Click a bind, hold the desired keys or controller buttons together, then release to save. Keep keyboard and controller inputs separate. Escape cancels capture. **Clear** unbinds an action and **Default** restores its original shortcut. Blue means unbound. Red warns of a duplicate, which you can keep. The shortcut for opening the menu itself stays in BepInEx ConfigurationManager (F1).
* Using **Load Stage** from file select starts a temporary practice save with 200% completion (300% with the DLC), all equipment including plane bombs for both players, and completed quests. It stays active across retries and stage changes. Returning to the title or file select discards it. Practice progress does not write to your slots or award achievements.
* **Equipment** edits Weapon 1, Weapon 2, Super, and Charm independently for **Player 1** or **Player 2** using the game's valid equipment icons. Each slot includes **None**. The mod remembers both players' practice equipment between launches, including changes made at file select or in the practice map's equip menu. After you select a real file, changes save to that file as usual. **Show Unused Levels / Items** only affects the legacy level-select menu.
* Pattern spots are shown as expandable cards: **random by default, or one forced value** — the UI only offers values the vanilla game can roll, so configured fights stay 100% faithful to what can happen unmodified. Sally Stage Play's phase-2 **Overall Pattern** is a per-difficulty StartPool over the exact starting positions in her Umbrella/Jump/Teleport cycle; the window attackers remain independent.
* **Randomness kinds, told apart by a colored badge** in each card's top right corner (hover it for a tooltip): skip-to-start badges mark lists whose *start position* is rolled once (forcing one value picks where the fixed cycle begins), refresh-arrow badges mark *cycle starts re-rolled on every round* of the attack (each round plays the cycle from the new position), die badges mark spots the game *re-rolls independently on every attack*, gem badges mark one-off decisions, the stacked-list badge marks compound spots where the game picks **one attack order per fight and then walks it** — the pitchfork card pins that order and, once one is selected, which attack comes first inside it (switching to an order without the pinned attack resets it to random), the padlock badge marks lists the game can only start from part of (the rest is grayed out), and the die-over-list badge marks per-pass pattern picks that are paired with a once-per-fight walked index (the candy corn's turns).
* **Per-attack spots** use a dedicated editor instead of the radio list: a cycler with flanking arrows plus a separate **Random** checkbox (random is never part of the cycle), option pips under every value, and plan steps below — the `+` button appends further steps played in order on each occurrence, every step can itself be marked random again, and the **Repeat?** checkbox on the last entry makes that value repeat forever (the classic constant pin) instead of handing back to natural randomness. Ordered cyclic lists (start positions) do not get plans.
* **Numeric delays** (clap/spider/ring delays, ...) are expandable cards too: the first value and every sequence step carry the same Random checkbox, the **Repeat?** flag marks the last entry, and the spot only counts as active while at least one value in the list is not random. A value that is set to Random can be pinned directly by clicking or dragging its slider, stepping its arrows, or typing into its box (Escape cancels without pinning). Numeric boxes and the Missing Platforms paste field show a caret and support arrow keys, Home/End, Delete, and click-to-position editing.
* On any stage page, check **Pattern Forms** beside the profile selector in the F7 header to enable forms-only editing. With this enabled, every spot is then edited inside named bundles covering the whole fight (phases are subdivisions inside a form), weighed per fight and difficulty with the slider system, and can be enabled/disabled per form without deleting. Each fight draws one form (weighted) and that form is authoritative: its pins apply throughout and its unpinned spots are naturally random — simple-mode pins never leak into a drawn form's fight. With the toggle off, forms are hidden, do not apply, and every pattern spot is simply random-or-pinned.
* Options and labels are read live from the game's own `LevelProperties` data (or the scene, for Forest Follies, Funfair Fever and Perilous Piers spawner strings), so they can never drift from the version you are playing.
* Funfair Fever's balloon controls select the starting entry of each spawner's fixed delay, height, and color cycles. v1.0/v1.1 expose separate **Trampoline Tent Balloons** and **Fairground Balloons** groups; v1.2/v1.3 expose only **Trampoline Tent Balloons**.
* **Perilous Piers** has three independent shrimp cycles. Select the first spawn offset from camera center, parry type and delay after the first spawn. Each shrimp advances all three cycles by one row. Enable **Show more RNG controls** to plan leftward and upward launch speeds for individual shrimp.
* Profiles: **Vanilla**, **Perfect RNG (1.1+ Any%)** and an editable **Custom** profile, stored in `BepInEx/config/Cuphead.PracticeMod/rng_profiles.cfg` (a missing line always means vanilla).
* **The Root Pack → Carrot Position** sets how far from center each homing carrot spawns. Plan steps advance once per carrot across rounds. Sides alternate automatically. Use **Carrots Per Round** to make the round boundaries predictable.
* **Hilda Berg → Minion Spawn Position** picks the first height in each phase's repeating sequence. Smaller numbers are closer to the top. A pair such as **50 + 250** spawns together. Horizontal stopping positions stay random.
* **Beppi the Clown → Phase 2** lets you choose where the dog spawn, delay and type patterns begin. Pipes listed together spawn at the same time. Each dog advances the type pattern in listed order, and each group uses one delay before the next spawn.
* **Beppi the Clown → Phases 2–4** lets you set the coaster's initial delay and plan repeat delays on Regular and Expert. Delays end when the train starts in the background. The previous phase's train can still finish its pass. Phase 4 waits for the carousel intro and has a fixed initial delay on Expert.
* **Werner Werman → Phase 2** lets you pick a shared bottlecap set and choose each wall's first cap in attack order. Full Wall Attack Delay controls when the game checks the player's side. That wall waits for any moving caps to finish, attacks, then resumes its cycle.
* **Werner Werman → Phase 3** lets you choose the first cat attack and falling tile direction, then plan ghost spawn orders, height offsets, firing orders and delays. Expert uses FL (Far Left), L (Left), R (Right) and FR (Far Right). Each firing step covers one shuffled round. Unavailable ghosts skip their turns. Every attack is pink on Regular and every second attack is pink on Expert.
* **Chef Saltbaker** has Phase 1 ingredient trajectories, positions and delays. The first attack after the table skips strawberries and repeats of the table attack. Sugarcube Trajectory selects the first visible cube.
* In **Saltbaker Phase 2**, choose the starting shaker, firing direction, shared parry sequence, mint leaf count and wave offset. Inactive shakers skip their turn. Canceling a shot during its warning still uses its parry entry.
* **Saltbaker Phase 3** has separate saw and bounce directions. In Phase 4, choose platform positions and spacing together, platform sizes, transition sides and heart bounce angles. The first second forces platforms to the edges while the position cycle advances.
* **Mortimer Freeze** lets you choose Phase 1 recovery, cone movement, card counts and parries. The Yeti has Fridge ice cube patterns and, on Regular and Expert, ice pillar offsets. Simple gets a separate Phase 3 Dash and Jump cycle.
* **Ice cream bats** appear in Phase 2 on Regular and Expert and Phase 3 on Simple. Set their parry cycle, swoop patterns and launch speed and angle. **Bat Attack Delay** starts with the gap after the first swoop. Each batch resets the timer to 2 seconds on Simple and Regular or 1.5 seconds on Expert while keeping the cycle position.
* **Mortimer’s snowflake phase** has starting side, platform rotation, Switch orientation, bucket targets and parries, initial eye beam delay and shard angles on Regular and Expert.
* **Glumstone the Giant** has three Phase 1 Cauldron controls. Pick the first height row and later attacks advance through the rows in order. Choose where each attack begins in the **Normal** and **Parry** list. Shots follow the list downward and wrap to the top. Set horizontal spawn offsets from −15 to +14 per shot, continuing across attacks.
* **Geese Spawn Pattern** selects the first goose in Glumstone’s 25-entry cycle. Each row shows type, height and delay. Normal and Small geese can hit you. Background and Foreground geese are harmless but still count toward the timing. The cycle continues across attacks.
* **Glumstone Phase 1** also lets you set climbing and ground gnome spawn positions and delays, plus ground spike recovery. Each ground position keeps its own shot cycle across gnome deaths and, on Simple, its own parry cycle. Climber rows show the platform followed by the side climbed.
* In **Glumstone Phase 2**, choose the starting positions in the gnome spawn, parry, jump height and delay cycles. If a gnome hasn't returned to its slot, the game tries the next position one frame later without advancing the other three cycles.
* **Glumstone Phase 3** on Regular and Expert lets you choose the boss’s initial movement direction, scuba gnome starting side, platform targeting order, platforms before the bell, shot delay, platform recovery delay, dart speed, dart parries and scuba spawn delay. Phase 2 and 3 cycles use continuous lists. Pick the first entry and the game follows the list in order, wrapping to the top.
* **Pip and Dot** lets you choose the first attack and independent starting positions for diamond angle, direction and parry patterns. Bird attacks leave the diamond cycles unchanged. Each attack type has one recovery delay for the whole fight. Simple has a fixed diamond delay, and version 1.0 has no Simple controls for this fight.
* **Djimmi the Great → Phase 4 → Puppet Shot Pattern** picks the first row in the puppet's firing cycle. For example, **3, 5** means three shots, an extra pause, then five shots. Identical rows can lead to different patterns on the next attack.
* **Rumor Honeybottoms → Phase 1 → Police Bee Attack Delay** controls how long the guard moves before each bomb attack. Each plan step sets one movement duration in seconds. Turns and hit pauses can change where he stops.
* **Dr. Kahl's Robot → Final Phase** has separate plans for **Gem Attack Duration** (8–12 seconds) and **Gem Attack Delay** (1–2 seconds) on Regular and Expert. The first delay starts when the first gem stops firing. The next gem's windup adds time to the visible gap.
* Mausoleums I, II and III have separate wave controls for ghost types, positions and delays. Select the first entry in the full cycle, including repeated positions. Wave 1 of Mausoleum I always uses Regular ghosts. `2x` means consecutive ghosts from one position and `+` means simultaneous spawns. Enable **Show more RNG controls** for circling directions and both Big Ghost split offsets where applicable.
* **Angel and Devil** shares one **Attacks Before Beam** cycle. The left side requests the first attack. Each side keeps its own projectile count, parry and angle cycles when you turn around. Count advances per volley, while parry and angle advance per shot. **Projectile Delay** applies to a whole volley. Enable **Show more RNG controls** for angle patterns, recovery delays and beam speeds.
* Glumstone The Giant, Esther Winchester, Mortimer Freeze, The Howling Aces, The Moonshine Mob, Chef Saltbaker and Angel and Devil are wired for the 1.3+ build only (DLC stages).

## Savestates
Each boss, Run & Gun, tutorial, Elder Kettle's House, Chef Saltbaker's Bakery, Die House and King of Games' Castle has 100 independent slots. The two Die Houses use separate folders, `DiceGate_Isle1` and `DiceGate_Isle2`. Overworld maps and shops are excluded.

Entering or restarting a stage silently selects slot 1 without clearing any saved states. Rebind the shortcuts under **F7 → Controls → Savestates**.

- `F8` / `F9` - cycle through slots 1–100. The selected slot appears briefly in the bottom left with `(Free)` next to its number if empty.
- `Ctrl+F8` / `Ctrl+F9` - jump back or forward 10 slots, wrapping around at either end. Rebind **Back 10 Slots** and **Forward 10 Slots** under **F7 → Controls → Savestates**.
- Hold any slot shortcut for 0.4 seconds to start repeating every 0.05 seconds. Release the shortcut to stop.
- **Optional slot names** — Rename a disk file such as `Slot003.state` to `Dragon Attack__Slot003.state`. Use two underscores before the slot and actual spaces between words. Underscores within the name stay literal. The name appears when selecting or loading the slot. Long names are shortened only on screen. Saving over it on disk resets the filename to `Slot003.state`. Keep only one file per slot in each level folder. Duplicate files block disk saves and loads for that slot until you move or rename the extra file.
- `F10` - **Save State**: captures the full live game state (every scene object's fields and Unity-side properties, the RNG stream, all coroutine positions, audio, and the mod's own session state) at a frame boundary.
- `F11` - **Load State** restores the selected slot for the current level only. Neither shortcut changes stages.
- Both shortcuts work from the main Esc/Start pause menu once it has finished opening, and while paused with the mod's frame advance controls. Restoring a paused save returns to the same pause mode. Restoring a running save resumes gameplay even if you load it while paused. Pause submenus and temporary freezes such as supers remain excluded.
- You can save and load during the level intro before gameplay starts. Once the level has initialized, requests made during the opening fade run on the first frame after the scene loader finishes.
- In the tutorials, houses, bakery and King's Castle you can save and load during conversations, including at a choice. Loading a pre-conversation slot exits the conversation. Restored dialogue flags last for the practice scene and are kept out of profile saves.

Semantics and caveats:

- **F7 → Globals → Savestates → Make Savestates Persist across Scene Changes** defaults to off for faster, scene-only saves. Enable it before saving to keep a state across retries and stage changes. Turning it off also unchecks and grays out **Save Savestates to Disk**.
- Slots survive retries and stage changes. Return to the saved level with the same difficulty and player count before loading. All difficulties share that level's 100 slots. The first load after re-entering reconstructs the saved objects. Subsequent loads use the fast in-place restore. Reconstruction is experimental. Complex transitions and dynamically spawned objects may differ from the original capture.
- **F7 → Globals → Savestates → Save Savestates to Disk** is off by default. Enable it before saving to write compressed files under `Savestates/<level>/Slot001.state` through `Slot100.state` in the Cuphead folder. The folder uses the game's level ID, such as `Veggies` for The Root Pack. Enable it when loading files after a restart. Turning it off leaves existing files untouched. Older unpadded filenames such as `Slot1.state` still load and switch to three digits when overwritten.
- **Compatibility** — Disk saves require the same Cuphead build. Updates to the mod can reuse them when the format, saved field layouts, callbacks and active mod coroutines remain compatible. Files made before this compatibility check was introduced (CPM1) must be recreated.
- **Sharing disk savestates**
  1. **Sender** — Save to disk with F10 and send only the level's `.state` file. It includes your public signing key. Keep `savestate.private` and any old `savestate.key` private. Use **F7 → Globals → Savestates → Show Fingerprint → Copy Fingerprint** to share your public fingerprint with the recipient.
  2. **Recipient** — With Cuphead closed, put the file in the corresponding `Savestates/<level>/` folder. You can rename it to a free slot from `Slot001.state` to `Slot100.state`. Enable both persistence and disk saving, enter the same level with the same difficulty and player count, select the slot and press F11.
  3. **First load from a creator** — A malicious savestate may run harmful code. Select **Show Fingerprint** and compare the entire fingerprint with the creator over a trusted channel. Choose **Trust and Load** only if it matches and you trust the person. **Cancel** or Esc closes the prompt without granting trust. After a successful restore, other files signed by the same key load without prompting. To revoke trust, close the game and remove the matching public key from `BepInEx/config/Cuphead.PracticeMod/TrustedSavestateKeys/`. The filename contains the fingerprint without spaces.
- An in-place restore after death or a knockout, before the fade, rewrites the save file with the captured pre-event progression. The KO sting and death music are not rewound. Cross-scene reconstruction leaves the current save profile in place.
- Saving requires a live, running world: saving is blocked while the game is paused or time-frozen (pauses, hitstop freezes, 0% slow-mo), since a frozen capture would restore into a stuck world. Loading stays available mid-fight and in the end-of-level windows described above.
- While a savestate is armed, the mod defers object destruction (objects park instead of dying) so the captured world can be rebuilt on load. Armed play may behave slightly differently from vanilla in edge cases (destroyed-object checks never fire); `Quick Restart` or leaving the level unarms immediately.
- **Re-randomize Hotdog RNG** (off by default, under **Globals → Savestates**): when enabled, loading a savestate in Funfair Fever re-rolls the hotdog's four controlled cycle starts (condiment height, type, side, and shot delay) the way a fresh level start does, so saving before engaging the hotdog and reloading then yields new luck instead of replaying the captured sequence. RNG-profile pins still apply, and the re-roll never touches the game's RNG stream, so every later load of the same slot can land on different hotdog luck.
- **Re-randomize Shrimp RNG (Perilous Piers)** under **Globals** is off by default. When enabled, loading a savestate picks fresh starting rows for the next shrimp and fresh launch speeds for future spawns. Pins and speed plans still apply. Existing shrimp and the wait already in progress are preserved.
- Best-effort areas: in-flight animator crossfades driven from the controller asset (code-issued crossfades and pending triggers are restored), particle visuals, and `Time.frameCount`-based cosmetics.

## Level replay buffer

Recording is optional and off by default. It runs inside `Cuphead.PracticeMod.dll` on Windows and Linux through Proton. macOS still supports the practice mod, but recording is unavailable there.

* Supply a Windows [FFmpeg](https://ffmpeg.org/download.html) build with the `libx264` and `aac` encoders. Put `ffmpeg.exe` beside `Cuphead.exe`. The recorder only checks that folder.
* Install the included `BepInEx/recording` folder for fast Direct3D 11 capture. Update the capture DLL and mod together. The old recorder executable is no longer used.

1. In **F7 → Globals → Recording**, enable **Level Replay Buffer** before entering a stage. Check for **FFmpeg detected**. If FFmpeg was missing, install it and toggle the setting back on.
2. Play the level. Recording begins with the next battle or run 'n gun. Normal wins include the scoreboard. King Dice records the board, minibosses, intervening loads and final fight together. The Gauntlet records all five consecutive pieces together. Retries, loops and stage switches start a fresh attempt. Loading an in-level savestate keeps the recording going.
3. Press **Ctrl+K** to save. On the victory screen or scoreboard the save waits for the transition out, so the entire finish is included. On the death screen it ends and saves the attempt immediately. During a fresh attempt it saves the preceding one. Rebind **Save Last Level Recording** in **F7 → Controls**.
4. Find the MP4 in `Recordings` beside the game, named for the local time of the request, such as `2026-03-04 15-32-04.mp4`. Wait for the save confirmation before closing the game.

The default is native resolution at 60 FPS and 8 Mbps with game audio and the **Veryfast** encoding preset. Settings apply to the next attempt. **Encoding Preset** ranges from Ultrafast to Medium. Moving toward Medium generally improves quality at the same bitrate but uses more CPU. Try Superfast or Ultrafast if the recording stutters.

The mod keeps compressed video and audio in anonymous, page-file-backed memory sections, with a default 1024 MB budget shared by the current and previous attempts and any save in progress. Encoder and capture memory are additional. If the budget runs out, recording stops instead of dropping the beginning. Disabling the feature or exiting discards unsaved buffers.

The video includes visible game menus and overlays. Capture runs in real time, so pauses and slow motion are visible. When capture misses frames, the MP4 holds the previous picture until the next timestamp. This preserves elapsed time and can produce a variable frame rate. Each new attempt starts its own encoder while the previous clip finishes. Check the first saved clip for audio and timing on your system.

Capture is selected automatically.

* **Windows and Proton** use asynchronous Direct3D 11 capture on compatible renderers. Selecting a smaller recording resolution reduces the amount of data sent back from the GPU.
* Resizing the game reopens Direct3D capture and fits the new picture into the original video dimensions. Unsupported configurations use Unity's built-in capture, which can affect frame pacing. Check `BepInEx/LogOutput.log` for `Replay capture`, fallback messages and the number of repeated frames. If the game stutters, try 30 FPS or a lower game resolution.

## How to use
Match the ZIP to your **Cuphead version**. In Steam, use Manage → Browse local files. Start with a working vanilla game and back up any existing mod setup. Install one loader only.

### Windows and Linux via Proton

Extract the **Windows** ZIP for 1.0, 1.1, 1.2 or 1.3+ beside `Cuphead.exe`. Check that `winhttp.dll` and the `BepInEx` directory are directly beside the executable.

* **Windows** — Launch normally. Use `Cuphead_Vanilla.bat` for an unmodded launch.
* **Linux / Steam Deck** — Use Proton and set Steam → Properties → General → Launch Options to the [BepInEx DLL override](https://docs.bepinex.dev/master/articles/advanced/steam_interop.html) below. Launch through Steam.

```sh
WINEDLLOVERRIDES="winhttp.dll=n,b" %command%
```

### Native macOS (1.1, 1.2 and 1.3+)

* **Standalone** — Extract the **macOS** ZIP beside `Cuphead.app`. Keep Steam running. In Terminal, change to the directory containing the app and run the commands below. Use the script for each modded launch. The package includes the [BepInEx 5.4.23.6 universal macOS loader](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6).

```sh
chmod +x ./run_bepinex.sh
./run_bepinex.sh
```

* **GiB or an existing BepInEx 5 setup** — Follow [GiB's instructions](https://github.com/toebeann/gib) on macOS 13 or later. Once BepInEx works, copy the matching **macOS** ZIP's `BepInEx/plugins` folder into your BepInEx setup. Keep just one copy of each plugin, including Configuration Manager. Launch using your existing loader.

### Testing your installation

Look in `BepInEx/LogOutput.log` for `Loading [Cuphead.PracticeMod` and `Chainloader startup complete`. At slot select, press **F7** for the practice menu and **F1** to change its shortcut. Try Fn with function keys on a Mac. Search for Root Pack, load the stage, check Ctrl+H and Ctrl+G, save and restore twice, then load another stage. Change a custom RNG setting and check that it survives a restart. If reporting a problem, include the game version, OS, CPU architecture, loader or Proton version, log and first failing step.

### Building from source

1. Open `Cuphead.PracticeMod.sln` in Visual Studio with the **.NET desktop development** workload. Allow NuGet to restore dependencies.
2. Select **1.0**, **1.1**, **1.2**, or **1.3+** in the solution configuration dropdown.
3. Choose **Build Solution** (Ctrl+Shift+B). Find the ZIPs and unpacked builds in `out/`. Each ZIP includes `steam_appid.txt` at its root.

MSBuild runs `Misc/PackageCuphead.cs` and uses the prebuilt capture DLLs in `Recorder/native/`. Building requires no game installation, Python, FFmpeg or native compiler. Pass `-p:PackageMod=false` on the command line to skip packaging.

### Optional local deployment

To copy the DLL and PDB to `BepInEx/scripts` and the capture DLL to `BepInEx/recording` after each build, create `Deployment.local.props` beside the solution. Git ignores this file. Adjust the path for your development installation. All configurations deploy to the same folder.

```xml
<Project>
    <PropertyGroup>
        <DeployToCupheadGame>true</DeployToCupheadGame>
        <CupheadGameDir>C:\Program Files (x86)\Steam\steamapps\common\Cuphead</CupheadGameDir>
    </PropertyGroup>
</Project>
```

Use `-p:DeployToCupheadGame=false` to skip deployment for one command-line build.

### Optional tests and native development

Only when modifying the native capture code, use `Recorder\native\build.cmd` on Windows with MSVC, C11 atomics support and the Windows SDK installed. Run `obj\capture\benchmark32.exe` and `obj\capture\benchmark64.exe` to test capture and scaling.

Run `python Recorder/test.py` on Windows with the .NET SDK, FFmpeg and ffprobe on PATH to check the recorder in 32-bit and 64-bit processes. These tests use synthetic images and audio and do not launch Cuphead.

After building all four configurations, run `python3 Misc/test_packages.py` (Windows uses `python`) to verify the 7 ZIPs in `out/`.

## Credits
* [BepInEx](https://github.com/BepInEx/BepInEx)
* [BepInEx.ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager)
* [BepInEx.ScriptEngine](https://github.com/BepInEx/BepInEx.Debug#scriptengine)
* [BepInEx.NStrip](https://github.com/BepInEx/NStrip)
* [UnityExplorer](https://github.com/sinai-dev/UnityExplorer)
