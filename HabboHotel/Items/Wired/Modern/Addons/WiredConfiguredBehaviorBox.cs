using System.Collections.Concurrent;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Items.Wired.Modern.Addons;

/// <summary>Modern boxes publish immutable configurations through the transactional save adapter.</summary>
public abstract class WiredConfiguredBehaviorBox : IWiredConfiguredItem
{
    protected WiredConfiguredBehaviorBox(Room room, Item item, WiredBoxDescriptor descriptor,
        Func<WiredConfiguration, WiredConfiguration> normalize)
    {
        Instance = room;
        Item = item;
        Descriptor = descriptor.AsImplemented();
        _normalize = normalize;
        // A mapped box starts on its compiled native defaults, whoever constructs it.
        Configuration = WiredNativeEditorProjection.DefaultRuntime(item.Id, Descriptor) ?? normalize(new());
    }

    private readonly Func<WiredConfiguration, WiredConfiguration> _normalize;
    public Room Instance { get; set; }
    public Item Item { get; set; }
    public WiredBoxDescriptor Descriptor { get; }
    public WiredBoxType Type => WiredBoxType.None;
    public WiredConfiguration Configuration { get; private set; }
    private ConcurrentDictionary<uint, Item>? _setItems;
    public ConcurrentDictionary<uint, Item> SetItems
    {
        get => LazyInitializer.EnsureInitialized(ref _setItems);
        set => Volatile.Write(ref _setItems, value);
    }
    public string StringData { get; set; } = "";
    public string ItemsData { get; set; } = "";
    public bool BoolData { get; set; }

    public bool TryValidateConfiguration(WiredConfiguration proposed, out WiredConfiguration validated, out string error)
    {
        try {
            // A mapped box has one model: its bound native record. The compiled runtime is already normalized, so the
            // normalizer here only validates it and the bound record itself stays the published configuration.
            if (WiredNativeEditorProjection.Supports(Descriptor.CanonicalName)) {
                if (!WiredNativeEditorProjection.TryValidateRuntime(Item, Descriptor, proposed, out validated, out error)) {
                    return false;
                }

                _normalize(proposed);
                error = "";

                return true;
            }

            validated = _normalize(proposed);
            error = "";

            return true;
        }
        catch (ArgumentException exception) {
            validated = Configuration;
            error = exception.Message;

            return false;
        }
    }

    public void ApplyConfiguration(WiredConfiguration validated)
    {
        if (WiredNativeEditorProjection.Supports(Descriptor.CanonicalName)
            && !WiredNativeEditorProjection.IsBound(Item.Id, Descriptor, validated)) {
            throw new InvalidDataException("Unbound or altered native Wired runtime projection.");
        }

        Configuration = validated;
        StringData = validated.Text;
        ItemsData = string.Join(';', validated.SelectedItems);
        ConfigurationChanged();
    }

    protected virtual void ConfigurationChanged() { }
    public void HandleSave(IIncomingPacket packet) => throw new InvalidOperationException("Modern boxes require the configured save adapter");
    public bool Execute(params object[] @params) => false;
}
