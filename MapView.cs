// =====================================================================================
// MapView.cs - the "Planet map" screen (Avalonia UI; no game code)
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   What you see when you open the map:
//     top bar     which planet, "Centre on me", fog of war on/off, settings (cog)
//     the map     drag to move, mouse wheel to zoom, right-click to put a GPS marker there
//     on the map  you (arrow), your trail, your GPS markers (the active waypoint ringed)
//     bottom      what's under the mouse: position, height, whether you've been there
//
//   The picture is drawn on a background thread (MapRenderer) about twice a second while
//   anything changes, then shown here. The game side gives this screen two helpers: one to
//   wait for a key press (to change the map key), and nothing else - all game work happens
//   in Game\.
// =====================================================================================
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace PlanetMaps;

public sealed class MapView : UserControl
{
    /// <summary>Set by the game side: waits for the next key press and reports its name (or null if cancelled).</summary>
    internal static Action<Action<string?>>? CaptureKey;

    /// <summary>Set by the game side: the current map key's short name, for the settings line.</summary>
    internal static Func<string>? KeyLabel;

    /// <summary>Set by the game side: stops waiting for a key press (the screen closed).</summary>
    internal static Action? CancelCaptureKey;

    /// <summary>Short log messages from the screen (no names or positions).</summary>
    internal static Action<string>? Log;

    private const int MaxRenderWidth = 1600, MaxRenderHeight = 1000;
    private const int MaxMarkerDots = 40, MaxMarkerLabels = 20, MaxTrailPoints = 240, MaxTrailLines = 24;

    private readonly ComboBox _planetBox = new() { MinWidth = 180 };
    private readonly CheckBox _fogBox = new() { Content = "Fog of war", Foreground = Text() };
    private readonly Button _settingsButton;
    private readonly Border _settingsPanel;
    private readonly Button _keyButton = new();
    private readonly TextBlock _revealText = new() { Foreground = Dim(), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = new() { Foreground = Dim(), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _hover = new() { Foreground = Text(), FontSize = 13 };
    // Two pictures on top of each other: a new one goes in front, and the previous one stays
    // visible behind it until the new one has loaded (the game's UI loads pictures a moment
    // after they're first shown). Each remembers which part of the map it shows, so dragging
    // and zooming just slide and stretch them until the next picture is ready.
    private readonly Image _back = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly Image _front = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private MapViewport? _backView, _frontView;
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Border _surface;                      // the map area (takes the mouse)
    private readonly Border _markPopup;
    private readonly TextBox _markName = new() { Width = 200, Text = "Map marker" };

    private PlanetMap? _map;
    private string? _planetKey;
    private double _lat, _lon, _radPerPixel = 0.01;
    private bool _follow = true, _viewSet;
    private bool _dragging;
    private Point _dragFrom;
    private (double Lat, double Lon) _markAt;

    private DispatcherTimer? _timer;
    private bool _rendering, _dirty = true;
    private long _lastRender, _renderedVersion = -1;
    private int _knownPlanets = -1;
    private static bool _loggedFirstFrame;
    private bool _counted;                               // counted as "a map screen is open"
    private PlayerSpot? _drawnPlayer;                    // what the overlay last showed
    private MapMarker[]? _drawnMarkers;

    public MapView()
    {
        _settingsButton = SmallButton("⚙", () => _settingsPanel!.IsVisible = !_settingsPanel.IsVisible);
        ToolTip.SetTip(_settingsButton, "Map settings");

        // ---- top bar
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(10, 8) };
        bar.Children.Add(new TextBlock { Text = "PLANET", Foreground = Dim(), VerticalAlignment = VerticalAlignment.Center });
        bar.Children.Add(_planetBox);
        bar.Children.Add(SmallButton("Centre on me", () => { _follow = true; _viewSet = false; _dirty = true; }));
        bar.Children.Add(_fogBox);
        bar.Children.Add(_settingsButton);
        bar.Children.Add(_status);
        _planetBox.SelectionChanged += (_, _) => Safe(() =>
        {
            if (_planetBox.SelectedItem is ComboBoxItem { Tag: string key } && key != _planetKey)
                ShowPlanet(key, follow: MapState.Player?.PlanetKey == key);
        });
        _fogBox.IsChecked = Settings.Fog;
        _fogBox.IsCheckedChanged += (_, _) => Safe(() =>
        {
            bool on = _fogBox.IsChecked == true;
            if (on == Settings.Fog) return;
            Settings.SetFog(on);      // only changes how the map is drawn; your exploration is kept
            _dirty = true;
        });

        // ---- settings panel (hidden until the cog is pressed)
        var settings = new StackPanel { Spacing = 8 };
        settings.Children.Add(new TextBlock { Text = "MAP SETTINGS", Foreground = Dim(), FontSize = 11 });
        var keyRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        keyRow.Children.Add(new TextBlock { Text = "Open/close map key:", Foreground = Text(), VerticalAlignment = VerticalAlignment.Center });
        _keyButton.Click += (_, _) => Safe(StartKeyChange);
        keyRow.Children.Add(_keyButton);
        settings.Children.Add(keyRow);
        var revealRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        revealRow.Children.Add(new TextBlock { Text = "Without a scanner, you sense", Foreground = Text(), VerticalAlignment = VerticalAlignment.Center });
        revealRow.Children.Add(SmallButton("-", () => { Settings.SetReveal(Settings.RevealMetres - (Settings.RevealMetres > 1000 ? 500 : 100)); UpdateSettingsText(); }));
        revealRow.Children.Add(_revealText);
        revealRow.Children.Add(SmallButton("+", () => { Settings.SetReveal(Settings.RevealMetres + (Settings.RevealMetres >= 1000 ? 500 : 100)); UpdateSettingsText(); }));
        revealRow.Children.Add(new TextBlock { Text = "around you (with scanners on the ship, their range is used)", Foreground = Text(), VerticalAlignment = VerticalAlignment.Center });
        settings.Children.Add(revealRow);
        settings.Children.Add(SmallButton("Clear my trail on this planet", () => { _map?.ClearTrail(); _dirty = true; }));
        settings.Children.Add(new TextBlock
        {
            Text = "Maps are kept on this PC only: %APPDATA%\\SpaceEngineers2\\PlanetMaps",
            Foreground = Dim(), FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxWidth = 420,
        });
        _settingsPanel = new Border
        {
            Child = settings, IsVisible = false, Padding = new Thickness(12), Margin = new Thickness(10, 0, 10, 8),
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x14, 0x19, 0x20)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left,
        };
        UpdateSettingsText();

        // ---- "put a marker here" popup
        var markRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        markRow.Children.Add(_markName);
        markRow.Children.Add(SmallButton("Add GPS marker", AddMarker));
        markRow.Children.Add(SmallButton("Cancel", () => _markPopup!.IsVisible = false));
        _markPopup = new Border
        {
            Child = markRow, IsVisible = false, Padding = new Thickness(8),
            Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x14, 0x19, 0x20)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };

        // ---- the map area
        var layers = new Grid { ClipToBounds = true };
        layers.Children.Add(_back);
        layers.Children.Add(_front);
        layers.Children.Add(_overlay);
        layers.Children.Add(_markPopup);
        _surface = new Border { Child = layers, Background = new SolidColorBrush(Color.FromRgb(8, 10, 14)), Focusable = true };
        _surface.PointerPressed += (_, e) => Safe(() => OnPressed(e));
        _surface.PointerReleased += (_, _) => _dragging = false;
        _surface.PointerMoved += (_, e) => Safe(() => OnMoved(e));
        _surface.PointerWheelChanged += (_, e) => Safe(() => OnWheel(e));
        _surface.PropertyChanged += (_, e) => { if (e.Property == BoundsProperty) _dirty = true; };

        var root = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(12, 15, 20)) };
        var top = new StackPanel();
        top.Children.Add(bar);
        top.Children.Add(_settingsPanel);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        var bottom = new Border { Child = _hover, Padding = new Thickness(10, 6) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(_surface);
        Content = root;

        AttachedToVisualTree += (_, _) => Safe(Start);
        // Screen closed or hidden: stop counting as open, stop the redraw timer, stop waiting for a key press.
        DetachedFromVisualTree += (_, _) => Safe(() => { SetCounted(false); _timer?.Stop(); _timer = null; CancelCaptureKey?.Invoke(); UpdateSettingsText(); });
    }

    // ---------------------------------------------------------------- lifecycle

    private void Start()
    {
        _timer?.Stop();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => Safe(Tick);
        _timer.Start();
        _dirty = true;
        Tick();
    }

    /// <summary>
    /// Counts this screen as "open" only while it's really on screen. The game can keep a
    /// closed terminal tab alive but hidden; counting that as open would keep the plugin
    /// mapping terrain and redrawing in the background, which made the game lag.
    /// </summary>
    private void SetCounted(bool on)
    {
        if (on == _counted) return;
        _counted = on;
        if (on) MapState.ViewOpened(); else MapState.ViewClosed();
    }

    private void Tick()
    {
        bool visible = IsEffectivelyVisible && TopLevel.GetTopLevel(this) != null;
        SetCounted(visible);
        if (!visible)
            return;                     // hidden: do nothing at all until it's shown again
        RefreshPlanetList();
        if (_map == null)
        {
            _status.Text = MapState.Planets.IsEmpty ? "Go near a planet to start its map." : "";
            return;
        }

        var me = MapState.Player;
        if (_follow && me != null && me.PlanetKey == _planetKey && (Math.Abs(me.Lat - _lat) > 1e-7 || Math.Abs(me.Lon - _lon) > 1e-7))
        {
            _lat = me.Lat; _lon = me.Lon;
            _dirty = true;
        }
        if (!_viewSet)
            SetDefaultZoom();

        // Redraw when the view moved (at most 4 times a second) or when new terrain, fog or
        // markers arrived (at most once a second) - never when nothing changed.
        long now = MapState.Now;
        bool newData = MapState.Version != _renderedVersion && now - _lastRender > 1000;
        bool moved = _dirty && now - _lastRender > 250;
        if ((moved || newData) && !_rendering)
            Render();
        else if (_frontView is { } fv && !_rendering && (!ReferenceEquals(MapState.Player, _drawnPlayer) || !ReferenceEquals(MapState.Markers, _drawnMarkers)))
            DrawOverlay(fv);            // you moved or markers changed: redraw just the shapes, not the picture
        ApplyTransforms();
        UpdateStatus();
    }

    private void RefreshPlanetList()
    {
        int count = MapState.Planets.Count;
        if (count == _knownPlanets)
        {
            if (_map != null && !MapState.Planets.ContainsKey(_map.Info.Key)) { _map = null; _planetKey = null; }
            return;
        }
        _knownPlanets = count;
        var items = MapState.Planets.Values.OrderBy(p => p.Info.Name)
            .Select(p => new ComboBoxItem { Content = p.Info.Name, Tag = p.Info.Key }).ToList();
        _planetBox.ItemsSource = items;
        string? want = _planetKey ?? MapState.Player?.PlanetKey ?? items.FirstOrDefault()?.Tag as string;
        var pick = items.FirstOrDefault(i => (string)i.Tag! == want);
        if (pick != null)
        {
            _planetBox.SelectedItem = pick;
            if ((string)pick.Tag! != _planetKey)
                ShowPlanet((string)pick.Tag!, follow: MapState.Player?.PlanetKey == want);
        }
    }

    private void ShowPlanet(string key, bool follow)
    {
        if (!MapState.Planets.TryGetValue(key, out var map))
            return;
        _map = map;
        _planetKey = key;
        _follow = follow;
        _viewSet = false;
        if (!follow) { _lat = 0; _lon = 0; }
        _markPopup.IsVisible = false;
        // Forget the other planet's pictures.
        (_front.Source as IDisposable)?.Dispose();
        (_back.Source as IDisposable)?.Dispose();
        _front.Source = _back.Source = null;
        _frontView = _backView = null;
        _overlay.Children.Clear();
        _dirty = true;
    }

    private void SetDefaultZoom()
    {
        if (_map == null || _surface.Bounds.Width < 10)
            return;
        _viewSet = true;
        // Following you: about 12 km across. Otherwise the whole planet.
        _radPerPixel = _follow && MapState.Player?.PlanetKey == _planetKey
            ? 12000 / _map.Info.BaseRadius / _surface.Bounds.Width
            : 2 * Math.PI / _surface.Bounds.Width;
        ClampZoom();
    }

    private void ClampZoom()
    {
        if (_map == null) return;
        double finest = 2 * Math.PI / MapGeo.CellsAround(_map.MaxLevel) / 4;   // up to 4 screen pixels per cell
        double widest = 2 * Math.PI / Math.Max(100, _surface.Bounds.Width);
        _radPerPixel = Math.Clamp(_radPerPixel, finest, widest);
        _lat = Math.Clamp(_lat, -Math.PI / 2, Math.PI / 2);
        _lon = MapGeo.WrapLon(_lon);
    }

    // ---------------------------------------------------------------- drawing

    private MapViewport Viewport(out double scale)
    {
        double w = Math.Max(1, _surface.Bounds.Width), h = Math.Max(1, _surface.Bounds.Height);
        scale = Math.Max(1, Math.Max(w / MaxRenderWidth, h / MaxRenderHeight));   // render smaller on huge screens
        return new MapViewport(_lat, _lon, _radPerPixel * scale, (int)Math.Max(1, w / scale), (int)Math.Max(1, h / scale));
    }

    private void Render()
    {
        if (_map == null || _surface.Bounds.Width < 10 || _surface.Bounds.Height < 10)
            return;
        var map = _map;
        var view = Viewport(out _);
        var shown = new MapViewport(_lat, _lon, _radPerPixel, (int)_surface.Bounds.Width, (int)_surface.Bounds.Height);
        bool fog = Settings.Fog;
        _rendering = true;
        _dirty = false;
        _lastRender = MapState.Now;
        _renderedVersion = MapState.Version;
        System.Threading.Tasks.Task.Run(() =>
        {
            byte[]? px = null;
            try
            {
                MapRenderer.RequestTiles(map, view);
                px = MapRenderer.Render(map, view, fog);
            }
            catch (Exception ex) { Log?.Invoke($"Map drawing failed: {ex.GetType().Name}: {ex.Message}"); }
            Dispatcher.UIThread.Post(() => Safe(() =>
            {
                _rendering = false;
                if (px != null && map == _map)
                    Show(px, view, shown);
            }));
        });
    }

    private void Show(byte[] px, MapViewport view, MapViewport shown)
    {
        // A brand-new bitmap each time, filled completely before it's shown (the game's UI reads it once).
        var bmp = new WriteableBitmap(new PixelSize(view.Width, view.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        using (var fb = bmp.Lock())
            Marshal.Copy(px, 0, fb.Address, Math.Min(px.Length, view.Width * view.Height * 4));
        (_back.Source as IDisposable)?.Dispose();   // two pictures old: no longer on screen
        _back.Source = _front.Source;
        _backView = _frontView;
        _front.Source = bmp;
        _frontView = shown;
        DrawOverlay(shown);
        ApplyTransforms();
        if (!_loggedFirstFrame) { _loggedFirstFrame = true; Log?.Invoke($"Map screen drew its first picture ({view.Width}x{view.Height})."); }
    }

    /// <summary>
    /// Slides and stretches each picture (and the shapes drawn over the front one) from the
    /// view it was drawn for to the view now on screen.
    /// </summary>
    private void ApplyTransforms()
    {
        Place(_front, _frontView);
        Place(_back, _backView);
        Place(_overlay, _frontView);
    }

    private void Place(Control c, MapViewport? drawn)
    {
        if (drawn is not { } d || _radPerPixel <= 0)
            return;
        double w = _surface.Bounds.Width, h = _surface.Bounds.Height;
        double s = d.RadPerPixel / _radPerPixel;
        double dx = MapGeo.WrapLon(d.CenterLon - _lon) / _radPerPixel;
        double dy = (_lat - d.CenterLat) / _radPerPixel;
        var m = new Matrix(s, 0, 0, s, w / 2 + dx - d.Width / 2.0 * s, h / 2 + dy - d.Height / 2.0 * s);
        if (c.RenderTransform is MatrixTransform old && old.Matrix == m)
            return;                     // unchanged: don't make the game's UI redraw for nothing
        c.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Absolute);
        c.RenderTransform = new MatrixTransform(m);
    }

    /// <summary>
    /// You, your trail and your markers, drawn as shapes over the picture. Kept to a few dozen
    /// shapes: the game's UI can't draw hundreds at once.
    /// </summary>
    private void DrawOverlay(MapViewport view)
    {
        _overlay.Children.Clear();
        _drawnPlayer = MapState.Player;
        _drawnMarkers = MapState.Markers;
        if (_map == null) return;
        double w = view.Width, h = view.Height;
        string key = _map.Info.Key;

        // Trail. The game's UI draws shapes from a small fixed store, and a line with too many
        // points - or with points far off the screen - overflows it and CRASHES the game. So:
        // only the stretches of trail that are on screen are drawn (a little past the edge, so
        // lines run off it cleanly), and those are thinned to a couple of hundred points in all.
        var trail = _map.Trail();
        const double Edge = 60;                  // how far past the screen edge a point still counts as "on screen"
        var runs = new List<List<Point>>();      // each run is one unbroken stretch of line
        List<Point>? run = null;
        Point? last = null;
        for (int i = 0; i < trail.Length; i++)
        {
            var (x, y) = view.ToScreen(trail[i].Lat, trail[i].Lon);
            bool sound = double.IsFinite(x) && double.IsFinite(y);
            bool onScreen = sound && x > -Edge && y > -Edge && x < w + Edge && y < h + Edge;
            var p = new Point(x, y);
            // A jump of more than half the map means the trail wrapped round its edge: break the line.
            if (!onScreen || (last is { } l && Math.Abs(l.X - p.X) > w / 2))
                run = null;
            if (onScreen)
            {
                if (run == null) runs.Add(run = new List<Point>());
                run.Add(p);
            }
            last = sound ? p : null;
        }
        int total = runs.Sum(r => r.Count);
        int step = Math.Max(1, (total + MaxTrailPoints - 1) / MaxTrailPoints);     // (rounded UP, so never more than the limit)
        var stroke = new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xD0, 0x40));
        int lines = 0;
        foreach (var each in runs)
        {
            if (each.Count < 2 || lines >= MaxTrailLines) continue;
            var thinned = new List<Point>();
            for (int i = 0; i < each.Count; i += step)
                thinned.Add(each[i]);
            if ((each.Count - 1) % step != 0)
                thinned.Add(each[^1]);           // always end where the stretch really ends
            _overlay.Children.Add(new Polyline { Points = thinned, Stroke = stroke, StrokeThickness = 2 });
            lines++;
        }

        // GPS markers on this planet that are in view: the waypoint first, then nearest the centre.
        var shown = MapState.Markers
            .Where(m => m.PlanetKey == key)
            .Select(m => (m, p: view.ToScreen(m.Lat, m.Lon)))
            .Where(t => t.p.X > -50 && t.p.Y > -50 && t.p.X < w + 50 && t.p.Y < h + 50)
            .OrderByDescending(t => t.m.Waypoint)
            .ThenBy(t => Math.Abs(t.p.X - w / 2) + Math.Abs(t.p.Y - h / 2))
            .Take(MaxMarkerDots)
            .ToList();
        for (int n = 0; n < shown.Count; n++)
        {
            var (m, (x, y)) = shown[n];
            var color = new SolidColorBrush(Color.FromRgb(m.R, m.G, m.B));
            double size = m.Waypoint ? 12 : 9;
            var dot = new Ellipse { Width = size, Height = size, Fill = color, Stroke = Brushes.Black, StrokeThickness = 1 };
            Canvas.SetLeft(dot, x - size / 2); Canvas.SetTop(dot, y - size / 2);
            _overlay.Children.Add(dot);
            if (m.Waypoint)
            {
                var ring = new Ellipse { Width = 22, Height = 22, Stroke = color, StrokeThickness = 2 };
                Canvas.SetLeft(ring, x - 11); Canvas.SetTop(ring, y - 11);
                _overlay.Children.Add(ring);
            }
            if (n >= MaxMarkerLabels) continue;
            var label = new TextBlock { Text = m.Name, Foreground = color, FontSize = 12, FontWeight = m.Waypoint ? FontWeight.Bold : FontWeight.Normal };
            Canvas.SetLeft(label, x + 8); Canvas.SetTop(label, y - 8);
            _overlay.Children.Add(label);
        }

        // You: an arrow pointing where you're heading.
        var me = MapState.Player;
        if (me != null && me.PlanetKey == key)
        {
            var (x, y) = view.ToScreen(me.Lat, me.Lon);
            var arrow = new Polygon
            {
                Points = new List<Point> { new(0, -11), new(7, 8), new(0, 4), new(-7, 8) },
                Fill = new SolidColorBrush(Color.FromRgb(0x40, 0xE0, 0xFF)), Stroke = Brushes.Black, StrokeThickness = 1.5,
                RenderTransform = new RotateTransform(me.Heading * 180 / Math.PI), RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Absolute),
            };
            Canvas.SetLeft(arrow, x); Canvas.SetTop(arrow, y);
            _overlay.Children.Add(arrow);
        }

        if (_markPopup.IsVisible)
        {
            var (x, y) = view.ToScreen(_markAt.Lat, _markAt.Lon);
            var cross = new Ellipse { Width = 10, Height = 10, Stroke = Brushes.White, StrokeThickness = 2 };
            Canvas.SetLeft(cross, x - 5); Canvas.SetTop(cross, y - 5);
            _overlay.Children.Add(cross);
        }
    }

    private void UpdateStatus()
    {
        if (_map == null) return;
        int level = MapRenderer.LevelFor(_map, _radPerPixel);
        int pending = _map.Wanted.Count;
        double km = _radPerPixel * _surface.Bounds.Width * _map.Info.BaseRadius / 1000;
        _status.Text = $"{km:0.#} km across · detail {level}/{_map.MaxLevel}" + (pending > 0 ? $" · mapping {pending} area{(pending == 1 ? "" : "s")}..." : "");
    }

    // ---------------------------------------------------------------- mouse

    private void OnPressed(PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint(_surface).Properties;
        var pos = e.GetPosition(_surface);
        if (props.IsRightButtonPressed && _map != null)
        {
            var view = new MapViewport(_lat, _lon, _radPerPixel, (int)_surface.Bounds.Width, (int)_surface.Bounds.Height);
            _markAt = view.ToMap(pos.X, pos.Y);
            if (Math.Abs(_markAt.Lat) > Math.PI / 2) return;
            _markPopup.Margin = new Thickness(Math.Min(pos.X + 12, Math.Max(0, _surface.Bounds.Width - 420)), Math.Min(pos.Y + 12, Math.Max(0, _surface.Bounds.Height - 50)), 0, 0);
            _markPopup.IsVisible = true;
            _markName.Focus();
            _markName.SelectAll();
            if (_frontView is { } fv) DrawOverlay(fv);
            return;
        }
        if (props.IsLeftButtonPressed)
        {
            _dragging = true;
            _dragFrom = pos;
            _surface.Focus();
        }
    }

    private void OnMoved(PointerEventArgs e)
    {
        var pos = e.GetPosition(_surface);
        if (_dragging && _map != null)
        {
            if (!e.GetCurrentPoint(_surface).Properties.IsLeftButtonPressed) { _dragging = false; return; }
            _lon -= (pos.X - _dragFrom.X) * _radPerPixel;
            _lat += (pos.Y - _dragFrom.Y) * _radPerPixel;
            _dragFrom = pos;
            _follow = false;
            _markPopup.IsVisible = false;
            ClampZoom();
            _dirty = true;
            ApplyTransforms();
        }
        ShowHover(pos);
    }

    private void OnWheel(PointerWheelEventArgs e)
    {
        if (_map == null) return;
        var pos = e.GetPosition(_surface);
        var view = new MapViewport(_lat, _lon, _radPerPixel, (int)_surface.Bounds.Width, (int)_surface.Bounds.Height);
        var (aLat, aLon) = view.ToMap(pos.X, pos.Y);
        _radPerPixel *= e.Delta.Y > 0 ? 1 / 1.25 : 1.25;
        ClampZoom();
        if (!_follow)
        {
            // Keep the spot under the mouse where it is.
            _lat = aLat + (pos.Y - _surface.Bounds.Height / 2) * _radPerPixel;
            _lon = aLon - (pos.X - _surface.Bounds.Width / 2) * _radPerPixel;
            ClampZoom();
        }
        _viewSet = true;
        _dirty = true;
        _markPopup.IsVisible = false;
        ApplyTransforms();
        e.Handled = true;
    }

    private void ShowHover(Point pos)
    {
        if (_map == null) { _hover.Text = ""; return; }
        var view = new MapViewport(_lat, _lon, _radPerPixel, (int)_surface.Bounds.Width, (int)_surface.Bounds.Height);
        var (lat, lon) = view.ToMap(pos.X, pos.Y);
        if (Math.Abs(lat) > Math.PI / 2) { _hover.Text = ""; return; }
        string where = $"{Math.Abs(lat * 180 / Math.PI):0.00}°{(lat >= 0 ? "N" : "S")}  {Math.Abs(lon * 180 / Math.PI):0.00}°{(lon >= 0 ? "E" : "W")}";
        string height = "height not mapped yet";
        TerrainTile? c = null; TileKey k = default;
        for (int level = MapRenderer.LevelFor(_map, _radPerPixel); level >= 0; level--)
        {
            if (_map.TryCell(level, MapGeo.Column(level, lon), MapGeo.Row(level, lat), ref c, ref k, out var hv, out _))
            {
                double aboveSea = _map.DecodeHeight(hv) - _map.SeaHeight;
                bool water = _map.DecodeHeight(hv) < _map.OceanHeight;
                height = water ? $"water, {(_map.OceanHeight - _map.DecodeHeight(hv)):#,0} m deep" : $"{aboveSea:#,0} m above sea level";
                break;
            }
        }
        string seen = !Settings.Fog ? "" : _map.IsRevealed(lat, lon) ? " · explored" : " · not explored";
        double distance = MapState.Player is { } me && me.PlanetKey == _map.Info.Key
            ? MapGeo.Angle(me.Lat, me.Lon, lat, lon) * _map.Info.BaseRadius : double.NaN;
        string far = double.IsFinite(distance) ? $" · {(distance >= 10000 ? $"{distance / 1000:0.#} km" : $"{distance:#,0} m")} from you" : "";
        _hover.Text = $"{where} · {height}{seen}{far}   (drag to move, wheel to zoom, right-click to add a GPS marker)";
    }

    private void AddMarker()
    {
        _markPopup.IsVisible = false;
        if (_map == null) return;
        string name = (_markName.Text ?? "").Trim();
        if (name.Length == 0) name = "Map marker";
        if (name.Length > 64) name = name[..64];
        MapState.MarkRequests.Enqueue(new MarkRequest(_map.Info.Key, _markAt.Lat, _markAt.Lon, name));
        if (_frontView is { } fv) DrawOverlay(fv);
    }

    // ---------------------------------------------------------------- settings

    private void StartKeyChange()
    {
        if (CaptureKey == null) return;
        _keyButton.Content = "Press a key... (Esc cancels)";
        CaptureKey(name => Dispatcher.UIThread.Post(() => Safe(() =>
        {
            if (name != null) Settings.SetKey(name);
            UpdateSettingsText();
        })));
    }

    private void UpdateSettingsText()
    {
        _keyButton.Content = $"{KeyLabel?.Invoke() ?? Settings.Key} (click to change)";
        int m = Settings.RevealMetres;
        _revealText.Text = m >= 1000 ? $"{m / 1000.0:0.#} km" : $"{m} m";
    }

    // ---------------------------------------------------------------- helpers

    private static IBrush Text() => new SolidColorBrush(Color.FromRgb(0xE6, 0xEC, 0xF0));
    private static IBrush Dim() => new SolidColorBrush(Color.FromRgb(0x9A, 0xA6, 0xB0));

    private Button SmallButton(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(8, 3), VerticalAlignment = VerticalAlignment.Center };
        b.Click += (_, _) => Safe(click);
        return b;
    }

    private static void Safe(Action a)
    {
        try { a(); }
        catch (Exception ex) { Log?.Invoke($"Map screen error: {ex.GetType().Name}: {ex.Message}"); }
    }
}
