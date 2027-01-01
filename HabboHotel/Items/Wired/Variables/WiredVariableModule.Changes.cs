namespace Plus.HabboHotel.Items.Wired.Variables;

public sealed partial class WiredVariableModule
{
    public bool Mutate(WiredVariableReference reference, WiredVariableHolder holder, WiredVariableMutation mutation,
        long value, WiredVariableFrame frame, int origin = 0) => Change(reference, holder, mutation, _ => value, frame, origin);

    /// <summary>Arithmetic reads and writes the same locked value, including through references in another room.</summary>
    // Test seam: runs between target resolution and admission, with the attempt number.
    internal Action<int>? ResolutionHook { get; set; }

    private const int AdmissionAttempts = 3;

    public bool Change(WiredVariableReference reference, WiredVariableHolder holder, WiredVariableMutation mutation,
        Func<long, long> transform, WiredVariableFrame frame, int origin = 0, bool notifyUnchanged = false)
    {
        // v2 gate writes are admitted to the per-gate sequencer; everything else runs the original path.
        if (builtins?.SequencesGateWrites == true) {
            return ChangeAdmitted(reference, holder, mutation, transform, frame, origin, notifyUnchanged, admittedTarget: null);
        }

        Action? completed;
        bool changed;

        lock (_gate) {
            changed = ChangeLocked(reference, holder, mutation, transform, frame, origin, notifyUnchanged, out completed);
        }

        if (changed) {
            completed?.Invoke();
        }

        return changed;
    }

    // Aliases are resolved before admission so the gate lane sees the real target, without holding the module lock
    // across it. The admitted target is then compared with the fresh authorized resolution under the lock: a fresh
    // write retries admission a few times, a replay (which carries its admitted target) refuses on any mismatch.
    private bool ChangeAdmitted(WiredVariableReference reference, WiredVariableHolder holder, WiredVariableMutation mutation,
        Func<long, long> transform, WiredVariableFrame frame, int origin, bool notifyUnchanged, WiredVariableReference? admittedTarget)
    {
        for (var attempt = 1; attempt <= (admittedTarget is null ? AdmissionAttempts : 1); attempt++) {
            var target = admittedTarget ?? WriteTarget(reference);
            ResolutionHook?.Invoke(attempt);
            var effective = transform;
            var admission = WiredAdmission.Proceed;
            IDisposable? scope = null;

            if (builtins != null) {
                // Native gates admit bounded room state; custom variable arithmetic remains signed 64-bit.
                Func<int, int> bounded = current =>
                {
                    var next = transform(current);

                    return next is >= int.MinValue and <= int.MaxValue ? (int)next : current;
                };
                var supplied = bounded;
                scope = builtins.Admit(target, holder, ref bounded,
                    replayed => () => ChangeAdmitted(reference, holder, mutation,
                        current => current is >= int.MinValue and <= int.MaxValue ? replayed((int)current) : current,
                        frame, origin, notifyUnchanged, target),
                    () => admittedTarget is not null || WriteTarget(reference) == target, out admission);

                if (!ReferenceEquals(supplied, bounded)) {
                    var admitted = bounded;
                    effective = current => current is >= int.MinValue and <= int.MaxValue ? admitted((int)current) : current;
                }
            }

            // The admission, if any, is held until the completion callback has run.
            using (scope) {
                if (admission == WiredAdmission.Deferred) {
                    return true;
                }

                if (admission == WiredAdmission.Stale) {
                    continue;
                }

                // A transform already evaluated against an old target is never reused or re-run.
                var evaluated = !ReferenceEquals(effective, transform);
                var changed = ChangeIfTargetHolds(reference, holder, mutation, effective, frame, origin, notifyUnchanged, target,
                    retryable: admittedTarget is null && !evaluated);

                if (changed is { } result) {
                    return result;
                }
            }
        }

        return false;
    }

    // Null when the target moved and a fresh write may retry admission.
    private bool? ChangeIfTargetHolds(WiredVariableReference reference, WiredVariableHolder holder, WiredVariableMutation mutation,
        Func<long, long> transform, WiredVariableFrame frame, int origin, bool notifyUnchanged, WiredVariableReference target, bool retryable)
    {
        Action? completed;
        bool changed;

        lock (_gate) {
            if (WriteTargetLocked(reference) != target) {
                return retryable ? null : false;
            }

            changed = ChangeLocked(reference, holder, mutation, transform, frame, origin, notifyUnchanged, out completed);
        }

        if (changed) {
            completed?.Invoke();
        }

        return changed;
    }

    private bool ChangeLocked(WiredVariableReference reference, WiredVariableHolder holder, WiredVariableMutation mutation,
        Func<long, long> transform, WiredVariableFrame frame, int origin, bool notifyUnchanged, out Action? completed)
    {
        completed = null;

        if (frame.Depth >= 32 || !ValidateHolder(reference, holder, frame)) {
            return false;
        }

        var resolved = Resolve(reference, true);

        if (resolved is null) {
            return false;
        }

        if (resolved.Builtin is { } builtin) {
            return ChangeBuiltin(builtin, holder, mutation, transform, frame, origin, out completed);
        }

        var definition = resolved.Definition!;

        if (resolved.Compose is { } compose) {
            // Writing a Time Utilities Value part rewrites the parent's value.
            if (mutation != WiredVariableMutation.Set) {
                return false;
            }

            var convert = resolved.Convert!;
            var part = transform;
            transform = parent => convert(new(parent, null, null)) is { } current && compose(parent, part(current.Value)) is { } next ? next : parent;
        }

        if (definition.IsDurable && (!holder.CanPersist || holder.Target == WiredVariableTarget.User && holder.StableId <= 0)) {
            return false;
        }

        if (mutation == WiredVariableMutation.Set && !definition.HasValue) {
            return false;
        }

        if (definition.Target == WiredVariableTarget.Global && mutation != WiredVariableMutation.Set) {
            return false;
        }

        var key = Key(definition, holder);
        var store = Store(definition, frame);

        if (definition.Target == WiredVariableTarget.Context) {
            if (mutation == WiredVariableMutation.Give && frame.Context.Read(key) != null) {
                return false;
            }

            if (mutation is WiredVariableMutation.Set or WiredVariableMutation.Remove) {
                store = frame.Context.Owner(key) ?? frame.Context;
            }
        }

        var acceptedUnchangedWrite = false;
        var write = store.Mutate(key, previous =>
        {
            var current = previous ?? (definition.Target == WiredVariableTarget.Global ? new(definition.InitialValue, null, null) : null);

            if (mutation == WiredVariableMutation.Give && current is not null) {
                return previous;
            }

            if (mutation is WiredVariableMutation.Set or WiredVariableMutation.Remove && current is null) {
                return previous;
            }

            if (mutation == WiredVariableMutation.Remove) {
                return null;
            }

            // A variable without a value is held as -1 (it reads -1, and after the box is switched to having a value, +1 gives 0).
            var next = definition.HasValue ? transform(current?.Value ?? 0) : -1;

            if (mutation == WiredVariableMutation.Set && !notifyUnchanged && previous is not null && previous.Value == next) {
                return previous;
            }

            // A Give with override re-creates the value even when it is unchanged.
            acceptedUnchangedWrite = (notifyUnchanged && mutation == WiredVariableMutation.Set) || mutation == WiredVariableMutation.Replace;
            var now = clock.GetUtcNow();

            return new(next, previous is null || mutation == WiredVariableMutation.Replace ? now : previous.CreatedAt, now);
        }, definition.IsDurable ? resolved.Authorization : null);

        if (!write.Changed && !acceptedUnchangedWrite) {
            return false;
        }

        if (write.Before?.Value != write.After?.Value || (write.Before is null) != (write.After is null)) {
            Interlocked.Increment(ref _valueChanges);

            if (write.Before is { } before && write.After is { } after && after.Value < before.Value) {
                Interlocked.Increment(ref _valueDecreases);
            }
        }

        // Every successful Give, including an override of an existing value, fires Variable Changed as created and never as changed.
        _changes.Enqueue(new(definition.RoomId, key, write.After is null ? WiredVariableChangeKind.Removed :
            write.Before is null || mutation == WiredVariableMutation.Replace ? WiredVariableChangeKind.Created : WiredVariableChangeKind.Updated,
            write.Before, write.After, holder.EntityId, frame.Depth + 1)
        { Origin = origin, Shared = definition.Availability == WiredVariableAvailability.Shared, Valueless = !definition.HasValue });

        return true;
    }

    private bool ChangeBuiltin(WiredVariableReference builtin, WiredVariableHolder holder, WiredVariableMutation mutation,
        Func<long, long> transform, WiredVariableFrame frame, int origin, out Action? completed)
    {
        completed = null;
        var quest = RoomWiredBuiltinVariables.IsQuestValue(builtin);

        if (mutation != WiredVariableMutation.Set && (quest || RoomWiredBuiltinVariables.CarriesPresenceValue(builtin))) {
            var held = builtins?.Read(builtin, holder, frame);

            // Give keeps a present value; Replace sets it; Remove takes it away, except from a quest, which stays.
            if (mutation == WiredVariableMutation.Give && held is not null || mutation == WiredVariableMutation.Remove && (held is null || quest)) {
                return false;
            }

            var given = mutation == WiredVariableMutation.Remove ? 0 : transform(held?.Value ?? 0);

            if (given is < int.MinValue or > int.MaxValue || !builtins!.Write(builtin, holder, (int)given, frame, out completed)) {
                return false;
            }

            // A quest start reports as created and a new progress as changed; the quest itself is never re-created.
            if (quest && builtins.Read(builtin, holder, frame) is { } written && written.Value != held?.Value) {
                _changes.Enqueue(new(roomId, new(0, holder.Target, holder.StorageId),
                    held is null ? WiredVariableChangeKind.Created : WiredVariableChangeKind.Updated, held, written, holder.EntityId, frame.Depth + 1)
                { Origin = origin, InternalKey = RoomWiredBuiltinVariables.Normalize(builtin.Token) });
            }

            return true;
        }

        if (mutation != WiredVariableMutation.Set) {
            // Presence flags are not numeric operands; their dedicated source owns creation/removal.
            // The supported area flags cannot be intercepted according to the native variable metadata.
            return builtins?.MutatePresence(builtin, holder, mutation, frame) == true;
        }

        var current = builtins?.Read(builtin, holder, frame);

        if (current is null) {
            return false;
        }

        var next = transform(current.Value);

        if (next is < int.MinValue or > int.MaxValue || next == current.Value || !builtins!.Write(builtin, holder, (int)next, frame, out completed)) {
            return false;
        }

        var after = builtins.Read(builtin, holder, frame);

        if (after is not null && after.Value != current.Value && builtins.CanInterceptChanges(builtin, holder, frame)) {
            _changes.Enqueue(new(roomId, new(0, holder.Target, holder.StorageId), WiredVariableChangeKind.Updated,
                current, after, holder.EntityId, frame.Depth + 1)
            { Origin = origin, InternalKey = RoomWiredBuiltinVariables.Normalize(builtin.Token) });
        }

        return true;
    }
}
