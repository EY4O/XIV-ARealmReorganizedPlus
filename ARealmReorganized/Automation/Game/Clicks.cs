using FFXIVClientStructs.FFXIV.Component.GUI;

namespace ARealmReorganized.Automation.Game;

// Presses a button through its own registered click event, the same one a mouse click
// fires. Nothing is made up: if the button has no such event, nothing is sent.
internal static unsafe class Clicks
{
    // Sends the button's own click when it carries this number. False when the button is
    // missing, hidden, disabled, or has no click with that number.
    public static bool Button(AtkComponentButton* button, int param)
    {
        if (button == null || !button->IsEnabled || button->OwnerNode == null) return false;
        var node = &button->OwnerNode->AtkResNode;
        if (!node->IsVisible()) return false;

        var seen = 0;
        for (var evt = node->AtkEventManager.Event; evt != null && seen < 64; evt = evt->NextEvent, seen++)
        {
            if (evt->State.EventType != AtkEventType.ButtonClick || evt->Listener == null || evt->Param != param) continue;
            var copy = *evt;
            var data = new AtkEventData();
            evt->Listener->ReceiveEvent(AtkEventType.ButtonClick, param, &copy, &data);
            return true;
        }
        return false;
    }
}
