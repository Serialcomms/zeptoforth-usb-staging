# stackcheck

VERSION V04, 2026-12-15

Static check of data stack and return stack balance in zeptoforth source.
`stackcheck.py` follows the stack depth through every colon definition and
`:noname`, using the stack comments of the words called, and prints the
definitions whose body contradicts its own stack comment or is unbalanced.

Nothing is compiled or run, and no file is changed. Python 3, standard
library only. A full tree takes about ten seconds.

A report is a candidate to be read. A wrong stack comment produces the same
report as wrong code, and the checker cannot tell which it is.

## Use

From the root of a zeptoforth tree:

    python3 tools/stackcheck/stackcheck.py [options] [PATH...]

`PATH` is a file or a directory; the default is `src extra test`. Stack
effects are also read from `docs/words/`, so the working directory matters.

| Option | Effect |
| --- | --- |
| `--kind KIND` | Print only this kind of report. May be repeated. |
| `--exclude TEXT` | Leave out reports for paths containing `TEXT`. May be repeated. The files are still read for their stack comments. |
| `--baseline FILE` | Leave out the reports recorded in `FILE`. |
| `--write-baseline FILE` | Record every report of this run in `FILE`. |
| `--effects FILE` | Stack effects given by hand. May be repeated. |
| `--trace NAME` | Print the depth before each word of the definitions called `NAME`. |
| `--skipped` | List the definitions that were not checked, and why. |
| `--json FILE` | Also write the reports and the skipped definitions as JSON. |
| `--format github` | Also print each report as a GitHub Actions annotation, and write the run summary. |

Exit status is 1 when anything is printed as a report, otherwise 0.

### One file while editing

    python3 tools/stackcheck/stackcheck.py src/rp_common/forth/usb_core.fs

Words defined in other files are then known only from `docs/words/` and
the built-in table, so more definitions are skipped than in a full run.

### New reports only

A baseline file records what a full run reports. With it, a run prints
only what has appeared since:

    python3 tools/stackcheck/stackcheck.py \
        --baseline tools/stackcheck/baseline.txt

A baseline entry is file, definition name and kind, without a line number,
so it survives edits elsewhere in the file. A full run also says how many
entries are no longer reported. To accept the present reports as known,
and drop the entries that have gone:

    python3 tools/stackcheck/stackcheck.py \
        --write-baseline tools/stackcheck/baseline.txt

### Why a definition was reported

    python3 tools/stackcheck/stackcheck.py --trace NAME

prints, for each definition of that name, the line, the data stack depth
relative to entry, the return stack depth and the word about to be taken,
then the conclusion.

## Running on GitHub

`github/stackcheck.yml` is a GitHub Actions workflow that runs the checker
on every push to `master` and every pull request that changes a `.fs` file,
`docs/words/` or the checker. The run fails if a definition is reported
that is not in `baseline.txt`, so existing reports do not block anything
and can be worked through separately.

Setup, from the root of the tree, with `tools/stackcheck/` in place:

    python3 tools/stackcheck/stackcheck.py \
        --write-baseline tools/stackcheck/baseline.txt
    mkdir -p .github/workflows
    cp tools/stackcheck/github/stackcheck.yml .github/workflows/
    git add tools/stackcheck .github/workflows/stackcheck.yml
    git commit -m "Add stackcheck workflow"
    git push

The first command writes the baseline for the commit being pushed.
Actions must be enabled for the repository (Settings, Actions, General).
If the default branch is not `master`, or the checker is kept somewhere
other than `tools/stackcheck/`, change the paths in the workflow and in
`selftest/run.sh` to match.

Each run shows:

- a pass or fail mark against the commit or pull request;
- the new reports as a table on the run's summary page;
- the new reports as warnings against the lines concerned, in the pull
  request's changed-files view (GitHub limits how many it displays; the
  summary table has them all);
- the full text output in the job log.

When a run fails, either correct the definition or its stack comment, or,
if the report is wrong or is to be left, rewrite the baseline with the
command above and commit it. To have the run warn without failing, append
`|| true` to the last line of the workflow.

The workflow can also be started by hand from the Actions tab.

## Reports

| Kind | Meaning |
| --- | --- |
| `effect` | The body's net effect differs from the stack comment. |
| `branch` | The arms of `if` or `case` leave different depths. |
| `loop` | A loop body does not return to the depth it started at. |
| `rstack` | The return stack is unbalanced at an exit or across a branch or loop. |
| `exits` | `exit` and the end of the definition leave different depths. |
| `locals-rstack` | A local is declared, read or set with cells on the return stack. |
| `shadowed` | A reported definition has a local named after a core word, and balances if one use of the name is read as the word. |
| `method-comment` | A method's declaration and the comments on its implementations disagree. |
| `unterminated-string` | A string has no closing quote on its line. |
| `shadow` | A local is named after a core word. Printed only with `--kind shadow`: usually harmless. |

## What is modelled

- Stack comments `( before -- after )`, including the two-outcome form
  `( x -- y true | false )`. A flag of that kind is followed through `if`,
  `0=`, `not`, and `?dup`, so the depth on each arm is known.
- Locals `{ a b -- c }`, with `D:` and `W^`, and `to` / `+to`.
- `if else then`, `begin until`, `begin while repeat`, `begin again`,
  `do` / `?do` with `loop` / `+loop`, `case of endof endcase`. A `case`
  without a default is taken as exhaustive.
- `exit` at any depth of nesting. `unloop` is a no-op in zeptoforth, so
  `exit` inside a `do` loop is not reported.
- `>r r> r@ rdrop` and their double-cell forms.
- Quotations `[: ;]` and `' word` passed to the words in `COMBINATORS`,
  `try` leaving its operands beneath the exception, and words in
  `NORETURN`.
- Methods: an implementation with no comment of its own is checked against
  the declaration's.
- A word defined more than once: the latest definition earlier in the same
  file, otherwise the common effect if every definition agrees.

## What is skipped

A definition is skipped, and counted, when the checker cannot follow it:
it calls a word with no known effect or no usable stack comment, a word
defined with several different effects elsewhere, a word that is variadic
by its comment (`x*`, `..`, `xn`), or it uses `execute` on an xt of unknown
effect, conditional compilation, `abort"`, or a construct not listed above.
`--skipped` lists them with the reason. About one definition in ten is
skipped in a full run.

Not checked at all: the type or meaning of a cell, code outside
definitions, inline assembler (`code[ ... ]code`), and the kernel's
assembly sources.

## Extending

For words in one tree or one generated file, give effects in a file, one
per line, and pass it with `--effects`:

    \ helpers of the generated memory maps
    1b. ( x -- )
    WRITEONLY ( -- )

These take precedence over everything else known about the name.

In `stackcheck.py` itself:

- `BUILTIN` holds effects of kernel words with no stack comment in the
  sources, as `E(cells_in, cells_out)`.
- `COMBINATORS` lists words that execute an xt from the stack.
- `NORETURN` lists words that do not return to their caller.

## Self-test

    sh tools/stackcheck/selftest/run.sh

checks that each definition in `selftest/cases.fs` is reported, or not, as
its name says. Add a case there with any change to the checker.
