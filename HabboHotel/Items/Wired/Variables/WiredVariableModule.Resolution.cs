using System.Globalization;
using System.Collections.Immutable;

namespace Plus.HabboHotel.Items.Wired.Variables;

public sealed partial class WiredVariableModule
{
    private bool ValidateHolder(WiredVariableReference reference, WiredVariableHolder holder, WiredVariableFrame frame) =>
        frame.RoomId == roomId && reference.Target == holder.Target && frame.Contains(holder)
        && (holder.Target is WiredVariableTarget.Context or WiredVariableTarget.Global || holder.StableId != 0 || holder.IsTemporaryFurni);

    private static WiredVariableKey Key(WiredVariableDefinition definition, WiredVariableHolder holder) =>
        new(definition.ItemId, definition.Target, holder.StorageId);
    private IWiredVariableStore Store(WiredVariableDefinition definition, WiredVariableFrame frame) =>
        definition.Target == WiredVariableTarget.Context ? frame.Context : definition.IsDurable ? durable : _active;

    private bool HasValue(Resolved resolved) => resolved.Definition?.HasValue
        ?? (resolved.Builtin is { } builtin && builtins?.HasValue(builtin) == true);

    private static bool NativeHasValue(Resolved resolved) => resolved.Definition?.HasValue
        ?? (resolved.Builtin is { } builtin && RoomWiredBuiltinVariables.HasNumericValue(builtin));

    /// <summary>Whether the variable holds a number, as opposed to only existing (and carrying timestamps).</summary>
    internal bool CarriesValue(WiredVariableReference reference)
    {
        lock (_gate) {
            return Resolve(reference, false) is { } resolved && NativeHasValue(resolved);
        }
    }

    internal WiredVariableReference WriteTarget(WiredVariableReference reference)
    {
        lock (_gate) {
            return WriteTargetLocked(reference);
        }
    }

    // The authorized final target: the builtin it echoes, otherwise the stored definition at the end of the alias chain. A writable
    // part stays its own target, so one firing's writes to a part and to its parent are never folded into one operand chain.
    private WiredVariableReference WriteTargetLocked(WiredVariableReference reference)
        => Resolve(reference, true) is { } resolved
            ? resolved.Compose is not null ? reference : resolved.Builtin ?? new(reference.Target, resolved.Definition!.Token)
            : reference;

    private Resolved? Resolve(WiredVariableReference reference, bool writing, IWiredVariableDirectory? readDirectory = null,
        IReadOnlyDictionary<WiredVariableReference, WiredVariableDerivation>? frozenDerivations = null)
    {
        var authority = readDirectory ?? directory;

        if ((frozenDerivations is null ? derive?.Invoke(reference) : frozenDerivations.GetValueOrDefault(reference)) is { } derived) {
            if (writing && derived.Write is null || derived.Source == reference) {
                return null;
            }

            // A writable part writes through to its parent's stored value, so the parent itself must be writable.
            var source = Resolve(derived.Source, writing, authority, frozenDerivations);

            return source is null || derived.RequiresValue && !(frozenDerivations is null ? HasValue(source) : NativeHasValue(source))
                || derived.RequiresTimestamps && source.Definition is null
                || derived.RequiresCreationTime && source.Definition?.Target == WiredVariableTarget.Global
                || writing && source.Definition is not { HasValue: true }
                ? null : source with { Convert = derived.Convert, Compose = writing ? derived.Write : null };
        }

        var visited = new HashSet<uint>();
        var lineage = ImmutableArray.CreateBuilder<WiredVariableDefinition>();
        var expectedRoom = roomId;
        var owner = authority.GetRoomOwner(roomId);

        if (owner is null or 0) {
            return null;
        }

        while (true) {
            if (reference.Token.StartsWith("internal:", StringComparison.Ordinal)) {
                return expectedRoom == roomId ? new(null, reference, new(roomId, owner.Value, lineage.ToImmutable())) : null;
            }

            if (!TryDefinitionId(reference.Token, out var id) || !visited.Add(id) || visited.Count > 32) {
                return null;
            }

            var definition = authority.Find(id);

            if (definition is null || definition.RoomId != expectedRoom || definition.Target != reference.Target
                || definition.OwnerId != owner || authority.GetRoomOwner(expectedRoom) != owner) {
                return null;
            }

            // Give, Change and Remove through a pointer of any target change nothing and give no error.
            if (writing && definition.IsPointer) {
                return null;
            }

            lineage.Add(definition);

            if (definition.Link is not { } link) {
                return new(definition, null, new(roomId, owner.Value, lineage.ToImmutable()));
            }

            if (writing && link.ReadOnly) {
                return null;
            }

            if (link.Source.Target != reference.Target) {
                return null;
            }

            if (link.SourceRoomId != definition.RoomId) {
                if (reference.Target is not (WiredVariableTarget.User or WiredVariableTarget.Global)
                    || !TryDefinitionId(link.Source.Token, out var sourceId)) {
                    return null;
                }

                var source = authority.Find(sourceId);

                if (source is null || source.Availability != WiredVariableAvailability.Shared || source.Link is not null) {
                    return null;
                }
            }

            expectedRoom = link.SourceRoomId;
            reference = link.Source;
        }
    }

    /// <summary>
    /// Resolves a native catalog id to the current local reference. The id must parse to this target and name a definition
    /// the room's authority resolves now; anything else (foreign, deleted, retargeted) resolves to nothing.
    /// </summary>
    public bool TryResolveCatalogId(string catalogId, WiredVariableTarget expected, out WiredVariableReference reference)
    {
        reference = new(expected, "");

        if (!WiredVariableDescription.TryParseCatalogId(catalogId, out var target, out var token) || target != expected) {
            return false;
        }

        var candidate = new WiredVariableReference(target, token);

        lock (_gate) {
            if (Resolve(candidate, false) is null) {
                return false;
            }
        }

        reference = candidate;

        return true;
    }

    /// <summary>
    /// The key a proposed reference is refused with, or null. The variable must be shared in the room it names, and that room must have the same owner.
    /// A room holds one reference to a shared variable, a second one is refused. With <paramref name="stored"/>, a source that no longer exists is no refusal:
    /// a reference whose source was picked up keeps its settings and still opens, also after a room reload. A source placed again in another room, or saved again as local,
    /// still refuses the stored reference.
    /// </summary>
    public string? RefuseReference(WiredVariableDefinition proposed, bool stored = false)
    {
        if (proposed.Link is not { } link) {
            return null;
        }

        lock (_gate) {
            if (!TryDefinitionId(link.Source.Token, out var sourceId)) {
                return WiredVariableDefinitions.InvalidReferenceKey;
            }

            var found = directory.Find(sourceId);

            if (found is null && stored) {
                return null;
            }

            if (found is not { Availability: WiredVariableAvailability.Shared, Link: null } source
                || source.RoomId != link.SourceRoomId || source.Target != link.Source.Target) {
                return WiredVariableDefinitions.InvalidReferenceKey;
            }

            if (source.OwnerId != proposed.OwnerId) {
                return WiredVariableDefinitions.ReferenceMustOwnKey;
            }

            return directory.ListRoom(roomId).Any(other => other.ItemId != proposed.ItemId && other.Link is { } existing
                && existing.SourceRoomId == link.SourceRoomId && existing.Source == link.Source) ? WiredVariableDefinitions.ReferenceExistsKey : null;
        }
    }

    /// <summary>
    /// The variable a pointer stands for in this firing: the one whose box id its accessor context variable holds, of the pointer's own target, read for the same holder.
    /// An id that is no variable box of that target (nothing, 0, a missing id, a pointer, a variable of another target) reads nothing.
    /// </summary>
    private (WiredVariableReference Reference, WiredVariableDefinition Definition)? PointedAt(WiredVariableDefinition pointer, WiredVariableFrame frame)
    {
        if (!TryDefinitionId(pointer.PointerAccessor ?? "", out var accessorId)
            || Resolve(new(WiredVariableTarget.Context, $"custom:{accessorId}"), false)?.Definition is not { Target: WiredVariableTarget.Context, IsPointer: false }
            || frame.Context.Read(new(accessorId, WiredVariableTarget.Context, 0)) is not { Value: > 0 and <= uint.MaxValue } held) {
            return null;
        }

        // The accessor holds the id the client sees (@id, @event.variable_update.box_id), so a Builders Club box maps back to its stored id.
        var target = new WiredVariableReference(pointer.Target, $"custom:{BuildersClubItemIds.FromWire((uint)held.Value)}");

        return Resolve(target, false)?.Definition is { IsPointer: false } definition ? (target, definition) : null;
    }

    private WiredVariableValue? ReadPointer(WiredVariableDefinition pointer, WiredVariableHolder holder, WiredVariableFrame frame) =>
        PointedAt(pointer, frame) is { } target ? Read(target.Reference, holder, frame) : null;

    /// <summary>
    /// The variable a pointer stands for in this firing, or the reference itself when it is not a pointer; null when the pointer points at
    /// nothing.
    /// </summary>
    public WiredVariableReference? Unpoint(WiredVariableReference reference, WiredVariableFrame frame)
    {
        lock (_gate) {
            return Resolve(reference, false)?.Definition is { IsPointer: true } pointer ? PointedAt(pointer, frame)?.Reference : reference;
        }
    }

    /// <summary>True when the reference names a pointer variable.</summary>
    public bool IsPointer(WiredVariableReference reference)
    {
        lock (_gate) {
            return Resolve(reference, false)?.Definition is { IsPointer: true };
        }
    }

    /// <summary>
    /// The reference whose changes a Variable Changed trigger on this reference sees. An Echo reports the changes of the variable it mirrors,
    /// and a quest variable those of its own quest token.
    /// </summary>
    public WiredVariableReference ChangeSource(WiredVariableReference reference)
    {
        lock (_gate) {
            var resolved = Resolve(reference, false);

            if (resolved?.Builtin is { } builtin && RoomWiredBuiltinVariables.IsQuestValue(builtin)) {
                return builtin;
            }

            return resolved?.Definition is { } terminal && terminal.RoomId == roomId && terminal.Token != reference.Token
                && TryDefinitionId(reference.Token, out _) ? new(reference.Target, terminal.Token) : reference;
        }
    }

    /// <summary>False when the reference names a variable whose changes no Variable Changed trigger sees.</summary>
    public bool InterceptsChanges(WiredVariableReference reference)
    {
        lock (_gate) {
            return Resolve(reference, false)?.Definition is not { InterceptsChanges: false };
        }
    }

    /// <summary>
    /// What a text placeholder for this reference shows in this firing, or null when it stays as written. A pointer shows the variable it points at.
    /// A pointer that points at nothing leaves the placeholder, and a pointed variable without a value shows "null".
    /// </summary>
    internal WiredVariableTextSource? TextSource(WiredVariableReference reference, WiredVariableFrame frame)
    {
        lock (_gate) {
            var resolved = Resolve(reference, false);

            // When the variable's own box is picked up after the stack fired, while a delayed Show Message waits, its placeholder stays as written. Other unresolved variables keep showing "null".
            if (resolved is null && derive?.Invoke(reference) is null && TryDefinitionId(reference.Token, out var definitionId)
                && directory.Find(definitionId) is null) {
                return null;
            }

            if (resolved?.Definition is not { IsPointer: true } pointer) {
                // A placeholder for a variable without a value shows "null" also while the holder has it.
                return new(reference, derive?.Invoke(reference) is { HasValue: false } || resolved is { } found && !NativeHasValue(found));
            }

            return PointedAt(pointer, frame) is { } target ? new(target.Reference, !target.Definition.HasValue) : null;
        }
    }

    /// <summary>
    /// The key a new save of a named variable is refused with, or null. A name is cleaned first and must then be 1 to 40 characters on every kind, a pointer name also needs 1 to 40 letters,
    /// digits or underscores, and the cleaned name must differ from every user, furni, global, context and pointer variable of the room. Echo, reference and quest variables
    /// do not count (a daily task variable is a user variable here and does). An older stored name is compared as it is stored.
    /// </summary>
    public string? RefuseName(uint itemId, string name, bool pointer)
    {
        if ((pointer ? WiredVariableDefinitions.RefuseName(name) : name.Length is < 1 or > 40 ? WiredVariableDefinitions.NameLengthKey : null) is { } badName) {
            return badName;
        }

        lock (_gate) {
            return directory.ListRoom(roomId).Any(other => other.ItemId != itemId && other.Link is null && other.Name == name)
                ? WiredVariableDefinitions.NameTakenKey : null;
        }
    }

    /// <summary>
    /// The key a new pointer save is refused with, or null. The name is checked first (length, syntax, then uniqueness), then the accessor.
    /// </summary>
    public string? RefusePointer(WiredVariableDefinition proposed) => RefuseName(proposed.ItemId, proposed.Name, pointer: true) ?? RefuseAccessor(proposed);

    /// <summary>
    /// The key a pointer's accessor is refused with, or null. The accessor must be a context variable of its own that holds a value (anything else, an echo or nothing, is a missing variable) and a pointer is never an accessor.
    /// </summary>
    public string? RefuseAccessor(WiredVariableDefinition proposed)
    {
        lock (_gate) {
            if (!TryDefinitionId(proposed.PointerAccessor ?? "", out var accessorId) || directory.Find(accessorId) is not { } accessor || accessor.RoomId != roomId) {
                return WiredVariableDefinitions.MissingVariableKey;
            }

            if (accessor.IsPointer) {
                return WiredVariableDefinitions.NeedsExecutionContextKey;
            }

            return accessor.Target != WiredVariableTarget.Context || !accessor.HasValue || accessor.Link is not null ? WiredVariableDefinitions.MissingVariableKey : null;
        }
    }

    /// <summary>The reference variables in the owner's rooms that read one shared variable of this room.</summary>
    public IReadOnlyList<WiredVariableDefinition> ListReferences(uint sharedItemId) => directory.ListReferences(roomId, sharedItemId);

    /// <summary>The shared variables this room's owner offers from their other rooms, in directory order.</summary>
    public IReadOnlyList<WiredSharedVariable> ListShared() => directory.GetRoomOwner(roomId) is { } owner ? directory.ListShared(owner, roomId) : [];

    /// <summary>
    /// A parent change seen through an interceptable part (a Time Utilities Value part): the change keyed by the part, with the part's
    /// before and after values. Null when the reference is not such a part of the changed variable.
    /// </summary>
    internal WiredVariableChange? ProjectPartChange(WiredVariableReference reference, WiredVariableChange change)
    {
        lock (_gate) {
            if (derive?.Invoke(reference) is not { } derived || derived.Write is null && !derived.Interceptable
                || !TryDefinitionId(reference.Token, out var partId)
                || Resolve(reference, derived.Write is not null) is not { Definition: { } parent } resolved
                || parent.ItemId != change.Key.DefinitionId || parent.Target != change.Key.Target || change.InternalKey.Length != 0) {
                return null;
            }

            var before = change.Before is null ? null : resolved.Convert!(change.Before);
            var after = change.After is null ? null : resolved.Convert!(change.After);

            // The part's own appearance decides the kind: a presence part (is_maxed) is created when it appears and removed when it goes, and
            // nothing happens while it stays absent. is_maxed fires on the writes that make it appear, keep it and remove it, not on a write while absent.
            if (before is null && after is null) {
                return null;
            }

            var kind = before is null ? WiredVariableChangeKind.Created : after is null ? WiredVariableChangeKind.Removed : WiredVariableChangeKind.Updated;

            return change with { Key = change.Key with { DefinitionId = partId }, Before = before, After = after, Kind = kind };
        }
    }

    public static bool TryDefinitionId(string token, out uint id) =>
        uint.TryParse(token.StartsWith("custom:", StringComparison.Ordinal) ? token[7..] : token,
            NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;

    private sealed record Resolved(WiredVariableDefinition? Definition, WiredVariableReference? Builtin, WiredVariableAuthorization? Authorization,
        Func<WiredVariableValue, WiredVariableValue?>? Convert = null, Func<long, long, long?>? Compose = null);
}
