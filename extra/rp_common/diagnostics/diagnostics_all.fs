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


\ FILE     extra/rp_common/diagnostics/diagnostics_all.fs
\ VERSION  V01  2026-12-10
\
\ Load the display words for the inline measurement points and the IPv4
\ endpoint lister.  Load after zeptoIPv4 and the HTTP server; see
\ README.md in this directory for what each needs and answers.

compile-to-flash

#include extra/rp_common/diagnostics/lock_diag.fs
#include extra/rp_common/diagnostics/frame_process_diag.fs
#include extra/rp_common/diagnostics/ipv4_endpoints.fs
#include extra/rp_common/diagnostics/http_diag.fs

compile-to-ram
