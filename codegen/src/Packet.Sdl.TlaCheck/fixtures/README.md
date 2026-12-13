# Seeded-defect fixtures

**These tables are deliberately broken.** They are not figures and say nothing about AX.25. They exist because no real defect, on any table set the explorer has, fails two of its checks: acknowledgement coherence and quiescence; and four more give a failing case to a quiescence rule: `tables-release-stuck` to the release rest (both stations Disconnected after a release), `tables-dm-ignored` to the give-up rule's settled state, `tables-reconnect-swallowed` to the reconnect answer rule (a layer 3 that issued DL-CONNECT Request must hear back), `tables-confirm-as-disconnect` to the report rule (at rest each layer 3's last up/down report matches its station's state); and coverage batch 4 adds six for the peer-busy family and T3: `tables-rnr-ignored` (the peer-busy hold), `tables-busy-delivers` (no delivery while busy), `tables-busy-says-rr` and, from coverage batch 5, `tables-enquiry-says-rr` (a busy station indicates RNR, answering a poll and polling), `tables-t3-dead` (with T3 modelled a station left up after its peer gave up is not settled) and `tables-no-keepalive` (at rest a Connected station keeps T1 or T3 running); and coverage batch 5 adds five for UI frames: `tables-ui-swallowed` and `tables-ui-arm-deleted` (a UI command is delivered, also when its page has no UI arm), `tables-ui-response-delivered` (a UI response is refused with DL-ERROR Q), `tables-ui-poll-unanswered` (a UI poll is answered) and `tables-ui-unsent` (at rest every UI datagram was sent); and coverage batch 6 adds four for frame errors: `tables-frame-error-unreported` and `tables-frame-error-arms-deleted` (a corrupted frame is reported with its DL-ERROR, also when its page has no arm for it), `tables-reset-unconfirmed` and `tables-reset-wrong-code` (a reset loss counts only when layer 3 was told, with the code that names the reset) and `tables-rr-resets` (a reset no corrupted frame justifies never rests and is never a reset loss); and coverage batch 7 adds one for injected I frames: `tables-injected-delivered` and, from its review, `tables-injected-undelivered` (an injected payload is delivered exactly when its own in-sequence receipt accepts it, once in that dispatch); and packet-net/ax25sdl#97's PR B adds five for the save rules: `tables-disconnect-swallowed`, `tables-disconnect-released-early` and `tables-disconnect-kept-connected` (a DL-DISCONNECT Request is never lost: not to a page that stops saving it, nor by a release before the link is up, nor by an arm that consumes a released request and stays up), `tables-disconnect-unconfirmed` (a layer 3 whose request was consumed hears back) and `tables-disconnect-silent` (after an abandoned connect both ends go down, a v2.0 stub peer included). A check that never fires in calibration could be switched off without anyone noticing (an independent review did exactly that, setting each to TRUE, and nothing failed). Each fixture breaks the tables just enough to fail one check, so `TlaCheck` can show that both the explorer and TLC still catch it.

`tables-169-reverted` is a copy of `spec/json` at ax25spec f567fdf (packet-net/ax25sdl#119), with ax25spec#169's reset box removed. `tables-set-version-flag-only` is a copy of `spec/json` at ax25spec f567fdf (packet-net/ax25sdl#123) with the flag-only reading of the Set Version boxes put back on figc4.1. `tables-47-reverted` is a copy of `spec/json` at ax25spec bbad1a0 with ax25spec#47's fix (packethacking/ax25spec#107) taken out; apart from its `notes` fields it is `spec/json` at ax25spec 2f8127d, the pin before. The first two are copies of `spec/json` at the ax25spec pin of `feat/transcribe-all-machines` (ax25spec 3027400); `tables-release-stuck` and `tables-dm-ignored` are copies of `spec/json` at ax25spec b44b897 (coverage batch 2), and so are `tables-reconnect-swallowed` and `tables-confirm-as-disconnect` (coverage batch 3), the five coverage batch 4 fixtures and the six coverage batch 5 fixtures (`tables-enquiry-says-rr` and the five `tables-ui-*`) and the five coverage batch 6 fixtures and the two coverage batch 7 fixtures; the five save fixtures are copies of `spec/json` at ax25spec f567fdf. All are edited by the script below. Every edited row carries a `notes` field starting `SEEDED DEFECT`, except in `tables-t3-dead`, `tables-ui-arm-deleted` and `tables-frame-error-arms-deleted`, whose edits delete rows, and `tables-disconnect-swallowed` and `tables-disconnect-released-early`, whose edits empty a page's `saves` list (a page has no `notes` field). The first two were not regenerated when the pin moved: they still fail exactly the check they exist for, in both tools, and that is all they are for.

| Fixture | Edit | Scenario (`TlaCheck` row) | What fires, in both tools |
| --- | --- | --- | --- |
| `tables-ack-broken` | In `connected.g.json`, the three in-sequence I-frame arms (`t26_i_received_yes_yes_yes_no_yes_yes`, `..._no_yes_no_yes`, `..._no_yes_no_no`) lose their first `DL_DATA_indication`; the loop region after it moves up by one. B now acknowledges a frame it never delivered. | `seeded-ack`: connected seed, A sends 1 frame, no faults | AckCoherence at A, 4 steps |
| `tables-livelock` | The same three arms are reduced to `Discard Contents of I Frame` (no loop), and in `timer_recovery.g.json` `t21_t1_expiry_no` loses `RC := RC + 1`. B never accepts A's frame and A's retries never reach N2, so the poll cycle runs for ever without ending in a terminal state. | `seeded-livelock`: the same scenario | Quiescence (a livelock, not a deadlock) |
| `tables-release-stuck` | In `connected.g.json`, `t19_disc_received` keeps its UA but goes to Connected instead of Disconnected and loses `Stop T3` and `Start T1`. B acknowledges A's DISC and stays up, so the release ends with one end Disconnected and the other not. | `seeded-release-stuck`: connected seed, A sends 2 frames, A releases (`release-a` on the real tables, which is clean) | Deadlock, 9 steps |
| `tables-reconnect-swallowed` | In `connected.g.json`, `t07_dl_connect_request_yes` and `_no` lose all their actions and stay in Connected. A layer 3 that asks for a reset never hears back. | `seeded-reconnect-swallowed`: connected seed, A sends 2 frames, A's layer 3 resets once they are delivered (`reconnect-a` on the real tables, which is clean) | Deadlock, 7 steps |
| `tables-confirm-as-disconnect` | In `awaiting_connection.g.json`, `t04_ua_received_yes_yes` emits `DL_DISCONNECT_indication` instead of `DL_CONNECT_confirm` and still goes Connected. | `seeded-confirm-as-disconnect`: cold connect, no data, A's layer 3 resets while awaiting (`reconnect-cold` on the real tables, which is clean) | Deadlock, 3 steps |
| `tables-rnr-ignored` | In `connected.g.json`, the three `t22_rnr_received_*` arms lose `set_peer_receiver_busy`. A station that receives RNR in Connected keeps sending. | `seeded-rnr-ignored`: connected seed, A sends 2 frames, B enters its local busy condition (`busy-b` on the real tables, which is clean) | PeerBusyHold at A, 3 steps |
| `tables-busy-delivers` | In `connected.g.json`, every `I_received` guard that tests `own_receiver_busy` tests `peer_receiver_busy` instead. A busy station accepts and delivers I frames. | `seeded-busy-delivers`: the same scenario | FlowOffDelivery at B, 3 steps |
| `tables-busy-says-rr` | In `subroutines.g.json`, `Enquiry_Response` path `t01_enquiry_response_yes_yes` (own receiver busy) sends `RR Response` instead of `RNR Response`. This is the answer side, not the mutation ax25spec#94's calibration gate names (that one is `tables-enquiry-says-rr`). A busy station answers a poll as if ready. | `seeded-busy-says-rr`: the same scenario | BusyIndication at B, 4 steps |
| `tables-enquiry-says-rr` | In `subroutines.g.json`, `Transmit_Enquiry` path `t01_transmit_enquiry_yes` (own receiver busy) sends `RR Command` instead of `RNR Command`: the mutation ax25spec#94's calibration gate names. A busy station's own T1 poll claims it is ready. | `seeded-enquiry-says-rr`: connected seed, A sends 1 frame, A enters its local busy condition, one drop (`busy-a-enq` on the real tables, which is clean, 222 states) | BusyIndication at A, 5 steps |
| `tables-ui-swallowed` | In `connected.g.json`, `t18_ui_received_no` loses `UI Check`. Connected swallows a UI command with P = 0. | `seeded-ui-swallowed`: connected seed, A sends 1 frame, both send a UI datagram (`ui-connected` on the real tables, which is clean, 51 states) | UnitData at B, 2 steps |
| `tables-ui-arm-deleted` | In `timer_recovery.g.json`, `t16_ui_received_yes` and `t16_ui_received_no` are deleted. A UI reaching Timer Recovery falls to the lower-layer catch-all and is dropped. | `seeded-ui-arm-deleted`: connected seed, A sends 1 frame, both send a UI datagram, one drop (`ui-tr` on the real tables, which is clean, 214 states) | UnitData at A, 5 steps |
| `tables-ui-unsent` | In `connected.g.json`, `t04_dl_unit_data_request` loses `UI Command`. DL-UNIT-DATA Request in Connected sends nothing. | `seeded-ui-unsent`: the same scenario | Deadlock, 6 steps |
| `tables-ui-poll-unanswered` | In `connected.g.json`, `t18_ui_received_yes` loses `Enquiry_Response_F_1`. A UI poll in Connected goes unanswered. | `seeded-ui-poll-unanswered`: connected seed, no data, A sends a UI poll (`ui-poll` on the real tables, which is clean, 4 states) | UnitData at B, 2 steps |
| `tables-ui-response-delivered` | In `subroutines.g.json`, `UI_Check` path `t03_ui_check_no` delivers `DL_UNIT_DATA_indication` instead of `DL-ERROR Indication (Q)`. A UI response is passed to layer 3. | `seeded-ui-response-delivered`: connected seed, no data, both send a UI response (`ui-response` on the real tables, which is clean, 9 states) | UnitData at B, 2 steps |
| `tables-t3-dead` | In `connected.g.json`, `t13_t3_expiry` is deleted (ax25spec#98's calibration mutation). An idle Connected station never polls. | `seeded-t3-dead`: connected seed, no data, N2 = 1, two drops, A releases, give-up rule and T3 on (`t3-gu-release` on the real tables, which is clean) | Deadlock, 5 steps |
| `tables-no-keepalive` | In `disconnected.g.json` `t13_sabm_received_yes` and in `awaiting_connection.g.json` `t04_ua_received_yes_yes` lose `Start T3`. Neither end of a cold connect has a keepalive. | `seeded-no-keepalive`: cold connect, no data, T3 on (clean on the real tables, 10 states) | Deadlock, 2 steps |
| `tables-frame-error-unreported` | In `connected.g.json`, `t09_control_field_error_no` loses `DL-ERROR Indication (L)`. A control field error in Connected is not reported. | `seeded-fe-unreported`: connected seed, A sends 1 frame, one control field error (`fe-a1` on the real tables, a reset loss) | FrameError at B, 2 steps |
| `tables-frame-error-arms-deleted` | In `timer_recovery.g.json`, the three frame-error arms (`t08_control_field_error`, `t09_info_not_permitted_in_frame`, `t10_u_or_s_frame_length_error`) are deleted. A corrupted frame in Timer Recovery falls to the lower-layer catch-all. | `seeded-fe-arms-deleted`: connected seed, no data, T3, one control, information or length error (`fe-t3-tr` on the real tables, the #167 quiescence) | FrameError at A, 3 steps |
| `tables-reset-unconfirmed` | In `awaiting_connection.g.json`, `t04_ua_received_yes_yes` loses `DL_CONNECT_confirm`. A frame-error reset, which sets Layer 3 Initiated, is never confirmed to the resetting station's layer 3. | `seeded-reset-unconfirmed`: A and B send 1, one control field error; `seeded-reset-unconfirmed-a`: A sends 2 at k = 1, one information field error (`fe-ab1-ctl`, `fe-a2-k1-info` on the real tables, both reset losses) | Deadlock, 4 steps; Deadlock, 6 steps |
| `tables-reset-wrong-code` | In `connected.g.json`, `t14_sabm_received_no` reports `DL-ERROR Indication (A)` instead of `(F)`. A station whose peer resets the link is told of the wrong error. | `seeded-reset-wrong-code`: A sends 1, one control field error (`fe-a1` on the real tables, a reset loss) | Deadlock, 4 steps |
| `tables-rr-resets` | In `connected.g.json`, `t21_rr_received_yes` is replaced by the frame-error reset (DL-ERROR K, discard the I queue, Establish Data Link, Set Layer 3 Initiated, to AwaitingConnection). An in-window RR resets the link with layer 3 told, and no corrupted frame justifies it. | `seeded-rr-resets`: A sends 1, frame errors on, no fault; `seeded-rr-resets-loss`: A sends 2 at k = 1 (clean on the real tables, 5 and 9 states) | Deadlock, 6 steps (not a rest); Deadlock, 6 steps (not a reset loss) |
| `tables-injected-delivered` | In `connected.g.json`, `t26_i_received_yes_yes_yes_no_no_no_yes` (an I frame outside the window, P = 1) delivers it (`Discard Contents of I Frame` becomes `DL_DATA_indication`), and `t26_i_received_yes_yes_yes_no_yes_yes` (in sequence, P = 1) delivers it twice. | `seeded-injected-stale`: connected seed, no data, A injects an I poll outside the window (`ip-stale` on the real tables, which is clean, 4 states); `seeded-injected-twice`: A injects an I poll in sequence (`ip-inseq`, clean, 6 states) | Delivery at B, 2 steps; Delivery at B, 2 steps |
| `tables-injected-undelivered` | In `connected.g.json`, `t26_i_received_yes_yes_yes_no_yes_yes` (in sequence, P = 1) loses its first `DL_DATA_indication`: the frame is accepted (V(r) moves) but not delivered. | `seeded-injected-undelivered`: connected seed, no data, A injects an I poll in sequence (`ip-inseq` on the real tables, which is clean, 6 states) | Delivery at B, 2 steps |
| `tables-disconnect-swallowed` | In `awaiting_connection.g.json` and `awaiting_v22_connection.g.json`, `saves` is emptied. Neither connect page saves DL-DISCONNECT Request, so it falls to the upper-layer catch-all and is lost (what the explorer did before #97's PR B). | `seeded-disconnect-swallowed`: cold connect, no data, A abandons its connect (`abandon-cold` on the real tables, which is clean, 8 states) | DisconnectKept at A, 1 step |
| `tables-disconnect-released-early` | In `awaiting_connection.g.json`, `saves` is emptied; figc4.6 still saves the request. The shortest counterexample has the FRMR fallback to Awaiting Connection release the held request there, before the link is up, into the catch-all; but a fresh abandon after the fallback fails at the same length, so this row alone does not pin the released branch of DisconnectKept (`tables-disconnect-kept-connected` does). | `seeded-disconnect-released-early`: `awaiting-v22` seed, `v20-frmr` stub, A abandons (`abandon-v20-fallback` on the real tables, which is clean, 18 states) | DisconnectKept at A, 3 steps |
| `tables-disconnect-kept-connected` | In `connected.g.json`, `t01_dl_disconnect_request` only discards the I frame queue and stays Connected. The held request is released into it once the link is up and is lost there: the released branch of DisconnectKept, which no other row pins. | `seeded-disconnect-kept-connected`: `abandon-cold` | DisconnectKept at A, 3 steps ("released from a save") |
| `tables-disconnect-unconfirmed` | In `disconnected.g.json`, `t01_dl_disconnect_request` loses `DL_DISCONNECT_confirm`. A request released into Disconnected when the connect fails is never answered (the DL-DISCONNECT Indication before it answered the connect). | `seeded-disconnect-unconfirmed`: cold connect, A abandons, N2 = 1, one drop, give-up rule (`abandon-gives-up` on the real tables, which is clean, 23 states) | Deadlock, 3 steps |
| `tables-disconnect-silent` | In `connected.g.json`, `t01_dl_disconnect_request` confirms and goes to Disconnected without sending DISC (actions: discard the I frame queue, DL-DISCONNECT Confirm, Stop T1, Stop T3). The request is kept and answered, but the peer is left up. | `seeded-disconnect-silent`: `abandon-cold`; `seeded-disconnect-silent-v20`: `abandon-v20-fallback` (the v2.0 stub stays connected) | Deadlock, 3 steps; Deadlock, 8 steps |
| `tables-169-reverted` | In `timer_recovery.g.json`, `t13_sabm_received_yes` and `t14_sabme_received_yes` (V(s) = V(a)) lose the reset box packethacking/ax25spec#169 added: `Stop T1`, `Stop T3`, `V(s) := 0`, `V(a) := 0`, `V(r) := 0`. Not a seeded check but a fix reverted, so the fix has a row that tells it from the defect (packet-net/ax25sdl#119). | `reverted-169`: connected seed, A sends 1, T3 at B only, A reconnects and then sends one more frame (`reconnect-tr-data` on the real tables, which is clean, 45 states); `reverted-169-ba`: the same with B sending 1 (`reconnect-tr-data-ba`, clean, 170 states) | AckCoherence at A, 15 steps; Quiescence |
| `tables-47-reverted` | In `timer_recovery.g.json`, the stored-I-frame drain loop of `t22_i_received_yes_yes_yes_no_yes_yes`, `..._no_yes_no_yes` and `..._no_yes_no_no` goes back to `V(r) := V(r) - 1`, as figc4.5 drew it before packethacking/ax25spec#107. Not a seeded check but a fix reverted, as `tables-169-reverted` is. | `d47-rc-off`, `d47-k2`, `d47-rc-on`, the #47 rows (on the current tables: `d47-current-rc-off`, the #42 runaway; `d47-current-k2`, H1; `d47-current-k2-trq`, clean, 1411 states; `d47-current-rc-on`, #42) | Delivery at B, 20 steps; Delivery at A, 24 steps; RejectCoherence at B, 16 steps |
| `tables-set-version-flag-only` | In `disconnected.g.json`, `t13_sabm_received_yes` gets `Modulo := 128` after `set_version_2_0`, and `t14_sabme_received_yes` gets `Modulo := 8` and `Set Implicit Reject` after `Set Version 2.2`. For a station configured at modulo 128 (SABM) or at modulo 8 with implicit reject (SABME) that is exactly what the flag-only reading of the Set Version boxes did before packet-net/ax25sdl#123. Not a seeded check but a fix reverted, as `tables-169-reverted` is. | `set-version-flag-only-v20`: cold connect, data after the confirm, B at modulo 128 (`Modulo128B`), A sends 9 at k = 1 (`sabm-b-mod128-wrap` on the real tables, clean, 192 states); `set-version-flag-only-v22`: the same with A at modulo 128 and B at 8 (`d54-cold-v22-wrap`, clean, 192 states) | SequenceSanity at A, 42 steps; Deadlock, 45 steps |
| `tables-dm-ignored` | In `connected.g.json`, `t20_dm_received` loses all its actions and goes to Connected. A station that receives a DM stays up and says nothing. | `seeded-dm-ignored`: connected seed, A sends 1 frame, N2 = 1, two drops, give-up rule on (the real tables give the give-up loss at the same length) | Deadlock, 6 steps |

To regenerate after a pin bump, rerun the script against the new `spec/json` (only when a fixture stops failing its check, since a regenerated fixture can change its row's length):

```python
import json, shutil, os
INSEQ = ['t26_i_received_yes_yes_yes_no_yes_yes', 't26_i_received_yes_yes_yes_no_yes_no_yes', 't26_i_received_yes_yes_yes_no_yes_no_no']
def copy(src, dst):
    os.makedirs(dst, exist_ok=True)
    for f in os.listdir(src): shutil.copy(os.path.join(src, f), dst)
def edit(path, fn):
    d = json.load(open(path)); fn(d)
    with open(path, 'w') as fh: json.dump(d, fh, indent=2, ensure_ascii=False); fh.write('\n')
def drop_first_indication(d):
    for t in d['transitions']:
        if t['id'] in INSEQ:
            i = [a['verb'] for a in t['actions']].index('DL_DATA_indication')
            del t['actions'][i]
            for l in t['loops']:
                if l['start'] > i: l['start'] -= 1
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): the in-sequence DL_DATA_indication is removed.'
def discard_inseq(d):
    for t in d['transitions']:
        if t['id'] in INSEQ:
            t['actions'] = [{'verb': 'Discard Contents of I Frame', 'kind': 'processing'}]; t['loops'] = []
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): an in-sequence I frame is discarded and nothing else happens.'
def no_rc_increment(d):
    for t in d['transitions']:
        if t['id'] == 't21_t1_expiry_no':
            t['actions'] = [a for a in t['actions'] if a['verb'] != 'RC := RC + 1']
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): RC := RC + 1 removed, so N2 is never reached.'
def dm_ignored(d):
    for t in d['transitions']:
        if t['id'] == 't20_dm_received':
            t['actions'] = []; t['loops'] = []; t['next'] = 'Connected'
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): a DM in Connected is ignored and the station stays up.'
def connect_swallowed(d):
    for t in d['transitions']:
        if t['id'] in ('t07_dl_connect_request_yes', 't07_dl_connect_request_no'):
            t['actions'] = []; t['loops'] = []; t['next'] = 'Connected'
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): DL-CONNECT Request in Connected is ignored; layer 3 never hears back.'
def confirm_as_disconnect(d):
    for t in d['transitions']:
        if t['id'] == 't04_ua_received_yes_yes':
            for a in t['actions']:
                if a['verb'] == 'DL_CONNECT_confirm': a['verb'] = 'DL_DISCONNECT_indication'
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): the connect is reported to layer 3 as DL-DISCONNECT Indication, though the station goes Connected.'
def disc_stays_connected(d):
    for t in d['transitions']:
        if t['id'] == 't19_disc_received':
            t['actions'] = [a for a in t['actions'] if a['verb'] not in ('Stop T3', 'Start T1')]
            t['next'] = 'Connected'
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): DISC is acknowledged with UA but the station stays Connected.'
F = 'codegen/src/Packet.Sdl.TlaCheck/fixtures'
copy('spec/json', F + '/tables-ack-broken'); edit(F + '/tables-ack-broken/connected.g.json', drop_first_indication)
copy('spec/json', F + '/tables-livelock'); edit(F + '/tables-livelock/connected.g.json', discard_inseq)
edit(F + '/tables-livelock/timer_recovery.g.json', no_rc_increment)
copy('spec/json', F + '/tables-dm-ignored'); edit(F + '/tables-dm-ignored/connected.g.json', dm_ignored)
copy('spec/json', F + '/tables-release-stuck'); edit(F + '/tables-release-stuck/connected.g.json', disc_stays_connected)
copy('spec/json', F + '/tables-reconnect-swallowed'); edit(F + '/tables-reconnect-swallowed/connected.g.json', connect_swallowed)
copy('spec/json', F + '/tables-confirm-as-disconnect'); edit(F + '/tables-confirm-as-disconnect/awaiting_connection.g.json', confirm_as_disconnect)
# Coverage batch 4.
def rnr_ignored(d):
    for t in d['transitions']:
        if t['id'].startswith('t22_rnr_received'):
            t['actions'] = [a for a in t['actions'] if a['verb'] != 'set_peer_receiver_busy']
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): set_peer_receiver_busy removed, so an RNR does not stop the station sending.'
def busy_delivers(d):
    for t in d['transitions']:
        if t['on'] == 'I_received' and 'own_receiver_busy' in t['guard']:
            t['guard'] = t['guard'].replace('own_receiver_busy', 'peer_receiver_busy')
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): the own-receiver-busy test reads peer receiver busy, so a busy station accepts and delivers I frames.'
def busy_says_rr(d):
    for s in d['subroutines']:
        if s['name'] == 'Enquiry_Response':
            for p in s['paths']:
                if p['id'] == 't01_enquiry_response_yes_yes':
                    for a in p['actions']:
                        if a['verb'] == 'RNR Response': a['verb'] = 'RR Response'
                    p['notes'] = 'SEEDED DEFECT (TlaCheck fixture): a busy station answers a poll with RR instead of RNR.'
def enquiry_says_rr(d):
    for s in d['subroutines']:
        if s['name'] == 'Transmit_Enquiry':
            for p in s['paths']:
                if p['id'] == 't01_transmit_enquiry_yes':
                    for a in p['actions']:
                        if a['verb'] == 'RNR Command': a['verb'] = 'RR Command'
                    p['notes'] = 'SEEDED DEFECT (TlaCheck fixture): a busy station polls with RR instead of RNR.'
def t3_dead(d):
    d['transitions'] = [t for t in d['transitions'] if t['id'] != 't13_t3_expiry']
def no_t3(tid, who):
    def f(d):
        for t in d['transitions']:
            if t['id'] == tid:
                t['actions'] = [a for a in t['actions'] if a['verb'] != 'Start T3']
                t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): Start T3 removed, so the ' + who + ' of a connect has no keepalive.'
    return f
copy('spec/json', F + '/tables-rnr-ignored'); edit(F + '/tables-rnr-ignored/connected.g.json', rnr_ignored)
copy('spec/json', F + '/tables-busy-delivers'); edit(F + '/tables-busy-delivers/connected.g.json', busy_delivers)
copy('spec/json', F + '/tables-busy-says-rr'); edit(F + '/tables-busy-says-rr/subroutines.g.json', busy_says_rr)
copy('spec/json', F + '/tables-enquiry-says-rr'); edit(F + '/tables-enquiry-says-rr/subroutines.g.json', enquiry_says_rr)
copy('spec/json', F + '/tables-t3-dead'); edit(F + '/tables-t3-dead/connected.g.json', t3_dead)
copy('spec/json', F + '/tables-no-keepalive'); edit(F + '/tables-no-keepalive/disconnected.g.json', no_t3('t13_sabm_received_yes', 'responder'))
edit(F + '/tables-no-keepalive/awaiting_connection.g.json', no_t3('t04_ua_received_yes_yes', 'initiator'))
# Coverage batch 5 (enquiry_says_rr is above).
def ui_swallowed(d):
    for t in d['transitions']:
        if t['id'] == 't18_ui_received_no':
            t['actions'] = []; t['loops'] = []
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): UI Check removed, so a UI command with P = 0 is swallowed in Connected.'
def ui_unsent(d):
    for t in d['transitions']:
        if t['id'] == 't04_dl_unit_data_request':
            t['actions'] = []; t['loops'] = []
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): UI Command removed, so DL-UNIT-DATA Request in Connected sends nothing.'
def ui_poll_unanswered(d):
    for t in d['transitions']:
        if t['id'] == 't18_ui_received_yes':
            t['actions'] = [a for a in t['actions'] if a['verb'] != 'Enquiry_Response_F_1']
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): Enquiry Response removed, so a UI poll in Connected is not answered.'
def ui_response_delivered(d):
    for s in d['subroutines']:
        if s['name'] == 'UI_Check':
            for p in s['paths']:
                if p['id'] == 't03_ui_check_no':
                    for a in p['actions']:
                        if a['verb'] == 'DL-ERROR Indication (Q)': a['verb'] = 'DL_UNIT_DATA_indication'
                    p['notes'] = 'SEEDED DEFECT (TlaCheck fixture): a UI response is delivered upward instead of drawing DL-ERROR (Q).'
copy('spec/json', F + '/tables-ui-swallowed'); edit(F + '/tables-ui-swallowed/connected.g.json', ui_swallowed)
def ui_arm_deleted(d):
    d['transitions'] = [t for t in d['transitions'] if not t['id'].startswith('t16_ui_received')]
copy('spec/json', F + '/tables-ui-arm-deleted'); edit(F + '/tables-ui-arm-deleted/timer_recovery.g.json', ui_arm_deleted)
copy('spec/json', F + '/tables-ui-unsent'); edit(F + '/tables-ui-unsent/connected.g.json', ui_unsent)
copy('spec/json', F + '/tables-ui-poll-unanswered'); edit(F + '/tables-ui-poll-unanswered/connected.g.json', ui_poll_unanswered)
copy('spec/json', F + '/tables-ui-response-delivered'); edit(F + '/tables-ui-response-delivered/subroutines.g.json', ui_response_delivered)
# Coverage batch 6.
def frame_error_unreported(d):
    for t in d['transitions']:
        if t['id'] == 't09_control_field_error_no':
            t['actions'] = [a for a in t['actions'] if a['verb'] != 'DL-ERROR Indication (L)']
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): the control field error is not reported to layer 3.'
def frame_error_arms_deleted(d):
    d['transitions'] = [t for t in d['transitions'] if t['on'] not in ('control_field_error', 'info_not_permitted_in_frame', 'u_or_s_frame_length_error')]
def reset_unconfirmed(d):
    for t in d['transitions']:
        if t['id'] == 't04_ua_received_yes_yes':
            t['actions'] = [a for a in t['actions'] if a['verb'] != 'DL_CONNECT_confirm']
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): a connect layer 3 initiated is not confirmed to it.'
def rr_resets(d):
    for t in d['transitions']:
        if t['id'] == 't21_rr_received_yes':
            t['actions'] = [{'verb': 'DL-ERROR Indication (K)', 'kind': 'signal_upper'}, {'verb': 'discard_I_frame_queue', 'kind': 'processing'},
                            {'verb': 'Establish_Data_Link', 'kind': 'subroutine'}, {'verb': 'Set Layer 3 Initiated', 'kind': 'processing'}]
            t['loops'] = []; t['next'] = 'AwaitingConnection'
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): an in-window RR resets the link (reported, discarding the I queue), with no frame error to justify it.'
copy('spec/json', F + '/tables-frame-error-unreported'); edit(F + '/tables-frame-error-unreported/connected.g.json', frame_error_unreported)
copy('spec/json', F + '/tables-frame-error-arms-deleted'); edit(F + '/tables-frame-error-arms-deleted/timer_recovery.g.json', frame_error_arms_deleted)
copy('spec/json', F + '/tables-reset-unconfirmed'); edit(F + '/tables-reset-unconfirmed/awaiting_connection.g.json', reset_unconfirmed)
copy('spec/json', F + '/tables-rr-resets'); edit(F + '/tables-rr-resets/connected.g.json', rr_resets)
def reset_reported_as_a(d):
    for t in d['transitions']:
        if t['id'] == 't14_sabm_received_no':
            for a in t['actions']:
                if a['verb'] == 'DL-ERROR Indication (F)': a['verb'] = 'DL-ERROR Indication (A)'
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): a reset by the peer is reported as DL-ERROR (A), not (F).'
copy('spec/json', F + '/tables-reset-wrong-code'); edit(F + '/tables-reset-wrong-code/connected.g.json', reset_reported_as_a)
# Coverage batch 7.
def injected_delivered(d):
    for t in d['transitions']:
        if t['id'] == 't26_i_received_yes_yes_yes_no_no_no_yes':
            for a in t['actions']:
                if a['verb'] == 'Discard Contents of I Frame': a['verb'] = 'DL_DATA_indication'; a['kind'] = 'signal_upper'
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): an I frame outside the receive window (P = 1) is delivered upward instead of discarded.'
        if t['id'] == 't26_i_received_yes_yes_yes_no_yes_yes':
            i = [a['verb'] for a in t['actions']].index('DL_DATA_indication')
            t['actions'].insert(i + 1, {'verb': 'DL_DATA_indication', 'kind': 'signal_upper'})
            for l in t['loops']:
                if l['start'] > i: l['start'] += 1
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): an in-sequence I frame with P = 1 is delivered upward twice.'
copy('spec/json', F + '/tables-injected-delivered'); edit(F + '/tables-injected-delivered/connected.g.json', injected_delivered)
def injected_undelivered(d):
    for t in d['transitions']:
        if t['id'] == 't26_i_received_yes_yes_yes_no_yes_yes':
            i = [a['verb'] for a in t['actions']].index('DL_DATA_indication')
            del t['actions'][i]
            for l in t['loops']:
                if l['start'] > i: l['start'] -= 1
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): an in-sequence I frame with P = 1 is accepted (V(r) moves) but not delivered upward.'
copy('spec/json', F + '/tables-injected-undelivered'); edit(F + '/tables-injected-undelivered/connected.g.json', injected_undelivered)
# packet-net/ax25sdl#97, PR B (the save rules), at ax25spec f567fdf.
def drop_save(d): d['saves'] = []
def t01_unconfirmed(d):
    for t in d['transitions']:
        if t['id'] == 't01_dl_disconnect_request':
            t['actions'] = [a for a in t['actions'] if a['verb'] != 'DL_DISCONNECT_confirm']
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): DL-DISCONNECT Request in Disconnected is not confirmed.'
def t01_silent(d):
    for t in d['transitions']:
        if t['id'] == 't01_dl_disconnect_request':
            t['actions'] = [{'verb': 'discard_I_frame_queue', 'kind': 'processing'}, {'verb': 'DL_DISCONNECT_confirm', 'kind': 'signal_upper'},
                            {'verb': 'Stop T1', 'kind': 'processing'}, {'verb': 'Stop T3', 'kind': 'processing'}]
            t['loops'] = []; t['next'] = 'Disconnected'
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): DL-DISCONNECT Request in Connected confirms and goes Disconnected without sending DISC.'
copy('spec/json', F + '/tables-disconnect-swallowed')
edit(F + '/tables-disconnect-swallowed/awaiting_connection.g.json', drop_save)
edit(F + '/tables-disconnect-swallowed/awaiting_v22_connection.g.json', drop_save)
copy('spec/json', F + '/tables-disconnect-released-early'); edit(F + '/tables-disconnect-released-early/awaiting_connection.g.json', drop_save)
copy('spec/json', F + '/tables-disconnect-unconfirmed'); edit(F + '/tables-disconnect-unconfirmed/disconnected.g.json', t01_unconfirmed)
copy('spec/json', F + '/tables-disconnect-silent'); edit(F + '/tables-disconnect-silent/connected.g.json', t01_silent)
def t01_kept_connected(d):
    for t in d['transitions']:
        if t['id'] == 't01_dl_disconnect_request':
            t['actions'] = [{'verb': 'discard_I_frame_queue', 'kind': 'processing'}]; t['loops'] = []; t['next'] = 'Connected'
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): DL-DISCONNECT Request in Connected discards the I frame queue and stays Connected.'
copy('spec/json', F + '/tables-disconnect-kept-connected'); edit(F + '/tables-disconnect-kept-connected/connected.g.json', t01_kept_connected)
def reset_box_removed(d):
    for t in d['transitions']:
        if t['id'] in ('t13_sabm_received_yes', 't14_sabme_received_yes'):
            assert [a['verb'] for a in t['actions']][-5:] == ['Stop T1', 'Stop T3', 'V(s) := 0', 'V(a) := 0', 'V(r) := 0']
            t['actions'] = t['actions'][:-5]
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): ax25spec#169 reverted, the reset box (Stop T1, Stop T3, V(s), V(a), V(r) := 0) is removed.'
copy('spec/json', F + '/tables-169-reverted'); edit(F + '/tables-169-reverted/timer_recovery.g.json', reset_box_removed)
def flag_only(d):
    for t in d['transitions']:
        vs = [a['verb'] for a in t['actions']]
        if t['id'] == 't13_sabm_received_yes':
            i = vs.index('set_version_2_0')
            t['actions'][i+1:i+1] = [{'verb': 'Modulo := 128', 'kind': 'processing'}]
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): the flag-only reading of Set Version 2.0 restored for a station configured at modulo 128 (Modulo := 128 after the box), packet-net/ax25sdl#123.'
        if t['id'] == 't14_sabme_received_yes':
            i = vs.index('Set Version 2.2')
            t['actions'][i+1:i+1] = [{'verb': 'Modulo := 8', 'kind': 'processing'}, {'verb': 'Set Implicit Reject', 'kind': 'processing'}]
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): the flag-only reading of Set Version 2.2 restored for a station configured at modulo 8 with implicit reject (Modulo := 8, Set Implicit Reject after the box), packet-net/ax25sdl#123.'
copy('spec/json', F + '/tables-set-version-flag-only'); edit(F + '/tables-set-version-flag-only/disconnected.g.json', flag_only)
DRAIN = ['t22_i_received_yes_yes_yes_no_yes_yes', 't22_i_received_yes_yes_yes_no_yes_no_yes', 't22_i_received_yes_yes_yes_no_yes_no_no']
def drain_decrements(d):
    for t in d['transitions']:
        if t['id'] in DRAIN:
            l = t['loops'][0]; i = l['start'] + l['length'] - 1
            assert t['actions'][i]['verb'] == 'V(r) := V(r) + 1'
            t['actions'][i]['verb'] = 'V(r) := V(r) - 1'
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): ax25spec#47 reverted, the stored-I-frame drain loop decrements V(r) again.'
copy('spec/json', F + '/tables-47-reverted'); edit(F + '/tables-47-reverted/timer_recovery.g.json', drain_decrements)
```

## Management Data Link fixtures (packet-net/ax25sdl#158 PR 2)

Eleven copies of `spec/json` at ax25spec bbad1a0 (the pin of `main` at b1ebde5), each with one Management Data Link arm broken (the last five added in review), so that every rule of the MDL pair that counts something as clean has a row both tools must catch (`MdlCheck.cs`; `docs/tla.md`, "The Management Data Link"). Every edited row carries a `notes` field starting `SEEDED DEFECT`, except in `tables-mdl-xid-arm-deleted`, whose edit deletes rows.

| Fixture | Edit | Scenario (`TlaCheck` row) | What fires, in both tools |
| --- | --- | --- | --- |
| `tables-mdl-agree-broken` | In `n1_negotiation_subroutines.g.json`, Complete N1 Notification's accepting path `t01_complete_n1_notification_yes_yes` sets the default (`Set Receive N1 to Default`) instead of accepting the response. | `mdl-seeded-agree`: A negotiates once, B states limits below the default (`mdl-low-limit` on the real tables, clean, 4 states) | Agreement at A, 3 steps |
| `tables-mdl-retry-unbounded` | In `negotiating.g.json`, `t02_tm201_expiry_no` loses `RC := RC + 1`: the retries never reach NM201. | `mdl-seeded-retry`: two drops, NM201 = 1, property 4 off (`mdl-loss`, clean, 14 states) | Termination at A, 5 steps |
| `tables-mdl-xid-arm-deleted` | In `ready.g.json`, both XID command arms (`t02_xid_command_received_yes` and `_no`) are deleted. | `mdl-seeded-xid-lost`: `mdl-base` with the ignore option; `mdl-seeded-xid-undrawn`: without it (both clean on the real tables, 4 states) | XidLost at B, 2 steps; UndrawnInput at B, 2 steps |
| `tables-mdl-spurious-error` | In `ready.g.json`, `t02_xid_command_received_yes` also reports `MDL_ERROR_indicate_A` after its response. | `mdl-seeded-error` (`mdl-base`) | NoMdlError at B, 2 steps |
| `tables-mdl-unasked-change` | In `optional_functions_subroutines.g.json`, OF Negotiation Response's no-field path `t07_of_negotiation_response_no` sets modulo 128 (`Set Extended`). | `mdl-seeded-unasked`: both at Set Version 2.0 values, A requests neither COP nor OF (`mdl-158-keep`, clean, 4 states) | KeepUnasked at B, 2 steps |
| `tables-mdl-timer-unstarted` | In `ready.g.json`, `t01_mdl_negotiate_request` loses `Start TM201`: a lost XID command is never retried. | `mdl-seeded-deadlock`: one drop, property 4 off (clean on the real tables, 10 states) | Deadlock, 2 steps |
| `tables-mdl-retry-livelock` | In `negotiating.g.json`, `t02_tm201_expiry_yes` becomes `Start TM201` and stays in Negotiating: past NM201 the episode waits for ever without retransmitting. | `mdl-seeded-livelock`: two drops, NM201 = 1, property 4 off (`mdl-loss`, clean, 14 states) | Termination at A, 6 steps (the expiry bound) |
| `tables-mdl-refusal-kept` | In `n1_negotiation_subroutines.g.json`, N1 Notification Response's refusal path `t02_n1_notification_response_yes_no` loses `Set Transmit N1 to Default`. | `mdl-seeded-refusal-kept`: B refuses N1 (`mdl-refuse-n1`, clean, 4 states) | Agreement at B, 2 steps |
| `tables-mdl-refusal-accepts` | In `window_negotiation_subroutines.g.json`, Window Notification Response's refusal path `t02_window_notification_response_yes_no` accepts the stated k (`Accept Transmit k From XID Command`). | `mdl-seeded-refusal-accepts`: B refuses k (`mdl-refuse-k`, clean, 4 states) | Agreement at B, 2 steps |
| `tables-mdl-confirm-removed` | In `negotiating.g.json`, `t04_xid_response_received_yes` loses `MDL_NEGOTIATE_confirm`. | `mdl-seeded-confirm` (`mdl-base`) | Deadlock, 3 steps (the answer rule) |
| `tables-mdl-frmr-other-error` | In `negotiating.g.json`, `t05_frmr_response_received_no` reports `MDL_ERROR_indicate_E`. | `mdl-seeded-frmr-other`: FRMR not rejecting the XID, ignore option (`mdl-frmr-other`: NoMdlError at A, 4 steps, the unexpected answer after it) | NoMdlError at A, 2 steps |

They are made by this script, run from the repository root as `python3 -I script.py .`:

```python
import json, shutil, os, sys
root = sys.argv[1]
SRC = os.path.join(root, 'spec', 'json')
FIX = os.path.join(root, 'codegen', 'src', 'Packet.Sdl.TlaCheck', 'fixtures')
NOTE = 'SEEDED DEFECT (TlaCheck MDL fixture): '
def copy(name):
    dst = os.path.join(FIX, name)
    if os.path.exists(dst): shutil.rmtree(dst)
    shutil.copytree(SRC, dst)
    return dst
def edit(path, fn):
    d = json.load(open(path)); fn(d)
    with open(path, 'w') as fh: json.dump(d, fh, indent=2, ensure_ascii=False); fh.write('\n')
def path_of(d, name, pid):
    for s in d['subroutines']:
        if s['name'] == name:
            for p in s['paths']:
                if p['id'] == pid: return p
    raise KeyError(pid)
def trans(d, tid):
    for t in d['transitions']:
        if t['id'] == tid: return t
    raise KeyError(tid)

# Agreement: the initiator's accepting N1 path sets its transmit N1 to the default instead.
def agree(d):
    p = path_of(d, 'Complete_N1_Notification', 't01_complete_n1_notification_yes_yes')
    p['actions'] = [{'verb': 'Set Receive N1 to Default', 'kind': 'processing'}]
    p['notes'] = NOTE + 'the accepting path sets the default instead of accepting the response.'
edit(os.path.join(copy('tables-mdl-agree-broken'), 'n1_negotiation_subroutines.g.json'), agree)

# Termination: the retransmitting TM201 arm no longer counts.
def retry(d):
    t = trans(d, 't02_tm201_expiry_no')
    t['actions'] = [a for a in t['actions'] if a['verb'] != 'RC := RC + 1']
    t['notes'] = NOTE + 'RC := RC + 1 removed, so NM201 is never reached.'
edit(os.path.join(copy('tables-mdl-retry-unbounded'), 'negotiating.g.json'), retry)

# XID frame lost: Ready has no XID command arm.
def xid(d):
    d['transitions'] = [t for t in d['transitions'] if t['on'] != 'XID_command_received']
edit(os.path.join(copy('tables-mdl-xid-arm-deleted'), 'ready.g.json'), xid)

# MDL-ERROR on a clean exchange: Ready's answering arm also reports error A.
def spurious(d):
    t = trans(d, 't02_xid_command_received_yes')
    t['actions'].append({'verb': 'MDL_ERROR_indicate_A', 'kind': 'signal_upper'})
    t['notes'] = NOTE + 'the answering arm also reports MDL-ERROR (A).'
edit(os.path.join(copy('tables-mdl-spurious-error'), 'ready.g.json'), spurious)

# Keep unasked: OF Negotiation Response's no-field path sets modulo 128.
def unasked(d):
    p = path_of(d, 'OF_Negotiation_Response', 't07_of_negotiation_response_no')
    p['actions'] = [{'verb': 'Set Extended', 'kind': 'processing'}]
    p['notes'] = NOTE + 'an absent Optional Functions field sets modulo 128.'
edit(os.path.join(copy('tables-mdl-unasked-change'), 'optional_functions_subroutines.g.json'), unasked)

# Deadlock: MDL-NEGOTIATE Request in Ready does not start TM201.
def unstarted(d):
    t = trans(d, 't01_mdl_negotiate_request')
    t['actions'] = [a for a in t['actions'] if a['verb'] != 'Start TM201']
    t['notes'] = NOTE + 'Start TM201 removed, so a lost XID command is never retried.'
edit(os.path.join(copy('tables-mdl-timer-unstarted'), 'ready.g.json'), unstarted)

# Termination (review of #160): the giving-up TM201 arm restarts TM201 and stays in Negotiating, with no retransmission.
def livelock(d):
    t = trans(d, 't02_tm201_expiry_yes')
    t['actions'] = [{'verb': 'Start TM201', 'kind': 'processing'}]
    t['next'] = 'Negotiating'
    t['notes'] = NOTE + 'past NM201 the arm restarts TM201 and keeps negotiating, so the episode never returns to Ready.'
edit(os.path.join(copy('tables-mdl-retry-livelock'), 'negotiating.g.json'), livelock)

# Agreement, refusal: N1 Notification Response's refusal path keeps the current value.
def refusal_kept(d):
    p = path_of(d, 'N1_Notification_Response', 't02_n1_notification_response_yes_no')
    p['actions'] = [a for a in p['actions'] if a['verb'] != 'Set Transmit N1 to Default']
    p['notes'] = NOTE + 'the refusal path no longer falls back to the default.'
edit(os.path.join(copy('tables-mdl-refusal-kept'), 'n1_negotiation_subroutines.g.json'), refusal_kept)

# Agreement, refusal: Window Notification Response's refusal path accepts the value anyway.
def refusal_accepts(d):
    p = path_of(d, 'Window_Notification_Response', 't02_window_notification_response_yes_no')
    for a in p['actions']:
        if a['verb'] == 'Set Transmit k to Default': a['verb'] = 'Accept Transmit k From XID Command'
    p['notes'] = NOTE + 'the refusal path accepts the stated k anyway.'
edit(os.path.join(copy('tables-mdl-refusal-accepts'), 'window_negotiation_subroutines.g.json'), refusal_accepts)

# The answer rule: a completed negotiation is never confirmed.
def confirm_removed(d):
    t = trans(d, 't04_xid_response_received_yes')
    t['actions'] = [a for a in t['actions'] if a['verb'] != 'MDL_NEGOTIATE_confirm']
    t['notes'] = NOTE + 'MDL_NEGOTIATE_confirm removed, so layer 3 never hears back.'
edit(os.path.join(copy('tables-mdl-confirm-removed'), 'negotiating.g.json'), confirm_removed)

# NoMdlError on the FRMR arm that does not reject an XID.
def frmr_other_error(d):
    t = trans(d, 't05_frmr_response_received_no')
    t['actions'] = [{'verb': 'MDL_ERROR_indicate_E', 'kind': 'signal_upper'}]
    t['notes'] = NOTE + 'an FRMR that does not reject the XID reports MDL-ERROR (E).'
edit(os.path.join(copy('tables-mdl-frmr-other-error'), 'negotiating.g.json'), frmr_other_error)
print('ok')
```

## The MDL's lesser-of rule (packet-net/ax25sdl#165, #158 PR 7)

Three copies of `spec/json` at ax25spec bbad1a0 (the pin of `main` at 5841915), each with one edit (the last two from the review of #167), so that each clause of the new MDL check LesserOf, which counts the capability rows clean, has a seeded row both tools must catch (`MdlCheck.cs`; `docs/tla.md`, "The Management Data Link"). The edited path carries a `notes` field starting `SEEDED DEFECT`.

| Fixture | Edit | Scenario (`TlaCheck` row) | What fires, in both tools |
| --- | --- | --- | --- |
| `tables-mdl-lesser` | In `optional_functions_subroutines.g.json`, OF Negotiation Response's path `t02_of_negotiation_response_yes_yes_no_yes` (both can do modulo 128 and selective reject) draws `Set Implicit Reject` instead of `Set Selective Reject`. | `mdl-seeded-lesser` (`mdl-base`, clean, 4 states) | LesserOf at A, 3 steps (the two ends agree, on implicit reject) |
| `tables-mdl-lesser-mod` | In `optional_functions_subroutines.g.json`, the same path draws `Set Normal` instead of `Set Extended`. | `mdl-seeded-lesser-mod` (`mdl-base`) | LesserOf at A, 3 steps (both on modulo 8) |
| `tables-mdl-lesser-dup` | In `classes_of_procedures_negotiation_subroutines.g.json`, COP Negotiation Response's path `t01_cop_negotiation_response_yes_yes` (both can do full duplex) draws `Set Half Duplex` instead of `Set Full Duplex`. | `mdl-seeded-lesser-dup` (`mdl-base`) | LesserOf at A, 3 steps (both half duplex) |

The script, run from the repository root as `python3 -I script.py .`:

```python
import json, shutil, os, sys
root = sys.argv[1]
SRC = os.path.join(root, 'spec', 'json')
FIX = os.path.join(root, 'codegen', 'src', 'Packet.Sdl.TlaCheck', 'fixtures')
NOTE = 'SEEDED DEFECT (TlaCheck MDL fixture): '
def copy(name):
    dst = os.path.join(FIX, name)
    if os.path.exists(dst): shutil.rmtree(dst)
    shutil.copytree(SRC, dst)
    return dst
def edit(path, fn):
    d = json.load(open(path)); fn(d)
    with open(path, 'w') as fh: json.dump(d, fh, indent=2, ensure_ascii=False); fh.write('\n')
def path_of(d, name, pid):
    for s in d['subroutines']:
        if s['name'] == name:
            for p in s['paths']:
                if p['id'] == pid: return p
    raise KeyError(pid)

# Lesser of: OF Negotiation Response settles on implicit reject where both stations can do selective reject.
def lesser(d):
    p = path_of(d, 'OF_Negotiation_Response', 't02_of_negotiation_response_yes_yes_no_yes')
    for a in p['actions']:
        if a['verb'] == 'Set Selective Reject': a['verb'] = 'Set Implicit Reject'
    p['notes'] = NOTE + 'the path where both can do selective reject sets implicit reject.'
edit(os.path.join(copy('tables-mdl-lesser'), 'optional_functions_subroutines.g.json'), lesser)

# Lesser of, the modulus: OF Negotiation Response sets modulo 8 where both stations can do modulo 128.
def lesser_mod(d):
    p = path_of(d, 'OF_Negotiation_Response', 't02_of_negotiation_response_yes_yes_no_yes')
    for a in p['actions']:
        if a['verb'] == 'Set Extended': a['verb'] = 'Set Normal'
    p['notes'] = NOTE + 'the path where both can do modulo 128 sets modulo 8.'
edit(os.path.join(copy('tables-mdl-lesser-mod'), 'optional_functions_subroutines.g.json'), lesser_mod)

# Lesser of, the duplex: COP Negotiation Response sets half duplex where both stations can do full duplex.
def lesser_dup(d):
    p = path_of(d, 'COP_Negotiation_Response', 't01_cop_negotiation_response_yes_yes')
    for a in p['actions']:
        if a['verb'] == 'Set Full Duplex': a['verb'] = 'Set Half Duplex'
    p['notes'] = NOTE + 'the path where both can do full duplex sets half duplex.'
edit(os.path.join(copy('tables-mdl-lesser-dup'), 'classes_of_procedures_negotiation_subroutines.g.json'), lesser_dup)
print('ok')
```

## The MDL coupled to the Data Link (packet-net/ax25sdl#158 PR 3)

Four copies of `spec/json` at ax25spec bbad1a0 (the pin of `main` at 170f004), each with one edit (the fourth from review), so that every new rule of the coupled rows that counts something as clean has a row both tools must catch (`Scenarios.cs`, the `mdl-dl-*` rows; `docs/tla.md`, "The MDL coupled to the Data Link"). Every edited row carries a `notes` field starting `SEEDED DEFECT`. The coupled rows also use four of the MDL fixtures above: `tables-mdl-xid-arm-deleted` (XidLost and UndrawnInput with the MDL coupled), `tables-mdl-retry-unbounded` (Termination before SABME, against a peer that ignores XID) and `tables-mdl-confirm-removed` (the coupled rest rule: a Data Link that is up while its MDL never answers is not at rest).

| Fixture | Edit | Scenario (`TlaCheck` row) | What fires, in both tools |
| --- | --- | --- | --- |
| `tables-mdl-dl-srej-dropped` | In `connected.g.json`, every I frame arm that acknowledges (those that start with `Check_I_Frame_Acknowledged`) ends with `Set Implicit Reject`. | `mdl-dl-seeded-link-agree`: negotiation before SABME, A sends 1 frame once the link is up (`mdl-dl-before-sabme-data` on the real tables, clean, 10 states) | Agreement at B, 7 steps (the link clause: B left selective reject, A did not) |
| `tables-mdl-dl-k-reset` | The same arms end with `k := 8`. | `mdl-dl-seeded-settings`: the same with property 6 on and Agreement off (k := 8 also breaks B's stated limit; clean on the real tables, 10 states) | SettingsFixed at B, 7 steps |
| `tables-mdl-dl-t3-k8` | In `connected.g.json`, `t13_t3_expiry` ends with `k := 8`. | `mdl-dl-seeded-t3-k8`: after UA, B states a low limit, T3 on (`mdl-dl-t3-low-k` on the real tables, clean, 12 states) | Agreement at A, 5 steps (k above the peer's stated limit) |
| `tables-mdl-dl-responder-normal` | In `optional_functions_subroutines.g.json`, OF Negotiation Response's path `t02_of_negotiation_response_yes_yes_no_yes` (both can do modulo 128 and selective reject) draws `Set Normal` instead of `Set Extended`. | `mdl-dl-seeded-modulus`: negotiation after UA (`mdl-dl-after-ua` on the real tables, clean, 5 states) | ModulusFixed at B, 3 steps |

The script, run from the repository root:

```python
import json, shutil, os
F = 'codegen/src/Packet.Sdl.TlaCheck/fixtures/'
def copy(dst):
    os.makedirs(dst, exist_ok=True)
    for f in os.listdir('spec/json'): shutil.copy(os.path.join('spec/json', f), dst)
def edit(path, fn):
    d = json.load(open(path)); fn(d)
    with open(path, 'w') as fh: json.dump(d, fh, indent=2, ensure_ascii=False); fh.write('\n')
def i_arms_add(verb, why):
    def fn(d):
        for t in d['transitions']:
            if t['on'] == 'I_received' and t['actions'][0]['verb'] == 'Check_I_Frame_Acknowledged':
                t['actions'].append({'verb': verb, 'kind': 'processing'})
                t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): ' + why
    return fn
copy(F + 'tables-mdl-dl-srej-dropped')
edit(F + 'tables-mdl-dl-srej-dropped/connected.g.json', i_arms_add('Set Implicit Reject', 'every acknowledging I frame arm ends with Set Implicit Reject.'))
copy(F + 'tables-mdl-dl-k-reset')
edit(F + 'tables-mdl-dl-k-reset/connected.g.json', i_arms_add('k := 8', 'every acknowledging I frame arm ends with k := 8.'))
copy(F + 'tables-mdl-dl-responder-normal')
def normal(d):
    for sub in d['subroutines']:
        if sub['name'] != 'OF_Negotiation_Response': continue
        for p in sub['paths']:
            if p['id'] == 't02_of_negotiation_response_yes_yes_no_yes':
                p['actions'][0]['verb'] = 'Set Normal'
                p['notes'] = 'SEEDED DEFECT (TlaCheck fixture): the responder selects modulo 8 although both can do modulo 128.'
edit(F + 'tables-mdl-dl-responder-normal/optional_functions_subroutines.g.json', normal)
def t3k8(d):
    for t in d['transitions']:
        if t['id'] == 't13_t3_expiry':
            t['actions'].append({'verb': 'k := 8', 'kind': 'processing'})
            t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): T3 expiry puts the window back to 8, above a limit the peer stated.'
copy(F + 'tables-mdl-dl-t3-k8')
edit(F + 'tables-mdl-dl-t3-k8/connected.g.json', t3k8)
```

## The Link Multiplexer (packet-net/ax25sdl#158 PR 4)

Ten copies of `spec/json` at ax25spec bbad1a0 (the pin of `main` at 558ebc0), each with one edit to the Link Multiplexer's tables (five from the review), so that every rule of the `lm-*` rows that counts something as clean has a row both tools must catch (`Scenarios.cs`; `docs/tla.md`, "The Link Multiplexer"; `docs/mdl-lm-policies.md`, "Checks, and the rules that count as clean"). Every edited row carries a `notes` field starting `SEEDED DEFECT`. Each row is one frame from A at k = 2.

| Fixture | Edit | Scenario (`TlaCheck` row) | What fires, in both tools |
| --- | --- | --- | --- |
| `tables-lm-data-unseized` | In `link_mux_idle.g.json`, `t02_lm_data_request` starts with `PH-DATA Request`, before it seizes. | `lm-seeded-unseized` (`lm-base` on the real tables, clean, 22 states) | LmUnseized at A, 1 step |
| `tables-lm-data-twice` | In `link_mux_seized.g.json`, `t02_lm_data_request` sends `PH-DATA Request` twice. | `lm-seeded-twice` (`lm-base`) | LmFifo at A, 1 step (a duplicate) |
| `tables-lm-replace-drops` | In `link_mux_sieze_pending.g.json`, `t02_lm_data_request` loses `Replace on Current Queue`: the frame is taken and not kept. | `lm-seeded-replace-drops`: a physical layer that answers by a move (`lm-move`, clean, 29 states) | LmFifo at A, 1 step (a lost frame) |
| `tables-lm-no-confirm` | In `link_mux_sieze_pending.g.json`, `t07_ph_seize_confirm` loses `LM-SIEZE Confirm`. | `lm-seeded-no-confirm`: a physical layer that answers by a move, so B's LM-SEIZE Request is taken in Seize Pending (`lm-move`) | Deadlock, 13 steps (B's seize is never answered) |
| `tables-lm-no-release` | In `link_mux_subroutines.g.json`, Finish Current Transmission loses `PH-RELEASE Request`. | `lm-seeded-no-release` (`lm-base`); `lm-seeded-no-release-rest`, LmHeld off | LmHeld at A, 2 steps; Deadlock, 5 steps (the rest rule) |
| `tables-lm-seized-other-pending` (review) | In `link_mux_seized.g.json`, `t06_all_other_primitives__from_upper_layer` goes to Seize Pending. | `lm-seeded-seized-pending` (`lm-base`) | MachineError at A, 2 steps (reading 3 refuses it) |
| `tables-lm-data-after-ask` (review) | In `link_mux_idle.g.json`, `t02_lm_data_request` sends `PH-DATA Request` right after `PH-SIEZE Request`. | `lm-seeded-data-after-ask` (`lm-base`, the physical layer that grants at once) | LmUnseized at A, 1 step |
| `tables-lm-late-confirm-kept` (review) | In `link_mux_idle.g.json`, `t07_ph_seize_confirm` loses `PH-RELEASE Request`. | `lm-seeded-late-confirm-kept` (`lm-release-pending`, clean, 9789 states) | LmHeld at A, 12 steps |
| `tables-lm-release-noop` (review) | In `link_mux_seized.g.json`, `t04_lm_release_request` loses Finish Current Transmission. | `lm-seeded-release-noop` (`lm-base`) | LmHeld at A, 2 steps |
| `tables-lm-busy-unsuspended` (review) | In `link_mux_sieze_pending.g.json`, `t09_ph_busy_indication` loses `Suspend All Link Layer Timing`. | `lm-seeded-busy-unsuspended` (`lm-busy`, clean, 87 states) | LmTiming at A, 2 steps |

The script, run from the repository root:

```python
import json, shutil, os
root = '.'
src = os.path.join(root, 'spec', 'json')
fx = os.path.join(root, 'codegen', 'src', 'Packet.Sdl.TlaCheck', 'fixtures')
def copy(name):
    dst = os.path.join(fx, name)
    if os.path.exists(dst): shutil.rmtree(dst)
    os.makedirs(dst)
    for f in os.listdir(src): shutil.copy(os.path.join(src, f), dst)
    return dst
def edit(path, fn):
    d = json.load(open(path)); fn(d)
    with open(path, 'w') as fh: json.dump(d, fh, indent=2, ensure_ascii=False); fh.write('\n')
def tr(d, tid):
    return next(t for t in d['transitions'] if t['id'] == tid)
def note(t, text):
    t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): ' + text
# Property 1: Idle's LM-DATA Request arm hands the frame to the physical layer before it seizes.
d = copy('tables-lm-data-unseized')
def f1(d):
    t = tr(d, 't02_lm_data_request')
    t['actions'].insert(0, {'verb': 'PH-DATA Request', 'kind': 'signal_lower'})
    note(t, 'PH-DATA Request before PH-SIEZE Request.')
edit(os.path.join(d, 'link_mux_idle.g.json'), f1)
# Property 3, duplicate: Seized sends each LM-DATA Request twice.
d = copy('tables-lm-data-twice')
def f2(d):
    t = tr(d, 't02_lm_data_request')
    t['actions'].append({'verb': 'PH-DATA Request', 'kind': 'signal_lower'})
    note(t, 'PH-DATA Request twice.')
edit(os.path.join(d, 'link_mux_seized.g.json'), f2)
# Property 3, lost: Seize Pending drops an LM-DATA Request instead of putting it back.
d = copy('tables-lm-replace-drops')
def f3(d):
    t = tr(d, 't02_lm_data_request')
    t['actions'] = []
    note(t, 'Replace on Current Queue removed: the frame is consumed and not kept.')
edit(os.path.join(d, 'link_mux_sieze_pending.g.json'), f3)
# Property 2, answer: Seize Pending's PH-SEIZE Confirm does not confirm to the Data Link.
d = copy('tables-lm-no-confirm')
def f4(d):
    t = tr(d, 't07_ph_seize_confirm')
    t['actions'] = []
    note(t, 'LM-SIEZE Confirm removed.')
edit(os.path.join(d, 'link_mux_sieze_pending.g.json'), f4)
# Property 2, release: Finish Current Transmission does not release the channel.
d = copy('tables-lm-no-release')
def f5(d):
    s = next(x for x in d['subroutines'] if x['name'] == 'Finish_Current_Transmission')
    p = s['paths'][0]
    p['actions'] = [a for a in p['actions'] if a['verb'] != 'PH-RELEASE Request']
    p['notes'] = 'SEEDED DEFECT (TlaCheck fixture): PH-RELEASE Request removed.'
edit(os.path.join(d, 'link_mux_subroutines.g.json'), f5)
# Review of #162. ax25spec#122's reading applies only to the 2017 slip: Seized's All Other Primitives to Seize Pending is refused.
d = copy('tables-lm-seized-other-pending')
def f6(d):
    t = tr(d, 't06_all_other_primitives__from_upper_layer')
    t['next'] = 'SiezePending'
    note(t, 'next state Seize Pending instead of Idle.')
edit(os.path.join(d, 'link_mux_seized.g.json'), f6)
# Property 1 with the immediate physical layer: Idle's LM-DATA Request arm sends right after asking, before the confirm.
d = copy('tables-lm-data-after-ask')
def f7(d):
    t = tr(d, 't02_lm_data_request')
    t['actions'].insert(1, {'verb': 'PH-DATA Request', 'kind': 'signal_lower'})
    note(t, 'PH-DATA Request right after PH-SIEZE Request.')
edit(os.path.join(d, 'link_mux_idle.g.json'), f7)
# LmHeld: Idle's late PH-SEIZE Confirm keeps the channel.
d = copy('tables-lm-late-confirm-kept')
def f8(d):
    t = tr(d, 't07_ph_seize_confirm')
    t['actions'] = []
    note(t, 'PH-RELEASE Request removed.')
edit(os.path.join(d, 'link_mux_idle.g.json'), f8)
# LmHeld: Seized's LM-RELEASE Request goes to Idle without finishing the transmission.
d = copy('tables-lm-release-noop')
def f9(d):
    t = tr(d, 't04_lm_release_request')
    t['actions'] = []
    note(t, 'Finish Current Transmission removed.')
edit(os.path.join(d, 'link_mux_seized.g.json'), f9)
# LmTiming: Seize Pending's PH-BUSY Indication does not suspend link layer timing.
d = copy('tables-lm-busy-unsuspended')
def f10(d):
    t = tr(d, 't09_ph_busy_indication')
    t['actions'] = []
    note(t, 'Suspend All Link Layer Timing removed.')
edit(os.path.join(d, 'link_mux_sieze_pending.g.json'), f10)
```

## The Link Multiplexer with two clients (packet-net/ax25sdl#158 PR 5)

Four copies of `spec/json` at ax25spec bbad1a0 (the pin of `main` at ad2a212; two from the review), each with one edit to the Link Multiplexer's tables, so that the new rules of the `lm2-*` rows (mutual exclusion and no starvation) each have a row both tools must catch (`Scenarios.cs`; `docs/tla.md`, "Two clients (PR 5)"; `docs/mdl-lm-policies.md`, "Two clients"). Every edited row carries a `notes` field starting `SEEDED DEFECT`. Each row is station A's two Data Links on its one LM, k = 1, one frame from each (`lm2-base` on the real tables, clean, 841 states; `lm2-move` with a physical layer that grants by a move, clean, 1481).

| Fixture | Edit | Scenario (`TlaCheck` row) | What fires, in both tools |
| --- | --- | --- | --- |
| `tables-lm-seized-pushes-other` | In `link_mux_seized.g.json`, `t06_all_other_primitives__from_upper_layer` does `Push On Current Queue` instead of Queue Event: another client's primitive joins this turn. | `lm2-seeded-pushes-other` (`lm2-base`) | LmExclusive at A, 2 steps |
| `tables-lm-pending-drops` | In `link_mux_sieze_pending.g.json`, `t05_all_other_primitives__from_upper_layer` loses Queue Event: the primitive is taken and not kept. | `lm2-seeded-pending-drops` (`lm2-move`); `lm2-seeded-pending-starved` (two frames from A's first Data Link, LmFifo off); `lm2-seeded-pending-rest` (LmFifo off) | LmFifo at A, 2 steps; LmStarved at A, 18 steps; Deadlock, 25 steps |
| `tables-lm-pending-pushes-other` (review) | In `link_mux_sieze_pending.g.json`, `t05_all_other_primitives__from_upper_layer` does `Push On Current Queue` instead of Queue Event. | `lm2-seeded-pending-pushes-other` (`lm2-move`) | LmExclusive at A, 3 steps |
| `tables-lm-current-to-awaiting` (review) | In `link_mux_subroutines.g.json`, Queue Event's `t01_queue_event_yes` pushes the current client's primitive onto the Awaiting Queue. | `lm2-seeded-current-to-awaiting` (`lm2-back`'s scenario) | clean, 1857 states; without the per-client Move, LmExclusive at A in 6 (explorer) |

The script, run from the repository root:

```python
import json, shutil, os
root = '.'
src = os.path.join(root, 'spec', 'json')
fx = os.path.join(root, 'codegen', 'src', 'Packet.Sdl.TlaCheck', 'fixtures')
def copy(name):
    dst = os.path.join(fx, name)
    if os.path.exists(dst): shutil.rmtree(dst)
    os.makedirs(dst)
    for f in os.listdir(src): shutil.copy(os.path.join(src, f), dst)
    return dst
def edit(path, fn):
    d = json.load(open(path)); fn(d)
    with open(path, 'w') as fh: json.dump(d, fh, indent=2, ensure_ascii=False); fh.write('\n')
def tr(d, tid):
    return next(t for t in d['transitions'] if t['id'] == tid)
def note(t, text):
    t['notes'] = 'SEEDED DEFECT (TlaCheck fixture): ' + text
# LmExclusive: Seized pushes another client's primitive onto the Current Queue instead of queueing it by its requestor.
d = copy('tables-lm-seized-pushes-other')
def g1(d):
    t = tr(d, 't06_all_other_primitives__from_upper_layer')
    t['actions'] = [{'verb': 'Push On Current Queue', 'kind': 'internal_out'}]
    note(t, 'Push On Current Queue instead of Queue Event.')
edit(os.path.join(d, 'link_mux_seized.g.json'), g1)
# Starvation: Seize Pending queues nothing for another client's primitive.
d = copy('tables-lm-pending-drops')
def g2(d):
    t = tr(d, 't05_all_other_primitives__from_upper_layer')
    t['actions'] = []
    note(t, 'Queue Event removed: the primitive is consumed and not kept.')
edit(os.path.join(d, 'link_mux_sieze_pending.g.json'), g2)
# Review of #163: Seize Pending pushes another client's primitive onto the Current Queue instead of queueing it by its requestor.
d = copy('tables-lm-pending-pushes-other')
def g3(d):
    t = tr(d, 't05_all_other_primitives__from_upper_layer')
    t['actions'] = [{'verb': 'Push On Current Queue', 'kind': 'internal_out'}]
    note(t, 'Push On Current Queue instead of Queue Event.')
edit(os.path.join(d, 'link_mux_sieze_pending.g.json'), g3)
# Review of #163: Queue Event puts the current client's own primitive on the Awaiting Queue.
d = copy('tables-lm-current-to-awaiting')
def g4(d):
    s = next(x for x in d['subroutines'] if x['name'] == 'Queue_Event')
    p = next(x for x in s['paths'] if x['id'] == 't01_queue_event_yes')
    p['actions'] = [{'verb': 'Push on Awaiting Queue', 'kind': 'internal_out'}]
    p['notes'] = 'SEEDED DEFECT (TlaCheck fixture): Push on Awaiting Queue instead of Push On Current Queue.'
edit(os.path.join(d, 'link_mux_subroutines.g.json'), g4)
```
