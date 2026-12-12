# MDL and LM: pinned readings and meaning policies

The Management Data Link figures (Annex C5, figc5.1 to figc5.8) are not coherent as drawn: two of their calls bind to nothing, their retry counter has three names, and their response answers the wrong bit. A clean baseline needs a reading of each. This file pins those readings, says what the MDL interpreter (`codegen/src/Packet.Sdl.Interpreter/ManagementDataLinkMachine.cs`) and its TLA+ port (`spec/tla/Ax25MdlMeaning.tla`, `spec/tla/Ax25MdlRunner.tla`) take each verb and atom to mean, and names the calibration row that shows each slip as drawn. The rows are in `codegen/src/Packet.Sdl.TlaCheck/MdlCheck.cs` and `codegen/tests/Packet.Sdl.Explorer.Tests/MdlCalibrationTests.cs`; `docs/tla.md`, "The Management Data Link", lists their verdicts. The Link Multiplexer (C3) policies join this file in a later PR of packet-net/ax25sdl#158.

Like `docs/tla-meaning-policies.md`, this file is withheld from the author of an independent MDL meaning (ax25sdl#158 PR 6).

Evidence for the slips: the 2017 and 2025 figures (`ax25spec/spec-sdl/v2.2/ax25 v2.2 rev 10 Sept 2017.pdf`, the 2025 errata copy the tables are transcribed from) against the 1998 figures (`ax25spec/spec-sdl/v2.2/ax25 v2.2 rev July 1998.pdf`, pages 111 to 118, checked from the PDF text layer for this file).

## Pinned readings

Each reading is an option of both tools (`MdlReadings`, and a constant of `MdlTwoStation.tla`), on by default; off is the figure as drawn.

1. **One retry counter** (ax25spec#126, `OneCounter`). figc5.1 clears `AV := 0`, figc5.2 increments `RC := RC + 1` and tests `AC > NM201?`. Read: one counter. Source: the 1998 figure clears AC and increments RC, so AV is a 2017 typo and the original fault is two names for one counter; C5.1's summary lists only RC. As drawn, AC never moves, so the retries never end: `mdl-126-as-drawn` (two drops, NM201 = 1) fails Termination at A in 5 steps, where the pinned `mdl-loss` is clean (14 states). One more detail follows from the reading: figc5.2 draws `RC := RC + 1` before the decision, and the tables hoist the decision into the transition guard, which is read before the arm runs. As three counters that is harmless (the box does not touch AC); as one counter the decision must see the incremented value, so `AC_gt_NM201` reads `RC + 1 > NM201`. With that, an episode sends at most NM201 retransmissions and the next expiry gives MDL-ERROR (C).
2. **The retransmitting TM201 arm stays in Negotiating** (ax25spec#127, `RetransmitStays`). figc5.2's TM201 expiry No arm (retransmit the XID command, start TM201) ends in Ready. Read: it ends in Negotiating. Source: the 1998 figure ends that arm in "1 negotiating"; the 2017 terminal is a redraw slip. Keyed structurally in both tools: an arm that draws "Retransmit XID Command" ends in Negotiating. As drawn the initiator is back in Ready with TM201 running, so the answer to its retransmission is unexpected: `mdl-127-as-drawn` (one drop) is MDL-ERROR (B) at A in 5 steps, and with property 4 off `mdl-127-as-drawn-undrawn` reaches TM201 expiring in Ready, an undrawn input, in 6. The pinned `mdl-127-pinned` is clean (10 states).
3. **The response carries F = the command's P** (ax25spec#129, `ResponseEchoesP`). figc5.1's XID command arm sets `P := 1` before `XID Response`, while figc5.2 tests `F = 1?` on the response. Read: the response's F is the command's P (here always 1). Source: the 1998 figure draws the same `P <-- 1`, so the slip is original; F := 1 is what the initiator's test needs. As drawn the P staged is not a response's, and the response carries the pending F, which nothing sets: `mdl-129-as-drawn` is MDL-ERROR (D) at A in 3 steps on a clean channel.
4. **Call names bind to the evident subroutine** (ax25spec#131, `BindEvident`). figc5.1 and figc5.2 call "Initiate N1 Negotiation", "Window Negotiation Response", "Complete Classes of Procedures Negotiation" and so on; the subroutine pages declare `Initiate_N1_Notification`, `Window_Notification_Response`, `Complete_COP_Negotiation`. Read: each of the 15 binds to the subroutine it evidently means (the map is in both tools). The three T1 calls bind as drawn: their names are their subroutines' with spaces for underscores, the typographic difference every call site in the JSON has. Source: the 1998 callers name "N1 notification", "window notification", "retry negotiation" and "classes of procedures negotiation", matching the 1998 subroutine boxes; the mismatch is a 2017 redraw slip. As drawn the first call binds to nothing: `mdl-131-as-drawn` is a MachineError at A in 1 step.
5. **Colliding XID commands are saved, as drawn** (ax25spec#132). figc5.2 saves XID command in Negotiating, so when both stations negotiate at once each holds the other's command, neither answers, and both retry. Not re-read: the figure is checked as drawn, and the rows record what follows. Source: the 1998 figure draws the same save. `mdl-collide` is MDL-ERROR (C) at A in 7 steps on a clean channel: A gives up, returns to Ready and answers the commands it held. With property 4 off, `mdl-collide-follow` runs on: every confirm that follows agrees, every episode ends within NM201 retransmissions, and the pair comes to rest (47 states, clean); `mdl-collide-loss` adds one fault (240 states, clean).

## Undrawn inputs (ax25spec#133)

Ready and Negotiating have no "all other" column. An input a state neither draws nor saves gets its own verdict, `UndrawnInput`, not a silent ignore. Negotiating draws or saves all five MDL inputs; Ready has no arm for FRMR or TM201 expiry. (An XID response in Ready is drawn: MDL-ERROR (B).) The option `UndrawnIgnore` reads an undrawn input as "ignore and stay" so the other checks can run past it: nothing happens, except that a TM201 expiry still leaves the timer expired. Rows: `mdl-133-frmr-ready` (an FRMR in Ready, UndrawnInput in 1 step), `mdl-133-frmr-ignored` (the same ignored, clean, 2 states), `mdl-frmr-xid-timer` (see the spec lead below) and `mdl-127-as-drawn-undrawn`.

## Values (parameters are values, not bytes)

- **Duplex, modulus, reject mode** are one value per link. A station's view: duplex half or full, modulus 8 or 128, reject mode implicit, selective (`srej`) or the third mode (`srej/rej`, ax25spec#157).
- **N1, k, N2, T1** each have two views per station: transmit (what it uses towards its peer) and receive (what it last told its peer it can take). A value is a label: `D` the default, `A` or `B` the named station's own value.
- **Before any exchange** both stations hold the values of Set Version 2.2 (half duplex, modulo 128, selective reject, every parameter `D`), or with `Current = v20` those of Set Version 2.0 (modulo 8, implicit reject).
- **An XID frame** carries a field per parameter or none. Classes of Procedures carries a duplex; Optional Functions carries three bits (modulo 128, selective reject-reject, selective reject): in a command what the sender offers (its capabilities), in a response the one selection made; N1, k, N2 and T1 carry a label.

## Capabilities

Each station's capabilities are the table atoms the environment chooses, within a domain each row sets (by default every field requested and every value acceptable, except `SREJ_or_REJ_acceptable`, false: the 2017 text no longer defines that mode): `COP_negotiation_requested`, `OF_negotiation_requested`, `N1_notification_requested`, `k_notification_requested`, `N2_notification_requested`, `T1_negotiation_requested`, `full_duplex_acceptable`, `modulo_128_acceptable`, `SREJ_or_REJ_acceptable`, `SREJ_acceptable`, `transmit_N1_acceptable`, `transmit_k_acceptable`, `transmit_N2_acceptable`, `transmit_T1_acceptable`. The `*_parameter_field_present` atoms are not chosen: they read the received frame. A row with a domain of both values for some atoms starts from every combination; a row that expects a violation starts from exactly one (`MdlCalibrationTests` checks it), so both breadth-first searches meet the same first counterexample.

## What the verbs and atoms mean

- `P_eq_1`, `F_eq_1`: the received frame's P/F bit. `XID_rejected`: the FRMR's reason (an FRMR that rejects an XID reaches only a negotiating station: it answers an XID command).
- `AC_gt_NM201`: reading 1.
- `*_requested`, `transmit_*_acceptable`: the station's capability.
- `full_duplex_acceptable`, `modulo_128_acceptable`, `SREJ_or_REJ_acceptable`, `SREJ_acceptable`: the station's capability and the received field allows it (the command offers it, or the response selected it). So the responder selects from what both can do, and the initiator follows the selection.
- `Set Full or Half Duplex` (Initiate COP): the station's own duplex becomes its preference (full if `full_duplex_acceptable`). `Set Full Duplex`, `Set Half Duplex`, `Set Extended` (modulo 128), `Set Normal` (modulo 8), `Set Selective Reject/Reject`, `Set Selective Reject`, `Set Implicit Reject`: set that view.
- `Select Required Functions`: the Optional Functions offer becomes the station's capabilities. `Add Receive OF Parameter field to XID Command` carries the offer; `... to XID Response` carries the station's selection (its modulus and reject mode after the boxes before it). `Add Receive COP Parameter field ...` carries the station's duplex.
- `Add Receive p Parameter field to XID Command/Response` (p = N1, k, N2, T1): the field carries the station's own label, and its receive view becomes that label.
- `Accept Transmit p From XID Command` (responder) and `Accept Receive p from XID Response` (initiator) both take the peer's Receive field as this station's transmit value: the responder names the variable it sets, the initiator the field it reads. `Set Transmit p to Default` and `Set Receive p to Default`: the transmit view becomes `D`.
- `XID Command`: a command with the pending P (`P := 1` on the request arm) and the fields built; it is kept for `Retransmit XID Command`, which sends it again. `XID Response`: reading 3.
- `Set Version 2.0 Defaults` (figc5.2's FRMR leg): every view goes to the Set Version 2.0 values. `Set Segmentor Off`: nothing (the segmenter is out of scope, ax25sdl#158).
- `Start TM201`, `Stop TM201`: symbolic, as T1 is on the Data Link; an expiry of a timer that is not running is an error.

## The absent field (ax25spec#158)

Baseline: the figures' reading. A "Parameter Field Present?" No arm does nothing, so the current value is kept (4.3.3.7 says the same). Option `AbsentDefaults`: 6.3.2's reading for Classes of Procedures and Optional Functions, the only two it covers: an absent field selects the default, half duplex, and modulo 128 with selective reject (the 2017 text). It is applied after the No path of the Response and Complete subroutines. The check `KeepUnasked` (on by default) says a received XID frame without a field changes no value that field governs. `mdl-158-keep` (both at Set Version 2.0 values, A requests neither field) is clean; `mdl-158-default` is KeepUnasked at B in 2 steps: the responder moves the link from modulo 8 to modulo 128 on a command that did not ask, the case the list calls dangerous on a live link.

## The third reject mode (ax25spec#157)

figc5.4 can select "Selective Reject/Reject", which the Data Link figures cannot run (they have one SREJ Enabled flag). The check `ThirdRejectMode` (off by default) reports a selection of it. `mdl-157-third-mode` (both capable) is ThirdRejectMode at B in 2 steps; `mdl-157-declined` (only A capable) is clean.

## Octet order (ax25spec#213)

One row, no byte modelling: the option `OctetSwap` says the two ends read the multi-octet bit fields in different orders, modelled as a swap at the receive boundary of every XID frame: the half and full duplex bits of Classes of Procedures exchange, and so do the modulo 8 and 128 bits of Optional Functions. (A real octet swap moves other bits as well; this is the smallest swap that changes a negotiated value.) `mdl-213-swap` is Agreement at A in 3 steps (A full duplex at modulo 128, B half duplex at modulo 8); with the same order, `mdl-base` is clean.

## Checks, and the rules that count as clean

- **Agreement** (property 1): on the dispatch in which an initiator reports MDL-NEGOTIATE Confirm, its views and its peer's match: duplex, modulus and reject mode equal, and per parameter each end's transmit view equals the other's receive view.
- **Termination** (property 2): a step bound, which both tools check identically: a Negotiating episode (from the request that opens it) sends at most NM201 retransmissions. With the quiescent-timeout rule and Deadlock it bounds every episode.
- **XidLost** (property 3): an XID frame delivered is consumed by an arm or saved, never dropped as undrawn (reachable only with `UndrawnIgnore`; without it UndrawnInput fires first). Every frame of the pair reaches the peer's MDL by construction; misrouting between machines is PR 3 (ax25spec#160).
- **NoMdlError** (property 4): no MDL-ERROR Indicate (A to E). Rows with channel faults turn it off: a duplicated command is answered twice, and the second answer is an unexpected response.
- **KeepUnasked**, **ThirdRejectMode**: above.
- **Deadlock**: a state with no move that is not at rest (both Ready, nothing in flight, nothing held). The held-input clause cannot fail on these tables (a held input exists only in Negotiating); it guards tables in which Ready saves something.
- **The quiescent-timeout rule**: TM201 expires only once both channels are empty, as T1 does on the Data Link (docs/explorer.md).

Each rule has a seeded broken-table fixture that both tools catch (`codegen/src/Packet.Sdl.TlaCheck/fixtures/README.md`), and in TLC removing each clause from `MdlTwoStation.tla` changes the verdict of the rows that rely on it (`docs/tla.md`, "The Management Data Link").

## Spec leads (not filed)

- figc5.2's FRMR arms (`t05_frmr_response_received_yes` and `_no`) return to Ready without stopping TM201, in 1998 as in 2017, so TM201 later expires in Ready, which has no arm for it: `mdl-frmr-xid-timer`, UndrawnInput at A in 5 steps. A catch-all (ax25spec#133) would hide it; a Stop TM201 on both arms would remove it.
- Initiate COP's `Set Full or Half Duplex` changes the initiator's duplex before any answer, and the error C arm does not restore it: after MDL-ERROR (C) the two ends hold different duplex values (the last state of `mdl-loss-error`: A full, B half).
- A responder that finds a notified value unacceptable sets its transmit value to the default and says nothing in its response, so the initiator's receive view and the responder's transmit view differ: `mdl-n1-refused`, Agreement at A in 3 steps. Harmless only while the default is no larger than the initiator's stated limit.
