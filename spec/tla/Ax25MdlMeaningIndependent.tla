-------------------- MODULE Ax25MdlMeaningIndependent ----------------------
(***************************************************************************)
(* Hand-written. An independent meaning of the Management Data Link (AX.25 *)
(* v2.2 Annex C5, figures C5.1 to C5.8) against spec/tla/                  *)
(* MdlMeaningInterface.md, read from the specification alone: sections    *)
(* 4.3.3.7 and 6.3.2, Annex C5, the 2025 figures (the tables) and the     *)
(* 1998 figures. Every choice and its source is in                         *)
(* docs/mdl-independent/choices.md; the comments name the choice (Cn).     *)
(*                                                                         *)
(* Station record: the fixed fields st, tm, v; own (the value the station  *)
(* states for N1, k, N2, T1); caps (the capability answers); rc (the       *)
(* retry count, RC, which the figures also call AC and AV); xcmd (the XID  *)
(* command last sent, for Retransmit XID Command). rc and xcmd are only   *)
(* meaningful in Negotiating, so Persist clears them in Ready (canonical). *)
(*                                                                         *)
(* Per-dispatch scratch: odup and oof (the duplex and optional functions   *)
(* chosen to offer), xf and rf (the fields of the XID command and response *)
(* being built), pbit (P := 1), bumped (RC := RC + 1 has run).            *)
(***************************************************************************)
EXTENDS Ax25MdlValues

CONSTANT NM201

Params == {"N1", "k", "N2", "T1"}

\* The view and frame field names of a parameter.
TxField(p) == CASE p = "N1" -> "txn1" [] p = "k" -> "txk" [] p = "N2" -> "txn2" [] p = "T1" -> "txt1"
RxField(p) == CASE p = "N1" -> "rxn1" [] p = "k" -> "rxk" [] p = "N2" -> "rxn2" [] p = "T1" -> "rxt1"
FrField(p) == CASE p = "N1" -> "n1" [] p = "k" -> "k" [] p = "N2" -> "n2" [] p = "T1" -> "t1"

UpperVerbs ==
    {"MDL_NEGOTIATE_confirm", "MDL_ERROR_indicate_A", "MDL_ERROR_indicate_B",
     "MDL_ERROR_indicate_C", "MDL_ERROR_indicate_D", "MDL_ERROR_indicate_E"}

XidEvents == {"XID_command_received", "XID_response_received"}

(***************************************************************************)
(* Station record and context                                              *)
(***************************************************************************)

NewStation(own, caps, cur) ==
    [st |-> "Ready", tm |-> "stopped", v |-> cur,
     own |-> own, caps |-> caps, rc |-> 0, xcmd |-> NoFrame]

Begin(m, e) ==
    [st |-> m.st, tm |-> m.tm, v |-> m.v,
     own |-> m.own, caps |-> m.caps, rc |-> m.rc, xcmd |-> m.xcmd,
     odup |-> "", oof |-> NoOf, xf |-> NoFields, rf |-> NoFields,
     pbit |-> FALSE, bumped |-> FALSE,
     err |-> "", tid |-> "", arms |-> {}, refused |-> {}, fx |-> <<>>]

\* Canonical: rc and xcmd only matter while Negotiating (C14).
Persist(c) ==
    [st |-> c.st, tm |-> c.tm, v |-> c.v, own |-> c.own, caps |-> c.caps,
     rc |-> IF c.st = "Ready" THEN 0 ELSE c.rc,
     xcmd |-> IF c.st = "Ready" THEN NoFrame ELSE c.xcmd]

\* TM201 expiry: the timer is no longer running (C12). Nothing else
\* happens on arrival.
Arrive(c, e) ==
    IF e.ev = "TM201_expiry" THEN [c EXCEPT !.tm = "expired"] ELSE c

(***************************************************************************)
(* Atoms                                                                   *)
(***************************************************************************)

FieldPresent(f, a) ==
    CASE a = "COP_parameter_field_present" -> f.cop # ""
      [] a = "OF_parameter_field_present" -> f.of.p
      [] a = "N1_parameter_field_present" -> f.n1 # 0
      [] a = "k_parameter_field_present" -> f.k # 0
      [] a = "N2_parameter_field_present" -> f.n2 # 0
      [] a = "T1_parameter_field_present" -> f.t1 # 0

FieldAtoms ==
    {"COP_parameter_field_present", "OF_parameter_field_present", "N1_parameter_field_present",
     "k_parameter_field_present", "N2_parameter_field_present", "T1_parameter_field_present"}

\* The capability atoms that also read the received frame (C6, C7): the
\* lesser of what the frame offers or selects and what the station can do.
FrameCapAtoms == {"full_duplex_acceptable", "modulo_128_acceptable", "SREJ_or_REJ_acceptable", "SREJ_acceptable"}

FrameAllows(f, a) ==
    CASE a = "full_duplex_acceptable" -> f.cop = "full"
      [] a = "modulo_128_acceptable" -> f.of.m
      [] a = "SREJ_or_REJ_acceptable" -> f.of.sr
      [] a = "SREJ_acceptable" -> f.of.s \/ f.of.sr

AtomError(c, e, a) ==
    CASE a \in {"P_eq_1", "F_eq_1"} ->
            IF e.pf = -1 THEN "atom '" \o a \o "' needs a received frame's P/F bit" ELSE ""
      [] a = "XID_rejected" ->
            IF e.rej = -1 THEN "atom 'XID_rejected' needs a received FRMR" ELSE ""
      [] a = "AC_gt_NM201" -> ""
      [] a \in FieldAtoms \cup FrameCapAtoms ->
            IF e.ev \notin XidEvents THEN "atom '" \o a \o "' needs a received XID frame" ELSE ""
      [] a \in CapAtoms ->
            IF a \in DOMAIN c.caps THEN "" ELSE "capability atom '" \o a \o "' has no answer"
      [] OTHER -> "guard atom '" \o a \o "' has no binding"

AtomValue(c, e, a) ==
    CASE a \in {"P_eq_1", "F_eq_1"} -> e.pf = 1                            \* C3
      [] a = "XID_rejected" -> e.rej = 1                                  \* C5
      \* C4: the figure increments RC before asking; the guard is asked first.
      [] a = "AC_gt_NM201" -> (IF c.bumped THEN c.rc ELSE c.rc + 1) > NM201
      [] a \in FieldAtoms -> FieldPresent(e.f, a)                         \* C8
      [] a \in FrameCapAtoms -> c.caps[a] /\ FrameAllows(e.f, a)          \* C6, C7
      [] a \in CapAtoms -> c.caps[a]                                      \* C9, C10
      [] OTHER -> FALSE

(***************************************************************************)
(* Processing                                                              *)
(***************************************************************************)

\* The parameters p for which verb = pre \o p \o post.
PV(verb, pre, post) == {p \in Params : verb = pre \o p \o post}
OneOf(S) == CHOOSE p \in S : TRUE

\* The optional functions field describing the station's current views.
OfOfViews(v) == [p |-> TRUE, m |-> v.mod = 128, sr |-> v.rej = "srej/rej", s |-> v.rej = "srej"]

\* Version 2.0 defaults (6.3.2): half duplex, implicit reject, modulo 8,
\* and every parameter at its default, both views (C17).
V20Defaults(v) ==
    [v EXCEPT !.dup = "half", !.mod = 8, !.rej = "implicit",
              !.txn1 = DefaultValue, !.rxn1 = DefaultValue, !.txk = DefaultValue, !.rxk = DefaultValue,
              !.txn2 = DefaultValue, !.rxn2 = DefaultValue, !.txt1 = DefaultValue, !.rxt1 = DefaultValue]

Processing(c, e, verb) ==
    LET addC == PV(verb, "Add Receive ", " Parameter field to XID Command")
        addR == PV(verb, "Add Receive ", " Parameter field to XID Response")
        accT == PV(verb, "Accept Transmit ", " From XID Command")
        accR == PV(verb, "Accept Receive ", " from XID Response")
        setT == PV(verb, "Set Transmit ", " to Default")
        setR == PV(verb, "Set Receive ", " to Default")
    IN
    CASE verb = "P := 1" -> [c EXCEPT !.pbit = TRUE]                                    \* C15
      [] verb = "AV := 0" -> [c EXCEPT !.rc = 0]                                        \* C4
      [] verb = "RC := RC + 1" -> [c EXCEPT !.rc = @ + 1, !.bumped = TRUE]              \* C4
      [] verb = "Start TM201" -> [c EXCEPT !.tm = "running"]                            \* C12
      [] verb = "Stop TM201" -> [c EXCEPT !.tm = "stopped"]
      \* C18: the initiator chooses its offer; the views change on completion.
      [] verb = "Set Full or Half Duplex" ->
            [c EXCEPT !.odup = IF c.caps["full_duplex_acceptable"] THEN "full" ELSE "half"]
      [] verb = "Select Required Functions" ->
            LET sr == c.caps["SREJ_or_REJ_acceptable"]
            IN  [c EXCEPT !.oof = [p |-> TRUE, m |-> c.caps["modulo_128_acceptable"],
                                   sr |-> sr, s |-> ~sr /\ c.caps["SREJ_acceptable"]]]
      [] verb = "Set Full Duplex" -> [c EXCEPT !.v.dup = "full"]
      [] verb = "Set Half Duplex" -> [c EXCEPT !.v.dup = "half"]
      [] verb = "Set Extended" -> [c EXCEPT !.v.mod = 128]
      [] verb = "Set Normal" -> [c EXCEPT !.v.mod = 8]
      [] verb = "Set Selective Reject/Reject" -> [c EXCEPT !.v.rej = "srej/rej"]
      [] verb = "Set Selective Reject" -> [c EXCEPT !.v.rej = "srej"]
      [] verb = "Set Implicit Reject" -> [c EXCEPT !.v.rej = "implicit"]
      [] verb = "Set Version 2.0 Defaults" -> [c EXCEPT !.v = V20Defaults(@)]          \* C17
      [] verb = "Set Segmentor Off" -> c                                                \* C16
      [] verb = "Add Receive COP Parameter field to XID Command" ->
            IF c.odup = "" THEN Fail(c, "COP field added to the XID command before a duplex was chosen")
            ELSE [c EXCEPT !.xf.cop = c.odup]
      [] verb = "Add Receive COP Parameter field to XID Response" -> [c EXCEPT !.rf.cop = c.v.dup]   \* C19
      [] verb = "Add Receive OF Parameter field to XID Command" ->
            IF ~c.oof.p THEN Fail(c, "OF field added to the XID command before functions were selected")
            ELSE [c EXCEPT !.xf.of = c.oof]
      [] verb = "Add Receive OF Parameter field to XID Response" -> [c EXCEPT !.rf.of = OfOfViews(c.v)]  \* C19
      \* C20: a station states its own value and holds itself to it.
      [] addC # {} -> LET p == OneOf(addC) IN [c EXCEPT !.xf[FrField(p)] = c.own, !.v[RxField(p)] = c.own]
      [] addR # {} -> LET p == OneOf(addR) IN [c EXCEPT !.rf[FrField(p)] = c.own, !.v[RxField(p)] = c.own]
      \* C21: transmit within the limit the peer stated.
      [] accT # {} -> LET p == OneOf(accT) IN [c EXCEPT !.v[TxField(p)] = e.f[FrField(p)]]
      [] accR # {} -> LET p == OneOf(accR) IN [c EXCEPT !.v[TxField(p)] = e.f[FrField(p)]]
      [] setT # {} -> LET p == OneOf(setT) IN [c EXCEPT !.v[TxField(p)] = DefaultValue]
      \* C22: the initiator's refusal sets the value it transmits with.
      [] setR # {} -> LET p == OneOf(setR) IN [c EXCEPT !.v[TxField(p)] = DefaultValue]
      [] OTHER -> Fail(c, "processing verb '" \o verb \o "' has no binding")

(***************************************************************************)
(* Signals                                                                 *)
(***************************************************************************)

SignalUpper(c, e, verb) ==
    IF verb \in UpperVerbs THEN [c EXCEPT !.fx = Append(@, UpFx(verb))]
    ELSE Fail(c, "signal_upper verb '" \o verb \o "' has no binding")

SignalLower(c, e, verb) ==
    CASE verb = "XID Command" ->                                                        \* C15
            LET fr == Xid(TRUE, c.pbit, c.xf)
            IN  [c EXCEPT !.fx = Append(@, FrameFx(fr, FALSE)), !.xcmd = fr]
      [] verb = "Retransmit XID Command" ->                                             \* C13
            IF c.xcmd.type # "XID" THEN Fail(c, "no XID command to retransmit")
            ELSE [c EXCEPT !.fx = Append(@, FrameFx(c.xcmd, TRUE))]
      [] verb = "XID Response" ->
            [c EXCEPT !.fx = Append(@, FrameFx(Xid(FALSE, c.pbit, c.rf), FALSE))]
      [] OTHER -> Fail(c, "signal_lower verb '" \o verb \o "' has no binding")

AfterPath(c, e, path) == c

=============================================================================
