--------------------------- MODULE Ax25MdlMeaning --------------------------
(***************************************************************************)
(* Hand-written. What the verbs and atoms of the Management Data Link      *)
(* tables (figc5.1 to figc5.8) mean: a port of the MDL interpreter         *)
(* (codegen/src/Packet.Sdl.Interpreter/ManagementDataLinkMachine.cs). The  *)
(* readings it takes, and why, are docs/mdl-lm-policies.md. Ax25MdlRunner  *)
(* runs the tables with it (Ax25MdlSemantics.tla).                         *)
(*                                                                         *)
(* A station record: st (the state), rc, av, ac (the retry counter, and as *)
(* drawn two more), tm (TM201: "stopped", "running", "expired"), v (the    *)
(* views, Ax25MdlValues V22), caps (capability atom to BOOLEAN), own (the  *)
(* value the station states as its limit), lc (the last XID command sent, *)
(* NoFrame before any).                                                    *)
(*                                                                         *)
(* A dispatch context: st, err, tid, arms, refused (the runner's), m (the *)
(* station record), fx (the effects), pP and pF (the pending P and F), out *)
(* (the fields of the frame being built) and offer, hasOffer (what Select  *)
(* Required Functions chose), copOffer (what Set Full or Half Duplex      *)
(* chose).                                                                 *)
(***************************************************************************)
EXTENDS Ax25MdlValues

CONSTANTS
    OneCounter,       \* ax25spec#126: AV, RC and AC are one counter
    ResponseEchoesP,  \* ax25spec#129: the XID response carries F = the command's P
    AbsentDefaults,   \* ax25spec#158, 6.3.2: an absent COP or OF field selects the default
    ReceiveDefaultIsTransmit, \* ax25spec#130: "Set Receive p to Default" sets the transmit value
    RejectOrdered,    \* ax25spec#157, 1998 ordering: an offer of selective reject-reject admits selective reject
    NM201             \* the retry limit

\* What "Set Version 2.0 Defaults" sets (MdlViews.Defaults20).
Defaults20 == [V20 EXCEPT !.txn1 = DefaultValue, !.rxn1 = DefaultValue, !.txk = DefaultValue, !.rxk = DefaultValue,
                          !.txn2 = DefaultValue, !.rxn2 = DefaultValue, !.txt1 = DefaultValue, !.rxt1 = DefaultValue]

NewStation(own, caps, cur) ==
    [st |-> "Ready", rc |-> 0, av |-> 0, ac |-> 0, tm |-> "stopped", v |-> cur, caps |-> caps, own |-> own, lc |-> NoFrame]

Begin(m, e) ==
    [st |-> m.st, err |-> "", tid |-> "", arms |-> {}, m |-> m, fx |-> <<>>, pP |-> 0, pF |-> 0,
     out |-> NoFields, offer |-> NoOf, hasOffer |-> FALSE, copOffer |-> "", refused |-> {}]

\* The station record a context leaves.
Persist(c) == [c.m EXCEPT !.st = c.st]

\* A TM201 expiry marks the timer expired before any table row runs.
Arrive(c, e) ==
    IF e.ev # "TM201_expiry" THEN c
    ELSE IF c.m.tm # "running" THEN Fail(c, "TM201_expiry injected but TM201 is " \o c.m.tm \o ": a stopped timer cannot expire")
    ELSE [c EXCEPT !.m.tm = "expired"]

(***************************************************************************)
(* Atoms                                                                   *)
(***************************************************************************)

FieldPresent == {"COP_parameter_field_present", "OF_parameter_field_present", "N1_parameter_field_present",
                 "k_parameter_field_present", "N2_parameter_field_present", "T1_parameter_field_present"}
FieldAcceptable == {"full_duplex_acceptable", "modulo_128_acceptable", "SREJ_or_REJ_acceptable", "SREJ_acceptable"}

AtomError(c, e, a) ==
    CASE a \in {"P_eq_1", "F_eq_1"} -> IF e.pf = -1 THEN "guard atom '" \o a \o "' consulted, but event " \o e.ev \o " carries no P/F bit" ELSE ""
      [] a = "XID_rejected" -> IF e.rej = -1 THEN "atom '" \o a \o "' consulted, but event " \o e.ev \o " carries no FRMR reason" ELSE ""
      [] a = "AC_gt_NM201" -> ""
      [] a \in FieldPresent -> IF ~e.hasf THEN "'" \o a \o "' needs the received XID frame's fields" ELSE ""
      \* The station's capability is read first, as the interpreter's && does.
      [] a \in FieldAcceptable -> IF c.m.caps[a] /\ ~e.hasf THEN "'" \o a \o "' needs the received XID frame's fields" ELSE ""
      [] a \in CapAtoms -> ""
      [] OTHER -> "guard atom '" \o a \o "' has no binding in the MDL interpreter"

AtomValue(c, e, a) ==
    CASE a \in {"P_eq_1", "F_eq_1"} -> e.pf = 1
      \* figc5.2 draws RC := RC + 1 before the decision, which the table hoists
      \* into the guard: read as one counter, the decision sees the increment.
      [] a = "AC_gt_NM201" -> IF OneCounter THEN c.m.rc + 1 > NM201 ELSE c.m.ac > NM201
      [] a = "XID_rejected" -> e.rej = 1
      [] a = "COP_parameter_field_present" -> e.f.cop # ""
      [] a = "OF_parameter_field_present" -> e.f.of.p
      [] a = "N1_parameter_field_present" -> e.f.n1 # 0
      [] a = "k_parameter_field_present" -> e.f.k # 0
      [] a = "N2_parameter_field_present" -> e.f.n2 # 0
      [] a = "T1_parameter_field_present" -> e.f.t1 # 0
      \* The received field must allow it and the station must be able to.
      [] a = "full_duplex_acceptable" -> c.m.caps[a] /\ e.f.cop = "full"
      [] a = "modulo_128_acceptable" -> c.m.caps[a] /\ e.f.of.m
      [] a = "SREJ_or_REJ_acceptable" -> c.m.caps[a] /\ e.f.of.sr
      \* ax25sdl#165, ax25spec#157 pinned: an offer of the higher mode admits the lower.
      [] a = "SREJ_acceptable" -> c.m.caps[a] /\ (e.f.of.s \/ (RejectOrdered /\ e.f.of.sr))
      [] OTHER -> c.m.caps[a]

(***************************************************************************)
(* Boxes                                                                   *)
(***************************************************************************)

SignalUpper(c, e, verb) == [c EXCEPT !.fx = Append(@, UpFx(verb))]

SignalLower(c, e, verb) ==
    CASE verb = "XID Command" ->
            LET fr == Xid(TRUE, c.pP = 1, c.out)
            IN  [c EXCEPT !.m.lc = fr, !.fx = Append(@, FrameFx(fr, FALSE))]
      [] verb = "Retransmit XID Command" ->
            IF c.m.lc.type = "" THEN Fail(c, "Retransmit XID Command, but no XID command was ever sent")
            ELSE [c EXCEPT !.fx = Append(@, FrameFx(c.m.lc, TRUE))]
      [] verb = "XID Response" ->
            \* ax25spec#129: the response answers the command's poll; as drawn
            \* it carries the pending F, which nothing sets.
            IF ResponseEchoesP /\ e.pf = -1 THEN Fail(c, "XID Response needs the command's P")
            ELSE [c EXCEPT !.fx = Append(@, FrameFx(Xid(FALSE, IF ResponseEchoesP THEN e.pf = 1 ELSE c.pF = 1, c.out), FALSE))]
      [] OTHER -> Fail(c, "signal_lower verb '" \o verb \o "' has no meaning in the MDL interpreter")

\* ax25spec#158, 6.3.2's reading: an absent COP or OF field selects the
\* default; the figures' No arm does nothing.
\* (The runner records refusal paths in refused before AfterPath.)
AfterPath(c, e, path) ==
    IF ~AbsentDefaults THEN c
    ELSE LET noCop == \E i \in 1..Len(path.guard) : path.guard[i] = <<"COP_parameter_field_present", TRUE>>
             noOf == \E i \in 1..Len(path.guard) : path.guard[i] = <<"OF_parameter_field_present", TRUE>>
             c1 == IF noCop THEN [c EXCEPT !.m.v.dup = "half"] ELSE c
         IN  IF noOf THEN [c1 EXCEPT !.m.v.mod = 128, !.m.v.rej = "srej"] ELSE c1

\* The N1, k, N2 and T1 boxes differ only in the parameter's name.
Params == {"N1", "k", "N2", "T1"}
FieldName(p) == CASE p = "N1" -> "n1" [] p = "k" -> "k" [] p = "N2" -> "n2" [] OTHER -> "t1"
TxName(p) == "tx" \o FieldName(p)
RxName(p) == "rx" \o FieldName(p)
AddVerbs(p) == {"Add Receive " \o p \o " Parameter field to XID Command", "Add Receive " \o p \o " Parameter field to XID Response"}
AcceptVerbs(p) == {"Accept Transmit " \o p \o " From XID Command", "Accept Receive " \o p \o " from XID Response"}
DefaultVerbs(p) == {"Set Transmit " \o p \o " to Default", "Set Receive " \o p \o " to Default"}
ParamVerb(verb) == \E p \in Params : verb \in AddVerbs(p) \cup AcceptVerbs(p) \cup DefaultVerbs(p)

ParamBox(c, e, verb) ==
    LET p == CHOOSE q \in Params : verb \in AddVerbs(q) \cup AcceptVerbs(q) \cup DefaultVerbs(q)
    IN  CASE verb \in AddVerbs(p) ->
                [c EXCEPT !.out[FieldName(p)] = c.m.own, !.m.v[RxName(p)] = c.m.own]
          \* The responder's "Accept Transmit p From XID Command" and the
          \* initiator's "Accept Receive p from XID Response" both take the
          \* peer's Receive field as this station's transmit value.
          [] verb \in AcceptVerbs(p) ->
                IF ~e.hasf THEN Fail(c, "'" \o verb \o "' needs the received XID frame's fields")
                ELSE IF e.f[FieldName(p)] = 0 THEN Fail(c, "'" \o verb \o "', but the received frame has no " \o p \o " field")
                ELSE [c EXCEPT !.m.v[TxName(p)] = e.f[FieldName(p)]]
          [] verb = "Set Transmit " \o p \o " to Default" -> [c EXCEPT !.m.v[TxName(p)] = DefaultValue]
          \* ax25spec#130: read as the value this station transmits with.
          [] OTHER -> [c EXCEPT !.m.v[IF ReceiveDefaultIsTransmit THEN TxName(p) ELSE RxName(p)] = DefaultValue]

Processing(c, e, verb) ==
    CASE verb = "P := 1" -> [c EXCEPT !.pP = 1]
      [] verb = "AV := 0" -> IF OneCounter THEN [c EXCEPT !.m.rc = 0] ELSE [c EXCEPT !.m.av = 0]
      [] verb = "RC := RC + 1" -> [c EXCEPT !.m.rc = @ + 1]
      [] verb = "Start TM201" -> [c EXCEPT !.m.tm = "running"]
      [] verb = "Stop TM201" -> [c EXCEPT !.m.tm = "stopped"]
      \* The 1998 figure draws "select requested functions": the box chooses the offer.
      [] verb = "Set Full or Half Duplex" -> [c EXCEPT !.copOffer = IF c.m.caps["full_duplex_acceptable"] THEN "full" ELSE "half"]
      [] verb = "Set Full Duplex" -> [c EXCEPT !.m.v.dup = "full"]
      [] verb = "Set Half Duplex" -> [c EXCEPT !.m.v.dup = "half"]
      [] verb = "Add Receive COP Parameter field to XID Command" ->
            IF c.copOffer = "" THEN Fail(c, "'" \o verb \o "' before Set Full or Half Duplex")
            ELSE [c EXCEPT !.out.cop = c.copOffer]
      [] verb = "Add Receive COP Parameter field to XID Response" -> [c EXCEPT !.out.cop = c.m.v.dup]
      \* One reject mode, the highest the station can do (4.3.3.7's two-bit code; ax25sdl#165).
      [] verb = "Select Required Functions" ->
            LET sr == c.m.caps["SREJ_or_REJ_acceptable"]
            IN  [c EXCEPT !.offer = [p |-> TRUE, m |-> c.m.caps["modulo_128_acceptable"], sr |-> sr, s |-> ~sr /\ c.m.caps["SREJ_acceptable"]],
                          !.hasOffer = TRUE]
      [] verb = "Add Receive OF Parameter field to XID Command" ->
            IF ~c.hasOffer THEN Fail(c, "'" \o verb \o "' before Select Required Functions")
            ELSE [c EXCEPT !.out.of = c.offer]
      [] verb = "Add Receive OF Parameter field to XID Response" ->
            [c EXCEPT !.out.of = [p |-> TRUE, m |-> c.m.v.mod = 128, sr |-> c.m.v.rej = "srej/rej", s |-> c.m.v.rej = "srej"]]
      [] verb = "Set Extended" -> [c EXCEPT !.m.v.mod = 128]
      [] verb = "Set Normal" -> [c EXCEPT !.m.v.mod = 8]
      [] verb = "Set Selective Reject/Reject" -> [c EXCEPT !.m.v.rej = "srej/rej"]
      [] verb = "Set Selective Reject" -> [c EXCEPT !.m.v.rej = "srej"]
      [] verb = "Set Implicit Reject" -> [c EXCEPT !.m.v.rej = "implicit"]
      [] verb = "Set Version 2.0 Defaults" -> [c EXCEPT !.m.v = Defaults20]
      [] verb = "Set Segmentor Off" -> c
      [] ParamVerb(verb) -> ParamBox(c, e, verb)
      [] OTHER -> Fail(c, "processing verb '" \o verb \o "' has no meaning in the MDL interpreter")

=============================================================================
