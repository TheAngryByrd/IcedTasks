------------------------- MODULE Parent -------------------------
CONSTANT Break
VARIABLES phase, low, active, delivery
vars == <<phase, low, active, delivery>>

None == [callee |-> "none", token |-> "none", flow |-> "none"]
Work(p) == [callee |-> p, token |-> IF p = "A" THEN 1 ELSE 2,
            flow |-> IF p = "A" THEN "outer" ELSE "inner"]
Outer == [promise |-> "A", pending |-> None]
Inner == [promise |-> "B", pending |-> Work("B")]

Init ==
    /\ phase = "resume" /\ low \in BOOLEAN
    /\ active = [top |-> Inner, parent |-> Outer]
    /\ delivery = None

Resume ==
    /\ phase = "resume"
    /\ LET owner == IF Break = "parent" THEN "top" ELSE "parent"
           slot == active[owner]
           next == [Work("A") EXCEPT
                     !.token = IF Break = "token" THEN active.top.pending.token ELSE @,
                     !.flow = IF Break = "flow" THEN active.top.pending.flow ELSE @]
       IN IF low /\ slot.promise = "A"
          THEN /\ active' = [active EXCEPT ![owner].pending = next]
               /\ delivery' = None
          ELSE /\ active' = active /\ delivery' = Work("A")
    /\ phase' = "return" /\ UNCHANGED low

Unwind ==
    /\ phase = "return"
    /\ delivery' = IF low THEN active.parent.pending ELSE delivery
    /\ active' = [active EXCEPT !.parent.pending = None]
    /\ phase' = "done" /\ UNCHANGED low

Next == Resume \/ Unwind \/ (phase = "done" /\ UNCHANGED vars)
CorrectOwner == /\ active.top = Inner
                /\ (phase = "return" =>
                    (IF low THEN delivery = None /\ active.parent.pending = Work("A")
                     ELSE delivery = Work("A") /\ active.parent = Outer))
                /\ (phase = "done" => delivery = Work("A") /\ active.parent = Outer)
==================================================================
