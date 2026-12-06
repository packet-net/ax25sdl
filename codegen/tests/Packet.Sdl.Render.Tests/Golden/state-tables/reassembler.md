*Informative. Generated from the SDL transcription; where a table and its figure differ, the figure governs. [upper] and [lower] mark signals from or to that layer, [internal] internal signals, [subroutine] subroutine calls.*

### State 0 Ready (Figure C6.2)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| DL-DATA.Indication \[lower\] | Segment Header Present? Yes<br>First Segment? Yes | Allocate Buffers for All Segments<br>Accumulate First Segment<br>N := Remaining Segment Number<br>Start TR210 | 1 Reassembling Data |
| DL-DATA.Indication \[lower\] | Segment Header Present? Yes<br>First Segment? No | Discard: Segment<br>DL-ERROR.Indication (Z) \[upper\] | 0 Ready (unchanged) |
| DL-DATA.Indication \[lower\] | Segment Header Present? No | DL-DATA.Indication \[upper\] | 0 Ready (unchanged) |
| DL-UNIT-DATA.Indication \[lower\] | Segment Header Present? Yes<br>First Segment? Yes | Allocate Buffers for All Segments<br>Accumulate First Segment<br>N := Remaining Segment Number<br>Start TR210 | 2 Reassembling Unit Data |
| DL-UNIT-DATA.Indication \[lower\] | Segment Header Present? Yes<br>First Segment? No | Discard: Segment<br>DL-ERROR.Indication (Z) \[upper\] | 0 Ready (unchanged) |
| DL-UNIT-DATA.Indication \[lower\] | Segment Header Present? No | DL-UNIT-DATA.Indication \[upper\] | 0 Ready (unchanged) |
| All Other DL Primitives \[lower\] |  | Send Unmodified Primitive \[upper\] | 0 Ready (unchanged) |

### State 1 Reassembling Data (Figure C6.3)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| TR210 Expiry \[lower\] |  | Discard All Accumulated Segments<br>Free all Allocated Buffers<br>DL-ERROR.Indication (Z) \[upper\] | 0 Ready |
| DL-DATA.Indication \[lower\] | Segment PID Present? Yes<br>Next Segment? Yes<br>Remaining Segments == N? Yes<br>N == 0? Yes | Stop TR210<br>Assemble Last Segment to Previous<br>DL-DATA.Indication \[upper\] | 0 Ready |
| DL-DATA.Indication \[lower\] | Segment PID Present? Yes<br>Next Segment? Yes<br>Remaining Segments == N? Yes<br>N == 0? No | Restart TR210<br>Assemble This Segment to Previous | 1 Reassembling Data (unchanged) |
| DL-DATA.Indication \[lower\] | Segment PID Present? Yes<br>Next Segment? Yes<br>Remaining Segments == N? No | Discard All Accumulated Segments<br>Free all Allocated Buffers<br>DL-ERROR.Indication (Z) \[upper\] | 0 Ready |
| DL-DATA.Indication \[lower\] | Segment PID Present? Yes<br>Next Segment? No | Discard All Accumulated Segments<br>Free all Allocated Buffers<br>DL-ERROR.Indication (Z) \[upper\] | 0 Ready |
| DL-DATA.Indication \[lower\] | Segment PID Present? No | Discard All Accumulated Segments<br>Free all Allocated Buffers<br>DL-ERROR.Indication (Z) \[upper\] | 0 Ready |
| All Other DL Primitives \[lower\] |  | Send Unmodified Primitive \[upper\] | 1 Reassembling Data (unchanged) |

### State 2 Reassembling Unit Data (Figure C6.4)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| TR210 Expiry \[lower\] |  | Discard All Accumulated Segments<br>Free all Allocated Buffers<br>DL-ERROR.Indication (Z) \[upper\] | 0 Ready |
| DL-UNIT-DATA.Indication \[lower\] | Segment PID Present? Yes<br>Next Segment? Yes<br>Remaining Segments == N? Yes<br>N == 0? Yes | Stop TR210<br>Assemble Last Segment to Previous<br>DL-UNIT-DATA.Indication \[upper\] | 0 Ready |
| DL-UNIT-DATA.Indication \[lower\] | Segment PID Present? Yes<br>Next Segment? Yes<br>Remaining Segments == N? Yes<br>N == 0? No | Restart TR210<br>Assemble This Segment to Previous | 2 Reassembling Unit Data (unchanged) |
| DL-UNIT-DATA.Indication \[lower\] | Segment PID Present? Yes<br>Next Segment? Yes<br>Remaining Segments == N? No | Discard All Accumulated Segments<br>Free all Allocated Buffers<br>DL-ERROR.Indication (Z) \[upper\] | 0 Ready |
| DL-UNIT-DATA.Indication \[lower\] | Segment PID Present? Yes<br>Next Segment? No | Discard All Accumulated Segments<br>Free all Allocated Buffers<br>DL-ERROR.Indication (Z) \[upper\] | 0 Ready |
| DL-UNIT-DATA.Indication \[lower\] | Segment PID Present? No | Discard All Accumulated Segments<br>Free all Allocated Buffers<br>DL-ERROR.Indication (Z) \[upper\] | 0 Ready |
| All Other DL Primitives \[lower\] |  | Send Unmodified Primitive \[upper\] | 2 Reassembling Unit Data (unchanged) |
