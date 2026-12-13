----------------------- MODULE MdlLockstepSemantics -----------------------
(***************************************************************************)
(* Hand-written. Two Management Data Link meanings side by side (TlaCheck  *)
(* --lockstep --mdl-meaning M, docs/tla.md "Lockstep for the Management    *)
(* Data Link"). TlaCheck writes this module into the model directory as    *)
(* Ax25MdlSemantics.tla, with the MB line naming the second meaning and    *)
(* the MdlLockstepKnown line the differences to look past, so both MDL     *)
(* harnesses (MdlTwoStation.tla, and TwoStation.tla for the coupled rows)  *)
(* instantiate it unchanged.                                               *)
(*                                                                         *)
(* The MDL runner is instanced twice: RA with the default meaning (MA),    *)
(* which drives the system, and RB with the other (MB), which shadows it.  *)
(* The station record is MA's with one extra field, lsB, holding MB's      *)
(* record without the fixed fields (MdlFixedFields: st, tm, v). Every      *)
(* dispatch runs through both; MB's record is rebuilt with the fixed       *)
(* fields taken from MA's, which carries over what the harness wrote       *)
(* itself (the seed, and in a coupled row the modulus and reject mode it   *)
(* copies from the Data Link before each dispatch). After it, an           *)
(* observable projection of the two results is compared:                   *)
(*   - the error flag (did the dispatch fail), and if neither failed       *)
(*   - the effects fx (frames with every field, the retransmission mark,   *)
(*     signals to layer 3), in order;                                      *)
(*   - the fixed fields: the next state st, the timer tm, and each field   *)
(*     of the views v;                                                     *)
(*   - the refusals the runner recorded (refused).                         *)
(* Not compared: tid, arms, and fields private to a meaning. An input the  *)
(* harness ignores (an undrawn input under its ignore option) is compared  *)
(* the same way.                                                           *)
(*                                                                         *)
(* A difference fails the dispatch with an error that starts               *)
(* "lockstep{SIG}: ", SIG naming the station's state, the input and the    *)
(* components that differ; the harness reports it as a MachineError and    *)
(* the lockstep root (MdlLockstep.tla, MdlCoupledLockstep.tla) stops TLC   *)
(* on it. A SIG in MdlLockstepKnown is not an error: the dispatch goes on  *)
(* with MA's result (MB's fixed fields are MA's again on the next one).    *)
(***************************************************************************)
EXTENDS Ax25MdlValues

\* The reference meaning's options and the runner's, set by the harness.
CONSTANTS OneCounter, ResponseEchoesP, AbsentDefaults, ReceiveDefaultIsTransmit, RejectOrdered, NM201, BindEvident, RetransmitStays

MdlLockstepKnown == {}

MA == INSTANCE Ax25MdlMeaning
MB == INSTANCE Ax25MdlMeaning

RA == INSTANCE Ax25MdlRunner WITH
    Begin <- MA!Begin, Arrive <- MA!Arrive, AtomError <- MA!AtomError, AtomValue <- MA!AtomValue,
    Processing <- MA!Processing, SignalUpper <- MA!SignalUpper, SignalLower <- MA!SignalLower,
    AfterPath <- MA!AfterPath
RB == INSTANCE Ax25MdlRunner WITH
    Begin <- MB!Begin, Arrive <- MB!Arrive, AtomError <- MB!AtomError, AtomValue <- MB!AtomValue,
    Processing <- MB!Processing, SignalUpper <- MB!SignalUpper, SignalLower <- MB!SignalLower,
    AfterPath <- MB!AfterPath

\* The table and save policy is the runner's, the same in both instances.
Handles(st, ev) == RA!Handles(st, ev)
SavedIn(st, ev) == RA!SavedIn(st, ev)
ReleaseIndex(st, held) == RA!ReleaseIndex(st, held)
Unheld(held, i) == RA!Unheld(held, i)

\* The views compared one by one, in a fixed order for the report.
LsViews == <<"dup", "mod", "rej", "txn1", "rxn1", "txk", "rxk", "txn2", "rxn2", "txt1", "rxt1">>
ASSUME {LsViews[i] : i \in 1..Len(LsViews)} = DOMAIN V22

\* A record without the field lsB, and without the fixed fields.
LsMine(m) == [f \in DOMAIN m \ {"lsB"} |-> m[f]]
LsStrip(r) == [f \in DOMAIN r \ MdlFixedFields |-> r[f]]
\* MB's record: lsB with the fixed fields taken from m.
LsB(m) == [f \in DOMAIN m.lsB \cup MdlFixedFields |-> IF f \in MdlFixedFields THEN m[f] ELSE m.lsB[f]]

NewStation(own, caps, cur) == MA!NewStation(own, caps, cur) @@ [lsB |-> LsStrip(MB!NewStation(own, caps, cur))]

\* The station record of a context the dispatches below return.
Persist(c) == MA!Persist(LsMine(c)) @@ [lsB |-> LsStrip(MB!Persist(c.lsB))]

RECURSIVE LsJoin(_, _)
LsJoin(s, sep) == IF s = <<>> THEN "" ELSE IF Len(s) = 1 THEN Head(s) ELSE Head(s) \o sep \o LsJoin(Tail(s), sep)

LsFields(f) ==
    LsJoin(SelectSeq(<<IF f.cop # "" THEN "cop=" \o f.cop ELSE "",
                       IF f.of.p THEN "of=" \o ToString(f.of) ELSE "",
                       IF f.n1 # 0 THEN "n1=" \o ToString(f.n1) ELSE "",
                       IF f.k # 0 THEN "k=" \o ToString(f.k) ELSE "",
                       IF f.n2 # 0 THEN "n2=" \o ToString(f.n2) ELSE "",
                       IF f.t1 # 0 THEN "t1=" \o ToString(f.t1) ELSE "">>, LAMBDA x : x # ""), " ")

LsEvent(e) ==
    e.ev \o (IF e.pf # -1 THEN " pf=" \o ToString(e.pf) ELSE "") \o (IF e.rej # -1 THEN " rej=" \o ToString(e.rej) ELSE "")
    \o (IF e.hasf THEN " fields{" \o LsFields(e.f) \o "}" ELSE "")

\* The transition a dispatch took, for the report.
LsTook(c) == IF c.err # "" THEN "(failed)" ELSE IF c.tid = "" THEN "(none)" ELSE c.tid

\* Compare the two results of one input e on record m (how: "" for a
\* dispatch, " (ignored)" for an ignored input); ca and cb the two contexts.
LsCompare(m, e, ca, cb, how) ==
    LET ea == ca.err # ""
        eb == cb.err # ""
        pa == MA!Persist(ca)
        pb == MB!Persist(cb)
        views == SelectSeq(LsViews, LAMBDA f : pa.v[f] # pb.v[f])
        comps == IF ea # eb THEN <<"error">>
                 ELSE IF ea THEN <<>>
                 ELSE (IF ca.fx # cb.fx THEN <<"fx">> ELSE <<>>)
                      \o (IF pa.st # pb.st THEN <<"st">> ELSE <<>>)
                      \o (IF pa.tm # pb.tm THEN <<"tm">> ELSE <<>>)
                      \o [i \in 1..Len(views) |-> "v." \o views[i]]
                      \o (IF ca.refused # cb.refused THEN <<"refused">> ELSE <<>>)
        sig == m.st \o " / " \o e.ev \o how \o " / " \o LsJoin(comps, ", ")
        show(name, a, b) == name \o ": A " \o ToString(a) \o ", B " \o ToString(b)
        detail ==
            IF ea # eb THEN "error: A " \o (IF ea THEN ca.err ELSE "none") \o "; B " \o (IF eb THEN cb.err ELSE "none")
            ELSE LsJoin((IF ca.fx # cb.fx THEN <<show("fx", ca.fx, cb.fx)>> ELSE <<>>)
                        \o (IF pa.st # pb.st THEN <<show("st", pa.st, pb.st)>> ELSE <<>>)
                        \o (IF pa.tm # pb.tm THEN <<show("tm", pa.tm, pb.tm)>> ELSE <<>>)
                        \o [i \in 1..Len(views) |-> show("v." \o views[i], pa.v[views[i]], pb.v[views[i]])]
                        \o (IF ca.refused # cb.refused THEN <<show("refused", ca.refused, cb.refused)>> ELSE <<>>),
                        "; ")
        both == ca @@ [lsB |-> cb]
    IN  IF comps = <<>> \/ sig \in MdlLockstepKnown THEN both
        ELSE [both EXCEPT !.err = "lockstep{" \o sig \o "}: in " \o m.st \o " on " \o LsEvent(e) \o how
                                  \o " (A took " \o LsTook(ca) \o ", B took " \o LsTook(cb) \o "): " \o detail]

Dispatch(m, e) == LsCompare(m, e, RA!Dispatch(LsMine(m), e), RB!Dispatch(LsB(m), e), "")

Ignore(m, e) == LsCompare(m, e, RA!Ignore(LsMine(m), e), RB!Ignore(LsB(m), e), " (ignored)")

\* A harness message that reports a lockstep difference (it may be wrapped,
\* as a coupled row's "MDL at station ..." is).
LsIsDiff(msg) ==
    \E i \in 1..(Len(msg) - 8) : SubSeq(msg, i, i + 8) = "lockstep{"

=============================================================================
