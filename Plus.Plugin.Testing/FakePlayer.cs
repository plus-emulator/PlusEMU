namespace Plus.Plugin.Testing;

/// <summary>
/// A player of the fake hotel. Plugin code sees it as <see cref="IPlayer"/>. A test sets up the player
/// and reads what the plugin did to them: whispers, alerts, bubbles, messages and what the plugin gave or took.
/// </summary>
public sealed class FakePlayer : IPlayer
{
    private const int LongestWhisper = 512;
    private const int LongestAlert = 4096;
    private const int ShortestHiddenWord = 3;
    private const int LongestHiddenWord = 30;

    private readonly FakeHotel _hotel;
    private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
    private readonly HashSet<PlayerId> _friends = [];
    private readonly Dictionary<FurniId, int> _inventoryFurni = [];

    internal FakePlayer(FakeHotel hotel, PlayerId id, string name)
    {
        _hotel = hotel;
        Id = id;
        Name = name;
    }

    public PlayerId Id { get; }
    public string Name { get; }
    public string Look { get; set; } = "hr-100-61.hd-180-1.ch-210-66.lg-270-82.sh-290-80";
    public string Gender { get; set; } = "M";
    public string Motto { get; set; } = "";
    public RoomId? RoomId
    {
        get;
        internal set
        {
            if (field != value) {
                ShownEffect = 0;
            }

            field = value;
        }
    }

    /// <summary>Throws, as in the emulator. Take the avatar id from <see cref="PlayerStepped.Avatar"/> or from a room snapshot.</summary>
    [Obsolete("Not available yet, it always throws. Take the avatar id from PlayerStepped.Avatar or from the Avatars of a room snapshot.")]
    public AvatarId? Avatar => throw new NotSupportedException("This part of the plugin SDK is not available in this emulator version.");

    public bool IsIdle { get; set; }
    public bool IsOnline { get; internal set; }

    /// <summary>The tile the player stands on in the room. A walk that no hook stops moves the player to its target at once.</summary>
    public Tile Tile { get; set; }

    public List<string> Whispers { get; } = [];
    public List<string> Alerts { get; } = [];
    public List<Bubble> Bubbles { get; } = [];

    /// <summary>The messages that reached the client part of the player, after the trip through JSON.</summary>
    public List<object> Messages { get; } = [];

    /// <summary>The amount of each currency. A take fails when the player has less.</summary>
    public Dictionary<Currency, int> Wallet { get; } = [];

    /// <summary>The badge codes of the player. A code matches in any case, as in the database.</summary>
    public HashSet<string> Badges { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The number of furni in the inventory, by furniture definition id.</summary>
    public Dictionary<int, int> Furni { get; } = [];

    /// <summary>The furni in the inventory that have an id, by id, with their definition id. A plugin can delete these. Each one also counts in <see cref="Furni"/>.</summary>
    public IReadOnlyDictionary<FurniId, int> InventoryFurni => _inventoryFurni;

    /// <summary>True while the player trades. The hotel deletes no furni of a player who trades.</summary>
    public bool IsTrading { get; set; }

    /// <summary>Puts furni with an id in the inventory, so a plugin can delete them. Returns the new ids.</summary>
    public IReadOnlyList<FurniId> AddInventoryFurni(int definitionId, int amount = 1)
    {
        var ids = Enumerable.Range(0, amount).Select(_ => _hotel.NewFurniId()).ToList();

        foreach (var id in ids) {
            _inventoryFurni[id] = definitionId;
        }

        Furni[definitionId] = Furni.GetValueOrDefault(definitionId) + amount;

        return ids;
    }

    /// <summary>Takes these furni out of the inventory.</summary>
    internal void RemoveInventoryFurni(IEnumerable<FurniId> ids)
    {
        foreach (var id in ids) {
            if (_inventoryFurni.Remove(id, out var definitionId)) {
                Furni[definitionId]--;
            }
        }
    }

    /// <summary>A furni of this definition left the inventory without its id, so one id of that definition goes too.</summary>
    internal void ForgetInventoryId(int definitionId)
    {
        if (_inventoryFurni.Count(furni => furni.Value == definitionId) > Furni.GetValueOrDefault(definitionId)) {
            _inventoryFurni.Remove(_inventoryFurni.First(furni => furni.Value == definitionId).Key);
        }
    }

    public List<Effect> Effects { get; } = [];

    /// <summary>The effect that the avatar shows in its room. 0 is none. It goes back to 0 when the player leaves the room.</summary>
    public int ShownEffect { get; internal set; }
    public List<Sanction> Sanctions { get; } = [];

    /// <summary>The friends of the player. <see cref="Befriend"/> adds a friendship on both sides.</summary>
    public IReadOnlyCollection<PlayerId> Friends => _friends;

    /// <summary>The friend categories that the friend list of the player shows. Friends who are not friends of the player are left out.</summary>
    public FriendCategories ShownFriendCategories { get; private set; } = FriendCategories.None;

    internal IReadOnlyList<string> HiddenWords { get; private set; } = [];

    /// <summary>
    /// Sets the words that the player hides with their own word filter, in place of the earlier ones. The player reads "Bobba" in their place.
    /// A word has 3 to 30 characters. The emulator also limits the whole list, and the fake hotel does not.
    /// </summary>
    public void HideWords(params string[] words)
    {
        if (words.FirstOrDefault(word => word.Length is < ShortestHiddenWord or > LongestHiddenWord) is { } refused) {
            throw new ArgumentException($"A player cannot hide '{refused}'. A word has {ShortestHiddenWord} to {LongestHiddenWord} characters.", nameof(words));
        }

        HiddenWords = [.. words];
    }

    /// <summary>Makes the two players friends of each other.</summary>
    public FakePlayer Befriend(FakePlayer other)
    {
        _friends.Add(other.Id);
        other._friends.Add(Id);

        return this;
    }

    public async ValueTask<bool> IsFriendAsync(PlayerId other)
    {
        await _hotel.CallAsync(this, online: false);

        return IsOnline && _friends.Contains(other);
    }

    public async ValueTask ShowFriendCategoriesAsync(FriendCategories categories)
    {
        await _hotel.CallAsync(this, online: true);
        ArgumentNullException.ThrowIfNull(categories);
        var ids = categories.Categories.Select(category => category.Id).ToHashSet();

        if (categories.Categories.Count > FriendCategories.MostCategories
            || categories.Categories.Any(category => category.Id < 1 || (category.Name ?? "").Trim().Length == 0 || category.Name!.Length > FriendCategories.LongestName || category.Name.Any(char.IsControl))
            || ids.Count != categories.Categories.Count
            || categories.Friends.Values.Any(id => id != 0 && !ids.Contains(id))) {
            throw new PluginCallException(CallError.Invalid,
                $"At most {FriendCategories.MostCategories} categories, each with its own id from 1 up and a name of 1 to {FriendCategories.LongestName} characters without control characters, and every friend in one of them or in 0.");
        }

        ShownFriendCategories = new([.. categories.Categories],
            categories.Friends.Where(friend => _friends.Contains(friend.Key) && friend.Value != 0).ToDictionary(friend => friend.Key, friend => friend.Value));
    }

    internal void ForgetFriendCategories() => ShownFriendCategories = FriendCategories.None;

    /// <summary>Gives the player's rank a permission key.</summary>
    public FakePlayer Grant(string permissionKey)
    {
        _keys.Add(permissionKey);

        return this;
    }

    /// <summary>Gives the player's rank a number for a permission key with a number.</summary>
    public FakePlayer SetNumber(string permissionKey, int number)
    {
        _numbers[permissionKey] = number;

        return this;
    }

    /// <summary>True when the player's rank has the key, as the hotel checks it for a command.</summary>
    internal bool HasKey(string permissionKey) => _keys.Contains(permissionKey);

    public TData Data<TData>() where TData : class, new() => _hotel.DataOf<TData>(this);

    public bool Has(string permissionKey) => _keys.Contains(_hotel.Declared(permissionKey));

    public int Number(string permissionKey, int fallback) => _numbers.TryGetValue(_hotel.Declared(permissionKey), out var number) ? number : fallback;

    public async ValueTask<IReadOnlyList<CommandInfo>> CommandsAsync()
    {
        await _hotel.CallAsync(this, online: false);

        return IsOnline ? _hotel.CommandsFor(this) : [];
    }

    /// <summary>A whisper needs a room. The hotel drops one to a player in no room, also right at login.</summary>
    public async ValueTask WhisperAsync(string text)
    {
        await _hotel.CallAsync(this, online: true);
        var whisper = Checked(text, LongestWhisper);

        if (RoomId != null) {
            Whispers.Add(whisper);
        }
    }

    public async ValueTask AlertAsync(string text)
    {
        await _hotel.CallAsync(this, online: true);
        Alerts.Add(Checked(text, LongestAlert));
    }

    public async ValueTask BubbleAsync(string text, string image = "")
    {
        await _hotel.CallAsync(this, online: true);
        text ??= "";
        image ??= "";

        if (text.Length is 0 or > 512 || image.Length > 512 || image.Length > 0 && !IsWebAddress(image)) {
            throw new PluginCallException(CallError.Invalid, "A bubble has 1 to 512 characters of text, and its image is empty or an http or https address.");
        }

        Bubbles.Add(new(text, image));
    }

    public override string ToString() => $"{Name} ({Id})";

    /// <summary>A text from a plugin is checked like a text from a client. One that is too long would not fit into the packet.</summary>
    private static string Checked(string? text, int longest) =>
        (text ?? "").Length <= longest ? text ?? "" : throw new PluginCallException(CallError.Invalid, $"The text has {text!.Length} characters. The limit is {longest}.");

    private static bool IsWebAddress(string text) => Uri.TryCreate(text, UriKind.Absolute, out var address) && address.Scheme is "http" or "https";
}
