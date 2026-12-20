# Troubleshooting

## Where the log is

`%APPDATA%\SpaceEngineers2\PlanetMaps\PlanetMaps_<date>_<time>_<number>.log`

The game starts itself twice and each start makes a log, so open the **newest** one. The
newest 10 logs are kept. Paste a log anywhere safely: it has no player, planet or marker names
and your Windows user name is removed.

## What the log lines mean

| You see | It means |
|---|---|
| `Plugin loaded (v...)` | The plugin started. |
| `Feature "...": ON (n hooks)` | That feature is working. |
| `Feature "...": OFF - ...` | A game update changed something it needs. The rest still works. |
| `Feature "..." switched OFF: ...` | The feature hit an error while running and stopped itself. |
| `Planet map tab added to the terminal's Map section.` | The tab is in place. |
| `The game's Map section wasn't found - Planet map tab not added.` | The game's terminal has changed; the tab can't be added. |
| `Map key ready (Insert).` | The key is listening. |
| `Map key pressed - terminal opened on the Planet map tab.` | The key worked (logged once). |
| `Map key '...' isn't a key the game knows - using Insert.` | The saved key name is wrong; Insert is used. |
| `Tracking the player over a planet (fog of war clearing).` | You're over a planet and it's mapping. |
| `Planet map ready (...)` | A planet's map was created (how many saved fog tiles were loaded). |
| `Terrain sampling running.` | Terrain is being worked out for the open map. |
| `Terrain: N points in the last minute, X microseconds each.` | How fast the game answers terrain questions. |
| `Map screen drew its first picture (...)` | The map screen works. |
| `A saved map couldn't be read and was set aside as fog.bin.bad ...` | A fog file was damaged; it was kept as `fog.bin.bad` and a new one started. |
| `A saved map couldn't be opened just now ...` | The file was busy; it was left as it is. |
| `Map save failed ...` / `Terrain cache write failed ...` | The disk is full, read-only or blocked (for example by a virus scanner). The map still works but isn't saved. |
| `settings.txt unreadable ...` / `settings.txt couldn't be saved ...` | Settings use the defaults or won't be remembered. |
| `World changed - maps saved.` / `Left the world - maps saved.` | You changed or left a world; the maps were saved. |

## The map key does nothing

1. Check that the log says `Map key ready`. If not, look for a `Feature ... OFF` line.
2. Another plugin or the game may use the same key: open the map from the terminal (**Map >
   Planet map**), press the cog button and change the key.
3. It does nothing while a text box has the keyboard. Click somewhere else first.
4. You must be in a loaded world. The map screen opens anywhere, but it stays empty until the
   world's planets have been noticed.

## There is no Planet map tab

Look for `Planet map tab added` in the log. If you see `Feature "Planet map tab (terminal)":
OFF`, a game update changed the terminal screen; wait for a new version.

## The map says "Go near a planet to start its map."

A planet's map is made once you are in a loaded world and the plugin has noticed the world's
planets (about a second after you take control). Wait a moment after loading. If it stays, check the log for a `Feature "Mapping ..."` OFF
line.

## The map stays dark grey

That's an area not worked out yet. The top bar says "mapping ..." while it fills in. Terrain
is only worked out while the map is open. If it never fills in, send the log.

## Everything looks dark

That's the fog of war: you haven't been there yet. Untick **Fog of war** to see the whole
planet. Your exploration is kept.

## The fog isn't clearing

- Fog clears along your route within your sensor range. While the map is closed this is
  caught up when you open it, so open the map to see it.
- Above your scanner's range nothing clears. Fly lower, or raise the "without a scanner" range
  in the cog.

## My GPS marker isn't on the map

- Only markers on a planet are shown: one more than 1 km above the ground is left off.
- Hidden markers are left off.
- Markers are read once a second while the map is open; wait a moment.

## The game lags with the map open

Close the map: terrain is only worked out while it is open. Check the log line `Terrain: ...
microseconds each`, and send it with a description.

## Start a planet's map again

Close the game and delete that planet's folder under `%APPDATA%\SpaceEngineers2\PlanetMaps\planets\`
(or the whole `planets` folder). The fog and trail start again; the terrain is worked out again.
To forget only the terrain, delete the `terrain` folder inside it.

## Start with default settings

Close the game and delete `%APPDATA%\SpaceEngineers2\PlanetMaps\settings.txt`.
