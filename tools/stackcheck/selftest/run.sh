#!/bin/sh
# VERSION  V01  2026-12-15
#
# Check stackcheck.py against selftest/cases.fs.  Run from the root of a
# zeptoforth tree:  sh tools/stackcheck/selftest/run.sh

here=tools/stackcheck
out=$(python3 $here/stackcheck.py $here/selftest/cases.fs)
fail=0

for name in $(grep -o '^: [a-z-]*' $here/selftest/cases.fs | cut -c3-); do
  case $name in
    *-bad)
      kind=${name%-bad}
      echo "$out" | grep -q "\[$kind\] $name:" ||
        { echo "FAIL  $name not reported as [$kind]"; fail=1; } ;;
    *-ok)
      echo "$out" | grep -q "\] $name:" &&
        { echo "FAIL  $name reported"; fail=1; } ;;
  esac
done

[ $fail = 0 ] && echo "PASS"
exit $fail
