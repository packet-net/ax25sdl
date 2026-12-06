*Informative. Generated from the SDL transcription; where a table and its figure differ, the figure governs. [upper] and [lower] mark signals from or to that layer, [internal] internal signals, [subroutine] subroutine calls.*

### State 0 Ready (Figure C5.1)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| MDL-NEGOTIATE.Request \[upper\] |  | Initiate Classes of Procedures Negotiation \[subroutine\]<br>Initiate Optional Functions Negotiation \[subroutine\]<br>Initiate N1 Negotiation \[subroutine\]<br>Initiate Window Negotiation \[subroutine\]<br>Initiate Retry Negotiation \[subroutine\]<br>Initiate T1 Negotiation \[subroutine\]<br>AV := 0<br>P := 1<br>Start TM201<br>XID Command \[lower\] | 1 Negotiating |
| XID Command \[lower\] | P == 1? Yes | Classes of Procedures Negotiation Response \[subroutine\]<br>Optional Functions Negotiation Response \[subroutine\]<br>N1 Negotiation Response \[subroutine\]<br>Window Negotiation Response \[subroutine\]<br>Retry Negotiation Response \[subroutine\]<br>T1 Negotiation Response \[subroutine\]<br>P := 1<br>XID Response \[lower\] | 0 Ready (unchanged) |
| XID Command \[lower\] | P == 1? No | MDL-ERROR Indicate (A) \[upper\] | 0 Ready (unchanged) |
| XID Response \[lower\] |  | MDL-ERROR Indicate (B) \[upper\] | 0 Ready (unchanged) |

### State 1 Negotiating (Figure C5.2)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| MDL-NEGOTIATE.Request \[upper\] |  | Save: Requeue | 1 Negotiating (unchanged) |
| TM 201 Expiry \[upper\] | AC \> NM201? Yes | RC := RC + 1<br>MDL-ERROR.Indication (C) \[upper\] | 0 Ready |
| TM 201 Expiry \[upper\] | AC \> NM201? No | RC := RC + 1<br>Retransmit XID Command \[lower\]<br>Start TM 201 | 0 Ready |
| XID Command \[lower\] |  | Save: Requeue | 1 Negotiating (unchanged) |
| XID Response \[lower\] | F == 1? Yes | Complete Classes of Procedures Negotiation \[subroutine\]<br>Complete Optional Functions Negotiation \[subroutine\]<br>Complete N1 Negotiation \[subroutine\]<br>Complete Window Negotiation \[subroutine\]<br>Complete Retry Negotiation \[subroutine\]<br>Complete T1 Negotiation \[subroutine\]<br>Stop TM201<br>MDL-NEGOTIATE.Confirm \[upper\] | 0 Ready |
| XID Response \[lower\] | F == 1? No | MDL-ERROR.Indication (D) \[upper\] | 1 Negotiating (unchanged) |
| FRMR Response \[lower\] | XID Rejected? Yes | Set Segmentor Off<br>Set Version 2.0 Defaults<br>MDL-ERROR.Indication (E) \[upper\] | 0 Ready |
| FRMR Response \[lower\] | XID Rejected? No |  | 0 Ready |

### MDL Classes of Procedures Negotiation Subroutines (Figure C5.3)

| Subroutine | Conditions | Actions | Ends |
|---|---|---|---|
| Initiate COP Negotiation | COP Negotiation Requested? Yes | Set Full or Half Duplex<br>Add Receive COP Parameter field to XID Command | Return |
| Initiate COP Negotiation | COP Negotiation Requested? No |  | Return |
| COP Negotiation Response | COP Parameter Field Present? Yes<br>Full Duplex Acceptable ? Yes | Set Full Duplex<br>Add Receive COP Parameter field to XID Response | Return |
| COP Negotiation Response | COP Parameter Field Present? Yes<br>Full Duplex Acceptable ? No | Set Half Duplex<br>Add Receive COP Parameter field to XID Response | Return |
| COP Negotiation Response | COP Parameter Field Present? No |  | Return |
| Complete COP Negotiation | COP Parameter Field Present? Yes<br>Full Duplex Acceptable ? Yes | Set Full Duplex | Return |
| Complete COP Negotiation | COP Parameter Field Present? Yes<br>Full Duplex Acceptable ? No | Set Half Duplex | Return |
| Complete COP Negotiation | COP Parameter Field Present? No |  | Return |

### MDL Optional Functions Subroutines (Figure C5.4)

| Subroutine | Conditions | Actions | Ends |
|---|---|---|---|
| Initiate OF Negotiation | OF Negotiation Requested? Yes | Select Required Functions<br>Add Receive OF Parameter field to XID Command | Return |
| Initiate OF Negotiation | OF Negotiation Requested? No |  | Return |
| OF Negotiation Response | OF Parameter Field Present? Yes<br>Modulo 128 Acceptable ? Yes<br>SREJ/REJ Acceptable ? Yes | Set Extended<br>Set Selective Reject/Reject<br>Add Receive OF Parameter field to XID Response | Return |
| OF Negotiation Response | OF Parameter Field Present? Yes<br>Modulo 128 Acceptable ? Yes<br>SREJ/REJ Acceptable ? No<br>SREJ Acceptable ? Yes | Set Extended<br>Set Selective Reject<br>Add Receive OF Parameter field to XID Response | Return |
| OF Negotiation Response | OF Parameter Field Present? Yes<br>Modulo 128 Acceptable ? Yes<br>SREJ/REJ Acceptable ? No<br>SREJ Acceptable ? No | Set Extended<br>Set Implicit Reject<br>Add Receive OF Parameter field to XID Response | Return |
| OF Negotiation Response | OF Parameter Field Present? Yes<br>Modulo 128 Acceptable ? No<br>SREJ/REJ Acceptable ? Yes | Set Normal<br>Set Selective Reject/Reject<br>Add Receive OF Parameter field to XID Response | Return |
| OF Negotiation Response | OF Parameter Field Present? Yes<br>Modulo 128 Acceptable ? No<br>SREJ/REJ Acceptable ? No<br>SREJ Acceptable ? Yes | Set Normal<br>Set Selective Reject<br>Add Receive OF Parameter field to XID Response | Return |
| OF Negotiation Response | OF Parameter Field Present? Yes<br>Modulo 128 Acceptable ? No<br>SREJ/REJ Acceptable ? No<br>SREJ Acceptable ? No | Set Normal<br>Set Implicit Reject<br>Add Receive OF Parameter field to XID Response | Return |
| OF Negotiation Response | OF Parameter Field Present? No |  | Return |
| Complete OF Negotiation | OF Parameter Field Present? Yes<br>Modulo 128 Acceptable ? Yes<br>SREJ/REJ Acceptable ? Yes | Set Extended<br>Set Selective Reject/Reject | Return |
| Complete OF Negotiation | OF Parameter Field Present? Yes<br>Modulo 128 Acceptable ? Yes<br>SREJ/REJ Acceptable ? No<br>SREJ Acceptable ? Yes | Set Extended<br>Set Selective Reject | Return |
| Complete OF Negotiation | OF Parameter Field Present? Yes<br>Modulo 128 Acceptable ? Yes<br>SREJ/REJ Acceptable ? No<br>SREJ Acceptable ? No | Set Extended<br>Set Implicit Reject | Return |
| Complete OF Negotiation | OF Parameter Field Present? Yes<br>Modulo 128 Acceptable ? No<br>SREJ/REJ Acceptable ? Yes | Set Normal<br>Set Selective Reject/Reject | Return |
| Complete OF Negotiation | OF Parameter Field Present? Yes<br>Modulo 128 Acceptable ? No<br>SREJ/REJ Acceptable ? No<br>SREJ Acceptable ? Yes | Set Normal<br>Set Selective Reject | Return |
| Complete OF Negotiation | OF Parameter Field Present? Yes<br>Modulo 128 Acceptable ? No<br>SREJ/REJ Acceptable ? No<br>SREJ Acceptable ? No | Set Normal<br>Set Implicit Reject | Return |
| Complete OF Negotiation | OF Parameter Field Present? No |  | Return |

### MDL N1 Negotiation Subroutines (Figure C5.5)

| Subroutine | Conditions | Actions | Ends |
|---|---|---|---|
| Initiate N1 Notification | N1 Notification Requested? Yes | Add Receive N1 Parameter field to XID Command | Return |
| Initiate N1 Notification | N1 Notification Requested? No |  | Return |
| N1 Notification Response | N1 Parameter Field Present? Yes<br>Transmit N1 Acceptable ? Yes | Accept Transmit N1 From XID Command<br>Add Receive N1 Parameter field to XID Response | Return |
| N1 Notification Response | N1 Parameter Field Present? Yes<br>Transmit N1 Acceptable ? No | Set Transmit N1 to Default<br>Add Receive N1 Parameter field to XID Response | Return |
| N1 Notification Response | N1 Parameter Field Present? No |  | Return |
| Complete N1 Notification | N1 Parameter Field Present? Yes<br>Transmit N1 Acceptable ? Yes | Accept Receive N1 from XID Response | Return |
| Complete N1 Notification | N1 Parameter Field Present? Yes<br>Transmit N1 Acceptable ? No | Set Receive N1 to Default | Return |
| Complete N1 Notification | N1 Parameter Field Present? No |  | Return |

### MDL Window Negotiation Subroutines (Figure C5.6)

| Subroutine | Conditions | Actions | Ends |
|---|---|---|---|
| Initiate Window Notification | k Notification Requested? Yes | Add Receive k Parameter field to XID Command | Return |
| Initiate Window Notification | k Notification Requested? No |  | Return |
| Window Notification Response | k Parameter Field Present? Yes<br>Transmit k Acceptable ? Yes | Accept Transmit k From XID Command<br>Add Receive k Parameter field to XID Response | Return |
| Window Notification Response | k Parameter Field Present? Yes<br>Transmit k Acceptable ? No | Set Transmit k to Default<br>Add Receive k Parameter field to XID Response | Return |
| Window Notification Response | k Parameter Field Present? No |  | Return |
| Complete Window Notification | k Parameter Field Present? Yes<br>Transmit k Acceptable ? Yes | Accept Receive k from XID Response | Return |
| Complete Window Notification | k Parameter Field Present? Yes<br>Transmit k Acceptable ? No | Set Receive k to Default | Return |
| Complete Window Notification | k Parameter Field Present? No |  | Return |

### MDL Retry Notification Subroutines (Figure C5.7)

| Subroutine | Conditions | Actions | Ends |
|---|---|---|---|
| Initiate Retry Notification | N2 Notification Requested? Yes | Add Receive N2 Parameter field to XID Command | Return |
| Initiate Retry Notification | N2 Notification Requested? No |  | Return |
| Retry Notification Response | N2 Parameter Field Present? Yes<br>Transmit N2 Acceptable ? Yes | Accept Transmit N2 From XID Command<br>Add Receive N2 Parameter field to XID Response | Return |
| Retry Notification Response | N2 Parameter Field Present? Yes<br>Transmit N2 Acceptable ? No | Set Transmit N2 to Default<br>Add Receive N2 Parameter field to XID Response | Return |
| Retry Notification Response | N2 Parameter Field Present? No |  | Return |
| Complete Retry Notification | N2 Parameter Field Present? Yes<br>Transmit N2 Acceptable ? Yes | Accept Receive N2 from XID Response | Return |
| Complete Retry Notification | N2 Parameter Field Present? Yes<br>Transmit N2 Acceptable ? No | Set Receive N2 to Default | Return |
| Complete Retry Notification | N2 Parameter Field Present? No |  | Return |

### MDL T1 Negotiation Subroutines (Figure C5.8)

| Subroutine | Conditions | Actions | Ends |
|---|---|---|---|
| Initiate T1 Negotiation | T1 Negotiation Requested? Yes | Add Receive T1 Parameter field to XID Command | Return |
| Initiate T1 Negotiation | T1 Negotiation Requested? No |  | Return |
| T1 Negotiation Response | T1 Parameter Field Present? Yes<br>Transmit T1 Acceptable ? Yes | Accept Transmit T1 From XID Command<br>Add Receive T1 Parameter field to XID Response | Return |
| T1 Negotiation Response | T1 Parameter Field Present? Yes<br>Transmit T1 Acceptable ? No | Set Transmit T1 to Default<br>Add Receive T1 Parameter field to XID Response | Return |
| T1 Negotiation Response | T1 Parameter Field Present? No |  | Return |
| Complete T1 Negotiation | T1 Parameter Field Present? Yes<br>Transmit T1 Acceptable ? Yes | Accept Receive T1 from XID Response | Return |
| Complete T1 Negotiation | T1 Parameter Field Present? Yes<br>Transmit T1 Acceptable ? No | Set Receive T1 to Default | Return |
| Complete T1 Negotiation | T1 Parameter Field Present? No |  | Return |
