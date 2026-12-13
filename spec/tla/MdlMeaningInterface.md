# The Management Data Link meaning interface

The TLA+ model of the AX.25 v2.2 Management Data Link (MDL, figures C5.1 to C5.8) runs the generated tables (`Ax25MdlTables.tla`, rendered from the SDL figures) with two hand-written parts: a runner (`Ax25MdlRunner.tla`), which says how a table is run, and a meaning module, which says what each action verb and guard atom does. This file is the contract an MDL meaning module implements. It is written so that a meaning can be built from it, `Ax25MdlValues.tla`, `Ax25MdlRunner.tla`, the tables, the catalogues (`spec-sdl/actions.yaml`, `predicates.yaml`, `events.yaml`) and the AX.25 v2.2 text, and nothing else.

`Ax25MdlMeaningTemplate.tla` is a skeleton that parses: every operator is defined, the fixed fields are present, and every verb and atom is still unbound. Copy it, rename the module and the file, and fill it in.

## Shape of a meaning module

- It `EXTENDS Ax25MdlValues` (which brings `Integers`, `Sequences`, `FiniteSets` and `TLC`) and may extend other standard modules.
- It may declare one constant, `NM201` (the retry limit, an integer the harness sets per row), and no other. The harnesses instantiate the meaning with implicit substitution, so any other constant would have nothing to bind to.
- It defines every operator listed under "Operators", with the arity shown. SANY rejects a meaning that misses one.
- It does not define any reserved name (below).
- It is selected with `TlaCheck --mdl-meaning NAME` (a module in `spec/tla`) or `--mdl-meaning PATH.tla` (a file elsewhere, whose name must not be the name of a module in `spec/tla`). `Ax25MdlSemantics.tla` instantiates the runner with it; the MDL harness (`MdlTwoStation.tla`) and the Data Link harness (`TwoStation.tla`, for the rows with the MDL coupled to the Data Link) instantiate that as `MDL`.

## The tables

`Ax25MdlTables.tla` has two state pages and fifteen subroutines (the paths of figures C5.3 to C5.8).

| Page | Columns (events) | Saves |
| --- | --- | --- |
| `Ready` | `MDL_NEGOTIATE_request`, `XID_command_received`, `XID_response_received` | none |
| `Negotiating` | `TM201_expiry`, `XID_response_received`, `FRMR_response_received` | `MDL_NEGOTIATE_request`, `XID_command_received` |

Each transition and each subroutine path is a record with a guard (a sequence of `Is(atom)` / `Not(atom)` conjuncts, which the module spells `<<atom, FALSE>>` and `<<atom, TRUE>>`), loop regions (none in the MDL tables), an action chain of `Box(kind, verb)` and, for a transition, the next state. `kind` is one of `processing`, `signal_upper`, `signal_lower`, `subroutine`. The verbs and atoms are spelled exactly as the tables spell them; the catalogues list them. A meaning must `Fail` on a verb or atom it does not bind rather than leave a CASE without an arm (an unmatched TLA+ CASE is a TLC error, not a model verdict).

The verbs that reach a meaning:

- `processing`: `P := 1`, `AV := 0`, `RC := RC + 1`, `Start TM201`, `Stop TM201`, `Set Full or Half Duplex`, `Set Full Duplex`, `Set Half Duplex`, `Select Required Functions`, `Set Extended`, `Set Normal`, `Set Selective Reject/Reject`, `Set Selective Reject`, `Set Implicit Reject`, `Set Version 2.0 Defaults`, `Set Segmentor Off`, and for each parameter `p` of `N1`, `k`, `N2`, `T1`: `Add Receive p Parameter field to XID Command`, `Add Receive p Parameter field to XID Response`, `Accept Transmit p From XID Command`, `Accept Receive p from XID Response`, `Set Transmit p to Default`, `Set Receive p to Default`; and `Add Receive COP Parameter field to XID Command` / `... to XID Response`, `Add Receive OF Parameter field to XID Command` / `... to XID Response`.
- `signal_lower`: `XID Command`, `Retransmit XID Command`, `XID Response`.
- `signal_upper`: `MDL_NEGOTIATE_confirm`, `MDL_ERROR_indicate_A` to `MDL_ERROR_indicate_E`.

The atoms: `P_eq_1`, `F_eq_1`, `AC_gt_NM201`, `XID_rejected`, the six `*_parameter_field_present` atoms (`COP`, `OF`, `N1`, `k`, `N2`, `T1`), and the capability atoms of `CapAtoms` in `Ax25MdlValues.tla` (the six `*_negotiation_requested` / `*_notification_requested` atoms, `full_duplex_acceptable`, `modulo_128_acceptable`, `SREJ_or_REJ_acceptable`, `SREJ_acceptable`, and `transmit_p_acceptable` for each parameter).

`subroutine` boxes never reach a meaning: the runner calls the subroutine (see "Runner policies").

## Values

Parameters are values, not bytes (`Ax25MdlValues.tla`):

- N1, k, N2 and T1 values are small integers on one scale on which only their order matters: `LowValue` (1) < `DefaultValue` (2) < `CurrentValue` (3) < the values stations state as their own (4 at B, 5 at A, or `LowValue` at a station a row says states low limits). A field value a meaning puts in a frame must lie in `1 .. 5` (the coupled rows carry the fields packed in a number, six values per parameter, 0 for absent).
- An XID frame's parameter fields, `NoFields` when none: `cop` is `""` (absent), `"half"` or `"full"`; `of` is `[p, m, sr, s]`, four booleans: the field is present, modulo 128, selective reject-reject, selective reject (`NoOf` when absent: all FALSE); `n1`, `k`, `n2`, `t1` are 0 when absent, else the value.
- A frame on the air: `Xid(cmd, pf, f)` (`cmd` TRUE for a command, `pf` TRUE when P or F is 1, `f` the fields; its `rej` is FALSE). An FRMR frame has `type = "FRMR"` and `rej` TRUE when it rejects an XID frame; only peers and the harness send FRMR frames.

## Inputs

### The input record

Built by the harness: `Ev(ev)` for a stimulus that is not a frame, `FrameEv(frame)` for a received frame (both in `Ax25MdlValues.tla`). One per dispatch.

| Field | Meaning |
| --- | --- |
| `ev` | The event name, as the tables' columns spell it. |
| `pf` | For a received frame, its P/F bit, 1 or 0. -1 for any input that is not a received frame. |
| `hasf` | TRUE for a received frame (XID or FRMR). |
| `f` | For a received XID frame, its parameter fields as received; `NoFields` for an FRMR and for any input that is not a frame. |
| `rej` | For a received FRMR, 1 when it rejects an XID frame, 0 when not. -1 for any other input. |

The inputs the harness gives:

- `MDL_NEGOTIATE_request`: layer 3's request. In the coupled rows it comes from the Data Link's arms that issue MDL-NEGOTIATE Request, or before the Data Link connects, as the row says.
- `TM201_expiry`: only when the station's `tm` is `"running"` and nothing is in flight in either direction.
- `XID_command_received`, `XID_response_received`: an XID frame delivered, dispatched by its command/response bit.
- `FRMR_response_received`: an FRMR delivered (`pf`, `hasf` TRUE, `f = NoFields`, `rej`).
- Injected once on some rows, as if received: an FRMR that rejects an XID frame (pf 0, only to a station in `Negotiating`), an FRMR that does not (pf 0), an XID command with P = 0 and no fields, an XID response with F = 1 and no fields.

An input the current state saves is not dispatched when it arrives; the runner releases it later, with the fields it arrived with (see "Runner policies"), so a meaning never sees the difference. An input the current state has no column for is not dispatched either: the harness reports it as an undrawn input, or, under the row's option to ignore such inputs, calls `Ignore` (the runner's: `Begin` then `Arrive`, no table row).

## The station record

What persists between dispatches, and so is part of the model's state. `NewStation` builds it, `Begin` copies it into a dispatch context, `Persist` copies it back.

### Fixed fields

The harness reads, seeds or writes these, so their names, types and meanings are fixed. The list is `MdlFixedFields` in `Ax25MdlValues.tla`, and both harnesses check it at start-up: a meaning whose `NewStation` or `Persist` lacks one, or whose context lacks one of `MdlContextFields`, or whose `v` is not shaped as `V22`, or whose `NewStation` does not start in `Ready` with `tm = "stopped"` and `v = cur`, stops TLC before any state is explored with an error that starts "meaning interface:".

| Field | What it is | Type |
| --- | --- | --- |
| `st` | the MDL state | `"Ready"` or `"Negotiating"` |
| `tm` | timer TM201 | `"stopped"`, `"running"` or `"expired"` |
| `v` | the station's views of the values the MDL negotiates | a record with exactly the fields of `V22`, below |

The views `v`:

| Field | What it is | Type |
| --- | --- | --- |
| `dup` | duplex | `"half"` or `"full"` |
| `mod` | the modulus | 8 or 128 |
| `rej` | the reject mode | `"implicit"`, `"srej"` (selective reject) or `"srej/rej"` (selective reject-reject) |
| `txn1`, `txk`, `txn2`, `txt1` | the value of N1, k, N2, T1 this station uses when it transmits | a value on the scale above |
| `rxn1`, `rxk`, `rxn2`, `rxt1` | the limit this station is prepared to receive for N1, k, N2, T1 | a value on the scale above |

By who touches them:

- **Seeded by the harness**: `NewStation(own, caps, cur)` with `own` the value the station states as its own for every parameter, `caps` a function from `CapAtoms` to BOOLEAN (the station's answer for each capability atom, fixed for the run; which ones are TRUE is the row's), and `cur` the views before any exchange (`V22`, or `V20` on rows that start from version 2.0 values). The meaning stores `own` and `caps` as it likes; `v` must start as `cur`, `st` as `"Ready"`, `tm` as `"stopped"`.
- **Read by the harness**: `st`, `tm`, every field of `v`.
- **Written by the harness directly**, in the coupled rows only: before each dispatch it sets `v.mod` to its Data Link's modulus, and `v.rej` to `"implicit"` when the Data Link's SREJ flag is off, else `"srej/rej"` if `v.rej` was that, else `"srej"`.

The runner moves `st`; a meaning only reads it.

### Harness checks that bind a meaning

The harness judges the system through these, so a meaning must keep them meaningful. Which checks are on is the row's.

- Machine error: a dispatch whose `err` is set.
- Undrawn input and lost XID: an input the state has no column for (or, under the ignore option, an XID frame that reached such a state).
- No MDL-ERROR: a `MDL_ERROR_indicate_*` signal in `fx`.
- Termination: per Negotiating episode (from an `MDL_NEGOTIATE_request` dispatch), at most `NM201` frames in `fx` marked as retransmissions (`re`, below) and at most `NM201 + 1` TM201 expiries.
- Agreement: after a dispatch, each parameter in the context's `refused` (the runner's, below) has its transmit view at `DefaultValue`; and on a dispatch whose `fx` holds `MDL_NEGOTIATE_confirm`, the two stations' views have the same `dup`, `mod` and `rej`, and each station's transmit view of each parameter is at most the other station's receive view. In the coupled rows the modulus and reject mode are taken from each Data Link, and each Data Link's k and N2 must be the ones its MDL's transmit views give.
- Keep unasked: on a received XID command or response, a view whose field the frame lacks does not change (`dup` for COP, `mod` and `rej` for OF, both views of a parameter for its field).
- Third reject mode (some rows): `v.rej` becoming `"srej/rej"`.
- Rest: both stations in `Ready`, nothing in flight or held, and every `MDL_NEGOTIATE_request` dispatched answered by an `fx` holding `MDL_NEGOTIATE_confirm` or an `MDL_ERROR_indicate_*`. A terminal state not at rest is a deadlock.
- Coupled rows: when a dispatch changes `v.mod`, `v.rej`, `v.txk` or `v.txn2`, the harness sets the Data Link's modulus, SREJ flag (on unless `"implicit"`), k (1 for `LowValue`, else the row's k) and N2 (1 for `LowValue`, else the row's N2) to match; and when a dispatch from `Negotiating` takes the transition `t05_frmr_response_received_yes`, it clears the Data Link's version 2.2 flag.

### Extra fields

A meaning may add fields of its own to the station record. Every field is state, so extra or differently represented fields change the distinct-state count TLC reports without changing any verdict. The lockstep comparison of two meanings compares an observable projection (below), not whole records.

`Persist` must be canonical: two dispatches that leave the station the same must give equal records.

## The dispatch context

`Begin(m, e)` returns a record: whatever the meaning keeps of the station record, its own per-dispatch scratch, and the fields below (`MdlContextFields`).

### Owned by the runner

Initialise them in `Begin` as shown; no meaning operator writes them.

| Field | Initial | Meaning |
| --- | --- | --- |
| `st` | `m.st` | The state; the runner sets the next state after the transition's actions. `Persist` must store it. |
| `err` | `""` | The error, set only through `Fail`, so the first error wins. |
| `tid` | `""` | The transition that fired. |
| `arms` | `{}` | The table rows the dispatch ran, for coverage. |
| `refused` | `{}` | The parameters (`"N1"`, `"k"`, `"N2"`, `"T1"`) for which a subroutine path ran whose guard holds only when `transmit_p_acceptable` is false. |

The runner calls no meaning operator on a context whose `err` is set, so operators may assume `err = ""` on entry.

### `fx`, read by the harness

`fx` is the dispatch's effects in emission order, a sequence built only with the `Ax25MdlValues` constructors, starting `<<>>`:

- `FrameFx(frame, re)` for every frame put on the air: `frame` an `Xid(cmd, pf, f)`; `re` TRUE when the frame is sent as a retransmission (Termination counts these).
- `UpFx(prim)` for every signal to layer 3, `prim` exactly as the table spells the verb (`MDL_NEGOTIATE_confirm`, `MDL_ERROR_indicate_A` ...).

## Operators

Every operator is total over the inputs the runner and harness give it; `c` and the result are dispatch contexts unless said otherwise.

For the harness:

| Operator | Contract |
| --- | --- |
| `NewStation(own, caps, cur)` | A station record in `Ready` with `tm = "stopped"`, `v = cur`, and whatever the meaning keeps of `own` and `caps`. |
| `Persist(c)` | The station record of a context. Canonical, as above. |

For the runner (the `CONSTANTS` of `Ax25MdlRunner.tla`):

| Operator | When the runner calls it | Contract |
| --- | --- | --- |
| `Begin(m, e)` | first, on every dispatch (and for an ignored input) | A context for input `e` on station record `m`, with the runner's fields initialised. |
| `Arrive(c, e)` | right after `Begin`, before any table row (and for an ignored input) | What the input itself does to the context before the table runs, if anything. Return `c` unchanged if nothing. |
| `AtomError(c, e, a)` | for each guard term, before `AtomValue` | `""` when atom `a` can be answered now, else a string saying why not (the term then fails the dispatch, if it is reached). |
| `AtomValue(c, e, a)` | only when `AtomError(c, e, a) = ""` | The atom's truth value. |
| `Processing(c, e, verb)` | for each `processing` box | The box's effect. |
| `SignalUpper(c, e, verb)` | for each `signal_upper` box | A signal to layer 3. |
| `SignalLower(c, e, verb)` | for each `signal_lower` box | A frame to the peer. |
| `AfterPath(c, e, path)` | after a subroutine path has run without error, once `refused` is updated | Any bookkeeping after the path; `path` is the path record (its `id`, `guard`, `actions`). Return `c` if none. |

Guards are evaluated against the context as it is at that moment (see the runner policies for when that is).

## Runner policies

Fixed by `Ax25MdlRunner.tla`; a meaning cannot change them.

- A transition's guard is evaluated against the context before any of its actions run; a subroutine's path guards are evaluated live, against the context at the point of the call.
- Exactly one transition of the page's column, and exactly one path of a called subroutine, must hold. Every guard is evaluated, and an error in any is an error. A guard's terms are evaluated left to right and stop at the first false term, so an atom that cannot be answered is an error only when it is reached. None or several holding is an error.
- A `subroutine` box calls the subroutine its label binds to. The three T1 labels bind to the subroutines of the same name with underscores. With the runner option `BindEvident` (set by the harness, the same for every meaning), the other fifteen labels bind through `EvidentBindings`; without it they bind to nothing, and the call fails.
- With the runner option `RetransmitStays`, a transition whose actions include `Retransmit XID Command` goes to `Negotiating`; without it, to the state the table names.
- An `internal_out` box is an error (the MDL tables have none).
- The first error wins and nothing runs after it.
- Saves (`Saves[state]`, the figures' Save symbol). An input the current state saves is not dispatched: no meaning operator is called, the station record is unchanged, and the input is held after any already held. After every dispatch whose transition did not fail, the held inputs are scanned from the head and the first one the new state does not save is dispatched as a fresh input, with the fields it arrived with; that repeats until every input still held is saved. The runner defines the policy (`SavedIn`, `ReleaseIndex`, `Unheld`); the harness keeps the held inputs beside the station record. A meaning needs nothing for saves: it must not define `Saves`, and it neither sees nor stores held inputs.
- `Ignore(m, e)`, for an input the harness ignores: `Arrive(Begin(m, e), e)`, no table row.

## Lockstep

`TlaCheck --lockstep --mdl-meaning M` runs every MDL row and every Data Link row with the MDL coupled with the default MDL meaning and `M` side by side, and reports the first dispatch on which they differ (`--lockstep-iterate N` looks past each one, up to N runs per row). After each dispatch (and each ignored input) it compares: whether it failed; and, when neither did, `fx` in order (frames with every field and the `re` mark, signals to layer 3), the next state `st`, `tm`, each field of `v`, and `refused`. It does not compare `tid`, `arms` or fields private to a meaning. Before each dispatch `M`'s fixed fields are taken from the default meaning's record, so a difference does not propagate through them.

## Reserved names

A meaning must not define any of these (the instantiation would not parse):

- From `Ax25MdlValues.tla`: `NoOf LowValue DefaultValue CurrentValue OwnValue NoFields Xid NoFrame Ev B2I FrameEv FrameFx UpFx V22 V20 MdlFixedFields MdlContextFields CapAtoms Fail`, and every operator of `Integers`, `Sequences`, `FiniteSets` and `TLC`.
- From `Ax25MdlRunner.tla`: `MaxLoopIterations EvalTerms SelectGuard AsDrawnBindings EvidentBindings SubroutineFor MdlStates Handles Act RunRange RunLoop RunActions Refusals CallSubroutine NextOf Goto DispatchState SavedIn ReleaseIndex Unheld Dispatch Ignore`, and its constants `BindEvident RetransmitStays`.
- The harnesses instantiate the semantics under the name `MDL`, so a meaning's other names cannot clash with theirs.

## Interface concerns

Places where the interface or the harness takes a position a meaning might otherwise take differently. They are stated here rather than hidden; a meaning that reads otherwise is not wrong by this document, and the difference will show in lockstep or as a check failing in the cross-check.

1. **Guard before actions.** The runner evaluates a transition's guard before any of its actions. Where a figure draws a processing box before the decision that follows it (figure C5.2's TM201 expiry arm draws `RC := RC + 1` before the `AC > NM201` decision), the table keeps the box in the action chain and the decision in the guard, so the atom is answered before the box has run. A meaning that wants the decision to see the box's effect has to account for it inside `AtomValue`.
2. **Call bindings and the retransmitting arm's next state are runner options.** `BindEvident` and `RetransmitStays` are the runner's and the harness sets them per row, the same for both meanings, so lockstep cannot show a difference there.
3. **Refusals are defined by guard shape.** `refused` is the runner's: a path whose guard needs `transmit_p_acceptable` false. The Agreement check then requires the transmit view of each refused parameter to be `DefaultValue` after the dispatch. On the initiator's side the refusal path's box is spelled `Set Receive p to Default`, so this check judges what that box sets: a meaning that has it set the receive view fails Agreement on the rows where an initiator's peer refuses.
4. **Agreement reads the views by role.** The check compares one station's transmit view with the other's receive view. That fixes what the `tx*` and `rx*` fields mean (the value used when transmitting, the limit stated for receiving), and so which view each `Accept ...` and `Add Receive ...` verb is judged to touch.
5. **Keep unasked is on by default.** It treats a received XID frame without a parameter field as leaving the values that field governs unchanged. A meaning that reads an absent field as selecting a default fails it whenever a received frame lacks a field and that default differs from the current value.
6. **Capabilities are fixed per-station booleans.** The harness supplies one boolean per capability atom, chosen by the row and fixed for the run. Whether an `*_acceptable` atom also depends on the received frame's fields is the meaning's choice; the harness only supplies the station's side.
7. **One stated value for all four parameters.** `own` is the single value a station states as its own for N1, k, N2 and T1. What goes in each field is the meaning's choice; the harness's Agreement check expects the receive views to hold what the station stated.
8. **Coupled rows overwrite the modulus and reject mode.** Before each dispatch the harness sets `v.mod` and `v.rej` from the Data Link, and after it follows changes to `v.mod`, `v.rej`, `v.txk` and `v.txn2` into the Data Link. So `v.mod` and `v.rej` are the link's current values, not a separate MDL notion, and the third reject mode survives only while the Data Link's SREJ flag is on.
9. **The FRMR leg's effect on the Data Link is the harness's.** In the coupled rows the harness, not the meaning, clears the Data Link's version 2.2 flag when the `t05_frmr_response_received_yes` transition fires from `Negotiating`; the meaning's `Set Version 2.0 Defaults` reaches the Data Link only through the views it changes.
10. **Values are abstract.** There is one `DefaultValue` for all four parameters and one `CurrentValue`; a meaning cannot express a default that differs by parameter or by version, except through what it writes into the views.
