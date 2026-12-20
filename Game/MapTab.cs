// =====================================================================================
// Game\MapTab.cs - adds the "Planet Map" section and its tab to the terminal screen
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   The game's terminal screen has a row of sections (Character, Grid, Build, Map...), each
//   with tabs. Whenever the game builds that list, this adds one more section, "Planet Map",
//   holding one tab that shows MapView.cs. The game's own sections and tabs are left exactly
//   as they were.
//   Why not the game's Map section: while any of ITS tabs is showing, the game draws the 3D
//   system map behind the whole screen and makes the panels see-through for it.
// =====================================================================================
using System.Reflection;
using Keen.Game2.Client.UI.TerminalScreen;
using Keen.Game2.Simulation.StreamedUI;
using Keen.VRage.Library.Localization;
using SE2Core;

namespace PlanetMaps.Game;

internal static class MapTab
{
    // The tab lives in a section of its own, NOT in the game's Map section: while any tab of
    // the Map section is showing, the game draws its 3D system map behind the whole screen and
    // makes every panel see-through for it. In its own section the planet map looks like any
    // other tab. (If the section can't be made, it falls back to the Map section.)
    private const string SectionId = "PlanetMap", SectionTitle = "Planet Map";
    public const string TabId = SectionId + "/Map";

    /// <summary>The id the tab actually has (differs from TabId only in the Map-section fallback). The map key opens this.</summary>
    public static string ActiveId { get; private set; } = TabId;
    private const string TabTitle = "Planet map";

    private static Feature _feature = null!;
    private static PropertyInfo? _subScreens;    // TerminalScreenViewModel.SubScreens (private setter)
    private static PropertyInfo? _header;        // TerminalSubScreen.LocalizedHeader (private setter)
    private static FieldInfo? _headerKey;        // TerminalSubScreen._header (the text's key)
    private static MethodInfo? _notify;          // TerminalSubScreen.OnPropertyChanged
    private static PropertyInfo? _categories;    // TerminalScreenViewModel.Categories (private setter) - optional
    private static PropertyInfo? _sectionHeader; // TerminalCategoryTab.LocalizedHeader (private setter) - optional
    private static MethodInfo? _sectionNotify;   // TerminalCategoryTab.OnPropertyChanged - optional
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
        // For a section of our own. Optional: without these the tab goes in the Map section.
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        _categories = typeof(TerminalScreenViewModel).GetProperty("Categories", any);
        _sectionHeader = typeof(TerminalCategoryTab).GetProperty("LocalizedHeader", any);
        _sectionNotify = typeof(TerminalCategoryTab).GetMethod("OnPropertyChanged", any);
        if (typeof(TerminalCategoryTab).GetMethod("RefreshLocalizedHeader", any) != null)
            f.Postfix(typeof(TerminalCategoryTab), "RefreshLocalizedHeader", typeof(MapTab), nameof(RefreshSectionPostfix));
        f.Need("tab list can be replaced", () => _subScreens?.SetMethod != null && _header?.SetMethod != null);
    }

    /// <summary>Runs right after the game builds the terminal's tabs: adds ours to the Map section.</summary>
    private static void BuildScreenTreePostfix(TerminalScreenViewModel __instance) => _feature.Run(() =>
    {
        if (_subScreens!.GetValue(__instance) is not IReadOnlyList<TerminalSubScreen> existing)
            return;
        if (existing.Any(x => x != null && x.Id.Value.EndsWith("/PlanetMap", StringComparison.Ordinal) || x != null && x.Id.Value == TabId))
            return; // already there

        // A text key is needed for any title; borrow one, then show our own titles.
        var key = existing.Where(x => x != null).Select(x => _headerKey!.GetValue(x)).OfType<LocKey>().FirstOrDefault();
        var list = existing.ToList();

        // First choice: a section of our own, last in the row of sections.
        TerminalCategoryTab? section = null;
        if (_categories?.SetMethod != null && _sectionHeader?.SetMethod != null
            && _categories.GetValue(__instance) is IReadOnlyList<TerminalCategoryTab> sections)
        {
            section = sections.FirstOrDefault(c => c != null && c.Id.Value == SectionId);
            if (section == null)
            {
                section = new TerminalCategoryTab(new TerminalCategoryId(SectionId), key, true);
                SetSectionHeader(section);
                _categories.SetValue(__instance, sections.Append(section).ToArray());
            }
        }
        bool own = section != null;
        // Otherwise: the game's Map section (works, but the game's system map shows behind it).
        section ??= existing.FirstOrDefault(x => x != null && x.Id.Category.Value == "Map")?.Category;
        if (section == null)
        {
            if (!_logged) { _logged = true; Log.Write("No section could be made or found for the Planet map tab - not added."); }
            return;
        }
        // (A tab's id decides which section the game files it under, so it must match.)
        string id = own ? TabId : "Map/PlanetMap";
        var tab = new TerminalSubScreen(section, new TerminalScreenId(id), key, true, typeof(MapView), _ => new MapView());
        SetHeader(tab);
        ActiveId = id;
        if (own)
            list.Add(tab);
        else
        {
            int first = list.FindIndex(x => x != null && x.Category == section);
            list.Insert(first < 0 ? list.Count : first, tab);   // first in the Map section
        }
        _subScreens.SetValue(__instance, list.ToArray());
        if (!_logged) { _logged = true; Log.Write(own ? "Planet map tab added to the terminal in its own \"Planet Map\" section." : "Planet map tab added to the terminal's Map section (its own section could not be made)."); }
    });

    private static void RefreshSectionPostfix(TerminalCategoryTab __instance) => _feature.Run(() =>
    {
        if (__instance.Id.Value == SectionId)
            SetSectionHeader(__instance);
    });

    private static void SetSectionHeader(TerminalCategoryTab section)
    {
        _sectionHeader?.SetValue(section, SectionTitle);
        _sectionNotify?.Invoke(section, new object?[] { "LocalizedHeader" });
    }

    private static void RefreshHeaderPostfix(TerminalSubScreen __instance) => _feature.Run(() =>
    {
        if (__instance.Id.Value == TabId || __instance.Id.Value == "Map/PlanetMap")
            SetHeader(__instance);
    });

    private static void SetHeader(TerminalSubScreen tab)
    {
        _header?.SetValue(tab, TabTitle);
        _notify?.Invoke(tab, new object?[] { "LocalizedHeader" });
    }
}
