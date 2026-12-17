------------------------- MODULE Parent -------------------------
EXTENDS Naturals, Sequences
CONSTANT Break
VARIABLES phase, low, active, delivery, depth, cursor
vars == <<phase, low, active, delivery, depth, cursor>>

None == [callee |-> 0, token |-> 0, flow |-> 0]
Work(p) == [callee |-> p, token |-> p + 10, flow |-> p + 20]
Stack == [i \in 1..depth |-> [promise |-> i, pending |-> IF i = 1 THEN None ELSE Work(i)]]

Init ==
    /\ phase = "resume" /\ low \in BOOLEAN
    /\ depth \in 2..4 /\ cursor = depth
    /\ active = Stack /\ delivery = None

Walk ==
    /\ phase = "resume" /\ low /\ active[cursor].promise # 1
    /\ cursor' = cursor - 1
    /\ phase' = IF Break = "parent" THEN "deliver" ELSE "resume"
    /\ UNCHANGED <<low, active, delivery, depth>>

Resume ==
    /\ phase = "deliver" \/ (phase = "resume" /\ (~low \/ active[cursor].promise = 1))
    /\ LET next == [Work(1) EXCEPT
                     !.token = IF Break = "token" THEN active[depth].pending.token ELSE @,
                     !.flow = IF Break = "flow" THEN active[depth].pending.flow ELSE @]
       IN IF low
          THEN /\ active' = [active EXCEPT ![cursor].pending = next]
               /\ delivery' = None
          ELSE /\ active' = active /\ delivery' = Work(1)
    /\ phase' = "return" /\ UNCHANGED <<low, depth, cursor>>

Unwind ==
    /\ phase = "return"
    /\ delivery' = IF low THEN active[1].pending ELSE delivery
    /\ active' = [active EXCEPT ![1].pending = None]
    /\ phase' = "done" /\ UNCHANGED <<low, depth, cursor>>

Next == Walk \/ Resume \/ Unwind \/ (phase = "done" /\ UNCHANGED vars)
CorrectOwner ==
    /\ \A i \in 2..depth : active[i] = Stack[i]
    /\ (phase = "return" =>
        (IF low THEN delivery = None /\ active[1].pending = Work(1)
         ELSE delivery = Work(1) /\ active = Stack))
    /\ (phase = "done" => delivery = Work(1) /\ active = Stack)
==================================================================
