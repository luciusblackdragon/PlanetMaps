# Changelog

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
