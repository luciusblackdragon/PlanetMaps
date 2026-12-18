# Troubleshooting

The log is `%APPDATA%\SpaceEngineers2\PlanetMaps\PlanetMaps_<date>.log` (the newest one).

| You see | It means |
|---|---|
| `Feature "...": ON (n hooks)` | That feature is working. |
| `Feature "...": OFF - ...` | A game update changed something it needs. The rest still works. |
| `Planet map tab added to the terminal's Map section.` | The tab is in place. |
| `Map key ready (Insert).` | The key is listening. |
| `Tracking the player over a planet (fog of war clearing).` | You're over a planet and it's mapping. |
| `Terrain: N points in the last minute, X microseconds each.` | How fast the game answers terrain questions. |
| `A saved map couldn't be read and was ignored ...` | A fog file was damaged; it was set aside as `fog.bin.bad` and a new one started. |

## The map key does nothing

- Check that the log says `Map key ready`.
- Another plugin or the game may also use that key: change it in ⚙.
- It does nothing while a text box has the keyboard (click on the map first).

## The map stays dark grey

That's an area not worked out yet. The top bar says "mapping ..." while it fills in. If it never
fills in, send the log.

## Everything looks dark

That's the fog of war: you haven't been there yet. Untick **Fog of war** to see the whole planet.

## Start a planet's map again

Close the game and delete that planet's folder under `%APPDATA%\SpaceEngineers2\PlanetMaps\planets\`
(or the whole `planets` folder). The fog and trail start again; the terrain is worked out again.
