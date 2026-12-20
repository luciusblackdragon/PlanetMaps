# Changelog

## 0.2.2

- **Fixed: every panel went see-through on the planet map.** While any tab of the game's Map
  section is open, the game draws its 3D system map behind the screen and makes the panels
  see-through for it. The planet map now has a section of its own, **Planet Map**, at the end
  of the row of sections, so it looks like any other tab (and the system map's "You are here"
  box has no reason to appear). The map key opens it as before.

## 0.2.1

- **Fixed: the system map's "You are here" box stayed on screen over the planet map.** The game
  draws that box on a layer shared by every tab in its Map section. It is now hidden while the
  planet map is showing, and untouched on the game's own tabs.

## 0.2.0

- **Fixed: the map was not being uncovered as you flew.** Only ground inside your sensor range
  was uncovered, and that range is 300 m without a scanner - so flying any higher uncovered
  nothing.
- **Two kinds of discovery, with a map key that explains them:**
  - **Scanned** - ground within your sensor range, drawn clearly.
  - **Seen** - terrain you saw by eye, out to the horizon (1.5 km at ground level, up to 12 km
    from high up), drawn faded.
- **Undiscovered ground is now completely hidden**, not just greyed out, and pointing at it
  tells you nothing about it.
- **The fog of war tick box is gone.** Discovery cannot be switched off.
- **Your trail is no longer drawn** (and the "clear my trail" button has gone with it).
- **Fixed: the game could crash when you opened the map after a long flight.** The trail was
  drawn as one line with too many points for the game's UI.

## 0.1.3

- Hardening from a full security review: closing the map screen can no longer let an error
  reach the game.
- Documentation corrected against the code (scanner refresh is every 15 s, markers are read
  within 1 km and only while the map is open, maps are kept per planet).

## 0.1.2

- **Fixed: more lag while flying.** The game can keep a closed terminal tab alive but hidden,
  and the map counted that as "open". After you'd opened the map once, it kept mapping
  terrain every frame and redrawing its whole picture every second in the background. Now
  the map only counts as open while it's really on screen, and does nothing at all while
  hidden.
- **A closed map does no work.** While it's closed the plugin only notes your route (where
  you went and how far your sensors reached). The fog along it is cleared when you next open
  the map, or when you leave the world, so nothing is lost. Once a minute the last minute's
  route is also worked in and saved in the background (a tiny job), so a crash can't lose it.
  GPS markers are only read while the map is open.
- While the map is open, it no longer redraws the whole picture every second just because you
  moved: only your arrow, trail and markers are redrawn, and the picture is only moved when
  the view actually changes.
- The once-a-second check costs nothing on the other frames, and the ship's scanners are
  re-read every 15 seconds instead of 5.
- **Only markers on the planet are shown.** A GPS marker more than 1 km above the ground under
  it (in the sky, in orbit or out in space) is no longer put on the map.

## 0.1.1

- **Fixed: lag while flying.** Terrain is now only worked out while the map is open, in smaller
  slices (0.75 ms per frame instead of 2 ms), and clearing the fog of war runs on a background
  thread with a much faster method. With the map closed, the plugin does almost nothing per
  frame. (It never used the network: the lag was work on your PC.)
- **Fog of war follows your sensors.** The fog clears within the range of the ore detectors
  (scanners) that are switched on and powered on the ship you're flying, including any on
  its rotor, piston or hinge parts. The range is a sphere round you, so the
  higher you fly the less ground it reaches, and nothing clears above its range. On foot, or
  with no scanner, a fallback range is used (300 m by default; set it in ⚙).
- GPS markers are re-read every 5 seconds while the map is closed (every second while open).
- The spot directly under you is always cleared, however small the sensor circle.
- Saving the map now waits for a fog update that's under way, so a save never catches it halfway.

## 0.1.0

First version.

- **Whole-planet maps** for every planet and moon in the world, from the game's own planet
  data: heights with hill shading, water, snow and a tint per biome. Several levels of detail
  fill in as you zoom, a little at a time (at most 2 ms per frame), and are cached on disk.
- **Fog of war** that clears once a second along your whole path since the last update, so
  there are no gaps whatever your speed. The band is wider the higher you are (up to the
  setting, 2 km by default). Fog can be switched off.
- **Trail**, **position and heading**, and **GPS markers** (with the Improved GPS Markers
  waypoint ringed) on the map.
- **Right-click to add a GPS marker** at any spot on the map.
- **Planet map tab** in the terminal's Map section, and a **rebindable key** (Insert) to open
  and close it. The key can be changed in the map's settings by pressing the new key.
- Maps saved per world and planet in `%APPDATA%\SpaceEngineers2\PlanetMaps`, every minute,
  when leaving a world and when the game closes.
