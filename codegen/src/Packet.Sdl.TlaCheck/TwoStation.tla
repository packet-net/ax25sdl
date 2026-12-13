---------------------------- MODULE TwoStation ----------------------------
(***************************************************************************)
(* Hand-written harness. Two Data Link machines running the generated     *)
(* tables (Ax25DataLinkTables.tla, through Ax25Semantics.tla) over a       *)
(* modelled channel, with the invariants                                   *)
(* of the two-station explorer stated in TLA+. It reproduces the explorer  *)
(* (codegen/src/Packet.Sdl.Explorer, docs/explorer.md) move for move: the  *)
(* same seeds, the same enabled moves in the same order, the same pinned   *)
(* delegated semantics, so that TLC and the explorer explore the same      *)
(* state graph and a disagreement is a bug in one of them. docs/tla.md     *)
(* records the few places TLC needs a different formulation.               *)
(***************************************************************************)
EXTENDS Ax25Semantics

CONSTANTS
    FramesAB,          \* I frames A submits for B (labels a0, a1, ...), queued in the seed
    FramesBA,          \* I frames B submits for A (b0, b1, ...)
    K,                 \* window size, both stations
    Srej,              \* SREJ negotiated (and so version 2.2) on both stations
    N2,                \* retry limit
    Budget,            \* channel faults allowed along any one path
    Faults,            \* subset of {"drop", "dup", "reorder"}
    InteriorDropsOnly, \* a drop may only hit an I frame that is not the last its sender submitted
    Seed,              \* "connected", "disconnected" or "awaiting-v22"
    Mod128A,           \* disconnected seed: A starts at modulo 128, so it sends SABME
    Mod128B,           \* disconnected seed: B starts at modulo 128 (a SABM it accepts must bring it to 8)
    DataAfterConfirm,  \* disconnected seed: layer 3 submits its data only once its link is up
    PeerDeclinesSabme, \* table-driven B refuses SABME (able_to_establish false) but accepts SABM
    Peer,              \* what plays B: "tables", "v20-frmr" or "v20-dm"
    FlowAt,            \* stations whose layer 3 issues DL_FLOW_OFF / DL_FLOW_ON, subset of {"A", "B"}
    ReleaseAt,         \* stations whose layer 3 releases the link once everything is delivered, subset of {"A", "B"}
    ReleaseEarly,      \* the release may also come while the link is being set up (Awaiting*Connection)
    AbandonAt,         \* stations whose layer 3 may abandon its own connect while it is being set up, subset of {"A", "B"}
    ReconnectAt,       \* stations whose layer 3 issues DL_CONNECT_request once on a live or waiting link, subset of {"A", "B"}
    DataBeforeConfirm, \* with DataAfterConfirm: A's layer 3 submits from the seed on, not waiting for its confirm
    AcceptGiveUp,      \* the give-up rule: an honest N2 give-up that has settled is quiescent (see GiveUpSettled)
    BusyAt,            \* stations that enter a local busy condition once (own receiver busy, RNR), subset of {"A", "B"}
    LongBusy,          \* with BusyAt: the busy period may outlast the peer's retries (no T1 hold)
    T3Moves,           \* model T3 expiry (idle keepalive), the keepalive rest rule and the stricter give-up settle
    T3At,              \* with T3Moves: the stations whose T3 may expire, subset of {"A", "B"}
    DataAfterReconnect, \* with ReconnectAt, connected seed: a reconnecting layer 3 submits one more frame once its reconnect is answered and the link reported up
    UnitDataAt,        \* stations whose layer 3 sends one UI datagram, once, in any state, subset of {"A", "B"}
    UiForm,            \* the datagram's form: "plain", "poll" (P = 1), "response" or "long" (fails the N1 check)
    FrameErrors,       \* corrupted forms a frame may arrive in, subset of {"control", "info", "length", "n1", "iresp"}
    InjectAt,          \* stations that put one injected frame on the air, once, subset of {"A", "B"}
    InjectForm,        \* its form: "rej-poll", "srej-command", "srej-poll", "ua-f0", "frmr", "i-frame", "i-poll",
                       \* "i-poll-ahead", "i-poll-stale" (or "none")
    InjectThen,        \* a second injected frame the same station puts on the air after the first (or "none")
    FlowRounds,        \* FLOW_OFF-then-FLOW_ON rounds per flow-controlling station
    FlowOffAfter,      \* frames a station must have delivered before its FLOW_OFF
    StepChecks,        \* the per-step invariants switched on (see below)
    TimerRecoveryQuiescent, \* triage aid: count TimerRecovery as quiescent
    RejMayEqualVs,     \* receiver-side reject coherence accepts REJ N(r) = V(s)
    MaxDepth,          \* depth bound, used only through the WithinDepth constraint
    \* The Management Data Link coupled to each table-driven station's Data
    \* Link (packet-net/ax25sdl#158 PR 3; ExplorerOptions.Mdl, MdlCoupling).
    Coupled,           \* the MDL is present (FALSE: every row before PR 3)
    MdlTiming,         \* "idle" (never triggered), "after-ua" (figc4.6's UA arms) or "before-sabme" (A negotiates, then connects)
    XidRouting,        \* "demux" (XID frames to the MDL) or "as-drawn" (to the Data Link, ax25spec#160)
    PeerXid,           \* how B answers an XID command: "mdl", "frmr", "ignore" or "dm"
    NM201,             \* the MDL's retry limit
    MdlLowAt,          \* stations that state N1, k, N2 and T1 limits below the default
    MdlCapOnA,         \* capability atoms station A has TRUE where its default is FALSE
    MdlCapOffA,        \* capability atoms station A has FALSE where its default is TRUE
    MdlCapOnB,
    MdlCapOffB,
    MdlChecks,         \* the MDL checks switched on (MdlChecks names)
    MdlUndrawnIgnore,  \* ax25spec#133: an undrawn MDL input is ignored instead of reported
    \* The Link Multiplexer between each table-driven station's Data Link and an
    \* abstract physical layer (packet-net/ax25sdl#158 PR 4; ExplorerOptions.Lm,
    \* LmCoupling), instead of the seize stub.
    LmOn,              \* the LM is present (FALSE: every row before PR 4, the seize stub)
    LmPhy,             \* "immediate" (PH-SEIZE Confirm at once) or "move" (a move of its own)
    LmServe,           \* pinned: the 1998 Idle note, each state serves one queue (FALSE: as drawn)
    LmHalt,            \* pinned: Replace on Current Queue halts the Current Queue (ax25spec#192 item 4)
    LmSeizedStays,     \* pinned: Seized's All Other Primitives ends in Seized (ax25spec#122)
    LmBusyAt,          \* stations whose physical layer reports one busy period, subset of {"A", "B"}
    LmChecks,          \* the LM checks switched on, subset of {"Unseized", "Fifo", "Held", "Timing", "Exclusive", "Starved"}
    LmDlRelease,       \* ax25spec#123: the Data Link's LM-RELEASE Request reaches the LM (FALSE: 5.4's direction)
    LmConfirmDl,       \* pinned: LM-SEIZE Confirm goes only to a Data Link (FALSE: a turn the MDL started confirms to it, as drawn)
    \* A second link at station A (packet-net/ax25sdl#158 PR 5; LmCoupling.Link2):
    \* A's second Data Link to its own peer C, on A's one LM.
    Link2On,           \* the second link is present (FALSE: one link, every row before PR 5)
    Link2AB,           \* I frames A's second Data Link submits for C (labels p0, p1, ...)
    Link2BA            \* I frames C submits for A's second Data Link (q0, q1, ...)

VARIABLES
    sys,   \* the composed system state (the explorer's SystemState)
    viol,  \* the per-step invariant that fired on the step into this state
    last   \* the move into this state: for reading counterexamples, for coverage,
           \* and for the liveness check; outside VIEW
vars == <<sys, viol, last>>

\* One layer 3 issues at most one DL-DISCONNECT Request: abandon and release
\* are never combined (Stepper refuses the same).
ASSUME AbandonAt = {} \/ ReleaseAt = {}
View == <<sys, viol>>

Stations == {"A", "B"}
Other(s) == IF s = "A" THEN "B" ELSE "A"

\* The frames each station's layer 3 submits at the seed or by its first
\* moves, and with DataAfterReconnect the one more a reconnecting station
\* submits once its reconnect is answered and the link reported up
\* (Stepper.SeedFrames).
SeedFrames(s) == IF s = "A" THEN FramesAB ELSE FramesBA
AfterReconnect(s) == IF DataAfterReconnect /\ s \in ReconnectAt THEN 1 ELSE 0

\* What each station's layer 3 submitted, in order.
Submitted(s) ==
    IF s = "A" THEN [i \in 1..(FramesAB + AfterReconnect("A")) |-> "a" \o ToString(i - 1)]
    ELSE [i \in 1..(FramesBA + AfterReconnect("B")) |-> "b" \o ToString(i - 1)]

\* The same for the link a record is (S.lk): the second link's labels are p
\* (A to C) and q (C to A), and it has no reconnect (Stepper's second link).
Sub(S, s) ==
    IF S.lk = 1 THEN Submitted(s)
    ELSE [i \in 1..(IF s = "A" THEN Link2AB ELSE Link2BA) |-> (IF s = "A" THEN "p" ELSE "q") \o ToString(i - 1)]
SeedFramesL(S, s) == IF S.lk = 1 THEN SeedFrames(s) ELSE IF s = "A" THEN Link2AB ELSE Link2BA

\* The label of each station's UI datagram (Stepper.UiLabel).
UiLabel(s) == IF s = "A" THEN "ua0" ELSE "ub0"

\* The payload label of a station's injected I frame number n, 0 the first
\* (Stepper.InjectedLabel), and the set of them (Stepper.IsInjectedLabel).
InjLabel(s, n) == (IF s = "A" THEN "xa" ELSE "xb") \o ToString(n)
InjLabels == {"xa0", "xa1", "xb0", "xb1"}

StubB == Peer # "tables"
Table(s) == ~(s = "B" /\ StubB)
DataStates == {"Connected", "TimerRecovery"}
\* A live or waiting link: established, or being set up.
LinkStates == {"AwaitingConnection", "AwaitingV22Connection", "Connected", "TimerRecovery"}
KnownStates == {"Disconnected", "AwaitingConnection", "AwaitingV22Connection", "Connected", "AwaitingRelease", "TimerRecovery"}

\* The meaning's station record must have every fixed field (Ax25Values
\* FixedFields), as NewMachine builds it and as Persist gives it back: the
\* harness seeds and writes some of them with EXCEPT, which TLC would
\* otherwise accept on a missing field and run on silently.
ASSUME \A st \in KnownStates :
    LET made == DOMAIN NewMachine(st)
        kept == DOMAIN Persist(Begin(NewMachine(st), Event("I_frame_pops_off_queue")))
    IN  /\ Assert(FixedFields \subseteq made,
                  "meaning interface: NewMachine lacks the fixed station field(s) " \o ToString(FixedFields \ made))
        /\ Assert(FixedFields \subseteq kept,
                  "meaning interface: Persist(Begin(...)) lacks the fixed station field(s) " \o ToString(FixedFields \ kept))

NoViol == [kind |-> "none", at |-> "", msg |-> ""]
Viol(kind, s, msg) == [kind |-> kind, at |-> s, msg |-> msg]
NoStep == [move |-> "", at |-> "", frame |-> NoFrm, tid |-> "", arms |-> {}, tick |-> 0, lossy |-> ""]

N(num) == ToString(num)
FrameText(f) ==
    f.type \o (IF f.cmd THEN " cmd P=" ELSE " rsp F=") \o (IF f.pf THEN "1" ELSE "0")
    \o (IF f.ns # None THEN " ns=" \o N(f.ns) ELSE "") \o (IF f.nr # None THEN " nr=" \o N(f.nr) ELSE "")
    \o (IF f.data # "" THEN " [" \o f.data \o "]" ELSE "")

(***************************************************************************)
(* Event routing (Stepper.FrameEvent, SeizeConfirmEvent, FrameInput)       *)
(***************************************************************************)

\* The catch-all a received frame of this type raises on page st (pinned
\* semantic 5); "" when the page has none.
FrameCatchAll(st, type, cmd) ==
    IF cmd /\ Handles(st, "all_other_commands") THEN "all_other_commands"
    ELSE IF cmd /\ type \in {"I", "RR", "RNR", "REJ", "SREJ"} /\ Handles(st, "i_or_s_command_received") THEN "i_or_s_command_received"
    ELSE IF Handles(st, "all_other_primitives__from_lower_layer") THEN "all_other_primitives__from_lower_layer"
    ELSE ""

\* A received frame raises its own *_received arm if the page has one or
\* saves it (an explicit save beats the catch-all, pinned semantic 19), else
\* the page's catch-all (pinned semantic 5); "" when the page has neither.
FrameEvent(m, f) ==
    LET direct == f.type \o "_received"
    IN  IF Handles(m.st, direct) \/ SavedIn(m.st, direct) THEN direct
        ELSE FrameCatchAll(m.st, f.type, f.cmd)

\* An upper-layer primitive raises its own arm if the page has one or saves
\* it, else the page's upper-layer catch-all (pinned semantic 5); with
\* neither, itself, which Dispatch then reports as a missing arm.
UpperEvent(m, p) ==
    IF Handles(m.st, p) \/ SavedIn(m.st, p) \/ ~Handles(m.st, "all_other_primitives__from_upper_layer") THEN p
    ELSE "all_other_primitives__from_upper_layer"

UpperPrimitives == {"DL_DATA_request", "DL_CONNECT_request", "DL_DISCONNECT_request", "DL_UNIT_DATA_request",
                    "DL_FLOW_OFF_request", "DL_FLOW_ON_request"}

\* A held input released into state st is routed exactly as a fresh one
\* would be (pinned semantic 19(c), Stepper.RouteReleased): its own arm, else
\* the catch-all for its kind (a received frame's, an upper-layer
\* primitive's, else the lower-layer one); with none, itself.
RouteReleased(st, e) ==
    LET r == IF Handles(st, e.ev) THEN e.ev
             ELSE IF e.ftype # "" THEN FrameCatchAll(st, e.ftype, e.cmd = 1)
             ELSE IF e.ev \in UpperPrimitives
                  THEN IF Handles(st, "all_other_primitives__from_upper_layer") THEN "all_other_primitives__from_upper_layer" ELSE ""
             ELSE IF Handles(st, "all_other_primitives__from_lower_layer") THEN "all_other_primitives__from_lower_layer"
             ELSE ""
    IN  IF r = "" THEN e ELSE [e EXCEPT !.ev = r]

\* Only a long UI datagram fails the N1 check (UiForm "long").
FrameInput(m, f, into) ==
    [ev |-> FrameEvent(m, f), pf |-> IF f.pf THEN 1 ELSE 0, cmd |-> IF f.cmd THEN 1 ELSE 0,
     nr |-> f.nr, ns |-> f.ns, data |-> f.data,
     able |-> ~(PeerDeclinesSabme /\ into = "B" /\ f.type = "SABME"), info |-> ~(UiForm = "long" /\ f.type = "UI"),
     ftype |-> f.type, fe |-> ""]

\* The link multiplexer's confirm (pinned semantic 2); a page without the arm
\* takes it through its lower-layer catch-all.
SeizeEvent(m) ==
    IF Handles(m.st, "LM_SEIZE_confirm") THEN "LM_SEIZE_confirm"
    ELSE IF Handles(m.st, "all_other_primitives__from_lower_layer") THEN "all_other_primitives__from_lower_layer"
    ELSE ""

(***************************************************************************)
(* The MDL's semantics (used by the coupled MDL and the LM's MDL client)   *)
(***************************************************************************)

\* The MDL readings are the pinned ones (docs/mdl-lm-policies.md).
OneCounter == TRUE
RetransmitStays == TRUE
ResponseEchoesP == TRUE
BindEvident == TRUE
AbsentDefaults == FALSE
ReceiveDefaultIsTransmit == TRUE
RejectOrdered == TRUE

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

(***************************************************************************)
(* The Link Multiplexer (Stepper.Lm.cs, LinkMultiplexer.cs)                *)
(***************************************************************************)

\* The LM tables (figc3.1 to figc3.4), read through a named instance so that
\* their names (Box, Pages, Subroutines...) do not clash with the Data Link's.
LT == INSTANCE Ax25LmTables

\* Station s has an LM: the table-driven stations of an LM row.
LmHere(s) == LmOn /\ Table(s)

\* An LM input (LmPrim): a client's primitive (LM_DATA_request with its
\* frame, LM_SEIZE_request, LM_RELEASE_request), or one from the physical
\* layer or the LM itself; f is NoFrm when it carries no frame; c is the
\* client it comes from (LmDl1, LmDl2, LmMdl), 0 for the others.
LmPrim(k, f, c) == [k |-> k, f |-> f, c |-> c]
LmNoPrim == LmPrim("", NoFrm, 0)
\* The clients (LinkMultiplexer.Dl1, Dl2, Mdl): the station's Data Link of the
\* first link, of the second (station A of a two-link row), and its MDL.
LmDl1 == 1
LmDl2 == 2
LmMdl == 3
LmClients == {LmDl1, LmDl2, LmMdl}
LmFromDl(k) == k \in {"LM_DATA_request", "LM_SEIZE_request", "LM_RELEASE_request", "LM_EXPEDITED_DATA_request"}
LmAllOther == "all_other_primitives__from_upper_layer"
LmMax == 16

\* A station's LM and its physical layer (LinkMultiplexer's state): Idle, the
\* Current, Awaiting and Served Queues, Current DL (a client, 0 for Null),
\* the Served List (a set of clients), Seize Pending halted, a PH-SEIZE
\* Confirm owed, the channel held, link layer timing suspended, the busy
\* period (0 not yet, 1 busy, 2 over), the clients that asked for a seize
\* not yet confirmed, per client the frames handed in and not sent, and
\* waits[c][o], the turns client o has started while client c had work
\* waiting (no starvation: at most one).
LmNew == [st |-> "Idle", cur |-> <<>>, awt |-> <<>>, srv |-> <<>>, curdl |-> 0, served |-> {}, halt |-> FALSE,
          pha |-> FALSE, phh |-> FALSE, susp |-> FALSE, busy |-> 0, asked |-> {},
          fifo |-> [x \in LmClients |-> <<>>], waits |-> [x \in LmClients |-> [o \in LmClients |-> 0]]]

LmAtRest(lm) ==
    /\ lm.st = "Idle" /\ lm.cur = <<>> /\ lm.awt = <<>> /\ lm.srv = <<>> /\ lm.curdl = 0 /\ lm.served = {}
    /\ ~lm.pha /\ ~lm.phh /\ lm.asked = {} /\ (\A x \in LmClients : lm.fifo[x] = <<>>) /\ lm.busy # 1 /\ ~lm.susp

\* The client has work waiting: a seize not yet confirmed, or a frame not sent.
LmPending(lm, x) == x \in lm.asked \/ lm.fifo[x] # <<>>

\* The queue a state serves (the 1998 notes): Awaiting in Idle, Current otherwise.
LmServedQ(lm) == IF lm.st = "Idle" THEN lm.awt ELSE lm.cur

\* The client's frames on a queue the LM will still serve.
LmFramesIn(q, x) == Cardinality({i \in 1..Len(q) : q[i].f # NoFrm /\ q[i].c = x})
LmQueued(lm, x) == LmFramesIn(lm.awt, x) + LmFramesIn(lm.srv, x) + (IF lm.st = "Idle" THEN 0 ELSE LmFramesIn(lm.cur, x))

LmFail(c, msg) == IF c.err = "" THEN [c EXCEPT !.err = msg] ELSE c
LmCheck(c, kind, msg) == IF c.vk = "" THEN [c EXCEPT !.vk = kind, !.vm = msg] ELSE c

\* The atoms: the requestor is the client the event came from; a frame
\* arrives intact and addressed to this station, and nothing is digipeated.
LmAtoms == {"requestor_eq_current_DL", "requestor_on_served_list", "FCS_OK", "digipeat_enabled", "am_I_to_digipeat_frame", "addressed_to_me"}
LmAtom(c, a) ==
    CASE a = "requestor_eq_current_DL" -> c.x.c > 0 /\ c.x.c = c.lm.curdl
      [] a = "requestor_on_served_list" -> c.x.c \in c.lm.served
      [] a = "FCS_OK" -> TRUE
      [] a = "addressed_to_me" -> TRUE
      [] OTHER -> FALSE
LmGuard(c, g) == \A i \in 1..Len(g) : LmAtom(c, g[i][1]) # g[i][2]
LmGuardKnown(g) == \A i \in 1..Len(g) : g[i][1] \in LmAtoms

\* LM-SEIZE Confirm goes to the client that asked (Seized's LM-SEIZE Request
\* arm), else to Current DL (Seize Pending's PH-SEIZE Confirm arm).
LmConfirmTo(c) == IF c.x.c > 0 THEN c.x.c ELSE c.lm.curdl
LmUpper(c, verb) ==
    CASE verb = "LM-SIEZE Confirm" ->
            IF LmConfirmTo(c) = 0 THEN LmFail(c, "LM-SIEZE Confirm with no Current DL to send it to")
            ELSE [c EXCEPT !.owed = @ \cup {LmConfirmTo(c)}, !.lm.asked = @ \ {LmConfirmTo(c)}]
      [] verb = "LM-DATA Indication (Note 1)" -> [c EXCEPT !.rx = TRUE]
      [] OTHER -> LmFail(c, "LM signal to the Data Link '" \o verb \o "' has no meaning in this harness")

LmLower(c, verb) ==
    CASE verb = "PH-SIEZE Request" ->
            IF LmPhy = "immediate" THEN [c EXCEPT !.ext = Append(@, LmPrim("PH_SEIZE_confirm", NoFrm, 0))]
            ELSE [c EXCEPT !.lm.pha = TRUE]
      [] verb = "PH-RELEASE Request" -> [c EXCEPT !.lm.phh = FALSE]
      [] verb \in {"PH-DATA Request", "PH-EXPEDITED-DATA Request"} ->
            IF c.x.f = NoFrm THEN LmFail(c, "'" \o verb \o "' with no frame to send")
            ELSE LET f == c.x.f
                     x == c.x.c
                     \* Only in Seized, holding the channel (LmUnseized), and only
                     \* the frames of the client whose turn it is (LmExclusive).
                     c0 == IF "Unseized" \in LmChecks /\ (~c.lm.phh \/ c.from # "Seized")
                           THEN LmCheck(c, "LmUnseized", "the Link Multiplexer gave the physical layer " \o FrameText(f) \o " in " \o c.from)
                           ELSE c
                     c1 == IF "Exclusive" \in LmChecks /\ x # c0.lm.curdl
                           THEN LmCheck(c0, "LmExclusive", "the Link Multiplexer gave the physical layer client " \o ToString(x) \o "'s " \o FrameText(f) \o " in another's turn")
                           ELSE c0
                     c2 == IF c1.lm.fifo[x] # <<>> /\ Head(c1.lm.fifo[x]) = f THEN [c1 EXCEPT !.lm.fifo[x] = Tail(@)]
                           ELSE IF "Fifo" \in LmChecks THEN LmCheck(c1, "LmFifo", "the Link Multiplexer sent " \o FrameText(f) \o " out of order or twice")
                           ELSE c1
                 IN  [c2 EXCEPT !.out = Append(@, [c |-> x, f |-> f])]
      [] OTHER -> LmFail(c, "LM signal to the physical layer '" \o verb \o "' has no meaning in this harness")

LmInternal(c, verb) ==
    LET x == c.x
    IN  CASE verb = "Move all events submitted by current DL to Current Queue" ->
                \* The current DL's events, in order, from the Awaiting and
                \* Served Queues; the event this transition took off a queue is
                \* put back first. The other clients' stay where they are.
                LET cd == c.lm.curdl
                    Mine(e) == e.c = cd
                    NotMine(e) == e.c # cd
                IN  [c EXCEPT !.lm.cur = (IF c.fromq /\ x.k # "" THEN <<x>> ELSE <<>>) \o c.lm.cur \o SelectSeq(c.lm.awt, Mine) \o SelectSeq(c.lm.srv, Mine),
                              !.lm.awt = SelectSeq(c.lm.awt, NotMine), !.lm.srv = SelectSeq(c.lm.srv, NotMine)]
          [] x.k = "" /\ verb \in {"Replace on Current Queue", "Push On Current Queue", "Push on Served Queue", "Push on Awaiting Queue"} ->
                LmFail(c, "'" \o verb \o "' with no event to queue")
          [] verb = "Replace on Current Queue" -> [c EXCEPT !.lm.cur = <<x>> \o @, !.lm.halt = IF LmHalt THEN TRUE ELSE @]
          [] verb = "Push On Current Queue" -> [c EXCEPT !.lm.cur = Append(@, x)]
          [] verb = "Push on Served Queue" -> [c EXCEPT !.lm.srv = Append(@, x)]
          [] verb = "Push on Awaiting Queue" -> [c EXCEPT !.lm.awt = Append(@, x)]
          [] verb = "Move all events in Served Queue to Awaiting Queue" -> [c EXCEPT !.lm.awt = @ \o c.lm.srv, !.lm.srv = <<>>]
          [] verb = "Pop All Frames off Current Queue and onto Served Queue" -> [c EXCEPT !.lm.srv = @ \o c.lm.cur, !.lm.cur = <<>>]
          [] OTHER -> LmFail(c, "LM internal signal '" \o verb \o "' has no meaning in this harness")

\* Current DL := Requesting DL: a turn passes from one client to another only
\* with the channel released (LmExclusive; a channel still held with nobody's
\* turn is LmHeld's); every other client with work waiting has waited one
\* more turn (LmStarved), the requestor none.
LmTurn(c) ==
    LET r == c.x.c
        lm == c.lm
        c1 == IF "Exclusive" \in LmChecks /\ lm.phh /\ lm.curdl # 0 /\ lm.curdl # r
              THEN LmCheck(c, "LmExclusive", "the turn passed to client " \o ToString(r) \o " while the channel is held for client " \o ToString(lm.curdl))
              ELSE c
        w == [x \in LmClients |-> IF x = r THEN [o \in LmClients |-> 0]
                                   ELSE IF r # lm.curdl /\ LmPending(lm, x) THEN [lm.waits[x] EXCEPT ![r] = @ + 1] ELSE lm.waits[x]]
    IN  IF r = 0 THEN LmFail(c, "no requesting client for '" \o c.x.k \o "'")
        ELSE [c1 EXCEPT !.lm.waits = w, !.lm.curdl = r]

LmProc(c, verb) ==
    CASE verb = "Current DL := Requesting DL" -> LmTurn(c)
      [] verb = "Current DL := Null" -> [c EXCEPT !.lm.curdl = 0]
      [] verb = "Clear Served DL List" -> [c EXCEPT !.lm.served = {}]
      [] verb = "Place Current DL on Served List." ->
            IF c.lm.curdl = 0 THEN LmFail(c, "Place Current DL on Served List with no Current DL")
            ELSE [c EXCEPT !.lm.served = @ \cup {c.lm.curdl}]
      [] verb \in {"Suspend Link Layer Timing", "Suspend All Link Layer Timing"} -> [c EXCEPT !.lm.susp = TRUE]
      [] verb \in {"Resume Link Layer Timing", "Resume All Link Layer Timing"} -> [c EXCEPT !.lm.susp = FALSE]
      \* Digipeating is out of scope: the box is never reached.
      [] verb = "Set \"Has Been Digipeated\" Flag in Frame" -> c
      [] OTHER -> LmFail(c, "LM processing box '" \o verb \o "' has no meaning in this harness")

\* A call binds to the subroutine of its name with spaces as underscores.
LmBind(v) ==
    CASE v = "Frame Received" -> "Frame_Received"
      [] v = "Finish Current Transmission" -> "Finish_Current_Transmission"
      [] v = "Queue Event" -> "Queue_Event"
      [] OTHER -> v

RECURSIVE LmActs(_, _, _), LmSub(_, _)
LmActs(c, acts, i) ==
    IF i > Len(acts) \/ c.err # "" THEN c
    ELSE LET b == acts[i]
             c1 == CASE b.kind = "signal_upper" -> LmUpper(c, b.verb)
                     [] b.kind = "signal_lower" -> LmLower(c, b.verb)
                     [] b.kind = "internal_out" -> LmInternal(c, b.verb)
                     [] b.kind = "processing" -> LmProc(c, b.verb)
                     [] b.kind = "subroutine" -> LmSub(c, LmBind(b.verb))
                     [] OTHER -> LmFail(c, "unknown action kind '" \o b.kind \o "'")
         IN  LmActs(c1, acts, i + 1)

LmSub(c, name) ==
    IF name \notin DOMAIN LT!Subroutines THEN LmFail(c, "subroutine call '" \o name \o "' binds to no subroutine")
    ELSE LET ps == LT!Subroutines[name]
             bad == \E i \in 1..Len(ps) : ~LmGuardKnown(ps[i].guard)
             ms == {i \in 1..Len(ps) : LmGuard(c, ps[i].guard)}
         IN  IF bad THEN LmFail(c, "subroutine " \o name \o ": an LM atom has no meaning in this harness")
             ELSE IF Cardinality(ms) # 1 THEN LmFail(c, "subroutine " \o name \o ": " \o ToString(Cardinality(ms)) \o " paths match")
             ELSE LET p == ps[CHOOSE i \in ms : TRUE]
                  IN  LmActs([c EXCEPT !.arms = Append(@, name \o ":" \o p.id)], p.actions, 1)

\* One transition: the page's one arm on ev, its actions with input x, and
\* its next state (Seized's All Other Primitives stays Seized under the
\* pinned reading); a new state ends a halt.
LmDispatch(c, ev, x, fromq) ==
    LET st == c.lm.st
    IN  IF ev \notin DOMAIN LT!Pages[st] THEN LmFail(c, "LM state " \o st \o " has no transition for event '" \o ev \o "'")
        ELSE LET ts == LT!Pages[st][ev]
                 bad == \E i \in 1..Len(ts) : ~LmGuardKnown(ts[i].guard)
                 ms == {i \in 1..Len(ts) : LmGuard(c, ts[i].guard)}
             IN  IF bad THEN LmFail(c, "LM state " \o st \o ", event " \o ev \o ": an LM atom has no meaning in this harness")
                 ELSE IF Cardinality(ms) # 1 THEN LmFail(c, "LM state " \o st \o ", event " \o ev \o ": " \o ToString(Cardinality(ms)) \o " transitions match")
                 ELSE LET t == ts[CHOOSE i \in ms : TRUE]
                          \* The channel is held from the PH-SEIZE Confirm the LM takes.
                          c0 == [c EXCEPT !.x = x, !.fromq = fromq, !.from = st, !.arms = Append(@, st \o "/" \o t.id),
                                          !.lm.phh = IF x.k = "PH_SEIZE_confirm" THEN TRUE ELSE @]
                          c1 == LmActs(c0, t.actions, 1)
                          \* Reading 3 (ax25spec#122): the 2017 slip to Idle is read as Seized;
                          \* any other next state is neither edition's and is refused.
                          over == LmSeizedStays /\ st = "Seized" /\ ev = LmAllOther /\ t.next # "Seized"
                          nx == IF over THEN "Seized" ELSE t.next
                      IN  IF c1.err # "" THEN c1
                          ELSE IF over /\ t.next # "Idle" THEN LmFail(c1, "Seized's All Other Primitives goes to " \o t.next \o ": neither the 2017 figure (Idle) nor 1998 (Seized)")
                          ELSE [c1 EXCEPT !.lm.st = nx, !.lm.halt = IF nx # st THEN FALSE ELSE @]

\* Run until the LM waits on a move (LinkMultiplexer.Run): each input (a Data
\* Link primitive as All Other Primitives under the pinned reading, else its
\* own column), then the head of the queue the state serves unless halted,
\* then Idle's Queue Empty when the Awaiting Queue is empty and the Served
\* Queue or Served List is not.
RECURSIVE LmLoop(_, _)
LmLoop(c, n) ==
    IF c.err # "" THEN c
    ELSE LET lm == c.lm
             pick == IF c.ext # <<>> THEN "ext"
                     ELSE IF LmServe /\ ~lm.halt /\ LmServedQ(lm) # <<>> THEN "queue"
                     ELSE IF lm.st = "Idle" /\ lm.awt = <<>> /\ (lm.srv # <<>> \/ lm.served # {}) THEN "empty"
                     ELSE "stop"
         IN  IF pick = "stop" THEN c
             ELSE IF n = LmMax THEN LmCheck(c, "LmLivelock", "the Link Multiplexer took " \o ToString(LmMax) \o " dispatches in one step without settling")
             ELSE IF pick = "ext" THEN
                 LET x == Head(c.ext)
                 IN  LmLoop(LmDispatch([c EXCEPT !.ext = Tail(@)], IF LmFromDl(x.k) /\ LmServe THEN LmAllOther ELSE x.k, x, FALSE), n + 1)
             ELSE IF pick = "queue" THEN
                 LET x == Head(LmServedQ(lm))
                     c0 == IF lm.st = "Idle" THEN [c EXCEPT !.lm.awt = Tail(@)] ELSE [c EXCEPT !.lm.cur = Tail(@)]
                 IN  LmLoop(LmDispatch(c0, x.k, x, TRUE), n + 1)
             ELSE LmLoop(LmDispatch(c, "queue_empty", LmNoPrim, FALSE), n + 1)

\* One run on inputs ext; a client with nothing waiting starts afresh (no
\* starvation's count); then the lost-frame half of the Fifo check, client
\* by client, and no starvation.
LmRun(lm, ext) ==
    LET c0 == [lm |-> lm, ext |-> ext, x |-> LmNoPrim, fromq |-> FALSE, from |-> "Idle", out |-> <<>>, arms |-> <<>>,
               owed |-> {}, rx |-> FALSE, vk |-> "", vm |-> "", err |-> ""]
        cl == LmLoop(c0, 0)
        c1 == [cl EXCEPT !.lm.waits = [x \in LmClients |-> IF LmPending(cl.lm, x) THEN cl.lm.waits[x] ELSE [o \in LmClients |-> 0]]]
        Lost(x) == Len(c1.lm.fifo[x]) > LmQueued(c1.lm, x)
        Starved(x) == \E o \in LmClients : c1.lm.waits[x][o] > 1
    IN  IF c1.err # "" \/ c1.vk # "" THEN c1
        ELSE IF "Fifo" \in LmChecks /\ \E x \in LmClients : Lost(x)
             THEN [c1 EXCEPT !.vk = "LmFifo", !.vm = "the Link Multiplexer lost a frame"]
        ELSE IF "Starved" \in LmChecks /\ \E x \in LmClients : Starved(x)
             THEN [c1 EXCEPT !.vk = "LmStarved", !.vm = "a client has waited more than one turn of each other client"]
        ELSE IF "Held" \in LmChecks /\ c1.lm.st = "Idle" /\ c1.lm.phh
             THEN [c1 EXCEPT !.vk = "LmHeld", !.vm = "the Link Multiplexer is back in Idle but still holds the channel"]
        ELSE IF "Timing" \in LmChecks /\ (c1.lm.busy = 1) # c1.lm.susp
             THEN [c1 EXCEPT !.vk = "LmTiming", !.vm = "link layer timing is not suspended exactly while the channel is busy"]
        ELSE c1

\* The clients' primitives handed in: each frame joins its client's frames
\* waiting, a seize request is asked; then the run.
LmFrames(ps, x) == LET d == SelectSeq(ps, LAMBDA p : p.k = "LM_DATA_request" /\ p.c = x) IN [i \in 1..Len(d) |-> d[i].f]
LmHand(lm, ps) ==
    LmRun([lm EXCEPT !.fifo = [x \in LmClients |-> lm.fifo[x] \o LmFrames(ps, x)],
                     !.asked = lm.asked \cup {ps[i].c : i \in {j \in 1..Len(ps) : ps[j].k = "LM_SEIZE_request"}}], ps)

LmViolOf(r, s) ==
    IF r.err # "" THEN Viol("MachineError", s, "Link Multiplexer at station " \o s \o ": " \o r.err)
    ELSE IF r.vk # "" THEN Viol(r.vk, s, r.vm)
    ELSE NoViol
LmArmSet(r) == {"lm>" \o r.arms[i] : i \in 1..Len(r.arms)}
LmTid(r) == IF r.arms = <<>> THEN "" ELSE "lm>" \o r.arms[1]

\* The LM client the station's Data Link is in this view (Stepper.DlClient):
\* station A's is its link's (S.lk), any other station has one.
DlClient(S, s) == IF s = "A" THEN S.lk ELSE LmDl1

\* An LM run's frames for this link's channel out of s: its Data Link's and
\* its MDL's, in order (Stepper.OwnOut).
LmOwnOut(S, s, r) ==
    LET o == SelectSeq(r.out, LAMBDA e : e.c = DlClient(S, s) \/ e.c = LmMdl)
    IN  [i \in 1..Len(o) |-> o[i].f]

\* Station A of a two-link row: what the run gave the other link's Data Link
\* (frames, a confirm) goes to the spill, handed to that link after the step
\* (Stepper.WithSpill).
LmOtherDl(S) == IF S.lk = LmDl1 THEN LmDl2 ELSE LmDl1
LmSpill(S2, s, r) ==
    IF s # "A" THEN S2
    ELSE LET o == SelectSeq(r.out, LAMBDA e : e.c = LmOtherDl(S2))
         IN  [S2 EXCEPT !.spf = @ \o [i \in 1..Len(o) |-> o[i].f], !.spo = @ \/ LmOtherDl(S2) \in r.owed]

\* A turn the MDL started ends in LM-SEIZE Confirm to it (Stepper.MdlConfirmed):
\* pinned, to nobody; as drawn, an undrawn input at the MDL (or ignored).
LmMdlConfirmed(m, s, r) ==
    IF LmMdl \notin r.owed \/ LmConfirmDl \/ ~Coupled THEN NoViol
    ELSE IF MDL!Handles(m.st, "LM_SEIZE_confirm") \/ MDL!SavedIn(m.st, "LM_SEIZE_confirm")
         THEN Viol("MachineError", s, "MDL at station " \o s \o ": the harness does not hand LM-SEIZE Confirm to an MDL that has an arm for it")
    ELSE IF MdlUndrawnIgnore THEN NoViol
    ELSE Viol("UndrawnInput", s, "undrawn input: MDL " \o m.st \o " has no arm for LM_SEIZE_confirm")

\* One move of the station's LM or physical layer (Stepper.LmMove): input to
\* the LM as lm0 has it.
LmMoveR(S, s, input, lm0) ==
    LET r == LmRun(lm0, <<input>>)
        v == LmViolOf(r, s)
    IN  [sys |-> LmSpill([S EXCEPT !.lm[s] = r.lm, !.ch[Other(s)] = @ \o LmOwnOut(S, s, r), !.owed[s] = @ \/ DlClient(S, s) \in r.owed], s, r),
         viol |-> IF v # NoViol THEN v ELSE LmMdlConfirmed(S.mdl[s], s, r), tid |-> LmTid(r), arms |-> LmArmSet(r)]

\* No LM has work waiting on a move (the quiescent-timeout rule's share).
LmQuiet(S) == \A x \in Stations : ~LmHere(x) \/ (S.lm[x].st = "Idle" /\ ~S.lm[x].pha)

(***************************************************************************)
(* Per-step invariants (checked on every edge, as the explorer does)       *)
(***************************************************************************)

\* Receiver side: the frame a REJ/SREJ names must be outstanding here.
ReceiverReject(s, m, e) ==
    LET x == e.nr
        out == (m.vs - m.va) % m.mod
        kind == IF e.ev = "REJ_received" THEN "REJ" ELSE "SREJ"
    IN  IF (x - m.va) % m.mod < out THEN NoViol
        ELSE IF RejMayEqualVs /\ e.ev = "REJ_received" /\ x = m.vs THEN NoViol
        ELSE Viol("RejectCoherence", s, "reject coherence (receiver): station " \o s \o " received " \o kind \o " nr=" \o N(x)
                  \o " but its outstanding frames are [V(a)=" \o N(m.va) \o ", V(s)=" \o N(m.vs) \o ")")

\* Emitter side: a REJ/SREJ must name V(r) or a frame inside the receive
\* window that is not already held.
EmitterReject(s, m, f) ==
    LET x == f.nr
        d == (x - m.vr) % m.mod
        held == Has(m.saved, x)
    IN  IF x = m.vr \/ (d > 0 /\ d < m.k /\ ~held) THEN NoViol
        ELSE Viol("RejectCoherence", s, "reject coherence (emitter): station " \o s \o " sent " \o FrameText(f) \o " with V(r)=" \o N(m.vr)
                  \o (IF held THEN ", but it already holds I(ns=" \o N(x) \o ")" ELSE ", but N(r) is outside its receive window"))

\* A station whose own receiver is busy sends RNR, not RR, REJ or SREJ
\* (Stepper.BusyIndicationCheck).
BusyIndication(s, m, f) ==
    IF m.own /\ f.type \in {"RR", "REJ", "SREJ"}
    THEN Viol("BusyIndication", s, "station " \o s \o " sent " \o FrameText(f) \o " while its own receiver is busy")
    ELSE NoViol

\* A received UI frame's handling (Stepper.UnitDataCheck). Delivery, as UI
\* Check draws it: a command that passes the N1 check is delivered upward
\* once with its label; a response is not delivered and draws DL-ERROR (Q);
\* a command that fails the N1 check is not delivered and draws DL-ERROR (K).
\* The answer, as section 4.3.3.6 says (the tables' reading of
\* ax25spec#154): a command with P = 1 gets exactly one response with F = 1,
\* DM outside the information transfer state and RR or RNR in it; a command
\* with P = 0 gets none. A response's answer is not judged.
UnitDataCheck(s, pre, e, fx) ==
    LET cmd == e.cmd = 1
        poll == cmd /\ e.pf = 1
        inds == {i \in 1..Len(fx) : fx[i].kind = "dl" /\ fx[i].prim = "DL_UNIT_DATA_indication"}
        errs == {fx[i].prim : i \in {j \in 1..Len(fx) : fx[j].kind = "dl"}}
        frs == SelectSeq(fx, LAMBDA x : x.kind = "frame")
        \* Too long is the scenario's (UiForm), not read back from e.info.
        deliv == IF cmd /\ UiForm # "long"
                 \* The label is the peer's datagram's, not read back from the frame.
                 THEN Cardinality(inds) = 1 /\ \A i \in inds : fx[i].detail = UiLabel(Other(s))
                 ELSE inds = {} /\ (IF cmd THEN "DL-ERROR Indication (K)" ELSE "DL-ERROR Indication (Q)") \in errs
        ans == IF ~cmd THEN TRUE
               ELSE IF ~poll THEN Len(frs) = 0
               ELSE /\ Len(frs) = 1 /\ ~frs[1].frame.cmd /\ frs[1].frame.pf
                    /\ IF pre.st \in DataStates THEN frs[1].frame.type \in {"RR", "RNR"} ELSE frs[1].frame.type = "DM"
    IN  IF ~deliv THEN Viol("UnitData", s, "station " \o s \o " in " \o pre.st \o " mishandled the UI frame [" \o e.data \o "]: delivery or refusal is not what UI Check draws")
        ELSE IF ~ans THEN Viol("UnitData", s, "station " \o s \o " in " \o pre.st \o " answered the UI frame [" \o e.data \o "] other than as section 4.3.3.6 says")
        ELSE NoViol

\* The frame-error input each corrupted form raises, and the DL-ERROR the
\* figures report it with (Stepper.FrameErrorInput).
ErrEvent(form) ==
    CASE form = "control" -> "control_field_error"
      [] form = "info" -> "info_not_permitted_in_frame"
      [] OTHER -> "u_or_s_frame_length_error"
ErrCode(form) ==
    CASE form = "control" -> "DL-ERROR Indication (L)"
      [] form = "info" -> "DL-ERROR Indication (M)"
      [] form = "length" -> "DL-ERROR Indication (N)"
      [] OTHER -> "DL-ERROR Indication (O)"

\* A corrupted frame's handling (Stepper.FrameErrorCheck): reported with the
\* DL-ERROR the figures draw for its form, and not delivered upward.
FrameErrorCheck(s, pre, form, fx) ==
    LET prims == {fx[i].prim : i \in {j \in 1..Len(fx) : fx[j].kind = "dl"}}
    IN  IF prims \cap {"DL_DATA_indication", "DL_UNIT_DATA_indication"} # {}
        THEN Viol("FrameError", s, "station " \o s \o " in " \o pre.st \o " delivered a corrupted frame (" \o form \o ") upward")
        ELSE IF ErrCode(form) \notin prims
        THEN Viol("FrameError", s, "station " \o s \o " in " \o pre.st \o " received a corrupted frame (" \o form \o ") and did not report " \o ErrCode(form))
        ELSE NoViol

\* Route one dispatch's effects in order: frames to the outgoing channel
\* (checking reject coherence), deliveries to the delivery count (checking
\* order and flow-off), a seize request to the owed flag, a connect confirm
\* or indication to the link-up flag (with DataAfterConfirm) and to conn
\* (progress, for the give-up rule), a disconnect indication or confirm to
\* the link-up flag (layer 3 stops submitting until the link is reported up
\* again), and a connect confirm or disconnect indication to pend (the answer
\* a reconnecting layer 3 waits for).
RECURSIVE Route(_, _, _, _, _, _)
Route(s, m, fx, acc, flowOff, i) ==
    IF i > Len(fx) THEN acc
    ELSE LET fe == fx[i]
             sub == acc.sub
             nxt ==
                IF fe.kind = "frame" THEN
                    LET vr == IF acc.v = NoViol /\ fe.frame.type \in {"REJ", "SREJ"} /\ "RejectCoherence" \in StepChecks
                              THEN EmitterReject(s, m, fe.frame) ELSE acc.v
                    \* With the LM every frame is an LM-DATA Request to it.
                    IN  [acc EXCEPT !.out = IF LmHere(s) THEN @ ELSE Append(@, fe.frame),
                                    !.lmq = IF LmHere(s) THEN Append(@, LmPrim("LM_DATA_request", fe.frame, acc.cl)) ELSE @,
                                    !.v = IF vr = NoViol /\ BusyAt # {} /\ "BusyIndication" \in StepChecks
                                          THEN BusyIndication(s, m, fe.frame) ELSE vr]
                \* An injected I frame's payload: once, by the dispatch of that
                \* frame received in sequence (acc.inj), and no delivery count.
                ELSE IF fe.kind = "dl" /\ fe.prim = "DL_DATA_indication" /\ fe.detail \in InjLabels THEN
                    LET vf == IF acc.v = NoViol /\ "FlowOffDelivery" \in StepChecks /\ flowOff
                              THEN Viol("FlowOffDelivery", s, "station " \o s \o " delivered '" \o fe.detail \o "' upward while its layer 3 has flow off")
                              ELSE acc.v
                        ok == fe.detail = acc.inj
                    IN  [acc EXCEPT !.inj = IF ok THEN "" ELSE @,
                                    !.v = IF ~ok /\ vf = NoViol /\ "Delivery" \in StepChecks
                                          THEN Viol("Delivery", s, "station " \o s \o " delivered the injected payload '" \o fe.detail \o "' upward other than once, in the dispatch that accepts that I frame in sequence")
                                          ELSE vf]
                ELSE IF fe.kind = "dl" /\ fe.prim = "DL_DATA_indication" THEN
                    LET vf == IF acc.v = NoViol /\ "FlowOffDelivery" \in StepChecks /\ flowOff
                              THEN Viol("FlowOffDelivery", s, "station " \o s \o " delivered '" \o fe.detail \o "' upward while its layer 3 has flow off")
                              ELSE acc.v
                        expected == IF acc.deliv < Len(sub) THEN sub[acc.deliv + 1] ELSE ""
                        inOrder == expected # "" /\ fe.detail = expected
                    IN  [acc EXCEPT !.deliv = IF inOrder THEN @ + 1 ELSE @,
                                    !.v = IF ~inOrder /\ vf = NoViol /\ "Delivery" \in StepChecks
                                          THEN Viol("Delivery", s, "station " \o s \o " delivered '" \o fe.detail \o "' upward where "
                                                    \o (IF expected = "" THEN "everything was already delivered: duplicate or spurious delivery"
                                                        ELSE "'" \o expected \o "' is next: out-of-order, duplicate or gapped delivery"))
                                          ELSE vf]
                ELSE IF fe.kind = "dl" /\ fe.prim \in {"DL_CONNECT_confirm", "DL_CONNECT_indication"}
                     THEN [acc EXCEPT !.up = IF DataAfterConfirm THEN TRUE ELSE @, !.conn = TRUE,
                                      !.pend = IF fe.prim = "DL_CONNECT_confirm" THEN FALSE ELSE @, !.rep = 1,
                                      !.told = IF @ >= 1 THEN 2 ELSE @]
                ELSE IF fe.kind = "dl" /\ fe.prim \in {"DL_DISCONNECT_indication", "DL_DISCONNECT_confirm"}
                     THEN [acc EXCEPT !.up = IF DataAfterConfirm THEN FALSE ELSE @,
                                      !.pend = IF fe.prim = "DL_DISCONNECT_indication" THEN FALSE ELSE @, !.rep = 2]
                ELSE IF fe.kind = "lm" /\ fe.prim = "LM_seize_request" /\ LmHere(s) THEN [acc EXCEPT !.lmq = Append(@, LmPrim("LM_SEIZE_request", NoFrm, acc.cl))]
                ELSE IF fe.kind = "lm" /\ fe.prim = "LM_release_request" /\ LmHere(s)
                     THEN IF LmDlRelease THEN [acc EXCEPT !.lmq = Append(@, LmPrim("LM_RELEASE_request", NoFrm, acc.cl))] ELSE acc
                ELSE IF fe.kind = "lm" /\ fe.prim = "LM_seize_request" THEN [acc EXCEPT !.owed = TRUE]
                \* The reset rule: layer 3 has been told of the error behind a
                \* reset (acc.tell: the corrupted frame's own code, or (F) "data
                \* link reset"), and of the reset once a connect report follows.
                ELSE IF fe.kind = "dl" /\ fe.prim \in acc.tell THEN [acc EXCEPT !.told = 1]
                ELSE acc
         IN  Route(s, m, fx, nxt, flowOff, i + 1)

(***************************************************************************)
(* One stimulus at one station (Stepper.Inject)                            *)
(***************************************************************************)

Max(x, y) == IF x >= y THEN x ELSE y

\* Retry-loop attempts on a page, the losses an honest give-up there needs
\* (Stepper.GiveUpThreshold): Establish_Data_Link starts RC at 1, so the
\* connect loops give up after N2 transmissions; DL-DISCONNECT starts it at
\* 0, and Connected's T1 expiry sets it to 1 only after a first loss.
\* With T3Moves, a Timer Recovery loop entered by a T3 expiry (RC := 1, then
\* the poll, no loss before it) gives up after N2 polls.
GiveUpThreshold(page, t3loop) ==
    IF page \in {"AwaitingConnection", "AwaitingV22Connection"} \/ (page = "TimerRecovery" /\ t3loop) THEN N2 ELSE N2 + 1

\* Saves (pinned semantic 19). A dispatch whose effects answer a layer 3's
\* DL-DISCONNECT Request.
AnswersDisconnect(fx) == \E i \in 1..Len(fx) : fx[i].kind = "dl" /\ fx[i].prim \in {"DL_DISCONNECT_confirm", "DL_DISCONNECT_indication"}

\* A consumed DL-DISCONNECT Request must take the station to one of these
\* (DisconnectKept); anything else loses it.
DisconnectedOrReleasing == {"Disconnected", "AwaitingRelease"}

\* After a transition has entered a state: consume the held inputs that
\* state does not save, head first, each routed and dispatched as a fresh
\* input, until every input still held is saved (Machine.ReplayHeld). a
\* carries the station record (m), the held inputs, the effects and rows of
\* the whole dispatch so far, the error, the first lost disconnect (lost)
\* and the disconnect answer rule's pending flag (dp).
RECURSIVE Replay(_)
Replay(a) ==
    LET i == ReleaseIndex(a.m.st, a.held)
    IN  IF a.err # "" \/ i = 0 THEN a
        ELSE LET h == a.held[i]
                 c == Dispatch(a.m, RouteReleased(a.m.st, h))
                 req == h.ev = "DL_DISCONNECT_request"
             IN  IF c.err # "" THEN [a EXCEPT !.err = "replaying saved input '" \o h.ev \o "' on entering " \o a.m.st \o ": " \o c.err]
                 ELSE LET m2 == Persist(c)
                      IN  Replay([a EXCEPT !.held = Unheld(@, i), !.m = m2, !.fx = @ \o c.fx, !.arms = @ \cup c.arms,
                                           !.lost = IF @ = "" /\ req /\ m2.st \notin DisconnectedOrReleasing
                                                    THEN a.m.st \o "/" \o c.tid \o " (released from a save)" ELSE @,
                                           !.dp = IF AnswersDisconnect(c.fx) THEN FALSE ELSE IF req THEN TRUE ELSE @])

\* Dispatch e at station s of system S; newIn becomes s's incoming channel.
\* p names the layer 3 primitive the move issued ("" for none), so that a
\* DL-DISCONNECT Request routed to a catch-all is still known as one.
\* Returns the next system state, the per-step violation and the transition.
\* An input the state saves is held instead (tid "save"); after the
\* transition, held inputs the new state does not save are replayed
\* (Replay), and their effects follow the transition's own.
InjectCore(S, s, e, p, newIn, newBudget, clearOwed) ==
    LET pre == S.m[s]
        v0 == IF e.ev = "" THEN Viol("MachineError", s, "station " \o s \o " in state " \o pre.st \o " has no arm (direct or catch-all) for the received frame")
              ELSE IF "RejectCoherence" \in StepChecks /\ e.ev \in {"REJ_received", "SREJ_received"} /\ pre.st \in DataStates
                   THEN ReceiverReject(s, pre, e)
              ELSE NoViol
        ran == v0 = NoViol
        hold == SavedIn(pre.st, e.ev)
        c == IF hold THEN [err |-> "", fx |-> <<>>, tid |-> "save", arms |-> {}] ELSE Dispatch(pre, e)
        isReq == (IF p # "" THEN p ELSE e.ev) = "DL_DISCONNECT_request"
        own == IF hold \/ c.err # "" THEN pre ELSE Persist(c)
        a0 == [m |-> own, held |-> IF hold THEN Append(S.held[s], e) ELSE S.held[s],
               fx |-> IF c.err = "" THEN c.fx ELSE <<>>, arms |-> IF c.err = "" THEN c.arms ELSE {}, err |-> c.err,
               lost |-> IF ~hold /\ c.err = "" /\ isReq /\ own.st \notin DisconnectedOrReleasing THEN pre.st \o "/" \o c.tid ELSE "",
               dp |-> IF hold \/ c.err # "" THEN S.dp[s]
                      ELSE IF AnswersDisconnect(c.fx) THEN FALSE ELSE IF isReq THEN TRUE ELSE S.dp[s]]
        \* A held input changes nothing, so nothing can be released after it
        \* (Machine.Dispatch returns at once on a hold).
        rp == IF ran /\ ~hold THEN Replay(a0) ELSE a0
        ok == ran /\ rp.err = ""
        v1 == IF ran /\ rp.err # "" THEN Viol("MachineError", s, "interpreter error at station " \o s \o ": " \o rp.err)
              ELSE IF ok /\ rp.lost # "" /\ "DisconnectKept" \in StepChecks
                   THEN Viol("DisconnectKept", s, "station " \o s \o "'s layer 3 DL_DISCONNECT_request was consumed by " \o rp.lost \o ": the disconnect is lost")
              ELSE v0
        m == IF ran THEN rp.m ELSE pre
        \* With a local busy condition modelled, a station whose own receiver
        \* was busy delivers nothing either (the flow-off delivery check).
        injIn == IF e.ev = "I_received" /\ e.cmd = 1 /\ e.data \in InjLabels /\ e.ns = pre.vr THEN e.data ELSE ""
        r == Route(s, m, IF ok THEN rp.fx ELSE <<>>,
                   [out |-> S.ch[Other(s)], lmq |-> <<>>, cl |-> DlClient(S, s), sub |-> Sub(S, Other(s)),
                    owed |-> S.owed[s] /\ ~clearOwed, deliv |-> S.deliv[s], up |-> S.up[s], conn |-> FALSE,
                    pend |-> S.pend[s], rep |-> S.rep[s], told |-> S.told[s],
                    tell |-> {"DL-ERROR Indication (F)"} \cup (IF e.fe # "" THEN {ErrCode(e.fe)} ELSE {}), v |-> v1,
                    \* The injected payload this dispatch may deliver: its own,
                    \* received in sequence (Stepper: injectedDeliverable).
                    inj |-> injIn],
                   S.off[s] \/ (BusyAt # {} /\ pre.own), 1)
        \* A link (re)establishment zeroes the variables without acknowledging anything.
        reset == e.ev \in {"SABM_received", "SABME_received", "UA_received"} /\ m.vs = 0 /\ m.va = 0 /\ m.vr = 0
        acked == IF ok /\ ~reset THEN S.acked[s] + ((m.va - pre.va) % m.mod) ELSE S.acked[s]
        \* The give-up rule (AcceptGiveUp): progress clears the station's loss
        \* count; a T1 expiry into Disconnected is a give-up, honest (1) when
        \* the losses since the last progress reach the page's retry-loop
        \* attempts, else unjustified (2, sticky).
        loss == IF AcceptGiveUp /\ ok /\ (r.conn \/ acked > S.acked[s]) THEN 0 ELSE S.loss[s]
        gave == IF AcceptGiveUp /\ ok /\ e.ev = "T1_expiry" /\ m.st = "Disconnected"
                THEN Max(S.gave[s], IF loss >= GiveUpThreshold(pre.st, S.t3loop[s]) THEN 1 ELSE 2)
                ELSE S.gave[s]
        \* A Timer Recovery loop entered by T3 lasts until the station leaves
        \* Timer Recovery.
        t3loop == IF ok THEN m.st = "TimerRecovery" /\ (S.t3loop[s] \/ e.ev = "T3_expiry") ELSE S.t3loop[s]
        flowOffNow == ok /\ e.ev = "DL_FLOW_OFF_request"
        flowOnNow == ok /\ e.ev = "DL_FLOW_ON_request"
        \* Keyed on the frame being UI (ftype), not on the event it is
        \* dispatched as, so a page that lost its UI arm is caught.
        uiv == IF ok /\ e.ftype = "UI" /\ UnitDataAt # {} /\ "UnitData" \in StepChecks
               THEN UnitDataCheck(s, pre, e, c.fx) ELSE NoViol
        \* Keyed on the corruption (fe), not on the event it is dispatched as.
        fev == IF ok /\ e.fe # "" /\ "FrameError" \in StepChecks
               THEN FrameErrorCheck(s, pre, e.fe, c.fx) ELSE NoViol
        \* The reset rule (FrameErrors): a station that sends SABM or SABME from
        \* Connected or TimerRecovery has reset the link, honestly (1) only on
        \* the corrupted frame itself, else unjustified (2, sticky). A reset
        \* layer 3 asked for (DL-CONNECT Request) is not the data link's.
        rst == IF FrameErrors # {} /\ ok /\ pre.st \in DataStates /\ e.ev # "DL_CONNECT_request"
                  /\ \E i \in 1..Len(c.fx) : c.fx[i].kind = "frame" /\ c.fx[i].frame.type \in {"SABM", "SABME"}
               THEN Max(S.rs[s], IF e.fe # "" THEN 1 ELSE 2) ELSE S.rs[s]
        \* The injected payload is delivered exactly when the frame is
        \* accepted (V(r) moves past its N(s)) in this dispatch.
        injv == IF ok /\ injIn # "" /\ "Delivery" \in StepChecks /\ (m.vr # pre.vr) # (r.inj = "")
                THEN Viol("Delivery", s, "station " \o s \o " handled the injected I frame '" \o injIn \o "' in sequence, but did not deliver exactly what it accepted")
                ELSE NoViol
        \* The Link Multiplexer runs on what the dispatch handed it; its check
        \* comes after the Data Link's own.
        lr == IF ok /\ LmHere(s) THEN LmHand(S.lm[s], r.lmq) ELSE LmRun(S.lm[s], <<>>)
        lmv == IF ok /\ LmHere(s) THEN LmViolOf(lr, s) ELSE NoViol
        v2 == IF r.v # NoViol THEN r.v
              ELSE IF injv # NoViol THEN injv
              ELSE IF uiv # NoViol THEN uiv
              ELSE IF fev # NoViol THEN fev
              ELSE IF flowOffNow /\ "BusyTracksFlow" \in StepChecks /\ ~m.own
                   THEN Viol("BusyTracksFlow", s, "station " \o s \o " took " \o c.tid \o " on DL_FLOW_OFF_request but its own-receiver-busy condition is still clear")
              ELSE IF flowOnNow /\ "BusyTracksFlow" \in StepChecks /\ m.own
                   THEN Viol("BusyTracksFlow", s, "station " \o s \o " took " \o c.tid \o " on DL_FLOW_ON_request but its own-receiver-busy condition is still set")
              ELSE IF lmv # NoViol THEN lmv
              ELSE IF ok /\ LmHere(s) THEN LmMdlConfirmed(S.mdl[s], s, lr)
              ELSE NoViol
        lmOk == ok /\ LmHere(s)
        S3 ==        [S EXCEPT !.m[s] = m, !.held[s] = IF ok THEN rp.held ELSE @, !.dp[s] = IF ok THEN rp.dp ELSE @,
                           !.ch[s] = newIn, !.ch[Other(s)] = IF lmOk THEN r.out \o LmOwnOut(S, s, lr) ELSE r.out, !.owed[s] = r.owed \/ (lmOk /\ DlClient(S, s) \in lr.owed),
                           !.lm[s] = IF lmOk THEN lr.lm ELSE @,
                           !.budget = newBudget, !.deliv[s] = r.deliv, !.acked[s] = acked, !.up[s] = r.up, !.pend[s] = r.pend, !.rep[s] = r.rep,
                           !.loss[s] = loss, !.gave[s] = gave, !.t3loop[s] = t3loop,
                           !.rs[s] = rst, !.told[s] = IF FrameErrors = {} THEN 0 ELSE r.told,
                           !.off[s] = IF flowOffNow THEN TRUE ELSE IF flowOnNow THEN FALSE ELSE @,
                           !.rounds[s] = IF flowOnNow THEN @ + 1 ELSE @]
    IN  [sys |-> IF lmOk THEN LmSpill(S3, s, lr) ELSE S3,
         viol |-> v2,
         tid |-> IF ok THEN c.tid ELSE "",
         arms |-> IF ok THEN rp.arms \cup (IF lmOk THEN LmArmSet(lr) ELSE {}) ELSE {}]


(***************************************************************************)
(* The v2.0 stub peer as station B (V20Peer.cs, pinned semantic 10)        *)
(***************************************************************************)

StubReceive(S, f, newIn, newBudget) ==
    LET up == S.stub.up
        dm1 == Frm("DM", FALSE, TRUE, None, None, "")
        say(u, frames, rule) == [up |-> u, out |-> frames, rule |-> rule, err |-> ""]
        r == IF ~f.cmd THEN say(up, <<>>, "v20:response_ignored")
             ELSE CASE f.type = "SABME" ->
                          IF S.stub.kind = "v20-dm" THEN say(up, <<dm1>>, "v20:sabme_is_not_sabm_dm_f1")
                          ELSE say(up, <<Frm("FRMR", FALSE, f.pf, None, None, "")>>, "v20:sabme_unknown_control_field_frmr")
                    [] f.type = "SABM" -> say(TRUE, <<Frm("UA", FALSE, f.pf, None, None, "")>>, "v20:sabm_accepted_ua")
                    [] f.type = "DISC" ->
                          IF up THEN say(FALSE, <<Frm("UA", FALSE, f.pf, None, None, "")>>, "v20:disc_ua")
                          ELSE say(up, <<dm1>>, "v20:disc_while_disconnected_dm_f1")
                    [] f.type = "UI" -> say(up, <<>>, "v20:ui_ignored")
                    [] f.type = "I" -> [up |-> up, out |-> <<>>, rule |-> "", err |-> "the v2.0 stub peer has no data phase: it received an I frame"]
                    [] f.type \in {"RR", "RNR", "REJ"} ->
                          IF ~up THEN say(up, <<dm1>>, "v20:command_while_disconnected_dm_f1")
                          ELSE IF f.pf THEN say(up, <<Frm("RR", FALSE, TRUE, 0, None, "")>>, "v20:poll_answered_rr_f1")
                          ELSE say(up, <<>>, "v20:supervisory_p0_ignored")
                    [] OTHER ->
                          IF up THEN say(up, <<Frm("FRMR", FALSE, f.pf, None, None, "")>>, "v20:unknown_control_field_frmr")
                          ELSE say(up, <<dm1>>, "v20:command_while_disconnected_dm_f1")
    IN  [sys |-> [S EXCEPT !.stub.up = r.up, !.ch["B"] = newIn, !.ch["A"] = @ \o r.out, !.budget = newBudget],
         viol |-> IF r.err # "" THEN Viol("MachineError", "B", "v2.0 stub peer at station B: " \o r.err) ELSE NoViol,
         tid |-> r.rule,
         arms |-> {}]

(***************************************************************************)
(* The Management Data Link, coupled (Stepper.Mdl.cs)                      *)
(***************************************************************************)


MdlErrorPrims == {"MDL_ERROR_indicate_A", "MDL_ERROR_indicate_B", "MDL_ERROR_indicate_C", "MDL_ERROR_indicate_D", "MDL_ERROR_indicate_E"}
MdlArm(a) == "mdl>" \o a

\* figc5.2's FRMR arm that rejects an XID: Set Segmentor Off, Set Version 2.0
\* Defaults, MDL-ERROR (E).
FrmrLegId == "t05_frmr_response_received_yes"

\* A station's capabilities: every field requested and every value
\* acceptable except the third reject mode, with the row's overrides.
MdlCaps(s) ==
    LET on == IF s = "A" THEN MdlCapOnA ELSE MdlCapOnB
        off == IF s = "A" THEN MdlCapOffA ELSE MdlCapOffB
    IN  [a \in MDL!CapAtoms |-> IF a \in on THEN TRUE ELSE IF a \in off THEN FALSE ELSE a # "SREJ_or_REJ_acceptable"]

\* The link's reject mode as the MDL names it, from a Data Link's SREJ flag
\* (ManagementDataLinkMachine.SetLinkValues): the third mode is kept while
\* SREJ is on.
RejOf(srej, rej) == IF ~srej THEN "implicit" ELSE IF rej = "srej/rej" THEN "srej/rej" ELSE "srej"

\* Before each dispatch the MDL takes the link's modulus and reject mode from
\* its Data Link.
Synced(mm, dl) == [mm EXCEPT !.v.mod = dl.mod, !.v.rej = RejOf(dl.srej, @)]

\* The window and retry limit a Data Link runs for an MDL transmit view.
KOf(v) == IF v = MDL!LowValue THEN 1 ELSE K
N2Of(v) == IF v = MDL!LowValue THEN 1 ELSE N2

\* What SettingsFixed compares; <<>> is none.
Settings(m) == <<m.mod, m.srej, m.k, m.n2>>

\* An XID frame on the Data Link's channel carries its fields as one number in
\* N(r) (XidCode.cs).
CopCode(c) == CASE c = "half" -> 1 [] c = "full" -> 2 [] OTHER -> 0
OfCode(o) == IF ~o.p THEN 0 ELSE 1 + MDL!B2I(o.m) + 2 * MDL!B2I(o.sr) + 4 * MDL!B2I(o.s)
XidCode(f) == CopCode(f.cop) + 3 * OfCode(f.of) + 27 * f.n1 + 162 * f.k + 972 * f.n2 + 5832 * f.t1
XidDecode(n) ==
    LET o == (n \div 3) % 9
    IN  [cop |-> CASE n % 3 = 1 -> "half" [] n % 3 = 2 -> "full" [] OTHER -> "",
         of |-> IF o = 0 THEN MDL!NoOf
                ELSE [p |-> TRUE, m |-> (o - 1) % 2 = 1, sr |-> ((o - 1) \div 2) % 2 = 1, s |-> ((o - 1) \div 4) % 2 = 1],
         n1 |-> (n \div 27) % 6, k |-> (n \div 162) % 6, n2 |-> (n \div 972) % 6, t1 |-> n \div 5832]

\* The Data Link frame that carries an MDL frame (XidCode.ToFrame).
ToDlFrame(fr) ==
    IF fr.type = "FRMR" THEN Frm("FRMR", FALSE, fr.pf, None, None, IF fr.rej THEN "xid" ELSE "")
    ELSE Frm("XID", fr.cmd, fr.pf, XidCode(fr.f), None, "")

RECURSIVE MdlFrames(_)
MdlFrames(fx) == IF fx = <<>> THEN <<>> ELSE (IF Head(fx).kind = "frame" THEN <<ToDlFrame(Head(fx).frame)>> ELSE <<>>) \o MdlFrames(Tail(fx))
MdlRetx(fx) == Cardinality({i \in 1..Len(fx) : fx[i].kind = "frame" /\ fx[i].re})
MdlFirstError(fx) ==
    LET errs == {i \in 1..Len(fx) : fx[i].kind = "up" /\ fx[i].prim \in MdlErrorPrims}
    IN  IF errs = {} THEN "" ELSE fx[CHOOSE i \in errs : \A j \in errs : i <= j].prim
MdlConfirms(fx) == \E i \in 1..Len(fx) : fx[i].kind = "up" /\ fx[i].prim = "MDL_NEGOTIATE_confirm"
MdlAnswers(fx) == \E i \in 1..Len(fx) : fx[i].kind = "up" /\ fx[i].prim \in MdlErrorPrims \cup {"MDL_NEGOTIATE_confirm"}
SendsResponse(fx) == \E i \in 1..Len(fx) : fx[i].kind = "frame" /\ ~fx[i].frame.cmd
MdlParams == {"N1", "k", "N2", "T1"}
MdlTx(v, p) == CASE p = "N1" -> v.txn1 [] p = "k" -> v.txk [] p = "N2" -> v.txn2 [] OTHER -> v.txt1
MdlRx(v, p) == CASE p = "N1" -> v.rxn1 [] p = "k" -> v.rxk [] p = "N2" -> v.rxn2 [] OTHER -> v.rxt1

\* MdlExplorer.Disagreement and MdlExplorer.Unasked.
MdlDisagreement(x, y) ==
    CASE x.dup # y.dup -> "duplex differs"
      [] x.mod # y.mod -> "modulus differs"
      [] x.rej # y.rej -> "reject mode differs"
      [] \E p \in MdlParams : MdlTx(x, p) > MdlRx(y, p) \/ MdlTx(y, p) > MdlRx(x, p) -> "a parameter exceeds the limit the other end stated"
      [] OTHER -> ""
MdlUnasked(f, b, a) ==
    CASE f.cop = "" /\ a.dup # b.dup -> "duplex"
      [] ~f.of.p /\ (a.mod # b.mod \/ a.rej # b.rej) -> "modulus or reject mode"
      [] f.n1 = 0 /\ (a.txn1 # b.txn1 \/ a.rxn1 # b.rxn1) -> "N1"
      [] f.k = 0 /\ (a.txk # b.txk \/ a.rxk # b.rxk) -> "k"
      [] f.n2 = 0 /\ (a.txn2 # b.txn2 \/ a.rxn2 # b.rxn2) -> "N2"
      [] f.t1 = 0 /\ (a.txt1 # b.txt1 \/ a.rxt1 # b.rxt1) -> "T1"
      [] OTHER -> ""

\* Agreement over what each Data Link runs (Stepper.CoupledDisagreement):
\* the views with each station's modulus and reject mode from its own Data
\* Link, and each Data Link's k and N2 those its MDL's transmit views give.
CoupledDisagreement(S, s) ==
    LET p == Other(s)
        Run(v, dl) == [v EXCEPT !.mod = dl.mod, !.rej = RejOf(dl.srej, v.rej)]
        x == Run(S.mdl[s].v, S.m[s])
        y == Run(S.mdl[p].v, S.m[p])
        d == MdlDisagreement(x, y)
        KN(st) == S.m[st].k # KOf(S.mdl[st].v.txk) \/ S.m[st].n2 # N2Of(S.mdl[st].v.txn2)
    IN  IF StubB /\ p = "B" THEN ""
        ELSE IF d # "" THEN d
        ELSE IF KN(s) THEN s \o "'s Data Link runs a k or N2 its MDL did not agree"
        ELSE IF KN(p) THEN p \o "'s Data Link runs a k or N2 its MDL did not agree"
        ELSE ""

\* The MDL's XID frames as LM-DATA Requests of its client.
MdlLmPrims(fs) == [i \in 1..Len(fs) |-> LmPrim("LM_DATA_request", fs[i], LmMdl)]

MR(S, v, tid, arms, moved, ans) == [sys |-> S, viol |-> v, tid |-> tid, arms |-> arms, moved |-> moved, ans |-> ans]

MdlOn(c) == c \in MdlChecks

\* One input at station s's MDL (Stepper.MdlProcess): saved, undrawn, or one
\* transition, its values applied to the Data Link, and its checks in order.
MdlCore(S, s, e) ==
    LET mm == S.mdl[s]
        dl == S.m[s]
    IN  IF MDL!SavedIn(mm.st, e.ev) THEN MR([S EXCEPT !.mheld[s] = Append(@, e)], NoViol, "save", {}, FALSE, FALSE)
        ELSE IF ~MDL!Handles(mm.st, e.ev) THEN
            IF ~MdlUndrawnIgnore THEN MR(S, Viol("UndrawnInput", s, "undrawn input: MDL " \o mm.st \o " has no arm for " \o e.ev), "undrawn", {}, FALSE, FALSE)
            ELSE LET ig == MDL!Ignore(mm, e)
                 IN  IF ig.err # "" THEN MR(S, Viol("MachineError", s, ig.err), "undrawn-ignored", {}, FALSE, FALSE)
                     ELSE MR([S EXCEPT !.mdl[s] = MDL!Persist(ig)],
                             IF MdlOn("XidLost") /\ e.ev \in {"XID_command_received", "XID_response_received"}
                             THEN Viol("XidLost", s, "XID frame lost: MDL " \o mm.st \o " has no arm for " \o e.ev) ELSE NoViol,
                             "undrawn-ignored", {}, FALSE, FALSE)
        ELSE LET m0 == Synced(mm, dl)
                 c == MDL!Dispatch(m0, e)
             IN  IF c.err # "" THEN MR(S, Viol("MachineError", s, "MDL at station " \o s \o ": " \o c.err), "", {}, FALSE, FALSE)
                 ELSE LET m1 == MDL!Persist(c)
                          b == m0.v
                          a == m1.v
                          dl1 == [dl EXCEPT !.mod = IF a.mod # b.mod THEN a.mod ELSE @,
                                            !.srej = IF a.rej # b.rej THEN a.rej # "implicit" ELSE @,
                                            !.k = IF a.txk # b.txk THEN KOf(a.txk) ELSE @,
                                            !.n2 = IF a.txn2 # b.txn2 THEN N2Of(a.txn2) ELSE @,
                                            !.v22 = IF mm.st = "Negotiating" /\ c.tid = FrmrLegId THEN FALSE ELSE @]
                          opens == e.ev = "MDL_NEGOTIATE_request"
                          tries == (IF opens THEN 0 ELSE S.mtries[s]) + MdlRetx(c.fx)
                          exp == (IF opens THEN 0 ELSE S.mexp[s]) + (IF e.ev = "TM201_expiry" THEN 1 ELSE 0)
                          ans == MdlAnswers(c.fx)
                          conf == MdlConfirms(c.fx)
                          \* With the LM the MDL is one of its clients: its XID frames
                          \* wait in mlq as LM-DATA Requests until MdlStep hands them in.
                          Sx == [S EXCEPT !.mdl[s] = m1, !.m[s] = dl1, !.ch[Other(s)] = IF LmHere(s) THEN @ ELSE @ \o MdlFrames(c.fx),
                                          !.mlq = IF LmHere(s) THEN @ \o MdlLmPrims(MdlFrames(c.fx)) ELSE @,
                                          !.mtries[s] = tries, !.mexp[s] = exp, !.mpend[s] = opens \/ (~ans /\ @),
                                          !.agreed[s] = IF conf \/ SendsResponse(c.fx) THEN Settings(dl1) ELSE @]
                          err == MdlFirstError(c.fx)
                          un == IF e.hasf /\ e.ev \in {"XID_command_received", "XID_response_received"} THEN MdlUnasked(e.f, b, a) ELSE ""
                          dis == IF conf THEN CoupledDisagreement(Sx, s) ELSE ""
                          v == CASE MdlOn("NoMdlError") /\ err # "" -> Viol("NoMdlError", s, err \o " on " \o e.ev)
                                 [] MdlOn("Termination") /\ tries > NM201 -> Viol("Termination", s, ToString(tries) \o " retransmissions in one Negotiating episode")
                                 [] MdlOn("Termination") /\ exp > NM201 + 1 -> Viol("Termination", s, ToString(exp) \o " TM201 expiries in one Negotiating episode")
                                 [] MdlOn("Agreement") /\ \E p \in c.refused : MdlTx(a, p) # MDL!DefaultValue -> Viol("Agreement", s, "a refused parameter is not at its default")
                                 [] MdlOn("Agreement") /\ dis # "" -> Viol("Agreement", s, "MDL-NEGOTIATE Confirm, but " \o dis)
                                 [] MdlOn("KeepUnasked") /\ un # "" -> Viol("KeepUnasked", s, un \o " changed on " \o e.ev)
                                 [] MdlOn("ThirdRejectMode") /\ a.rej = "srej/rej" /\ b.rej # "srej/rej" -> Viol("ThirdRejectMode", s, "selective reject-reject selected")
                                 [] OTHER -> NoViol
                      IN  MR(Sx, v, c.tid, {MdlArm(x) : x \in c.arms}, TRUE, ans)

\* After a transition, each held input the new state does not save is
\* consumed next, as a fresh one, until the state saves every one still held.
RECURSIVE MdlRelease(_, _, _)
MdlRelease(r, s, n) ==
    LET i == MDL!ReleaseIndex(r.sys.mdl[s].st, r.sys.mheld[s])
    IN  IF n = 0 \/ i = 0 \/ r.viol # NoViol THEN r
        ELSE LET p == MdlCore([r.sys EXCEPT !.mheld[s] = MDL!Unheld(@, i)], s, r.sys.mheld[s][i])
             IN  MdlRelease(MR(p.sys, p.viol, r.tid, r.arms \cup p.arms, TRUE, r.ans \/ p.ans), s, n - 1)

\* One input at station s's MDL with newIn its incoming channel (Stepper.MdlStep);
\* under before-sabme an answer to A's request then hands A's DL-CONNECT
\* Request to its Data Link.
\* With the LM, the MDL's XID frames then go to it, in order, after the MDL's
\* own work; the LM's check comes after the MDL's.
MdlStep(S, s, e, newIn, newBudget) ==
    LET Sin == [S EXCEPT !.ch[s] = newIn, !.budget = newBudget]
        r0 == MdlCore(Sin, s, e)
        r == IF r0.viol # NoViol \/ ~r0.moved THEN r0 ELSE MdlRelease(r0, s, Len(r0.sys.mheld[s]) + 1)
        tid == IF r.tid = "" THEN "" ELSE MdlArm(r.tid)
        q == r.sys.mlq
        useLm == LmHere(s) /\ q # <<>>
        lr == LmHand(r.sys.lm[s], q)
        R1 == IF useLm
              THEN LmSpill([r.sys EXCEPT !.lm[s] = lr.lm, !.ch[Other(s)] = @ \o LmOwnOut(r.sys, s, lr),
                                         !.owed[s] = @ \/ DlClient(r.sys, s) \in lr.owed, !.mlq = <<>>], s, lr)
              ELSE [r.sys EXCEPT !.mlq = <<>>]
        v1 == IF r.viol # NoViol THEN r.viol
              ELSE IF useLm /\ LmViolOf(lr, s) # NoViol THEN LmViolOf(lr, s)
              ELSE IF useLm THEN LmMdlConfirmed(R1.mdl[s], s, lr)
              ELSE NoViol
        arms == r.arms \cup (IF useLm THEN LmArmSet(lr) ELSE {})
    IN  IF v1 = NoViol /\ s = "A" /\ R1.cwait /\ r.ans
        THEN LET W == [R1 EXCEPT !.cwait = FALSE]
                 c == InjectCore(W, "A", Event(UpperEvent(W.m["A"], "DL_CONNECT_request")), "", W.ch["A"], W.budget, FALSE)
             IN  [sys |-> c.sys, viol |-> c.viol, tid |-> tid, arms |-> arms \cup c.arms]
        ELSE [sys |-> R1, viol |-> v1, tid |-> tid, arms |-> arms]

\* B answers an XID frame itself (PeerXid): FRMR rejecting it, DM F = 1, or
\* nothing; a response draws nothing (Stepper.PeerAnswer).
PeerAnswer(S, f, newIn, newBudget) ==
    LET ans == IF ~f.cmd THEN <<>>
               ELSE CASE PeerXid = "frmr" -> <<Frm("FRMR", FALSE, f.pf, None, None, "xid")>>
                      [] PeerXid = "dm" -> <<Frm("DM", FALSE, TRUE, None, None, "")>>
                      [] OTHER -> <<>>
    IN  [sys |-> [S EXCEPT !.ch["B"] = newIn, !.ch["A"] = @ \o ans, !.budget = newBudget],
         viol |-> NoViol,
         tid |-> "peer-xid:" \o (IF ~f.cmd THEN "response_ignored" ELSE CASE PeerXid = "frmr" -> "frmr" [] PeerXid = "dm" -> "dm_f1" [] OTHER -> "ignored"),
         arms |-> {}]

\* The Data Link rows that issue MDL-NEGOTIATE Request (figc4.6's UA arms).
NegotiateArms ==
    UNION { UNION { { st \o "/" \o Pages[st][ev][i].id :
                      i \in {j \in 1..Len(Pages[st][ev]) :
                             \E x \in 1..Len(Pages[st][ev][j].actions) : Pages[st][ev][j].actions[x].verb = "MDL-NEGOTIATE Request"} }
                    : ev \in DOMAIN Pages[st] }
            : st \in DOMAIN Pages }

\* A Data Link dispatch (InjectCore); as drawn (after-ua), a UA arm that goes
\* to Connected then asks the MDL to negotiate, after the arm's own effects.
InjectAs(S, s, e, p, newIn, newBudget, clearOwed) ==
    LET r == InjectCore(S, s, e, p, newIn, newBudget, clearOwed)
    IN  IF r.viol = NoViol /\ Coupled /\ MdlTiming = "after-ua" /\ Table(s) /\ r.arms \cap NegotiateArms # {}
        THEN LET q == MdlStep(r.sys, s, MDL!Ev("MDL_NEGOTIATE_request"), r.sys.ch[s], r.sys.budget)
             IN  [sys |-> q.sys, viol |-> q.viol, tid |-> r.tid, arms |-> r.arms \cup q.arms]
        ELSE r

Inject(S, s, e, newIn, newBudget, clearOwed) == InjectAs(S, s, e, "", newIn, newBudget, clearOwed)

\* As drawn (ax25spec#160): an XID frame handed to the Data Link never reaches
\* the MDL, whatever the Data Link does with it.
XidToDl(f, s, r) ==
    IF Coupled /\ f.type = "XID" /\ MdlOn("XidLost")
    THEN [r EXCEPT !.viol = Viol("XidLost", s, "XID frame lost: station " \o s \o "'s Data Link took it")]
    ELSE r

\* A frame received at s (Stepper.RouteToMdl, then the stub or the Data Link).
Receive(S, s, f, newIn, newBudget) ==
    IF Coupled /\ f.type = "XID" /\ s = "B" /\ PeerXid # "mdl" THEN PeerAnswer(S, f, newIn, newBudget)
    ELSE IF ~Table(s) THEN StubReceive(S, f, newIn, newBudget)
    ELSE IF Coupled /\ XidRouting = "demux" /\ f.type = "XID"
         THEN MdlStep(S, s, [ev |-> IF f.cmd THEN "XID_command_received" ELSE "XID_response_received",
                             pf |-> IF f.pf THEN 1 ELSE 0, hasf |-> TRUE, f |-> XidDecode(f.nr), rej |-> -1], newIn, newBudget)
    ELSE IF Coupled /\ XidRouting = "demux" /\ f.type = "FRMR" /\ f.data = "xid"
         THEN MdlStep(S, s, [ev |-> "FRMR_response_received", pf |-> IF f.pf THEN 1 ELSE 0, hasf |-> TRUE, f |-> MDL!NoFields, rej |-> 1], newIn, newBudget)
    ELSE XidToDl(f, s, Inject(S, s, FrameInput(S.m[s], f, s), newIn, newBudget, FALSE))

(***************************************************************************)
(* Seed (Stepper.Seed)                                                     *)
(***************************************************************************)

SeedMachine(s) ==
    LET st == IF Seed = "connected" THEN "Connected" ELSE "Disconnected"
    IN  [NewMachine(st) EXCEPT !.mod = IF (Mod128A /\ s = "A") \/ (Mod128B /\ s = "B") THEN 128 ELSE 8, !.k = K, !.n2 = N2,
                                !.srej = Srej, !.v22 = Srej, !.t3 = IF st = "Connected" THEN "running" ELSE "stopped"]

\* figc4.6's own entry state, as the golden trace frmr-fallback-downgrades-to-sabm
\* seeds it, plus the SABME that put A there, still on the air.
AwaitingV22A ==
    [NewMachine("AwaitingV22Connection") EXCEPT !.mod = 128, !.k = K, !.n2 = N2, !.v22 = TRUE, !.srej = Srej,
                                                !.rc = 1, !.l3 = TRUE, !.t1 = "running"]

S0 ==
    [m |-> [s \in Stations |-> SeedMachine(s)], ch |-> [s \in Stations |-> <<>>],
     owed |-> [s \in Stations |-> FALSE], budget |-> 0,
     deliv |-> [s \in Stations |-> 0], acked |-> [s \in Stations |-> 0],
     off |-> [s \in Stations |-> FALSE], rounds |-> [s \in Stations |-> 0],
     up |-> [s \in Stations |-> FALSE], offered |-> [s \in Stations |-> 0],
     rel |-> [s \in Stations |-> FALSE],
     loss |-> [s \in Stations |-> 0], gave |-> [s \in Stations |-> 0], heard |-> [s \in Stations |-> FALSE],
     rcn |-> [s \in Stations |-> FALSE], pend |-> [s \in Stations |-> FALSE], rep |-> [s \in Stations |-> 0],
     busy |-> [s \in Stations |-> FALSE], t3loop |-> [s \in Stations |-> FALSE], hb |-> [s \in Stations |-> FALSE],
     uis |-> [s \in Stations |-> FALSE], uid |-> [s \in Stations |-> FALSE],
     rs |-> [s \in Stations |-> 0], told |-> [s \in Stations |-> 0], inj |-> [s \in Stations |-> 0],
     held |-> [s \in Stations |-> <<>>], ab |-> [s \in Stations |-> FALSE], dp |-> [s \in Stations |-> FALSE],
     stub |-> [kind |-> Peer, up |-> FALSE],
     \* The coupled MDL (Stepper.WithMdl): Ready, its views from the seeded
     \* Data Link. Constant without a coupling.
     mdl |-> [s \in Stations |-> Synced(MDL!NewStation(MDL!OwnValue(s, s \in MdlLowAt), MdlCaps(s), MDL!V22), SeedMachine(s))],
     mheld |-> [s \in Stations |-> <<>>], mtries |-> [s \in Stations |-> 0], mexp |-> [s \in Stations |-> 0],
     mpend |-> [s \in Stations |-> FALSE], cwait |-> FALSE, agreed |-> [s \in Stations |-> <<>>],
     \* The Link Multiplexer (Stepper.WithLm): Idle, the channel free. Constant without one.
     lm |-> [s \in Stations |-> LmNew],
     \* Which link this record is (1, or 2 for the second link at A), within a
     \* step only the frames and confirm A's LM gave the other link (spf,
     \* spo) and the MDL's frames waiting for the LM (mlq), and the second
     \* link's own record ("none" without one). Constant in a one-link row.
     lk |-> 1, spf |-> <<>>, spo |-> FALSE, mlq |-> <<>>, l2 |-> "none"]

Seeded(r) == IF r.viol = NoViol THEN r.sys ELSE Assert(FALSE, "seeding failed: " \o r.viol.msg)

S1 ==
    \* Negotiation before SABME: A's layer 3 asks its MDL first.
    IF Seed = "disconnected" /\ Coupled /\ MdlTiming = "before-sabme"
    THEN Seeded(MdlStep([S0 EXCEPT !.cwait = TRUE], "A", MDL!Ev("MDL_NEGOTIATE_request"), S0.ch["A"], S0.budget))
    ELSE
    CASE Seed = "disconnected" -> Seeded(Inject(S0, "A", Event(UpperEvent(S0.m["A"], "DL_CONNECT_request")), <<>>, 0, FALSE))
      [] Seed = "awaiting-v22" -> [S0 EXCEPT !.m["A"] = AwaitingV22A, !.ch["B"] = <<Frm("SABME", TRUE, TRUE, None, None, "")>>]
      [] OTHER -> S0

\* All data is submitted up front: one DL_DATA_request per label, A first.
\* With DataAfterConfirm nothing is: layer 3 submits by SubmitData moves.
RECURSIVE Submit(_, _, _)
Submit(S, s, i) ==
    IF i > SeedFramesL(S, s) THEN S
    ELSE Submit(Seeded(Inject(S, s, [Event(UpperEvent(S.m[s], "DL_DATA_request")) EXCEPT !.data = Sub(S, s)[i]], S.ch[s], S.budget, FALSE)), s, i + 1)

\* With DataBeforeConfirm, A's layer 3 treats the link as usable as soon as it
\* has asked for it.
SeedOne == [IF DataAfterConfirm THEN S1 ELSE Submit(Submit(S1, "A", 1), "B", 1)
            EXCEPT !.budget = Budget, !.acked = [s \in Stations |-> 0],
                   !.up = [s \in Stations |-> @[s] \/ (s = "A" /\ DataAfterConfirm /\ DataBeforeConfirm)]]

(***************************************************************************)
(* Two links at station A (Stepper.Link2.cs)                               *)
(***************************************************************************)

Links == IF Link2On THEN {1, 2} ELSE {1}

\* The second link as its moves see it: its record with A's LM and the shared
\* fault budget put in (Stepper.View2).
\* Without a second link it is the first link's own record, so that an
\* expression TLC evaluates on both sides of a disjunction (its liveness
\* checking splits them) never reaches into the "none" placeholder.
View2(S) == IF Link2On THEN [S.l2 EXCEPT !.lm["A"] = S.lm["A"], !.budget = S.budget] ELSE S

\* After a step of the first link: what A's LM gave the second link's Data
\* Link goes to it (Stepper.AfterFirst).
AfterFirst(R) ==
    IF R.spf = <<>> /\ ~R.spo THEN R
    ELSE [R EXCEPT !.l2 = [@ EXCEPT !.ch["B"] = @ \o R.spf, !.owed["A"] = @ \/ R.spo], !.spf = <<>>, !.spo = FALSE]

\* After a step of the second link, on View2: A's LM and the budget back into
\* the first link's record, what A's LM gave the first link's Data Link to
\* it, the rest stored as the second link (Stepper.AfterSecond).
AfterSecond(S, V) ==
    [S EXCEPT !.lm["A"] = V.lm["A"], !.budget = V.budget, !.ch["B"] = @ \o V.spf, !.owed["A"] = @ \/ V.spo,
              !.l2 = [V EXCEPT !.lm["A"] = LmNew, !.budget = 0, !.spf = <<>>, !.spo = FALSE]]

\* The second link's seed, on A's LM as the first link's seed left it.
SeedTwo(first) ==
    LET Z == [S0 EXCEPT !.lk = 2, !.lm["A"] = first.lm["A"]]
        Z1 == IF Seed = "disconnected" THEN Seeded(Inject(Z, "A", Event(UpperEvent(Z.m["A"], "DL_CONNECT_request")), <<>>, 0, FALSE)) ELSE Z
    IN  [Submit(Submit(Z1, "A", 1), "B", 1) EXCEPT !.budget = first.budget, !.acked = [s \in Stations |-> 0]]

SeedState == IF Link2On THEN AfterSecond(SeedOne, SeedTwo(SeedOne)) ELSE SeedOne

(***************************************************************************)
(* The give-up rule's settled state (Stepper.GiveUpSettled)                *)
(***************************************************************************)

AtRest(st) == st = "Connected" \/ (TimerRecoveryQuiescent /\ st = "TimerRecovery")

\* With T3Moves, the keepalive rule (Stepper.KeepsAlive): at rest a Connected
\* station has T1 or T3 running.
KeepsAlive(m) == ~T3Moves \/ m.st # "Connected" \/ m.t1 = "running" \/ m.t3 = "running"

\* At rest each table-driven station's last link report to its layer 3
\* (rep: 0 none, 1 up, 2 down) matches its state (Stepper.ReportsMatch).
ReportsMatch(S) ==
    LET Match(r, st) == (r = 1 => st \in DataStates) /\ (r = 2 => st = "Disconnected")
    IN  Match(S.rep["A"], S.m["A"].st) /\ (StubB \/ Match(S.rep["B"], S.m["B"].st))

\* The give-up rule's settled state, data aside (Stepper.GiveUpSettled): some
\* station gave up honestly and none without justification, each table-driven
\* station Disconnected or at rest as plain quiescence has it and deaf to its
\* peer since the peer gave up (the stub always is), nothing in flight, nothing
\* owed.
GiveUpSettled(S) ==
    \* With T3Moves no station still up is settled: its T3 finds the peer gone.
    LET Settled(m, heard) == m.st = "Disconnected" \/ (~T3Moves /\ ~heard /\ AtRest(m.st) /\ m.q = <<>> /\ m.vs = m.va)
    IN  /\ (S.gave["A"] = 1 \/ S.gave["B"] = 1)
        /\ S.gave["A"] # 2 /\ S.gave["B"] # 2
        /\ ~S.pend["A"] /\ ~S.pend["B"] /\ ~S.dp["A"] /\ ~S.dp["B"]
        /\ ReportsMatch(S)
        /\ Settled(S.m["A"], S.heard["A"]) /\ (StubB \/ Settled(S.m["B"], S.heard["B"]))
        /\ S.ch["A"] = <<>> /\ S.ch["B"] = <<>>
        /\ ~S.owed["A"] /\ ~S.owed["B"]

AllDelivered(S) == S.deliv["B"] = Len(Sub(S, "A")) /\ S.deliv["A"] = Len(Sub(S, "B"))

\* A settled honest give-up that lost data (Stepper.IsGiveUpLoss): not rest, so
\* a deadlock there is reported as the loss it is (see last.lossy).
GiveUpLoss(S) == AcceptGiveUp /\ GiveUpSettled(S) /\ ~AllDelivered(S)

(***************************************************************************)
(* The reset rule's settled loss (Stepper.IsResetLoss)                     *)
(***************************************************************************)

\* At rest every UI datagram was sent and then reached its peer or was
\* dropped (Stepper.UnitDataAccounted).
UiAccounted(S) == \A s \in UnitDataAt : S.uis[s] /\ S.uid[s]

\* Plain quiescence, everything but the delivery count (Stepper.PlainRest).
PlainRest(S) ==
    LET a == S.m["A"]
        b == S.m["B"]
    IN  \* A station that abandoned its connect rests as a released one; a v2.0
        \* stub as B is then at rest once it is disconnected.
        /\ IF ReleaseAt # {} \/ S.ab["A"] \/ S.ab["B"]
           THEN /\ S.rel["A"] \/ S.rel["B"] \/ S.ab["A"] \/ S.ab["B"]
                /\ a.st = "Disconnected" /\ b.st = "Disconnected" /\ ~(StubB /\ S.stub.up)
                /\ a.q = <<>> /\ b.q = <<>> /\ ~S.owed["A"] /\ ~S.owed["B"]
           ELSE /\ AtRest(a.st) /\ a.q = <<>> /\ a.vs = a.va /\ ~S.owed["A"] /\ KeepsAlive(a)
                /\ IF StubB THEN S.stub.up ELSE AtRest(b.st) /\ b.q = <<>> /\ b.vs = b.va /\ ~S.owed["B"] /\ KeepsAlive(b)
        /\ S.ch["A"] = <<>> /\ S.ch["B"] = <<>>

\* With FrameErrors: a settled honest reset that lost data, the layer 3 of
\* every station whose data was lost told (a DL-ERROR, then a DL-CONNECT
\* confirm or indication: told = 2). Not rest; a deadlock there is reported
\* as the loss it is (see last.lossy).
ResetLoss(S) ==
    /\ FrameErrors # {} /\ ~AllDelivered(S)
    /\ \E s \in Stations : S.rs[s] = 1
    /\ \A s \in Stations : S.rs[s] # 2
    /\ ~S.pend["A"] /\ ~S.pend["B"] /\ ~S.dp["A"] /\ ~S.dp["B"] /\ ReportsMatch(S) /\ UiAccounted(S)
    /\ S.deliv["B"] < Len(Sub(S, "A")) => S.told["A"] = 2
    /\ S.deliv["A"] < Len(Sub(S, "B")) => S.told["B"] = 2
    /\ PlainRest(S)

(***************************************************************************)
(* Moves (Stepper.EnabledMoves / Apply)                                    *)
(***************************************************************************)

\* After every step with the MDL coupled (Stepper.CoupledChecks): a link
\* that ends forgets what its last exchange left it running; then
\* ModulusFixed (property 5), Agreement over the life of the link, and
\* SettingsFixed (property 6), each at A then B.
CoupledChecks(r, move, s, f) ==
    LET sts == IF StubB THEN {"A"} ELSE Stations
        S2 == [r.sys EXCEPT !.agreed = [x \in Stations |->
                  IF x \in sts /\ r.sys.agreed[x] # <<>> /\ sys.m[x].st # "Disconnected" /\ r.sys.m[x].st = "Disconnected" THEN <<>> ELSE r.sys.agreed[x]]]
        MF(x) == /\ x \in sts /\ sys.m[x].st \in DataStates /\ S2.m[x].st \in DataStates /\ sys.m[x].mod # S2.m[x].mod
                 /\ ~(x = s /\ move \in {"deliver", "duplicate"} /\ f.type \in {"SABM", "SABME"})
        \* Stepper.LinkDisagreement: some end completed an exchange, both MDLs
        \* at rest, both links up; then the same modulus and reject mode, and
        \* each k and N2 within the peer's stated limit.
        Rest(x) == S2.mdl[x].st = "Ready" /\ S2.mheld[x] = <<>> /\ ~S2.mpend[x]
        Over(x) == S2.m[x].k > KOf(S2.mdl[Other(x)].v.rxk) \/ S2.m[x].n2 > N2Of(S2.mdl[Other(x)].v.rxn2)
        LA == /\ ~StubB
              /\ S2.agreed["A"] # <<>> \/ S2.agreed["B"] # <<>>
              /\ Rest("A") /\ Rest("B")
              /\ S2.m["A"].st \in DataStates /\ S2.m["B"].st \in DataStates
              /\ \/ S2.m["A"].mod # S2.m["B"].mod \/ S2.m["A"].srej # S2.m["B"].srej
                 \/ Over("A") \/ Over("B")
        SF(x) == x \in sts /\ S2.agreed[x] # <<>> /\ Settings(S2.m[x]) # S2.agreed[x]
        v == CASE r.viol # NoViol -> r.viol
               [] MdlOn("ModulusFixed") /\ MF("A") -> Viol("ModulusFixed", "A", "station A's modulus changed while its link stayed up")
               [] MdlOn("ModulusFixed") /\ MF("B") -> Viol("ModulusFixed", "B", "station B's modulus changed while its link stayed up")
               [] MdlOn("Agreement") /\ LA -> Viol("Agreement", s, "both links are up after an exchange, but they run different moduli or reject modes")
               [] MdlOn("SettingsFixed") /\ SF("A") -> Viol("SettingsFixed", "A", "station A's Data Link no longer runs what its last exchange left it with")
               [] MdlOn("SettingsFixed") /\ SF("B") -> Viol("SettingsFixed", "B", "station B's Data Link no longer runs what its last exchange left it with")
               [] OTHER -> NoViol
    IN  IF ~Coupled THEN r ELSE [r EXCEPT !.sys = S2, !.viol = v]

\* A station's name in a step of link L: the second link's are A2 and C (C
\* only for a violation, whose station is the physical one).
AtName(L, s) == IF L = 1 THEN s ELSE IF s = "A" THEN "A2" ELSE "C"
VioAt(L, v) == IF L = 2 /\ v.at = "B" THEN [v EXCEPT !.at = "C"] ELSE v

\* The record link L's moves see (Stepper: the state, or View2).
Sys(L) == IF L = 1 THEN sys ELSE View2(sys)

Take(L, r0, move, s, f) ==
    LET r == CoupledChecks(r0, move, s, f)
    IN
    /\ sys' = IF L = 1 THEN AfterFirst(r.sys) ELSE AfterSecond(sys, r.sys)
    /\ viol' = VioAt(L, r.viol)
    \* tick flips on every move, so no move is ever a stuttering step: a move
    \* that changes nothing else (a self-loop) still counts as taken for the
    \* liveness fairness, and cannot discharge it by stuttering.
    \* lossy marks a settled honest give-up that lost data ("yes"), or a
    \* settled honest reset that lost data ("reset"), so TlaCheck can report a
    \* deadlock there as GiveUpLoss or ResetLoss, as the explorer does.
    /\ last' = [move |-> move, at |-> AtName(L, s), frame |-> f, tid |-> r.tid, arms |-> r.arms, tick |-> 1 - last.tick,
                 lossy |-> IF GiveUpLoss(r.sys) THEN "yes" ELSE IF ResetLoss(r.sys) THEN "reset" ELSE ""]

TakeChannel(L, S2, move, s, f) == Take(L, [sys |-> S2, viol |-> NoViol, tid |-> "", arms |-> {}], move, s, f)

\* A pop is a move only when it changes something: a window-full or peer-busy
\* pop pushes the frame straight back, a self-loop.
PopChanges(S, s) ==
    LET m == S.m[s]
    IN  /\ Table(s)
        /\ m.q # <<>>
        /\ Handles(m.st, "I_frame_pops_off_queue")
        /\ LET c == Dispatch(m, Event("I_frame_pops_off_queue"))
           IN  c.err # "" \/ (\E i \in 1..Len(c.fx) : c.fx[i].kind = "frame") \/ Persist(c) # m

\* Layer 3 holds data and its link is up (DataAfterConfirm), or its reset
\* was answered, its last link report is up, and it has its one more frame
\* (DataAfterReconnect).
SubmitReady(S, s) ==
    \/ DataAfterConfirm /\ Table(s) /\ S.up[s] /\ S.offered[s] < Len(Sub(S, s))
    \/ /\ DataAfterReconnect /\ Table(s) /\ S.offered[s] = 0 /\ SeedFramesL(S, s) < Len(Sub(S, s))
       /\ S.rcn[s] /\ ~S.pend[s] /\ S.rep[s] = 1 /\ S.m[s].st \in DataStates

\* Layer 3 releases an established link once everything either side
\* submitted has been delivered (ReleaseAt), once per station.
ReleaseReady(S, s) ==
    /\ s \in ReleaseAt /\ Table(s) /\ ~S.rel[s] /\ S.m[s].st \in (IF ReleaseEarly THEN LinkStates ELSE DataStates)
    /\ AllDelivered(S)

\* Layer 3 abandons its own connect (AbandonAt), once per station, while it
\* is being set up, and only while it has asked to connect and not heard
\* back: A from a connect-phase seed until its first link report, any
\* station after a reconnect until that is answered (Stepper.AbandonReady).
AbandonReady(S, s) ==
    /\ s \in AbandonAt /\ Table(s) /\ ~S.ab[s] /\ S.m[s].st \in {"AwaitingConnection", "AwaitingV22Connection"}
    /\ S.pend[s] \/ (s = "A" /\ Seed # "connected" /\ S.rep["A"] = 0)

\* Layer 3 resets a live or waiting link under the same gate (ReconnectAt),
\* once per station, and then waits for its answer (pend). The gate counts
\* only the frames submitted before it (not a DataAfterReconnect frame).
ReconnectReady(S, s) ==
    /\ s \in ReconnectAt /\ Table(s) /\ ~S.rcn[s] /\ S.m[s].st \in LinkStates
    /\ S.deliv["B"] = FramesAB /\ S.deliv["A"] = FramesBA

\* The local busy condition (BusyAt): entered once on an established link,
\* left whenever it still holds.
BusyOnReady(S, s) == s \in BusyAt /\ Table(s) /\ ~S.busy[s] /\ S.m[s].st \in DataStates /\ ~S.m[s].own
BusyOffReady(S, s) == s \in BusyAt /\ Table(s) /\ S.busy[s] /\ S.m[s].st \in DataStates /\ S.m[s].own

\* A short busy period leaves the peer one retry for the poll that finds it
\* cleared: while the station is busy its peer's T1 does not fire in Timer
\* Recovery once RC has reached N2 - 1 (Stepper.BusyHoldsT1), and only while
\* the busy station is in a data state (own receiver busy can outlive them,
\* and then the busy period can never end).
BusyHoldsT1(S, s) ==
    /\ BusyAt # {} /\ ~LongBusy
    /\ Other(s) \in BusyAt /\ S.m[Other(s)].own /\ S.m[Other(s)].st \in DataStates
    /\ S.m[s].st = "TimerRecovery" /\ S.m[s].rc >= N2 - 1

\* Entering the condition does what the figures draw for DL-FLOW-OFF Request
\* with #43 and H3 fixed: Set Own Receiver Busy, N(r) := V(r), RNR response
\* F = 0, Clear Acknowledge Pending. Leaving it does what they draw for
\* DL-FLOW-ON Request with H3's box: Clear Own Receiver Busy, N(r) := V(r),
\* RR command P = 0, Clear Acknowledge Pending, and when T1 is not running
\* Stop T3, Start T1 (Stepper.LocalBusy). No table row runs.
LocalBusy(S, s, enter) ==
    LET m == S.m[s]
        m2 == IF enter THEN [m EXCEPT !.own = TRUE, !.ack = FALSE]
              ELSE [m EXCEPT !.own = FALSE, !.ack = FALSE,
                             !.t3 = IF m.t1 # "running" THEN "stopped" ELSE @, !.t1 = "running"]
        f == IF enter THEN Frm("RNR", FALSE, FALSE, m.vr, None, "") ELSE Frm("RR", TRUE, FALSE, m.vr, None, "")
        \* With the LM the frame is an LM-DATA Request to it.
        lr == LmHand(S.lm[s], <<LmPrim("LM_DATA_request", f, DlClient(S, s))>>)
        S3 == [S EXCEPT !.m[s] = m2, !.ch[Other(s)] = IF LmHere(s) THEN @ \o LmOwnOut(S, s, lr) ELSE Append(@, f), !.busy[s] = @ \/ enter,
                        !.lm[s] = IF LmHere(s) THEN lr.lm ELSE @, !.owed[s] = @ \/ (LmHere(s) /\ DlClient(S, s) \in lr.owed)]
    IN  [sys |-> IF LmHere(s) THEN LmSpill(S3, s, lr) ELSE S3,
         viol |-> IF ~LmHere(s) THEN NoViol ELSE IF LmViolOf(lr, s) # NoViol THEN LmViolOf(lr, s) ELSE LmMdlConfirmed(S.mdl[s], s, lr),
         tid |-> IF enter THEN "pinned:local_busy_enter" ELSE "pinned:local_busy_leave",
         arms |-> IF LmHere(s) THEN LmArmSet(lr) ELSE {}]

\* The station's layer 3 still has its UI datagram to send (UnitDataAt).
UnitDataReady(S, s) == s \in UnitDataAt /\ Table(s) /\ ~S.uis[s]

\* Layer 3 sends its UI datagram: a plain or long one through the page's
\* DL_UNIT_DATA_request arm, a poll (UI command, P = 1) or a response (UI
\* response, F = 0) put on the air by the harness (Stepper.SendUnitData).
SendUnitData(S, s) ==
    IF UiForm \in {"plain", "long"}
    THEN LET r == Inject(S, s, [Event(UpperEvent(S.m[s], "DL_UNIT_DATA_request")) EXCEPT !.data = UiLabel(s)], S.ch[s], S.budget, FALSE)
         IN  [r EXCEPT !.sys.uis[s] = TRUE]
    ELSE LET poll == UiForm = "poll"
         IN  [sys |-> [S EXCEPT !.ch[Other(s)] = Append(@, Frm("UI", poll, poll, None, None, UiLabel(s))), !.uis[s] = TRUE],
              viol |-> NoViol,
              tid |-> IF poll THEN "pinned:ui_poll" ELSE "pinned:ui_response",
              arms |-> {}]


\* The injected frame's gate (Stepper.InjectReady): a REJ poll only while the
\* receiver is in TimerRecovery, an SREJ command (P = 0 or 1) while it is in
\* Connected or TimerRecovery, each from a sender in one of those and naming a
\* frame outstanding at the receiver (with RejMayEqualVs also its V(s), while
\* it is in TimerRecovery with both channels empty, and for an SREJ with
\* nothing outstanding); a UA with F = 0 while the receiver waits on a connect
\* or release page; an FRMR while the receiver is in Connected or
\* TimerRecovery. The injected I frames: both stations in Connected or
\* TimerRecovery and no I frame on the channel to the receiver; in sequence
\* only with the receiver's V(r) the sender's V(s), the sender's queue empty
\* and everything delivered; ahead of sequence not naming the sender's V(s)
\* unless the sender is in TimerRecovery with both channels empty.
InjForm(n) == IF n = 0 THEN InjectForm ELSE InjectThen
InjCount == IF InjectThen = "none" THEN 1 ELSE 2
IForms == {"i-frame", "i-poll", "i-poll-ahead", "i-poll-stale"}

InjectReady(S, s) ==
    /\ s \in InjectAt /\ Table(s) /\ S.inj[s] < InjCount
    /\ LET m == S.m[s]
           r == S.m[Other(s)]
           form == InjForm(S.inj[s])
           empty == S.ch["A"] = <<>> /\ S.ch["B"] = <<>>
       IN  CASE form \in {"rej-poll", "srej-command", "srej-poll"} ->
                    /\ m.st \in DataStates
                    /\ IF form = "rej-poll" THEN r.st = "TimerRecovery" ELSE r.st \in DataStates
                    /\ \/ (m.vr - r.va) % r.mod < (r.vs - r.va) % r.mod
                       \/ /\ RejMayEqualVs /\ m.vr = r.vs /\ r.st = "TimerRecovery" /\ empty
                          /\ (form = "rej-poll" \/ r.va = r.vs)
             [] form = "ua-f0" -> r.st \in {"AwaitingConnection", "AwaitingV22Connection", "AwaitingRelease"}
             [] form = "frmr" -> r.st \in DataStates
             [] form \in IForms ->
                    /\ m.st \in DataStates /\ r.st \in DataStates
                    /\ \A i \in 1..Len(S.ch[Other(s)]) : S.ch[Other(s)][i].type # "I"
                    /\ CASE form \in {"i-frame", "i-poll"} -> r.vr = m.vs /\ m.q = <<>> /\ AllDelivered(S)
                         [] form = "i-poll-ahead" -> r.vr # m.vs \/ (m.st = "TimerRecovery" /\ empty)
                         [] OTHER -> TRUE
             [] OTHER -> FALSE

\* The harness puts the station's next injected frame on the air
\* (Stepper.InjectFrame), as from another implementation.
InjectFrame(S, s) ==
    LET m == S.m[s]
        r == S.m[Other(s)]
        n == S.inj[s]
        form == InjForm(n)
        f == CASE form = "rej-poll" -> Frm("REJ", TRUE, TRUE, m.vr, None, "")
               [] form = "srej-command" -> Frm("SREJ", TRUE, FALSE, m.vr, None, "")
               [] form = "srej-poll" -> Frm("SREJ", TRUE, TRUE, m.vr, None, "")
               [] form = "ua-f0" -> Frm("UA", FALSE, FALSE, None, None, "")
               [] form = "i-frame" -> Frm("I", TRUE, FALSE, m.vr, r.vr, InjLabel(s, n))
               [] form = "i-poll" -> Frm("I", TRUE, TRUE, m.vr, r.vr, InjLabel(s, n))
               [] form = "i-poll-ahead" -> Frm("I", TRUE, TRUE, m.vr, (r.vr + 1) % r.mod, InjLabel(s, n))
               [] form = "i-poll-stale" -> Frm("I", TRUE, TRUE, m.vr, (r.vr + r.mod - 1) % r.mod, InjLabel(s, n))
               [] OTHER -> Frm("FRMR", FALSE, FALSE, None, None, "")
    IN  [sys |-> [S EXCEPT !.ch[Other(s)] = Append(@, f), !.inj[s] = n + 1],
         viol |-> NoViol,
         tid |-> CASE form = "rej-poll" -> "pinned:inject_rej_poll"
                   [] form = "srej-command" -> "pinned:inject_srej_command"
                   [] form = "srej-poll" -> "pinned:inject_srej_poll"
                   [] form = "ua-f0" -> "pinned:inject_ua_f0"
                   [] form = "i-frame" -> "pinned:inject_i_frame"
                   [] form = "i-poll" -> "pinned:inject_i_poll"
                   [] form = "i-poll-ahead" -> "pinned:inject_i_poll_ahead"
                   [] form = "i-poll-stale" -> "pinned:inject_i_poll_stale"
                   [] OTHER -> "pinned:inject_frmr",
         arms |-> {}]

\* The quiescent-timeout abstraction: a timer fires only when nothing is in
\* flight, owed, ready to pop or waiting to be submitted anywhere. A pending
\* release does not hold T1 back: it is a layer-3 decision, as flow control is.
Quiet(S) ==
    /\ S.ch["A"] = <<>> /\ S.ch["B"] = <<>>
    /\ ~S.owed["A"] /\ ~S.owed["B"]
    /\ ~PopChanges(S, "A") /\ ~PopChanges(S, "B")
    /\ ~SubmitReady(S, "A") /\ ~SubmitReady(S, "B")
    /\ LmQuiet(S)

\* With two links a timer fires only when the other link is quiet too.
OtherQuiet(L) == IF Link2On THEN Quiet(Sys(3 - L)) ELSE TRUE

DropAllowed(S, f, into) ==
    \/ ~InteriorDropsOnly
    \/ LET sub == Sub(S, Other(into))
       IN  f.type = "I" /\ f.data # "" /\ Len(sub) > 0 /\ f.data # sub[Len(sub)]

\* The non-fault moves' guards, named so the liveness check can say when a
\* move is enabled without TLC's ENABLED (see Liveness).
CanDeliver(L, s) == viol = NoViol /\ Sys(L).ch[s] # <<>>
CanPop(L, s) == viol = NoViol /\ PopChanges(Sys(L), s)
CanSeize(L, s) == viol = NoViol /\ Table(s) /\ Sys(L).owed[s] /\ SeizeEvent(Sys(L).m[s]) # ""
CanFlowOn(L, s) == viol = NoViol /\ Table(s) /\ s \in FlowAt /\ Sys(L).off[s] /\ Handles(Sys(L).m[s].st, "DL_FLOW_ON_request")
CanFlowOff(L, s) ==
    /\ viol = NoViol /\ Table(s) /\ s \in FlowAt /\ ~Sys(L).off[s]
    /\ Sys(L).rounds[s] < FlowRounds /\ Sys(L).deliv[s] >= FlowOffAfter
    /\ Handles(Sys(L).m[s].st, "DL_FLOW_OFF_request")
CanSubmit(L, s) == viol = NoViol /\ SubmitReady(Sys(L), s)
CanRelease(L, s) == viol = NoViol /\ ReleaseReady(Sys(L), s)
CanReconnect(L, s) == viol = NoViol /\ ReconnectReady(Sys(L), s)
CanAbandon(L, s) == viol = NoViol /\ AbandonReady(Sys(L), s)
CanT1(L, s) == viol = NoViol /\ Quiet(Sys(L)) /\ OtherQuiet(L) /\ Sys(L).m[s].t1 = "running" /\ Handles(Sys(L).m[s].st, "T1_expiry") /\ ~BusyHoldsT1(Sys(L), s) /\ ~Sys(L).lm[s].susp
\* T3 (the idle keepalive) fires under the same rule and only while no T1 runs
\* at either station (the figures stop T3 whenever they start T1, and T3 is
\* longer than T1, section 6.7.1.3), on a page with a T3 arm.
CanT3(L, s) ==
    /\ viol = NoViol /\ T3Moves /\ Table(s) /\ Quiet(Sys(L)) /\ OtherQuiet(L)
    /\ Sys(L).m["A"].t1 # "running" /\ (StubB \/ Sys(L).m["B"].t1 # "running")
    /\ Sys(L).m[s].t3 = "running" /\ Handles(Sys(L).m[s].st, "T3_expiry") /\ s \in T3At /\ ~Sys(L).lm[s].susp
CanTm201(L, s) == viol = NoViol /\ Coupled /\ Table(s) /\ Quiet(Sys(L)) /\ OtherQuiet(L) /\ Sys(L).mdl[s].tm = "running" /\ ~Sys(L).lm[s].susp
CanBusyOn(L, s) == viol = NoViol /\ BusyOnReady(Sys(L), s)
CanBusyOff(L, s) == viol = NoViol /\ BusyOffReady(Sys(L), s)
CanUnitData(L, s) == viol = NoViol /\ UnitDataReady(Sys(L), s)
\* The LM and its physical layer (Stepper.LmMoves); station A's are the first
\* link's moves, since the one LM is in its record.
LmAt(L, s) == LmHere(s) /\ (L = 1 \/ s # "A")
CanLmRelease(L, s) == viol = NoViol /\ LmAt(L, s) /\ Sys(L).lm[s].st = "Seized" /\ Sys(L).lm[s].cur = <<>>
CanPhGrant(L, s) == viol = NoViol /\ LmAt(L, s) /\ Sys(L).lm[s].pha /\ Sys(L).lm[s].busy # 1
CanPhBusy(L, s) == viol = NoViol /\ LmAt(L, s) /\ s \in LmBusyAt /\ Sys(L).lm[s].busy = 0
CanPhQuiet(L, s) == viol = NoViol /\ LmAt(L, s) /\ Sys(L).lm[s].busy = 1

\* The give-up rule: a frame reaching s after its peer gave up was sent at or
\* after the give-up (T1 only fires with both channels empty), so s heard it.
Heard(L, r, s) == [r EXCEPT !.sys.heard[s] = @ \/ (AcceptGiveUp /\ Sys(L).gave[Other(s)] # 0)]

\* The peer-busy hold (Stepper.HeardBusyAfter): an RNR reaching a table-driven
\* station raises it; RR, REJ, SREJ and the frames that reset or end the link
\* lower it.
HeardBusyAfter(h, t) ==
    IF t = "RNR" THEN TRUE
    ELSE IF t \in {"RR", "REJ", "SREJ", "SABM", "SABME", "UA", "DM", "DISC", "FRMR"} THEN FALSE
    ELSE h
HeardBusy(L, r, s, f) == IF Table(s) THEN [r EXCEPT !.sys.hb[s] = HeardBusyAfter(Sys(L).hb[s], f.type)] ELSE r

\* A UI datagram is accounted for once it reaches its peer; the only UI
\* frames are datagrams.
UiDone(r, s, f) == IF UnitDataAt # {} /\ f.type = "UI" THEN [r EXCEPT !.sys.uid[Other(s)] = TRUE] ELSE r

\* A frame received at a station with an LM goes through it first: PH-DATA
\* Indication, Frame Received, LM-DATA Indication (Note 1); then on to the
\* Data Link or MDL as before (Stepper.Apply, LmReceive). If the LM fails or
\* passes nothing up, the step stops there.
LmRecv(S, s, f) == LmRun(S.lm[s], <<LmPrim("PH_DATA_indication", f, 0)>>)
LmRecvStop(r, s, f) ==
    IF LmViolOf(r, s) # NoViol THEN LmViolOf(r, s)
    ELSE IF ~r.rx THEN Viol("MachineError", s, "Link Multiplexer at station " \o s \o " passed the received " \o FrameText(f) \o " to nobody")
    ELSE NoViol
WithLmRecv(S, s, f, Body(_)) ==
    IF ~LmHere(s) THEN Body(S)
    ELSE LET r == LmRecv(S, s, f)
             S2 == [S EXCEPT !.lm[s] = r.lm]
             stop == LmRecvStop(r, s, f)
         IN  IF stop # NoViol THEN [sys |-> S2, viol |-> stop, tid |-> LmTid(r), arms |-> LmArmSet(r)]
             ELSE LET b == Body(S2) IN [b EXCEPT !.arms = @ \cup LmArmSet(r)]

Deliver(L, s) ==
    /\ CanDeliver(L, s)
    /\ LET f == Head(Sys(L).ch[s])
           Body(S) == UiDone(HeardBusy(L, Heard(L, Receive(S, s, f, Tail(S.ch[s]), S.budget), s), s, f), s, f)
       IN  Take(L, WithLmRecv(Sys(L), s, f, Body), "deliver", s, f)

Drop(L, s) ==
    /\ viol = NoViol
    /\ Sys(L).ch[s] # <<>> /\ Sys(L).budget > 0 /\ "drop" \in Faults
    /\ DropAllowed(Sys(L), Head(Sys(L).ch[s]), s)
    \* The give-up rule counts every drop as a loss for both stations; a
    \* dropped UI datagram is accounted for (honestly lost).
    /\ TakeChannel(L, [Sys(L) EXCEPT !.ch[s] = Tail(@), !.budget = @ - 1,
                               !.loss = IF AcceptGiveUp THEN [x \in Stations |-> @[x] + 1] ELSE @,
                               !.uid[Other(s)] = @ \/ (UnitDataAt # {} /\ Head(Sys(L).ch[s]).type = "UI")], "drop", s, Head(Sys(L).ch[s]))

Dup(L, s) ==
    /\ viol = NoViol
    /\ Sys(L).ch[s] # <<>> /\ Sys(L).budget > 0 /\ "dup" \in Faults
    /\ LET f == Head(Sys(L).ch[s])
           Body(S) == UiDone(HeardBusy(L, Heard(L, Receive(S, s, f, S.ch[s], S.budget - 1), s), s, f), s, f)
       IN  Take(L, WithLmRecv(Sys(L), s, f, Body), "duplicate", s, f)

Reorder(L, s) ==
    /\ viol = NoViol
    /\ Len(Sys(L).ch[s]) >= 2 /\ Sys(L).budget > 0 /\ "reorder" \in Faults
    /\ LET q == Sys(L).ch[s]
       IN  TakeChannel(L, [Sys(L) EXCEPT !.ch[s] = <<q[2], q[1]>> \o SubSeq(q, 3, Len(q)), !.budget = @ - 1], "reorder", s, q[1])

\* Frame errors (FrameErrors, Stepper.CorruptApplies): a channel fault that
\* delivers the head frame corrupted. A control field error can hit any frame;
\* an information field where none is permitted an S or U frame other than UI
\* and FRMR; a length error an S or U frame other than UI; the N1 failure and
\* the I response an I frame, and only at a station in Connected or
\* TimerRecovery (the pages with an I frame input).
CorruptApplies(form, f, m) ==
    CASE form = "control" -> TRUE
      [] form = "info" -> f.type \notin {"I", "UI", "FRMR"}
      [] form = "length" -> f.type \notin {"I", "UI"}
      [] OTHER -> f.type = "I" /\ m.st \in DataStates

\* The input the receiver sees: the frame-error event (the page's lower-layer
\* catch-all if it has no arm), or the I frame with the N1 atom false or the
\* command bit lost. The frame is not received as itself (ftype "").
CorruptInput(m, f, s, form) ==
    IF form \in {"n1", "iresp"}
    THEN [FrameInput(m, IF form = "iresp" THEN [f EXCEPT !.cmd = FALSE] ELSE f, s)
             EXCEPT !.info = IF form = "n1" THEN FALSE ELSE @, !.ftype = "", !.fe = form]
    ELSE [Event(IF Handles(m.st, ErrEvent(form)) THEN ErrEvent(form)
                ELSE IF Handles(m.st, "all_other_primitives__from_lower_layer") THEN "all_other_primitives__from_lower_layer"
                ELSE "") EXCEPT !.fe = form]

\* The give-up rule counts a corrupted frame as a loss, as a drop.
CountLoss(r) == IF AcceptGiveUp THEN [r EXCEPT !.sys.loss = [x \in Stations |-> @[x] + 1]] ELSE r

Corrupt(L, s, form) ==
    /\ viol = NoViol
    /\ Table(s) /\ form \in FrameErrors
    /\ Sys(L).ch[s] # <<>> /\ Sys(L).budget > 0
    /\ CorruptApplies(form, Head(Sys(L).ch[s]), Sys(L).m[s])
    /\ LET f == Head(Sys(L).ch[s])
           Body(S) == UiDone(Heard(L, CountLoss(Inject(S, s, CorruptInput(S.m[s], f, s, form), Tail(S.ch[s]), S.budget - 1, FALSE)), s), s, f)
       IN  Take(L, WithLmRecv(Sys(L), s, f, Body), "corrupt-" \o form, s, f)

\* A pop is the only move that sends I frames: one sent while the peer-busy
\* hold is up is a violation (PeerBusyHold).
Pop(L, s) ==
    /\ CanPop(L, s)
    /\ LET r == Inject(Sys(L), s, Event("I_frame_pops_off_queue"), Sys(L).ch[s], Sys(L).budget, FALSE)
           out == r.sys.ch[Other(s)]
           sentI == \E i \in (Len(Sys(L).ch[Other(s)]) + 1)..Len(out) : out[i].type = "I"
       IN  Take(L, IF r.viol = NoViol /\ "PeerBusyHold" \in StepChecks /\ Sys(L).hb[s] /\ sentI
                THEN [r EXCEPT !.viol = Viol("PeerBusyHold", s, "station " \o s \o " sent an I frame although its peer's RNR has not been cleared")]
                ELSE r, "pop", s, NoFrm)

Seize(L, s) ==
    /\ CanSeize(L, s)
    /\ Take(L, Inject(Sys(L), s, Event(SeizeEvent(Sys(L).m[s])), Sys(L).ch[s], Sys(L).budget, TRUE), "seize-confirm", s, NoFrm)

\* The LM, Seized with its Current Queue empty, takes Current Queue Empty.
LmRelease(L, s) ==
    /\ CanLmRelease(L, s)
    /\ Take(L, LmMoveR(Sys(L), s, LmPrim("current_queue_empty", NoFrm, 0), Sys(L).lm[s]), "lm-release", s, NoFrm)

\* The physical layer answers the PH-SEIZE Request (LmPhy "move").
PhGrant(L, s) ==
    /\ CanPhGrant(L, s)
    /\ Take(L, LmMoveR(Sys(L), s, LmPrim("PH_SEIZE_confirm", NoFrm, 0), [Sys(L).lm[s] EXCEPT !.pha = FALSE, !.phh = TRUE]), "ph-grant", s, NoFrm)

\* The physical layer reports the channel busy (LmBusyAt), once, and quiet again.
PhBusy(L, s) ==
    /\ CanPhBusy(L, s)
    /\ Take(L, LmMoveR(Sys(L), s, LmPrim("PH_BUSY_indication", NoFrm, 0), [Sys(L).lm[s] EXCEPT !.busy = 1]), "ph-busy", s, NoFrm)

PhQuiet(L, s) ==
    /\ CanPhQuiet(L, s)
    /\ Take(L, LmMoveR(Sys(L), s, LmPrim("PH_QUIET_indication", NoFrm, 0), [Sys(L).lm[s] EXCEPT !.busy = 2]), "ph-quiet", s, NoFrm)

FlowOn(L, s) ==
    /\ CanFlowOn(L, s)
    /\ Take(L, Inject(Sys(L), s, Event("DL_FLOW_ON_request"), Sys(L).ch[s], Sys(L).budget, FALSE), "flow-on", s, NoFrm)

FlowOff(L, s) ==
    /\ CanFlowOff(L, s)
    /\ Take(L, Inject(Sys(L), s, Event("DL_FLOW_OFF_request"), Sys(L).ch[s], Sys(L).budget, FALSE), "flow-off", s, NoFrm)

\* Layer 3 submits its next frame (DataAfterConfirm, or DataAfterReconnect,
\* whose offered count starts after the seed's frames).
SubmitData(L, s) ==
    /\ CanSubmit(L, s)
    /\ LET r == Inject(Sys(L), s, [Event(UpperEvent(Sys(L).m[s], "DL_DATA_request")) EXCEPT !.data = Sub(Sys(L), s)[(IF DataAfterReconnect THEN SeedFramesL(Sys(L), s) ELSE 0) + Sys(L).offered[s] + 1]], Sys(L).ch[s], Sys(L).budget, FALSE)
       IN  Take(L, [r EXCEPT !.sys.offered[s] = @ + 1], "submit", s, NoFrm)

\* Layer 3 releases the link (ReleaseAt).
Release(L, s) ==
    /\ CanRelease(L, s)
    /\ LET r == InjectAs(Sys(L), s, Event(UpperEvent(Sys(L).m[s], "DL_DISCONNECT_request")), "DL_DISCONNECT_request", Sys(L).ch[s], Sys(L).budget, FALSE)
       IN  Take(L, [r EXCEPT !.sys.rel[s] = TRUE], "release", s, NoFrm)

\* Layer 3 abandons its connect (AbandonAt).
Abandon(L, s) ==
    /\ CanAbandon(L, s)
    /\ LET r == InjectAs(Sys(L), s, Event(UpperEvent(Sys(L).m[s], "DL_DISCONNECT_request")), "DL_DISCONNECT_request", Sys(L).ch[s], Sys(L).budget, FALSE)
       IN  Take(L, [r EXCEPT !.sys.ab[s] = TRUE], "abandon", s, NoFrm)

\* Layer 3 resets the link (ReconnectAt).
Reconnect(L, s) ==
    /\ CanReconnect(L, s)
    /\ LET r == Inject(Sys(L), s, Event(UpperEvent(Sys(L).m[s], "DL_CONNECT_request")), Sys(L).ch[s], Sys(L).budget, FALSE)
           \* pend is set after the dispatch, so an arm that answered the
           \* request within the same dispatch would be overwritten and the
           \* request left pending. No current arm does: each sends SABM(E)
           \* or nothing.
       IN  Take(L, [r EXCEPT !.sys.rcn[s] = TRUE, !.sys.pend[s] = TRUE], "reconnect", s, NoFrm)

T1(L, s) ==
    /\ CanT1(L, s)
    /\ Take(L, Inject(Sys(L), s, Event("T1_expiry"), Sys(L).ch[s], Sys(L).budget, FALSE), "T1-expiry", s, NoFrm)

T3(L, s) ==
    /\ CanT3(L, s)
    /\ Take(L, Inject(Sys(L), s, Event("T3_expiry"), Sys(L).ch[s], Sys(L).budget, FALSE), "T3-expiry", s, NoFrm)

\* The local busy condition (BusyAt).
BusyOn(L, s) ==
    /\ CanBusyOn(L, s)
    /\ Take(L, LocalBusy(Sys(L), s, TRUE), "busy-on", s, NoFrm)

BusyOff(L, s) ==
    /\ CanBusyOff(L, s)
    /\ Take(L, LocalBusy(Sys(L), s, FALSE), "busy-off", s, NoFrm)

\* Layer 3 sends its UI datagram (UnitDataAt).
UnitData(L, s) ==
    /\ CanUnitData(L, s)
    /\ Take(L, SendUnitData(Sys(L), s), "unit-data", s, NoFrm)

\* The harness's injected frame (InjectAt). Like a channel fault it is not a
\* progress move for the liveness checks.
InjectMove(L, s) ==
    /\ viol = NoViol /\ InjectReady(Sys(L), s)
    /\ Take(L, InjectFrame(Sys(L), s), "inject", s, NoFrm)

\* TM201 expires at a coupled MDL under the quiescent-timeout rule, as T1.
Tm201(L, s) ==
    /\ CanTm201(L, s)
    /\ Take(L, MdlStep(Sys(L), s, MDL!Ev("TM201_expiry"), Sys(L).ch[s], Sys(L).budget), "TM201-expiry", s, NoFrm)

(***************************************************************************)
(* Quiescence                                                              *)
(***************************************************************************)

\* Both stations at rest, nothing in flight or queued, everything sent
\* acknowledged and everything submitted delivered, nothing owed. A v2.0
\* stub is at rest once it is connected. With ReleaseAt, at rest means
\* released: both Disconnected after a layer 3 issued its release.
PlainQuiescent(S) ==
    /\ PlainRest(S)
    /\ AllDelivered(S)

\* With AcceptGiveUp, a settled honest give-up with everything delivered is at
\* rest too, and nothing is once a station has given up without justification.
\* A layer 3 still waiting for the answer to its reconnect is never at rest.
QuiescentL(S) ==
    /\ ~S.pend["A"] /\ ~S.pend["B"]
    \* Nor one whose DL_DISCONNECT_request was consumed and not answered.
    /\ ~S.dp["A"] /\ ~S.dp["B"]
    \* With the MDL coupled, both MDLs at rest too (Stepper.MdlRest).
    /\ \A s \in Stations : ~Table(s) \/ (S.mdl[s].st = "Ready" /\ S.mheld[s] = <<>> /\ ~S.mpend[s])
    /\ ~S.cwait
    \* With the LM, every LM at rest too (LinkMultiplexer.AtRest).
    /\ \A s \in Stations : ~LmHere(s) \/ LmAtRest(S.lm[s])
    \* The reset rule: no rest after a reset the injected error does not justify.
    /\ ~(FrameErrors # {} /\ \E s \in Stations : S.rs[s] = 2)
    /\ ReportsMatch(S)
    /\ UiAccounted(S)
    /\ \/ AcceptGiveUp /\ GiveUpSettled(S) /\ AllDelivered(S)
       \/ /\ ~(AcceptGiveUp /\ (S.gave["A"] = 2 \/ S.gave["B"] = 2))
          /\ PlainQuiescent(S)

\* With two links both are at rest (Stepper.IsQuiescent); A's one LM is in
\* both views.
Quiescent == \A L \in Links : QuiescentL(Sys(L))

\* A quiescent state stutters, so TLC's deadlock check reports exactly the
\* explorer's deadlocks: terminal states that are not quiescent.
Rest == viol = NoViol /\ Quiescent /\ UNCHANGED vars

(***************************************************************************)
(* The specification                                                       *)
(***************************************************************************)

Init == sys = SeedState /\ viol = NoViol /\ last = NoStep

\* One link's moves in the explorer's move order (Stepper.LinkMoves), so that
\* both breadth-first searches meet the same first violation.
LinkNext(L) ==
    \/ Deliver(L, "A") \/ Drop(L, "A") \/ Dup(L, "A") \/ Reorder(L, "A")
       \/ Corrupt(L, "A", "control") \/ Corrupt(L, "A", "info") \/ Corrupt(L, "A", "length") \/ Corrupt(L, "A", "n1") \/ Corrupt(L, "A", "iresp")
       \/ Pop(L, "A") \/ Seize(L, "A") \/ LmRelease(L, "A") \/ PhGrant(L, "A") \/ PhBusy(L, "A") \/ PhQuiet(L, "A") \/ FlowOn(L, "A") \/ FlowOff(L, "A") \/ SubmitData(L, "A") \/ Release(L, "A") \/ Reconnect(L, "A") \/ Abandon(L, "A") \/ BusyOn(L, "A") \/ BusyOff(L, "A") \/ UnitData(L, "A") \/ InjectMove(L, "A")
    \/ Deliver(L, "B") \/ Drop(L, "B") \/ Dup(L, "B") \/ Reorder(L, "B")
       \/ Corrupt(L, "B", "control") \/ Corrupt(L, "B", "info") \/ Corrupt(L, "B", "length") \/ Corrupt(L, "B", "n1") \/ Corrupt(L, "B", "iresp")
       \/ Pop(L, "B") \/ Seize(L, "B") \/ LmRelease(L, "B") \/ PhGrant(L, "B") \/ PhBusy(L, "B") \/ PhQuiet(L, "B") \/ FlowOn(L, "B") \/ FlowOff(L, "B") \/ SubmitData(L, "B") \/ Release(L, "B") \/ Reconnect(L, "B") \/ Abandon(L, "B") \/ BusyOn(L, "B") \/ BusyOff(L, "B") \/ UnitData(L, "B") \/ InjectMove(L, "B")
    \/ T1(L, "A") \/ T1(L, "B")
    \/ T3(L, "A") \/ T3(L, "B")
    \/ Tm201(L, "A") \/ Tm201(L, "B")

Next ==
    \/ LinkNext(1)
    \/ Link2On /\ LinkNext(2)
    \/ Rest

Spec == Init /\ [][Next]_vars

(***************************************************************************)
(* Invariants                                                              *)
(***************************************************************************)

\* The per-step invariants (StepChecks: RejectCoherence, Delivery,
\* FlowOffDelivery, BusyTracksFlow) and MachineError, which is always on.
NoStepViolation == viol = NoViol

\* Both stations are in a state the tables define.
DefinedState == \A L \in Links, s \in Stations : Sys(L).m[s].st \in KnownStates

\* V(s), V(a), V(r) in range; outstanding frames within k; SREJ exceptions
\* within k (each names a distinct gap in the window).
SequenceSanity ==
    \A L \in Links, s \in Stations :
        LET m == Sys(L).m[s]
        IN  /\ m.vs \in 0..(m.mod - 1) /\ m.va \in 0..(m.mod - 1) /\ m.vr \in 0..(m.mod - 1)
            /\ (m.vs - m.va) % m.mod <= m.k
            /\ m.srejx <= m.k

\* A station never sees acknowledged more of its frames than the peer delivered.
AckCoherence == \A L \in Links, s \in Stations : Sys(L).acked[s] <= Sys(L).deliv[Other(s)]

(***************************************************************************)
(* Bounds                                                                  *)
(***************************************************************************)

\* The explorer's depth bound, for the one calibration row that needs it.
WithinDepth == TLCGet("level") <= MaxDepth

(***************************************************************************)
(* Liveness                                                                *)
(***************************************************************************)

\* The explorer checks "from every reachable state a fault-free path reaches
\* quiescence" on its state graph (AG EF over the non-fault edges). TLC
\* checks LTL, so it is stated as: if some non-fault move keeps being taken
\* whenever one is enabled (weak fairness on their disjunction), quiescence
\* recurs. That is sound in the direction that matters: a state the explorer
\* would report lets a fair behaviour circle in a part of the graph with no
\* way to quiescence, so a clean TLC verdict implies the explorer's. A TLC
\* counterexample can be spurious (a fair cycle that ignores a move which
\* would have led out), so each one is compared with the explorer's verdict.
\*
\* Two TLC costs shape the formulation (docs/tla.md). Strong fairness per
\* move would be tighter, but TLC expands n strong-fairness conjuncts into
\* 2^n cases and did not finish on 42 states in ten minutes. And WF_vars(A)
\* needs ENABLED <<A>>_vars, which TLC evaluates without its usual caching
\* and did not finish on 3 states. So the fairness is written out: the
\* enabledness is the moves' own guards, and "a progress move was taken" is
\* read off the step's record in last.
\*
\* The argument needs every progress move to be a real (non-stuttering) step,
\* or a move that changes nothing could be "taken" without TLC seeing it and
\* the fairness would be discharged falsely. The tick in last guarantees it.
ProgressKinds == {"deliver", "pop", "seize-confirm", "flow-on", "flow-off", "submit", "release", "reconnect", "abandon", "busy-on", "busy-off", "unit-data",
                  "lm-release", "ph-grant", "ph-busy", "ph-quiet"}

CanProgress == \E L \in Links, s \in Stations :
                   CanDeliver(L, s) \/ CanPop(L, s) \/ CanSeize(L, s) \/ CanFlowOn(L, s) \/ CanFlowOff(L, s) \/ CanSubmit(L, s) \/ CanRelease(L, s) \/ CanReconnect(L, s) \/ CanAbandon(L, s) \/ CanBusyOn(L, s) \/ CanBusyOff(L, s) \/ CanUnitData(L, s)
                   \/ CanLmRelease(L, s) \/ CanPhGrant(L, s) \/ CanPhBusy(L, s) \/ CanPhQuiet(L, s)

\* The timers: T1, and T3 with T3Moves.
CanProgressOrT1 == CanProgress \/ \E L \in Links, s \in Stations : CanT1(L, s) \/ CanT3(L, s) \/ CanTm201(L, s)
TookProgress == last'.move \in ProgressKinds
TookProgressOrT1 == last'.move \in ProgressKinds \cup {"T1-expiry", "T3-expiry", "TM201-expiry"}

\* The explorer's Quiescence: T1 expiries count as progress.
QuiescenceLive == (<>[]CanProgressOrT1 => []<><<TookProgressOrT1>>_vars) => []<>Quiescent

\* The explorer's SelectiveProgress (timer-free): T1 is not progress, so a
\* path that completes only through a T1 expiry does not count.
TimerFreeLive == (<>[]CanProgress => []<><<TookProgress>>_vars) => []<>Quiescent

\* With T3Moves or BusyAt (used instead of the two above): the keepalive, or
\* a peer polling a busy station that answers RNR, gives a cycle of moves
\* (poll, answer, back to Connected) that the disjunctive fairness accepts
\* for ever while a one-shot layer 3 move (a release, a reconnect, leaving
\* the busy condition, a submission) waits, so TLC would report a lasso
\* where the explorer's AG EF finds a path out. Each such move gets its own
\* weak fairness too. Still sound in the same direction: from a region with
\* no path to quiescence a round-robin schedule meets every fairness
\* conjunct without leaving it. Kept apart from the two above so that rows
\* without these options check exactly the formula they always did.
Took(kind, s) == last'.move = kind /\ last'.at = s
\* The one-shot layer 3 moves are refused with a second link (Stepper.ValidateLink2).
OneShotFair ==
    LET L == 1 IN
    \A s \in Stations :
        /\ (<>[]CanRelease(L, s) => []<><<Took("release", s)>>_vars)
        /\ (<>[]CanReconnect(L, s) => []<><<Took("reconnect", s)>>_vars)
        /\ (<>[]CanAbandon(L, s) => []<><<Took("abandon", s)>>_vars)
        /\ (<>[]CanBusyOff(L, s) => []<><<Took("busy-off", s)>>_vars)
        /\ (<>[]CanSubmit(L, s) => []<><<Took("submit", s)>>_vars)
        /\ (<>[]CanUnitData(L, s) => []<><<Took("unit-data", s)>>_vars)
QuiescenceLiveL3 == ((<>[]CanProgressOrT1 => []<><<TookProgressOrT1>>_vars) /\ OneShotFair) => []<>Quiescent
TimerFreeLiveL3 == ((<>[]CanProgress => []<><<TookProgress>>_vars) /\ OneShotFair) => []<>Quiescent

=============================================================================
