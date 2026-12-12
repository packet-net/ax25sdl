------------------------- MODULE Ax25MdlSemantics --------------------------
(***************************************************************************)
(* Hand-written. The Management Data Link tables with a meaning: the MDL   *)
(* runner (Ax25MdlRunner.tla) instantiated with the MDL meaning            *)
(* (Ax25MdlMeaning.tla), as Ax25Semantics.tla does for the Data Link. A    *)
(* harness instantiates this module under a name (MDL == INSTANCE          *)
(* Ax25MdlSemantics), so it can sit beside the Data Link's semantics.      *)
(***************************************************************************)
EXTENDS Ax25MdlMeaning

CONSTANTS BindEvident, RetransmitStays

INSTANCE Ax25MdlRunner

=============================================================================
