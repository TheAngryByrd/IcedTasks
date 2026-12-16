--------------------------- MODULE Handover ---------------------------
EXTENDS Naturals, Sequences
CONSTANT Omit
VARIABLES site, low, phase, started, handback, observers, completions,
          entry, driver, step, tls, saved, callee
vars == <<site, low, phase, started, handback, observers, completions,
          entry, driver, step, tls, saved, callee>>

Outer == [calling |-> "A", number |-> 2, frame |-> 1, pending |-> "none", flow |-> "empty"]
Inner == [calling |-> "B", number |-> 1, frame |-> 3, pending |-> "nested", flow |-> "inner"]
EmptyEntry == [owner |-> "none", depth |-> 0, driver |-> "none", step |-> 0, next |-> "none"]
Resumed == CASE site \in {"foreign", "unrelated"} -> [Inner EXCEPT !.number = 2]
             [] site = "otherThread" -> [Outer EXCEPT !.calling = "none", !.number = 0, !.frame = 0]
             [] site = "older" -> [Outer EXCEPT !.number = 1]
             [] OTHER -> Outer
LocalFrame == IF site = "original" THEN 1 ELSE 2

Init ==
    /\ site \in {"original", "inline", "older", "foreign", "unrelated", "otherThread"}
    /\ low \in BOOLEAN
    /\ phase = "enter"
    /\ started = 2
    /\ handback = FALSE
    /\ observers = {}
    /\ completions = <<>>
    /\ entry = [EmptyEntry EXCEPT !.owner = "body", !.driver = "A", !.step = 2]
    /\ driver = "none" /\ step = 0
    /\ tls = [Outer EXCEPT !.frame = 0]
    /\ saved = Outer /\ callee = "none"

EnterStep ==
    /\ phase = "enter" /\ entry.owner = "body" /\ entry.depth = 0
    /\ driver' = entry.driver /\ step' = entry.step
    /\ entry' = EmptyEntry
    /\ tls' = [tls EXCEPT !.frame = 1]
    /\ phase' = "body"
    /\ UNCHANGED <<site, low, started, handback, observers, completions, saved, callee>>

ReturnFromFinal ==
    /\ phase = "body"
    /\ tls' = IF site \in {"original", "inline"} THEN tls ELSE Resumed
    /\ entry' = [entry EXCEPT !.next = "last"]
    /\ phase' = "tail"
    /\ UNCHANGED <<site, low, started, handback, observers, completions, saved, driver, step, callee>>

Matches(loop) == (loop.calling = driver \/ Omit = "driver") /\ (loop.number = step \/ Omit = "step")
LowStack == low /\ Omit # "stack"
ParentMatch == site = "foreign" /\ LowStack /\ Omit # "parent" /\ Matches(saved)
HandOver ==
    /\ phase = "tail"
    /\ callee' = entry.next /\ entry' = EmptyEntry
    /\ handback' = ((Matches(tls) /\ (tls.frame = LocalFrame \/ Omit = "frame" \/ LowStack)) \/ ParentMatch)
    /\ tls' = IF handback' /\ ~ParentMatch THEN [tls EXCEPT !.pending = callee', !.flow = "outer"] ELSE tls
    /\ saved' = IF ParentMatch THEN [saved EXCEPT !.pending = callee', !.flow = "outer"] ELSE saved
    /\ phase' = IF ParentMatch THEN "unwind" ELSE "start"
    /\ UNCHANGED <<site, low, started, observers, completions, driver, step>>

Unwind ==
    /\ phase = "unwind"
    /\ tls' = saved /\ phase' = "start"
    /\ UNCHANGED <<site, low, started, handback, observers, completions, entry, driver, step, saved, callee>>

Nest ==
    /\ phase = "body" \/ (phase = "start" /\ handback)
    /\ saved' = tls /\ tls' = Inner
    /\ phase' = IF phase = "body" THEN "before" ELSE "after"
    /\ UNCHANGED <<site, low, started, handback, observers, completions, entry, driver, step, callee>>

Restore ==
    /\ phase \in {"before", "after"}
    /\ tls' = CASE Omit = "restore" -> [saved EXCEPT !.frame = tls.frame]
                [] Omit = "pending" /\ phase = "after" -> [saved EXCEPT !.pending = tls.pending]
                [] Omit = "flow" /\ phase = "after" -> [saved EXCEPT !.flow = tls.flow]
                [] OTHER -> saved
    /\ phase' = IF phase = "before" THEN "body" ELSE "start"
    /\ UNCHANGED <<site, low, started, handback, observers, completions, entry, driver, step, saved, callee>>

StartLast ==
    /\ phase = "start"
    /\ started' = 3
    /\ observers' = IF handback THEN {3} ELSE {2, 3}
    /\ phase' = "observe"
    /\ UNCHANGED <<site, low, handback, completions, entry, driver, step, tls, saved, callee>>

Observe(i) ==
    /\ i \in observers
    /\ observers' = observers \ {i}
    /\ completions' = IF i = started \/ Omit = "latest"
                      THEN Append(completions, i) ELSE completions
    /\ UNCHANGED <<site, low, phase, started, handback, entry, driver, step, tls, saved, callee>>

Next == EnterStep \/ ReturnFromFinal \/ HandOver \/ Unwind \/ Nest \/ Restore \/ StartLast
        \/ (\E i \in observers : Observe(i))
        \/ (phase = "observe" /\ observers = {} /\ UNCHANGED vars)
CorrectLoop == phase \in {"start", "after", "observe"} =>
    (handback = (site = "original" \/ (site \in {"inline", "foreign"} /\ low)))
Restored == /\ (phase = "unwind" => tls = Resumed)
            /\ (phase = "body" => tls = Outer)
            /\ (phase = "start" =>
                (callee = "last" /\ tls = (IF handback THEN [Outer EXCEPT !.pending = "last", !.flow = "outer"]
                                            ELSE Resumed)))
OnlyLast == completions = <<3>> \/ (completions = <<>> /\ (phase # "observe" \/ 3 \in observers))
=======================================================================
