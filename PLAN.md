# Maps - PLAN (a design note, not a description of the plugin)

> **Status.** This is the original plan, kept for reference. It is NOT documentation of what the
> plugin does: see the [README](README.md) for that. Phase 1 (local maps) was built as Planet Maps;
> where it differs from this plan, the README and the code win. For example, the default key is
> Insert (not Home), maps are stored under `%APPDATA%\SpaceEngineers2\PlanetMaps\planets\<code>\`,
> the map is a tab in the terminal, and discoveries, contracts, fast-travel points, contours,
> and the whole of Phase 1.5 and Phase 2 (sharing, export/import, server plugin) are **not built**.

A Space Engineers 2 plugin that maps planets as you fly over them, keeps the maps on your PC,
shows them full-screen on a key press with your points of interest, and later shares them
automatically with your faction through a dedicated server.

Researched against SE2 4.1.1.97 (Steam). "Confirmed" means seen in the game's decompiled
code; "unconfirmed" means it still needs checking in game.

## How doable is it?

| Part | Doable? | Why |
|---|---|---|
| **1. Map planets as you fly** | **Yes, high confidence** | The game lets any code ask a planet for the height, biome and material at any point (confirmed). |
| **2. Store maps locally** | **Yes** | Plain files in the plugin's own folder, a few MB per planet. |
| **3. View with a key press** | **Yes** | Same Avalonia UI approach as the Stats tab and GPS panel, opened by a free key (Home is unbound by the game). |
| **4. Points of interest and waypoints** | **Yes, mostly** | GPS markers and the player's "discoveries" are readable on your PC (confirmed). Faction-mates' positions are not (see 6). |
| **5. Works on a server (map only you)** | **Yes** | Everything in 1-4 runs on your PC only. |
| **6. Auto-share with your faction via a dedicated server** | **Possible, but the hard part** | The game has no plugin messaging channel (confirmed), so the server would need its own copy of the plugin and its own way to pass map data. See "Sharing" below. |

**In short:** a single-player/local map is a solid, medium-sized plugin, bigger than Ship Stats.
Faction sharing is roughly as much work again, and needs the server owner to install a server
plugin. I'd build it in that order.

## What the game gives us (research)

### Planet surface - confirmed
- `VoxelPlanetComponent` (namespace `Keen.VRage.Voxels.Components`):
  - `QueryMaterialAndBiome(Vector3 local, int lod, bool pinned)` gives `MaterialQueryResult` { `BiomeKey`, `MaterialKey`, `SampledHeight` }.
  - `QuerySurfacePosition(Vector3 local, out SampledPlanetPosition p, int lod, bool pinned)` gives the surface point, `SampledHeight`, `Normal` (slope, for hill shading) and `GetGeographic(out latitude, out longitude)`.
  - `SphericalToVector3(r, theta, phi)` goes from a map position back to a planet point.
  - `QueryVoxelMaterial(...)` gives the material definition (only its `Name`; there's no colour field).
  - `Radius`, `ZeroGroundRadius`, `Generator` (planet settings, `IsMoon`).
- **Where the answers come from:** the planet's *generator* (`PlanetStorageProvider`), not the loaded terrain. Any point can be sampled, even far away. One consequence: the plugin could map a whole planet at once. "Mapping as you fly" is therefore a design choice, a fog-of-war that clears where you've been, not a technical limit. Player digging and built structures aren't in the generator, so they won't appear in the terrain.
- **Water:** `PlanetaryWaterComponent.OceanLevelRadius` (`Keen.VRage.Water.Components`), for drawing oceans.
- **Finding the planet you're over:** `PlanetTrackerSessionComponent.TryGetClosestPlanet` / `TryFindPlanetAndSurface`. Ship Stats' ground altimeter already uses these.
- **Unconfirmed:** the cost per sample (the cookbook suggests `lod 2, pinned:false` for bulk sampling), and which thread the queries are safe on.

### The game's own map - confirmed
- The map is a **tab inside the terminal screen** (`MapTabViewModel`), not its own screen. It shows GPS markers, fast-travel points and contracts. **It doesn't draw planet surfaces.**
- **Our map:** best as its own full-screen overlay opened by a key. A later option is a "Planet map" tab beside the game's map, added the same way Ship Stats adds its tab.

### Points of interest - confirmed unless noted
- **Your GPS markers:** `GPSMarkersData.GPSMarkers` for the local player: `Name`, `Position`, `Color`, `ShowOnMap`, `Hidden`, `GPSMarkerType`. The active waypoint is the `[igm … wp=1]` tag from Improved GPS Markers.
- **Discoveries:** `DiscoveriesClientSessionComponent.GetLocalPlayerDiscoveries().Discoveries`. Each has an `IDiscoverable` (`EntityDiscoverable`, `PlanetDiscoverable`, `ProceduralVolumeDiscoverable`, `SimpleDiscoverable`, `FastTravelFieldDiscoverable`) and a `State`. Which of these count as "stations / encounters" is unconfirmed.
- **Contracts and fast-travel markers:** separate lists the game's GPS screen reads. They can be reached the same way.
- **The plugin's own extras:** your position and heading, a breadcrumb trail of where you've flown, and the ships and stations you've seen.

### Factions - partly confirmed
- **Server side:** `FactionsSessionComponent` has `TryGetFactionOf(identity)` and `InSameFaction(a, b)`.
- **Your PC:** no faction component was found on the player's side. The *server* has to decide who shares with whom, which suits the sharing design below.

### Sharing - confirmed
- **No plugin messaging API:** nothing like SE1's `SendMessageTo` / `RegisterMessageHandler`.
- **Game networking:** the game's own "network story" calls need code generated at build time and the same code on the server. Not usable for a plugin without serious reverse-engineering.
- **Server plugins (likely):** the dedicated server is the same `SpaceEngineers2.exe`, and the game's plugin host (`Keen.VRage.Core.Plugins.PluginHost`, in the shared core, not the client) reads `-plugins:`. A server should therefore be able to load a plugin; a test run will confirm it.

## Design

### Phase 1 - local maps

**Recording**
- **How a map is stored:** each planet is a lat/long grid (an "equirectangular" map), split into tiles of e.g. 256×256 cells. Resolution is chosen per planet so that one cell is about 25-50 m. That gives roughly 8k×4k cells for a 60 km planet, saved only for the tiles you've actually revealed.
- **What gets sampled:** while you're within range of a planet, the plugin samples the ground in a circle around the point beneath you. The circle grows with altitude, for example a radius of altitude × 1.5, capped at around 3 km.
  - **Work limit:** about 200 samples per frame on the main game thread, so flying never stutters. Each sample stores height, biome key and material key, about 4 bytes per cell.
  - **Water:** taken from the ocean level.
- **Optional "reveal whole planet"** setting, for people who don't want fog-of-war. It's a simple variation, since the generator can answer anywhere.

**Storage**
- **Where:** `%APPDATA%\SpaceEngineers2\Maps\<world>\<planet>.map`, a small header plus compressed tiles.
- **Which world:** the world is identified by a hash of the save's identity, so no names or paths end up in folder names.
- **Saving:** maps are saved every minute and on exit. There's no internet access and no other files.

**Viewing (key: Home by default, rebindable)**
- **Layout:** a full-screen dark overlay with the planet map and pan/zoom (mouse drag, wheel).
- **Planet switching:** a list of planets you've mapped.
- **Colouring:** biome colours from a hand-picked palette, because the game has no map colours. Hill shading comes from height and slope. Height contours can be switched on, and water is blue.
- **Overlays:** your position and heading, the breadcrumb trail, GPS markers with their Improved GPS Markers colours and icons, the active waypoint highlighted, discoveries, contracts and fast-travel points.
- **Interaction:** click a spot to create a GPS marker there, using the game's own `GPSMarkersData.AddMarker`. Hovering shows coordinates, height and biome.
- **Drawing:** the map is drawn as images (one bitmap per tile at the current zoom), not thousands of shapes. That stays within the same Avalonia limits Ship Stats works under.

### Phase 2 - faction sharing via a dedicated server

You need two parts: the same plugin on players' PCs, plus a server plugin.

**Option A - a server-side map service (recommended)**
- **The service:** the server plugin keeps the merged map for each faction and runs a small, local-network-style data service on a port the server owner chooses.
- **Proving who you are:** the server plugin gives each player a private token **inside the game**. One way is a hidden personal GPS marker; the game already sends those only to that one player. The player's plugin then uses that token to talk to the service. Without the token, nobody can read a faction's map. The server checks `InSameFaction` for every request.
- **What travels:** only map tiles (height, biome, material) and the points a player *chooses* to share. Each tile carries a "last changed" time, so only new tiles move.
- **Cost:** the server owner opens one port and installs the server plugin. Players install nothing extra.

**Option B - no server plugin: export/import**
- A "share map" button writes a compressed map file. A teammate imports it and the maps merge. That's simple and safe, but manual, and could be built as Phase 1.5.

**Not recommended:**
- **Hiding data in GPS descriptions or antenna messages:** they're tiny (around 250 characters) and visible.
- **Hooking the game's own network stories:** fragile, and would break with game updates.
- **Any third-party web service:** it would send players' data off their PCs.

### Privacy and security (same rules as the other plugins)
- **Phase 1:** no internet and no data leaves the PC. The log stays free of planet names and positions.
- **Phase 2 data:** only map tiles and points you choose to share go out, and only to your own server. Everything is checked against faction membership on the server.
- **Phase 2 safety:**
  - The service only accepts the plugin's own message format, with size limits and rate limits.
  - A player can switch sharing off.
  - The server plugin doesn't keep the tokens anywhere a player can read.

## Risks and unknowns to check first

1. **Sampling cost and thread:** how many `QueryMaterialAndBiome` calls per frame before stutter, and whether they can run off the main thread. This needs a quick in-game timing test.
2. **Biome and material keys to colours:** whether the planet's generator lists its biomes and materials (the cookbook mentions `PlanetBiomeMapComponent.Definition.BiomeMap.SurfaceBiomes`). Otherwise the palette is built from the keys seen.
3. **A key to open the map:** Home is free in the game. It must not clash with other plugins (it should be configurable).
4. **Dedicated server loading `-plugins`:** test once on a local dedicated server.
5. **Faction membership and identity on the server:** `TryGetFactionOf` / `InSameFaction` need the player's `IdentityId`. That has to be mapped from the network client connecting, which is the trickiest bit of Option A.
6. **World identity:** a stable per-world key the plugin can read on both single player and a server.

## Suggested order

1. **Spike (1 session):**
   - sample under the ship and log timings;
   - draw one tile in a test window;
   - confirm the biome colour source.
2. **Phase 1 MVP:** recording, storage, and the map overlay with position, trail and GPS markers.
3. **Phase 1 polish:** discoveries and contracts, click-to-mark, contours, "reveal whole planet".
4. **Phase 1.5:** export/import sharing.
5. **Phase 2:** the server plugin and data service, token handshake and faction checks. Test on a local dedicated server with two clients.
