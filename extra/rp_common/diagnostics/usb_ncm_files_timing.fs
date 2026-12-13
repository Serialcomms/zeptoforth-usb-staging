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

\ Timing for the file server's read path.
\
\ http_server_files.fs serves a file by calling read-file for a buffer's
\ worth at a time and typing the result to the socket.  A packet capture
\ puts most of the elapsed time between those writes rather than in the
\ segments themselves, which leaves two candidates: read-file, or the send
\ path that type feeds.  These words time read-file on its own, with the
\ same buffer size the server uses, so the two can be told apart.
\
\ Load after the file server is up, and against the filesystem it serves.
\ These go through open-file, which takes 8.3 names only, so name the file
\ the way a directory listing shows it rather than by its long name: the
\ server's own long-name resolution is in http_server_files.fs, above this
\ layer, and is not in the path being timed.
\
\   s" /INDEX~1.HTM" usb-ncm-files::served-fs usb-ncm-timing::time-open
\   s" /INDEX~1.HTM" usb-ncm-files::served-fs usb-ncm-timing::time-file
\
\ time-file reports each chunk separately, so a cost that grows with file
\ position shows up as a rising per-chunk figure rather than having to be
\ inferred from the total.
\
\ Nothing arbitrates between this and a request being served, so do not run
\ it while fetching from the host.

begin-module usb-ncm-timing

  oo import
  systick import
  fat32 import

  begin-module usb-ncm-timing-internal

    \ The read size http_server_files.fs uses, so the figures are
    \ comparable with what the server does
    4096 constant chunk-size

    chunk-size buffer: chunk-buf

    : ticks ( -- ticks ) systick-counter ;

    : since ( start -- tenths ) ticks swap - ;

    \ systick-counter counts tenths of a millisecond
    : .tenths { tenths -- }
      tenths . ." tenths (" tenths 10 / . ." ms)"
    ;

    : no-op ( file -- ) drop ;

    \ Time one read-file call of the server's chunk size
    : time-chunk { file -- bytes tenths }
      ticks
      chunk-buf chunk-size file read-file
      swap since
    ;

    : .chunk { index bytes tenths -- }
      ." chunk " index . bytes . ." bytes in " tenths .tenths cr
    ;

    \ Read a whole file a chunk at a time, reporting each one
    : report-chunks { file -- }
      0 0 { index total }
      begin
        file time-chunk { bytes tenths }
        tenths +to total
        bytes 0<> if
          index bytes tenths .chunk
          1 +to index
        then
        bytes 0=
      until
      ." read-file total: " total .tenths cr
    ;

  end-module> import

  \ Time opening a file by path, which is the directory walk the server
  \ does once per request before any data moves
  : time-open { c-addr u fs -- }
    ticks
    c-addr u ['] no-op fs with-open-file-at-root-path
    since ." open: " .tenths cr
  ;

  \ Time reading a file in the server's chunk size, chunk by chunk
  : time-file { c-addr u fs -- }
    ticks
    c-addr u ['] report-chunks fs with-open-file-at-root-path
    since ." open plus read: " .tenths cr
  ;

end-module
