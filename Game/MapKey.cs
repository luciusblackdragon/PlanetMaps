// =====================================================================================
// Game\MapKey.cs - the key that opens and closes the map (and changing it)
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   The plugin watches the keyboard the same way the game does. When the map key
//   (Insert unless you've changed it) is pressed:
//     - if you're typing in a text box, nothing happens;
//     - otherwise it opens the terminal straight on the "Planet map" tab, or closes it if
//       the map is already showing - just like the game's own screen keys.
//   It uses the game's own "open the terminal at this tab" route, so seated or on foot
//   works the same as the game's keys.
//
//   CHANGING THE KEY: in the map's settings (cog), "click to change", then press any key.
//   Esc cancels. The new key is saved in settings.txt and works straight away.
// =====================================================================================
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Keen.Game2.Client.GameSystems.Interaction;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.UI.TerminalScreen;
using Keen.Game2.Client.WorldObjects.Shared;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Input;
using Keen.VRage.DCS.Components;
using Keen.VRage.Input;
using Keen.VRage.Input.EngineComponents;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace PlanetMaps.Game;

internal static class MapKey
{
    private static Feature _feature = null!;       // the "Map key" feature (an error here switches only the key off)
    // _hooked: keyboard listener installed; _wasDown: key was down last frame (to catch the press only once).
    private static bool _hooked, _wasDown, _loggedOpen;
    private static string _keyName = "";           // the key name last turned into _key (re-done when the setting changes)
    private static DigitalInput _key;

    // Changing the key: every keyboard key the game knows, by name.
    private static (string Name, DigitalInput Input)[]? _allKeys;
    private static volatile Action<string?>? _capture;
    private static bool[] _heldAtCaptureStart = Array.Empty<bool>();

    public static void Declare(Feature f)
    {
        _feature = f;
        f.NeedType(typeof(TerminalControllerSessionComponent).FullName!);
        f.NeedType(typeof(PlayerKeybindsInputHandlerDefinition.TerminalScreenIdSelection).FullName!);
    }

    /// <summary>Called once a second by the plugin: hooks the keyboard as soon as the game's input is ready.</summary>
    public static void Tick() => _feature.Run(() =>
    {
        if (_hooked)
            return;
        var input = Singleton<VRageCore>.Instance.Engine?.TryGet<InputEngineComponent>();
        if (input?.DeviceManager == null)
            return;
        input.DeviceManager.OnBeforeProcessInput += OnInput;
        _hooked = true;
        MapView.CaptureKey = BeginCapture;
        MapView.CancelCaptureKey = () => _capture = null;
        MapView.KeyLabel = () => Short(Settings.Key);
        Log.Write($"Map key ready ({Short(Settings.Key)}).");
    });

    /// <summary>Stops listening to the keyboard (plugin shutting down).</summary>
    public static void Unhook()
    {
        try
        {
            if (_hooked && Singleton<VRageCore>.Instance.Engine?.TryGet<InputEngineComponent>()?.DeviceManager is { } dm)
                dm.OnBeforeProcessInput -= OnInput;
        }
        catch { }
        _hooked = false;
    }

    private static string Short(string name)
    {
        int sep = name.IndexOf("::", StringComparison.Ordinal);
        return sep < 0 ? name : name[(sep + 2)..];
    }

    /// <summary>The map key, re-read whenever the setting changes.</summary>
    private static DigitalInput Key()
    {
        string name = Settings.Key;
        if (name != _keyName)
        {
            _keyName = name;
            var id = name.StartsWith("Mouse::", StringComparison.Ordinal) ? MouseInputs.TryGetInputFromName(name) : KeyboardInputs.TryGetInputFromName(name);
            if (id is InputId value && value.Type == InputType.Digital)
                _key = new DigitalInput(value);
            else
            {
                Log.Write($"Map key '{name}' isn't a key the game knows - using {Short(Settings.DefaultKey)}.");
                _key = KeyboardInputs.Insert;
            }
        }
        return _key;
    }

    // ---------------------------------------------------------------- every input frame

    private static void OnInput(InputDeviceManager dm) => _feature.Run(() =>
    {
        var keyboard = dm.Keyboard;
        if (keyboard == null)
            return;

        if (_capture is { } done)
        {
            Capture(dm, done);
            return;
        }

        var key = Key();
        bool down = key.Id.GenericClass == GenericDeviceClass.Mouse ? dm.Mouse?.GetDigitalState(key) == true : keyboard.GetDigitalState(key);
        bool pressed = down && !_wasDown;
        _wasDown = down;
        if (!pressed)
            return;

        // Typing in a text box? Then the key is just a letter, not "open the map".
        Dispatcher.UIThread.Post(() => _feature.Run(() =>
        {
            if (IsTyping())
                return;
            Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(() => _feature.Run(Toggle));
        }));
    });

    /// <summary>True when a text box has the keyboard, so the map key is left alone.</summary>
    private static bool IsTyping()
    {
        var window = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        return window?.FocusManager?.GetFocusedElement() is TextBox;
    }

    /// <summary>Opens the terminal on the Planet map tab (or closes it if that's showing).</summary>
    private static void Toggle()
    {
        Sessions.Refresh();
        var session = Sessions.Client;
        if (session == null)
            return;
        var controller = session.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerController;
        var terminal = session.TryGet<TerminalControllerSessionComponent>();
        var target = controller?.GetTopObservableEntity();
        if (terminal == null || target == null)
            return;
        var screen = new PlayerKeybindsInputHandlerDefinition.TerminalScreenIdSelection(new TerminalScreenId(MapTab.ActiveId));
        _ = terminal.ToggleTerminal(screen, target, target);
        if (!_loggedOpen) { _loggedOpen = true; Log.Write("Map key pressed - terminal opened on the Planet map tab."); }
    }

    // ---------------------------------------------------------------- changing the key

    /// <summary>Starts "press a key to change the map key": the next input frames look for a new key press.</summary>
    private static void BeginCapture(Action<string?> done)
    {
        _allKeys ??= typeof(KeyboardInputs).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(DigitalInput))
            .Select(f => ("Keyboard::" + f.Name, (DigitalInput)f.GetValue(null)!))
            .ToArray();
        _heldAtCaptureStart = Array.Empty<bool>();   // filled on the first input frame
        _capture = done;
    }

    /// <summary>Watches every keyboard key for a fresh press and reports its name (Esc cancels).</summary>
    private static void Capture(InputDeviceManager dm, Action<string?> done)
    {
        var keys = _allKeys!;
        var keyboard = dm.Keyboard!;
        if (_heldAtCaptureStart.Length != keys.Length)
        {
            // Ignore keys that were already held when "change" was clicked.
            _heldAtCaptureStart = keys.Select(k => keyboard.GetDigitalState(k.Input)).ToArray();
            return;
        }
        for (int i = 0; i < keys.Length; i++)
        {
            bool down = keyboard.GetDigitalState(keys[i].Input);
            if (!down) { _heldAtCaptureStart[i] = false; continue; }
            if (_heldAtCaptureStart[i]) continue;
            _capture = null;
            if (keys[i].Input == KeyboardInputs.Escape)
            {
                done(null);
                return;
            }
            string name = keys[i].Name;
            if (!Settings.IsKeyName(name)) { done(null); return; }
            _wasDown = true;               // don't open the map with the key just chosen
            Log.Write($"Map key changed to {Short(name)}.");
            done(name);
            return;
        }
    }
}
