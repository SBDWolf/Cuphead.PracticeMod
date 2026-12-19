# Savestate regression checks

These are in-game checks for the shared engine. Run them on each game version where the scenario exists. Record the version, difficulty, slot, and what happened between save and load when reporting a failure.

Use F8 and F9 to select a slot, F10 to save, and F11 to load with the default bindings. Start with the Vanilla RNG profile and disable optional rerolls. Use the same input after each load when comparing outcomes.

## Slot and object lifetimes

1. Save in slot 1 before an enemy or projectile appears. Save in slot 2 while it is active.
2. Let it disappear. Load slot 1, then slot 2. Repeat twice. The object should be absent in the first slot and present exactly once in the second. Check collisions and damage as well as appearance.
3. Load slot 1 again and save into slot 3 before the object appears. Load slot 2 and then slot 3. The second slot should still work and the third should match the first.
4. Overwrite slot 2 before the object appears. Check that the old object stays gone and newly spawned objects still behave normally.

## Timing and activation

| Save point | Action before loading | Expected after loading |
|---|---|---|
| King Dice on the board before the die appears | Wait for the reveal | The die appears and accepts a parry. |
| King Dice after a parry leading to a miniboss | Let the marker advance, staying in the same scene | The marker reaches the right space and the screen-eating animation leads to the miniboss. |
| The Devil during the dragon morph on the throne | Let the dragon appear | Shots damage the dragon. Repeat with a second save during the restored morph. |
| The Devil during the throne animation before the skeleton emerges | Let the skeleton reach the floor, then load the same slot twice | With invincibility off and no damage cooldown, touching the skeleton costs HP on each run. The phase 2 transition still works. |
| Esther Winchester in phase 1 (1.3+) | Reload once before the transition and again after reaching phase 2. Repeat with a save during the transition. | In phase 2, shots to the upper and lower body reduce boss HP during Vacuum and Ricochet. Verify the hat while its hitbox is active. |
| Howling Aces in phase 1 (1.3+) | Wait until the plane disappears in phase 2, then load. Save into another slot and repeat the transition and load. | Compare with the original frame. Both wings, the back panel, tail, side panels, and all three propeller groups stay visible and animate through the next attack. |
| Howling Aces during the cat attack (1.3+) | Let the pilot return, then reload. Repeat after reaching phase 2. | The cat and attack effects clear when the attack ends. The pilot returns to idle without a lingering frame. |
| Chef Saltbaker in phase 3 (1.3+) | Reach the heart phase and reload. Repeat from a second slot saved during the statue entrance. | The statue stays hidden until its entrance, animates through the transition, and leaves no frozen duplicate. |
| Grim Matchstick while standing on a moving cloud | Wait until the cloud leaves the screen | The cloud returns with its original speed and carries the player once per frame. |
| Werner Werman while the broken can is attacking | Let the attack progress | The flames resume once and stop at the phase change. |
| Dr. Kahl during a body part's delayed destruction | Stay in the same scene for over 15 seconds | The part's remaining lifetime resumes from the saved frame. |
| Phantom Express during the engine's hit flash | Wait for the flash to finish | The flash clears normally and subsequent hits can flash again. |

## RNG, retry, and scene changes

- Configure a per-event plan with three distinct steps. Save between steps, consume the rest, then load repeatedly. The next step should match the saved position. Switch profiles and load again. The old profile's plan should stay inactive.
- Enable **Auto Restore On Retry**. Save, die, retry, and repeat without saving again. After the second retry, confirm that enemies can still be defeated and restored. Turn the option back off.
- Pause and unpause after a load. Check that movement, hitboxes, and attacks resume. Leave the level, enter it again, and verify that the previous slots have been invalidated.
- Check `BepInEx/LogOutput.log` for exceptions, failed restore phases, missing references, and coroutine restart errors.
