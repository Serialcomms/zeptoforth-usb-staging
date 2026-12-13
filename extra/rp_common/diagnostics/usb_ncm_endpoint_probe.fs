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

\ Endpoint diagnostics for the NCM link.
\
\ zeptoIP has net-config::max-endpoints endpoints for the whole interface
\ and no way to see what holds them.  A listen that fails is silent:
\ net-http's init-http-state stores a null endpoint and carries on, so a
\ server can report itself started while nothing is listening, and an
\ arriving SYN is answered with a RST.
\
\ Load this after the net layer, and bring the interface up with
\ init-dhcp-ipv4 or init-static-ipv4 before calling anything here: until
\ then my-interface holds whatever SRAM powered up as.  Nothing in this
\ file asks to be compiled to flash, so it follows whatever state the
\ loader left and is normally in RAM, which means reloading it after every
\ reboot.
\
\ The usual order, before anything is served:
\
\   usb-ncm-net::init-dhcp-ipv4
\   usb-ncm-probe::learn-endpoints        \ while they are all still free
\   usb-ncm-probe::dump-endpoints         \ all closed
\   usb-ncm-http::start-http-server
\   usb-ncm-probe::dump-endpoints         \ expect seven listening on 80
\
\ free-endpoints says how many are available, taking them and giving them
\ straight back, so it can be run at any point.
\
\ probe-listen tests the accept path on its own, with no server task.  It
\ leaves the endpoint listening, so a host connection to that port should
\ complete its handshake and then sit idle, there being nothing to serve
\ a response:
\
\   80 usb-ncm-probe::probe-listen

begin-module usb-ncm-probe

  net import
  net-misc import
  net-consts import
  net-config import
  usb-ncm-net import

  begin-module usb-ncm-probe-internal

    \ Where probe ports start, clear of anything likely to be served
    9100 constant probe-base-port

    \ The endpoints the probe is currently holding
    max-endpoints cells buffer: held-endpoints

    \ How many of them it is holding
    variable held-count

    \ The endpoint addresses, once learned.  They are fixed slots inside
    \ the interface, so an address stays valid after the endpoint is given
    \ back and taken by something else.
    max-endpoints cells buffer: known-endpoints

    \ How many addresses have been learned
    variable known-count

  end-module> import

  \ Both counts live in RAM, which nothing clears on a warm reboot
  0 held-count !
  0 known-count !

  \ Raised when the probe is run before the interface exists.  my-interface
  \ then holds whatever SRAM powered up as, and calling a method on it
  \ faults rather than failing.
  : x-usb-ncm-net-not-up ( -- )
    ." USB NCM network not up; run init-dhcp-ipv4 or init-static-ipv4 first"
    cr
  ;

  \ Raised when the endpoint addresses are not known yet
  : x-endpoints-not-learned ( -- )
    ." endpoint addresses not known; run learn-endpoints first" cr
  ;

  \ Refuse to touch the interface until it has been built
  : check-net-up ( -- ) net-up? @ not triggers x-usb-ncm-net-not-up ;

  \ Take every listen endpoint that is free
  : take-free-endpoints ( -- )
    0 held-count !
    max-endpoints 0 ?do
      probe-base-port i + my-interface @ allocate-tcp-listen-endpoint if
        held-endpoints held-count @ cells + !
        1 held-count +!
      else
        drop
      then
    loop
  ;

  \ Give back every endpoint the probe took
  : release-held-endpoints ( -- )
    held-count @ 0 ?do
      held-endpoints i cells + @ my-interface @ close-tcp-endpoint
    loop
    0 held-count !
  ;

  \ Report how many listen endpoints are free, leaving the pool as found
  : free-endpoints ( -- )
    check-net-up
    take-free-endpoints
    held-count @ { free }
    release-held-endpoints
    cr ." free listen endpoints: " free .
    ." of " max-endpoints . cr
  ;

  \ Record the addresses the probe is currently holding
  : record-held-endpoints ( -- )
    held-count @ 0 ?do
      held-endpoints i cells + @ known-endpoints i cells + !
    loop
    held-count @ known-count !
  ;

  \ Learn where the interface's endpoints are, by taking them all and
  \ giving them straight back.  Run this while they are all still free,
  \ before starting any server; the addresses stay valid afterwards.
  : learn-endpoints ( -- )
    check-net-up
    take-free-endpoints
    record-held-endpoints
    release-held-endpoints
    cr ." learned " known-count @ . ." of " max-endpoints . ." endpoints" cr
  ;

  \ Report one endpoint.  try-ipv4-accept-endpoint takes a SYN only when
  \ the state is TCP_LISTEN or TCP_SYN_RECEIVED and the port matches, so
  \ those two fields are what decide whether a server is reachable.
  : print-endpoint { index -- }
    known-endpoints index cells + @ { endpoint }
    ." endpoint " index .
    ." at " endpoint .
    ." state " endpoint endpoint-tcp-state@ .
    ." port " endpoint endpoint-local-port@ .
    cr
  ;

  \ Name the states worth recognising in the dump
  : print-state-key ( -- )
    ." states: " TCP_CLOSED . ." closed  "
    TCP_LISTEN . ." listen  "
    TCP_SYN_RECEIVED . ." syn-received  "
    TCP_ESTABLISHED . ." established" cr
  ;

  \ Report every endpoint whose address has been learned
  : dump-endpoints ( -- )
    check-net-up
    known-count @ 0= triggers x-endpoints-not-learned
    cr
    known-count @ 0 ?do i print-endpoint loop
    print-state-key
  ;

  \ Listen on a port and leave it listening
  : probe-listen { port -- }
    check-net-up
    port my-interface @ allocate-tcp-listen-endpoint if
      cr ." listening on port " port .
      ." endpoint " dup .
      ." state " endpoint-tcp-state@ .
      ." (TCP_LISTEN is " TCP_LISTEN . ." )" cr
    else
      drop
      cr ." could not allocate a listen endpoint" cr
    then
  ;

end-module
