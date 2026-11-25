using System;
using System.Linq;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin.Services;

namespace ARealmReorganized.Services;

// Watches the keyboard once per frame for the stop hotkey, and captures a new key
// combination when the settings window asks for one. The hotkey fires on the press edge
// only, so holding it down does not repeat.
public sealed class StopHotkeyWatcher : IDisposable
{
    private static readonly VirtualKey[] NonCaptureKeys =
    [
        VirtualKey.CONTROL, VirtualKey.LCONTROL, VirtualKey.RCONTROL,
        VirtualKey.SHIFT, VirtualKey.LSHIFT, VirtualKey.RSHIFT,
        VirtualKey.MENU, VirtualKey.LMENU, VirtualKey.RMENU,
        VirtualKey.LBUTTON, VirtualKey.RBUTTON, VirtualKey.MBUTTON,
        VirtualKey.XBUTTON1, VirtualKey.XBUTTON2, VirtualKey.ESCAPE,
    ];

    private readonly IFramework framework;
    private readonly IKeyState keyState;
    private readonly Func<Hotkey> stopHotkey;
    private bool stopWasDown;
    private Action<Hotkey>? captureCallback;

    public StopHotkeyWatcher(IFramework framework, IKeyState keyState, Func<Hotkey> stopHotkey)
    {
        this.framework = framework;
        this.keyState = keyState;
        this.stopHotkey = stopHotkey;
        framework.Update += OnUpdate;
    }

    public event Action? StopPressed;

    public bool IsCapturing => captureCallback != null;

    // The next key combination pressed goes to this callback instead of doing anything.
    public void BeginCapture(Action<Hotkey> onCaptured) => captureCallback = onCaptured;

    public void CancelCapture() => captureCallback = null;

    public static string Describe(Hotkey hotkey)
    {
        if (!hotkey.IsBound) return "Not set";
        var modifiers = (hotkey.Ctrl ? "Ctrl+" : "") + (hotkey.Shift ? "Shift+" : "") + (hotkey.Alt ? "Alt+" : "");
        return modifiers + (VirtualKey)hotkey.KeyCode;
    }

    public void Dispose() => framework.Update -= OnUpdate;

    private void OnUpdate(IFramework _)
    {
        // Stopping comes first: a press of the stop hotkey is never taken as a new binding.
        if (Edge(stopHotkey(), ref stopWasDown))
        {
            CancelCapture();
            StopPressed?.Invoke();
            return;
        }
        if (stopWasDown) return;
        if (captureCallback != null) PollCapture();
    }

    private bool Edge(Hotkey hotkey, ref bool wasDown)
    {
        var down = IsDown(hotkey);
        var pressed = down && !wasDown;
        wasDown = down;
        return pressed;
    }

    private bool IsDown(Hotkey hotkey)
    {
        if (!hotkey.IsBound || !keyState.IsVirtualKeyValid(hotkey.KeyCode)) return false;
        return keyState[hotkey.KeyCode]
               && keyState[VirtualKey.CONTROL] == hotkey.Ctrl
               && keyState[VirtualKey.SHIFT] == hotkey.Shift
               && keyState[VirtualKey.MENU] == hotkey.Alt;
    }

    private void PollCapture()
    {
        if (keyState[VirtualKey.ESCAPE])
        {
            captureCallback = null;
            return;
        }

        var key = keyState.GetValidVirtualKeys()
            .Where(k => !NonCaptureKeys.Contains(k))
            .FirstOrDefault(k => keyState[k]);
        if (key == VirtualKey.NO_KEY) return;

        var captured = new Hotkey
        {
            KeyCode = (int)key,
            Ctrl = keyState[VirtualKey.CONTROL],
            Shift = keyState[VirtualKey.SHIFT],
            Alt = keyState[VirtualKey.MENU],
        };
        var callback = captureCallback;
        captureCallback = null;

        // The press that set the hotkey is already down, so it must not also fire it.
        stopWasDown = true;
        callback?.Invoke(captured);
    }
}
