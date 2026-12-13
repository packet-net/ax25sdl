------------------------- MODULE MdlCoupledLockstep ------------------------
(***************************************************************************)
(* Hand-written. The root module of an MDL lockstep run on a Data Link row *)
(* with the MDL coupled (TlaCheck --lockstep --mdl-meaning M): the         *)
(* two-station harness with the Data Link on its default meaning and the   *)
(* MDL over MdlLockstepSemantics.tla (written into the model directory as  *)
(* Ax25MdlSemantics.tla), checked for one thing only: that the two MDL     *)
(* meanings never differ on a dispatch. Other violations are not reported, *)
(* but a state reached by one is not explored further.                     *)
(***************************************************************************)
EXTENDS TwoStation

\* No MDL dispatch so far found the two meanings different.
LockstepAgree == ~(viol.kind = "MachineError" /\ MDL!LsIsDiff(viol.msg))

\* Explore only from states no check has fired on (a CONSTRAINT).
LockstepGo == viol = NoViol

=============================================================================
