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

\ FILE     extra/rp_common/diagnostics/usb_ncm_frame_echo.fs
\ VERSION  V02  2026-12-10
\
\ grep VERSION for the copy on disk, ncm-echo-version on the console for
\ the copy loaded.
\
\ Frame-layer timing echo: every received Ethernet frame of the IEEE local
\ experimental ethertype $88B5 goes back with the addresses swapped and the
\ payload untouched. No IP stack is involved, so what the host measures is
\ the class driver and this handler and nothing else. The measuring tool is
\ eth_timing_host.py from lib_pico_usb_NCM_N2 (examples/ncm_raw), the same
\ tool and protocol the C baseline was measured with.
\
\ Load on a fresh boot with the net stack NOT loaded, then:
\
\   ncm-echo::ncm-echo-start
\
\ and run the host tool. ncm-echo-start takes the class driver's receive
\ path for itself, so an IP stack loaded on top of the same boot stops
\ receiving: reboot to get it back. ncm-echo-status prints the counters;
\ ncm-status reports the class driver underneath as usual.
\
\ The console costs bus time while a terminal holds it open, because the
\ host polls the CDC endpoints. For the quiet figure, start the echo, close
\ the terminal, run the host tool, then reattach for the counters. A run
\ with the terminal open is the figure comparable with iperf runs, which
\ are typed into the same console.
\
\ Sending applies back pressure rather than dropping: one block is in
\ flight at a time, so when the next frame arrives before the last reply
\ has gone, this handler waits on the class driver's task and the host is
\ NAKed meanwhile. A reply is dropped only if the link goes down under it.

begin-module ncm-echo

  usb-class-ncm import

  begin-module ncm-echo-internal

    \ Ethernet header layout
    0 constant eth-destination
    6 constant eth-source
    12 constant eth-type
    14 constant eth-header-length

    \ The device's own MAC differs from the advertised one in the last
    \ octet, after the convention of usb_ncm_frame.fs; see the note there
    5 constant device-mac-last-octet
    $01 constant device-mac-last-octet-xor

    \ The reply is built here: the received frame is read-only and lives
    \ in the driver's receive block
    ncm-max-segment-size buffer: echo-buffer

    variable echo-frames        \ echoed
    variable echo-waits         \ echoes that had to wait for the endpoint
    variable echo-drops         \ replies lost to the link going down
    variable echo-others        \ frames of other ethertypes, left alone
    variable echo-shorts        \ too short to carry an Ethernet header

    : echo-type? ( addr -- echo? )
      dup eth-type + c@ $88 = swap eth-type + 1+ c@ $B5 = and
    ;

    \ The reply: the frame as it came, going back to whoever sent it,
    \ from the device's own address
    : build-reply { addr bytes -- }
      addr echo-buffer bytes move
      addr eth-source + echo-buffer eth-destination + 6 move
      ncm-mac-addr echo-buffer eth-source + 6 move
      echo-buffer eth-source + device-mac-last-octet + dup c@
      device-mac-last-octet-xor xor swap c!
    ;

    \ True when sent or given up, false to try again
    : offer-reply { bytes -- done? }
      echo-buffer bytes ncm-send-frame if
        1 echo-frames +! true
      else
        ncm-link-up? not dup if 1 echo-drops +! then
      then
    ;

    \ Back pressure: wait for the endpoint rather than drop. This runs on
    \ the class driver's task; the completion that frees the endpoint
    \ comes from the USB interrupt, so waiting here cannot deadlock, and
    \ the host is NAKed for further frames meanwhile.
    : send-reply { bytes -- }
      bytes offer-reply not if
        1 echo-waits +!
        begin pause bytes offer-reply until
      then
    ;

    : handle-frame { addr bytes -- }
      bytes eth-header-length < if
        1 echo-shorts +!
      else
        addr echo-type? if
          addr bytes build-reply
          bytes send-reply
        else
          1 echo-others +!
        then
      then
    ;

  end-module> import

  : ncm-echo-version ( -- )
    ." usb_ncm_frame_echo V02 2026-12-10" cr
  ;

  : ncm-echo-status ( -- )
    ." echoed        " echo-frames @ . cr
    ." waited        " echo-waits @ . cr
    ." dropped       " echo-drops @ . cr
    ." other types   " echo-others @ . cr
    ." short frames  " echo-shorts @ . cr
    ." link up:      " ncm-link-up? if ." yes" else ." no" then cr
  ;

  : ncm-echo-start ( -- )
    0 echo-frames !
    0 echo-waits !
    0 echo-drops !
    0 echo-others !
    0 echo-shorts !
    ['] handle-frame ncm-frame-handler!
    ncm-echo-version
  ;

  : ncm-echo-stop ( -- )
    0 ncm-frame-handler!
  ;

end-module
