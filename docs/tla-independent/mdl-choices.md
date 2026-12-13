# Independent MDL meaning: choices and sources

What `spec/tla/Ax25MdlMeaningIndependent.tla` does for each verb, atom and behaviour that needed a decision, and why. Sources: the July 1998 edition (`spec-sdl/v2.2/ax25 v2.2 rev July 1998.pdf`, "1998"), the 4 Oct 2025 errata edition (`spec-sdl/v2.2-errata/ax.25 v2.2 rev 4 Oct 2025.pdf`, "2025"), the 2025 figures as transcribed (`spec-sdl/v2.2-errata/management-data-link/yaml`, the tables), and the interface (`spec/tla/MdlMeaningInterface.md`). Page numbers are the printed page numbers. The 2017 edition's figures are images only and were not compared.

"Settled" means the specification decides it; "judged" means I chose between readings.

## State kept

- Station record: `st`, `tm`, `v` (fixed); `own`, `caps` (as seeded); `rc` (the retry count); `xcmd` (the XID command last sent). Persist clears `rc` and `xcmd` in Ready, where they have no use, so the record is canonical (C14).
- Per-dispatch scratch: `odup`, `oof` (the offer chosen at initiation), `xf`, `rf` (the fields of the command or response being built), `pbit` (P := 1), `bumped` (RC := RC + 1 has run).

## Choices

**C1. Two roles read from the event.** A Response subroutine runs on `XID_command_received` (this station is the responder) and a Complete subroutine on `XID_response_received` (the initiator). Atoms that read the received frame read `e.f` in both. Settled by the tables (C5.1, C5.2).

**C2. Unknown verbs and atoms fail.** Any verb or atom not listed below fails the dispatch with a message; capability atoms missing from `caps` fail too. Interface requirement.

**C3. `P_eq_1`, `F_eq_1`.** True when the received frame's P/F bit is 1 (`e.pf = 1`); an error for an input that is not a received frame. Settled: C5.1 "P == 1?", C5.2 "F == 1?", error codes A and D (1998 p.110; 2025 p.104).

**C4. `AC_gt_NM201`, `AV := 0`, `RC := RC + 1`.** AC, AV and RC are one counter, the retry count. Only RC is listed under flags/variables (1998 p.110, 2025 p.104); the 1998 C5.1 figure draws "AC <-- 0" where the 2025 figure draws "AV := 0", and C5.2 draws "AC > NM201?" right after "RC <-- RC+1". So `AV := 0` sets RC to 0, `RC := RC + 1` adds one. The figure increments before it asks; the runner asks first (interface concern 1), so the atom answers `RC + 1 > NM201` until the box has run in this dispatch, then `RC > NM201`. Result: NM201 retransmissions, then MDL-ERROR (C) on expiry NM201 + 1, which matches "maximum number of retries of the XID command". Alternatives: AV as an unrelated variable (no source names one), or asking before incrementing (one extra retry, contradicting the drawn order). Judged (the identification of AC/AV with RC); the order is settled by the figure.

**C5. `XID_rejected`.** True when the received FRMR rejects an XID frame (`e.rej = 1`); an error for any other input. Settled: C5.2 "XID Rejected?", C5.3 prose "respond with an FRMR of the XID command".

**C6. Responder's `full_duplex_acceptable`, `modulo_128_acceptable`, `SREJ_or_REJ_acceptable`, `SREJ_acceptable`.** The station's capability AND what the received command offers: full duplex only if the command asks for full; modulo 128 only if the command offers it; SREJ/REJ only if offered; SREJ if the command offers SREJ or SREJ/REJ. Source: 6.3.2 "reverts to half-duplex if either TNC cannot support full-duplex (i.e., if the XID command requests full-duplex and the receiving TNC can only support half-duplex ...)" and "Function reverts to the lesser of the selection offered in the XID command and XID response frames. Ordering is (highest to lowest): selective reject-reject, selective reject and implicit reject: Modulo 128 and modulo 8" (1998 p.37; 2025 p.42). Alternative: capability only (the 2025 figure text "Full Duplex Acceptable ?" alone), which could select full duplex or modulo 128 when the peer offered less. Interface concern 6 leaves this to the meaning. Judged.

**C7. Initiator's same four atoms.** The station's capability AND what the received response selected (same frame test as C6). Source: the 1998 figures ask "full-duplex selected?" (C5.8, p.118), "SREJ & REJ selected?" and "SREJ selected?" (C5.7, p.117) on the complete side, i.e. they read the response; the 2025 figures reuse the "acceptable" names. The AND with the capability only matters for a peer that answers with more than was offered. Alternatives: response only (1998 wording), capability only (2025 wording). Judged.

**C8. `*_parameter_field_present`.** True when the received XID frame carries the field (`cop # ""`, `of.p`, value non-zero); an error for an input that is not an XID frame. Settled (C5.3 to C5.8).

**C9. `*_negotiation_requested`, `*_notification_requested`.** The station's fixed capability answer. Settled by the interface (the harness supplies them).

**C10. `transmit_p_acceptable`, both roles.** The station's fixed capability answer only, not compared with the received value. The values are abstract, so there is no basis in the text to judge a stated limit unacceptable by size. Interface concern 6. Judged.

**C11. TM201 not stopped on the FRMR legs.** C5.2 draws no "stop TM201" on either FRMR branch, so the timer keeps running into Ready, where no column takes its expiry. I left it as drawn: under SDL an unhandled signal is discarded, which the harness's ignore option models; otherwise the harness reports an undrawn input, which is a real gap in the figure. Alternative: stop TM201 on any FRMR in Arrive (the exchange is over either way). Judged.

**C12. `Start TM201`, `Stop TM201`, expiry.** `tm` becomes `"running"`, `"stopped"`; a `TM201_expiry` input sets `"expired"` in Arrive (the timer has run out), so the error (C) branch leaves it `"expired"`. Settled except the arrival effect, which is judged.

**C13. `Retransmit XID Command`.** Resends the XID command last sent (fields and P = 1 unchanged), marked as a retransmission. The command is kept in the station record from the `XID Command` box. Source: the verb itself; 6.3.2 and C5.3 say one command/response exchange, so the same offer. Alternative: rebuild the offer from current capabilities (same result here, since capabilities are fixed). Settled in substance.

**C14. Canonical record.** `rc` and `xcmd` are zeroed in Ready; every path into Negotiating sets them afresh (`AV := 0`, `XID Command`). Interface requirement.

**C15. `P := 1`, `XID Command`, `XID Response`.** `P := 1` sets the P/F bit of the frame the dispatch sends; `XID Command` sends a command with that bit and the fields built by the Add boxes; `XID Response` sends a response with that bit (so F = 1) and the response fields. Settled: C5.1, error codes A and D.

**C16. `Set Segmentor Off`.** No effect on any field: the segmenter is outside the MDL and no view holds it (6.3.2 "enables the use of the segmenter/reassembler" names it only as a consequence). Bound as a no-op so it does not fail. Judged.

**C17. `Set Version 2.0 Defaults`.** Half duplex, modulo 8, implicit reject, and all eight parameter views (transmit and receive) at `DefaultValue`. Source: 6.3.2 "Defaults for the negotiated parameters for use with a previous version of AX.25" (1998 p.37; 2025 p.42 "version 2.0 or lower"). Both views, because a version 2.0 peer uses the defaults in both directions. The 1998 and 2025 lists differ on k (4 against 7); the abstract scale has one default (interface concern 10). Settled except the both-views part, judged.

**C18. `Set Full or Half Duplex`, `Select Required Functions` (initiator).** Choose what to offer, without changing the views: full if the station can do full duplex, else half; modulo 128 if capable; the highest reject mode capable (SREJ/REJ, else SREJ, else implicit). The views change only on completion, from the response. Source: 1998 C5.8/C5.7 "select requested functions" / "select required functions" then "add ... parameter field to XID command"; 6.3.2 "The XID command frame contains a set of values acceptable to the originating TNC ... Both TNCs set themselves up based on the values used in the XID response". Alternative: set the views at once (then a response without the field would leave the two stations disagreeing). Judged.

**C19. `Add Receive COP/OF Parameter field to XID Response`.** The field states the views just set by the preceding Set boxes (the responder's selection). Settled by order in C5.3/C5.4 and 6.3.2 "places these values in the XID response".

**C20. `Add Receive p Parameter field to XID Command` / `... to XID Response`.** The field carries `own`, and the station's receive view for p becomes `own` at once. Source: 4.3.3.7 and 6.3.2 describe the Receive fields as the sender notifying its own limit ("the maximum size ... it will handle without error"); interface concern 7 says the receive views hold what the station stated. The initiator commits when it sends, not on completion, so the limit it stated is in force whatever the response carries. Alternative: commit on completion (then a response without the field would leave the peer transmitting to a limit the initiator never adopted). Judged (timing).

**C21. `Accept Transmit p From XID Command`, `Accept Receive p from XID Response`.** Set this station's transmit view of p to the value in the received field, the peer's stated receive limit. Source: 6.3.2 "A transmitting TNC may not exceed this size"; 1998 C5.3/C5.4 "change to new TX N1 from XID command", "change to new TX k from XID response"; interface concern 4. For T1 and N2 the prose says "Function reverts to the greater of the values offered in the XID command and XID response frames" (6.3.2), and the 1998 figures C5.5/C5.6 draw "select and change to smaller T1/N2" on refusal; I followed the 2025 figures, which use the same accept verbs for all four parameters, because "greater of" contradicts the transmit/receive reading the interface fixes (a station's receive view would then not bound the peer). Alternatives: max of field and own for T1/N2 (prose), min of field and own (a cautious transmitter). Judged.

**C22. `Set Transmit p to Default` (responder), `Set Receive p to Default` (initiator).** Both set the station's transmit view of p to `DefaultValue`, leaving the receive view as stated. The responder's verb is plain. For the initiator, the 2025 figures say "Set Receive p to Default", but the 1998 figures draw "set TX N1 to default" (C5.3, p.113) and "change to default TX k" (C5.4, p.114) on the same branch; I read "Receive p" as the value taken from the response's Receive field, which governs this station's transmitting. Setting the receive view instead would also break the bound the peer relies on (it already accepted the stated limit). Interface concern 3 forces the same answer through the Agreement check. Judged, with 1998 support.

**C23. MDL-ERROR and confirm signals.** `MDL_NEGOTIATE_confirm` and `MDL_ERROR_indicate_A` to `_E` go to layer 3 as spelled. E is drawn on C5.2 but not in the error code list (1998 p.110; 2025 p.104); I emit it as drawn. Settled by the figure.

**C24. `AfterPath`.** No bookkeeping. `refused` is the runner's.

## Places where the figures are silent or odd, left as drawn

- **FRMR not rejecting an XID** (C5.2 t05 "No"): goes to Ready with no signal, so an outstanding MDL-NEGOTIATE Request is answered by nothing. Left as drawn.
- **XID response with F = 0** (C5.2 t04 "No"): MDL-ERROR (D) and stays Negotiating with TM201 running, so retries continue. Left as drawn.
- **TM201 after an FRMR**: see C11.
- **Retransmitting arm's next state**: the 2025 figure names Ready; 1998 names Negotiating. The runner option decides (interface concern 2); the meaning has no say.

## Where the interface forced an answer

- Concern 1 forced C4's "answer as if incremented" inside `AtomValue`.
- Concern 3 and 4 fix which view the Accept and Set-to-Default verbs touch (C21, C22); my reading from the 1998 figures agrees.
- Concern 5 rules out reading an absent field as selecting a default, though 6.3.2 says "If this parameter field is not present, the default half-duplex operation is selected" and "If this parameter field is absent, the default function ... selected", against 4.3.3.7 "If this parameter field is not present, the current values are retained" and "An omitted parameter field assumes the currently negotiated value". I follow 4.3.3.7 (keep current), which the tables' "no field" paths with no actions also express.
- Concern 7 ("own" is the stated value for all four parameters) fixes what each Receive field carries (C20).
