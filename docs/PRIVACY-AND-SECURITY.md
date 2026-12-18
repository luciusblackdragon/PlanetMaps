# Privacy and security

## What it reads

- Your position, to clear the fog of war and draw your trail.
- The planets in the world: their size, shape, biomes and water, as the game generates them.
- Your own GPS markers (name, colour, position), to draw them on the map.
- The range and on/off switch of the ore detectors (scanners) on the ship you're flying, for
  the fog of war.

All of this stays on your PC.

## What it writes

Only files in your own Windows user folder, under `%APPDATA%\SpaceEngineers2\PlanetMaps\`:

| File | What's in it |
|---|---|
| `settings.txt` | The map key, fog on/off and the range you sense without a scanner. |
| `planets\<code>\fog.bin` | Where you've been on that planet (fog of war) and your trail. |
| `planets\<code>\terrain\*.bin` | A cache of terrain already worked out, so it isn't worked out twice. Safe to delete. |
| `PlanetMaps_*.log` | The plugin's log: which features are on, timings and errors. The last 10 are kept. |

`<code>` is a scrambled code (part of a SHA-256 hash) made from the planet's game id and the
world's seed. It contains no player, world or planet names. The log contains no names or
positions, and the shared core removes your Windows user name from it.

The only change it makes to the game is adding a GPS marker when **you** right-click the map and
choose **Add GPS marker**. That uses the game's own marker system, exactly like adding one by
hand.

## What it never does

- No internet or network access of its own. Nothing is uploaded or shared.
- No personal data, telemetry or analytics.
- No changes to game files, saves or content.

## Safety of saved files

Every saved file is checked before use: a fixed header, exact sizes and counts within strict
limits, and compressed data unpacked to an exact size and no more. A damaged or tampered file
is ignored (fog files are renamed `fog.bin.bad`, damaged cache tiles are deleted and worked out
again), so it can't crash the game or use up memory. Folder names are only ever the plugin's own
hex codes, so a file can't point the plugin anywhere else on your PC.

The released DLL contains no paths from the PC it was built on.
