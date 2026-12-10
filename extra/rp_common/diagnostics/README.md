# Diagnostics

Tools for finding out what a running board is doing. Each is small, and
none is needed for normal use. Two kinds:

- **Measurement points** sit inline in the code they measure and are
  marked `\ DIAG <name>` there; `grep -rn '\\ DIAG' src extra` lists them
  all. The words that display what they record are in this directory.
- **Stand-alone tools** are loaded when wanted.

`diagnostics_all.fs` loads the four display files. It needs zeptoIPv4 and
the HTTP server loaded first.

## Measurement points

| `DIAG` name | Where | Records | Displayed by |
| --- | --- | --- | --- |
| `lock-release` | `src/common/forth/lock.fs` | the lock, its holder and the releasing task when `release-lock`'s ownership check fails | `lock-diag::lock-release-diag` |
| `frame-depth` | `extra/rp_common/net/frame_process.fs` | the frame-process task's data stack depth at the top of its loop, and the greatest seen | `frame-process-diag::frame-leak-diag` |
| `frame-leak` | `extra/rp_common/net/frame_process.fs` | cells left on that stack by frame handling and by refresh, and the latest frame that left any | `frame-process-diag::frame-leak-diag` |
| `http-abandoned` | `extra/rp_common/net_tools/http_server.fs` | requests ended by an exception, and the latest exception | `net-http-diag::http-abandoned.` |
| `msc-faults` | `src/rp_common/forth/usb_class_msc.fs` | commands that failed on an exception from the block device, and the latest exception | `usb-class-msc::msc-faults @ .` |
| `msc-syncs`, `msc-stops` | `src/rp_common/forth/usb_class_msc.fs` | SYNCHRONIZE CACHE and START STOP UNIT commands received | `usb-class-msc::msc-syncs @ .` |
| `ncm-stage` | `src/rp_common/forth/usb_class_ncm.fs` | time spent in each stage of the NCM path | `usb-class-ncm::ncm-stage-report.`, see `docs/words/usb_ncm.md` |

`frame-depth` and `frame-leak` are on a hot path and are compiled only
when `net-config::frame-process-probe?` is true, in
`extra/rp_common/net/net_config.fs`. The others are on failure paths or
cost one store, and are always present. Every record is zeroed at boot.

### What the frame-process probes are for

The frame-process task runs every received frame and every refresh
through its handlers in a loop that never recovers data stack depth. A
word on that path that leaves one cell fills the stack a cell at a time.
A task's data stack sits directly above its task structure, so when it
fills, the next push overwrites the structure, and what follows is a
panic from the guard check in `switch-tasks`, a fault in the scheduler,
or a hang, depending on what was overwritten.

With the probes compiled in, the same defect shows as a depth that
climbs and does not return, a count of the frames responsible, and the
first 64 bytes of the latest one. In a dumped TCP frame byte `$2F` is the
flags: `$02` SYN, `$10` ACK, `$11` FIN+ACK, `$04` RST.

## Files

| File | Module | Needs | Answers |
| --- | --- | --- | --- |
| `lock_diag.fs` | `lock-diag` | the kernel | which lock a failed release named, who held it, who released it |
| `frame_process_diag.fs` | `frame-process-diag` | zeptoIP | is anything leaving cells on the frame-process stack, and which frame |
| `ipv4_endpoints.fs` | `net-ipv4-diag` | zeptoIPv4 | what state each endpoint of an interface is in; takes no lock |
| `http_diag.fs` | `net-http-diag` | the HTTP server | have requests been abandoned on an exception, and on which |
| `usb_ncm_endpoint_probe.fs` | `usb-ncm-probe` | zeptoIP over NCM | endpoint states by handle, how many are free, and a listen with no server behind it |
| `usb_ncm_frame_echo.fs` | `ncm-echo` | the NCM class, no IP stack | frame-layer round trip and throughput, with a host tool sending ethertype `$88B5` |
| `usb_ncm_files_timing.fs` | `usb-ncm-timing` | the NCM file server | how long `read-file` takes apart from the send path |

`ipv4_endpoints.fs` and `usb_ncm_endpoint_probe.fs` overlap. The first
works on any IPv4 interface and needs nothing learned beforehand; the
second also counts free endpoints and tests the accept path.
