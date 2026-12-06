*Informative. Generated from the SDL transcription; where a table and its figure differ, the figure governs. [upper] and [lower] mark signals from or to that layer, [internal] internal signals, [subroutine] subroutine calls.*

### State 0 Ready (Figure C6.1)

| Event | Conditions | Actions | Next state |
|---|---|---|---|
| DL-DATA.Request \[upper\] | Longer than N1 Octets? Yes<br>Longer than (N1\* 128)? Yes | DL-ERROR.Indication (Y) \[upper\] | 0 Ready (unchanged) |
| DL-DATA.Request \[upper\] | Longer than N1 Octets? Yes<br>Longer than (N1\* 128)? No | Divide into Segments<br>Insert Segment header into each segment<br>Repeat while All Segments Sent? No, tested after each pass:<br>&nbsp;&nbsp;&nbsp;&nbsp;DL-DATA.Request \[lower\]<br>End repeat | 1 Reassembling Data |
| DL-DATA.Request \[upper\] | Longer than N1 Octets? No | DL-DATA.Request \[lower\] | 0 Ready (unchanged) |
| DL-UNIT-DATA.Request \[upper\] | Longer than N1 Octets? Yes<br>Longer than (N1\* 128)? Yes | DL-ERROR.Indication (Y) \[upper\] | 0 Ready (unchanged) |
| DL-UNIT-DATA.Request \[upper\] | Longer than N1 Octets? Yes<br>Longer than (N1\* 128)? No | Divide into Segments<br>Insert Segment header into each segment<br>Repeat while All Segments Sent? No, tested after each pass:<br>&nbsp;&nbsp;&nbsp;&nbsp;DL-UNIT-DATA.Request \[lower\]<br>End repeat | 1 Reassembling Unit Data |
| DL-UNIT-DATA.Request \[upper\] | Longer than N1 Octets? No | DL-UNIT-DATA.Request \[lower\] | 0 Ready (unchanged) |
| All Other DL Primitives \[upper\] |  | Send Unmodified Primitive \[lower\] | 0 Ready (unchanged) |
