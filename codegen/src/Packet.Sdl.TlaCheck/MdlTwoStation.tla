--------------------------- MODULE MdlTwoStation ---------------------------
(***************************************************************************)
(* Hand-written harness. Two Management Data Link machines running the     *)
(* generated tables (Ax25MdlTables.tla, through Ax25MdlSemantics.tla) over *)
(* an XID channel, with the checks of the explorer's MDL pair stated in    *)
(* TLA+. It reproduces the explorer (codegen/src/Packet.Sdl.Explorer/      *)
(* MdlExplorer.cs, docs/explorer.md) move for move: the same initial       *)
(* states, the same moves in the same order, the same checks in the same   *)
(* order, so that TLC and the explorer explore the same state graph and a  *)
(* disagreement is a bug in one of them.                                   *)
(***************************************************************************)
EXTENDS Ax25MdlValues

CONSTANTS
    RequestsA,        \* MDL-NEGOTIATE Requests A's layer 3 issues, at any time
    RequestsB,        \* the same for B
    Budget,           \* channel faults allowed along any one path
    Faults,           \* subset of {"drop", "dup"}
    NM201,            \* the retry limit
    OneCounter,       \* ax25spec#126 pinned: AV, RC and AC are one counter
    RetransmitStays,  \* ax25spec#127 pinned: the retransmitting TM201 arm stays in Negotiating
    ResponseEchoesP,  \* ax25spec#129 pinned: the XID response carries F = the command's P
    BindEvident,      \* ax25spec#131 pinned: the 15 unbound call names bind to the evident subroutine
    AbsentDefaults,   \* ax25spec#158, 6.3.2: an absent COP or OF field selects the default
    ReceiveDefaultIsTransmit, \* ax25spec#130 pinned: "Set Receive p to Default" sets the transmit value
    RejectOrdered,    \* ax25spec#157 pinned (1998 ordering): an offer of selective reject-reject admits selective reject
    LowLimitAt,       \* stations that state N1, k, N2 and T1 limits below the default
    UndrawnIgnore,    \* ax25spec#133: an undrawn input is ignored instead of reported
    OctetSwap,        \* ax25spec#213: the two ends use different octet orders for the bit-field parameters
    AllowUnordered,   \* ax25spec#157: seed a station that can do selective reject-reject but not selective reject anyway
    Current,          \* the values before any exchange: "v22" or "v20"
    InjectAt,         \* the station the harness hands one frame to, or ""
    InjectForm,       \* "frmr-xid", "frmr-other", "xid-p0", "xid-response" or "none"
    CapTrueA,         \* capability atoms station A may start with TRUE
    CapFalseA,        \* capability atoms station A may start with FALSE
    CapTrueB,         \* the same for station B
    CapFalseB,
    Checks            \* the checks switched on (MdlChecks names)

VARIABLES
    sys,   \* the composed system state (the explorer's MdlState)
    viol,  \* the check that fired on the step into this state
    last   \* the move into this state, for reading counterexamples and for coverage; outside VIEW
vars == <<sys, viol, last>>
View == <<sys, viol>>

MDL == INSTANCE Ax25MdlSemantics

\* The meaning's station record and dispatch context must have every fixed
\* field (Ax25MdlValues MdlFixedFields, MdlContextFields), with the views
\* field shaped as V22: the harness seeds and writes some with EXCEPT, which
\* TLC would otherwise accept on a missing field and run on silently.
ASSUME
    LET m == MDL!NewStation(MDL!CurrentValue, [a \in MDL!CapAtoms |-> TRUE], MDL!V22)
        c == MDL!Ignore(m, MDL!Ev("MDL_NEGOTIATE_request"))
        kept == DOMAIN MDL!Persist(c)
    IN  /\ Assert(MDL!MdlFixedFields \subseteq DOMAIN m,
                  "meaning interface: NewStation lacks the fixed station field(s) " \o ToString(MDL!MdlFixedFields \ DOMAIN m))
        /\ Assert(MDL!MdlFixedFields \subseteq kept,
                  "meaning interface: Persist(Ignore(...)) lacks the fixed station field(s) " \o ToString(MDL!MdlFixedFields \ kept))
        /\ Assert(MDL!MdlContextFields \subseteq DOMAIN c,
                  "meaning interface: Begin lacks the context field(s) " \o ToString(MDL!MdlContextFields \ DOMAIN c))
        /\ Assert(DOMAIN m.v = DOMAIN MDL!V22,
                  "meaning interface: the views field v must have exactly the fields of V22")
        /\ Assert(m.st = "Ready" /\ m.tm = "stopped" /\ m.v = MDL!V22,
                  "meaning interface: NewStation must start in Ready with TM201 stopped and v = cur")

Stations == {"A", "B"}
Other(s) == IF s = "A" THEN "B" ELSE "A"

NoViol == [kind |-> "none", at |-> "", msg |-> ""]
Viol(kind, s, msg) == [kind |-> kind, at |-> s, msg |-> msg]

ErrorPrims == {"MDL_ERROR_indicate_A", "MDL_ERROR_indicate_B", "MDL_ERROR_indicate_C", "MDL_ERROR_indicate_D", "MDL_ERROR_indicate_E"}

(***************************************************************************)
(* Initial states (MdlExplorer.Seeds)                                      *)
(***************************************************************************)

Dom(trues, falses, a) == (IF a \in trues THEN {TRUE} ELSE {}) \cup (IF a \in falses THEN {FALSE} ELSE {})
\* Under ax25spec#157's ordering a station that can do selective
\* reject-reject can do selective reject; other capabilities are not seeded.
CapSet(trues, falses) == {f \in [CapAtoms -> BOOLEAN] : (\A a \in CapAtoms : f[a] \in Dom(trues, falses, a))
                                                       /\ (RejectOrdered /\ ~AllowUnordered /\ f["SREJ_or_REJ_acceptable"] => f["SREJ_acceptable"])}

\* A row with no initial state checks nothing (MdlExplorer.Run refuses it too).
ASSUME Assert(CapSet(CapTrueA, CapFalseA) # {} /\ CapSet(CapTrueB, CapFalseB) # {},
              "no initial state: under ax25spec#157's ordering a station that can do selective reject-reject must be able to do selective reject (AllowUnordered)")

CurrentViews == IF Current = "v20" THEN V20 ELSE V22

Seed(capsA, capsB) ==
    [m |-> [s \in Stations |-> MDL!NewStation(OwnValue(s, s \in LowLimitAt), IF s = "A" THEN capsA ELSE capsB, CurrentViews)],
     held |-> [s \in Stations |-> <<>>],
     ch |-> [s \in Stations |-> <<>>],
     budget |-> Budget,
     req |-> [s \in Stations |-> IF s = "A" THEN RequestsA ELSE RequestsB],
     inj |-> [s \in Stations |-> FALSE],
     tries |-> [s \in Stations |-> 0],
     exp |-> [s \in Stations |-> 0],
     pend |-> [s \in Stations |-> FALSE],
     \* The harness's copy of the capabilities (a meaning keeps its own as it likes).
     caps |-> [s \in Stations |-> IF s = "A" THEN capsA ELSE capsB]]

(***************************************************************************)
(* Inputs                                                                  *)
(***************************************************************************)

\* The input a delivered frame raises; with OctetSwap the bit fields are
\* swapped: half and full duplex, modulo 8 and 128 (MdlExplorer.FrameInput).
FrameIn(f) ==
    LET e == FrameEv(f)
    IN  IF ~OctetSwap \/ ~e.hasf THEN e
        ELSE LET cop == CASE e.f.cop = "full" -> "half" [] e.f.cop = "half" -> "full" [] OTHER -> ""
                 of == IF e.f.of.p THEN [e.f.of EXCEPT !.m = ~@] ELSE e.f.of
             IN  [e EXCEPT !.f.cop = cop, !.f.of = of]

InjEv ==
    CASE InjectForm = "frmr-xid" -> [ev |-> "FRMR_response_received", pf |-> 0, hasf |-> TRUE, f |-> NoFields, rej |-> 1]
      [] InjectForm = "frmr-other" -> [ev |-> "FRMR_response_received", pf |-> 0, hasf |-> TRUE, f |-> NoFields, rej |-> 0]
      [] InjectForm = "xid-p0" -> [ev |-> "XID_command_received", pf |-> 0, hasf |-> TRUE, f |-> NoFields, rej |-> -1]
      [] OTHER -> [ev |-> "XID_response_received", pf |-> 1, hasf |-> TRUE, f |-> NoFields, rej |-> -1]

(***************************************************************************)
(* One input at a station (MdlExplorer.Process) and the releases after it  *)
(***************************************************************************)

RECURSIVE FramesOf(_), Retx(_), FirstError(_)
FramesOf(fx) == IF fx = <<>> THEN <<>> ELSE (IF Head(fx).kind = "frame" THEN <<Head(fx).frame>> ELSE <<>>) \o FramesOf(Tail(fx))
Retx(fx) == IF fx = <<>> THEN 0 ELSE (IF Head(fx).kind = "frame" /\ Head(fx).re THEN 1 ELSE 0) + Retx(Tail(fx))
FirstError(fx) == IF fx = <<>> THEN "" ELSE IF Head(fx).kind = "up" /\ Head(fx).prim \in ErrorPrims THEN Head(fx).prim ELSE FirstError(Tail(fx))
Confirms(fx) == \E i \in 1..Len(fx) : fx[i].kind = "up" /\ fx[i].prim = "MDL_NEGOTIATE_confirm"
Answers(fx) == \E i \in 1..Len(fx) : fx[i].kind = "up" /\ fx[i].prim \in ErrorPrims \cup {"MDL_NEGOTIATE_confirm"}
Params == {"N1", "k", "N2", "T1"}
Tx(v, p) == CASE p = "N1" -> v.txn1 [] p = "k" -> v.txk [] p = "N2" -> v.txn2 [] OTHER -> v.txt1
Rx(v, p) == CASE p = "N1" -> v.rxn1 [] p = "k" -> v.rxk [] p = "N2" -> v.rxn2 [] OTHER -> v.rxt1

\* Where two views fail to agree (MdlExplorer.Disagreement); "" when they
\* agree: duplex, modulus and reject mode equal, and each end's N1, k, N2 and
\* T1 within the limit the other end stated.
Disagreement(x, y) ==
    CASE x.dup # y.dup -> "duplex differs"
      [] x.mod # y.mod -> "modulus differs"
      [] x.rej # y.rej -> "reject mode differs"
      [] \E p \in Params : Tx(x, p) > Rx(y, p) \/ Tx(y, p) > Rx(x, p) -> "a parameter exceeds the limit the other end stated"
      [] OTHER -> ""

\* A value the received fields f carry no field for that changed from b to a (MdlExplorer.Unasked).
Unasked(f, b, a) ==
    CASE f.cop = "" /\ a.dup # b.dup -> "duplex"
      [] ~f.of.p /\ (a.mod # b.mod \/ a.rej # b.rej) -> "modulus or reject mode"
      [] f.n1 = 0 /\ (a.txn1 # b.txn1 \/ a.rxn1 # b.rxn1) -> "N1"
      [] f.k = 0 /\ (a.txk # b.txk \/ a.rxk # b.rxk) -> "k"
      [] f.n2 = 0 /\ (a.txn2 # b.txn2 \/ a.rxn2 # b.rxn2) -> "N2"
      [] f.t1 = 0 /\ (a.txt1 # b.txt1 \/ a.rxt1 # b.rxt1) -> "T1"
      [] OTHER -> ""

\* 6.3.2's "lesser of" at the initiator's Confirm (MdlExplorer.NotLesser): each
\* field the initiator (caps a) asked about settled on the best both stations
\* can do; "" when it did.
NotLesser(a, b, v) ==
    LET both(x) == a[x] /\ b[x]
        best == IF both("SREJ_or_REJ_acceptable") THEN "srej/rej" ELSE IF both("SREJ_acceptable") THEN "srej" ELSE "implicit"
    IN  CASE a["COP_negotiation_requested"] /\ v.dup # (IF both("full_duplex_acceptable") THEN "full" ELSE "half") -> "the duplex is not the lesser of the two stations' capabilities"
          [] a["OF_negotiation_requested"] /\ v.mod # (IF both("modulo_128_acceptable") THEN 128 ELSE 8) -> "the modulus is not the lesser of the two stations' capabilities"
          [] a["OF_negotiation_requested"] /\ v.rej # best -> "the reject mode is not the best both stations can do"
          [] OTHER -> ""

R(S, v, tid, arms, moved) == [sys |-> S, viol |-> v, tid |-> tid, arms |-> arms, moved |-> moved]

\* One transition's checks, in order; the first that fires is the step's violation.
Check(S, s, e, before, fx, tries, exp, refused) ==
    LET m == S.m[s]
        err == FirstError(fx)
        dis == Disagreement(m.v, S.m[Other(s)].v)
        un == IF e.hasf /\ e.ev \in {"XID_command_received", "XID_response_received"} THEN Unasked(e.f, before, m.v) ELSE ""
    IN  CASE "NoMdlError" \in Checks /\ err # "" -> Viol("NoMdlError", s, err \o " on " \o e.ev)
          [] "Termination" \in Checks /\ tries > NM201 -> Viol("Termination", s, ToString(tries) \o " retransmissions in one Negotiating episode")
          [] "Termination" \in Checks /\ exp > NM201 + 1 -> Viol("Termination", s, ToString(exp) \o " TM201 expiries in one Negotiating episode")
          [] "Agreement" \in Checks /\ \E p \in refused : Tx(m.v, p) # DefaultValue -> Viol("Agreement", s, "a refused parameter is not at its default")
          [] "Agreement" \in Checks /\ Confirms(fx) /\ dis # "" -> Viol("Agreement", s, "MDL-NEGOTIATE Confirm, but " \o dis)
          [] "LesserOf" \in Checks /\ Confirms(fx) /\ NotLesser(S.caps[s], S.caps[Other(s)], m.v) # "" -> Viol("LesserOf", s, "MDL-NEGOTIATE Confirm, but " \o NotLesser(S.caps[s], S.caps[Other(s)], m.v))
          [] "KeepUnasked" \in Checks /\ un # "" -> Viol("KeepUnasked", s, un \o " changed on " \o e.ev)
          [] "ThirdRejectMode" \in Checks /\ m.v.rej = "srej/rej" /\ before.rej # "srej/rej" -> Viol("ThirdRejectMode", s, "selective reject-reject selected")
          [] OTHER -> NoViol

Process(S, s, e) ==
    LET m == S.m[s]
    IN  IF MDL!SavedIn(m.st, e.ev) THEN R([S EXCEPT !.held[s] = Append(@, e)], NoViol, "save", {}, FALSE)
        ELSE IF ~MDL!Handles(m.st, e.ev) THEN
            IF ~UndrawnIgnore THEN R(S, Viol("UndrawnInput", s, "undrawn input: " \o m.st \o " has no arm for " \o e.ev), "undrawn", {}, FALSE)
            ELSE LET ig == MDL!Ignore(m, e)
                 IN  IF ig.err # "" THEN R(S, Viol("MachineError", s, ig.err), "undrawn-ignored", {}, FALSE)
                     ELSE R([S EXCEPT !.m[s] = MDL!Persist(ig)],
                            IF "XidLost" \in Checks /\ e.ev \in {"XID_command_received", "XID_response_received"}
                            THEN Viol("XidLost", s, "XID frame lost: " \o m.st \o " has no arm for " \o e.ev) ELSE NoViol,
                            "undrawn-ignored", {}, FALSE)
        ELSE LET c == MDL!Dispatch(m, e)
             IN  IF c.err # "" THEN R(S, Viol("MachineError", s, c.err), "", {}, FALSE)
                 ELSE LET opens == e.ev = "MDL_NEGOTIATE_request"
                          tries == (IF opens THEN 0 ELSE S.tries[s]) + Retx(c.fx)
                          exp == (IF opens THEN 0 ELSE S.exp[s]) + (IF e.ev = "TM201_expiry" THEN 1 ELSE 0)
                          pend == opens \/ (~Answers(c.fx) /\ S.pend[s])
                          S1 == [S EXCEPT !.m[s] = MDL!Persist(c), !.ch[Other(s)] = @ \o FramesOf(c.fx),
                                          !.tries[s] = tries, !.exp[s] = exp, !.pend[s] = pend]
                      IN  R(S1, Check(S1, s, e, m.v, c.fx, tries, exp, c.refused), c.tid, c.arms, TRUE)

\* After a transition, each held input the new state does not save is
\* consumed next, as a fresh one, until the state saves every one still held.
RECURSIVE Release(_, _, _)
Release(r, s, n) ==
    LET i == MDL!ReleaseIndex(r.sys.m[s].st, r.sys.held[s])
    IN  IF n = 0 \/ i = 0 \/ r.viol # NoViol THEN r
        ELSE LET p == Process([r.sys EXCEPT !.held[s] = MDL!Unheld(@, i)], s, r.sys.held[s][i])
             IN  Release(R(p.sys, p.viol, r.tid, r.arms \cup p.arms, TRUE), s, n - 1)

StepAt(S, s, e) ==
    LET r0 == Process(S, s, e)
    IN  IF r0.viol # NoViol \/ ~r0.moved THEN r0 ELSE Release(r0, s, Len(r0.sys.held[s]) + 1)

(***************************************************************************)
(* Moves (MdlExplorer.EnabledMoves / Apply)                                *)
(***************************************************************************)

Take(r, move, s) ==
    /\ sys' = r.sys
    /\ viol' = r.viol
    /\ last' = [move |-> move, at |-> s, tid |-> r.tid, arms |-> r.arms, lossy |-> ""]

Deliver(s) ==
    /\ viol = NoViol /\ sys.ch[s] # <<>>
    /\ Take(StepAt([sys EXCEPT !.ch[s] = Tail(@)], s, FrameIn(Head(sys.ch[s]))), "deliver", s)

Drop(s) ==
    /\ viol = NoViol /\ sys.ch[s] # <<>> /\ sys.budget > 0 /\ "drop" \in Faults
    /\ sys' = [sys EXCEPT !.ch[s] = Tail(@), !.budget = @ - 1]
    /\ viol' = NoViol
    /\ last' = [move |-> "drop", at |-> s, tid |-> "", arms |-> {}, lossy |-> ""]

Dup(s) ==
    /\ viol = NoViol /\ sys.ch[s] # <<>> /\ sys.budget > 0 /\ "dup" \in Faults
    /\ Take(StepAt([sys EXCEPT !.budget = @ - 1], s, FrameIn(Head(sys.ch[s]))), "duplicate", s)

Request(s) ==
    /\ viol = NoViol /\ sys.req[s] > 0
    /\ Take(StepAt([sys EXCEPT !.req[s] = @ - 1], s, Ev("MDL_NEGOTIATE_request")), "request", s)

\* An FRMR that rejects an XID answers an XID command, so it reaches only a
\* station that is negotiating.
Inject(s) ==
    /\ viol = NoViol /\ InjectForm # "none" /\ InjectAt = s /\ ~sys.inj[s]
    /\ (InjectForm = "frmr-xid" => sys.m[s].st = "Negotiating")
    /\ Take(StepAt([sys EXCEPT !.inj[s] = TRUE], s, InjEv), "inject", s)

\* The quiescent-timeout rule: a timer expires only once nothing is in flight.
Tm201(s) ==
    /\ viol = NoViol /\ sys.ch["A"] = <<>> /\ sys.ch["B"] = <<>> /\ sys.m[s].tm = "running"
    /\ Take(StepAt(sys, s, Ev("TM201_expiry")), "TM201-expiry", s)

\* Both Ready, nothing in flight, nothing held, and every consumed request
\* answered by a Confirm or an MDL-ERROR.
AtRest ==
    /\ sys.m["A"].st = "Ready" /\ sys.m["B"].st = "Ready"
    /\ sys.ch["A"] = <<>> /\ sys.ch["B"] = <<>>
    /\ sys.held["A"] = <<>> /\ sys.held["B"] = <<>>
    /\ ~sys.pend["A"] /\ ~sys.pend["B"]

\* A state at rest stutters, so TLC's deadlock check reports exactly the
\* explorer's deadlocks: terminal states that are not at rest.
Rest == viol = NoViol /\ AtRest /\ UNCHANGED vars

(***************************************************************************)
(* The specification                                                       *)
(***************************************************************************)

Init ==
    /\ \E ca \in CapSet(CapTrueA, CapFalseA), cb \in CapSet(CapTrueB, CapFalseB) : sys = Seed(ca, cb)
    /\ viol = NoViol
    /\ last = [move |-> "", at |-> "", tid |-> "", arms |-> {}, lossy |-> ""]

Next ==
    \/ Deliver("A") \/ Drop("A") \/ Dup("A") \/ Request("A") \/ Inject("A")
    \/ Deliver("B") \/ Drop("B") \/ Dup("B") \/ Request("B") \/ Inject("B")
    \/ Tm201("A") \/ Tm201("B")
    \/ Rest

Spec == Init /\ [][Next]_vars

\* Every per-step check, and MachineError and UndrawnInput, which are always on.
NoStepViolation == viol = NoViol

=============================================================================
