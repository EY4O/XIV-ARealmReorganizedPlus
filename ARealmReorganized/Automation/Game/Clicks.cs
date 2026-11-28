using FFXIVClientStructs.FFXIV.Component.GUI;

namespace ARealmReorganized.Automation.Game;

// Presses a button through its own registered click event, the same one a mouse click
// fires. Nothing is made up: if the button has no such event, nothing is sent.
internal static unsafe class Clicks
{
    // Presses the window's visible button whose own click carries this number. For windows
    // that have no typed layout to name the button by.
    public static bool ButtonWithParam(AtkUnitBase* addon, int param)
    {
        if (addon == null || addon->UldManager.NodeList == null || addon->UldManager.NodeListCount > 1000) return false;
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || !node->IsVisible()) continue;
            var component = node->GetAsAtkComponentNode();
            if (component == null || component->Component == null
                || component->Component->GetComponentType() != ComponentType.Button)
                continue;
            if (Button((AtkComponentButton*)component->Component, param)) return true;
        }
        return false;
    }

    // Sends a tick box's own click event, whatever number it carries, so the window it
    // is in looks at the box again. False when the box has no such event.
    public static bool CheckBox(AtkComponentCheckBox* box)
    {
        if (box == null || box->OwnerNode == null) return false;
        var node = &box->OwnerNode->AtkResNode;
        if (!node->IsVisible()) return false;

        var seen = 0;
        for (var evt = node->AtkEventManager.Event; evt != null && seen < 64; evt = evt->NextEvent, seen++)
        {
            if (evt->State.EventType != AtkEventType.ButtonClick || evt->Listener == null) continue;
            var copy = *evt;
            var data = new AtkEventData();
            evt->Listener->ReceiveEvent(AtkEventType.ButtonClick, (int)evt->Param, &copy, &data);
            return true;
        }
        return false;
    }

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
