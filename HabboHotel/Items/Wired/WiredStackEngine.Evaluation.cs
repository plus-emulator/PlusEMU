using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Modern.Addons;
using Plus.HabboHotel.Items.Wired.Modern.Selectors;
using Plus.HabboHotel.Items.Wired.Plugins;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Items.Wired.Variables;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Items.Wired;

internal sealed partial class WiredStackEngine
{
    private RuntimeFiring? _activeFiring;

    private RuntimeFiring BeginFiring(IWiredItem source, WiredRuntimeContext context, bool? negative, object[][]? actors = null,
        IWiredContextualTrigger? trigger = null, bool called = false, long? firedAt = null)
    {
        context.Trigger ??= source;
        var firing = new RuntimeFiring(source, GetStack(source), context, firedAt ?? _now());
        context.Capture(firing.Stack);
        firing.Steps = EvaluateFiring(firing, negative, actors, trigger, called).GetEnumerator();

        return firing;
    }

    private bool ResumeFiring(RuntimeFiring firing, bool transfer = false)
    {
        if (firing.Cancelled || !IsActorPresent(new([], firing.Context.Depth, Runtime: firing.Context))
            || firing.Positions.Any(position => !IsAttached(position.Box) || position.Box.Item.MovementGeneration != position.Generation
                || (position.Box.Item.GetX, position.Box.Item.GetY, position.Box.Item.GetZ) != (position.X, position.Y, position.Z))) {
            firing.Cancelled = true;

            return true;
        }

        var previous = _activeFiring;
        _activeFiring = firing;

        try {
            while (true) {
                if (firing.Next == null) {
                    if (!firing.Steps.MoveNext()) {
                        SettleFlashes(firing);

                        return true;
                    }

                    firing.Next = firing.Steps.Current;
                }

                if (firing.Next.CostsExecution && OutOfBudget()) {
                    return false;
                }

                var step = firing.Next;
                firing.Next = null;
                var previousTransfer = _transferringDispatch;
                _transferringDispatch = transfer && step.TransfersReservation ? _dispatches.Peek() : null;

                try {
                    step.Run();
                }
                finally {
                    _transferringDispatch = previousTransfer;
                }

                if (firing.Cancelled) {
                    SettleFlashes(firing);

                    return true;
                }
            }
        }
        catch (Exception error) {
            _error(error);
            firing.Cancelled = true;
            SettleFlashes(firing);

            return true;
        }
        finally {
            _activeFiring = previous;
        }
    }

    // An accepted firing's flashes go out with its effects on the next wired tick; a firing that stops short flashes at once.
    private void SettleFlashes(RuntimeFiring firing)
    {
        if (firing.Flashes.Count == 0) {
            return;
        }

        Item[] items = [.. firing.Flashes];
        firing.Flashes.Clear();

        var visits = firing.Context.Event.Visits;

        if (firing.Accepted && firing.HasEffects && !firing.Cancelled) {
            HoldFlashes(items, _cycle + 1, visits);

            return;
        }

        var previous = _activeFiring;
        _activeFiring = null;

        try {
            foreach (var item in items) {
                Flash(item, visits);
            }
        }
        finally {
            _activeFiring = previous;
        }
    }

    private IEnumerable<EvaluationStep> EvaluateFiring(RuntimeFiring firing, bool? negative, object[][]? actors,
        IWiredContextualTrigger? trigger, bool called)
    {
        var context = firing.Context;
        var stack = firing.Stack;
        var selectors = new List<IWiredItem>();

        foreach (var selector in WiredSelectorModule.FiltersLast(stack.OfType<IWiredContextualSelector>().Where(RuntimeSupported),
                     selector => selector.FiltersExisting(context))) {
            var passed = false;
            yield return new(() => passed = InvokeRuntime(selector, context, () => { ComposeSelector(context, selector.Select(context)); return true; }));

            if (!passed) {
                yield break;
            }

            selectors.Add(selector);
        }

        context.Selected = new(
            context.SelectorKinds.HasFlag(WiredSelectionKind.Furni) ? context.SelectorPool.FurniIds : context.Triggering.FurniIds,
            context.SelectorKinds.HasFlag(WiredSelectionKind.Users) ? context.SelectorPool.UserIds : context.Triggering.UserIds);
        var addons = stack.OfType<IWiredContextualAddon>().Where(RuntimeSupported).ToArray();

        foreach (var addon in addons.Where(x => !x.AfterConditions)) {
            var passed = false;
            yield return new(() =>
            {
                passed = InvokeRuntime(addon, context, () => addon.Apply(context));
                ApplySelectorLimits(context);
            });

            if (!passed) {
                yield break;
            }
        }

        ApplySelectorLimits(context);

        // The final trigger gate runs once the selector pool is ready and before any condition: a walks-on trigger whose selector pool rejected the walked tile flashes nothing.
        if (trigger != null && !trigger.CanTrigger(context)) {
            yield break;
        }

        // A selector flashes each time its stack runs past the gate. A called stack runs its selectors without flashing them.
        if (!called) {
            foreach (var selector in selectors) {
                Flash(selector);
            }
        }

        var conditions = called ? [] : stack.Where(x => IsKind(x, InteractionType.WiredCondition)).ToArray();
        var scoped = called ? null : context.Policy.Addons.Conditions;
        var grouped = scoped == null ? [] : conditions.Where(c => scoped.ConditionIds.Contains(c.Item.Id)).ToArray();

        // An evaluation add-on that selects none of this stack's conditions applies to all of them.
        if (scoped != null && grouped.Length == 0) {
            grouped = conditions;
        }

        var ordinary = scoped == null ? conditions : conditions.Except(grouped).ToArray();
        var matched = 0;

        foreach (var condition in ordinary) {
            var outcome = WiredConditionResult.Failed;

            foreach (var step in EvaluateCondition(condition, context, actors, result => outcome = result)) {
                yield return step;
            }

            // A condition without an answer ends the firing: no actions, no "else" actions, no flash of the trigger.
            if (outcome == WiredConditionResult.Skipped) {
                firing.Skipped = true;
                yield break;
            }

            if (outcome == WiredConditionResult.Passed) {
                matched++;
                Flash(condition);
            }
        }

        var conditionsPassed = called || MatchConditions(context.Policy, matched, ordinary.Length);

        if (scoped != null) {
            matched = 0;

            foreach (var condition in grouped) {
                var outcome = WiredConditionResult.Failed;

                foreach (var step in EvaluateCondition(condition, context, actors, result => outcome = result)) {
                    yield return step;
                }

                if (outcome == WiredConditionResult.Skipped) {
                    firing.Skipped = true;
                    yield break;
                }

                if (outcome == WiredConditionResult.Passed) {
                    matched++;
                    Flash(condition);
                }
            }

            conditionsPassed &= WiredConditionPolicyEvaluator.Matches(scoped.Mode, matched, grouped.Length, scoped.Count);
        }

        firing.ConditionsPassed = conditionsPassed;

        if (trigger is Modern.Triggers.WiredModernTrigger modern) {
            modern.AfterConditions(context);
        }

        if (context.Event.Kind == WiredEventKind.Variable) {
            if (context.Event.EventItem is { } holderItem) {
                context.Selected.FurniIds.Add(holderItem.Id);
            }

            if (context.Event.TargetUser is { } holderUser) {
                context.Selected.UserIds.Add(holderUser.VirtualId);
            }
        }

        // A Receive Signal stack whose condition fails runs its negative actions, so a negative Send Signal in it carries the signal on to the next hop.
        var negativeSignal = negative == false && !called && !conditionsPassed && context.Event.Kind == WiredEventKind.Signal
            && stack.Any(x => IsKind(x, InteractionType.WiredEffect) && x is IWiredContextualAction { IsNegative: true });

        if (!negativeSignal && negative is { } requested && (requested ? conditionsPassed : !conditionsPassed)) {
            // A Receive Signal trigger whose condition fails still flashes, with the antenna and the sender in the same batch; its condition and actions stay at rest.
            if (!requested && !called && context.Event.Kind == WiredEventKind.Signal) {
                Flash(firing.Source);
            }

            yield break;
        }

        var actions = stack.Where(x => IsKind(x, InteractionType.WiredEffect) && x.Type != WiredBoxType.AddonRandomEffect
            && (x is IWiredContextualAction action && action.IsNegative) == (!conditionsPassed && (negative == null || negativeSignal))).ToArray();

        if (negative == null && !conditionsPassed && actions.Length == 0) {
            // A click trigger flips even when its date condition fails; the failed condition and the actions it gates stay at rest.
            Flash(firing.Source);

            yield break;
        }

        foreach (var addon in addons.Where(x => x.AfterConditions)) {
            var passed = false;
            yield return new(() => passed = InvokeRuntime(addon, context, () => addon.Apply(context)));

            if (!passed) {
                yield break;
            }
        }

        if (context.Policy.Addons.ActionPicker is { } stateful) {
            var ids = stateful.Pick(actions.Select(x => x.Item.Id).ToArray()).ToHashSet();
            actions = actions.Where(x => ids.Contains(x.Item.Id)).ToArray();
        }
        else if (context.Policy.ChooseActions is { } picker) {
            actions = picker(actions).Where(actions.Contains).Distinct().ToArray();
        }
        else if (stack.Any(x => x.Type == WiredBoxType.AddonRandomEffect) && actions.Length > 0) {
            actions = [actions[Random.Shared.Next(actions.Length)]];
        }

        var actor = actions.Any(x => x is IWiredFiringPreparation)
            ? context.Targets.ResolveUsers(context, context.Event.Actor == null ? [] : [context.Event.Actor.VirtualId], WiredSources.Selected).FirstOrDefault() : null;
        object[] arguments = actor?.GetClient()?.GetHabbo() is { } habbo ? [habbo] : [];
        var legacy = new WiredExecutionContext(arguments, context.Depth, _actorVisit?.Invoke(arguments), context);
        var ready = new List<IWiredItem>();

        foreach (var action in actions) {
            if (action is IWiredFiringPreparation preparation) {
                var passed = false;
                yield return new(() => passed = Invoke(action, legacy, () => preparation.Prepare(arguments)));

                if (!passed) {
                    continue;
                }
            }

            ready.Add(action);
        }

        yield return new(() =>
        {
            context.VariableChanges = context.Policy.Addons.ExecuteInOrder ? null : new WiredVariableChangeBatch();
            firing.HasEffects = ready.Count > 0;
            // The add-ons and the trigger flash before the actions run, so a flash an action sends early (before a movement) carries the whole stack.
            firing.Accepted = ScheduleActions(firing.Source, stack, ready.ToArray(), legacy,
                action => action is IWiredConfiguredItem configured ? WiredConfigurationLimits.DelayMilliseconds(context.ConfigurationOf(configured).Delay) : GetDelay(action),
                firing.FiredAt, prepared: true, accepted: () =>
                {
                    foreach (var addon in addons) {
                        Flash(addon);
                    }

                    // A called stack flashes its actions, not its own trigger.
                    if (!called) {
                        Flash(firing.Source);
                    }
                });
        }, CostsExecution: false, TransfersReservation: true);
    }

    private static void ApplySelectorLimits(WiredRuntimeContext context)
    {
        if (context.Policy.Addons.FurniLimit is not >= 0 && context.Policy.Addons.UserLimit is not >= 0) {
            return;
        }

        var pool = new WiredSelectedIds();
        pool.FurniIds.UnionWith(context.SelectorFurniOrder);
        pool.UserIds.UnionWith(context.SelectorUserOrder);
        var filtered = context.Policy.Addons.FilterSelection(pool, context.SelectorFurniOrder, context.SelectorUserOrder);
        context.SelectorFurniOrder.RemoveAll(id => !filtered.FurniIds.Contains(id));
        context.SelectorUserOrder.RemoveAll(id => !filtered.UserIds.Contains(id));
        context.SelectorPool.FurniIds.Clear();
        context.SelectorPool.FurniIds.UnionWith(filtered.FurniIds);
        context.SelectorPool.UserIds.Clear();
        context.SelectorPool.UserIds.UnionWith(filtered.UserIds);
        context.Selected = new(
            context.SelectorKinds.HasFlag(WiredSelectionKind.Furni) ? context.SelectorPool.FurniIds : context.Triggering.FurniIds,
            context.SelectorKinds.HasFlag(WiredSelectionKind.Users) ? context.SelectorPool.UserIds : context.Triggering.UserIds);
    }

    private IEnumerable<EvaluationStep> EvaluateCondition(IWiredItem condition, WiredRuntimeContext context,
        object[][]? actors, Action<WiredConditionResult> result)
    {
        if (actors == null) {
            yield return new(() => result(InvokeCondition(condition, context)));
            yield break;
        }

        // A plugin condition hears about every avatar in one question.
        if (condition is WiredPluginCondition plugin) {
            var asked = actors.Select(arguments => ConditionActor(context, arguments)).OfType<RoomUser>().ToArray();
            var outcome = WiredConditionResult.Failed;

            if (asked.Length > 0) {
                yield return new(() =>
                {
                    var passed = InvokeRuntime(plugin, context, () => RuntimeSupported(plugin) && (outcome = plugin.EvaluateAny(context, asked)) == WiredConditionResult.Passed);
                    outcome = passed ? WiredConditionResult.Passed : outcome == WiredConditionResult.Skipped ? WiredConditionResult.Skipped : WiredConditionResult.Failed;
                });
            }

            result(outcome);
            yield break;
        }

        foreach (var arguments in actors) {
            var outcome = WiredConditionResult.Failed;

            if (condition is not IWiredContextualItem) {
                yield return new(() => outcome = Execute(condition, CreateContext(arguments, context.Depth)) ? WiredConditionResult.Passed : WiredConditionResult.Failed);
            }
            else {
                if (ConditionActor(context, arguments) is not { } actor) {
                    continue;
                }

                var actorContext = context.ForActor(actor);
                yield return new(() => outcome = InvokeCondition(condition, actorContext));
            }

            if (outcome != WiredConditionResult.Failed) {
                result(outcome);
                yield break;
            }
        }

        result(WiredConditionResult.Failed);
    }

    /// <summary>The avatar that a condition is asked about, when it is still the avatar of this dispatch and the stack may select it.</summary>
    private RoomUser? ConditionActor(WiredRuntimeContext context, object[] arguments)
    {
        var actor = arguments.OfType<RoomUser>().FirstOrDefault() ?? _actorVisit?.Invoke(arguments) as RoomUser;

        return actor == null || !context.UserIdentity.TryGetValue(actor.VirtualId, out var original) || !ReferenceEquals(actor, original)
            || !context.Targets.ResolveUsers(context, [actor.VirtualId], WiredSources.Selected, raw: true).Contains(actor) ? null : actor;
    }

    /// <summary>Runs a condition. Only a condition with three results can give <see cref="WiredConditionResult.Skipped"/>.</summary>
    private WiredConditionResult InvokeCondition(IWiredItem condition, WiredRuntimeContext context)
    {
        if (condition is not IWiredTriStateCondition tristate) {
            return InvokeRuntime(condition, context, () => ExecuteRuntimeBody(condition, context)) ? WiredConditionResult.Passed : WiredConditionResult.Failed;
        }

        var outcome = WiredConditionResult.Failed;
        var passed = InvokeRuntime(condition, context, () =>
        {
            if (!RuntimeSupported(tristate)) {
                return false;
            }

            try {
                outcome = tristate.Evaluate(context);
            }
            finally {
                FlushExternal();
            }

            return outcome == WiredConditionResult.Passed;
        });

        return passed ? WiredConditionResult.Passed : outcome == WiredConditionResult.Skipped ? WiredConditionResult.Skipped : WiredConditionResult.Failed;
    }

    private sealed record EvaluationStep(Action Run, bool CostsExecution = true, bool TransfersReservation = false);
    private sealed class RuntimeFiring(IWiredItem source, IWiredItem[] stack, WiredRuntimeContext context, long firedAt) : IDisposable
    {
        public IWiredItem Source { get; } = source;
        public IWiredItem[] Stack { get; } = stack;
        public WiredRuntimeContext Context { get; } = context;
        public long FiredAt { get; } = firedAt;
        public (IWiredItem Box, long Generation, int X, int Y, double Z)[] Positions { get; } = stack.Select(box => (box, box.Item.MovementGeneration, box.Item.GetX, box.Item.GetY, box.Item.GetZ)).ToArray();
        public IEnumerator<EvaluationStep> Steps { get; set; } = null!;
        public EvaluationStep? Next { get; set; }
        public bool Accepted, Cancelled, ConditionsPassed, HasEffects;

        /// <summary>A condition had no answer, so the firing ended before any action was chosen.</summary>
        public bool Skipped;
        public List<Item> Flashes { get; } = [];
        public void Dispose() => Steps.Dispose();
    }
}
