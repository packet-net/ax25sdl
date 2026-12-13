---------------------------- MODULE MdlLockstep ----------------------------
(***************************************************************************)
(* Hand-written. The root module of an MDL lockstep run on an MDL against  *)
(* MDL row (TlaCheck --lockstep --mdl-meaning M): MdlTwoStation.tla over   *)
(* MdlLockstepSemantics.tla (written into the model directory as           *)
(* Ax25MdlSemantics.tla), checked for one thing only: that the two MDL     *)
(* meanings never differ on a dispatch. Other violations are not reported, *)
(* but a state reached by one is not explored further.                     *)
(***************************************************************************)
EXTENDS MdlTwoStation

\* No dispatch so far found the two meanings different.
LockstepAgree == ~(viol.kind = "MachineError" /\ MDL!LsIsDiff(viol.msg))

\* Explore only from states no check has fired on (a CONSTRAINT).
LockstepGo == viol = NoViol

=============================================================================
