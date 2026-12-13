------------------------- MODULE LockstepSemantics -------------------------
(***************************************************************************)
(* Hand-written. Two meanings side by side (TlaCheck --lockstep,           *)
(* docs/tla.md "Lockstep"). TlaCheck writes this module into the model     *)
(* directory as Ax25Semantics.tla, with the MB line naming the second      *)
(* meaning, so the harness (TwoStation.tla) extends it unchanged.          *)
(*                                                                         *)
(* The runner is instanced twice: RA with the default meaning (MA), which  *)
(* drives the system, and RB with the other (MB), which shadows it. The    *)
(* station record is MA's with one extra field, lsB, holding MB's record   *)
(* without the fixed fields other than q (MB's queue and private fields).  *)
(* Every dispatch runs through both; MB's record is rebuilt with the fixed *)
(* fields taken from MA's. They are equal after every dispatch that agreed, *)
(* so this only carries over what the harness wrote itself (the seed, the  *)
(* local busy condition), and lsB never holds a stale copy of them (which  *)
(* would make the harness's whole-record comparisons see changes that are  *)
(* not there). After it, an observable projection of the two results is    *)
(* compared:                                                               *)
(*   - the error flag (did the dispatch fail), and if neither failed       *)
(*   - the effects fx (frames with all their fields, primitives to layer 3 *)
(*     with their labels, LM requests), in order;                          *)
(*   - every fixed field of MeaningInterface.md except q, the next state   *)
(*     included;                                                           *)
(*   - how the dispatch changed the length of q (its entries are each      *)
(*     meaning's own; a difference set aside can leave the lengths apart,  *)
(*     so the change is compared, not the length).                         *)
(*   - on I_frame_pops_off_queue, whether the pop is a move: the harness   *)
(*     takes a pop only when it fails, sends a frame or changes the record *)
(*     (PopChanges), and on the combined record that test is the union of *)
(*     both meanings' tests; comparing them reports any disagreement, so   *)
(*     the gate the search follows is MA's unless they differ.             *)
(* Not compared: tid, arms, and fields private to a meaning.               *)
(*                                                                         *)
(* A difference fails the dispatch with an error that starts               *)
(* "lockstep{SIG}: ", SIG naming the station's state, the event and the    *)
(* components that differ; the harness reports it as a MachineError and    *)
(* Lockstep.tla's invariant stops TLC on it. A SIG in LockstepKnown is not *)
(* an error: the dispatch goes on with MA's result, and MB's fixed fields  *)
(* (q aside) are reset to MA's, so the search can look past it. TlaCheck   *)
(* fills LockstepKnown only while it iterates one row; the committed       *)
(* default is empty.                                                       *)
(***************************************************************************)
EXTENDS Ax25Values

CONSTANT LockstepKnown

MA == INSTANCE Ax25Meaning
MB == INSTANCE Ax25MeaningIndependent

RA == INSTANCE Ax25Runner WITH
    Begin <- MA!Begin, Arrive <- MA!Arrive, AtomError <- MA!AtomError, AtomValue <- MA!AtomValue,
    Processing <- MA!Processing, SignalUpper <- MA!SignalUpper, SignalLower <- MA!SignalLower,
    InternalOut <- MA!InternalOut, Preempts <- MA!Preempts, Preempt <- MA!Preempt,
    AfterTransition <- MA!AfterTransition
RB == INSTANCE Ax25Runner WITH
    Begin <- MB!Begin, Arrive <- MB!Arrive, AtomError <- MB!AtomError, AtomValue <- MB!AtomValue,
    Processing <- MB!Processing, SignalUpper <- MB!SignalUpper, SignalLower <- MB!SignalLower,
    InternalOut <- MB!InternalOut, Preempts <- MB!Preempts, Preempt <- MB!Preempt,
    AfterTransition <- MB!AfterTransition

\* The table and save policy is the runner's, the same in both instances.
Handles(st, ev) == RA!Handles(st, ev)
SavedIn(st, ev) == RA!SavedIn(st, ev)
ReleaseIndex(st, held) == RA!ReleaseIndex(st, held)
Unheld(held, i) == RA!Unheld(held, i)
\* The tables, which the harness reads for the arms that issue MDL-NEGOTIATE
\* Request (TwoStation.tla's NegotiateArms, packet-net/ax25sdl#158 PR 3).
Pages == RA!Pages

\* The fixed fields compared one by one, in a fixed order for the report:
\* all of FixedFields but q.
LsFields == <<"st", "vs", "vr", "va", "rc", "mod", "k", "n2", "v22", "srej", "l3", "own", "ack", "srejx",
              "t1", "t3", "saved">>
ASSUME {LsFields[i] : i \in 1..Len(LsFields)} = FixedFields \ {"q"}
LsCopied == FixedFields \ {"q"}

\* MB's record (or context) r with the fixed fields other than q taken from a.
LsFrom(r, a) == [f \in DOMAIN r \cup LsCopied |-> IF f \in LsCopied THEN a[f] ELSE r[f]]
\* What lsB keeps of MB's record: everything but the fixed fields LsFrom fills in.
LsStrip(r) == [f \in DOMAIN r \ LsCopied |-> r[f]]

NewMachine(st) == MA!NewMachine(st) @@ [lsB |-> LsStrip(MB!NewMachine(st))]
Begin(m, e) == MA!Begin(m, e) @@ [lsB |-> MB!Begin(LsFrom(m.lsB, m), e)]
Persist(c) == MA!Persist(c) @@ [lsB |-> LsStrip(MB!Persist(c.lsB))]

\* A pop that is not a move (TwoStation.tla's PopChanges, for one meaning):
\* it did not fail, sent no frame and left the record as it was.
LsStill(c, p, before) == c.err = "" /\ (\A i \in 1..Len(c.fx) : c.fx[i].kind # "frame") /\ p = before

RECURSIVE LsJoin(_, _)
LsJoin(s, sep) == IF s = <<>> THEN "" ELSE IF Len(s) = 1 THEN Head(s) ELSE Head(s) \o sep \o LsJoin(Tail(s), sep)

LsEvent(e) ==
    e.ev \o (IF e.pf # None THEN " pf=" \o ToString(e.pf) ELSE "") \o (IF e.cmd # None THEN " cmd=" \o ToString(e.cmd) ELSE "")
    \o (IF e.nr # None THEN " nr=" \o ToString(e.nr) ELSE "") \o (IF e.ns # None THEN " ns=" \o ToString(e.ns) ELSE "")
    \o (IF e.data # "" THEN " data=" \o e.data ELSE "")

\* The transition a dispatch took, for the report.
LsTook(c) == IF c.err # "" THEN "(failed)" ELSE IF c.tid = "" THEN "(none)" ELSE c.tid

Dispatch(m, e) ==
    LET mb == LsFrom(m.lsB, m)
        ca == RA!Dispatch(m, e)
        cb == RB!Dispatch(mb, e)
        qa == Len(MA!Persist(ca).q) - Len(m.q)
        qb == Len(MB!Persist(cb).q) - Len(mb.q)
        ea == ca.err # ""
        eb == cb.err # ""
        pa == MA!Persist(ca)
        pb == MB!Persist(cb)
        fields == SelectSeq(LsFields, LAMBDA f : pa[f] # pb[f])
        pop == e.ev = "I_frame_pops_off_queue"
        stillA == LsStill(ca, pa, [f \in DOMAIN m \ {"lsB"} |-> m[f]])
        stillB == LsStill(cb, pb, mb)
        popMove == pop /\ stillA # stillB
        comps == IF ea # eb THEN <<"error">>
                 ELSE IF popMove THEN <<"pop move">>
                 ELSE IF ea THEN <<>>
                 ELSE (IF ca.fx # cb.fx THEN <<"fx">> ELSE <<>>) \o fields
                      \o (IF qa # qb THEN <<"q length">> ELSE <<>>)
        sig == m.st \o " / " \o e.ev \o " / " \o LsJoin(comps, ", ")
        show(f) == f \o ": A " \o ToString(pa[f]) \o ", B " \o ToString(pb[f])
        detail ==
            IF ea # eb THEN "error: A " \o (IF ea THEN ca.err ELSE "none") \o "; B " \o (IF eb THEN cb.err ELSE "none")
            ELSE IF popMove THEN "pop move: the pop changes nothing for " \o (IF stillA THEN "A" ELSE "B") \o " but is a move for "
                 \o (IF stillA THEN "B" ELSE "A") \o "; fx: A " \o ToString(ca.fx) \o ", B " \o ToString(cb.fx)
                 \o "; q length: A " \o ToString(Len(m.q)) \o " to " \o ToString(Len(pa.q)) \o ", B " \o ToString(Len(mb.q)) \o " to " \o ToString(Len(pb.q))
            ELSE LsJoin((IF ca.fx # cb.fx THEN <<"fx: A " \o ToString(ca.fx) \o ", B " \o ToString(cb.fx)>> ELSE <<>>)
                        \o [i \in 1..Len(fields) |-> show(fields[i])]
                        \o (IF qa # qb THEN <<"q length: A " \o ToString(Len(m.q)) \o " to " \o ToString(Len(pa.q))
                                               \o ", B " \o ToString(Len(mb.q)) \o " to " \o ToString(Len(pb.q))>> ELSE <<>>),
                        "; ")
        both == ca @@ [lsB |-> cb]
    IN  IF comps = <<>> THEN both
        ELSE IF sig \in LockstepKnown THEN ca @@ [lsB |-> LsFrom(cb, ca)]
        ELSE [both EXCEPT !.err = "lockstep{" \o sig \o "}: in " \o m.st \o " on " \o LsEvent(e)
                                  \o " (A took " \o LsTook(ca) \o ", B took " \o LsTook(cb) \o "): " \o detail]

\* A harness message that reports a lockstep difference (it may be wrapped,
\* as a replayed save's is).
LsIsDiff(msg) ==
    \E i \in 1..(Len(msg) - 8) : SubSeq(msg, i, i + 8) = "lockstep{"

=============================================================================
