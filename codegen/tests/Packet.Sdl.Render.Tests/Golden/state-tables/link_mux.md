*Informative. Generated from the SDL transcription; where a table and its figure differ, the figure governs. [upper] and [lower] mark signals from or to that layer, [internal] internal signals, [subroutine] subroutine calls.*

### State 0 Idle (Figure C3.1)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| LM-RELEASE.Request \[upper\] |  |  | 0 Idle (unchanged) |
| LM-DATA.Request \[upper\] |  | PH-SIEZE.Request \[lower\]<br>Current DL := Requesting DL<br>Move all events submitted by current DL to Current Queue \[internal\] | 1 Sieze Pending |
| LM-EXPEDITED-DATA.Request \[upper\] |  | PH-SIEZE.Request \[lower\]<br>Current DL := Requesting DL<br>Move all events submitted by current DL to Current Queue \[internal\] | 1 Sieze Pending |
| LM-SIEZE.Request \[upper\] |  | PH-SIEZE.Request \[lower\]<br>Current DL := Requesting DL<br>Move all events submitted by current DL to Current Queue \[internal\] | 1 Sieze Pending |
| All Other Primitives \[upper\] |  | Queue Event \[subroutine\] | 0 Idle (unchanged) |
| Queue Empty \[internal\] |  | Move all events in Served Queue to Awaiting Queue \[internal\]<br>Clear Served DL List | 0 Idle (unchanged) |
| PH-SIEZE.Confirm \[lower\] |  | PH-RELEASE.Request \[lower\] | 0 Idle (unchanged) |
| PH-DATA.Indication \[lower\] |  | Frame Received \[subroutine\] | 0 Idle (unchanged) |
| PH-BUSY.Indication \[lower\] |  | Suspend Link Layer Timing | 0 Idle (unchanged) |
| PH-QUIET.Indication \[lower\] |  | Resume Link Layer Timing | 0 Idle (unchanged) |

### State 1 Sieze Pending (Figure C3.2)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| LM-SIEZE.Request \[upper\] |  |  | 1 Sieze Pending (unchanged) |
| LM-DATA.Request \[upper\] |  | Replace on Current Queue \[internal\] | 1 Sieze Pending (unchanged) |
| LM-EXPEDITED-DATA.Request \[upper\] |  | Replace on Current Queue \[internal\] | 1 Sieze Pending (unchanged) |
| LM-RELEASE.Request \[upper\] |  | Finish Current Transmission \[subroutine\] | 0 Idle |
| All Other Primitives \[upper\] |  | Queue Event \[subroutine\] | 1 Sieze Pending (unchanged) |
| Current Queue Empty \[internal\] |  |  | 1 Sieze Pending (unchanged) |
| PH-SIEZE.Confirm \[lower\] |  | LM-SIEZE.Confirm \[upper\] | 2 Seized |
| PH-DATA.Indication \[lower\] |  | Frame Received \[subroutine\] | 1 Sieze Pending (unchanged) |
| PH-BUSY.Indication \[lower\] |  | Suspend All Link Layer Timing | 1 Sieze Pending (unchanged) |
| PH-Quiet Indication \[lower\] |  | Resume All Link Layer Timing | 1 Sieze Pending (unchanged) |

### State 2 Seized (Figure C3.3)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| LM-EXPEDITED-DATA.Request \[upper\] |  | PH-EXPEDITED-DATA.Request \[lower\] | 2 Seized (unchanged) |
| LM-DATA.Request \[upper\] |  | PH-DATA.Request \[lower\] | 2 Seized (unchanged) |
| LM-SIEZE.Request \[upper\] |  | LM-SIEZE.Confirm \[upper\] | 2 Seized (unchanged) |
| LM-RELEASE.Request \[upper\] |  | Finish Current Transmission \[subroutine\] | 0 Idle |
| Current Queue Empty \[internal\] |  | Finish Current Transmission \[subroutine\] | 0 Idle |
| All Other Primitives \[upper\] |  | Queue Event \[subroutine\] | 0 Idle |
| PH-SIEZE.Confirm \[lower\] |  |  | 2 Seized (unchanged) |
| PH-DATA.Indication \[lower\] |  | Frame Received \[subroutine\] | 2 Seized (unchanged) |
| PH-BUSY.Indication \[lower\] |  | Suspend All Link Layer Timing | 2 Seized (unchanged) |
| PH-Quiet Indication \[lower\] |  | Resume All Link Layer Timing | 2 Seized (unchanged) |

### Link Multiplexer Subroutines (Figure C3.4)

| Subroutine | Conditions | Actions | Ends |
|---|---|---|---|
| Frame Received | FCS OK? Yes<br>Digipeat Enabled? Yes<br>Am I to Digipeat Frame? Yes | Set "Has Been Digipeated" Flag in Frame<br>PH-EXPEDITED-DATA.Request \[lower\] | Return |
| Frame Received | FCS OK? Yes<br>Digipeat Enabled? Yes<br>Am I to Digipeat Frame? No<br>Addressed to Me? Yes | LM-DATA.Indication (Note 1) \[upper\] | Return |
| Frame Received | FCS OK? Yes<br>Digipeat Enabled? Yes<br>Am I to Digipeat Frame? No<br>Addressed to Me? No |  | Return |
| Frame Received | FCS OK? Yes<br>Digipeat Enabled? No<br>Addressed to Me? Yes | LM-DATA.Indication (Note 1) \[upper\] | Return |
| Frame Received | FCS OK? Yes<br>Digipeat Enabled? No<br>Addressed to Me? No |  | Return |
| Frame Received | FCS OK? No |  | Return |
| Finish Current Transmission |  | PH-RELEASE.Request \[lower\]<br>Pop All Frames off Current Queue and onto Served Queue \[internal\]<br>Place Current DL on Served List.<br>Current DL := Null | Return |
| Queue Event | Requestor == Current DL? Yes | Push On Current Queue \[internal\] | Return |
| Queue Event | Requestor == Current DL? No<br>Requestor on Served List? Yes | Push on Served Queue \[internal\] | Return |
| Queue Event | Requestor == Current DL? No<br>Requestor on Served List? No | Push on Awaiting Queue \[internal\] | Return |
