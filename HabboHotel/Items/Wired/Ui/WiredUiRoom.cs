namespace Plus.HabboHotel.Items.Wired.Ui;

/// <summary>
/// The Wired UI state of one room: the saved window of each UI furni the room has seen. A window stays known after its furni is picked
/// up, so a picked window keeps its group.
/// </summary>
public sealed class WiredUiRoom
{
    private readonly Dictionary<uint, WiredUiWindow> _windows = [];

    public WiredUiWindow? Window(uint furniId) => _windows.GetValueOrDefault(furniId);

    /// <summary>Reads the furni's window from the store, or its default window when it has none or a stored one of another type.</summary>
    public WiredUiWindow? Load(Item item, IWiredUiWindowStore store)
    {
        var type = WiredUiRules.TypeOf(item.Definition.ItemName);
        var window = store.Load(item.Id) is { } stored && stored.Type == type ? stored : WiredUiRules.DefaultWindow(item.Id, item.Definition.ItemName);

        if (window != null) {
            _windows[item.Id] = window;
        }

        return window;
    }

    public void Remember(WiredUiWindow window) => _windows[window.FurniId] = window;
}
