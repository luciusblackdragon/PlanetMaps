// =====================================================================================
// Game\MapTab.cs - adds "Planet map" next to the game's own map in the terminal screen
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   The game's terminal screen has a "Map" section with tabs (GPS, star map, players).
//   Whenever the game builds that list of tabs, this adds one more, "Planet map", which
//   shows MapView.cs. The game's own tabs are left exactly as they were.
// =====================================================================================
using System.Reflection;
using Keen.Game2.Client.UI.TerminalScreen;
using Keen.Game2.Simulation.StreamedUI;
using Keen.VRage.Library.Localization;
using SE2Core;

namespace PlanetMaps.Game;

internal static class MapTab
{
    public const string TabId = "Map/PlanetMap";
    private const string TabTitle = "Planet map";

    private static Feature _feature = null!;
    private static PropertyInfo? _subScreens;    // TerminalScreenViewModel.SubScreens (private setter)
    private static PropertyInfo? _header;        // TerminalSubScreen.LocalizedHeader (private setter)
    private static FieldInfo? _headerKey;        // TerminalSubScreen._header (the text's key)
    private static MethodInfo? _notify;          // TerminalSubScreen.OnPropertyChanged
    private static bool _logged;

    public static void Declare(Feature f)
    {
        _feature = f;
        f.Postfix(typeof(TerminalScreenViewModel), "BuildScreenTree", typeof(MapTab), nameof(BuildScreenTreePostfix));
        f.Postfix(typeof(TerminalSubScreen), "RefreshLocalizedHeader", typeof(MapTab), nameof(RefreshHeaderPostfix));
        _subScreens = f.NeedProperty(typeof(TerminalScreenViewModel), "SubScreens");
        _header = f.NeedProperty(typeof(TerminalSubScreen), "LocalizedHeader");
        _headerKey = f.NeedField(typeof(TerminalSubScreen), "_header");
        _notify = f.NeedMethod(typeof(TerminalSubScreen), "OnPropertyChanged") as MethodInfo;
        f.Need("tab list can be replaced", () => _subScreens?.SetMethod != null && _header?.SetMethod != null);
    }

    /// <summary>Runs right after the game builds the terminal's tabs: adds ours to the Map section.</summary>
    private static void BuildScreenTreePostfix(TerminalScreenViewModel __instance) => _feature.Run(() =>
    {
        if (_subScreens!.GetValue(__instance) is not IReadOnlyList<TerminalSubScreen> existing)
            return;
        if (existing.Any(x => x != null && x.Id.Value == TabId))
            return; // already there

        var map = existing.FirstOrDefault(x => x != null && x.Id.Category.Value == "Map")?.Category;
        if (map == null)
        {
            if (!_logged) { _logged = true; Log.Write("The game's Map section wasn't found - Planet map tab not added."); }
            return;
        }
        var key = existing.Where(x => x != null && x.Category == map).Select(x => _headerKey!.GetValue(x)).OfType<LocKey>().FirstOrDefault();
        var tab = new TerminalSubScreen(map, new TerminalScreenId(TabId), key, true, typeof(MapView), _ => new MapView());
        SetHeader(tab);

        var list = existing.ToList();
        int first = list.FindIndex(x => x != null && x.Category == map);
        list.Insert(first < 0 ? list.Count : first, tab);   // first in the Map section
        _subScreens.SetValue(__instance, list.ToArray());
        if (!_logged) { _logged = true; Log.Write("Planet map tab added to the terminal's Map section."); }
    });

    private static void RefreshHeaderPostfix(TerminalSubScreen __instance) => _feature.Run(() =>
    {
        if (__instance.Id.Value == TabId)
            SetHeader(__instance);
    });

    private static void SetHeader(TerminalSubScreen tab)
    {
        _header?.SetValue(tab, TabTitle);
        _notify?.Invoke(tab, new object?[] { "LocalizedHeader" });
    }
}
