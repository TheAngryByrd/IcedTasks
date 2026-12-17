--------------------------- MODULE Handover ---------------------------
EXTENDS Naturals, Sequences
CONSTANT Omit
VARIABLES site, low, phase, started, handback, observers, completions,
          entry, driver, step, tls, saved, callee, worker, cancelled, entered
vars == <<site, low, phase, started, handback, observers, completions,
          entry, driver, step, tls, saved, callee, worker, cancelled, entered>>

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
    /\ worker = [flow |-> "pool", entry |-> "unset"]
    /\ cancelled = FALSE /\ entered = 0

EnterStep ==
    /\ phase = "enter" /\ entry.owner = "body" /\ entry.depth = 0
    /\ driver' = entry.driver /\ step' = entry.step
    /\ entry' = EmptyEntry
    /\ tls' = [tls EXCEPT !.frame = 1]
    /\ phase' = "body"
    /\ UNCHANGED <<site, low, started, handback, observers, completions, saved, callee, worker, cancelled, entered>>

ReturnFromFinal ==
    /\ phase = "body"
    /\ tls' = IF site \in {"original", "inline"} THEN tls ELSE Resumed
    /\ entry' = [entry EXCEPT !.next = "last"]
    /\ phase' = "tail"
    /\ UNCHANGED <<site, low, started, handback, observers, completions, saved, driver, step, callee, worker, cancelled, entered>>

Matches(loop) == (loop.calling = driver \/ Omit = "driver") /\ (loop.number = step \/ Omit = "step")
LowStack == low /\ Omit # "stack"
ParentMatch == site = "foreign" /\ LowStack /\ Omit # "parent" /\ Matches(saved)
NeedsQueue == low /\ site \in {"otherThread", "older", "unrelated"}

HandOver ==
    /\ phase = "tail"
    /\ callee' = entry.next /\ entry' = EmptyEntry
    /\ handback' = ((Matches(tls) /\ (tls.frame = LocalFrame \/ Omit = "frame" \/ LowStack)) \/ ParentMatch)
    /\ tls' = IF handback' /\ ~ParentMatch THEN [tls EXCEPT !.pending = callee', !.flow = "outer"] ELSE tls
    /\ saved' = IF ParentMatch THEN [saved EXCEPT !.pending = callee', !.flow = "outer"] ELSE saved
    /\ phase' = CASE ParentMatch -> "unwind"
                  [] LowStack /\ ~handback' /\ Omit # "queue" -> "queued"
                  [] OTHER -> "start"
    /\ started' = IF phase' = "queued" /\ Omit # "reserve" THEN 3 ELSE started
    /\ observers' = IF phase' = "queued" THEN {2} ELSE {}
    /\ UNCHANGED <<site, low, completions, driver, step, worker, cancelled, entered>>

Cancel ==
    /\ phase \in {"queued", "worker"} /\ ~cancelled
    /\ cancelled' = TRUE
    /\ UNCHANGED <<site, low, phase, started, handback, observers, completions, entry, driver, step, tls, saved, callee, worker, entered>>

Dispatch ==
    /\ phase = "queued" /\ phase' = "worker"
    /\ worker' = [entry |-> worker.flow, flow |-> IF Omit = "workerFlow" THEN "empty" ELSE "outer"]
    /\ UNCHANGED <<site, low, started, handback, observers, completions, entry, driver, step, tls, saved, callee, cancelled, entered>>

ExitWorker == IF Omit = "exit" THEN worker ELSE [worker EXCEPT !.flow = worker.entry]
Reject ==
    /\ phase \in {"queued", "worker"} /\ phase' = "rejected"
    /\ worker' = IF phase = "worker" THEN ExitWorker ELSE worker
    /\ completions' = Append(completions, "error")
    /\ UNCHANGED <<site, low, started, handback, observers, entry, driver, step, tls, saved, callee, cancelled, entered>>

Unwind ==
    /\ phase = "unwind"
    /\ tls' = saved /\ phase' = "start"
    /\ UNCHANGED <<site, low, started, handback, observers, completions, entry, driver, step, saved, callee, worker, cancelled, entered>>

Nest ==
    /\ phase = "body" \/ (phase = "start" /\ handback)
    /\ saved' = tls /\ tls' = Inner
    /\ phase' = IF phase = "body" THEN "before" ELSE "after"
    /\ UNCHANGED <<site, low, started, handback, observers, completions, entry, driver, step, callee, worker, cancelled, entered>>

Restore ==
    /\ phase \in {"before", "after"}
    /\ tls' = CASE Omit = "restore" -> [saved EXCEPT !.frame = tls.frame]
                [] Omit = "pending" /\ phase = "after" -> [saved EXCEPT !.pending = tls.pending]
                [] Omit = "flow" /\ phase = "after" -> [saved EXCEPT !.flow = tls.flow]
                [] OTHER -> saved
    /\ phase' = IF phase = "before" THEN "body" ELSE "start"
    /\ UNCHANGED <<site, low, started, handback, observers, completions, entry, driver, step, saved, callee, worker, cancelled, entered>>

StartLast ==
    /\ phase \in {"start", "worker"}
    /\ started' = started + 1
    /\ observers' = CASE phase = "worker" -> observers \cup {started'}
                      [] handback -> {3}
                      [] OTHER -> {2, 3}
    /\ entered' = IF cancelled /\ Omit # "cancel" THEN 0 ELSE 1
    /\ phase' = IF phase = "worker" THEN "exit" ELSE "observe"
    /\ UNCHANGED <<site, low, handback, completions, entry, driver, step, tls, saved, callee, worker, cancelled>>

ReturnWorker(failed) ==
    /\ phase = "exit" /\ phase' = "observe"
    /\ worker' = ExitWorker
    /\ completions' = IF failed /\ (started = 3 \/ Omit = "ownership")
                      THEN Append(completions, "error") ELSE completions
    /\ UNCHANGED <<site, low, started, handback, observers, entry, driver, step, tls, saved, callee, cancelled, entered>>

Observe(i) ==
    /\ i \in observers
    /\ observers' = observers \ {i}
    /\ completions' = IF i = started \/ Omit = "latest"
                      THEN Append(completions, CASE i = 2 -> "placeholder"
                                               [] cancelled /\ entered = 0 -> "cancelled"
                                               [] OTHER -> "result") ELSE completions
    /\ UNCHANGED <<site, low, phase, started, handback, entry, driver, step, tls, saved, callee, worker, cancelled, entered>>

Next == EnterStep \/ ReturnFromFinal \/ HandOver \/ Cancel \/ Dispatch \/ (\E failed \in BOOLEAN : ReturnWorker(failed)) \/ Reject \/ Unwind \/ Nest \/ Restore \/ StartLast
        \/ (\E i \in observers : Observe(i))
        \/ (phase \in {"observe", "rejected"} /\ observers = {} /\ UNCHANGED vars)
CorrectLoop == phase \in {"start", "after", "observe", "queued", "worker", "rejected"} =>
    (handback = (site = "original" \/ (site \in {"inline", "foreign"} /\ low)))
FreshStack == /\ (phase \in {"queued", "worker", "rejected"} => NeedsQueue)
              /\ (phase = "start" => ~NeedsQueue)
Restored == /\ (phase = "queued" => tls = Resumed /\ callee = "last")
            /\ (phase \in {"worker", "exit"} => worker.flow = "outer" /\ worker.entry = "pool" /\ tls = Resumed /\ callee = "last")
            /\ (phase \in {"observe", "rejected"} => worker.flow = "pool")
            /\ (phase = "unwind" => tls = Resumed)
            /\ (phase = "body" => tls = Outer)
            /\ (phase = "start" =>
                (callee = "last" /\ tls = (IF handback THEN [Outer EXCEPT !.pending = "last", !.flow = "outer"]
                                            ELSE Resumed)))
Cancellation == entered = IF phase \in {"observe", "exit"} /\ ~cancelled THEN 1 ELSE 0
OnlyLast == IF phase = "rejected" THEN completions = <<"error">>
            ELSE LET last == IF NeedsQueue THEN 4 ELSE 3
                     outcome == IF cancelled THEN "cancelled" ELSE "result"
                 IN completions = <<outcome>> \/ (completions = <<>> /\ (phase \notin {"exit", "observe"} \/ last \in observers))
=======================================================================
