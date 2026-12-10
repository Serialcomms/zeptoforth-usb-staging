# iperf for zeptoIP over USB NCM

The device half of an iperf2 TCP throughput test, for measuring the
zeptoIP network path over the USB NCM link against a Linux host. Only
one end of an iperf test needs to measure anything, so this is not a
port of iperf: the device moves bytes and the host's real iperf does the
timing and the reporting.

iperf2, not iperf3. iperf3 runs a JSON control protocol on a second
connection; iperf2's TCP test is a 24-byte header from the client
followed by raw bytes, which is all the device implements. On Debian and
Ubuntu, iperf2 is the `iperf` package, separate from `iperf3`.

## Files

- `iperf_v02.fs` — the current version, module `iperf-v02`.
  `iperf-v02::iperf-version` reports the loaded copy; `grep VERSION`
  reports the copy on disk.
- `../usb_ncm_iperf_all.fs` — a loader that brings up the NCM link,
  zeptoIP and the iperf module and nothing else, so the measurement
  carries no filesystem or HTTP server alongside.

## Running

Both directions use TCP port 5001, iperf2's default. Addresses below
are the usual host-side NCM configuration (host 10.42.0.1, device
10.42.0.124); substitute your own.

Device sending (the host measures what it received):

```
iperf -s
```

on the host, then on the device, with the host's address and a duration
in seconds:

```
10 42 0 1 net-misc::make-ipv4-addr 10 usb-ncm-net::my-interface @ iperf-v02::iperf-tx
```

Device receiving:

```
usb-ncm-net::my-interface @ iperf-v02::iperf-rx
```

on the device, then on the host:

```
iperf -c 10.42.0.124 -t 10
```

Quote the host's report. The figures the device prints are a sanity
check that the two ends agree about roughly how much moved.

## Requirements

- The interface must be brought up without the endpoint handler
  (`init-usb-ncm-net`, which the loader above uses): these words wait on
  their own endpoint, and on an interface started with
  `init-usb-ncm-net-with-handler` the endpoint process dequeues it first
  and the wait never returns.
- Endpoints are a small fixed pool and the HTTP file server holds one
  per task, so run this with no file server started or `iperf-rx` may
  find none left to listen on.
- A host `iperf -c` run may warn that it could not set IP_TOS: benign,
  and on the host's side.

## Reading the numbers

An iperf
number from this tool measures the whole path — class driver, frame
interface and zeptoIP together — so a change in it localises nothing by
itself; the frame-layer echo (`extra/rp_common/diagnostics/
usb_ncm_frame_echo.fs`) is the companion that takes zeptoIP out of the
loop.
