*Informative. Generated from the SDL transcription; where a table and its figure differ, the figure governs. [upper] and [lower] mark signals from or to that layer, [internal] internal signals, [subroutine] subroutine calls.*

### State 0 Disconnected (Figure C4.1)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| DL-DISCONNECT.Request \[upper\] |  | DL-DISCONNECT.Confirm \[upper\] | 0 Disconnected (unchanged) |
| DL-UNIT-DATA.Request \[upper\] |  | UI Command \[lower\] | 0 Disconnected (unchanged) |
| DL-CONNECT.Request \[upper\] |  | SRT := Initial Default<br>T1V := 2 \* SRT<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated | 1 Awaiting Connection |
| All Other Primitives \[upper\] |  |  | 0 Disconnected (unchanged) |
| All Other Commands \[lower\] |  | F := P<br>DM \[lower\] | 0 Disconnected (unchanged) |
| All Other Primitives \[lower\] |  | Discard Primitive | 0 Disconnected (unchanged) |
| Control Field Error \[lower\] |  | DL-ERROR.Indication (L) \[upper\] | 0 Disconnected (unchanged) |
| Info Not Permitted In Frame \[lower\] |  | DL-ERROR.Indication (M) \[upper\] | 0 Disconnected (unchanged) |
| U or S Frame Length Error \[lower\] |  | DL-ERROR.Indication (N) \[upper\] | 0 Disconnected (unchanged) |
| UA \[lower\] |  | DL-ERROR.Indication (C,D) \[upper\] | 0 Disconnected (unchanged) |
| UI \[lower\] | P == 1? Yes | UI Check \[subroutine\]<br>F := 1<br>DM \[lower\] | 0 Disconnected (unchanged) |
| UI \[lower\] | P == 1? No | UI Check \[subroutine\] | 0 Disconnected (unchanged) |
| DISC \[lower\] |  | F := P<br>DM \[lower\] | 0 Disconnected (unchanged) |
| SABM \[lower\] | Able to Establish? Yes | F := P<br>Set Version 2.0<br>UA \[lower\]<br>Clear Exception Conditions \[subroutine\]<br>V(s) := 0<br>V(a) := 0<br>V(r) := 0<br>DL Connect Indication \[upper\]<br>SRT := Initial Default<br>T1V := 2 \* SRT<br>Start T3<br>RC := 0 | 3 Connected |
| SABM \[lower\] | Able to Establish? No | F := P<br>DM \[lower\] | 0 Disconnected (unchanged) |
| SABME \[lower\] | Able to Establish? Yes | F := P<br>Set Version 2.2<br>UA \[lower\]<br>Clear Exception Conditions \[subroutine\]<br>V(s) := 0<br>V(a) := 0<br>V(r) := 0<br>DL Connect Indication \[upper\]<br>SRT := Initial Default<br>T1V := 2 \* SRT<br>Start T3<br>RC := 0 | 3 Connected |
| SABME \[lower\] | Able to Establish? No | F := P<br>DM \[lower\] | 0 Disconnected (unchanged) |

### State 1 Awaiting Connection (Figure C4.2)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| DL-DISCONNECT.Request \[upper\] |  | Save: Requeue Request | 1 Awaiting Connection (unchanged) |
| DISC \[lower\] |  | F := P<br>DM \[lower\] | 1 Awaiting Connection (unchanged) |
| DM \[lower\] | F == 1? Yes | Discard Frame Queue<br>DL-DISCONNECT.Indication \[upper\]<br>Stop T1 | 0 Disconnected |
| DM \[lower\] | F == 1? No |  | 1 Awaiting Connection (unchanged) |
| UA \[lower\] | F == 1? Yes<br>Layer 3 Initiated? Yes | DL-CONNECT.Confirm \[upper\]<br>Stop T1<br>Start T3<br>V(s) := 0<br>V(a) := 0<br>V(r) := 0<br>Select T1 Value \[subroutine\] | 3 Connected |
| UA \[lower\] | F == 1? Yes<br>Layer 3 Initiated? No<br>V(s) == V(a)? Yes | Stop T1<br>Start T3<br>V(s) := 0<br>V(a) := 0<br>V(r) := 0<br>Select T1 Value \[subroutine\] | 3 Connected |
| UA \[lower\] | F == 1? Yes<br>Layer 3 Initiated? No<br>V(s) == V(a)? No | SRT := Initial Default<br>T1V := 2 \* SRT<br>Start T1<br>DL-CONNECT.Confirm \[upper\]<br>Stop T1<br>Start T3<br>V(s) := 0<br>V(a) := 0<br>V(r) := 0<br>Select T1 Value \[subroutine\] | 3 Connected |
| UA \[lower\] | F == 1? No | DL-ERROR.Indication (D) \[upper\] | 1 Awaiting Connection (unchanged) |
| Timer T1 Expiry \[lower\] | RC == N2? Yes | Discard Frame Queue<br>DL-ERROR.Indication (G) \[upper\]<br>DL-DISCONNECT.Indication \[upper\] | 0 Disconnected |
| Timer T1 Expiry \[lower\] | RC == N2? No | RC := RC + 1<br>SABM (P == 1) \[lower\]<br>Select T1 Value \[subroutine\]<br>Start T1 | 1 Awaiting Connection (unchanged) |
| All Other Primitives \[lower\] |  |  | 1 Awaiting Connection (unchanged) |
| DL-CONNECT.Request \[upper\] |  | Discard Queue<br>Set Layer 3 Initiated | 1 Awaiting Connection (unchanged) |
| DL-UNIT-DATA.Request \[upper\] |  | UI Command \[lower\] | 1 Awaiting Connection (unchanged) |
| DL-DATA.Request \[upper\] | Layer 3 Initiated? Yes |  | 1 Awaiting Connection (unchanged) |
| DL-DATA.Request \[upper\] | Layer 3 Initiated? No | Push Frame on Queue \[internal\] | 1 Awaiting Connection (unchanged) |
| I Frame Pops Off I Frame Queue \[internal\] | Layer 3 Initiated? Yes |  | 1 Awaiting Connection (unchanged) |
| I Frame Pops Off I Frame Queue \[internal\] | Layer 3 Initiated? No | Push Frame on Queue \[internal\] | 1 Awaiting Connection (unchanged) |
| All Other Primitives \[upper\] |  |  | 1 Awaiting Connection (unchanged) |
| UI \[lower\] | P == 1? Yes | UI Check \[subroutine\]<br>DM F=1 \[lower\] | 1 Awaiting Connection (unchanged) |
| UI \[lower\] | P == 1? No | UI Check \[subroutine\] | 1 Awaiting Connection (unchanged) |
| Control Field Error \[lower\] |  | DL-ERROR.Indication (L) \[upper\] | 1 Awaiting Connection (unchanged) |
| Info Not Permitted in Frame \[lower\] |  | DL-ERROR.Indication (M) \[upper\] | 1 Awaiting Connection (unchanged) |
| U or S Frame Length Error \[lower\] |  | DL-ERROR.Indication (N) \[upper\] | 1 Awaiting Connection (unchanged) |
| SABM \[lower\] |  | F := P<br>UA \[lower\] | 1 Awaiting Connection (unchanged) |
| SABME \[lower\] |  | F := P<br>DM \[lower\] | 5 Awaiting V2.2 Connection |

### State 2 Awaiting Release (Figure C4.3)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| DL-DISCONNECT.Request \[upper\] |  | Expedited DM \[lower\] | 2 Awaiting Release (unchanged) |
| Timer T1 Expiry \[lower\] | RC == N2? Yes | DL-ERROR.Indication (G) \[upper\]<br>DL-DISCONNECT.Indication \[upper\] | 0 Disconnected |
| Timer T1 Expiry \[lower\] | RC == N2? No | RC := RC + 1<br>DISC (P = 1) \[lower\]<br>Select T1 Value \[subroutine\]<br>Start T1 | 2 Awaiting Release (unchanged) |
| UA \[lower\] | F == 1? Yes | DL-DISCONNECT.Confirm \[upper\]<br>Stop T1 | 0 Disconnected |
| UA \[lower\] | F == 1? No | DL-ERROR.Indication (D) \[upper\] | 2 Awaiting Release (unchanged) |
| All Other Primitives \[lower\] |  |  | 2 Awaiting Release (unchanged) |
| DL-UNIT-DATA.Request \[upper\] |  | UI Command \[lower\] | 2 Awaiting Release (unchanged) |
| All Other Primitives \[upper\] |  |  | 2 Awaiting Release (unchanged) |
| Control Field Error \[lower\] |  | DL-ERROR.Indication (L) \[upper\] | 2 Awaiting Release (unchanged) |
| Info Not Permitted In Frame \[lower\] |  | DL-ERROR.Indication (M) \[upper\] | 2 Awaiting Release (unchanged) |
| U or S Frame Length Error \[lower\] |  | DL-ERROR.Indication (N) \[upper\] | 2 Awaiting Release (unchanged) |
| SABM \[lower\] |  | F := P<br>Expedited DM \[lower\] | 2 Awaiting Release (unchanged) |
| SABME \[lower\] |  | F := P<br>Expedited DM \[lower\] | 2 Awaiting Release (unchanged) |
| DISC \[lower\] |  | F := P<br>Expedited UA \[lower\] | 2 Awaiting Release (unchanged) |
| DM \[lower\] | F == 1? Yes | DL-DISCONNECT.Confirm \[upper\]<br>Stop T1 | 0 Disconnected |
| DM \[lower\] | F == 1? No |  | 2 Awaiting Release (unchanged) |
| UI \[lower\] | P == 1? Yes | UI Check \[subroutine\]<br>DM F = 1 \[lower\] | 2 Awaiting Release (unchanged) |
| UI \[lower\] | P == 1? No | UI Check \[subroutine\] | 2 Awaiting Release (unchanged) |
| I, RR, RNR, REJ or SREJ Commands \[lower\] | P == 1? Yes | DM F = 1 \[lower\] | 2 Awaiting Release (unchanged) |
| I, RR, RNR, REJ or SREJ Commands \[lower\] | P == 1? No |  | 2 Awaiting Release (unchanged) |

### State 3 Connected (Figure C4.4)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| DL-DISCONNECT.Request \[upper\] |  | Discard I Frame Queue<br>RC := 0<br>DISC (P = 1) \[lower\]<br>Stop T3<br>Start T1 | 2 Awaiting Release |
| DL-DATA.Request \[upper\] |  | Push on I Frame Queue (note: word order?) \[internal\] | 3 Connected (unchanged) |
| I Frame Pops Off I Frame Queue \[internal\] | Peer Receiver Busy? Yes | Push on I Frame Queue \[internal\] | 3 Connected (unchanged) |
| I Frame Pops Off I Frame Queue \[internal\] | Peer Receiver Busy? No<br>V(s) == V(a) + k? Yes | Push on I Frame Queue \[internal\] | 3 Connected (unchanged) |
| I Frame Pops Off I Frame Queue \[internal\] | Peer Receiver Busy? No<br>V(s) == V(a) + k? No<br>T1 Running? Yes | N(s) := V(s)<br>N(r) := V(r)<br>p := 0<br>I Command \[lower\]<br>V(s) := V(s) + 1<br>Clear Acknowledge Pending | 3 Connected (unchanged) |
| I Frame Pops Off I Frame Queue \[internal\] | Peer Receiver Busy? No<br>V(s) == V(a) + k? No<br>T1 Running? No | N(s) := V(s)<br>N(r) := V(r)<br>p := 0<br>I Command \[lower\]<br>V(s) := V(s) + 1<br>Clear Acknowledge Pending<br>Stop T3<br>Start T1 | 3 Connected (unchanged) |
| DL-UNIT-DATA.Request \[upper\] |  | UI Command \[lower\] | 3 Connected (unchanged) |
| DL-FLOW-OFF.Request \[upper\] | Own Receiver Busy? Yes | Set Own Receiver Busy<br>RNR Response \[lower\]<br>Clear Acknowledge Pending | 3 Connected (unchanged) |
| DL-FLOW-OFF.Request \[upper\] | Own Receiver Busy? No |  | 3 Connected (unchanged) |
| DL-FLOW-ON.Request \[upper\] | Own Receiver Busy? Yes<br>T1 Running? Yes | Clear Own Receiver Busy<br>RR Command \[lower\]<br>Clear Acknowledge Pending | 3 Connected (unchanged) |
| DL-FLOW-ON.Request \[upper\] | Own Receiver Busy? Yes<br>T1 Running? No | Clear Own Receiver Busy<br>RR Command \[lower\]<br>Clear Acknowledge Pending<br>Stop T3<br>Start T1 | 3 Connected (unchanged) |
| DL-FLOW-ON.Request \[upper\] | Own Receiver Busy? No |  | 3 Connected (unchanged) |
| DL-CONNECT.Request \[upper\] | Version 2.2? Yes | Discard I Frame Queue<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated | 5 Awaiting V2.2 Connection |
| DL-CONNECT.Request \[upper\] | Version 2.2? No | Discard I Frame Queue<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated | 1 Awaiting Connection |
| All Other Primitives \[upper\] |  |  | 3 Connected (unchanged) |
| Control Field Error \[lower\] | Version 2.2? Yes | DL-ERROR.Indication (L) \[upper\]<br>Discard I Frame Queue<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated | 5 Awaiting V2.2 Connection |
| Control Field Error \[lower\] | Version 2.2? No | DL-ERROR.Indication (L) \[upper\]<br>Discard I Frame Queue<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated | 1 Awaiting Connection |
| Info Not Permitted in Frame \[lower\] | Version 2.2? Yes | DL-ERROR.Indication (M) \[upper\]<br>Discard I Frame Queue<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated | 5 Awaiting V2.2 Connection |
| Info Not Permitted in Frame \[lower\] | Version 2.2? No | DL-ERROR.Indication (M) \[upper\]<br>Discard I Frame Queue<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated | 1 Awaiting Connection |
| U or S Frame Length Error \[lower\] | Version 2.2? Yes | DL-ERROR.Indication (N) \[upper\]<br>Discard I Frame Queue<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated | 5 Awaiting V2.2 Connection |
| U or S Frame Length Error \[lower\] | Version 2.2? No | DL-ERROR.Indication (N) \[upper\]<br>Discard I Frame Queue<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated | 1 Awaiting Connection |
| Timer T1 Expiry \[lower\] |  | RC := 1<br>Transmit Enquery \[subroutine\] | 4 Timer Recovery |
| Timer T3 Expiry \[lower\] |  | RC := 1<br>Transmit Enquery \[subroutine\] | 4 Timer Recovery |
| SABM \[lower\] | V(s) == V(a)? Yes | F := P<br>Set Version 2.0<br>UA \[lower\]<br>Clear Exception Conditions \[subroutine\]<br>DL-ERROR.Indication (F) \[upper\]<br>Stop T1<br>Start T3<br>V(a) := 0<br>V(s) := 0<br>V(r) := 0<br>RC := 0 | 3 Connected (unchanged) |
| SABM \[lower\] | V(s) == V(a)? No | F := P<br>Set Version 2.0<br>UA \[lower\]<br>Clear Exception Conditions \[subroutine\]<br>DL-ERROR.Indication (F) \[upper\]<br>Discard I Frame Queue<br>DL-CONNECT.Indication \[upper\]<br>Stop T1<br>Start T3<br>V(a) := 0<br>V(s) := 0<br>V(r) := 0<br>RC := 0 | 3 Connected (unchanged) |
| SABME \[lower\] | V(s) == V(a)? Yes | F := P<br>Set Version 2.2<br>UA \[lower\]<br>Clear Exception Conditions \[subroutine\]<br>DL-ERROR.Indication (F) \[upper\]<br>Stop T1<br>Start T3<br>V(a) := 0<br>V(s) := 0<br>V(r) := 0<br>RC := 0 | 3 Connected (unchanged) |
| SABME \[lower\] | V(s) == V(a)? No | F := P<br>Set Version 2.2<br>UA \[lower\]<br>Clear Exception Conditions \[subroutine\]<br>DL-ERROR.Indication (F) \[upper\]<br>Discard I Frame Queue<br>DL-CONNECT.Indication \[upper\]<br>Stop T1<br>Start T3<br>V(a) := 0<br>V(s) := 0<br>V(r) := 0<br>RC := 0 | 3 Connected (unchanged) |
| FRMR \[lower\] | Version 2.2? Yes | DL-ERROR.Indication (K) \[upper\]<br>Establish Data Link \[subroutine\]<br>Clear Layer 3 Initiated | 5 Awaiting V2.2 Connection |
| FRMR \[lower\] | Version 2.2? No | DL-ERROR.Indication (K) \[upper\]<br>Establish Data Link \[subroutine\]<br>Clear Layer 3 Initiated | 1 Awaiting Connection |
| UA \[lower\] | Version 2.2? Yes | DL-ERROR.Indication (K) \[upper\]<br>Establish Data Link \[subroutine\]<br>Clear Layer 3 Initiated | 5 Awaiting V2.2 Connection |
| UA \[lower\] | Version 2.2? No | DL-ERROR.Indication (K) \[upper\]<br>Establish Data Link \[subroutine\]<br>Clear Layer 3 Initiated | 1 Awaiting Connection |
| UI \[lower\] | P == 1? Yes | UI Check \[subroutine\]<br>Enquiry Response (F = 1) \[subroutine\] | 3 Connected (unchanged) |
| UI \[lower\] | P == 1? No | UI Check \[subroutine\] | 3 Connected (unchanged) |
| DISC \[lower\] |  | Discard I Frame Queue<br>F := P<br>UA \[lower\]<br>DL-DISCONNECT.Indication \[upper\]<br>Stop T3<br>Start T1 | 0 Disconnected |
| DM \[lower\] |  | DL-ERROR.Indication (E) \[upper\]<br>DL-DISCONNECT.Indication \[upper\]<br>Discard I Frame Queue<br>Stop T1<br>Stop T3 | 0 Disconnected |
| RR \[lower\] | V(a) \<= N(r) \<= V(s)? Yes | Clear Peer Busy<br>Check Need For Response \[subroutine\]<br>Check I Frame Acknowledged \[subroutine\] | 3 Connected (unchanged) |
| RR \[lower\] | V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? Yes | Clear Peer Busy<br>Check Need For Response \[subroutine\]<br>N(r) Error Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| RR \[lower\] | V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? No | Clear Peer Busy<br>Check Need For Response \[subroutine\]<br>N(r) Error Recovery \[subroutine\] | 1 Awaiting Connection |
| RNR \[lower\] | V(a) \<= N(r) \<= V(s)? Yes | Set Peer Busy<br>Check Need For Response \[subroutine\]<br>Check I Frame Acknowledged \[subroutine\] | 3 Connected (unchanged) |
| RNR \[lower\] | V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? Yes | Set Peer Busy<br>Check Need For Response \[subroutine\]<br>N(r) Error Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| RNR \[lower\] | V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? No | Set Peer Busy<br>Check Need For Response \[subroutine\]<br>N(r) Error Recovery \[subroutine\] | 1 Awaiting Connection |
| LM-SEIZE.Confirm \[lower\] | Ack Pending? Yes | Clear Acknowledge Pending<br>Enquiry Response (F = 0) \[subroutine\]<br>LM-RELEASE.Request \[lower\] | 3 Connected (unchanged) |
| LM-SEIZE.Confirm \[lower\] | Ack Pending? No | LM-RELEASE.Request \[lower\] | 3 Connected (unchanged) |
| SREJ \[lower\] | V(a) \<= N(r) \<= V(s)? Yes<br>P/F == 1? Yes | Clear Peer Busy<br>Check Need For Response \[subroutine\]<br>V(a) := N(r)<br>Stop T1<br>Start T3<br>Select T1 Value \[subroutine\]<br>Push Old I Frame N(r) on Queue \[internal\]<br>LM-DATA.Request \[lower\]<br>Stop T3<br>Start T1<br>Clear Acknowledge Pending | 3 Connected (unchanged) |
| SREJ \[lower\] | V(a) \<= N(r) \<= V(s)? Yes<br>P/F == 1? No | Clear Peer Busy<br>Check Need For Response \[subroutine\]<br>Stop T1<br>Start T3<br>Select T1 Value \[subroutine\]<br>Push Old I Frame N(r) on Queue \[internal\]<br>LM-DATA.Request \[lower\]<br>Stop T3<br>Start T1<br>Clear Acknowledge Pending | 3 Connected (unchanged) |
| SREJ \[lower\] | V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? Yes | Clear Peer Busy<br>Check Need For Response \[subroutine\]<br>N(r) Error Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| SREJ \[lower\] | V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? No | Clear Peer Busy<br>Check Need For Response \[subroutine\]<br>N(r) Error Recovery \[subroutine\] | 1 Awaiting Connection |
| REJ \[lower\] | V(a) \<= N(r) \<= V(s)? Yes | Clear Peer Busy<br>Check Need For Response \[subroutine\]<br>V(a) := N(r)<br>Start T1<br>Stop T3<br>Clear Acknowledge Pending<br>Select T1 Value \[subroutine\]<br>Invoke Retransmission \[subroutine\] | 3 Connected (unchanged) |
| REJ \[lower\] | V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? Yes | Clear Peer Busy<br>Check Need For Response \[subroutine\]<br>N(r) Error Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| REJ \[lower\] | V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? No | Clear Peer Busy<br>Check Need For Response \[subroutine\]<br>N(r) Error Recovery \[subroutine\] | 1 Awaiting Connection |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>Own Receiver Busy? Yes<br>P == 1? Yes | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame<br>F := 1<br>N(r) := V(r)<br>RR \[lower\]<br>Clear Acknowledge Pending | 3 Connected (unchanged) |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>Own Receiver Busy? Yes<br>P == 1? No | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame | 3 Connected (unchanged) |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>Own Receiver Busy? No<br>N(s) == V(r)? Yes<br>P == 1? Yes | Check I Frames Acknowledged \[subroutine\]<br>V(r) := V(r) + 1<br>Clear Reject Exception<br>Decrement Sreject Exception if \> 0<br>DL-DATA.Indication \[upper\]<br>Repeat while V(r) I Frame Stored? Yes, tested before each pass:<br>&nbsp;&nbsp;&nbsp;&nbsp;Retrieve Stored V(r) I Frame<br>&nbsp;&nbsp;&nbsp;&nbsp;DL-DATA.Indication \[upper\]<br>&nbsp;&nbsp;&nbsp;&nbsp;V(r) := V(r) + 1<br>End repeat<br>F := 1<br>N(r) := V(r)<br>RR \[lower\]<br>Clear Acknowledge Pending | 3 Connected (unchanged) |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>Own Receiver Busy? No<br>N(s) == V(r)? Yes<br>P == 1? No<br>Ack Pending? Yes | Check I Frames Acknowledged \[subroutine\]<br>V(r) := V(r) + 1<br>Clear Reject Exception<br>Decrement Sreject Exception if \> 0<br>DL-DATA.Indication \[upper\]<br>Repeat while V(r) I Frame Stored? Yes, tested before each pass:<br>&nbsp;&nbsp;&nbsp;&nbsp;Retrieve Stored V(r) I Frame<br>&nbsp;&nbsp;&nbsp;&nbsp;DL-DATA.Indication \[upper\]<br>&nbsp;&nbsp;&nbsp;&nbsp;V(r) := V(r) + 1<br>End repeat | 3 Connected (unchanged) |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>Own Receiver Busy? No<br>N(s) == V(r)? Yes<br>P == 1? No<br>Ack Pending? No | Check I Frames Acknowledged \[subroutine\]<br>V(r) := V(r) + 1<br>Clear Reject Exception<br>Decrement Sreject Exception if \> 0<br>DL-DATA.Indication \[upper\]<br>Repeat while V(r) I Frame Stored? Yes, tested before each pass:<br>&nbsp;&nbsp;&nbsp;&nbsp;Retrieve Stored V(r) I Frame<br>&nbsp;&nbsp;&nbsp;&nbsp;DL-DATA.Indication \[upper\]<br>&nbsp;&nbsp;&nbsp;&nbsp;V(r) := V(r) + 1<br>End repeat<br>LM-SEIZE.Request \[lower\]<br>Set Acknowledgement Pending | 3 Connected (unchanged) |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>Own Receiver Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? Yes<br>Reject Exception? Yes<br>P == 1? Yes | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame<br>F := 1<br>N(r) := V(r)<br>RR \[lower\]<br>Clear Acknowledge Pending | 3 Connected (unchanged) |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>Own Receiver Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? Yes<br>Reject Exception? Yes<br>P == 1? No | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame | 3 Connected (unchanged) |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>Own Receiver Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? Yes<br>Reject Exception? No<br>SREJ Enabled? Yes<br>SReject Exception \> 0? Yes | Check I Frames Acknowledged \[subroutine\]<br>Save Contents of I Frame<br>N(r) := N(s)<br>F := 0<br>Increment Sreject Exception<br>SREJ \[lower\] | 3 Connected (unchanged) |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>Own Receiver Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? Yes<br>Reject Exception? No<br>SREJ Enabled? Yes<br>SReject Exception \> 0? No<br>N(s) \> V(r) + 1? Yes | Check I Frames Acknowledged \[subroutine\]<br>Save Contents of I Frame<br>Discard Contents of I Frame<br>Set Reject Exception<br>F := P<br>N(r) := V(r)<br>REJ \[lower\]<br>Clear Acknowledge Pending | 3 Connected (unchanged) |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>Own Receiver Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? Yes<br>Reject Exception? No<br>SREJ Enabled? Yes<br>SReject Exception \> 0? No<br>N(s) \> V(r) + 1? No | Check I Frames Acknowledged \[subroutine\]<br>Save Contents of I Frame<br>N(r) := V(r)<br>F := 1<br>Increment Sreject Exception<br>SREJ \[lower\] | 3 Connected (unchanged) |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>Own Receiver Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? Yes<br>Reject Exception? No<br>SREJ Enabled? No | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame<br>Set Reject Exception<br>F := P<br>N(r) := V(r)<br>REJ \[lower\]<br>Clear Acknowledge Pending | 3 Connected (unchanged) |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>Own Receiver Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? No<br>P == 1? Yes | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame<br>F := 1<br>N(r) := V(r)<br>RR \[lower\]<br>Clear Acknowledge Pending | 3 Connected (unchanged) |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>Own Receiver Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? No<br>P == 1? No | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame | 3 Connected (unchanged) |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? Yes | N(r) Error Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? No | N(r) Error Recovery \[subroutine\] | 1 Awaiting Connection |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? No<br>Version 2.2? Yes | DL-ERROR.Indication (O) \[upper\]<br>Establish Data Link \[subroutine\]<br>Clear Layer 3 Initiated | 5 Awaiting V2.2 Connection |
| I \[lower\] | Command? Yes<br>Info Field Length \<= N1 and Content is Octet Aligned? No<br>Version 2.2? No | DL-ERROR.Indication (O) \[upper\]<br>Establish Data Link \[subroutine\]<br>Clear Layer 3 Initiated | 1 Awaiting Connection |
| I \[lower\] | Command? No | DL-ERROR.Indication (O) \[upper\]<br>Discard I Frame | 3 Connected (unchanged) |

### State 4 Timer Recovery (Figure C4.5)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| DL-DISCONNECT.Request \[upper\] |  | Discard I Frame Queue<br>RC := 0<br>DISC (P = 1) \[lower\]<br>Stop T3<br>Start T1 | 2 Awaiting Release |
| DL-DATA.Request \[upper\] |  | Push on I Frame Queue \[internal\] | 4 Timer Recovery (unchanged) |
| I Frame Pops Off I Frame Queue \[internal\] | Peer Receiver Busy? Yes | Push I Frame on I Queue \[internal\] | 4 Timer Recovery (unchanged) |
| I Frame Pops Off I Frame Queue \[internal\] | Peer Receiver Busy? No<br>V(s)==V(a)+k? Yes | Push I Frame on I Queue \[internal\] | 4 Timer Recovery (unchanged) |
| I Frame Pops Off I Frame Queue \[internal\] | Peer Receiver Busy? No<br>V(s)==V(a)+k? No<br>T1 Running? Yes | N(s) := V(s)<br>N(R) := V(r)<br>P := 0<br>I Command \[lower\]<br>V(s) := V(s) + 1<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| I Frame Pops Off I Frame Queue \[internal\] | Peer Receiver Busy? No<br>V(s)==V(a)+k? No<br>T1 Running? No | N(s) := V(s)<br>N(R) := V(r)<br>P := 0<br>I Command \[lower\]<br>V(s) := V(s) + 1<br>Clear Acknowledge Pending<br>Stop T3<br>Start T1 | 4 Timer Recovery (unchanged) |
| DL-UNIT-DATA.Request \[upper\] |  | UI Command \[lower\] | 4 Timer Recovery (unchanged) |
| DL-FLOW-OFF.Request \[upper\] | Own Receiver Busy? Yes | Set Own Receiver Busy<br>RNR Response (F = 0) \[lower\]<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| DL-FLOW-OFF.Request \[upper\] | Own Receiver Busy? No |  | 4 Timer Recovery (unchanged) |
| DL-FLOW-ON.Request \[upper\] | Own Receiver Busy? Yes<br>T1 Running? Yes | Clear Own Receiver Busy<br>RR Command (P = 0) \[lower\]<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| DL-FLOW-ON.Request \[upper\] | Own Receiver Busy? Yes<br>T1 Running? No | Clear Own Receiver Busy<br>RR Command (P = 0) \[lower\]<br>Clear Acknowledge Pending<br>Stop T3<br>Start T1 | 4 Timer Recovery (unchanged) |
| DL-FLOW-ON.Request \[upper\] | Own Receiver Busy? No |  | 4 Timer Recovery (unchanged) |
| DL-CONNECT.Request \[upper\] |  | Discard I Frame Queue<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated | 4 Timer Recovery (unchanged) |
| Control Field Error \[lower\] |  | DL-ERROR.Indication (L) \[upper\]<br>Discard I Frame Queue<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated | 4 Timer Recovery (unchanged) |
| Info Not Permitted In Frame \[lower\] |  | DL-ERROR.Indication (M) \[upper\]<br>Discard I Frame Queue<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated | 4 Timer Recovery (unchanged) |
| U or S Frame Length Error \[lower\] |  | DL-ERROR.Indication (N) \[upper\]<br>Discard I Frame Queue<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated | 4 Timer Recovery (unchanged) |
| UA \[lower\] |  | DL-ERROR.Indication (N) \[upper\]<br>Establish Data Link \[subroutine\]<br>Clear Layer 3 Initiated | 1 Awaiting Connection |
| DM \[lower\] |  | DL-ERROR.Indication (E) \[upper\]<br>DL-DISCONNECT.Indication \[upper\]<br>Discard I Frame Queue<br>Stop T1<br>Stop T3 | 0 Disconnected |
| SABM \[lower\] | V(s) == V(a)? Yes | F := P<br>Set Version 2.0<br>UA \[lower\]<br>Clear Exception Conditions \[subroutine\]<br>DL-ERROR.Indication (F) \[upper\]<br>Stop T1<br>Stop T3<br>V(s) := 0<br>V(a) := 0<br>V(r) := 0 | 3 Connected |
| SABM \[lower\] | V(s) == V(a)? No | F := P<br>Set Version 2.0<br>UA \[lower\]<br>Clear Exception Conditions \[subroutine\]<br>DL-ERROR.Indication (F) \[upper\]<br>Discard I Frame Queue<br>DL-CONNECT.Indication \[upper\]<br>Stop T1<br>Stop T3<br>V(s) := 0<br>V(a) := 0<br>V(r) := 0 | 3 Connected |
| SABME \[lower\] | V(s) == V(a)? Yes | F := P<br>Set Version 2.2<br>UA \[lower\]<br>Clear Exception Conditions \[subroutine\]<br>DL-ERROR.Indication (F) \[upper\]<br>Stop T1<br>Stop T3<br>V(s) := 0<br>V(a) := 0<br>V(r) := 0 | 3 Connected |
| SABME \[lower\] | V(s) == V(a)? No | F := P<br>Set Version 2.2<br>UA \[lower\]<br>Clear Exception Conditions \[subroutine\]<br>DL-ERROR.Indication (F) \[upper\]<br>Discard I Frame Queue<br>DL-CONNECT.Indication \[upper\]<br>Stop T1<br>Stop T3<br>V(s) := 0<br>V(a) := 0<br>V(r) := 0 | 3 Connected |
| FRMR \[lower\] |  | DL-ERROR.Indication (K) \[upper\]<br>Set Version 2.0<br>Establish Data Link \[subroutine\]<br>Clear Layer 3 Initiated | 1 Awaiting Connection |
| UI \[lower\] | P == 1? Yes | UI Check \[subroutine\]<br>Enquiry Response (F = 1) \[subroutine\] | 4 Timer Recovery (unchanged) |
| UI \[lower\] | P == 1? No | UI Check \[subroutine\] | 4 Timer Recovery (unchanged) |
| DISC \[lower\] |  | Discard I Frame Queue<br>F := P<br>UA \[lower\]<br>DL-DISCONNECT.Indication \[upper\]<br>Stop T1<br>Stop T3 | 0 Disconnected |
| RR \[lower\] | Response \& F == 1? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>V(s) == V(a)? Yes | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>V(a) := N(r)<br>Start T3<br>RC := 0 | 3 Connected |
| RR \[lower\] | Response \& F == 1? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>V(s) == V(a)? No | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>V(a) := N(r)<br>Invoke Retransmission \[subroutine\]<br>Stop T3<br>Start T1<br>Set Acknowledge Pending | 4 Timer Recovery (unchanged) |
| RR \[lower\] | Response \& F == 1? Yes<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? Yes | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>N(r) Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| RR \[lower\] | Response \& F == 1? Yes<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? No | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>N(r) Recovery \[subroutine\] | 1 Awaiting Connection |
| RR \[lower\] | Response \& F == 1? No<br>Command \& P == 1? Yes<br>V(a) \<= N(r) \<= V(s)? Yes | Clear Peer Busy<br>Enquiry Response (F = 1) \[subroutine\]<br>V(a) := N(r) | 4 Timer Recovery (unchanged) |
| RR \[lower\] | Response \& F == 1? No<br>Command \& P == 1? Yes<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? Yes | Clear Peer Busy<br>Enquiry Response (F = 1) \[subroutine\]<br>N(r) Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| RR \[lower\] | Response \& F == 1? No<br>Command \& P == 1? Yes<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? No | Clear Peer Busy<br>Enquiry Response (F = 1) \[subroutine\]<br>N(r) Recovery \[subroutine\] | 1 Awaiting Connection |
| RR \[lower\] | Response \& F == 1? No<br>Command \& P == 1? No<br>V(a) \<= N(r) \<= V(s)? Yes | Clear Peer Busy<br>V(a) := N(r) | 4 Timer Recovery (unchanged) |
| RR \[lower\] | Response \& F == 1? No<br>Command \& P == 1? No<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? Yes | Clear Peer Busy<br>N(r) Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| RR \[lower\] | Response \& F == 1? No<br>Command \& P == 1? No<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? No | Clear Peer Busy<br>N(r) Recovery \[subroutine\] | 1 Awaiting Connection |
| RNR \[lower\] | Response \& F == 1? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>V(s) == V(a)? Yes | Set Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>V(a) := N(r)<br>Start T3<br>RC := 0 | 3 Connected |
| RNR \[lower\] | Response \& F == 1? Yes<br>V(a) \<= N(r) \<= V(s)? Yes<br>V(s) == V(a)? No | Set Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>V(a) := N(r)<br>Invoke Retransmission \[subroutine\]<br>Stop T3<br>Start T1<br>Set Acknowledge Pending | 4 Timer Recovery (unchanged) |
| RNR \[lower\] | Response \& F == 1? Yes<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? Yes | Set Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>N(r) Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| RNR \[lower\] | Response \& F == 1? Yes<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? No | Set Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>N(r) Recovery \[subroutine\] | 1 Awaiting Connection |
| RNR \[lower\] | Response \& F == 1? No<br>Command \& P == 1? Yes<br>V(a) \<= N(r) \<= V(s)? Yes | Set Peer Busy<br>Enquiry Response (F = 1) \[subroutine\]<br>V(a) := N(r) | 4 Timer Recovery (unchanged) |
| RNR \[lower\] | Response \& F == 1? No<br>Command \& P == 1? Yes<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? Yes | Set Peer Busy<br>Enquiry Response (F = 1) \[subroutine\]<br>N(r) Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| RNR \[lower\] | Response \& F == 1? No<br>Command \& P == 1? Yes<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? No | Set Peer Busy<br>Enquiry Response (F = 1) \[subroutine\]<br>N(r) Recovery \[subroutine\] | 1 Awaiting Connection |
| RNR \[lower\] | Response \& F == 1? No<br>Command \& P == 1? No<br>V(a) \<= N(r) \<= V(s)? Yes | Set Peer Busy<br>V(a) := N(r) | 4 Timer Recovery (unchanged) |
| RNR \[lower\] | Response \& F == 1? No<br>Command \& P == 1? No<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? Yes | Set Peer Busy<br>N(r) Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| RNR \[lower\] | Response \& F == 1? No<br>Command \& P == 1? No<br>V(a) \<= N(r) \<= V(s)? No<br>Version 2.2? No | Set Peer Busy<br>N(r) Recovery \[subroutine\] | 1 Awaiting Connection |
| LM-SEIZE.Confirm \[lower\] | ACK Pending? Yes | Clear Acknowledge Pending<br>Enquiry Response (F = 0) \[subroutine\]<br>LM\_RELEASE Request \[lower\] | 4 Timer Recovery (unchanged) |
| LM-SEIZE.Confirm \[lower\] | ACK Pending? No | LM\_RELEASE Request \[lower\] | 4 Timer Recovery (unchanged) |
| Timer T1 Expiry \[lower\] | RC == N2? Yes<br>V(s) == V(a)? Yes<br>Peer Busy? Yes | DL-ERROR.Indication (U) \[upper\]<br>DL-DISCONNECT.Indication \[upper\]<br>Discard I Frame Queue<br>DM Response (F = 0) \[lower\] | 0 Disconnected |
| Timer T1 Expiry \[lower\] | RC == N2? Yes<br>V(s) == V(a)? Yes<br>Peer Busy? No | DL-ERROR.Indication (T) \[upper\]<br>DL-DISCONNECT.Indication \[upper\]<br>Discard I Frame Queue<br>DM Response (F = 0) \[lower\] | 0 Disconnected |
| Timer T1 Expiry \[lower\] | RC == N2? Yes<br>V(s) == V(a)? No | DL-ERROR.Indication (I) \[upper\]<br>DL-DISCONNECT.Indication \[upper\]<br>Discard I Frame Queue<br>DM Response (F = 0) \[lower\] | 0 Disconnected |
| Timer T1 Expiry \[lower\] | RC == N2? No | Transmit Enquiry \[subroutine\]<br>RC := RC + 1 | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>Own Receive Busy? Yes<br>P == 1? Yes | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame<br>F := 1<br>N(r) := V(r)<br>RNR \[lower\]<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>Own Receive Busy? Yes<br>P == 1? No | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>Own Receive Busy? No<br>N(s) == V(r)? Yes<br>P == 1? Yes | Check I Frames Acknowledged \[subroutine\]<br>V(r) := V(r) + 1<br>Clear Reject Exception<br>Decrement Sreject Exception if \> 0<br>DL-DATA.Indication \[upper\]<br>Repeat while V(r) I Frame Stored? Yes, tested before each pass:<br>&nbsp;&nbsp;&nbsp;&nbsp;Retrieve Stored V(r) I Frame<br>&nbsp;&nbsp;&nbsp;&nbsp;DL-DATA.Indication \[upper\]<br>&nbsp;&nbsp;&nbsp;&nbsp;V(r) := V(r) - 1<br>End repeat<br>F := 1<br>N(r) := V(r)<br>RR \[lower\]<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>Own Receive Busy? No<br>N(s) == V(r)? Yes<br>P == 1? No<br>Ack Pending? Yes | Check I Frames Acknowledged \[subroutine\]<br>V(r) := V(r) + 1<br>Clear Reject Exception<br>Decrement Sreject Exception if \> 0<br>DL-DATA.Indication \[upper\]<br>Repeat while V(r) I Frame Stored? Yes, tested before each pass:<br>&nbsp;&nbsp;&nbsp;&nbsp;Retrieve Stored V(r) I Frame<br>&nbsp;&nbsp;&nbsp;&nbsp;DL-DATA.Indication \[upper\]<br>&nbsp;&nbsp;&nbsp;&nbsp;V(r) := V(r) - 1<br>End repeat | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>Own Receive Busy? No<br>N(s) == V(r)? Yes<br>P == 1? No<br>Ack Pending? No | Check I Frames Acknowledged \[subroutine\]<br>V(r) := V(r) + 1<br>Clear Reject Exception<br>Decrement Sreject Exception if \> 0<br>DL-DATA.Indication \[upper\]<br>Repeat while V(r) I Frame Stored? Yes, tested before each pass:<br>&nbsp;&nbsp;&nbsp;&nbsp;Retrieve Stored V(r) I Frame<br>&nbsp;&nbsp;&nbsp;&nbsp;DL-DATA.Indication \[upper\]<br>&nbsp;&nbsp;&nbsp;&nbsp;V(r) := V(r) - 1<br>End repeat<br>Set Acknowledge Pending<br>LM-SIEZE.Request \[lower\] | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>Own Receive Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? Yes<br>Reject Exception? Yes<br>P == 1? Yes | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame<br>F := 1<br>N(r) := V(r)<br>RR \[lower\]<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>Own Receive Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? Yes<br>Reject Exception? Yes<br>P == 1? No | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>Own Receive Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? Yes<br>Reject Exception? No<br>SREJ Enabled Yes<br>Sreject Exception \>0? Yes | Check I Frames Acknowledged \[subroutine\]<br>Save Contents of I Frame<br>N(r) := V(r)<br>F := 0<br>Sreject := Sreject + 1<br>SREJ \[lower\] | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>Own Receive Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? Yes<br>Reject Exception? No<br>SREJ Enabled Yes<br>Sreject Exception \>0? No<br>N(s) \> V(r)+1? Yes | Check I Frames Acknowledged \[subroutine\]<br>Save Contents of I Frame<br>Discard Contents of I Frame<br>Set Reject Exception<br>F := P<br>N(r) := V(r)<br>REJ \[lower\]<br>Set Acknowledge Pending | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>Own Receive Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? Yes<br>Reject Exception? No<br>SREJ Enabled Yes<br>Sreject Exception \>0? No<br>N(s) \> V(r)+1? No | Check I Frames Acknowledged \[subroutine\]<br>Save Contents of I Frame<br>N(r) := V(r)<br>F := 1<br>Sreject := Sreject + 1<br>SREJ \[lower\] | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>Own Receive Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? Yes<br>Reject Exception? No<br>SREJ Enabled No | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame<br>Set Reject Exception<br>F := P<br>N(r) := V(r)<br>REJ \[lower\]<br>Set Acknowledge Pending | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>Own Receive Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? No<br>P == 1? Yes | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame<br>F := 1<br>N(r) := V(r)<br>RR \[lower\]<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>Own Receive Busy? No<br>N(s) == V(r)? No<br>V(r) \< N(s) \< V(r) + k? No<br>P == 1? No | Check I Frames Acknowledged \[subroutine\]<br>Discard Contents of I Frame | 4 Timer Recovery (unchanged) |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? Yes<br>V(a) \<= N(r) \<= V(s) No | N(r) Recovery \[subroutine\] | 1 Awaiting Connection |
| I Frame \[lower\] | Command? Yes<br>Info Field Length \<= N1 \& Content Is Octet Aligned? No | DL-ERROR.Indication (O) \[upper\]<br>Establish Data Link \[subroutine\]<br>Clear Layer 3 Initiated | 1 Awaiting Connection |
| I Frame \[lower\] | Command? No | DL-ERROR.Indication (O) \[upper\]<br>Discard I Frame | 3 Connected |
| REJ \[lower\] | Response \& F == 1? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>V(s) == V(a)? Yes | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>V(a) := N(r)<br>Start T3<br>RC := 0 | 3 Connected |
| REJ \[lower\] | Response \& F == 1? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>V(s) == V(a)? No | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>V(a) := N(r)<br>Invoke Retransmission \[subroutine\]<br>Stop T3<br>Start T1<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| REJ \[lower\] | Response \& F == 1? Yes<br>V(a) \<= N(r) \<= V(s) No<br>Version 2.2? Yes | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>N(r) Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| REJ \[lower\] | Response \& F == 1? Yes<br>V(a) \<= N(r) \<= V(s) No<br>Version 2.2? No | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>N(r) Recovery \[subroutine\] | 1 Awaiting Connection |
| REJ \[lower\] | Response \& F == 1? No<br>Command \& P == 1? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>V(s) == V(a)? Yes | Clear Peer Busy<br>Enquiry Response (F = 1) \[subroutine\]<br>V(a) := N(r) | 4 Timer Recovery (unchanged) |
| REJ \[lower\] | Response \& F == 1? No<br>Command \& P == 1? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>V(s) == V(a)? No | Clear Peer Busy<br>Enquiry Response (F = 1) \[subroutine\]<br>V(a) := N(r)<br>Invoke Retransmission \[subroutine\]<br>Stop T3<br>Start T1<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| REJ \[lower\] | Response \& F == 1? No<br>Command \& P == 1? Yes<br>V(a) \<= N(r) \<= V(s) No<br>Version 2.2? Yes | Clear Peer Busy<br>Enquiry Response (F = 1) \[subroutine\]<br>N(r) Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| REJ \[lower\] | Response \& F == 1? No<br>Command \& P == 1? Yes<br>V(a) \<= N(r) \<= V(s) No<br>Version 2.2? No | Clear Peer Busy<br>Enquiry Response (F = 1) \[subroutine\]<br>N(r) Recovery \[subroutine\] | 1 Awaiting Connection |
| REJ \[lower\] | Response \& F == 1? No<br>Command \& P == 1? No<br>V(a) \<= N(r) \<= V(s) Yes<br>V(s) == V(a)? Yes | Clear Peer Busy<br>V(a) := N(r) | 4 Timer Recovery (unchanged) |
| REJ \[lower\] | Response \& F == 1? No<br>Command \& P == 1? No<br>V(a) \<= N(r) \<= V(s) Yes<br>V(s) == V(a)? No | Clear Peer Busy<br>V(a) := N(r)<br>Invoke Retransmission \[subroutine\]<br>Stop T3<br>Start T1<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| REJ \[lower\] | Response \& F == 1? No<br>Command \& P == 1? No<br>V(a) \<= N(r) \<= V(s) No<br>Version 2.2? Yes | Clear Peer Busy<br>N(r) Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| REJ \[lower\] | Response \& F == 1? No<br>Command \& P == 1? No<br>V(a) \<= N(r) \<= V(s) No<br>Version 2.2? No | Clear Peer Busy<br>N(r) Recovery \[subroutine\] | 1 Awaiting Connection |
| SREJ \[lower\] | Response? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>F == 1? Yes<br>V(s) == V(a)? Yes | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>V(a) := N(r)<br>Check I Frame Acknowledged \[subroutine\]<br>Start T3<br>RC := 0 | 3 Connected |
| SREJ \[lower\] | Response? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>F == 1? Yes<br>V(s) == V(a)? No | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>V(a) := N(r)<br>Check I Frame Acknowledged \[subroutine\]<br>Push Old I Frame N(r) on Queue \[internal\]<br>LM-DATA.Request \[lower\]<br>Stop T3<br>Start T1<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| SREJ \[lower\] | Response? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>F == 1? No<br>V(s) == V(a)? Yes | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>Start T3<br>RC := 0 | 3 Connected |
| SREJ \[lower\] | Response? Yes<br>V(a) \<= N(r) \<= V(s) Yes<br>F == 1? No<br>V(s) == V(a)? No | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>Push Old I Frame N(r) on Queue \[internal\]<br>LM-DATA.Request \[lower\]<br>Stop T3<br>Start T1<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| SREJ \[lower\] | Response? Yes<br>V(a) \<= N(r) \<= V(s) No<br>Version 2.2? Yes | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>N(r) Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| SREJ \[lower\] | Response? Yes<br>V(a) \<= N(r) \<= V(s) No<br>Version 2.2? No | Clear Peer Busy<br>Stop T1<br>Select T1 Value \[subroutine\]<br>N(r) Recovery \[subroutine\] | 1 Awaiting Connection |
| SREJ \[lower\] | Response? No<br>V(a) \<= N(r) \<= V(s) Yes<br>P == 1? Yes<br>V(s) == V(a)? Yes | Clear Peer Busy<br>V(a) := N(r)<br>Check I Frame Acknowledged \[subroutine\] | 4 Timer Recovery (unchanged) |
| SREJ \[lower\] | Response? No<br>V(a) \<= N(r) \<= V(s) Yes<br>P == 1? Yes<br>V(s) == V(a)? No | Clear Peer Busy<br>V(a) := N(r)<br>Check I Frame Acknowledged \[subroutine\]<br>Push Old I Frame N(r) on Queue \[internal\]<br>LM-DATA.Request \[lower\]<br>Stop T3<br>Start T1<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| SREJ \[lower\] | Response? No<br>V(a) \<= N(r) \<= V(s) Yes<br>P == 1? No<br>V(s) == V(a)? Yes | Clear Peer Busy | 4 Timer Recovery (unchanged) |
| SREJ \[lower\] | Response? No<br>V(a) \<= N(r) \<= V(s) Yes<br>P == 1? No<br>V(s) == V(a)? No | Clear Peer Busy<br>Push Old I Frame N(r) on Queue \[internal\]<br>LM-DATA.Request \[lower\]<br>Stop T3<br>Start T1<br>Clear Acknowledge Pending | 4 Timer Recovery (unchanged) |
| SREJ \[lower\] | Response? No<br>V(a) \<= N(r) \<= V(s) No<br>Version 2.2? Yes | Clear Peer Busy<br>N(r) Recovery \[subroutine\] | 5 Awaiting V2.2 Connection |
| SREJ \[lower\] | Response? No<br>V(a) \<= N(r) \<= V(s) No<br>Version 2.2? No | Clear Peer Busy<br>N(r) Recovery \[subroutine\] | 1 Awaiting Connection |
| All Other Primitives \[lower\] |  |  | 4 Timer Recovery (unchanged) |
| All Other Primitives \[upper\] |  |  | 4 Timer Recovery (unchanged) |

### State 5 Awaiting V2.2 Connection (Figure C4.6)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| DL-DISCONNECT.Request \[upper\] |  | Save: Requeue Request |  |
| DL-CONNECT.Request \[upper\] |  | Discard Queue<br>Set Layer 3 Initiated | 5 Awaiting V2.2 Connection (unchanged) |
| DL-UNIT-DATA.Request \[upper\] |  | UI Command \[lower\] | 5 Awaiting V2.2 Connection (unchanged) |
| DL-DATA.Request \[upper\] | Layer 3 Initiated? Yes |  | 5 Awaiting V2.2 Connection (unchanged) |
| DL-DATA.Request \[upper\] | Layer 3 Initiated? No | Push Frame Onto Queue \[internal\] | 5 Awaiting V2.2 Connection (unchanged) |
| I Frame Pops Off I Frame Queue \[internal\] | Layer 3 Initiated? Yes |  | 5 Awaiting V2.2 Connection (unchanged) |
| I Frame Pops Off I Frame Queue \[internal\] | Layer 3 Initiated? No | Push Frame Onto Queue \[internal\] | 5 Awaiting V2.2 Connection (unchanged) |
| All Other Primitives \[upper\] |  |  | 5 Awaiting V2.2 Connection (unchanged) |
| Control Field Error \[lower\] |  | DL-ERROR.Indication (L) \[upper\] | 5 Awaiting V2.2 Connection (unchanged) |
| Info Not Permitted In Frame \[lower\] |  | DL-ERROR.Indication (M) \[upper\] | 5 Awaiting V2.2 Connection (unchanged) |
| U or S Frame Length Error \[lower\] |  | DL-ERROR.Indication (N) \[upper\] | 5 Awaiting V2.2 Connection (unchanged) |
| UI \[lower\] | P == 1? Yes | UI Check \[subroutine\] | 5 Awaiting V2.2 Connection (unchanged) |
| UI \[lower\] | P == 1? No | UI Check \[subroutine\]<br>DM (F = 1) \[lower\] | 5 Awaiting V2.2 Connection (unchanged) |
| DM \[lower\] | F == 1? Yes | Discard I Frame Queue<br>DL-DISCONNECT.Indication \[upper\]<br>Stop T1 | 0 Disconnected |
| DM \[lower\] | F == 1? No |  | 1 Awaiting Connection |
| UA \[lower\] | F == 1? Yes<br>Layer 3 Initiated? Yes | DL-CONNECT.Confirm \[upper\]<br>Stop T1<br>Start T3<br>V(s) := 0<br>V(a) := 0<br>V(r) := 0<br>Select T1 Value \[subroutine\]<br>MDL-NEGOTIATE.Request \[internal\] | 3 Connected |
| UA \[lower\] | F == 1? Yes<br>Layer 3 Initiated? No<br>V(s) == V(a)? Yes | Stop T1<br>Start T3<br>V(s) := 0<br>V(a) := 0<br>V(r) := 0<br>Select T1 Value \[subroutine\]<br>MDL-NEGOTIATE.Request \[internal\] | 3 Connected |
| UA \[lower\] | F == 1? Yes<br>Layer 3 Initiated? No<br>V(s) == V(a)? No | SRT := Initial Default<br>T1V := 2 \* SRT<br>Start T3<br>DL-CONNECT.Confirm \[upper\]<br>Stop T1<br>Start T3<br>V(s) := 0<br>V(a) := 0<br>V(r) := 0<br>Select T1 Value \[subroutine\]<br>MDL-NEGOTIATE.Request \[internal\] | 3 Connected |
| UA \[lower\] | F == 1? No | DL-ERROR.Indication (D) \[upper\] | 5 Awaiting V2.2 Connection (unchanged) |
| Timer T1 Expiry \[lower\] | RC == N2? Yes | Discard Frame Queue<br>DL-ERROR.Indication (G) \[upper\]<br>DL-DISCONNECT.Indication \[upper\] | 0 Disconnected |
| Timer T1 Expiry \[lower\] | RC == N2? No | RC := RC + 1<br>SABME (P = 1) \[lower\]<br>Select T1 Value \[subroutine\]<br>Start T1 | 5 Awaiting V2.2 Connection (unchanged) |
| FRMR \[lower\] |  | SRT := Initial Default<br>T1V := 2 \* SRT<br>Establish Data Link \[subroutine\]<br>Set Layer 3 Initiated<br>Set Version 2.0 | 1 Awaiting Connection |
| SABME \[lower\] |  | F := P<br>UA \[lower\] | 5 Awaiting V2.2 Connection (unchanged) |
| SABM \[lower\] |  | F := P<br>UA \[lower\]<br>Set Version 2.0 | 1 Awaiting Connection |
| DISC \[lower\] |  | F := P<br>DM \[lower\] | 5 Awaiting V2.2 Connection (unchanged) |
| All Other Primitives \[lower\] |  |  | 5 Awaiting V2.2 Connection (unchanged) |

### Data Link Subroutines (Figure C4.7)

| Subroutine | Conditions | Actions | Ends |
|---|---|---|---|
| Set Version 2.2 |  | Set Half Duplex<br>Set Selective Reject<br>Modulo := 128<br>N1 := 2048<br>k := 32<br>T2 := 3000<br>N2 := 10 | Return |
| UI Check | Command? Yes<br>Info Field Length \<= N1 \& Content is Octet Aligned? Yes | DL-UNIT-DATA.Indication \[upper\] | Return |
| UI Check | Command? Yes<br>Info Field Length \<= N1 \& Content is Octet Aligned? No | DL-ERROR.Indication (K) \[upper\] | Return |
| UI Check | Command? No | DL-ERROR.Indication (Q) \[upper\] | Return |
| Select T1 | RC == 0? Yes | SRT := 7(SRT)/8 + (T1)/8 - (Remaining Time on T1 When Last Stopped)/8<br>Next T1 := 2 \* SRT | Return |
| Select T1 | RC == 0? No<br>T1 Expired? Yes | Next T1 := (RC\*0.25)+SRT\*2 | Return |
| Select T1 | RC == 0? No<br>T1 Expired? No |  | Return |
| Set Version 2.0 |  | Set Half Duplex<br>Set Implicit Reject<br>Modulo := 8<br>N1 := 2048<br>k := 8<br>T2 := 3000<br>N2 := 10 | Return |
| Check Need for Response | Command \& P == 1? Yes | Enquiry Response (F = 1) \[subroutine\] | Return |
| Check Need for Response | Command \& P == 1? No<br>Response \& F == 1? Yes | DL-ERROR.Indication (A) \[upper\] | Return |
| Check Need for Response | Command \& P == 1? No<br>Response \& F == 1? No |  | Return |
| Establish Extended Data Link | Mod 128? Yes | Clear Exception Conditions<br>RC := 1<br>P := 1<br>SABME \[lower\]<br>Stop T3<br>Start T1 | Return |
| Establish Extended Data Link | Mod 128? No | Clear Exception Conditions<br>RC := 1<br>P := 1<br>SABM \[lower\]<br>Stop T3<br>Start T1 | Return |
| Establish Data Link | Mod 128? Yes | Clear Exception Conditions<br>RC := 1<br>P := 1<br>SABME \[lower\]<br>Stop T3<br>Start T1 | Return |
| Establish Data Link | Mod 128? No | Clear Exception Conditions<br>RC := 1<br>P := 1<br>SABM \[lower\]<br>Stop T3<br>Start T1 | Return |
| Invoke Retransmission |  | Backtrack<br>X := V(s)<br>V(s) := N(r)<br>Repeat while V(s) == X? No, tested after each pass:<br>&nbsp;&nbsp;&nbsp;&nbsp;Push Old I Frame onto Queue \[internal\]<br>&nbsp;&nbsp;&nbsp;&nbsp;V(s) := V(s) + 1<br>End repeat | Return |
| Check I Frame Acknowledged | Peer Receiver Busy? Yes<br>T1 Running? Yes | V(a) := N(r)<br>Stop T3 | Return |
| Check I Frame Acknowledged | Peer Receiver Busy? Yes<br>T1 Running? No | V(a) := N(r)<br>Stop T3<br>Start T1 | Return |
| Check I Frame Acknowledged | Peer Receiver Busy? No<br>N(r) == V(s)? Yes | V(a) := N(r)<br>Stop T1<br>Start T3<br>Select T1 Value \[subroutine\] | Return |
| Check I Frame Acknowledged | Peer Receiver Busy? No<br>N(r) == V(s)? No<br>N(r) == V(a)? Yes |  | Return |
| Check I Frame Acknowledged | Peer Receiver Busy? No<br>N(r) == V(s)? No<br>N(r) == V(a)? No | V(a) := N(r)<br>Start T1 | Return |
| Clear Exception Conditions |  | Clear Peer Receiver Busy<br>Clear Own Receiver Busy<br>Clear Reject Condition<br>Clear Sreject Condition<br>Clear Acknowledge Pending<br>Discard I Queue Entries | Return |
| N(r) Error Recovery |  | DL-ERROR.Indication (J) \[upper\]<br>Establish Data Link \[subroutine\]<br>Clear Layer 3 Initiated | Return |
| Transmit Enquiry | Own receiver busy? Yes | P := 1<br>N(r) := V(r)<br>RNR Command \[lower\]<br>Clear Acknowledge Pending<br>Start T1 | Return |
| Transmit Enquiry | Own receiver busy? No | P := 1<br>N(r) := V(r)<br>RR Command \[lower\]<br>Clear Acknowledge Pending<br>Start T1 | Return |
| Enquiry Response | F == 1 \& (Frame==RR \|\| Frame==RNR \|\| Frame==I)? Yes<br>Own Receiver Busy? Yes | N(r) := V(r)<br>RNR Response \[lower\]<br>Clear Acknowledge Pending | Return |
| Enquiry Response | F == 1 \& (Frame==RR \|\| Frame==RNR \|\| Frame==I)? Yes<br>Own Receiver Busy? No<br>SREJ Enabled? Yes<br>Mod 8? Yes<br>Out of Sequence Frames in Receive Buffer? Yes | N(r) := V(r)<br>DL-ERROR.Indication (add) \[upper\]<br>SREJ \[lower\]<br>RR Response \[lower\]<br>Clear Acknowledge Pending | Return |
| Enquiry Response | F == 1 \& (Frame==RR \|\| Frame==RNR \|\| Frame==I)? Yes<br>Own Receiver Busy? No<br>SREJ Enabled? Yes<br>Mod 8? Yes<br>Out of Sequence Frames in Receive Buffer? No | N(r) := V(r)<br>DL-ERROR.Indication (add) \[upper\]<br>RR Response \[lower\]<br>Clear Acknowledge Pending | Return |
| Enquiry Response | F == 1 \& (Frame==RR \|\| Frame==RNR \|\| Frame==I)? Yes<br>Own Receiver Busy? No<br>SREJ Enabled? Yes<br>Mod 8? No<br>Out of Sequence Frames in Receive Buffer? Yes | N(r) := V(r)<br>SREJ \[lower\]<br>RR Response \[lower\]<br>Clear Acknowledge Pending | Return |
| Enquiry Response | F == 1 \& (Frame==RR \|\| Frame==RNR \|\| Frame==I)? Yes<br>Own Receiver Busy? No<br>SREJ Enabled? Yes<br>Mod 8? No<br>Out of Sequence Frames in Receive Buffer? No | N(r) := V(r)<br>RR Response \[lower\]<br>Clear Acknowledge Pending | Return |
| Enquiry Response | F == 1 \& (Frame==RR \|\| Frame==RNR \|\| Frame==I)? Yes<br>Own Receiver Busy? No<br>SREJ Enabled? No | N(r) := V(r)<br>RR Response \[lower\]<br>Clear Acknowledge Pending | Return |
| Enquiry Response | F == 1 \& (Frame==RR \|\| Frame==RNR \|\| Frame==I)? No | N(r) := V(r)<br>RR Response \[lower\]<br>Clear Acknowledge Pending | Return |
