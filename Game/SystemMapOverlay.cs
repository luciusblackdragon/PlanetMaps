// Game\SystemMapOverlay.cs - keeps the game's "You are here" box off the planet map.
//
//   The game's Map section has a layer of its own that sits over every tab in the section. On
//   the system map it shows a "You are here" box at your position in space, moved to the right
//   place sixty times a second. That layer knows nothing about this plugin's Planet map tab,
//   so the box stayed on screen there too, pointing at nothing.
//
//   This runs right after each of those sixty-a-second updates and, only while the planet map
//   is the tab being shown, hides the box again. On the game's own tabs nothing is changed.
//   UI thread.

using System.Reflection;
using Avalonia.Controls;
using Keen.Game2.Client.UI.MapScreen;
using SE2Core;

namespace PlanetMaps.Game;

internal static class SystemMapOverlay
{
    private static Feature _feature = null!;
    private static FieldInfo _box = null!;       // the layer's "You are here" box (not public in the game)

    public static void Declare(Feature f)
    {
        _feature = f;
        f.Postfix(typeof(MapOverlayView), "OnFrameUpdate", typeof(SystemMapOverlay), nameof(AfterUpdate));
        _box = f.NeedField(typeof(MapOverlayView), "PART_YouAreHereOverlay");
    }

    private static void AfterUpdate(MapOverlayView __instance) => _feature.Run(() =>
    {
        if (MapState.ViewOpen && _box.GetValue(__instance) is Control { IsVisible: true } box)
            box.IsVisible = false;
    });
}
