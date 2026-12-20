# How it works

Plain English first; the game's technical names are in `code font`.

## The life cycle

1. **Game starts.** The SE2 Plugin Loader creates the plugin (`PlanetMapsPlugin`). The
   constructor only starts a timer. The game starts itself twice, so the constructor also runs in a
   start-up helper process before the engine exists; it must do nothing else there.
2. **Engine is up.** Once a second the timer checks whether the game engine exists. The first
   time it does, the plugin opens its log, deletes old logs (keeps the newest 10), and switches
   its features on (`Feature.InstallAll`). Each feature checks that every game part it needs
   still exists, and only then hooks the game. The log gets one `ON` or `OFF` line per feature.
3. **Every second.** The timer queues a small job on the game's own thread
   (`VRageCore.UpdateQueue`). The job refreshes which world is loaded, then runs the ticks of
   the map key and the mapping feature.
4. **Every minute.** The mapping tick logs the terrain speed, drops unused terrain from memory
   and saves the fog and trails in the background.
5. **Leaving a world.** The fog and trails are saved and the maps are forgotten.
6. **Game closes.** `Dispose` stops the timer, stops listening to the keyboard and saves the
   maps one last time.

If something goes wrong inside a feature, only that feature is switched off (the log says why)
and the game carries on.

## The three features

| Feature | What it does | Source |
|---|---|---|
| Mapping (fog of war, terrain, markers) | Tracks you, uncovers the map, asks the game for terrain, reads markers | `Game\Tracker.cs` |
| Planet map tab (terminal) | Adds a **Planet Map** section to the terminal, holding the **Planet map** tab | `Game\MapTab.cs` |
| Map key (open/close) | Opens and closes the map on a key press; changing the key | `Game\MapKey.cs` (needs the tab) |
| No system-map 'You are here' box on the planet map | Hides the game's own "You are here" box while the planet map is showing | `Game\SystemMapOverlay.cs` (needs the tab) |

## The map itself

A planet is drawn as an "equirectangular" map: an atlas page where left-right is longitude and
up-down is latitude. It is kept at several levels of detail. Level 0 is the whole planet at
512 x 256 cells, and each level up doubles the detail, down to cells of about 25 m. Each level
is cut into tiles of 256 x 256 cells, so only the parts you look at are ever worked out.

The terrain comes from the game's planet generator (`VoxelPlanetComponent.QueryMaterialAndBiome`):
for each cell, the height of the ground and its biome. The generator can answer for any spot,
however far away, which is why the whole planet can be mapped. It is asked on the game's own
thread, **only while the map is open**, for at most 0.75 ms per frame, newest requests first.
The whole-planet level always comes first, so there is always a complete (if blurry) map.
Finished tiles are saved to disk. Tiles that were saved before are read back on a background
thread instead of being asked again.

The picture is made on a background thread: up to four times a second while you move or zoom,
and once a second when new terrain, fog or markers arrive. It is not redrawn when nothing
changed. It is made like this:

- Height picks a colour (greens, browns, greys, white peaks), with a gentle tint per biome,
  whitened by the biome's snow amount. Water below the ocean level is blue, darker with depth.
- Hill shading lights slopes from the north-west.
- Where a sharp tile isn't ready yet, the next coarser one is used, so the map never has holes.
- Fog of war decides how each cell is drawn: undiscovered ground is a flat dark colour,
  nothing else; seen ground is drawn at half strength, faded towards that dark colour; scanned
  ground is drawn in full.

Your position and markers are drawn as a few dozen shapes on top of the picture, and are
redrawn on their own (without redrawing the picture) when you move. A **map key** in the
bottom-left corner names the three shades. Your trail is not drawn (see below).

## Fog of war

Fog of war is always on. It has three states for every cell: **undiscovered**, **seen** and
**scanned**. It is kept at cells of about 50 m, one bit each, in tiles: one set of tiles for
scanned ground and one for seen ground. Scanned ground counts as seen too.

Once a second the plugin takes your position and notes the **whole line** from the previous
position to the new one, with how far your sensors reach and how far you can see. While the map
is **closed**, that note is all it does (a few numbers a second). The notes are turned into
scanned and seen ground when the map is opened (and as you travel while it is open), once a
minute in the background (so it can be saved), when you leave the world, when the game closes,
or when more than an hour of notes has piled up. Filling in each row of cells in one go on a
background thread costs almost nothing, and fast flight leaves no gaps.

**Scanned** is your **sensor range**: the longest `Range` of the switched-on, powered ore
detectors (scanners) on the grid you are controlling (including rotor, piston and hinge parts),
re-read every 15 seconds. Without one (or on foot) it is the "without a scanner" setting (300 m
by default). The range is a sphere round you: the ground it reaches is the square root of
(range squared minus height squared) either side, and it reaches no ground when you are higher
than the range.

**Seen** is what you can see by eye: the distance to the horizon from your height above the
ground (the square root of 2 x planet radius x height + height squared, with the height at
least 2 m). It is never less than 1.5 km and never more than 12 km. Because it does not depend
on the sensor range, flying higher than your scanner reaches still shows the ground below as
seen. (Before version 0.2.0 only the sensor range uncovered anything, so flying higher than it
uncovered nothing.)

After a jump of more than 30 km (respawn, fast travel) only the area round the new position is
uncovered.

The hover bar tells you "undiscovered" for hidden ground, and gives no height for it.

## Where you are

The position is the one the game uses for GPS distances (`GPSMarkerHelpers.GetAnchorPosition`):
the entity you are controlling, or your character. It is turned into the planet's own
latitude and longitude. You count as "over" a planet up to 40 km above its highest ground. The
heading arrow is the direction you last moved in (it only changes when you move more than 1 m).
Your trail gets a point whenever you are more than 40 m from the last one (at most 50,000
points; the oldest tenth is dropped when full). The trail is recorded and saved in the fog file,
but nothing draws it on the map and there is no button to clear it. (Version 0.1.4 fixed a
crash when opening the map after a long flight: the trail line had too many points. No trail
line is drawn now.)

## GPS markers

While the map is open, once a second your own GPS markers (`GPSMarkersData`, for the local
player) are copied: name (cut to 48 characters), colour, position. Hidden ones are skipped.
Each goes on the nearest planet only if it is no more than 1 km above that planet's highest
ground and no more than 1 km above the ground under it. A marker whose description holds the
Improved GPS Markers waypoint tag (`[igm ... wp=1]`) is drawn ringed. The description is only
checked for that tag; it is not stored. At most 500 markers are read, and the map draws at
most 40 dots and 20 names.

**Add GPS marker** asks the game for the ground height at that spot and adds a personal marker
3 m above it through the game's own `GPSMarkersData.AddMarker` (names are cut to 64
characters). It is carried out on the game's thread within a second.

## Opening the map

The **Planet map** tab is added in a section of its own, **Planet Map** (last in the row of sections), whenever the game builds its tabs. It is deliberately not in the game's Map section: while any tab there is showing, the game draws its 3D system map behind the screen and makes every panel see-through. If the plugin cannot make its own section it falls back to the Map section. This happens
(a postfix on `TerminalScreenViewModel.BuildScreenTree`; a second one keeps its title right).
The game's own tabs are left alone.

The map key is read from the game's raw input (`InputDeviceManager.OnBeforeProcessInput`), the
same way the game reads keys. On a press it checks (on the screen thread) that you are not
typing in a text box, then, on the game's thread, opens the terminal at the Planet map tab with
the game's own `TerminalControllerSessionComponent.ToggleTerminal`, so a second press closes
it. To change the key, the plugin watches every keyboard key until one is pressed (Esc cancels).

The screen (`MapView`) only counts as open while it is really visible. A hidden terminal tab does
nothing.

## What it hooks in the game

All hooks are **postfixes**: they run after the game's own code and cannot skip it.

| Game method | Why | Thread |
|---|---|---|
| `GPSMarkerRenderSessionComponent.DrawHUDMarkers` | A once-a-second step that already knows the local player | The game's thread |
| `TerminalScreenViewModel.BuildScreenTree` | Add the Planet map tab | The game's UI thread |
| `TerminalSubScreen.RefreshLocalizedHeader` | Keep the tab's title | Same |
| `MapOverlayView.OnFrameUpdate` (the game's Map-section layer, 60 times a second) | Hide its "You are here" box again, only while the planet map is showing | Screen thread |
| `InputDeviceManager.OnBeforeProcessInput` (event) | Read the map key | The game's input step |

It also reads private fields of the game by name (the marker renderer's players, data and
configuration; the water heights; the terminal's tab list), so a game update that renames them
switches the feature off instead of breaking the game.

## The source files

| File | What it is for | Thread |
|---|---|---|
| `PlanetMapsPlugin.cs` | Entry point, timer, start-up and shutdown | Timer thread, then the game's thread |
| `Game\Hooks.cs` | Lists the three features and the once-a-second tick | Game's thread |
| `Game\Tracker.cs` | Your position, planets, markers, fog notes, terrain questions | Game's thread |
| `Game\MapTab.cs` | The Planet map tab in the terminal | Game's thread |
| `Game\MapKey.cs` | The map key and changing it | Input step, screen thread, game's thread |
| `Game\SystemMapOverlay.cs` | Keeps the system map's "You are here" box off the planet map | Screen thread |
| `MapState.cs` | What is known right now, shared between threads; terrain requests; saving | Any |
| `PlanetMap.cs` | One planet: terrain tiles, scanned and seen bits, trail | Any (thread-safe) |
| `MapGeo.cs` | Map maths (latitude, longitude, levels, tiles) | Any |
| `MapRenderer.cs` | Turns terrain and fog (three states) into a picture | Background thread |
| `MapView.cs` | The screen: bar, picture, shapes, map key, mouse, settings panel | Screen thread (picture made on a background thread) |
| `MapFiles.cs` | Saving and loading fog, seen tiles, trail and terrain cache | Game's thread (first load), background threads (saves, cache reads) |
| `Settings.cs` | `settings.txt` | Any |
| `SE2Core\` | Shared helper code: log, features, sessions (not edited here) | Any |

Only the `Game\` folder touches the game, so a game update means fixing that folder.

## What is read and written

- **Read from the game:** planets (size, shape, ocean, snow per biome), your position, your
  ore detectors, your own GPS markers.
- **Read from disk:** `settings.txt` (max 4 KB), a planet's `fog.bin` (max 64 MB) and terrain
  tiles (max 1 MB each), all checked before use.
- **Written to disk:** the same files and the log. See
  [Privacy and security](PRIVACY-AND-SECURITY.md).
- **Changed in the game:** nothing, except a GPS marker when you press **Add GPS marker**.
