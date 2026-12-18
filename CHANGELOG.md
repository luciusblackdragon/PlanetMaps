# Changelog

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
