--------------------------- MODULE Ax25MdlValues ---------------------------
(***************************************************************************)
(* Hand-written. The value shapes of the Management Data Link pair (C5):   *)
(* what an XID frame's parameter fields, a frame on the air, an input, an  *)
(* effect and a station's view of the negotiated values look like.         *)
(* Parameters are values, not bytes (docs/mdl-lm-policies.md, "Values").   *)
(* The MDL harness (MdlTwoStation.tla) and every MDL meaning EXTEND this   *)
(* module. It mirrors the records of                                       *)
(* codegen/src/Packet.Sdl.Interpreter/ManagementDataLinkMachine.cs.        *)
(***************************************************************************)
EXTENDS Integers, Sequences, FiniteSets, TLC

\* The Optional Functions field (OfField): present, modulo 128, the third
\* reject mode (selective reject-reject), selective reject.
NoOf == [p |-> FALSE, m |-> FALSE, sr |-> FALSE, s |-> FALSE]

\* The parameter fields of an XID frame (XidFields). A notification or
\* negotiation value is a label: "D" the default, "A" or "B" the named
\* station's own value; "" is an absent field.
NoFields == [cop |-> "", of |-> NoOf, n1 |-> "", k |-> "", n2 |-> "", t1 |-> ""]

\* A frame on the air (XidFrame): "XID" or "FRMR", command or response, the
\* P or F bit, the fields, and for an FRMR whether it rejects an XID.
Xid(cmd, pf, f) == [type |-> "XID", cmd |-> cmd, pf |-> pf, f |-> f, rej |-> FALSE]
NoFrame == [type |-> "", cmd |-> FALSE, pf |-> FALSE, f |-> NoFields, rej |-> FALSE]

\* An input (MdlInput): pf and rej are 1, 0, or -1 when the input carries
\* none; hasf says the input carries a frame's fields at all.
Ev(ev) == [ev |-> ev, pf |-> -1, hasf |-> FALSE, f |-> NoFields, rej |-> -1]
B2I(b) == IF b THEN 1 ELSE 0

\* The input a received frame raises (MdlInput.FromFrame).
FrameEv(fr) ==
    IF fr.type = "FRMR"
    THEN [ev |-> "FRMR_response_received", pf |-> B2I(fr.pf), hasf |-> TRUE, f |-> NoFields, rej |-> B2I(fr.rej)]
    ELSE [ev |-> IF fr.cmd THEN "XID_command_received" ELSE "XID_response_received",
          pf |-> B2I(fr.pf), hasf |-> TRUE, f |-> fr.f, rej |-> -1]

\* One effect of a dispatch: a frame to the lower layer (re marks a
\* retransmission) or a signal to layer 3.
FrameFx(fr, re) == [kind |-> "frame", frame |-> fr, re |-> re, prim |-> ""]
UpFx(p) == [kind |-> "up", frame |-> NoFrame, re |-> FALSE, prim |-> p]

\* A station's view of the negotiated values (MdlViews): duplex, modulus,
\* reject mode, and per parameter its transmit and receive views.
V22 == [dup |-> "half", mod |-> 128, rej |-> "srej",
        txn1 |-> "D", rxn1 |-> "D", txk |-> "D", rxk |-> "D", txn2 |-> "D", rxn2 |-> "D", txt1 |-> "D", rxt1 |-> "D"]
V20 == [V22 EXCEPT !.mod = 8, !.rej = "implicit"]

\* The capabilities a station starts with, by table atom
\* (ManagementDataLinkMachine.CapabilityAtoms).
CapAtoms ==
    {"COP_negotiation_requested", "OF_negotiation_requested", "N1_notification_requested",
     "k_notification_requested", "N2_notification_requested", "T1_negotiation_requested",
     "full_duplex_acceptable", "modulo_128_acceptable", "SREJ_or_REJ_acceptable", "SREJ_acceptable",
     "transmit_N1_acceptable", "transmit_k_acceptable", "transmit_N2_acceptable", "transmit_T1_acceptable"}

\* Record an error on a dispatch context; the first one wins.
Fail(c, msg) == IF c.err = "" THEN [c EXCEPT !.err = msg] ELSE c

=============================================================================
