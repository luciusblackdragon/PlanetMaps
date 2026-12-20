# Planet Maps

A Space Engineers 2 client plugin for the SE2 Plugin Loader. By Lucius Blackdragon. It gives
every planet and moon a proper map:

- **The whole planet is mapped.** Terrain heights, hills, water and snow, worked out from the
  game's own planet data. The detail sharpens as you zoom in.
- **Fog of war** hides everywhere you haven't been, and it can't be switched off. Ground has
  three states: **Undiscovered** (completely hidden), **Seen** (terrain you saw by eye, out to
  the horizon, drawn faded) and **Scanned** (within your **sensor range**, the ore detectors /
  scanners on your ship, drawn clearly). It fills in along your path as you fly or walk, with
  no gaps between updates, however fast you go.
- A **map key** in the bottom-left corner of the map explains the three shades.
- **Your position and heading** and **your GPS markers** are drawn on the map. Markers keep
  their own colours, and the active Improved GPS Markers waypoint is ringed. Only
  markers on the planet are shown: one more than 1 km above the ground (in the sky or in
  space) is left off.
- **Right-click** anywhere on the map to put a GPS marker there.
- Open and close it with a **key** (Insert unless you change it), or from the terminal: it has
  a section of its own, **Planet Map**, at the end of the row of sections.

Maps are saved on your PC, for each planet, and are back when you return.

## Before you run it

This is a community plugin, not part of the game. A plugin is code that runs inside Space
Engineers 2 with the same access to your PC as any program you start. Only run it if you trust
where you got it, and back up any save you care about first.

## Privacy in one line

No internet access and no personal data collected. Maps are saved only in your own Windows
user folder, in folders named with scrambled codes (no player, world or planet names). The log
contains no player, planet or marker names and no positions, and has your Windows user name
removed. See [Privacy and security](docs/PRIVACY-AND-SECURITY.md).

## Requirements

- Space Engineers 2 (Steam) on Windows.
- The SE2 Plugin Loader.
- Built against game version 4.1.1.97. A game update can switch a feature off (the log says
  which); the rest keeps working.

## Install (SE2 Plugin Loader)

1. Get the folder `PlanetMaps`. It contains `plugin.json`, `PlanetMaps.dll` and `0Harmony.dll`.
2. Add it to the loader as a local plugin, or copy the folder into
   `%APPDATA%\SpaceEngineers2\PluginLoader\Plugins\`.
3. Enable it in the loader and start the game.

It runs alongside other loader plugins, including Ship Stats and Improved GPS Markers. It uses
its own Harmony id and the same Harmony version (2.4.2) as the other loader plugins.

## Use it

1. Load a world and go near a planet or moon (on foot, in a ship, anywhere within about 40 km of
   its highest ground).
2. Press **Insert**, or open the terminal and pick **Map > Planet map**.
3. Move around the map:

| To | Do |
|---|---|
| Move the map | Drag with the left mouse button |
| Zoom | Mouse wheel (zooms towards the mouse pointer) |
| Go back to where you are | **Centre on me** (the map then follows you again) |
| See another planet | The **PLANET** list at the top (every planet in the world is listed) |
| Add a GPS marker | Right-click the spot, type a name, press **Add GPS marker** |
| Change the key, or the range you sense without a scanner | The cog button at the top |

The bar at the bottom tells you what's under the mouse pointer: position, height above sea
level (or water depth), whether it is scanned or seen, and how far it is from you. For ground
you haven't discovered it says "undiscovered" and gives no height.

The first time you look at a planet, its whole-planet map fills in over a few seconds. When you
zoom in, a sharper version fills in on top (the top bar says "mapping ..." while it does).
What has been filled in is saved, so it is instant next time.

### Scanned, seen and undiscovered

| Shade | Meaning |
|---|---|
| **Scanned** | Ground within your sensor range. Drawn clearly. |
| **Seen** | Terrain you saw by eye, out to the horizon. Drawn faded. |
| **Undiscovered** | Not seen yet. A flat dark colour, nothing shown. |

The **seen** distance is how far you could see to the horizon from your height above the
ground. It is never less than 1.5 km and never more than 12 km. The higher you fly, the further
it reaches.

### Sensor range

The scanned ground reaches as far as the longest-range ore detector (scanner) that is switched
on and powered on the ship you are flying, including parts on its rotors, pistons and hinges.
That is the scanner's own range, so turning its range down makes the scanned band narrower.
Range is measured from you as a sphere: the higher you fly, the less ground it reaches, and
above the scanner's range it reaches no ground at all. The ground below you still counts as
**seen**, so flying high never leaves the map empty. On foot, or on a ship without a working
scanner, the "without a scanner" range from the cog is used (300 m unless you change it).

## Keys

| Key | What it does | Change it |
|---|---|---|
| **Insert** | Opens the terminal on the Planet map tab, or closes it if the map is showing | Cog button, then **click to change**, then press the new key (Esc cancels). Saved straight away. |

The map key does nothing while you are typing in a text box.

## Settings and files

The plugin writes only inside `%APPDATA%\SpaceEngineers2\PlanetMaps\`.

| File | What it is |
|---|---|
| `settings.txt` | Your settings (see below). |
| `planets\<code>\fog.bin` | What you've scanned and seen on that planet (fog of war), plus your trail (saved, but not drawn). |
| `planets\<code>\terrain\*.bin` | A cache of terrain already worked out. Safe to delete. |
| `PlanetMaps_<date>_<time>_<number>.log` | The log. The newest 10 are kept. |

`settings.txt` is plain text. The cog button writes it for you, or you can edit it with the
game closed:

| Line | Meaning | Allowed values |
|---|---|---|
| `key=Keyboard::Insert` | The key that opens and closes the map | A game key name starting `Keyboard::` or `Mouse::`, for example `key=Keyboard::Home` |
| `reveal=300` | Range in metres without a scanner | 50 to 5000 |

Anything else in the file is ignored and the default is used. This includes a `fog=` line from
an older version: fog of war can no longer be switched off. To start a planet's map again,
close the game and delete that planet's folder under `planets\`.

## Single player and multiplayer

The plugin runs only on your own PC, as a client plugin. It does not need to be on a server.
The terrain is asked from your own copy of the game, so it
works the same in single player and on any server. The only thing it can send to a server is
a GPS marker, and only when you press **Add GPS marker**: it goes through the game's own
marker system, so it appears like any other personal marker you add by hand. It reads only
your own markers. Sharing maps with a faction is not built.

## Known limits

- The terrain is the planet as the game generates it. Digging, building and other changes made
  in the world don't appear on the map.
- The map is a flat "atlas page" of the planet, so areas near the poles look stretched.
- Colours come from height (green lowlands, brown hills, grey and white peaks), a gentle tint
  per biome, snow and water. The game has no map colours of its own, so they won't match the
  ground exactly.
- The fog clears around **you** only.
- Your trail is still recorded and saved in the fog file, but it is not drawn on the map.
- Your heading arrow points the way you last moved.
- Terrain is only worked out while the map is open, so a newly visited area may take a moment
  to sharpen when you open the map.
- On very large planets the most detailed level stops at cells of about 25 m.
- Your route is noted while the map is closed and turned into scanned and seen ground when you
  next open it (and once a minute in the background for saving), so the map catches up when
  you open it.

## Build from source

You need the .NET SDK (9 or newer) and Space Engineers 2 installed from Steam.

1. Open a terminal in this folder.
2. Run `dotnet build -c Release`.
3. The first build finds your game through Steam and remembers its folder in a local file
   (`Game2Dir.local.props`, not part of the repository). If it cannot find the game, set the
   `Game2Dir` property to the game's `Game2` folder.
4. The ready-to-import loader folder is written to `dist\loader\PlanetMaps`.

`package.ps1` makes a zip a player can run without building anything.

## More

- [How it works](docs/HOW-IT-WORKS.md)
- [Privacy and security](docs/PRIVACY-AND-SECURITY.md)
- [Troubleshooting](docs/TROUBLESHOOTING.md)
- [Changelog](CHANGELOG.md)
- [PLAN.md](PLAN.md): the original design note, including ideas that are not built.

## Licence

MIT. See [LICENSE](LICENSE). Harmony (`0Harmony.dll`) is MIT licensed too; its licence text is
in `0Harmony-LICENSE.txt`.
