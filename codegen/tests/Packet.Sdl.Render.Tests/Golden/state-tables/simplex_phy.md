*Informative. Generated from the SDL transcription; where a table and its figure differ, the figure governs. [upper] and [lower] mark signals from or to that layer, [internal] internal signals, [subroutine] subroutine calls.*

### State 0 Ready (Figure C2a.1)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| PH-EXPEDITED-DATA.Request \[upper\] |  | Add to Priority Queue \[internal\]<br>Set Digipeating<br>Start Transmitter \[subroutine\] | 3 Transmitter Start |
| PH-SIEZE.Request \[upper\] |  | Clear Digipeating<br>Start Transmitter \[subroutine\] | 3 Transmitter Start |
| PH-RELEASE.Request \[upper\] |  |  | 0 Ready (unchanged) |
| PH-DATA.Request \[upper\] |  | Discard: Erroneous Primitive | 0 Ready (unchanged) |
| All Other Primitives \[upper\] |  | Add to Normal Queue \[internal\] | 0 Ready (unchanged) |
| T102 Expiry \[internal\] |  | Clear Repeater Up | 0 Ready (unchanged) |
| HW-AOS Indication \[lower\] |  | Acuisition \[subroutine\] | 1 Receiving |
| All Other Primitives \[lower\] |  | Discard: Erroneous Primitive | 0 Ready (unchanged) |

### State 1 Receiving (Figure C2a.2)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| PH-EXPEDITED-DATA.Request \[upper\] |  | Add Frame to Priority Queue \[internal\] | 1 Receiving (unchanged) |
| All Other Primitives \[upper\] |  | Add to Normal Queue \[internal\] | 1 Receiving (unchanged) |
| HW-DATA Indication \[lower\] |  | PH-DATA.Indication \[upper\] | 1 Receiving (unchanged) |
| HW-LOS Indication \[lower\] | Priority Queue Empty? Yes | Start T100<br>Start T101<br>PH-QUIET.Indication \[upper\] | 2 Transmitter Suppression |
| HW-LOS Indication \[lower\] | Priority Queue Empty? No | Start T100<br>Start T101<br>PH-QUIET.Indication \[upper\]<br>Set Digipeating<br>Start Transmitter \[subroutine\] | 3 Transmitter Start |

### State 2 Transmitter Suppression (Figure C2a.3)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| PH-EXPEDITED-DATA.Request \[upper\] |  | Add to Priority Queue \[internal\]<br>Set Digipeating<br>Start Transmitter \[subroutine\] | 3 Transmitter Start |
| All Other Primitives \[upper\] |  | Add to Normal Queue \[internal\] | 2 Transmitter Suppression (unchanged) |
| T100 Expiry \[internal\] |  | Clear Repeater Up | 2 Transmitter Suppression (unchanged) |
| T101 Expiry \[internal\] | Priority Queue Empty? Yes<br>R \< p? Yes<br>Interrupted? Yes | R := Random Number in Range 0 to 255<br>Start Transmitter \[subroutine\] | 3 Transmitter Start |
| T101 Expiry \[internal\] | Priority Queue Empty? Yes<br>R \< p? Yes<br>Interrupted? No | R := Random Number in Range 0 to 255<br>Resume Processing Normal Queue | 0 Ready |
| T101 Expiry \[internal\] | Priority Queue Empty? Yes<br>R \< p? No | R := Random Number in Range 0 to 255<br>Start T102 | 2 Transmitter Suppression (unchanged) |
| T101 Expiry \[internal\] | Priority Queue Empty? No | Set Digipeater<br>Start Transmitter \[subroutine\] | 3 Transmitter Start |
| T102 Expiry \[internal\] | Priority Queue Empty? Yes<br>R \< p? Yes<br>Interrupted? Yes | R := Random Number in Range 0 to 255<br>Start Transmitter \[subroutine\] | 3 Transmitter Start |
| T102 Expiry \[internal\] | Priority Queue Empty? Yes<br>R \< p? Yes<br>Interrupted? No | R := Random Number in Range 0 to 255<br>Resume Processing Normal Queue | 0 Ready |
| T102 Expiry \[internal\] | Priority Queue Empty? Yes<br>R \< p? No | R := Random Number in Range 0 to 255<br>Start T102 | 2 Transmitter Suppression (unchanged) |
| T102 Expiry \[internal\] | Priority Queue Empty? No | Set Digipeater<br>Start Transmitter \[subroutine\] | 3 Transmitter Start |
| HW-AOS Indication \[lower\] |  | Acquisition \[subroutine\] | 1 Receiving |
| All Other Primitives \[lower\] |  | Discard: Erroneous Primitive | 0 Ready |

### State 3 Transmitter Start (Figure C2a.4)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| PH-EXPEDITED-DATA.Request \[upper\] |  | Add Frame to Priority Queue \[internal\] | 3 Transmitter Start (unchanged) |
| All Other Primitives \[upper\] |  | Add to Normal Queue \[internal\] | 3 Transmitter Start (unchanged) |
| T100 Expiry \[internal\] |  | Clear Repeater Up | 3 Transmitter Start (unchanged) |
| T103 Expiry \[internal\] | Repeater Up? Yes | Start T105 | 3 Transmitter Start (unchanged) |
| T103 Expiry \[internal\] | Repeater Up? No | Start T104 | 3 Transmitter Start (unchanged) |
| T104 Expiry \[internal\] |  | Set Repeater Up<br>Start T105 | 3 Transmitter Start (unchanged) |
| T105 Expiry \[internal\] | Digipeating? Yes | Start T106<br>Resume Processing Priority Queue | 5 Digipeating |
| T105 Expiry \[internal\] | Digipeating? No<br>Interrupted? Yes | Start T106<br>Start T107<br>Resume Processing Normal Queue | 4 Transmitting |
| T105 Expiry \[internal\] | Digipeating? No<br>Interrupted? No | Start T106<br>Start T107<br>PH\_SIEZE Confirm \[upper\]<br>Resume Processing Normal Queue | 4 Transmitting |

### State 4 Transmitting (Figure C2a.5)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| PH\_EXPEDITED-DATA Request \[upper\] |  | Add Frame to Priority Queue \[internal\] | 4 Transmitting (unchanged) |
| PH-SIEZE.Request \[upper\] |  | PH-SIEZE.Confirm \[upper\] | 4 Transmitting (unchanged) |
| PH-DATA.Request \[upper\] |  | HW-DATA Request \[lower\] | 4 Transmitting (unchanged) |
| All Other Primitives \[upper\] |  | Add to Normal Queue \[internal\] | 4 Transmitting (unchanged) |
| T106 Expiry \[internal\] |  | Stop T107<br>Set Interrupted<br>Suspend All Queue Processing<br>Turn Off Transmitter \[lower\]<br>Start T106 (T108?) | 6 Receiver Start |
| T107 Expiry \[internal\] | Priority Queue Empty? Yes | Set Interrupted<br>Suspend All Queue Processing<br>Stop T106<br>Turn Off Transmitter \[lower\]<br>Start T106 (T108?) | 6 Receiver Start |
| T107 Expiry \[internal\] | Priority Queue Empty? No | Set Interrupted<br>Suspend All Queue Processing<br>Resume Processing Priority Queue<br>(Set Digipeating) | 5 Digipeating |
| PH-RELEASE.Request \[upper\] | Priority Queue Empty? Yes | Stop T107<br>Clear Interrupted<br>Suspend All Queue Processing<br>Stop T106<br>Turn Off Transmitter \[lower\]<br>Start T106 (T108?) | 6 Receiver Start |
| PH-RELEASE.Request \[upper\] | Priority Queue Empty? No | Stop T107<br>Clear Interrupted<br>Suspend All Queue Processing<br>Resume Processing Priority Queue<br>(Set Digipeating) | 5 Digipeating |

### State 5 Digipeating (Figure C2a.6)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| PH-EXPEDITED-DATA.Request \[upper\] |  | HW-DATA Request \[lower\] | 5 Digipeating (unchanged) |
| All Other Primitives \[upper\] |  | Add to Normal Queue \[internal\] | 5 Digipeating (unchanged) |
| Priority Queue Empty \[internal\] |  | HW-TOFF Request \[lower\]<br>Clear Digipeating<br>(Start T100)<br>(Start T108)<br>Suspend Processing Priority Queue | 6 Receiver Start |
| T106 Expiry \[internal\] |  | HW-TOFF Request \[lower\]<br>Clear Digipeating<br>(Start T100)<br>(Start T108)<br>Suspend Processing Priority Queue | 6 Receiver Start |

### State 6 Receiver Start (Figure C2a.7)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| PH-EXPEDITED-DATA.Request \[upper\] |  | Add Frame to Priority Queue \[internal\] | 6 Receiver Start (unchanged) |
| All Other Primitives \[upper\] |  | Add to Normal Queue \[internal\] | 6 Receiver Start (unchanged) |
| T106 Expiry Or T108? \[internal\] |  | Start T100<br>Start T101<br>PH-QUIET.Indication \[upper\] | 2 Transmitter Suppression |

### Simplex Physical Subroutines (Figure C2a.s)

| Subroutine | Conditions | Actions | Ends |
|---|---|---|---|
| Start Transmitter |  | Suspend Priority and Normal Queue Processing<br>Stop All Timer Except T100.<br>Start T103.<br>PH-BUSY.Indication \[upper\]<br>HW-TON Request \[lower\] | Return |
| Acquisition |  | Set Repeater Up.<br>Stop All Timers.<br>Suspend Priority and Normal Queue Processing<br>PH-BUSY.Indication \[upper\] | Return |
