*Informative. Generated from the SDL transcription; where a table and its figure differ, the figure governs. [upper] and [lower] mark signals from or to that layer, [internal] internal signals, [subroutine] subroutine calls.*

### State 0 Receiver Ready (Figure C2b.1)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| HW-AOS Indication \[lower\] |  | Stop All Timers<br>PH-BUSY.Indication \[upper\] | 1 Receiving |
| All Other Primitives \[lower\] |  | Discard: Erroneous Primitive | 0 Receiver Ready (unchanged) |

### State 1 Receiving (Figure C2b.2)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| HW-DATA Indication \[lower\] |  | PH-DATA.Indication \[upper\] | 1 Receiving (unchanged) |
| HW-LOS Indication \[lower\] |  | PH-QUIET.Indication \[upper\] | 0 Receiver Ready |

### State 0 Transmitter Ready (Figure C2b.3)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| PH-SIEZE.Request \[upper\] |  | Stsrt T103<br>HW-TON Request \[lower\] | 1 Transmitter Start |
| PH-RELEASE.Request \[upper\] |  |  | 0 Transmitter Ready (unchanged) |
| All Other Primitives \[upper\] |  | Add to Normal Queue \[internal\] | 0 Transmitter Ready (unchanged) |

### State 1 Transmitter Start (Figure C2b.4)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| T105 Expiry \[internal\] | Interrupted? Yes |  | 2 Transmitting |
| T105 Expiry \[internal\] | Interrupted? No | PH-SIEZE.Confirm \[upper\] | 2 Transmitting |
| All Other Primitives \[upper\] |  | Add to Normal Queue \[internal\] | 1 Transmitter Start (unchanged) |

### State 2 Transmitting (Figure C2b.5)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| PH-SIEZE.Request \[upper\] |  | PH-SIEZE.Confirm \[upper\] | 2 Transmitting (unchanged) |
| PH-RELEASE.Request \[upper\] |  | Clear Interrupted<br>Stop T107<br>HW-TOFF Request \[lower\] | 0 Transmitter Ready |
| T107 Expiry \[internal\] |  | Set Interrupted<br>HW-TOFF Request \[lower\] | 0 Transmitter Ready |
| PH-DATA.Request \[upper\] |  | HW-DATA Request \[lower\] | 2 Transmitting (unchanged) |
| PH-EXPEDITED\_DATA Request \[upper\] |  | HW-DATA Request \[lower\] | 2 Transmitting (unchanged) |
| All Other Primitives \[upper\] |  | Add to Normal Queue \[internal\] | 2 Transmitting (unchanged) |
