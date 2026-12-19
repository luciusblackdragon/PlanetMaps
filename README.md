# Planet Maps

A Space Engineers 2 client plugin for the SE2 Plugin Loader. It gives every planet and moon a
proper map:

- **The whole planet is mapped**: terrain heights, hills, water and snow, worked out from the
  game's own planet data. Detail sharpens as you zoom in.
- **Fog of war** covers everywhere you haven't been. It clears along your path as you fly or
  walk, within your **sensor range** (the ore detectors / scanners on your ship), with no gaps
  between updates however fast you go.
- **Your trail**, **your position and heading**, and **your GPS markers** (in their own colours,
  with the active Improved GPS Markers waypoint ringed) are drawn on the map. Only markers on
  the planet are shown: one more than 1 km above the ground (in the sky or in space) is left off.
- **Right-click** anywhere on the map to put a GPS marker there.
- Open and close it with a **key** (Insert unless you change it), or from the terminal's **Map**
  section, where it appears as the **Planet map** tab.

Maps are saved on your PC, per world and planet, and are back when you return.

## Before you run it

This is a community plugin, not part of the game. A plugin is code that runs inside Space
Engineers 2 with the same access to your PC as any program you start. Only run it if you trust
where you got it, and back up any save you care about first.

## Privacy in one line

No internet access and no personal data collected. Maps are saved only in your own Windows
user folder, in folders named with scrambled codes (no player, world or planet names). The log
contains no names or positions. See [Privacy and security](docs/PRIVACY-AND-SECURITY.md).

## Install (SE2 Plugin Loader)

Use the folder `PlanetMaps`, which contains `plugin.json`, `PlanetMaps.dll` and `0Harmony.dll`.
Add it to the loader as a local plugin, or copy the folder into
`%APPDATA%\SpaceEngineers2\PluginLoader\Plugins\`, enable it, and start the game.

It runs alongside other loader plugins, including Ship Stats and Improved GPS Markers: it uses
its own Harmony id and the same Harmony version (2.4.2) as the other loader plugins.

## Use it

1. Load a world and go near a planet or moon (on foot, in a ship, anywhere within about 40 km of
   its highest ground).
2. Press **Insert**, or open the terminal and pick **Map → Planet map**.
3. Move around the map:

| To | Do |
|---|---|
| Move the map | Drag with the left mouse button |
| Zoom | Mouse wheel (zooms towards the mouse pointer) |
| Go back to where you are | **Centre on me** (the map then follows you again) |
| See another planet | The **PLANET** list at the top (every planet in the world is listed) |
| Add a GPS marker | Right-click the spot, type a name, **Add GPS marker** |
| Show the whole planet clearly | Untick **Fog of war** |
| Change the key, the range you sense without a scanner, or clear your trail | The **⚙** button |

The bar at the bottom tells you what's under the mouse pointer: position, height above sea
level (or water depth), whether you've explored it, and how far it is from you.

**Sensor range.** The fog clears as far as the longest-range ore detector (scanner) that's
switched on and powered on the ship you're flying (including its rotor, piston and hinge parts): 200 m for the small scanner and 350 m for the large one
(less if you've turned its range down). Range is measured from you as a sphere, so flying
higher reaches less ground, and above the scanner's range nothing clears. On foot, or on a ship
without a scanner, the "without a scanner" range in ⚙ is used (300 m unless you change it).

The first time you look at a planet, its whole-planet map fills in over a few seconds. When you
zoom in, a sharper version fills in on top (the top bar shows "mapping ..." while it does).
What has been filled in is saved, so it's instant next time.

## Keys

| Key | What it does | Change it |
|---|---|---|
| **Insert** | Opens the terminal on the Planet map tab, or closes it if the map is showing | ⚙ → **click to change**, then press the new key (Esc cancels). Saved straight away. |

The map key does nothing while you're typing in a text box. You can also set it by hand in
`%APPDATA%\SpaceEngineers2\PlanetMaps\settings.txt` (`key=Keyboard::Home`, for example, using
the game's key names).

## Known limits

- Built against Space Engineers 2 4.1.1.97 (Steam). A game update can switch a feature off;
  the log says which.
- The terrain is the planet as the game generates it. Digging, building and other changes made
  in the world don't appear on the map.
- The map is a flat "atlas page" of the planet, so areas near the poles look stretched.
- Colours come from height (green lowlands, brown hills, grey and white peaks), a gentle tint per
  biome, snow and water. The game has no map colours of its own, so they won't match the ground
  exactly.
- The fog clears around **you**. Faction sharing through a dedicated server is planned for a
  later version (see [PLAN.md](PLAN.md)).
- Your heading arrow follows your direction of travel, so it points the last way you moved.
- Terrain is only worked out while the map is open, so a newly visited area may take a moment
  to sharpen when you open the map.
- On very large planets the most detailed level stops at cells of about 25 m.
- In multiplayer, GPS markers added from the map go through the game's own marker system, so
  they appear like any other personal marker.
