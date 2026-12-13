\ Copyright (c) 2026 Serialcomms (GitHub)
\
\ Permission is hereby granted, free of charge, to any person obtaining a copy
\ of this software and associated documentation files (the "Software"), to deal
\ in the Software without restriction, including without limitation the rights
\ to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
\ copies of the Software, and to permit persons to whom the Software is
\ furnished to do so, subject to the following conditions:
\
\ The above copyright notice and this permission notice shall be included in
\ all copies or substantial portions of the Software.
\
\ THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
\ IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
\ FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
\ AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
\ LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
\ OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
\ SOFTWARE.

\ FILE     test/common/lock_timeout_test.fs
\ VERSION  V02  2026-12-13
\
\ Demonstrates what claim-lock does when a claim times out, with the
\ kernel's claim-lock and with a copy of the claim-lock in upstream
\ zeptoforth at 3feca158, before the fix in 86f3dca5, side by side on
\ one board.  Needs only the
\ task, slock and lock modules, so any full build will run it.  Load to
\ RAM and run:
\
\   lock-timeout-test::run-all
\
\ What is tested.  A task that claims a held lock under a timeout, and
\ times out, must leave the lock as it found it: held by its holder.
\ The claim-lock at 3feca158 instead runs
\
\   current-task lock next-lock-hold
\
\ in that case, which writes the waiter into lock-holder-task and puts
\ the lock on the waiter's held-locks chain, and then raises x-timed-out.
\ The holder's release-lock then fails its ownership check.
\
\ run-case does exactly that with three tasks' worth of state and nothing
\ timing-dependent: a holder takes the lock and keeps it; a waiter claims
\ it with a 100 ms timeout; the lock's holder field is read; the holder
\ releases.  Expected with a correct claim-lock:
\
\   waiter's claim:           raised x-timed-out
\   holder field afterwards:  the holder task          PASS
\   holder's release-lock:    succeeded                PASS
\
\ and with the one at 3feca158:
\
\   waiter's claim:           raised x-timed-out
\   holder field afterwards:  the WAITER task          FAIL
\   holder's release-lock:    raised x-not-currently-owned   FAIL
\
\ run-stress shows the consequence under load: two tasks take the lock in
\ turn, one with a timeout shorter than the other's hold.  A flag set
\ inside the critical section counts entries made while another task was
\ inside.  With a correct claim-lock that count and the count of failed
\ releases are zero.  With upstream's, the waiter that timed out is
\ recorded as holder, so its next claim nests and walks straight in.
\
\ In both, the waiting task holds a second lock of its own throughout.
\ That is deliberate.  next-lock-hold begins with restore-priority, which
\ searches the task's held-locks chain for a lock that is not on it; with
\ an empty chain it starts from address 0 and follows whatever it reads
\ there.  run-case-bare is the same test without the second lock, kept
\ apart because it may fault.  That applies to the claim-lock of 86f3dca5
\ as well: its timeout path no longer calls next-lock-hold, but still
\ calls restore-priority for the lock that was never held.  To try it:
\
\   ' lock::claim-lock lock-timeout-test::run-case-bare
\
\ Not demonstrated: the other arm of the timeout path, where release-lock
\ grants the lock in the same instant the scheduler marks the waiter
\ timed out.  It needs two cores and a window a few instructions wide.

begin-module lock-timeout-test

  task import
  slock import
  lock import
  lock-internal import

  \ The claim-lock of upstream zeptoforth at 3feca158, verbatim
  : upstream-claim-lock ( lock -- )
    [: { lock }
      lock lock-holder-task @ current-task <> if
        current-task prepare-block
        lock lock-holder-task @ if
          init-lock-wait { wait }
          wait lock add-lock-wait
          current-task lock set-wait-priority
          lock lock-slock release-slock-block
          lock lock-slock claim-slock
          current-task check-timeout if
            wait lock remove-lock-wait if
              current-task lock next-lock-hold
              wait lock-wait-orig-here @ ram-here!
              ['] x-timed-out ?raise
            else
              lock lock-first-wait @ ?dup if { wait }
                wait lock-wait-task @ { task }
                wait lock remove-lock-wait if
                  task lock next-lock-hold
                  task ready
                then
              else
                lock clear-lock-hold
              then
            then
          then
          wait lock-wait-orig-here @ ram-here!
        else
          current-task save-priority
          current-task lock register-holder
        then
      else
        1 lock lock-nest-level +!
      then
    ;] over lock-slock with-slock
  ;

  \ The claim-lock under test
  variable claim-xt

  \ The lock under test, and the locks the waiting tasks hold meanwhile
  lock-size buffer: test-lock
  lock-size buffer: other-lock-a
  lock-size buffer: other-lock-b

  \ How long the waiter in run-case waits, in ticks of 100 microseconds
  1000 constant wait-ticks

  \ How long the test itself waits for a task before giving up, in ms
  5000 constant give-up-ms

  \ Wait for a flag to be set; false if it was not set in time
  : wait-for { flag-addr -- set? }
    give-up-ms 0 ?do
      flag-addr @ if true unloop exit then
      1 ms
    loop
    flag-addr @
  ;

  \ Display an exception caught by try, or that there was none
  : exception. ( exception -- )
    dup 0= if drop ." succeeded" exit then
    dup ['] x-timed-out = if drop ." raised x-timed-out" exit then
    dup ['] x-not-currently-owned = if
      drop ." raised x-not-currently-owned" exit
    then
    ." raised another exception: " execute
  ;

  \ ---- run-case ----

  variable holder-task
  variable waiter-task
  variable hold-other?
  variable holder-in?
  variable release?
  variable holder-exception
  variable holder-done?
  variable waiter-exception
  variable waiter-done?
  variable holder-seen

  \ Take the lock, keep it until told, release it and record how that went
  : do-holder ( -- )
    no-timeout timeout !
    test-lock claim-xt @ execute
    true holder-in? !
    begin release? @ not while 1 ms repeat
    test-lock ['] release-lock try
    dup if nip then
    holder-exception !
    true holder-done? !
  ;

  \ Claim the held lock under a timeout, and record how that went and who
  \ the lock says holds it afterwards
  : do-waiter ( -- )
    no-timeout timeout !
    hold-other? @ if other-lock-a claim-lock then
    wait-ticks timeout !
    test-lock claim-xt @ try
    dup if nip then
    waiter-exception !
    no-timeout timeout !
    test-lock lock-holder-task @ holder-seen !
    hold-other? @ if
      other-lock-a ['] release-lock try if drop then
    then
    true waiter-done? !
  ;

  \ Display the result of a case
  : report-case ( -- )
    cr ."   holder task " holder-task @ h.8
    ."   waiter task " waiter-task @ h.8
    cr ."   waiter's claim:           " waiter-exception @ exception.
    cr ."   holder field afterwards:  " holder-seen @ h.8
    holder-seen @ holder-task @ = if
      ."  the holder task   PASS"
    else
      holder-seen @ waiter-task @ = if
        ."  the WAITER task   FAIL"
      else
        ."  neither task   FAIL"
      then
    then
    cr ."   holder's release-lock:    " holder-exception @ exception.
    holder-exception @ 0= if ."    PASS" else ."    FAIL" then
  ;

  \ Run one case with the claim-lock in claim-xt
  : do-case ( hold-other? -- )
    hold-other? !
    test-lock init-lock
    other-lock-a init-lock
    false holder-in? ! false release? !
    0 holder-exception ! false holder-done? !
    0 waiter-exception ! false waiter-done? !
    0 holder-seen !
    0 ['] do-holder 512 256 512 spawn dup holder-task ! run
    holder-in? wait-for not if
      cr ."   the holder never took the lock" holder-task @ kill exit
    then
    0 ['] do-waiter 512 256 512 spawn dup waiter-task ! run
    waiter-done? wait-for not if
      cr ."   the waiter did not finish"
      waiter-task @ kill holder-task @ kill exit
    then
    true release? !
    holder-done? wait-for not if
      cr ."   the holder did not finish" holder-task @ kill exit
    then
    report-case
  ;

  \ A claim that times out, by a task holding another lock
  : run-case ( claim-xt -- ) claim-xt ! true do-case ;

  \ The same by a task holding no other lock; may fault, see the head of
  \ this file
  : run-case-bare ( claim-xt -- ) claim-xt ! false do-case ;

  \ ---- run-stress ----

  100 constant iterations
  3 constant hold-ms

  variable in-section?
  variable entries
  variable violations
  variable timeouts
  variable not-owned
  variable others
  variable workers-done
  variable worker-a
  variable worker-b
  variable all-done?

  \ The critical section: note an entry made while another task is inside
  : section ( -- )
    in-section? @ if 1 violations +! then
    true in-section? !
    1 entries +!
    hold-ms ms
    false in-section? !
  ;

  \ with-lock, using the claim-lock under test
  : with-claim { xt the-lock -- }
    the-lock claim-xt @ execute
    xt try
    the-lock release-lock
    ?raise
  ;

  \ Enter the section repeatedly under a timeout, holding another lock
  \ throughout, and count how each attempt ended
  : do-worker { own-lock ticks -- }
    no-timeout timeout !
    own-lock claim-lock
    iterations 0 ?do
      ticks timeout !
      ['] section test-lock ['] with-claim try
      no-timeout timeout !
      ?dup if
        nip nip
        dup ['] x-timed-out = if
          drop 1 timeouts +!
        else
          ['] x-not-currently-owned = if
            1 not-owned +!
          else
            1 others +!
          then
        then
      then
    loop
    own-lock ['] release-lock try if drop then
    1 workers-done +!
    workers-done @ 2 = if true all-done? ! then
  ;

  \ Two tasks take the lock in turn; the second gives up after 1 ms, which
  \ is less than the 3 ms the first holds it.  core is the core the second
  \ task runs on.
  : run-stress { xt core -- }
    xt claim-xt !
    test-lock init-lock other-lock-a init-lock other-lock-b init-lock
    false in-section? ! 0 entries ! 0 violations ! 0 timeouts !
    0 not-owned ! 0 others ! 0 workers-done ! false all-done? !
    other-lock-a 20000 2 ['] do-worker 512 256 512 spawn
    dup worker-a ! run
    other-lock-b 10 2 ['] do-worker 512 256 512 core spawn-on-core
    dup worker-b ! run
    60 0 ?do all-done? @ if leave then 500 ms loop
    all-done? @ not if
      cr ."   the tasks did not finish in 30 s and were killed"
      worker-a @ kill worker-b @ kill
    then
    cr ."   entries " entries @ .
    ."  timeouts " timeouts @ .
    ."  other exceptions " others @ .
    cr ."   failed releases (x-not-currently-owned): " not-owned @ .
    not-owned @ 0= if ."   PASS" else ."   FAIL" then
    cr ."   entries while another task was inside:   " violations @ .
    violations @ 0= if ."   PASS" else ."   FAIL" then
  ;

  \ ---- everything ----

  : run-all ( -- )
    cr ." lock_timeout_test V02 2026-12-13"
    cr ." 1. A claim that times out, kernel claim-lock:"
    ['] claim-lock run-case
    cr ." 2. The same, upstream claim-lock (3feca158):"
    ['] upstream-claim-lock run-case
    cr ." 3. Two tasks in turn, kernel claim-lock, one core:"
    ['] claim-lock 0 run-stress
    cr ." 4. The same, upstream claim-lock (3feca158):"
    ['] upstream-claim-lock 0 run-stress
    cr
  ;

end-module
