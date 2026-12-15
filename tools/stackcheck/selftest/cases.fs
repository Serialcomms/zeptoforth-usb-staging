\ VERSION  V01  2026-12-15
\
\ Input for tools/stackcheck/selftest/run.sh.  Not for loading: half of
\ these definitions are wrong on purpose.  A name ending in -bad must be
\ reported with the kind in its name; a name ending in -ok must not be.

: effect-ok ( a b -- sum ) + ;
: effect-bad ( a b -- sum ) + dup ;

: branch-ok ( flag -- n ) if 1 else 2 then ;
: branch-bad ( flag -- n ) if 1 2 else 3 then ;

: loop-ok ( n -- ) begin 1- dup 0= until drop ;
: loop-bad ( n -- ) begin dup 1- dup 0= until drop ;

: rstack-ok ( x -- x ) >r r> ;
: rstack-bad ( x -- ) >r ;

: qdup-ok ( x -- ) ?dup if drop then ;

: flag-ok ( x -- y true | false ) dup 0> if true else drop false then ;

: try-ok ( xt -- ) try ?dup if drop then ;

: exit-in-loop-ok ( n -- flag ) 0 ?do i 5 = if true exit then loop false ;

: shadowed-ok { bytes size -- packets } bytes size + 1- size / 1 max ;
: shadowed-bad { bytes max -- packets } bytes max + 1- max / 1 max ;

: locals-rstack-bad { x -- x } 1 >r x r> drop ;
