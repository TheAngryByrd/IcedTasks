------------------------- MODULE Cleanup -------------------------
EXTENDS Naturals
CONSTANT Break
VARIABLES builder, suspended, outcome, owner, caller, middle, last, tracked, promise, result
vars == <<builder, suspended, outcome, owner, caller, middle, last, tracked, promise, result>>

Init ==
    /\ builder \in {"builtIn", "derived"}
    /\ suspended \in SUBSET {"caller", "middle", "last"}
    /\ outcome \in {"value", "error", "cancelled"}
    /\ caller = "running" /\ middle = "idle" /\ last = "idle"
    /\ tracked = {} /\ owner = "unset"
    /\ promise = "pending" /\ result = "pending"

FirstCall ==
    /\ caller = "running"
    /\ owner' = IF "caller" \in suspended /\ Break # "share" THEN "separate" ELSE "caller"
    /\ caller' = "handed" /\ middle' = "running"
    /\ tracked' = suspended \cap {"middle"}
    /\ UNCHANGED <<suspended, outcome, last, promise, result>>

LeaveCaller ==
    /\ caller = "handed"
    /\ caller' = IF owner = "separate" THEN "awaiting"
                 ELSE IF "caller" \in suspended /\ result = "pending" THEN "retained"
                 ELSE "done"
    /\ UNCHANGED <<suspended, outcome, owner, middle, last, tracked, promise, result>>

AwaitCallee ==
    /\ builder = "derived" /\ Break # "derived"
    /\ middle = "running"
    /\ middle' = "awaiting" /\ last' = "running"
    /\ tracked' = IF "last" \in suspended THEN tracked \cup {"middle"} ELSE tracked
    /\ UNCHANGED <<suspended, outcome, owner, caller, promise, result>>

RunCleanup ==
    /\ middle = "awaiting" /\ last = "publishing"
    /\ middle' = "cleaned"
    /\ tracked' = IF Break = "await" /\ "middle" \notin suspended
                  THEN tracked ELSE tracked \ {"middle"}
    /\ UNCHANGED <<suspended, outcome, owner, caller, last, promise, result>>

HandOver ==
    /\ (builder = "builtIn" \/ Break = "derived")
    /\ middle = "running"
    /\ middle' = "handed" /\ last' = "running"
    /\ tracked' = tracked \cup (suspended \cap {"last"})
    /\ promise' = IF Break = "premature" THEN outcome ELSE promise
    /\ UNCHANGED <<suspended, outcome, owner, caller, result>>

LeaveMiddle ==
    /\ middle = "handed"
    /\ middle' = "done"
    /\ tracked' = IF Break = "middle" THEN tracked ELSE tracked \ {"middle"}
    /\ result' = IF Break = "early" THEN "placeholder" ELSE result
    /\ UNCHANGED <<suspended, outcome, owner, caller, last, promise>>

FinishPrivate ==
    /\ last = "running"
    /\ last' = "publishing"
    /\ tracked' = IF Break = "last" \/ (Break = "failure" /\ outcome # "value")
                  THEN tracked ELSE tracked \ {"last"}
    /\ UNCHANGED <<suspended, outcome, owner, caller, middle, promise, result>>

Publish ==
    /\ middle # "awaiting"
    /\ last = "publishing"
    /\ last' = "done" /\ promise' = outcome
    /\ result' = IF owner = "caller" THEN outcome ELSE result
    /\ UNCHANGED <<suspended, outcome, owner, caller, middle, tracked>>

ResumeCaller ==
    /\ caller = "awaiting" /\ promise # "pending"
    /\ caller' = "done" /\ result' = promise
    /\ UNCHANGED <<suspended, outcome, owner, middle, last, tracked, promise>>

Done == last = "done" /\ middle \in {"done", "cleaned"} /\ caller \in {"retained", "done"}
Next ==
    /\ UNCHANGED builder
    /\ \/ FirstCall \/ LeaveCaller \/ HandOver \/ LeaveMiddle
       \/ AwaitCallee \/ RunCleanup \/ FinishPrivate \/ Publish
       \/ ResumeCaller \/ (Done /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
CallerReleased == ~(caller = "retained" /\ result # "pending")
PrivateReleased ==
    /\ (middle \in {"done", "cleaned"} => "middle" \notin tracked)
    /\ (last \in {"publishing", "done"} => "last" \notin tracked)
CleanupBeforeResult == builder = "derived" /\ promise # "pending" => middle = "cleaned"
OnlyLast == (promise # "pending" => last = "done")
            /\ (result # "pending" => promise = outcome /\ result = outcome)
            /\ (Done => result = outcome)
==================================================================
