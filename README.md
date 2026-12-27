# Practice Mod

A practice mod for **Get To Work** (BepInEx 5): checkpoints in folders, timed segment practice with a ghost of your best, rewind, noclip, slow motion, physics changes, flight and trail lines, live game values and a climbing metronome, in the same menu style as GTW Speedrun Tools.

Version 4 is a ground-up rewrite of the original Practice Mod (3.x). Your checkpoints, binds and settings from it carry over.

## Credits

- The original Practice Mod was made by **finn lop**, maintained by **[Elwilo3](https://github.com/Elwilo3)** ([source](https://github.com/Elwilo3/praticedmod)), with contributions from **definitelyzck**. This rewrite keeps its features and reads its saved data.
- Line prediction and Watch come from GTW TAS Tools; the climb helper comes from GTW Climb Helper.

Released under the GPL-3.0, like the original.

## Features

- **Checkpoints:** save checkpoints in folders, select one and teleport to it from the menu or with a key. A Temp Checkpoint key saves where you are at any time.
  - The editor changes a checkpoint's name, position, player rotation and camera view.
  - It can update a checkpoint to where you are now, or update its position only.
  - It sets the speed and spin you get after teleporting: as saved, stopped, kept, or custom.
  - Freeze after teleport, camera restore and pendulum restore can be set per folder or per checkpoint.
  - Teleports restore the saved spin straight away.
  - Pendulums go back to where they were in their swing when you saved, and wait for you during the freeze. Rows that hadn't appeared yet are hidden again until you reach them. Checkpoints saved before this was added need updating once.
  - Drag checkpoints by their name to reorder them, or drop them on a folder (or a folder in the path) to move them.
  - Export a checkpoint or a folder (with its segment times and ghosts) to a `.practice` file, and import other people's files from the Share panel.
- **Segment practice:** give a checkpoint an end zone. Teleporting to it times an attempt in game time until you reach the end, then sends you back for the next go.
  - Best, last, average and finish rate per checkpoint.
  - A see-through ghost of your best attempt runs next to you, and the timer shows how far ahead or behind you are.
- **Rewind:** tap a key to jump back a couple of seconds, or hold it to scrub back along your path. You keep the speed and spin you had.
- **Movement:**
  - Noclip that flies where the camera looks, with up, down and fast keys.
  - Slow motion.
  - No ragdoll.
  - Trail: a line behind you coloured by speed, with your previous attempt kept faded to compare routes.
  - Line prediction: where you'll fly in the air, if you let go now, or from a launcher.
  - Show the player, the physics ball, or both.
- **Physics:** overrides for gravity, max gravity angle, max torque, acceleration, friction, drag, constant speed, grab drag, bounciness, air bounciness and ball radius.
- **Watch:** live game values (any field on the player, camera or nearby objects) with the change per frame and a graph, in the menu or on screen.
- **Climb helper:** a metronome ring for grab-tap climbing. It scores each grab's timing and how long you held it.
- **Binds:** every action has a key, a second key and a controller button, and any of them can be a combo.
- **Menu:**
  - Controller-navigable.
  - Movable and resizable.
  - Can optionally pause the game while it's open.
  - Uses the game's look by default. With GTW Speedrun Tools installed, it matches the look chosen there.

## Coming from the original Practice Mod

The first launch brings over everything the original saved. Its files are only read, never changed.

- **Checkpoints, binds and settings from 3.x:** `config/PracticeMod/checkpoints-v2.json` (or its `.bak`) and `com.palmblom.practicemod.cfg`. This keeps folders, order, the Temp Checkpoint and every teleport option.
- **Checkpoints and binds from 1.x/2.x:** `customcheckpoints.txt` and `com.Palmblom.SpeedrunPracticeMod.cfg`.

If the original is still installed, the mod offers to switch it off: it moves the original to `BepInEx/plugins_disabled`. Nothing is deleted.

A few controller binds can't be brought over. Stick directions are one example, since binds here are buttons. These are listed in the log and in the Settings tab.

## Files

Everything is in `BepInEx/config/GTWPracticeMod/`:

- `settings.json` holds settings and binds.
- `checkpoints.json` holds checkpoints and segment times. The previous save is kept as `checkpoints.json.bak`.
- `ghosts/` holds the ghost of each segment's best attempt.
- `exports/` holds exported `.practice` files, and is where files to import go.

A checkpoints file that can't be read is never overwritten. The Checkpoints tab offers the backup, a retry, or starting over.

## Building

```
dotnet build -c Release
```

The build references the game's DLLs. They are found in the default Steam folder, or in `GTW_GAME_DIR` if that is set. The build copies the plugin into `BepInEx/plugins`. Pass `-p:DeployToGame=false` to skip the copy.
