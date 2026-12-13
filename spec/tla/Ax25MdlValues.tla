--------------------------- MODULE Ax25MdlValues ---------------------------
(***************************************************************************)
(* Hand-written. The value shapes of the Management Data Link pair (C5):   *)
(* what an XID frame's parameter fields, a frame on the air, an input, an  *)
(* effect and a station's view of the negotiated values look like.         *)
(* Parameters are values, not bytes.                                       *)
(* The MDL harness (MdlTwoStation.tla) and every MDL meaning EXTEND this   *)
(* module. It mirrors the records of                                       *)
(* codegen/src/Packet.Sdl.Interpreter/ManagementDataLinkMachine.cs.        *)
(***************************************************************************)
EXTENDS Integers, Sequences, FiniteSets, TLC

\* The Optional Functions field (OfField): present, modulo 128, the third
\* reject mode (selective reject-reject), selective reject.
NoOf == [p |-> FALSE, m |-> FALSE, sr |-> FALSE, s |-> FALSE]

\* The scale of N1, k, N2 and T1 values (MdlValues): only their order
\* matters. A station states its own value as its limit; a refusal falls
\* back to the default; every view starts at the current value.
LowValue == 1
DefaultValue == 2
CurrentValue == 3
OwnValue(s, low) == IF low THEN LowValue ELSE IF s = "A" THEN 5 ELSE 4

\* The parameter fields of an XID frame (XidFields); "" and 0 are absent fields.
NoFields == [cop |-> "", of |-> NoOf, n1 |-> 0, k |-> 0, n2 |-> 0, t1 |-> 0]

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
        txn1 |-> CurrentValue, rxn1 |-> CurrentValue, txk |-> CurrentValue, rxk |-> CurrentValue,
        txn2 |-> CurrentValue, rxn2 |-> CurrentValue, txt1 |-> CurrentValue, rxt1 |-> CurrentValue]
V20 == [V22 EXCEPT !.mod = 8, !.rej = "implicit"]

\* The station record's fixed fields (spec/tla/MdlMeaningInterface.md): the
\* harness reads, seeds or writes them, so every MDL meaning keeps them.
MdlFixedFields == {"st", "tm", "v"}
\* The dispatch context's fields the runner and the harness read or write.
MdlContextFields == {"st", "err", "tid", "arms", "refused", "fx"}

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
