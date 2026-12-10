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

\ FILE     extra/rp_common/usb_ncm_iperf_all.fs
\ VERSION  V03  2026-12-07
\
\ grep VERSION for the copy on disk.  There is no module here to carry a
\ version word; the files this loads have their own.

\ The NCM link and iperf, and nothing else.
\
\ For measuring the NCM class on its own.  Every throughput figure so far
\ was taken on a build carrying the console on CDC and a drive on MSC, both
\ sharing the one USB bus: CDC is known from earlier work to cost
\ throughput, and MSC's effect has never been measured at all.  Pair this
\ with setup_full_ncm_only.fs, which leaves NCM as the only class and puts
\ the console on UART0.
\
\ This deliberately leaves out the file server, and with it FAT32 and the
\ block store.  iperf needs none of them, and a measurement of the network
\ path should not have a flash filesystem in it.  Use
\ usb_ncm_files_ipv4_all.fs when the file server is what is wanted.
\
\ iperf_v02.fs is included here rather than loaded by hand, so it is compiled
\ to flash after the marker in usb_ncm_net_ipv4_all.fs and survives a
\ reboot.  erase-net rolls back all of it together.

\ Each group is compiled to flash, as in usb_ncm_files_ipv4_all.fs.
\ Without these the whole chain goes to RAM: it loads until the RAM
\ dictionary fills and then fails partway, and erase-net cannot roll any
\ of it back, because the marker it rolls back to is in flash.

compile-to-flash

#include extra/rp_common/usb_ncm_net_ipv4_all.fs

compile-to-flash

#include extra/rp_common/net_tools/usb_ncm_ipv4_base.fs
#include extra/rp_common/net_tools/iperf_v02.fs

compile-to-ram
