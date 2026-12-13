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

\ FILE     extra/rp_common/diagnostics/frame_process_diag.fs
\ VERSION  V01  2026-12-10
\
\ Display the frame-process task's data stack probes (DIAG frame-depth
\ and DIAG frame-leak in extra/rp_common/net/frame_process.fs).  The
\ probes are compiled only when net-config::frame-process-probe? is true;
\ set it in extra/rp_common/net/net_config.fs before loading the net
\ layer.
\
\ The frame-process loop never recovers data stack depth, so a word on
\ the receive or refresh path that leaves a cell fills the stack one cell
\ at a time until it runs into the task's own task structure.  With the
\ probes in, that shows as a depth that climbs and never returns, and the
\ frame that caused the latest change is kept.
\
\   frame-process-diag::frame-leak-diag
\
\ Byte $2F of a dumped TCP frame is its flags: $02 SYN, $10 ACK, $11
\ FIN+ACK, $04 RST.

begin-module frame-process-diag

  net-config import
  frame-process import

  frame-process-probe? [if]

    \ Display the depth and leak probes
    : frame-leak-diag ( -- )
      cr ." depth now/max:  "
      frame-process-depth @ . frame-process-max-depth @ .
      cr ." frame cells:    " frame-leak-cells @ .
      cr ." frames leaking: " frame-leak-count @ .
      cr ." refresh cells:  " refresh-leak-cells @ .
      frame-leak-count @ if
        cr ." latest leaking frame:"
        leak-frame dup leak-frame-size + dump
      then
    ;

  [else]

    \ Say why there is nothing to display
    : frame-leak-diag ( -- )
      cr ." net-config::frame-process-probe? is false: no probes compiled"
    ;

  [then]

end-module
