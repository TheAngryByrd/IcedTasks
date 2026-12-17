------------------------- MODULE Cleanup -------------------------
EXTENDS Naturals
CONSTANT Break
VARIABLES builder, scopes, depth, remaining, suspended, outcome, owner, caller, middle, last, tracked, promise, result
vars == <<builder, scopes, depth, remaining, suspended, outcome, owner, caller, middle, last, tracked, promise, result>>

Init ==
    /\ builder \in {"builtIn", "derived"}
    /\ scopes \in 0..2 /\ depth = 0 /\ remaining = 0
    /\ suspended \in SUBSET {"caller", "middle", "last"}
    /\ outcome \in {"value", "error", "cancelled"}
    /\ caller = "running" /\ middle = "idle" /\ last = "idle"
    /\ tracked = {} /\ owner = "unset"
    /\ promise = "pending" /\ result = "pending"

FirstCall ==
    /\ caller = "running"
    /\ owner' = IF "caller" \in suspended /\ Break # "share" THEN "separate" ELSE "caller"
    /\ caller' = "handed" /\ middle' = IF scopes = 0 THEN "running" ELSE "entering"
    /\ tracked' = suspended \cap {"middle"}
    /\ UNCHANGED <<suspended, outcome, last, promise, result>>

LeaveCaller ==
    /\ caller = "handed"
    /\ caller' = IF owner = "separate" THEN "awaiting"
                 ELSE IF "caller" \in suspended /\ result = "pending" THEN "retained"
                 ELSE "done"
    /\ UNCHANGED <<suspended, outcome, owner, middle, last, tracked, promise, result>>

EnterScope ==
    /\ middle = "entering"
    /\ depth' = depth + 1 /\ remaining' = remaining + 1
    /\ middle' = IF remaining' = scopes THEN "running" ELSE "entering"
    /\ UNCHANGED <<suspended, outcome, owner, caller, last, tracked, promise, result>>

MustAwait == (builder = "derived" /\ Break # "derived") \/ (depth > 0 /\ Break # "scope")

AwaitCallee ==
    /\ MustAwait
    /\ middle = "running"
    /\ middle' = "awaiting" /\ last' = "running"
    /\ tracked' = IF "last" \in suspended THEN tracked \cup {"middle"} ELSE tracked
    /\ UNCHANGED <<suspended, outcome, owner, caller, promise, result>>

ExitScope ==
    /\ middle = "awaiting" /\ last = "publishing" /\ remaining > 0
    /\ remaining' = remaining - 1
    /\ depth' = CASE Break = "leak" -> depth
                  [] Break = "double" -> depth - 2
                  [] OTHER -> depth - 1
    /\ middle' \in {"disposing", "awaiting"}
    /\ tracked' = IF middle' = "disposing" THEN tracked \cup {"middle"} ELSE tracked
    /\ UNCHANGED <<suspended, outcome, owner, caller, last, promise, result>>

ResumeDisposal ==
    /\ middle = "disposing" /\ middle' = "awaiting"
    /\ depth' = IF Break = "resume" THEN depth - 1 ELSE depth
    /\ UNCHANGED <<suspended, outcome, owner, caller, last, tracked, promise, result, remaining>>

RunCleanup ==
    /\ remaining = 0
    /\ middle = "awaiting" /\ last = "publishing"
    /\ middle' = "cleaned"
    /\ tracked' = IF "middle" \notin suspended /\
                     ((Break = "await" /\ "last" \in suspended) \/
                      (Break = "dispose" /\ "last" \notin suspended))
                  THEN tracked ELSE tracked \ {"middle"}
    /\ UNCHANGED <<suspended, outcome, owner, caller, last, promise, result>>

HandOver ==
    /\ ~MustAwait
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
    /\ middle \notin {"awaiting", "disposing"}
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
    /\ UNCHANGED <<builder, scopes>>
    /\ \/ EnterScope \/ ExitScope \/ ResumeDisposal
       \/ /\ UNCHANGED <<depth, remaining>>
          /\ \/ FirstCall \/ LeaveCaller \/ HandOver \/ LeaveMiddle
             \/ AwaitCallee \/ RunCleanup \/ FinishPrivate \/ Publish
             \/ ResumeCaller \/ (Done /\ UNCHANGED vars)
ScopeBalance == /\ depth = remaining
                /\ (middle = "cleaned" /\ builder = "builtIn" => ~MustAwait)
Spec == Init /\ [][Next]_vars
CallerReleased == ~(caller = "retained" /\ result # "pending")
PrivateReleased ==
    /\ (middle \in {"done", "cleaned"} => "middle" \notin tracked)
    /\ (last \in {"publishing", "done"} => "last" \notin tracked)
CleanupBeforeResult == (builder = "derived" \/ scopes > 0) /\ promise # "pending" => middle = "cleaned"
OnlyLast == (promise # "pending" => last = "done")
            /\ (result # "pending" => promise = outcome /\ result = outcome)
            /\ (Done => result = outcome)
==================================================================
