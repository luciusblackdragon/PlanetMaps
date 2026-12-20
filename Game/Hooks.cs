// =====================================================================================
// Game\Hooks.cs - the list of the plugin's features
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   The plugin is split into separate "features", each switched on on its own. Before a
//   feature is switched on, the plugin checks that every part of the game it relies on is
//   still there; if a game update has changed something, only that feature stays off (and
//   the log says why) - the game and the other features carry on normally.
//
//   The features:
//     Mapping          records where you've been and asks the game for terrain (Game\Tracker.cs)
//     Planet map tab   the map screen in the terminal's Map section (Game\MapTab.cs)
//     Map key          the key that opens/closes the map (Game\MapKey.cs) - needs the tab
// =====================================================================================
using SE2Core;

namespace PlanetMaps.Game;

[FeatureDeclarations]
internal static class Hooks
{
    public static Feature Mapping = null!, Tab = null!, Key = null!, Overlay = null!;

    public static void Declare()
    {
        Mapping = Feature.Define("Mapping (fog of war, terrain, markers)", Tracker.Declare);
        Tab = Feature.Define("Planet map tab (terminal)", MapTab.Declare);
        Key = Feature.Define("Map key (open/close)", MapKey.Declare, Tab);
        Overlay = Feature.Define("No system-map 'You are here' box on the planet map", SystemMapOverlay.Declare, Tab);
    }

    /// <summary>Once a second, on the game's thread.</summary>
    public static void Tick()
    {
        MapKey.Tick();
        Tracker.Tick();
    }
}
