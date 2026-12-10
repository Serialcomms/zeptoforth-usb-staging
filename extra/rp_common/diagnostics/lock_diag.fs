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

\ FILE     extra/rp_common/diagnostics/lock_diag.fs
\ VERSION  V01  2026-12-10
\
\ Display the record release-lock makes when its ownership check fails
\ (DIAG lock-release in src/common/forth/lock.fs).  The exception's own
\ message, "lock not owned by current task", says neither which lock nor
\ who held it.
\
\   lock-diag::lock-release-diag
\
\ All three zero: no release has failed since boot.  A holder of zero: a
\ second release, or one after the lock was cleared.  A holder that is a
\ task in task::dump-tasks: the lock was released by a task other than
\ the one that claimed it.  Anything else: the lock structure, or the
\ pointer to it, has been overwritten.

begin-module lock-diag

  lock import

  \ Display the last failed release-lock ownership check
  : lock-release-diag ( -- )
    cr ." lock:     " released-unowned-lock @ h.8
    cr ." holder:   " released-unowned-holder @ h.8
    cr ." releaser: " released-unowned-releaser @ h.8 cr
  ;

end-module
