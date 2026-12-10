\ Copyright (c) 2023-2025 Travis Bemann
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

begin-module net-config

  \ Debugging print hook
  :noname [: execute flush-console ;] console::with-serial-output ;
  value debug-hook

  \ Are we debugging?
  false constant debug?

  \ Compile the frame-process task's data stack probes: its depth at the
  \ top of each pass of its loop, and what frame handling and refresh
  \ leave behind.  The loop never recovers depth, so a word on that path
  \ that leaves a cell fills the stack a cell at a time; the probes show
  \ it at once and keep the frame that did it.  Displayed by
  \ extra/rp_common/diagnostics/frame_process_diag.fs.
  false constant frame-process-probe?

  \ Dump outgoing TCP packets
  false constant tcp-log?
  
  \ DHCP logging
  false value dhcp-log?

  \ The deprecated address count
  4 constant max-deprecated-count
  
  \ The MTU size
  1500 constant mtu-size

  \ The Ethernet frame size
  mtu-size 22 + constant ethernet-frame-size

  \ The maximum fragment buffer size
  1500 constant fragment-buf-size

  \ The maximum IP endpoint in size
  \ The receive buffer an endpoint holds, which is also the window it
  \ advertises, so it sets how much a peer may have in flight and with it
  \ the throughput of a receive on a link of any latency.
  \
  \ At 3000 a device receiving an iperf2 test over USB CDC-NCM reached
  \ 217 KB/s, which is one window per 13.8 ms: round trip bound, not
  \ processing bound.  The host used a 16 KB window for the same test.
  \
  \ This costs max-endpoints times itself in RAM: with eight endpoints,
  \ 24 KB at 3000, 48 KB here, 96 KB at 12000.  It is also bounded by
  \ max-in-packets, 16: at 1460 bytes a segment 12000 needs 8 of them and
  \ 3000 needs 2.
  \
  \ 12000 advertised correctly and moved data, then hung the board after a
  \ run.  6000 is half the extra RAM and still double the window, which
  \ separates the two questions: whether the window is what limits a
  \ receive, and whether 12000 asks for more than there is.  If this is
  \ stable and roughly doubles the rate, the first is answered yes and the
  \ hang belongs to the size rather than to the idea.
  6000 constant max-endpoint-in-size

  \ The maximum fragment unit count
  fragment-buf-size 8 align 8 / constant max-fragment-units

  \ Maximum endpoint count
  \
  \ The HTTP server runs one task per endpoint but one, so this also sets
  \ how many connections it can hold at once.  A browser opens up to six
  \ to one host as soon as it has a page's HTML, and a SYN that finds no
  \ endpoint listening is answered with RST, which a browser does not
  \ retry for a stylesheet or a script.  Eight gives seven servers.  Each
  \ endpoint costs max-endpoint-in-size of RAM, each server its stacks and
  \ buffers.
  8 constant max-endpoints

  \ Maximum number of addresses to map
  16 constant max-addresses

  \ Maximum number of DNS addresses to cache
  16 constant max-dns-cache

  \ DNS address cache name heap block size
  16 constant dns-cache-heap-block-size

  \ DNS address cache name heap block count
  64 constant dns-cache-heap-block-count

  \ Maximum number of packets to send at a time
  16 constant max-out-packets

  \ Maximum number of packets to receive at a time
  16 constant max-in-packets

  \ Minimum number of bytes to send if more bytes are available
  16 value small-send-bytes

  \ The maximum retransmit count
  1 value max-retransmits

  \ The initial timeout time
  1500 value init-timeout

  \ The timeout multiplication factor
  2 value timeout-multiplier

  \ Send check interval
  250 value send-check-interval
  
  \ DNS port
  53 constant dns-port

  \ DNS source port
  65535 constant dns-src-port

  \ DHCP client port
  68 constant dhcp-client-port

  \ DHCP server port
  67 constant dhcp-server-port

  \ Parse DNS name depth
  16 constant parse-dns-name-depth

  \ Refresh interval
  500 value refresh-interval

  \ SYN_SENT initial refresh timeout
  1000 value syn-sent-init-refresh-timeout

  \ SYN_SENT refresh timeout multiplication factor
  2 value syn-sent-refresh-timeout-multiplier

  \ SYN_SENT maximum refresh count
  4 value syn-sent-max-refreshes

  \ SYN_RECEIVED initial refresh timeout
  1000 value syn-ack-sent-init-refresh-timeout

  \ SYN_RECEIVED refresh timeout multiplication factor
  2 value syn-ack-sent-refresh-timeout-multiplier

  \ SYN_RECEIVED maximum refresh count
  4 value syn-ack-sent-max-refreshes

  \ ESTABLISHED initial refresh timeout
  1000 value established-init-refresh-timeout

  \ ESTABLISHED refresh timeout multplication factor
  2 value established-refresh-timeout-multiplier

  \ ESTABLISHED maximum refresh count
  3 value established-max-refreshes

  \ ESTABLISHED no missing packets refresh timeout
  5000 value established-no-missing-refresh-timeout

  \ FIN_WAIT_1 initial refresh timeout
  1000 value fin-wait-1-init-refresh-timeout

  \ FIN_WAIT_1 refresh timeout multiplication factor
  2 value fin-wait-1-refresh-timeout-multiplier

  \ FIN_WAIT_1 maximum refresh count
  3 value fin-wait-1-max-refreshes

  \ LAST_ACK initial refresh timeout
  2500 value last-ack-init-refresh-timeout

  \ LAST_ACK refresh timeout multiplication factor
  2 value last-ack-refresh-timeout-multiplier

  \ LAST_ACK maximum refresh count
  3 value last-ack-max-refreshes
  
  \ Close timeout
  100000 value close-timeout

  \ TIME_WAIT count
  8 constant time-wait-count

  \ TIME_WAIT timeout
  25000 value time-wait-timeout

  \ TIME_WAIT interval timeout
  2500 value time-wait-interval-timeout

  \ IPv6 router discovery interval
  50000 value router-discovery-interval
  
  \ DHCP discovery timeout
  200000 value dhcp-discover-timeout

  \ Default DHCP renewal time
  86400 10000 * 2 / value default-dhcp-renew-interval

  \ Default DHCP rebinding time
  86400 10000 * value default-dhcp-rebind-interval

  \ Default DHCP renew/rebind limit divisor
  3 value dhcp-renew-rebind-limit-divisor

  \ Default DHCP renew/rebind limit multiplier
  2 value dhcp-renew-rebind-limit-multiplier

  \ Initial DHCP renewal divisor
  2 value dhcp-renew-init-divisor
  
  \ DHCP renewal retry divisor
  60 value dhcp-renew-retry-divisor

  \ DHCP rebind multiplier
  7 value dhcp-rebind-multiplier
  
  \ DHCP rebind divisor
  8 value dhcp-rebind-divisor

  \ DHCP rebind interval
  10 10000 * value dhcp-rebind-retry-interval

  \ Default DHCP ARP interval
  10000 value dhcp-arp-interval

  \ DHCP ARP attempt count
  5 value dhcp-arp-attempt-count

  \ DHCPDECLINE delay
  100000 value dhcpdecline-delay

  \ MAC address resolution interval in ticks (100 us intervals)
  50000 value mac-addr-resolve-interval

  \ DNS resolution interval in ticks (100 us intervals)
  50000 value dns-resolve-interval

  \ Maximum MAC address resolution attempts
  5 value max-mac-addr-resolve-attempts

  \ Maximum DNS resolution attempts
  5 value max-dns-resolve-attempts

  \ Maximum neighbor discovery attempts
  5 value max-neighbor-discovery-attempts

  \ Initial neighbor retransmit time milliseconds
  250 value initial-neighbor-retrans-time-ms

  \ Default valid time for static addresses
  86400 10000 * value default-static-valid-time
  
end-module
