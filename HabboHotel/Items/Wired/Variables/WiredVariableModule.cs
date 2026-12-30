namespace Plus.HabboHotel.Items.Wired.Variables;

/// <summary>
/// A room's variables. All callers (effects, conditions, inspector and FX) cross this seam.
/// Durable writes complete before changes enter the queue. The directory remains the authority on ownership/placement.
/// </summary>
public sealed partial class WiredVariableModule(uint roomId, IWiredVariableDirectory directory, IWiredVariableStore durable,
    TimeProvider clock, IWiredBuiltinVariables? builtins = null, Func<WiredVariableReference, WiredVariableDerivation?>? derive = null)
{
    private readonly MemoryWiredVariableStore _active = new();
    private readonly Queue<WiredVariableChange> _changes = new();
    private readonly object _gate = new();
    // A reference whose source was picked up stays listed as it last was until its room unloads. This module lives as long as the loaded room. In Plus, reads and writes through it still fail to resolve and do nothing.
    private readonly Dictionary<uint, ListedReference> _listedReferences = [];
    private long _valueChanges;
    private long _valueDecreases;

    /// <summary>Counts the writes that changed a stored value or its presence; unchanged accepted writes do not count.</summary>
    internal long ValueChanges => Interlocked.Read(ref _valueChanges);
    internal long ValueDecreases => Interlocked.Read(ref _valueDecreases);
    public uint RoomId => roomId;

    // The database callback commits before any active value or change event becomes visible.
    internal void PersistDefinitionConfiguration(uint definitionId, Func<WiredVariableValue?, WiredVariableDefinitionCommit> persist)
    {
        lock (_gate) {
            var key = new WiredVariableKey(definitionId, WiredVariableTarget.Global, 0);
            var committed = persist(_active.Read(key));

            if (committed.ValueWrite is not { } write) {
                return;
            }

            if (!committed.Definition.IsDurable) {
                _active.Mutate(key, _ => write.After);
            }

            if (write.Changed) {
                _changes.Enqueue(new(committed.Definition.RoomId, key,
                write.Before is null ? WiredVariableChangeKind.Created : WiredVariableChangeKind.Updated, write.Before, write.After, 0, 1)
                { Origin = 2 });
            }
        }
    }


    /// <summary>Publish a complete speech match into one firing only after every destination is authorized.</summary>
    public bool CaptureContextValues(IReadOnlyDictionary<uint, int> values, WiredVariableFrame frame) =>
        CaptureContextValues(values.ToDictionary(pair => pair.Key, pair => (long)pair.Value), frame);

    public bool CaptureContextValues(IReadOnlyDictionary<uint, long> values, WiredVariableFrame frame)
    {
        lock (_gate) {
            if (frame.RoomId != roomId || frame.Depth >= 32 || values.Count > 8) {
                return false;
            }

            var destinations = new List<(WiredVariableDefinition Definition, long Value)>();

            foreach (var (id, value) in values) {
                var resolved = Resolve(new(WiredVariableTarget.Context, $"custom:{id}"), true);

                if (resolved?.Definition is not { Target: WiredVariableTarget.Context, HasValue: true } definition) {
                    return false;
                }

                destinations.Add((definition, value));
            }

            DateTimeOffset? capturedAt = null;
            DateTimeOffset CaptureNow() => capturedAt ??= clock.GetUtcNow();

            foreach (var (definition, value) in destinations) {
                var key = new WiredVariableKey(definition.ItemId, WiredVariableTarget.Context, 0);
                var write = frame.Context.Mutate(key, before => before?.Value == value ? before
                    : new(value, before is null ? CaptureNow() : before.CreatedAt, CaptureNow()));

                if (write.Changed) {
                    _changes.Enqueue(new(roomId, key, write.Before is null ? WiredVariableChangeKind.Created : WiredVariableChangeKind.Updated,
                    write.Before, write.After, 0, frame.Depth + 1));
                }
            }

            return true;
        }
    }

    /// <summary>Seed a room variable once after loading its saved definition; never overwrite a durable current value.</summary>
    public bool InitializeGlobal(uint definitionId)
    {
        lock (_gate) {
            var resolved = Resolve(new(WiredVariableTarget.Global, $"custom:{definitionId}"), true);

            if (resolved?.Definition is not { Target: WiredVariableTarget.Global, Link: null } definition || definition.ItemId != definitionId) {
                return false;
            }

            var frame = new WiredVariableFrame(roomId, []);
            DateTimeOffset? capturedAt = null;
            var result = Store(definition, frame).Mutate(new(definitionId, WiredVariableTarget.Global, 0),
                before => before ?? new(definition.InitialValue, capturedAt ??= clock.GetUtcNow(), capturedAt.Value),
                definition.IsDurable ? resolved.Authorization : null);

            return result.After is not null;
        }
    }

    /// <summary>Editor assignment reports acceptance, including an unchanged value; rejected authorization returns false.</summary>
    public bool SaveGlobalValue(uint definitionId, long value)
    {
        lock (_gate) {
            var resolved = Resolve(new(WiredVariableTarget.Global, $"custom:{definitionId}"), true);

            if (resolved?.Definition is not { Target: WiredVariableTarget.Global, Link: null } definition || definition.ItemId != definitionId) {
                return false;
            }

            var key = new WiredVariableKey(definitionId, WiredVariableTarget.Global, 0);
            DateTimeOffset? capturedAt = null;
            var write = Store(definition, new(roomId, [])).Mutate(key, before => before?.Value == value ? before
                : new(value, before is null ? capturedAt ??= clock.GetUtcNow() : before.CreatedAt,
                    capturedAt ??= clock.GetUtcNow()),
                definition.IsDurable ? resolved.Authorization : null);

            if (write.After is null) {
                return false;
            }

            if (write.Changed) {
                _changes.Enqueue(new(definition.RoomId, key, write.Before is null ? WiredVariableChangeKind.Created : WiredVariableChangeKind.Updated,
                write.Before, write.After, 0, 1)
                { Origin = 2 });
            }

            return true;
        }
    }

    /// <summary>
    /// A change another room made to a variable that lives here (through its reference): the room's own triggers hear of it as one
    /// from another room. The holder was named by the other room's index, so the caller says which unit it is here.
    /// </summary>
    internal void EnqueueForeign(WiredVariableChange change)
    {
        lock (_gate) {
            _changes.Enqueue(change with { Origin = 3 });
        }
    }

    public IReadOnlyList<WiredVariableChange> DrainChanges()
    {
        lock (_gate) {
            var result = _changes.ToArray();
            _changes.Clear();

            return result;
        }
    }

    // Departure only clears active values. Pickup/room unload must never call DeleteDefinition.
    public void HolderLeft(WiredVariableHolder holder) => _active.RemoveHolder(holder.Target, holder.StorageId);
    public void DetachDefinition(uint definitionId) => _active.DeleteDefinition(definitionId);

    /// <summary>Call only after the owning definition item is actually deleted; deletion failure propagates.</summary>
    public int DeleteDefinition(uint definitionId)
    {
        lock (_gate) {
            var removed = durable.DeleteDefinition(definitionId);

            return removed + _active.DeleteDefinition(definitionId);
        }
    }

    /// <summary>Owner-only menu operation. Clears values, retaining the definition and allowing future assignments.</summary>
    public int ClearValues(uint definitionId, WiredVariableTarget target, WiredVariableFrame frame, int origin = 2)
    {
        lock (_gate) {
            if (frame.RoomId != roomId || frame.Depth >= 32 || target is not (WiredVariableTarget.User or WiredVariableTarget.Furni)) {
                return 0;
            }

            var resolved = Resolve(new(target, $"custom:{definitionId}"), true);

            if (resolved?.Definition is not { } definition || resolved.Authorization is not { } authorization) {
                return 0;
            }

            var removed = Store(definition, frame).ClearValues(definition.ItemId, authorization);

            foreach (var (key, value) in removed) {
                var entityId = frame.Holders.FirstOrDefault(x => x.Target == key.Target && x.StorageId == key.HolderId).EntityId;
                _changes.Enqueue(new(definition.RoomId, key, WiredVariableChangeKind.Removed, value, null, entityId, frame.Depth + 1) { Origin = origin });
            }

            return removed.Count;
        }
    }

    /// <summary>
    /// Removes one holder's value, the definition staying. Like <see cref="ClearValues"/> it reaches holders that are not in the room
    /// (a permanent value of a user who left). Returns the removed value, or null when there was none or the variable is read-only.
    /// </summary>
    public WiredVariableValue? RemoveValue(uint definitionId, WiredVariableTarget target, long holderId, int entityId, int origin)
    {
        lock (_gate) {
            if (target is not (WiredVariableTarget.User or WiredVariableTarget.Furni)) {
                return null;
            }

            if (Resolve(new(target, $"custom:{definitionId}"), true) is not { Definition: { } definition } resolved) {
                return null;
            }

            var key = new WiredVariableKey(definition.ItemId, definition.Target, holderId);
            var write = (definition.IsDurable ? durable : _active).Mutate(key, _ => null, definition.IsDurable ? resolved.Authorization : null);

            if (write.Before is null || write.After is not null) {
                return null;
            }

            _changes.Enqueue(new(definition.RoomId, key, WiredVariableChangeKind.Removed, write.Before, null, entityId, 1)
            { Origin = origin, Shared = definition.Availability == WiredVariableAvailability.Shared });

            return write.Before;
        }
    }
}

/// <summary>The variable a text placeholder reads, and whether it shows "null" whatever the holder has.</summary>
internal readonly record struct WiredVariableTextSource(WiredVariableReference Variable, bool Valueless);
