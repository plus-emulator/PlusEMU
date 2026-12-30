namespace Plus.HabboHotel.Items.Wired.Variables;

public sealed partial class WiredVariableModule
{
    /// <summary>Capture once per FX/menu flush, share across viewers, then dispose. Never retain across room changes.</summary>
    public WiredVariableReadSnapshot CaptureReads(IEnumerable<WiredVariableReference> references, WiredVariableFrame frame)
    {
        lock (_gate) {
            if (frame.RoomId != roomId) {
                throw new ArgumentException("The frame belongs to another room.", nameof(frame));
            }

            var authority = new ReadDirectory(directory);
            var resolved = references.Distinct().ToDictionary(x => x, x => Resolve(x, false, authority));
            var holders = frame.Holders.Concat([new(WiredVariableTarget.Global, 0, 0), new(WiredVariableTarget.Context, 0, 0)]).Distinct().ToArray();
            var requests = new List<(WiredVariableReference Reference, WiredVariableHolder Holder, Resolved Resolved)>();

            foreach (var (reference, resolution) in resolved) {
                if (resolution is not null) {
                    foreach (var holder in holders) {
                        if (ValidateHolder(reference, holder, frame) && (resolution.Definition?.IsDurable != true || holder.CanPersist)) {
                            requests.Add((reference, holder, resolution));
                        }
                    }
                }
            }

            var values = new Dictionary<WiredVariableKey, WiredVariableValue>();

            foreach (var group in requests.Where(x => x.Resolved.Definition is not null).GroupBy(x => Store(x.Resolved.Definition!, frame))) {
                foreach (var value in group.Key.ReadMany(group.Select(x => Key(x.Resolved.Definition!, x.Holder)).Distinct().ToArray())) {
                    values[value.Key] = value.Value;
                }
            }

            var captured = new Dictionary<(WiredVariableReference, WiredVariableHolder), WiredVariableValue>();

            foreach (var (reference, holder, resolution) in requests) {
                var definition = resolution.Definition;
                var value = resolution.Builtin is { } builtin ? builtins?.Read(builtin, holder, frame)
                    : definition!.IsPointer ? ReadPointer(definition, holder, frame)
                    : Held(definition!, values.GetValueOrDefault(Key(definition!, holder)))
                        ?? (definition!.Target == WiredVariableTarget.Global ? new(definition.InitialValue, null, null) : null);

                if (value is not null && resolution.Convert is { } convert) {
                    value = convert(value);
                }

                if (value is not null) {
                    captured[(reference, holder)] = value;
                }
            }

            return new(roomId, captured);
        }
    }

    public WiredVariableValue? Read(WiredVariableReference reference, WiredVariableHolder holder, WiredVariableFrame frame)
    {
        lock (_gate) {
            if (!ValidateHolder(reference, holder, frame)) {
                return null;
            }

            var resolved = Resolve(reference, false);

            if (resolved is null) {
                return null;
            }

            WiredVariableValue? value;

            if (resolved.Builtin is { } builtin) {
                value = builtins?.Read(builtin, holder, frame);
            }
            else {
                var definition = resolved.Definition!;

                if (definition.IsDurable && !holder.CanPersist) {
                    return null;
                }

                if (definition.IsPointer) {
                    return ReadPointer(definition, holder, frame);
                }

                var stored = Held(definition, Store(definition, frame).Read(Key(definition, holder)));
                value = stored ?? (definition.Target == WiredVariableTarget.Global ? new(definition.InitialValue, null, null) : null);
            }

            return value is not null && resolved.Convert is { } convert ? convert(value) : value;
        }
    }

    public IReadOnlyDictionary<WiredVariableKey, WiredVariableValue> GetStoredHolders(uint definitionId)
    {
        lock (_gate) {
            var local = directory.Find(definitionId);
            var resolved = local?.RoomId == roomId ? Resolve(new(local.Target, local.Token), false) : null;

            if (resolved?.Definition is not { } definition || definition.Target == WiredVariableTarget.Context) {
                return new Dictionary<WiredVariableKey, WiredVariableValue>();
            }

            var values = definition.IsDurable ? durable.GetHolders(definition.ItemId) : _active.GetHolders(definition.ItemId);

            return values.ToDictionary(x => x.Key with { DefinitionId = definitionId }, x => Held(definition, x.Value)!);
        }
    }

    /// <summary>One holder's kept values of the given permanent variables, by definition id. The holder may be offline.</summary>
    public IReadOnlyDictionary<uint, WiredVariableValue> ReadStored(IEnumerable<uint> definitionIds, WiredVariableTarget target, long holderId)
    {
        lock (_gate) {
            var definitions = definitionIds.Select(id => Resolve(new(target, $"custom:{id}"), false)?.Definition)
                .OfType<WiredVariableDefinition>().Where(x => x.IsDurable && x.Target == target).ToArray();
            var values = durable.ReadMany(definitions.Select(x => new WiredVariableKey(x.ItemId, target, holderId)).ToArray());

            return definitions.Where(x => values.ContainsKey(new(x.ItemId, target, holderId)))
                .ToDictionary(x => x.ItemId, x => Held(x, values[new(x.ItemId, target, holderId)])!);
        }
    }

    // A variable without a value reads -1 whatever an older save stored for it (see Change).
    private static WiredVariableValue? Held(WiredVariableDefinition definition, WiredVariableValue? value) =>
        value is not null && !definition.HasValue ? value with { Value = -1 } : value;

    public IReadOnlyList<WiredVariableDescription> DescribeDefinitions(IEnumerable<uint> definitionIds)
    {
        lock (_gate) {
            var authority = new ReadDirectory(directory);
            var result = new List<WiredVariableDescription>();

            foreach (var id in definitionIds.Distinct().Take(4096)) {
                var local = authority.Find(id);

                if (local?.RoomId != roomId) {
                    continue;
                }

                var resolved = Resolve(new(local.Target, local.Token), false, authority) ?? Listed(local, authority)?.Read;

                if (resolved is null) {
                    continue;
                }

                var readOnly = local.Target == WiredVariableTarget.Context || resolved.Authorization?.Lineage.Any(x => x.Link?.ReadOnly == true) == true;
                result.Add(new(local, HasValue(resolved), readOnly) { IsBuiltin = resolved.Builtin is not null });
            }

            return result.OrderBy(x => x.CatalogTarget).ThenBy(x => x.Definition.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Definition.ItemId).ToArray();
        }
    }

    /// <summary>Remembers how a reference to a variable of another room resolves now, so it stays listed after its source is lost.</summary>
    public void RememberReference(uint definitionId)
    {
        lock (_gate) {
            var authority = new ReadDirectory(directory);

            if (authority.Find(definitionId) is { Link: { } link } local && local.RoomId == roomId && link.SourceRoomId != roomId
                && Resolve(new(local.Target, local.Token), false, authority) is { } read) {
                _listedReferences[definitionId] = new(local, read, Resolve(new(local.Target, local.Token), true, authority) is not null);
            }
        }
    }

    // The remembered resolution of a reference whose source item is gone, as after a pickup.
    private ListedReference? Listed(WiredVariableDefinition local, IWiredVariableDirectory authority) =>
        _listedReferences.TryGetValue(local.ItemId, out var listed) && listed.Local == local && local.Link is { } link
        && TryDefinitionId(link.Source.Token, out var sourceId) && authority.Find(sourceId) is null ? listed : null;

    // Native catalog resolution uses one directory for both authorization paths and only frozen derivation inputs.
    internal IReadOnlyList<WiredNativeEndpoint>? DescribeNativeDefinitions(
        IReadOnlyList<WiredVariableDefinition> captured, IReadOnlyDictionary<WiredVariableReference, WiredVariableDerivation> derivations,
        IReadOnlyList<WiredVariableDefinition> derivedDefinitions)
    {
        lock (_gate) {
            var authority = new ReadDirectory(directory);
            var result = new List<WiredNativeEndpoint>();

            foreach (var local in captured.Take(4096)) {
                var stored = authority.Find(local.ItemId);

                if (stored is null || stored.RoomId != roomId) {
                    continue;
                }

                var reference = new WiredVariableReference(stored.Target, stored.Token);
                var read = Resolve(reference, false, authority, derivations);
                var listed = read is null && stored == local ? Listed(local, authority) : null;

                if (read is null && listed is null) {
                    continue;
                }

                if (stored != local) {
                    return null;
                }

                read ??= listed!.Read;
                var writable = listed?.Writable ?? Resolve(reference, true, authority, derivations) is not null;
                var readOnly = read.Authorization?.Lineage.Any(value => value.Link?.ReadOnly == true) == true;
                result.Add(new(new(local, NativeHasValue(read), readOnly) { IsBuiltin = read.Builtin is not null },
                    read.Definition, read.Builtin, writable, read.Convert is not null));
            }

            foreach (var local in derivedDefinitions) {
                var read = Resolve(new(local.Target, local.Token), false, authority, derivations);

                if (read is not null) {
                    var write = Resolve(new(local.Target, local.Token), true, authority, derivations);
                    var derivation = derivations.GetValueOrDefault(new(local.Target, local.Token));
                    result.Add(new(new(local, derivation?.HasValue ?? true, write is null) { IsDerived = true, Interceptable = derivation?.Interceptable == true },
                        read.Definition, read.Builtin, write is not null, true));
                }
            }

            return result;
        }
    }

    public WiredVariableHolderPage ReadHolderPage(uint definitionId, int page, int size, int sort,
        IReadOnlyCollection<long>? holderFilter = null, IReadOnlyDictionary<long, string>? names = null)
    {
        lock (_gate) {
            var local = directory.Find(definitionId);
            var resolved = local?.RoomId == roomId ? Resolve(new(local.Target, local.Token), false) : null;

            if (resolved?.Definition is not { } definition || definition.Target == WiredVariableTarget.Context) {
                return new(0, Math.Max(1, page), Math.Clamp(size, 1, 200), []);
            }

            var store = definition.IsDurable ? durable : (IWiredVariableStore)_active;
            var result = store.ReadPage(definition.ItemId, definition.Target, page, size, sort, holderFilter, names);

            return result with { Holders = result.Holders.Select(x => x with { Key = x.Key with { DefinitionId = definitionId } }).ToArray() };
        }
    }

    private sealed record ListedReference(WiredVariableDefinition Local, Resolved Read, bool Writable);

    private sealed class ReadDirectory(IWiredVariableDirectory source) : IWiredVariableDirectory
    {
        private readonly Dictionary<uint, WiredVariableDefinition?> _definitions = [];
        private readonly Dictionary<uint, uint?> _owners = [];
        public WiredVariableDefinition? Find(uint itemId)
        {
            if (!_definitions.TryGetValue(itemId, out var value)) {
                _definitions[itemId] = value = source.Find(itemId);
            }

            return value;
        }
        public uint? GetRoomOwner(uint roomId)
        {
            if (!_owners.TryGetValue(roomId, out var value)) {
                _owners[roomId] = value = source.GetRoomOwner(roomId);
            }

            return value;
        }
    }
}
