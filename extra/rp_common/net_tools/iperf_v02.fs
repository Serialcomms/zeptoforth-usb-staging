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

\ FILE     extra/rp_common/net_tools/iperf_v02.fs
\ VERSION  V03  2026-12-07
\
\ grep VERSION for the copy on disk, iperf-v02::iperf-version on the console
\ for the copy loaded.

\ The device half of an iperf2 TCP test.  The V02 in the name is this
\ file's version, not the protocol's: it speaks iperf2.
\
\ What changed.  Transmit waits for the connection to come up before it
\ sends.  allocate-tcp-connect-ipv4-endpoint returns once the endpoint
\ exists and the SYN has gone out, not once the peer has answered, so
\ V01 wrote its header to an endpoint still in TCP_SYN_SENT.  The
\ connection is also closed on every path out, including the ones that
\ fail, because endpoints are a small fixed pool and a refused attempt
\ that keeps one is a leak.
\
\ Only one end of an iperf test needs to measure anything, so this is not a
\ port of iperf: it moves bytes and lets the host's iperf do the timing and
\ the reporting.  An iperf2 TCP test is a 24 byte header from the client
\ followed by raw bytes, which is all that is implemented here.
\
\ iperf2, not iperf3.  iperf3 runs a JSON control protocol on a second
\ connection with a state machine behind it; that would be a port.  On
\ Debian and Ubuntu iperf2 is the "iperf" package, separate from "iperf3".
\
\ Transmit, which is the device sending.  On the host:
\
\   iperf -s
\
\ then on the device, with the host's address and a duration in seconds:
\
\   net-misc import
\   10 42 0 1 make-ipv4-addr 10 usb-ncm-net::my-interface @ iperf-v02::iperf-tx
\
\ make-ipv4-addr is in net-misc, which the console does not import by
\ default; qualify it as net-misc::make-ipv4-addr instead if preferred.
\
\ Receive, which is the device receiving.  On the device:
\
\   usb-ncm-net::my-interface @ iperf-v02::iperf-rx
\
\ then on the host:
\
\   iperf -c 10.42.0.124 -t 10
\
\ Quote the host's report, not the line this prints.  The host is a real
\ iperf and knows what it measured; the figures here are a sanity check
\ that the two ends agree about roughly how much moved.
\
\ Unlike the HTTP server this touches no filesystem, so it measures the
\ network path on its own.
\
\ Two things to know before running it.
\
\ This waits on its own endpoint, so it needs the interface brought up
\ without the endpoint handler, which is what init-usb-ncm-net does and
\ what the HTTP server needs as well.  On an interface started with
\ init-usb-ncm-net-with-handler the endpoint process dequeues the endpoint
\ first and the wait here never returns.
\
\ Endpoints are a fixed pool, and the file server holds one per task.  Run
\ this on a link that is up but with no file server started, or there may
\ be none left to allocate and iperf-rx will say it could not listen.

begin-module iperf-v02

  oo import
  usb-ncm-frame import
  net-misc import
  net-consts import
  net import
  net-ipv4 import
  systick import
  task import

  begin-module iperf-v02-internal

    \ The port iperf2 uses unless told otherwise
    5001 constant iperf-port

    \ How long to wait for the host to answer a connection attempt, in
    \ tenths of a millisecond.  Without a bound a host that is not
    \ listening takes the console with it.
    50000 constant connect-timeout

    \ The port the device calls out from.  Any unused one will do; this is
    \ fixed rather than chosen so that a capture is easy to filter.
    5555 constant iperf-src-port

    \ How much is written per send.  Worth varying: if the cost of a
    \ transfer tracks segments rather than bytes, doubling this halves the
    \ number of writes without changing the time.
    4096 constant iperf-buffer-size

    \ flags, numThreads, mPort, bufferlen, mWinBand and mAmount, each a
    \ 32 bit word in network byte order
    6 cells constant iperf-header-size

    iperf-buffer-size buffer: iperf-buffer
    iperf-header-size buffer: iperf-header

    \ systick-counter counts tenths of a millisecond
    : seconds>ticks ( seconds -- ticks ) 10000 * ;

    : ticks>ms ( ticks -- ms ) 10 / ;

    \ Store a cell big endian, which is how the header is read
    : be! { x addr -- }
      x 24 rshift $FF and addr     c!
      x 16 rshift $FF and addr 1 + c!
      x  8 rshift $FF and addr 2 + c!
      x            $FF and addr 3 + c!
    ;

    \ The header the server reads from the front of the stream.
    \
    \ flags is zero, and has to be.  The server applies client settings
    \ only when one of HEADER_VERSION1, HEADER_VERSION2 or HEADER_EXTEND is
    \ set, and HEADER_VERSION1 without RUN_NOW asks it for a tradeoff test:
    \ it would connect back to the device afterwards and the measurement
    \ would not be one way.  Zero asks for nothing and leaves it a plain
    \ one way test.
    \
    \ The server still warns that it could not set IP_TOS to a value taken
    \ from this stream, which is a value out of the fill pattern below, so
    \ it reads a few bytes past this header.  Harmless: both ends agree on
    \ the byte count to within the rounding of what the server prints, and
    \ the same header goes out on every run, so runs stay comparable.  Why
    \ it reads them with no flag set is not established.
    \
    \ mAmount is negative for a duration, in hundredths of a second, and
    \ positive for a byte count; the device stops on its own clock, so this
    \ only tells the server what to expect.
    : build-header { seconds -- }
      0                 iperf-header 0 cells + be!
      1                 iperf-header 1 cells + be!
      iperf-port        iperf-header 2 cells + be!
      iperf-buffer-size iperf-header 3 cells + be!
      0                 iperf-header 4 cells + be!
      seconds 100 * negate
                        iperf-header 5 cells + be!
    ;

    \ Something recognisable in a capture, rather than all one byte
    : fill-buffer ( -- )
      iperf-buffer-size 0 ?do
        [char] A i 26 mod + iperf-buffer i + c!
      loop
    ;

    \ Kilobytes a second.  Bytes per millisecond is the same number, which
    \ is how this is worked out: multiplying bytes up first would overflow
    \ a cell on a long run.
    : .rate { bytes ticks -- }
      bytes . ." bytes in "
      ticks ticks>ms dup . ." ms"
      ?dup if ." , " bytes swap / . ." KB/s" then
      cr
    ;

    \ Write until the time is up, returning what was written.  Each send
    \ waits for the data to be taken, so this paces itself.
    \
    \ Every local is declared at the head of the word.  A declaration
    \ inside a loop or inside one arm of a conditional leaves the frame
    \ laid out differently along different paths, and the word faults on
    \ the way out.
    : stream-out ( endpoint intf ticks -- bytes elapsed )
      0 0 { endpoint intf ticks start sent }
      systick-counter to start
      begin
        iperf-buffer iperf-buffer-size endpoint intf send-tcp-endpoint
        iperf-buffer-size +to sent
        systick-counter start - ticks >=
      until
      sent systick-counter start -
    ;

    \ Can this connection still deliver more data?
    \
    \ A listening endpoint wakes in TCP_SYN_RECEIVED on its way to
    \ TCP_ESTABLISHED, with nothing yet to read, so a loop that stops as
    \ soon as the state is not TCP_ESTABLISHED quits during the handshake
    \ and consumes nothing at all.  The receive window then fills and never
    \ reopens, which looks like a stalled transfer rather than a loop that
    \ has already finished.
    : receiving? ( state -- receiving? )
      dup TCP_SYN_RECEIVED = swap TCP_ESTABLISHED = or
    ;

    \ Read and discard until the peer closes, returning what arrived.  The
    \ clock starts on the first byte rather than on the accept, so that
    \ waiting for the host to be run does not count as transfer time.
    : stream-in ( endpoint intf -- bytes elapsed )
      0 0 0 0 { endpoint intf received start addr bytes }
      begin
        endpoint intf wait-ready-endpoint
        endpoint endpoint-rx-data@ to bytes to addr
        bytes 0> if
          start 0= if
            systick-counter to start
            \ MEASUREMENT: start the stage totals at the first byte, so
            \ the wait for the host to be started cannot be counted as
            \ frame processing.  A first run put 24 s of waiting into the
            \ last stage of a 10 s transfer.
            usb-ncm-stage-clear
          then
          bytes +to received
        then
        \ Every wake must be acknowledged, not only one that brought data.
        \ wait-ready-endpoint blocks on endpoint-queue-sema, and
        \ put-ready-endpoint gives that semaphore only when the endpoint
        \ was not already pending.  endpoint-done is what clears pending,
        \ so skipping it on a wake with nothing to read - the handshake,
        \ for one - leaves the endpoint pending for good and no later
        \ arrival ever wakes the waiter again.
        endpoint intf endpoint-done
        endpoint endpoint-tcp-state@ receiving? not
      until
      received
      start 0= if 0 else systick-counter start - then
    ;

    \ Is a connection the device opened now usable?
    \
    \ TCP_CLOSE_WAIT counts: the peer has sent a FIN but this end can
    \ still write, and a host that connects and closes at once can be
    \ seen in that state before it is ever seen established.
    : connected? ( state -- connected? )
      dup TCP_ESTABLISHED = swap TCP_CLOSE_WAIT = or
    ;

    \ Wait once for the connection to do something, bounded.  True means
    \ the wait timed out; anything else raised is passed on.
    \
    \ The timeout is set around the wait and put back afterwards rather
    \ than through with-timeout, because a quotation does not see the
    \ locals of the word it is written in and the endpoint would have to
    \ be pushed into it and declared again.
    : wait-connect-once ( endpoint intf -- timed-out? )
      0 0 { endpoint intf old-timeout exception }
      timeout @ to old-timeout
      connect-timeout timeout !
      endpoint intf ['] wait-ready-endpoint try to exception
      exception if 2drop then
      old-timeout timeout !
      exception ?dup if
        dup ['] x-timed-out = if drop true else ?raise false then
      else
        false
      then
    ;

    \ Wait for a connection the device opened to come up, saying whether
    \ it did.
    \
    \ Every wake is acknowledged with endpoint-done, the established one
    \ included.  wait-ready-endpoint blocks on endpoint-queue-sema and
    \ put-ready-endpoint gives that semaphore only when the endpoint was
    \ not already pending; endpoint-done is what clears pending.  An
    \ unacknowledged wake is therefore the last one that ever arrives, and
    \ send-tcp-endpoint waits on the same endpoint afterwards.
    : connect-established? ( endpoint intf -- up? )
      0 0 0 { endpoint intf state done? up? }
      begin
        endpoint intf wait-connect-once if
          ." no answer from the host" cr
          true to done?
        else
          endpoint endpoint-tcp-state@ to state
          endpoint intf endpoint-done
          state connected? if
            true to up?  true to done?
          else
            state TCP_CLOSED = if
              ." connection refused" cr
              true to done?
            then
          then
        then
        done?
      until
      up?
    ;

    \ Send the header, then the stream
    : run-client { endpoint intf seconds -- }
      seconds build-header
      iperf-header iperf-header-size endpoint intf send-tcp-endpoint
      endpoint intf seconds seconds>ticks stream-out
      ." transmitted " .rate
    ;

  end-module> import

  \ Which copy of this file is loaded
  : iperf-version ( -- )
    ." iperf_v02 V03 2026-12-07" cr
  ;

  \ Send to an iperf server on the host for this many seconds.  Start
  \ "iperf -s" on the host first.
  : iperf-tx ( host-addr seconds intf -- )
    0 0 { host-addr seconds intf endpoint allocated? }
    intf 0= if ." no interface: bring the link up first" cr exit then
    fill-buffer
    iperf-src-port host-addr iperf-port intf
    allocate-tcp-connect-ipv4-endpoint to allocated? to endpoint
    allocated? 0= if ." no free endpoint" cr exit then
    endpoint intf connect-established? if
      endpoint intf seconds run-client
    then
    \ closed on the way out whether or not it came up
    endpoint intf close-tcp-endpoint
  ;

  \ As iperf-rx, but reporting what the loop sees on each pass and
  \ stopping after a fixed number of them.  A capture showing the receive
  \ window shrink to zero and stay there says the data is arriving and not
  \ being consumed, which can be the wait never returning, the read
  \ reporting nothing, or the consume not retiring anything.  This tells
  \ the three apart, and it cannot block indefinitely.
  : iperf-rx-debug ( intf -- )
    0 0 0 0 0 0 { intf endpoint allocated? passes state bytes addr }
    intf 0= if
      ." no interface: bring the link up first" cr
    else
      iperf-port intf allocate-tcp-listen-endpoint to allocated? to endpoint
      allocated? if
        ." waiting for a client on port " iperf-port . cr
        begin
          endpoint intf wait-ready-endpoint
          endpoint endpoint-tcp-state@ to state
          endpoint endpoint-rx-data@ to bytes to addr
          ." pass " passes .
          ." state " state .
          ." bytes " bytes . cr
          endpoint intf endpoint-done
          1 +to passes
          state receiving? not passes 20 >= or
        until
        endpoint intf close-tcp-endpoint
        ." stopped after " passes . ." passes" cr
      else
        ." could not listen on port " iperf-port . cr
      then
    then
  ;

  \ Accept one connection from an iperf client on the host and discard
  \ what it sends.  Run "iperf -c <device> -t 10" on the host once this is
  \ waiting.
  : iperf-rx ( intf -- )
    0 0 0 0 { intf endpoint allocated? bytes elapsed }
    intf 0= if ." no interface: bring the link up first" cr exit then
    iperf-port intf allocate-tcp-listen-endpoint to allocated? to endpoint
    allocated? if
      ." waiting for a client on port " iperf-port . cr
      endpoint intf stream-in to elapsed to bytes
      ." received " bytes elapsed .rate
      endpoint intf close-tcp-endpoint
    else
      ." could not listen on port " iperf-port . cr
    then
  ;

end-module
