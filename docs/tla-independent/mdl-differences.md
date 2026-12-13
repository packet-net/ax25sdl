# Where the two MDL meanings differ (packet-net/ax25sdl#158 PR 6)

The existing Management Data Link meaning (`spec/tla/Ax25MdlMeaning.tla`, A, a port of the MDL interpreter, readings in `docs/mdl-lm-policies.md`) and the independent one (`spec/tla/Ax25MdlMeaningIndependent.tla`, B, written in a stripped copy of the repository from the spec text, the figures and `spec/tla/MdlMeaningInterface.md` alone; choices C1 to C24 in `docs/tla-independent/mdl-choices.md`) were run side by side with `TlaCheck --lockstep --mdl-meaning Ax25MdlMeaningIndependent --lockstep-iterate 8` (docs/tla.md, "Lockstep for the Management Data Link"). A drives the system and B shadows it; after every dispatch the lockstep compares the error flag, the effects (XID frames with every field and the retransmission mark, signals to layer 3), the state, TM201, every field of the views, and the refusals.

Verdict classes, as for the Data Link (`differences.md`), given by the second reader (the review of packet-net/ax25sdl#164):

- **(a)** the existing meaning misreads the spec;
- **(b)** the independent meaning misreads the spec;
- **(c)** the spec is genuinely ambiguous or silent, or its figure and prose disagree;
- **(d)** an artefact of the harness, the interface or a row's option.

Neither meaning module is changed here; the independent module is the author's file, unedited.

## Counts

- Rows run in lockstep: 93 (49 MDL against MDL, 44 Data Link rows with the MDL coupled, the Link Multiplexer rows with the MDL as a client among them), up to eight runs per row. CI run 49115217885 (tla-independent workflow on the pull request, branch head 609c58e), and the same on the 49 MDL rows locally.
- Rows on which the two meanings never differed: 86, including all 44 coupled rows and every MDL row on the existing meaning's pinned readings.
- Rows with at least one difference: 7, all MDL against MDL.
- Distinct signatures: 6, one per difference below. M3 to M6 appear only on rows that switch one of the existing meaning's readings to the figure as drawn; on those points B agrees with the pinned reading.

## Update, 13 December 2026: M1 and M2 fixed (packet-net/ax25sdl#165, #158 PR 7)

The second reader's verdict (a) on M1 and M2 is acted on in the reference meaning, in `Ax25MdlMeaning.tla` and the C# interpreter together: Select Required Functions offers one reject mode, the highest the station can do (M1), and under the new pinned reading 8, `RejectOrdered` (`docs/mdl-lm-policies.md`; ax25spec#157, the 1998 ordering), `SREJ_acceptable` admits an offer or selection of selective reject-reject (M2), and a station able to do selective reject-reject but not selective reject is not seeded. The independent module is unchanged. Lockstep on the PR's head (tla-independent run 49135658512, `--lockstep-iterate 8`): 95 rows (the MDL rows are now 51), 90 the same throughout, 5 with a difference, no errors; M1 and M2 appear on no row. The five are M3 to M6 as before, and one new row option, `mdl-157-as-drawn` (reading 8 off): `Ready / XID_command_received / fx, v.rej`, A (as drawn) answers implicit reject where B takes the selective reject the offer admits; (d), a row option whose spec side is ax25spec#157. On every default row the two meanings now agree. The table and the sections below are the PR 6 record, kept as found.

## The differences

| | Difference | Rows | Verdict |
| --- | --- | --- | --- |
| M1 | The initiator's Optional Functions offer: A offers every reject mode the station can do (selective reject-reject and selective reject both set); B offers only the highest | `mdl-157-third-mode`, `mdl-157-declined`, `mdl-caps-of` | (a): 4.3.3.7 (1998 p.25) encodes the reject mode as one two-bit code, 6.3.2 says "lesser of the selection offered", and 1998 C5.7 asks "SREJ & REJ selected?" then "SREJ selected?"; the field is one selection, and A's offer with both bits set cannot be sent |
| M2 | The responder's `SREJ_acceptable` when the command offers selective reject-reject but not selective reject: A false (reads the SREJ bit only), B true (the higher offer includes it) | `mdl-caps-of` | (a) against 1998: that ordering puts selective reject-reject above selective reject, so offering it admits selective reject; 2017 and 2025 dropped the mode (ax25spec#157) |
| M3 | The XID response's F bit with the existing meaning's "response echoes P" reading off: A sends F = 0, B sends F = 1 | `mdl-129-as-drawn` | (d) row option; spec side ax25spec#129 |
| M4 | AC, AV and RC as three counters (the existing meaning's reading off): A retries again, B gives up with MDL-ERROR (C) | `mdl-126-as-drawn` | (d) row option; spec side ax25spec#126, (c) |
| M5 | The initiator's "Set Receive N1 to Default" with the existing meaning's reading off: A sets the receive view, B the transmit view | `mdl-130-as-drawn` | (d) row option; 1998 C5.3 p.114 draws "set TX N1 to default", so both meanings are right; spec side ax25spec#130 |
| M6 | An absent Optional Functions field with the existing meaning's "absent selects the default" option on: A moves to modulo 128 with selective reject, B keeps the current values | `mdl-158-default` | (d) row option on a real prose conflict, ax25spec#158 |

### M1. What the initiator's Optional Functions field offers

- **Signature.** `Ready / MDL_NEGOTIATE_request / fx`.
- **Minimal trace.** Row `mdl-157-third-mode`, 1 step: A, in Ready, takes `t01_mdl_negotiate_request` (both meanings). A station able to do modulo 128, selective reject-reject and selective reject.
- **Existing (A).** XID command with OF `[p, m, sr, s]` = all TRUE: the offer is the station's capabilities, every mode it can do.
- **Independent (B).** OF with `m` and `sr` TRUE, `s` FALSE: the highest reject mode the station can do, and no other.
- **A's source.** `docs/mdl-lm-policies.md`, "What the verbs and atoms mean": "Select Required Functions: the Optional Functions offer becomes the station's capabilities", and "Values": "in a command what the sender offers (its capabilities), in a response the one selection made".
- **B's source.** C18: 1998 figures C5.7/C5.8 "select required functions", then "add ... parameter field to XID command"; 6.3.2's ordering of the reject modes ("selective reject-reject, selective reject and implicit reject") and "Function reverts to the lesser of the selection offered", read as one offered selection.
- **What it changes.** Against a responder that reads the SREJ bit alone (A's responder), B's offer from a station that can do both modes leaves the link at implicit reject where A's would reach selective reject.

### M2. Whether an offer of selective reject-reject also offers selective reject

- **Signature.** `Ready / XID_command_received / fx, v.rej`.
- **Minimal trace.** Row `mdl-caps-of`, 2 steps: 1. A requests (`t01_mdl_negotiate_request`) as a station that can do selective reject-reject but not selective reject, so A's command offers OF `[p, sr]` only; 2. B, which can do selective reject but not selective reject-reject, receives it and takes `t02_xid_command_received_yes`.
- **Existing (A).** `SREJ_acceptable` false, OF Negotiation Response path `..._no_no` (implicit reject): the response carries OF with no reject bit, `v.rej = "implicit"`.
- **Independent (B).** `SREJ_acceptable` true, path `..._no_yes`: the response carries OF `[p, s]`, `v.rej = "srej"`.
- **A's source.** `docs/mdl-lm-policies.md`, "What the verbs and atoms mean": the four `*_acceptable` atoms are "the station's capability and the received field allows it (the command offers it ...)", each atom against its own bit.
- **B's source.** C6: 6.3.2 "Function reverts to the lesser of the selection offered in the XID command and XID response frames. Ordering is (highest to lowest): selective reject-reject, selective reject and implicit reject", so an offer of the higher mode admits the lower.
- **Note.** M1 and M2 are the two halves of one question: whether the OF field in a command is a set of independent capability bits (A) or one ordered selection (B). With B on both sides the two readings meet; with A's offer against B's responder or the reverse they can settle on different reject modes.

### M3. The XID response's F bit (row option)

- **Signature.** `Ready / XID_command_received / fx`.
- **Minimal trace.** Row `mdl-129-as-drawn`, 2 steps: 1. A requests (`t01_mdl_negotiate_request`); 2. B receives the command (P = 1) and takes `t02_xid_command_received_yes`.
- **Existing (A), on this row.** Response with F = 0: the row turns off pinned reading 3 ("the response carries F = the command's P", ax25spec#129), so the response carries the pending F, which nothing sets.
- **Independent (B).** Response with F = 1: "P := 1" sets the P/F bit of whatever frame the dispatch sends (C15).
- **Sources.** A: `docs/mdl-lm-policies.md` pinned reading 3 (on every other row A also sends F = 1). B: C15, figure C5.1, error codes A and D (1998 p.110, 2025 p.104).
- **Note.** On the default rows the two agree; B reaches the pinned answer by a different route (the drawn "P := 1" box, rather than echoing the command's P). They would part only on a command with P = 0, which `mdl-xid-p0` sends and where both report MDL-ERROR (A) without answering.

### M4. One retry counter or three (row option)

- **Signature.** `Negotiating / TM201_expiry / fx, st, tm`.
- **Minimal trace.** Row `mdl-126-as-drawn` (NM201 = 1, two drops), 5 steps: 1. A requests; 2. the command to B is dropped; 3. TM201 expires at A (`t02_tm201_expiry_no`, retransmission); 4. the retransmission is dropped; 5. TM201 expires at A again.
- **Existing (A), on this row.** Three counters (pinned reading 1 off): AC never moves, so `t02_tm201_expiry_no` again, a second retransmission, A stays in Negotiating with TM201 running.
- **Independent (B).** One counter (C4): `t02_tm201_expiry_yes`, MDL-ERROR (C), A to Ready, TM201 expired.
- **Sources.** A: `docs/mdl-lm-policies.md` pinned reading 1 (ax25spec#126; on every other row A reads one counter too). B: C4, the 1998 C5.1 "AC <-- 0" against 2025 "AV := 0", C5.2's "AC > NM201?" after "RC <-- RC+1", RC alone in the variable list (1998 p.110, 2025 p.104).
- **Note.** B also answers `AC > NM201` as if the drawn increment had run (interface concern 1), as A's pinned reading does.

### M5. What the initiator's "Set Receive N1 to Default" sets (row option)

- **Signature.** `Negotiating / XID_response_received / v.txn1, v.rxn1`.
- **Minimal trace.** Row `mdl-130-as-drawn` (A refuses N1), 3 steps: 1. A requests; 2. B answers (`t02_xid_command_received_yes`); 3. A receives the response and takes `t04_xid_response_received_yes`, running Complete N1 Notification's refusal path.
- **Existing (A), on this row.** Pinned reading 6 off: the receive view goes to the default (`rxn1` 2) and the transmit view stays at the current value (`txn1` 3).
- **Independent (B).** The transmit view goes to the default (`txn1` 2); the receive view keeps the limit A stated (`rxn1` 5).
- **Sources.** A: `docs/mdl-lm-policies.md` pinned reading 6 (ax25spec#130; on every other row A sets the transmit view too). B: C22, the 1998 figures' "set TX N1 to default" (C5.3, p.113) and "change to default TX k" (C5.4, p.114) on the same branch; the interface's Agreement check (interface concern 3) points the same way.

### M6. An absent Optional Functions field (row option)

- **Signature.** `Ready / XID_command_received / v.mod, v.rej`.
- **Minimal trace.** Row `mdl-158-default` (both stations at version 2.0 values, A requests neither COP nor OF), 2 steps: 1. A requests; 2. B receives a command with no COP or OF field and takes `t02_xid_command_received_yes`.
- **Existing (A), on this row.** With the option `AbsentDefaults` on (6.3.2's reading): modulo 128 and selective reject.
- **Independent (B).** Keeps the current values, modulo 8 and implicit reject.
- **Sources.** A: `docs/mdl-lm-policies.md`, "The absent field (ax25spec#158)" (the option; the baseline keeps the current values). B: "Where the interface forced an answer" in `mdl-choices.md`: 4.3.3.7 ("If this parameter field is not present, the current values are retained") against 6.3.2; B follows 4.3.3.7 and the tables' empty "no field" paths, and notes that interface concern 5 (Keep unasked on by default) rules out the other reading.

## Where the two agree

Everything else: on all 44 coupled rows (both XID timings, both XID routings, FRMR, ignoring and DM-ing peers, the Link Multiplexer rows) and on 42 of 49 MDL rows the effects, states, timers, views and refusals were identical at every dispatch. That includes points where B's choices coincide with the existing meaning's pinned readings without B having seen them: the response's F bit (C15) and the offer chosen at initiation with the views set on completion (C18) were reached from the figures and prose alone. Three others confirm less than independent arrival would, because `MdlMeaningInterface.md` pointed the author there: the increment counted before `AC > NM201` (C4; interface concern 1), refusals setting the transmit view (C22; concern 3, the Agreement check), and absent fields keeping the current value (concern 5, Keep unasked on by default). B records each of these under "Where the interface forced an answer". Runner options (call bindings, the retransmitting arm's next state) are the same for both by construction (interface concern 2), so `mdl-127-*` and `mdl-131-as-drawn` show nothing.

Places B left as drawn and recorded, not differences here because A does the same: TM201 left running after either FRMR leg (C11, ax25spec#128 point 2), the FRMR that does not reject an XID answering nothing, MDL-ERROR (E) emitted though the error list omits it (C23).

## Spec lead

Not new. The question M1 and M2 raise (is a command's Optional Functions field a set of independent capability bits or one selection?) is settled by 4.3.3.7, which encodes the reject mode as one two-bit code: one selection. What remains is ax25spec#157 (the third reject mode, dropped from the 2017 and 2025 text). The reference meaning's M1 and M2 readings are left for a follow-up issue; neither meaning is changed here. (Done in packet-net/ax25sdl#165, above.)
