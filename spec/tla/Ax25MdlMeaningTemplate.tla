---------------------- MODULE Ax25MdlMeaningTemplate ----------------------
(***************************************************************************)
(* Hand-written. A skeleton Management Data Link meaning that parses:      *)
(* every operator of spec/tla/MdlMeaningInterface.md is defined, the fixed *)
(* station and context fields are present, and every verb and atom is     *)
(* still unbound (a dispatch that reaches one fails). Copy it, rename the  *)
(* module and the file, and fill it in.                                    *)
(***************************************************************************)
EXTENDS Ax25MdlValues

CONSTANT NM201

NewStation(own, caps, cur) == [st |-> "Ready", tm |-> "stopped", v |-> cur]

Begin(m, e) ==
    [st |-> m.st, tm |-> m.tm, v |-> m.v,
     err |-> "", tid |-> "", arms |-> {}, refused |-> {}, fx |-> <<>>]

Persist(c) == [st |-> c.st, tm |-> c.tm, v |-> c.v]

Arrive(c, e) == c

AtomError(c, e, a) == "guard atom '" \o a \o "' has no binding"
AtomValue(c, e, a) == FALSE

Processing(c, e, verb) == Fail(c, "processing verb '" \o verb \o "' has no binding")
SignalUpper(c, e, verb) == Fail(c, "signal_upper verb '" \o verb \o "' has no binding")
SignalLower(c, e, verb) == Fail(c, "signal_lower verb '" \o verb \o "' has no binding")

AfterPath(c, e, path) == c

=============================================================================
