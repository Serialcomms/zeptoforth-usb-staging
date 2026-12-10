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

\ FILE     extra/rp_common/diagnostics/ipv4_endpoints.fs
\ VERSION  V01  2026-12-10
\
\ List the state of every endpoint of an IPv4 interface.  zeptoIP has
\ net-config::max-endpoints endpoints for the whole interface and nothing
\ that shows what holds them; a server with no endpoint left to listen on
\ answers every SYN with RST.
\
\ Reads the fields directly and takes no lock, so it can be used from the
\ console while tasks are blocked on the endpoints.
\
\   <interface> net-ipv4-diag::endpoints.
\
\ TCP state: 0 closed, 1 listen, 2 SYN sent, 3 SYN received,
\ 4 established, 5 FIN wait 1, 6 FIN wait 2, 8 close wait, 9 last ACK.
\ An ephemeral local port prints as stored, which can be negative.

begin-module net-ipv4-diag

  oo import
  net import
  net-config import
  net-ipv4 import
  net-ipv4-internal import

  \ Display the state of every endpoint of an IPv4 interface
  : endpoints. { intf -- }
    max-endpoints 0 ?do
      intf intf-endpoints <ipv4-endpoint> class-size i * + { endpoint }
      cr ." endpoint " i .
      ." state word " endpoint endpoint-state @ h.8
      ."  tcp state " endpoint endpoint-tcp-state@ .
      ." local port " endpoint endpoint-local-port @ .
      ." remote port " endpoint endpoint-remote-port @ .
    loop
  ;

end-module
