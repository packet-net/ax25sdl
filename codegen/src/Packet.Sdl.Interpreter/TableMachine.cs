using Packet.Sdl.IR;

namespace Packet.Sdl.Interpreter;

/// <summary>
/// What every machine over the emitted JSON tables shares, whatever its
/// verbs and atoms mean: the loaded tables, the current state, the inputs
/// held by a save, selecting the one transition (or subroutine path) whose
/// guard holds, and running an action chain box by box with its loop
/// regions. <see cref="DataLinkMachine"/> (figc4) and
/// <see cref="ManagementDataLinkMachine"/> (figc5) derive from it and say
/// what the boxes and atoms mean.
/// </summary>
/// <typeparam name="TInput">The machine's input record (an event name and the fields the machine reads).</typeparam>
public abstract class TableMachine<TInput>
{
    /// <summary>The deepest subroutine nesting a table may reach before it is taken to be recursive.</summary>
    protected const int MaxSubroutineDepth = 16;

    /// <summary>The most iterations one loop region may run before its predicate is taken to diverge.</summary>
    protected const int MaxLoopIterations = 4096;

    /// <summary>Transition id reported when the current state saves the injected event (the figure's Save symbol): nothing happens and the event is held.</summary>
    public const string SaveTransitionId = "save";

    /// <summary>The machine's tables, as loaded.</summary>
    protected TableSet Tables { get; }

    /// <summary>The current state, a page name of <see cref="Tables"/>.</summary>
    public string State { get; protected set; }

    /// <summary>Inputs held by a save, head first, in arrival order.</summary>
    protected List<TInput> Held { get; }

    /// <summary>
    /// Inputs held by a save, head first, in arrival order (the SDL input
    /// queue's saved signals). Each is consumed in the first state entered
    /// that does not save it.
    /// </summary>
    public IReadOnlyList<TInput> HeldInputs => Held;

    protected TableMachine(TableSet tables, string initialState)
    {
        Tables = tables ?? throw new ArgumentNullException(nameof(tables));
        if (!tables.States.ContainsKey(initialState))
            throw new InvalidOperationException(
                $"unknown initial state `{initialState}`: tables define: {string.Join(", ", tables.States.Keys.Order(StringComparer.Ordinal))}");
        State = initialState;
        Held = new List<TInput>();
    }

    /// <summary>Copy the shared part of <paramref name="other"/> (for a derived class's deep copy).</summary>
    protected TableMachine(TableMachine<TInput> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Tables = other.Tables;
        State = other.State;
        Held = new List<TInput>(other.Held);
    }

    /// <summary>
    /// True when the current state saves <paramref name="eventName"/>. A
    /// caller that routes unhandled inputs to a page's "all other" column
    /// must ask this first: an asterisk input covers only the signals a
    /// state neither inputs nor saves, so an explicit save takes precedence
    /// (asterisk input: ITU-T Z.103 / Z.100; docs/golden-traces.md, "Saves").
    /// </summary>
    public bool IsSavedHere(string eventName) => Tables.States[State].IsSaved(eventName);

    /// <summary>True when the current state's page draws an arm for <paramref name="eventName"/>.</summary>
    public bool HandlesHere(string eventName) =>
        Tables.States[State].Transitions.Any(t => string.Equals(t.On, eventName, StringComparison.Ordinal));

    // ─── Guards ───────────────────────────────────────────────────────

    /// <summary>The truth value of one guard atom, against the machine's state and the current input.</summary>
    protected abstract bool EvaluateAtom(string atom);

    /// <summary>One guard conjunct.</summary>
    protected bool EvaluateTerm(GuardTermIR term)
    {
        var value = EvaluateAtom(term.Atom);
        return term.Negate ? !value : value;
    }

    /// <summary>
    /// The one transition of the current page on <paramref name="eventName"/>
    /// whose guard holds, evaluated against the pre-transition state (the
    /// tables are built for select-then-execute).
    /// </summary>
    /// <exception cref="InvalidOperationException">The page has no arm for the event, no guard holds, or more than one does.</exception>
    protected TransitionRow SelectTransition(string eventName)
    {
        var page = Tables.States[State];
        var candidates = page.Transitions.Where(t => string.Equals(t.On, eventName, StringComparison.Ordinal)).ToList();
        if (candidates.Count == 0)
        {
            var known = page.Transitions.Select(t => t.On).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
            throw new InvalidOperationException(
                $"state {State} has no transition for event `{eventName}`. Events handled here: {string.Join(", ", known)}");
        }

        var matching = candidates.Where(t => t.Guard.All(EvaluateTerm)).ToList();
        if (matching.Count == 0)
            throw new InvalidOperationException(
                $"state {State}, event `{eventName}`: no guard matched. Candidates: " +
                string.Join("; ", candidates.Select(t => $"{t.Id} [{t.GuardText}]")));
        if (matching.Count > 1)
            throw new InvalidOperationException(
                $"state {State}, event `{eventName}`: {matching.Count} transitions match simultaneously: the table is non-deterministic here: " +
                string.Join("; ", matching.Select(t => $"{t.Id} [{t.GuardText}]")));
        return matching[0];
    }

    /// <summary>Move to <paramref name="next"/>, the next state of transition <paramref name="transitionId"/>.</summary>
    /// <exception cref="InvalidOperationException">The tables define no such state.</exception>
    protected void Enter(string next, string transitionId)
    {
        if (!Tables.States.ContainsKey(next))
            throw new InvalidOperationException($"transition {transitionId} targets unknown state `{next}`");
        State = next;
    }

    // ─── Action chains ────────────────────────────────────────────────

    /// <summary>Run an action chain, a loop region that starts at a box running as a loop.</summary>
    protected void ExecuteActions(IReadOnlyList<ActionRow> actions, IReadOnlyList<LoopRow> loops, int depth)
    {
        if (depth > MaxSubroutineDepth)
            throw new InvalidOperationException($"subroutine call depth exceeded {MaxSubroutineDepth}: recursive tables?");

        var i = 0;
        while (i < actions.Count)
        {
            var loop = loops.FirstOrDefault(l => l.Start == i && l.Length > 0);
            if (loop is not null)
            {
                RunLoop(actions, loop, depth);
                i = loop.Start + loop.Length;
                continue;
            }

            Apply(actions[i], depth);
            i++;
        }
    }

    private void RunLoop(IReadOnlyList<ActionRow> actions, LoopRow loop, int depth)
    {
        var iterations = 0;
        if (loop.TestAtEnd)
        {
            do
            {
                RunRange(actions, loop, depth, ref iterations);
            }
            while (EvaluateTerm(loop.Predicate));
        }
        else
        {
            while (EvaluateTerm(loop.Predicate))
            {
                RunRange(actions, loop, depth, ref iterations);
            }
        }
    }

    private void RunRange(IReadOnlyList<ActionRow> actions, LoopRow loop, int depth, ref int iterations)
    {
        if (++iterations > MaxLoopIterations)
            throw new InvalidOperationException($"loop over actions[{loop.Start}..{loop.Start + loop.Length - 1}] exceeded {MaxLoopIterations} iterations: diverging predicate `{loop.Predicate.Atom}`");
        for (var j = loop.Start; j < loop.Start + loop.Length; j++)
            Apply(actions[j], depth);
    }

    /// <summary>One action box, by its SDL shape class.</summary>
    private void Apply(ActionRow action, int depth)
    {
        switch (action.Kind)
        {
            case "signal_upper":
                ApplySignalUpper(action.Verb);
                return;
            case "signal_lower":
                ApplySignalLower(action.Verb);
                return;
            case "internal_out":
                ApplyInternalOut(action.Verb);
                return;
            case "subroutine":
                InvokeSubroutine(action.Verb, depth);
                return;
            case "processing":
                ApplyProcessing(action.Verb, depth);
                return;
            default:
                throw new InvalidOperationException($"unknown action kind `{action.Kind}` for verb `{action.Verb}`");
        }
    }

    /// <summary>A signal to the upper layer.</summary>
    protected abstract void ApplySignalUpper(string verb);

    /// <summary>A signal to the lower layer (a frame, or a link multiplexer primitive).</summary>
    protected abstract void ApplySignalLower(string verb);

    /// <summary>An internal signal (a post to the machine's own queue).</summary>
    protected abstract void ApplyInternalOut(string verb);

    /// <summary>A processing box.</summary>
    protected abstract void ApplyProcessing(string verb, int depth);

    /// <summary>A subroutine call box.</summary>
    protected abstract void InvokeSubroutine(string verb, int depth);

    // ─── Subroutines ──────────────────────────────────────────────────

    /// <summary>
    /// Run the subroutine table <paramref name="name"/>, called from a box
    /// labelled <paramref name="verb"/>: its path guards are evaluated live,
    /// against the state as the chain has left it, and exactly one must hold.
    /// </summary>
    /// <exception cref="InvalidOperationException">No table has that name, or no path guard holds, or more than one does.</exception>
    protected void RunSubroutine(string verb, string name, int depth)
    {
        if (!Tables.Subroutines.TryGetValue(name, out var sub))
            throw new InvalidOperationException(
                $"subroutine call `{verb}` does not bind to any subroutine table (tried `{name}`). " +
                $"Known: {string.Join(", ", Tables.Subroutines.Keys.Order(StringComparer.Ordinal))}");

        var matching = sub.Paths.Where(p => p.Guard.All(EvaluateTerm)).ToList();
        if (matching.Count == 0)
            throw new InvalidOperationException(
                $"subroutine {name}: no path guard matched. Paths: " +
                string.Join("; ", sub.Paths.Select(p => $"{p.Id} [{p.GuardText}]")));
        if (matching.Count > 1)
            throw new InvalidOperationException(
                $"subroutine {name}: {matching.Count} paths match simultaneously: the table is non-deterministic here: " +
                string.Join("; ", matching.Select(p => $"{p.Id} [{p.GuardText}]")));

        OnSubroutinePath(name, matching[0]);
        ExecuteActions(matching[0].Actions, matching[0].Loops, depth + 1);
        AfterSubroutinePath(name, matching[0]);
    }

    /// <summary>A subroutine path has been selected and is about to run (for coverage).</summary>
    protected virtual void OnSubroutinePath(string name, SubroutinePathRow path)
    {
    }

    /// <summary>A subroutine path has run.</summary>
    protected virtual void AfterSubroutinePath(string name, SubroutinePathRow path)
    {
    }
}
