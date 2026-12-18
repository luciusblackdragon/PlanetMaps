# How it works

## The map itself

A planet is drawn as an "equirectangular" map: an atlas page where left-right is longitude and
up-down is latitude. It's kept at several levels of detail: level 0 is the whole planet at
512 x 256 cells, and each level up doubles the detail, down to cells of about 25 m. Each level
is cut into tiles of 256 x 256 cells, so only the parts you look at are ever worked out.

The terrain comes from the game's planet generator (`VoxelPlanetComponent.QueryMaterialAndBiome`):
for each cell, the height of the ground and its biome. The generator can answer for any spot,
however far away, which is why the whole planet can be mapped. It's asked on the game's own
thread, **only while the map is open**, at most 0.75 ms per frame, newest requests first. The whole-planet level always comes
first, so there's always a complete (if blurry) map. Finished tiles are saved to disk.

The picture is made on a background thread:

- Height picks a colour (greens, browns, greys, white peaks), with a gentle tint per biome,
  whitened by the biome's snow amount. Water below the ocean level is blue, darker with depth.
- Hill shading lights slopes from the north-west.
- Where a sharp tile isn't ready yet, the next coarser one is used, so the map never has holes.

## Fog of war

Fog is kept at cells of about 50 m, one bit each, in tiles. Once a second the plugin takes your
position and clears the fog in a band along the **whole line** from the previous position to the
new one, so fast flight leaves no gaps. The clearing runs on a background thread and fills each
row of cells in one go, so it costs almost nothing.

The band's width comes from your **sensor range**: the longest `Range` of the switched-on ore
detectors (scanners) on the grid you're controlling, re-read every 5 seconds. Without one (or on
foot) it's the "without a scanner" setting (300 m by default). The range is a sphere round you:
the ground it reaches is √(range² − height²) either side, and nothing clears when you're higher
than the range. After a jump of more than 30 km (respawn, fast travel), only the area round the
new position is cleared.

Unticking **Fog of war** clears it over the whole planet.

## Where you are

The position is the same one the game uses for GPS distances: the entity you're controlling,
or your character. It's turned into the planet's own latitude/longitude. The heading arrow is
the direction you last moved in.

## GPS markers

Once a second your own GPS markers are copied (name, colour, position) and each is placed on
the nearest planet if it's within 40 km of that planet's highest ground. A marker whose
description holds the Improved GPS Markers waypoint tag (`[igm ... wp=1]`) is drawn ringed.

**Add GPS marker** asks the game for the ground height at that spot and adds a personal marker
3 m above it through the game's own `GPSMarkersData.AddMarker`.

## Opening the map

The **Planet map** tab is added to the terminal's Map section whenever the game builds its tabs.
The map key is read from the game's raw input, the same way the game reads keys. On a press it
opens the terminal at the Planet map tab through the game's own `TerminalControllerSessionComponent.ToggleTerminal`,
the same route the game's screen keys use, so a second press closes it.

## Files

See [Privacy and security](PRIVACY-AND-SECURITY.md).
