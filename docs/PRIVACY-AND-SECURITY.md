# Privacy and security

Planet Maps is a plugin: code that runs inside Space Engineers 2 with the same access to your
PC as any program you start. Only run it if you trust where you got it. This page says what it
does, so you can check it. The full source is in this repository.

## What it reads

- **From the game:** your position, to uncover the map around you (fog of war) and to record your trail; the planets in
  the world (size, shape, biomes, water), as the game generates them; the range and on/off
  switch of the ore detectors (scanners) on the ship you are flying; your own GPS markers
  (name, colour, position, and the description only to look for the Improved GPS Markers
  waypoint tag). Markers are read only while the map is open.
- **From your PC:** its own files, listed below. It reads nothing else.

All of this stays on your PC.

## What it writes

Only files under `%APPDATA%\SpaceEngineers2\PlanetMaps\`:

| File | What's in it |
|---|---|
| `settings.txt` | The map key and the range you sense without a scanner. |
| `planets\<code>\fog.bin` | What you've scanned and seen on that planet (fog of war), and your trail (latitude and longitude only). The trail is recorded and saved but is not drawn on the map. |
| `planets\<code>\terrain\*.bin` | A cache of terrain already worked out, so it isn't worked out twice. Safe to delete. |
| `*.tmp` next to these | A save in progress. Each file is written as `.tmp` first and then swapped in. |
| `planets\<code>\fog.bin.bad` | A fog file that could not be read, kept for you (never deleted by the plugin). |
| `PlanetMaps_<date>_<time>_<number>.log` | The log: which features are on, timings and errors. The newest 10 are kept; older ones are deleted. |

`<code>` is a scrambled code (the first 10 bytes, as 20 characters, of a SHA-256 hash) made
from the planet's game id and the world's seed. It contains no player, world or planet names.

The log contains no player, planet or marker names and no positions. Any text that would show
your Windows user folder is replaced with `%APPDATA%`, `%LOCALAPPDATA%` or `%USERPROFILE%`
before it is written. If the game reports an error, the log can contain the game's own error
text and code names.

The files can grow, but not without limit: the fog file and trail have fixed maximum sizes, and
the terrain cache holds one file per map tile of a planet (each under 1 MB). It is safe to
delete.

## What it never does

I searched all of the plugin's source for network, process, clipboard, user-name and
machine-name code and found none:

- No internet or network access of its own. Nothing is uploaded or shared. There is no
  telemetry or analytics.
- It does not start other programs, read the clipboard, or read your Windows user name,
  computer name, Steam id, other players' names or chat.
- It does not load other code or read file names from files.
- It does not change game files or saves.

## What it sends to a game server

Nothing of its own. The only change it makes in the game is adding a GPS marker when **you**
right-click the map and press **Add GPS marker**. That uses the game's own marker system
(`GPSMarkersData.AddMarker`), the same call as adding one by hand, with the name you typed
(up to 64 characters) and a position. On a server, the game sends it like any marker you add.

## Safety of saved files

Every file is checked before use:

- A fixed header says what the file is.
- Files over a fixed size (64 MB for fog, 1 MB for a terrain tile, 4 KB for settings) are not
  read.
- Every count and position inside is checked against the planet's real limits, and compressed
  data is unpacked to an exact size and no more, so a damaged or tampered file cannot use up
  memory.
- A damaged fog file is renamed `fog.bin.bad` and a fresh one is started. A damaged terrain
  tile is deleted and worked out again. A bad `settings.txt` line is ignored.
- Files are written to a `.tmp` file and swapped in, so a crash during a save does not lose the
  old file. (`settings.txt` is tiny and is written directly.)
- Folder and file names are built only from the plugin's own hex codes and numbers, so a file
  cannot point the plugin anywhere else on your PC.

## Safety inside the game

- It hooks the game only with "postfix" patches, which run after the game's own code and
  cannot skip it.
- Everything it does in the game is wrapped so that an error switches only that feature off
  (the log says why) and the game carries on.
- Terrain questions are limited to 0.75 ms per frame and only while the map is open. Everything
  else heavy runs on background threads.

The released DLL contains no paths from the PC it was built on.
