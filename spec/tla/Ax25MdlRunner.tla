--------------------------- MODULE Ax25MdlRunner ---------------------------
(***************************************************************************)
(* Hand-written. How the generated Management Data Link tables             *)
(* (Ax25MdlTables) are run, independent of what any verb or atom means: a  *)
(* port of the shared table machine (codegen/src/Packet.Sdl.Interpreter/   *)
(* TableMachine.cs) as ManagementDataLinkMachine.cs uses it, in the shape  *)
(* of Ax25Runner.tla. It reaches every verb and atom through the constant  *)
(* operators below, the MDL meaning interface (spec/tla/                   *)
(* MdlMeaningInterface.md), and names no meaning module.                   *)
(*                                                                         *)
(* The tables are read through a named instance (MT!Pages, MT!Saves,       *)
(* MT!Subroutines), so this module exports none of the names every         *)
(* generated tables module defines and can sit beside the Data Link's      *)
(* (packet-net/ax25sdl#158). Its own names (Dispatch, SavedIn, Handles...) *)
(* are Ax25Runner's too, so a harness instantiates Ax25MdlSemantics under  *)
(* a name (MdlTwoStation.tla: MDL == INSTANCE Ax25MdlSemantics).           *)
(*                                                                         *)
(* Two runner options, set by the harness for both meanings alike:         *)
(* BindEvident (whether call names that are not a subroutine's name bind  *)
(* through EvidentBindings) and RetransmitStays (the next state of an arm  *)
(* that retransmits the XID command).                                      *)
(***************************************************************************)
LOCAL INSTANCE Integers
LOCAL INSTANCE Sequences
LOCAL INSTANCE FiniteSets
LOCAL INSTANCE TLC
LOCAL INSTANCE Ax25MdlValues
LOCAL MT == INSTANCE Ax25MdlTables

CONSTANTS
    Begin(_, _),           \* Begin(m, e): the dispatch context for input e on station record m
    Arrive(_, _),          \* Arrive(c, e): what the input itself does before any table row runs
    AtomError(_, _, _),    \* AtomError(c, e, atom): why atom cannot be answered here, "" when it can
    AtomValue(_, _, _),    \* AtomValue(c, e, atom): the atom's truth value, when AtomError is ""
    Processing(_, _, _),   \* Processing(c, e, verb): a processing box
    SignalUpper(_, _, _),  \* SignalUpper(c, e, verb): a signal to layer 3
    SignalLower(_, _, _),  \* SignalLower(c, e, verb): a frame to the lower layer
    AfterPath(_, _, _),    \* AfterPath(c, e, path): after a subroutine path has run
    BindEvident,           \* TRUE: the 15 call names that are no subroutine's name bind through EvidentBindings
    RetransmitStays        \* TRUE: an arm that retransmits the XID command goes to Negotiating, whatever it names

MaxLoopIterations == 4096

(***************************************************************************)
(* Guards                                                                  *)
(***************************************************************************)

RECURSIVE EvalTerms(_, _, _, _)
EvalTerms(c, e, terms, i) ==
    IF i > Len(terms) THEN [v |-> TRUE, err |-> ""]
    ELSE LET a == terms[i][1]
             why == AtomError(c, e, a)
         IN  IF why # "" THEN [v |-> FALSE, err |-> why]
             ELSE IF AtomValue(c, e, a) = terms[i][2] THEN [v |-> FALSE, err |-> ""]
             ELSE EvalTerms(c, e, terms, i + 1)

SelectGuard(c, e, gs) ==
    LET rs == [j \in 1..Len(gs) |-> EvalTerms(c, e, gs[j], 1)]
        bad == {j \in 1..Len(gs) : rs[j].err # ""}
        hit == {j \in 1..Len(gs) : rs[j].err = "" /\ rs[j].v}
    IN  IF bad # {} THEN [err |-> rs[CHOOSE j \in bad : \A j2 \in bad : j <= j2].err, i |-> 0]
        ELSE IF hit = {} THEN [err |-> "no guard matched", i |-> 0]
        ELSE IF Cardinality(hit) > 1
             THEN [err |-> ToString(Cardinality(hit)) \o " transitions match simultaneously: the table is non-deterministic here", i |-> 0]
        ELSE [err |-> "", i |-> CHOOSE j \in hit : TRUE]

(***************************************************************************)
(* Call sites (ManagementDataLinkMachine.InvokeSubroutine)                 *)
(***************************************************************************)

\* As drawn, only the three T1 calls bind: their names are their
\* subroutines' with spaces for underscores.
AsDrawnBindings ==
    ("Initiate T1 Negotiation" :> "Initiate_T1_Negotiation") @@
    ("T1 Negotiation Response" :> "T1_Negotiation_Response") @@
    ("Complete T1 Negotiation" :> "Complete_T1_Negotiation")

\* The 15 others, each bound to the subroutine of the same figure and role.
EvidentBindings ==
    ("Initiate Classes of Procedures Negotiation" :> "Initiate_COP_Negotiation") @@
    ("Initiate Optional Functions Negotiation" :> "Initiate_OF_Negotiation") @@
    ("Initiate N1 Negotiation" :> "Initiate_N1_Notification") @@
    ("Initiate Window Negotiation" :> "Initiate_Window_Notification") @@
    ("Initiate Retry Negotiation" :> "Initiate_Retry_Notification") @@
    ("Classes of Procedures Negotiation Response" :> "COP_Negotiation_Response") @@
    ("Optional Functions Negotiation Response" :> "OF_Negotiation_Response") @@
    ("N1 Negotiation Response" :> "N1_Notification_Response") @@
    ("Window Negotiation Response" :> "Window_Notification_Response") @@
    ("Retry Negotiation Response" :> "Retry_Notification_Response") @@
    ("Complete Classes of Procedures Negotiation" :> "Complete_COP_Negotiation") @@
    ("Complete Optional Functions Negotiation" :> "Complete_OF_Negotiation") @@
    ("Complete N1 Negotiation" :> "Complete_N1_Notification") @@
    ("Complete Window Negotiation" :> "Complete_Window_Notification") @@
    ("Complete Retry Negotiation" :> "Complete_Retry_Notification")

SubroutineFor(label) ==
    IF BindEvident /\ label \in DOMAIN EvidentBindings THEN EvidentBindings[label]
    ELSE IF label \in DOMAIN AsDrawnBindings THEN AsDrawnBindings[label]
    ELSE label

(***************************************************************************)
(* Running the tables                                                      *)
(***************************************************************************)

MdlStates == DOMAIN MT!Pages

Handles(st, ev) == st \in DOMAIN MT!Pages /\ ev \in DOMAIN MT!Pages[st]

RECURSIVE Act(_, _, _), RunRange(_, _, _, _, _), RunLoop(_, _, _, _, _), RunActions(_, _, _, _, _), CallSubroutine(_, _, _)

Act(c, e, box) ==
    IF c.err # "" THEN c
    ELSE CASE box.kind = "signal_upper" -> SignalUpper(c, e, box.verb)
           [] box.kind = "signal_lower" -> SignalLower(c, e, box.verb)
           [] box.kind = "subroutine" -> CallSubroutine(c, e, SubroutineFor(box.verb))
           [] box.kind = "processing" -> Processing(c, e, box.verb)
           [] box.kind = "internal_out" -> Fail(c, "internal_out verb '" \o box.verb \o "' has no meaning in the MDL interpreter")
           [] OTHER -> Fail(c, "unknown action kind '" \o box.kind \o "' for verb '" \o box.verb \o "'")

RunRange(c, e, acts, from, to) ==
    IF from > to \/ c.err # "" THEN c ELSE RunRange(Act(c, e, acts[from]), e, acts, from + 1, to)

RunLoop(c, e, acts, lp, n) ==
    LET body(c1) == RunRange(c1, e, acts, lp.start, lp.start + lp.len - 1)
        cap == "loop exceeded the iteration cap: diverging predicate '" \o lp.pred[1] \o "'"
    IN  IF c.err # "" THEN c
        ELSE IF lp.atEnd THEN
            IF n >= MaxLoopIterations THEN Fail(c, cap)
            ELSE LET b == body(c)
                     g == EvalTerms(b, e, <<lp.pred>>, 1)
                 IN  IF b.err # "" THEN b
                     ELSE IF g.err # "" THEN Fail(b, g.err)
                     ELSE IF g.v THEN RunLoop(b, e, acts, lp, n + 1) ELSE b
        ELSE LET g == EvalTerms(c, e, <<lp.pred>>, 1)
             IN  IF g.err # "" THEN Fail(c, g.err)
                 ELSE IF ~g.v THEN c
                 ELSE IF n >= MaxLoopIterations THEN Fail(c, cap)
                 ELSE RunLoop(body(c), e, acts, lp, n + 1)

RunActions(c, e, acts, loops, i) ==
    IF i > Len(acts) \/ c.err # "" THEN c
    ELSE LET at == {j \in 1..Len(loops) : loops[j].start = i /\ loops[j].len > 0}
         IN  IF at = {} THEN RunActions(Act(c, e, acts[i]), e, acts, loops, i + 1)
             ELSE LET lp == loops[CHOOSE j \in at : \A j2 \in at : j <= j2]
                  IN  RunActions(RunLoop(c, e, acts, lp, 0), e, acts, loops, lp.start + lp.len)

\* The parameters a subroutine path refuses: those whose guard holds only
\* when transmit_p_acceptable is false. The harness's Agreement check reads
\* them (the dispatch context's refused field).
Refusals(path) == {p \in {"N1", "k", "N2", "T1"} : \E i \in 1..Len(path.guard) : path.guard[i] = <<"transmit_" \o p \o "_acceptable", TRUE>>}

\* A subroutine: its path guards are evaluated live and exactly one must
\* hold; after the path, the refusals are recorded, then the meaning's
\* AfterPath.
CallSubroutine(c, e, name) ==
    IF name \notin DOMAIN MT!Subroutines
    THEN Fail(c, "subroutine call '" \o name \o "' does not bind to any subroutine table")
    ELSE LET paths == MT!Subroutines[name]
             sel == SelectGuard(c, e, [j \in 1..Len(paths) |-> paths[j].guard])
         IN  IF sel.err # "" THEN Fail(c, "subroutine " \o name \o ": " \o sel.err)
             ELSE LET r == RunActions([c EXCEPT !.arms = @ \cup {name \o ":" \o paths[sel.i].id}], e, paths[sel.i].actions, paths[sel.i].loops, 1)
                  IN  IF r.err # "" THEN r ELSE AfterPath([r EXCEPT !.refused = @ \cup Refusals(paths[sel.i])], e, paths[sel.i])

\* With RetransmitStays, an arm that retransmits the XID command goes to Negotiating.
NextOf(t) ==
    IF RetransmitStays /\ \E i \in 1..Len(t.actions) : t.actions[i].verb = "Retransmit XID Command"
    THEN "Negotiating" ELSE t.next

Goto(c, next, tid) ==
    IF c.err # "" THEN c
    ELSE IF next \notin MdlStates THEN Fail(c, "transition " \o tid \o " targets unknown state '" \o next \o "'")
    ELSE [c EXCEPT !.st = next, !.tid = tid, !.arms = @ \cup {c.st \o "/" \o tid}]

DispatchState(c, e) ==
    IF c.st \notin MdlStates THEN Fail(c, "unknown state '" \o c.st \o "'")
    ELSE IF ~Handles(c.st, e.ev) THEN Fail(c, "state " \o c.st \o " has no transition for event '" \o e.ev \o "'")
    ELSE LET ts == MT!Pages[c.st][e.ev]
             sel == SelectGuard(c, e, [j \in 1..Len(ts) |-> ts[j].guard])
         IN  IF sel.err # "" THEN Fail(c, "state " \o c.st \o ", event '" \o e.ev \o "': " \o sel.err)
             ELSE Goto(RunActions(c, e, ts[sel.i].actions, ts[sel.i].loops, 1), NextOf(ts[sel.i]), ts[sel.i].id)

(***************************************************************************)
(* Saves                                                                   *)
(***************************************************************************)

SavedIn(st, ev) == st \in DOMAIN MT!Saves /\ \E i \in 1..Len(MT!Saves[st]) : MT!Saves[st][i] = ev

ReleaseIndex(st, held) ==
    LET free == {i \in 1..Len(held) : ~SavedIn(st, held[i].ev)}
    IN  IF free = {} THEN 0 ELSE CHOOSE i \in free : \A j \in free : i <= j

Unheld(held, i) == SubSeq(held, 1, i - 1) \o SubSeq(held, i + 1, Len(held))

(***************************************************************************)
(* One dispatch                                                            *)
(***************************************************************************)

\* The context after dispatching input e (neither saved nor undrawn here)
\* on station record m: fx its effects, tid the transition, arms the rows
\* run, err non-empty when the interpreter would have thrown.
Dispatch(m, e) ==
    LET c0 == Arrive(Begin(m, e), e)
    IN  IF c0.err # "" THEN c0 ELSE DispatchState(c0, e)

\* An input the current state has no arm for, under the harness's option to
\* ignore such inputs: Begin and Arrive only, no table row.
Ignore(m, e) == Arrive(Begin(m, e), e)

=============================================================================
