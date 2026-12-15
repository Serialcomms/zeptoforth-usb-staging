#!/usr/bin/env python3

# The MIT License
#
# Copyright (c) 2026 Serialcomms (GitHub)
#
# Permission is hereby granted, free of charge, to any person obtaining a
# copy of this software and associated documentation files (the
# "Software"), to deal in the Software without restriction, including
# without limitation the rights to use, copy, modify, merge, publish,
# distribute, sublicense, and/or sell copies of the Software, and to permit
# persons to whom the Software is furnished to do so, subject to the
# following conditions:
#
# The above copyright notice and this permission notice shall be included
# in all copies or substantial portions of the Software.
#
# THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS
# OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
# MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN
# NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
# DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
# OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE
# USE OR OTHER DEALINGS IN THE SOFTWARE.

# VERSION  V04  2026-12-15
#
# Static data stack and return stack checker for zeptoforth sources.
#
# For every colon definition and :noname it follows the data stack depth
# through the body, using the stack comments of the words it calls, and
# reports where the result disagrees with the definition's own stack
# comment, where the arms of a conditional leave different depths, where
# a loop body does not return to the depth it started at, where the return
# stack is left unbalanced.  A definition that uses a word whose effect is
# not known, or a construct the checker does not model, is skipped and
# counted.  EXIT inside a DO loop is not reported: UNLOOP is a no-op in
# zeptoforth.
#
# It reads source text only; nothing is compiled or run.  Every report is
# a candidate to be read, not a verdict: a wrong stack comment produces the
# same report as wrong code.
#
# Usage, from the repository root (see README.md beside this file):
#
#   python3 tools/stackcheck/stackcheck.py [--json FILE] [PATH...]

import json
import os
import re
import sys
from collections import defaultdict

ROOT_DIRS = ['src', 'extra', 'test']

# ----------------------------------------------------------------------
# Tokens
# ----------------------------------------------------------------------

class Tok:
    __slots__ = ('text', 'line', 'comment')

    def __init__(self, text, line, comment=None):
        self.text = text
        self.line = line
        self.comment = comment      # text of a ( ... ) comment token

    def __repr__(self):
        return '%s@%d' % (self.text, self.line)


STRING_WORDS = {'."': 0, 's"': 2, 'c"': 1, '.(': 0, 's\\"': 2, 'c\\"': 1,
                '.\\"': 0, 'abort"': -1}


def tokenize(path, problems):
    """Return a list of Tok.  Comments in parentheses are kept as tokens
    of text '(' with the comment body attached; line comments vanish."""
    toks = []
    try:
        text = open(path, encoding='utf-8', errors='replace').read()
    except OSError:
        return toks
    lines = text.split('\n')
    n = len(lines)
    li = 0
    in_paren = None         # (start line, parts) while inside ( ... )
    while li < n:
        line = lines[li]
        pos = 0
        ln = li + 1
        L = len(line)
        while pos < L:
            if in_paren is not None:
                end = line.find(')', pos)
                if end < 0:
                    in_paren[1].append(line[pos:])
                    pos = L
                else:
                    in_paren[1].append(line[pos:end])
                    toks.append(Tok('(', in_paren[0],
                                    ' '.join(in_paren[1])))
                    in_paren = None
                    pos = end + 1
                continue
            while pos < L and line[pos] in ' \t\r':
                pos += 1
            if pos >= L:
                break
            start = pos
            while pos < L and line[pos] not in ' \t\r':
                pos += 1
            word = line[start:pos]
            if word == '\\':
                break
            if word == '(':
                in_paren = (ln, [])
                pos += 1 if pos < L else 0
                continue
            if word in STRING_WORDS and toks and toks[-1].text in (
                    'postpone', "[']", "'", ':', '[compile]'):
                toks.append(Tok(word, ln))      # named, not used
                continue
            if word in STRING_WORDS:
                closer = ')' if word == '.(' else '"'
                p = pos + 1
                if word.endswith('\\"'):
                    while True:
                        q = line.find('"', p)
                        if q < 0:
                            break
                        # count backslashes before the quote
                        b = q - 1
                        nb = 0
                        while b >= 0 and line[b] == '\\':
                            nb += 1
                            b -= 1
                        if nb % 2 == 0:
                            break
                        p = q + 1
                else:
                    q = line.find(closer, p) if p <= L else -1
                if q < 0:
                    problems.append((path, ln, 'unterminated-string',
                                     'no closing %s for %s on this line'
                                     % (closer, word)))
                    toks.append(Tok(word, ln))
                    pos = L
                else:
                    toks.append(Tok(word, ln))
                    pos = q + 1
                continue
            toks.append(Tok(word, ln))
        if in_paren is not None:
            in_paren[1].append('')
        li += 1
    return toks


NUM_RE = re.compile(r"^-?(\$[0-9A-Fa-f]+|%[01]+|#?[0-9]+|'.')$")
DNUM_RE = re.compile(r"^-?(\$[0-9A-Fa-f]+|%[01]+|#?[0-9]+)\.$")
FIX_RE = re.compile(r"^-?[0-9]+[,;][0-9]*$")
FLOAT_RE = re.compile(r"^-?[0-9]+(\.[0-9]*)?e-?[0-9]+$")


def number_cells(text):
    if NUM_RE.match(text):
        return 1
    if DNUM_RE.match(text) or FIX_RE.match(text):
        return 2
    if FLOAT_RE.match(text):
        return 1
    return 0


# ----------------------------------------------------------------------
# Stack comments
# ----------------------------------------------------------------------

DOUBLEISH = re.compile(r"^(u?d|ud|f|df|D|F)[0-9]*'*$|.*-(d|f)$|^double.*$")
VARIADIC = re.compile(r"\.\.|^[a-z]\*x$|\*|^x[nijk]$|^u\*")
TRUE_WORDS = {'true', '-1', 'success', 'found', 'yes'}
FALSE_WORDS = {'false', '0', 'failure', 'no'}


class Effect:
    """n_in cells consumed; outs is a set of possible cell counts produced.
    cond, when set, is (extra, when_true): the word leaves a flag on top
    and `extra` more cells beneath it when the flag is true (or false)."""
    __slots__ = ('n_in', 'n_out', 'cond', 'src')

    def __init__(self, n_in, n_out, cond=None, src=''):
        self.n_in = n_in
        self.n_out = n_out
        self.cond = cond
        self.src = src

    def key(self):
        return (self.n_in, self.n_out, self.cond)

    def __repr__(self):
        if self.cond:
            return '(%d -- %d +%d if %s)' % (self.n_in, self.n_out,
                                            self.cond[0], self.cond[1])
        return '(%d -- %d)' % (self.n_in, self.n_out)


def count_side(tokens):
    """Cells named by one side of a stack comment, or None."""
    total = 0
    i = 0
    while i < len(tokens):
        t = tokens[i]
        if t in ('D:', 'd:', 'D^'):
            if i + 1 >= len(tokens):
                return None
            total += 2
            i += 2
            continue
        if t in ('W:', 'W^'):
            i += 1
            continue
        if t.endswith(':') and len(t) > 1:
            return None                 # R: C: F: and the like
        if t.startswith('"') or t.startswith('<') and t.endswith('>') \
                and 'spaces' in t:
            return None                 # a parsing word
        if '"' in t:
            return None
        if VARIADIC.search(t):
            return None
        if DOUBLEISH.match(t):
            return None
        total += 1
        i += 1
    return total


def parse_effect(comment):
    """Parse the body of a ( ... ) comment.  Returns Effect or None."""
    if comment is None:
        return None
    toks = comment.split()
    if '--' not in toks:
        return None
    if toks.count('--') != 1:
        return None
    k = toks.index('--')
    left, right = toks[:k], toks[k + 1:]
    if '|' in left:
        return None
    n_in = count_side(left)
    if n_in is None:
        return None
    # alternatives on the right
    alts = []
    cur = []
    for t in right:
        if t == '|':
            alts.append(cur)
            cur = []
        else:
            cur.append(t)
    alts.append(cur)
    counts = []
    for a in alts:
        c = count_side(a)
        if c is None:
            return None
        counts.append(c)
    if len(alts) == 1:
        return Effect(n_in, counts[0], None, comment)
    if len(set(counts)) == 1:
        return Effect(n_in, counts[0], None, comment)
    if len(alts) == 2:
        (a, ca), (b, cb) = sorted(zip(alts, counts), key=lambda p: p[1])
        # a is the shorter alternative
        if not a or not b:
            return None
        la, lb = a[-1].lower().rstrip('?'), b[-1].lower().rstrip('?')
        if lb in TRUE_WORDS and la in FALSE_WORDS:
            return Effect(n_in, ca, (cb - ca, True), comment)
        if lb in FALSE_WORDS and la in TRUE_WORDS:
            return Effect(n_in, ca, (cb - ca, False), comment)
    return None


# ----------------------------------------------------------------------
# Built-in words
# ----------------------------------------------------------------------

def E(i, o):
    return Effect(i, o, None, 'builtin')


BUILTIN = {
    # stack (also handled specially for tags)
    'dup': E(1, 2), 'drop': E(1, 0), 'swap': E(2, 2), 'over': E(2, 3),
    'rot': E(3, 3), '-rot': E(3, 3), 'nip': E(2, 1), 'tuck': E(2, 3),
    '2dup': E(2, 4), '2drop': E(2, 0), '2swap': E(4, 4), '2over': E(4, 6),
    '2nip': E(4, 2), '2rot': E(6, 6), '2tuck': E(4, 6),
    # arithmetic and logic
    '+': E(2, 1), '-': E(2, 1), '*': E(2, 1), '/': E(2, 1), 'mod': E(2, 1),
    'u/': E(2, 1), 'umod': E(2, 1), '/mod': E(2, 2), 'u/mod': E(2, 2),
    'and': E(2, 1), 'or': E(2, 1), 'xor': E(2, 1), 'bic': E(2, 1),
    'not': E(1, 1), 'invert': E(1, 1), 'negate': E(1, 1), 'abs': E(1, 1),
    'lshift': E(2, 1), 'rshift': E(2, 1), 'arshift': E(2, 1),
    'min': E(2, 1), 'max': E(2, 1), 'umin': E(2, 1), 'umax': E(2, 1),
    '1+': E(1, 1), '1-': E(1, 1), '2+': E(1, 1), '2-': E(1, 1),
    '2*': E(1, 1), '2/': E(1, 1), '4*': E(1, 1), '4/': E(1, 1),
    '4+': E(1, 1), '4-': E(1, 1), 'cell+': E(1, 1), 'cells': E(1, 1),
    'cell': E(0, 1), 'bit': E(1, 1), 'true': E(0, 1), 'false': E(0, 1),
    '=': E(2, 1), '<>': E(2, 1), '<': E(2, 1), '>': E(2, 1),
    '<=': E(2, 1), '>=': E(2, 1), 'u<': E(2, 1), 'u>': E(2, 1),
    'u<=': E(2, 1), 'u>=': E(2, 1), '0=': E(1, 1), '0<>': E(1, 1),
    '0<': E(1, 1), '0>': E(1, 1), '0<=': E(1, 1), '0>=': E(1, 1),
    'within': E(3, 1), 'aligned': E(1, 1), 'align': E(2, 1),
    # memory
    '@': E(1, 1), '!': E(2, 0), 'c@': E(1, 1), 'c!': E(2, 0),
    'h@': E(1, 1), 'h!': E(2, 0), '+!': E(2, 0), 'c+!': E(2, 0),
    'h+!': E(2, 0), '2@': E(1, 2), '2!': E(3, 0),
    'bis!': E(2, 0), 'bic!': E(2, 0), 'xor!': E(2, 0), 'bit@': E(2, 1),
    'cbis!': E(2, 0), 'cbic!': E(2, 0), 'cxor!': E(2, 0), 'cbit@': E(2, 1),
    'hbis!': E(2, 0), 'hbic!': E(2, 0), 'hxor!': E(2, 0), 'hbit@': E(2, 1),
    'move': E(3, 0), 'fill': E(3, 0), 'cmove': E(3, 0), 'cmove>': E(3, 0),
    # doubles and fixed point
    'd+': E(4, 2), 'd-': E(4, 2), 'd=': E(4, 1), 'd<>': E(4, 1),
    'd<': E(4, 1), 'd>': E(4, 1), 'd<=': E(4, 1), 'd>=': E(4, 1),
    'du<': E(4, 1), 'du>': E(4, 1), 'd0=': E(2, 1), 'd0<>': E(2, 1),
    'd0<': E(2, 1), 'dnegate': E(2, 2), 'dabs': E(2, 2), 's>d': E(1, 2),
    'd>s': E(2, 1), 'um*': E(2, 2), 'm*': E(2, 2), 'd*': E(4, 2),
    'ud*': E(4, 2), 'd/': E(4, 2), 'ud/': E(4, 2), 'dmin': E(4, 2),
    'dmax': E(4, 2), 'f+': E(4, 2), 'f-': E(4, 2), 'f*': E(4, 2),
    'f/': E(4, 2), 's>f': E(1, 2), 'f>s': E(2, 1), 'um/mod': E(3, 2),
    'd2*': E(2, 2), 'd2/': E(2, 2), 'dlshift': E(3, 2), 'drshift': E(3, 2),
    # output
    'emit': E(1, 0), 'type': E(2, 0), 'cr': E(0, 0), 'space': E(0, 0),
    'spaces': E(1, 0), '.': E(1, 0), 'u.': E(1, 0), 'h.8': E(1, 0),
    'h.4': E(1, 0), 'h.2': E(1, 0), 'h.1': E(1, 0), 'h.16': E(2, 0),
    'd.': E(2, 0), 'ud.': E(2, 0), 'f.': E(2, 0), 'count': E(1, 2),
    # control support
    'i': E(0, 1), 'j': E(0, 1), 'execute': None, '?execute': None,
    'noop': E(0, 0), 'pause': E(0, 0), 'depth': E(0, 1),
    'here': E(0, 1), 'allot': E(1, 0), ',': E(1, 0), 'c,': E(1, 0),
    'h,': E(1, 0), '2,': E(2, 0), 'ram-here': E(0, 1), 'ram-allot': E(1, 0),
    'flash-here': E(0, 1), 'ram-here!': E(1, 0),
    'disable-int': E(0, 0), 'enable-int': E(0, 0),
    'begin-critical': E(0, 0), 'end-critical': E(0, 0),
    'cpu-index': E(0, 1), 'systick-counter': E(0, 1),
    'unused': E(0, 1), 'pad': E(0, 1), 'base': E(0, 1), 'bl': E(0, 1),
}

# Words that never return to their caller
NORETURN = {'reboot', 'bye', 'abort', 'quit', 'bootsel'}

# Words that execute an xt taken from the stack.  For each: how many cells
# it takes besides the xt, where the xt is among them counting from the
# top (0 is the top), how many cells it gives the xt before running it,
# and how many it pushes after the xt returns.  try is further special:
# see where it is applied.
COMBINATORS = {
    'execute': (0, 0, 0, 0),
    'try': (0, 0, 0, 1),
    'critical': (0, 0, 0, 0),
    'with-lock': (1, 1, 0, 0),              # ( xt lock -- )
    'with-slock': (1, 1, 0, 0),
    'critical-with-other-core-spinlock': (1, 1, 0, 0),   # ( xt core -- )
    'critical-with-spinlock': (1, 1, 0, 0),
    'with-error-console': (0, 0, 0, 0),
    'with-null-output': (0, 0, 0, 0),
    'with-null-error-output': (0, 0, 0, 0),
    'with-allot': (1, 0, 1, 0),             # ( bytes xt -- ) xt: ( addr -- )
    'with-aligned-allot': (1, 0, 1, 0),
    'with-ram': (0, 0, 0, 0),
}

IMMEDIATE_UNKNOWN = {'postpone', 'does>', '[compile]', 'code[', ']code',
                     'ahead', 'goto', 'ofstr', 'ofstrcase', 'endcasestr',
                     'ofstrcase', '[immediate]', 'compile,', 'lit,',
                     'evaluate', '[\']code'}

# ----------------------------------------------------------------------
# Definitions
# ----------------------------------------------------------------------

class Def:
    __slots__ = ('name', 'file', 'line', 'toks', 'comment', 'declared',
                 'inferred', 'status', 'reports', 'is_noname', 'method',
                 'notes')

    def __init__(self, name, file, line):
        self.name = name
        self.file = file
        self.line = line
        self.toks = []
        self.comment = None
        self.declared = None
        self.inferred = None
        self.status = None
        self.reports = []
        self.is_noname = False
        self.method = None
        self.notes = []


DEFINERS_1 = {'variable', 'user', 'cvariable', 'hvariable', 'buffer:',
              'create', 'constant', 'value', 'begin-structure',
              'aligned-buffer:', 'ivariable', 'ram-variable',
              'begin-class', 'symbol'}
DEFINERS_2 = {'2constant', '2value'}
DEFINERS_ADDR2 = {'2variable'}
FIELD_DEFINERS = {'field:', 'cfield:', 'hfield:', '2field:', '+field',
                  'member'}


def scan_file(path, toks, defs, words, values2):
    """Split a token stream into definitions and record what the
    non-colon defining words create."""
    i = 0
    n = len(toks)
    cur = None
    quote_depth = 0
    last_noname = None
    while i < n:
        t = toks[i]
        x = t.text
        if cur is None:
            if x in ('char', '[char]', "'", "[']", 'postpone'):
                i += 2          # the next token is data, not a definer
                continue
            if x == ':' and i + 1 < n:
                cur = Def(toks[i + 1].text, path, t.line)
                i += 2
                if i < n and toks[i].text == '(':
                    cur.comment = toks[i].comment
                    i += 1
                quote_depth = 0
                continue
            if x == ':noname':
                cur = Def('(noname)', path, t.line)
                cur.is_noname = True
                i += 1
                if i < n and toks[i].text == '(':
                    cur.comment = toks[i].comment
                    i += 1
                quote_depth = 0
                continue
            if x == 'define' and i + 1 < n and last_noname is not None:
                last_noname.method = toks[i + 1].text
                last_noname.name = toks[i + 1].text + ' (implementation)'
                last_noname = None
                i += 2
                continue
            if x == 'method' and i + 1 < n:
                name = toks[i + 1].text
                eff = None
                if i + 2 < n and toks[i + 2].text == '(':
                    eff = parse_effect(toks[i + 2].comment)
                words[name].append((path, t.line, eff, 'method'))
                i += 2
                continue
            if x in DEFINERS_1 and i + 1 < n:
                words[toks[i + 1].text].append((path, t.line, E(0, 1), x))
                i += 2
                continue
            if x in DEFINERS_2 and i + 1 < n:
                words[toks[i + 1].text].append((path, t.line, E(0, 2), x))
                if x == '2value':
                    values2.add(toks[i + 1].text)
                i += 2
                continue
            if x in DEFINERS_ADDR2 and i + 1 < n:
                words[toks[i + 1].text].append((path, t.line, E(0, 1), x))
                i += 2
                continue
            if x in FIELD_DEFINERS and i + 1 < n:
                words[toks[i + 1].text].append((path, t.line, E(1, 1), x))
                i += 2
                continue
            if x in ('defer', 'alias', 'synonym', 'foreign', 'begin-enum')\
                    and i + 1 < n:
                words[toks[i + 1].text].append((path, t.line, None, x))
                i += 2
                continue
            i += 1
            continue
        # inside a definition
        if x == '[:':
            quote_depth += 1
        elif x == ';]':
            quote_depth -= 1
        elif x == ';' and quote_depth <= 0:
            defs.append(cur)
            if cur.is_noname:
                last_noname = cur
            else:
                last_noname = None
            cur = None
            i += 1
            continue
        elif x == ':' and quote_depth <= 0:
            # a definition that never ended: drop it
            cur = None
            continue
        cur.toks.append(t)
        i += 1


# ----------------------------------------------------------------------
# Analysis
# ----------------------------------------------------------------------

class Bail(Exception):
    pass


class Report(Exception):
    pass


OPAQUE = None


class State:
    __slots__ = ('stack', 'under', 'rdepth', 'dead')

    def __init__(self, n):
        self.stack = [OPAQUE] * n
        self.under = 0          # cells consumed below the starting depth
        self.rdepth = 0
        self.dead = False

    def copy(self):
        s = State(0)
        s.stack = list(self.stack)
        s.under = self.under
        s.rdepth = self.rdepth
        s.dead = self.dead
        return s

    def depth(self):
        return len(self.stack) - self.under

    def pop(self):
        if self.stack:
            return self.stack.pop()
        self.under += 1
        return OPAQUE

    def popn(self, n):
        return [self.pop() for _ in range(n)]

    def push(self, v=OPAQUE):
        self.stack.append(v)

    def pushn(self, n):
        for _ in range(n):
            self.stack.append(OPAQUE)


def is_cond(v):
    return isinstance(v, tuple) and v[0] == 'cond'


def is_xt(v):
    return isinstance(v, tuple) and v[0] == 'xt'


def is_lit(v):
    return isinstance(v, tuple) and v[0] == 'lit'


def is_same(v):
    return isinstance(v, tuple) and v[0] == 'same'


def cond_of(extra, when):
    """A flag with `extra` more cells beneath it when it equals `when`."""
    return ('cond', extra, 0) if when else ('cond', 0, extra)


def split_flag(st, flag):
    """States for flag true and flag false, the flag already popped."""
    t = st.copy()
    f = st.copy()
    if is_cond(flag):
        t.pushn(flag[1])
        f.pushn(flag[2])
        if len(flag) > 3 and flag[3] and flag[1] > 0:
            t.stack[-1] = LIT_TRUE      # the copy ?dup made is not 0
    elif is_same(flag):
        know(t, flag[1], True)
        know(f, flag[1], False)
    return t, f


LIT_TRUE = ('lit', True)
LIT_FALSE = ('lit', False)
_same_counter = [0]


def new_same():
    _same_counter[0] += 1
    return ('same', _same_counter[0])


def know(state, ident, truth):
    """After a test of one copy of a value, the other copies are known."""
    state.stack = [(LIT_TRUE if truth else LIT_FALSE)
                   if (is_same(v) and v[1] == ident) else v
                   for v in state.stack]


class Analyzer:
    def __init__(self, words, values2, given=None):
        self.words = words
        self.given = given or {}    # effects from --effects, by name
        self.values2 = values2
        self.d = None
        self.trace = None       # name of a definition to trace, or None
        self.word_uses = ()     # tokens to read as the word, not the local

    # -- name lookup ----------------------------------------------------

    def lookup(self, name, file, line):
        """Return ('ok', Effect) / ('unknown', why)."""
        base = name
        if '::' in name:
            base = name.split('::')[-1]
        if base in self.given:
            return ('ok', self.given[base])
        cands = self.words.get(base)
        if not cands:
            if base in BUILTIN:
                b = BUILTIN[base]
                if b is None:
                    return ('unknown', 'no fixed effect: ' + base)
                return ('ok', b)
            return ('unknown', 'unknown word: ' + base)
        # prefer the latest definition in the same file before this line
        best = None
        own = self.d.line if (self.d is not None
                              and self.d.file == file) else -1
        for (f, l, eff, kind) in cands:
            if f == file and l <= line and '::' not in name:
                if kind == 'colon' and l == own:
                    continue    # a word is not visible in its own body
                if best is None or l > best[1]:
                    best = (f, l, eff, kind)
        if best is not None:
            if best[2] is None:
                return ('unknown', 'no usable stack comment: ' + base)
            return ('ok', best[2])
        if base in BUILTIN and BUILTIN[base] is not None:
            return ('ok', BUILTIN[base])
        effs = set()
        for (f, l, eff, kind) in cands:
            if eff is None:
                effs.add(None)
            else:
                effs.add(eff.key())
        if len(effs) == 1:
            k = effs.pop()
            if k is None:
                return ('unknown', 'no usable stack comment: ' + base)
            return ('ok', Effect(k[0], k[1], k[2]))
        if None in effs and len(effs) == 2:
            effs.discard(None)
            k = effs.pop()
            return ('ok', Effect(k[0], k[1], k[2]))
        return ('unknown', 'ambiguous word: ' + base)

    # -- one definition -------------------------------------------------

    def analyze(self, d):
        d.reports = []
        d.notes = []
        d.status = None
        toks = d.toks
        declared = d.declared
        if d.name == '?dup':
            d.status = 'skipped: variadic by its stack comment'
            return
        vtext = d.comment or ''
        if d.toks and d.toks[0].text == '{':
            for t in d.toks[1:]:
                if t.text == '}':
                    break
                vtext += ' ' + t.text
        if declared is None and '--' in vtext \
                and re.search(r'\.\.|\*x|x\*|\bxn\b|\bn\*', vtext):
            d.status = 'skipped: variadic by its stack comment'
            return
        locals_ = {}
        n_in = declared.n_in if declared else None
        self.d = d
        self.exits = []         # (line, depth, rdepth)
        self.locals_stack = [locals_]
        start = State(n_in if n_in is not None else 0)
        try:
            end = self._run(toks, 0, len(toks), start, locals_, 0)
        except Bail as b:
            d.status = 'skipped: ' + str(b)
            d.reports = []
            return
        except Report:
            d.status = 'ok'
            return
        if not end.dead:
            self.exits.append((toks[-1].line if toks else d.line, end, 'end'))
        if not self.exits:
            d.status = 'ok'
            return
        # compare exits
        results = set()
        for (line, st, kind) in self.exits:
            if st.rdepth != 0:
                d.reports.append((line, 'rstack',
                                  'return stack off by %+d at %s'
                                  % (st.rdepth, kind)))
            top = st.stack[-1] if st.stack else None
            if is_cond(top):
                results.add(('cond', st.depth(), top[1], top[2]))
            else:
                results.add(('plain', st.depth()))
        d.status = 'ok'
        plain = sorted(r[1] for r in results if r[0] == 'plain')
        conds = [r for r in results if r[0] == 'cond']
        d.inferred = None
        corr = None
        if not conds and len(set(plain)) == 2:
            lo_d, hi_d = sorted(set(plain))
            tops = {}
            good = True
            for (_, st1, _) in self.exits:
                top1 = st1.stack[-1] if st1.stack else None
                if not is_lit(top1) or st1.rdepth != 0:
                    good = False
                    break
                tops.setdefault(st1.depth(), set()).add(top1[1])
            if good and len(tops[lo_d]) == 1 and len(tops[hi_d]) == 1 \
                    and tops[lo_d] != tops[hi_d]:
                when = next(iter(tops[hi_d]))
                under = max(s.under for (_, s, _) in self.exits)
                base = declared.n_in if declared is not None else 0
                corr = Effect(base + under, lo_d + under,
                              (hi_d - lo_d, when), 'computed')
                d.inferred = corr
        if len(conds) == 1 and not plain and len(self.exits) == 1:
            (_, st0, _) = self.exits[0]
            base = declared.n_in if declared is not None else 0
            et, ef = conds[0][2], conds[0][3]
            if et == 0 or ef == 0:
                d.inferred = Effect(base + st0.under,
                                    st0.depth() + st0.under,
                                    (et, True) if ef == 0 else (ef, False),
                                    'computed')
        if len(set(plain)) == 1 and not conds:
            under = max(s.under for (_, s, _) in self.exits)
            base = declared.n_in if declared is not None else 0
            d.inferred = Effect(base + under, plain[0] + under, None,
                                'computed')
        if declared is not None:
            ok_depths = {declared.n_out}
            if declared.cond:
                ok_depths.add(declared.n_out + declared.cond[0])
            if corr is not None and (declared.cond is None
                                     or corr.key() != declared.key()):
                d.reports.append((d.line, 'effect',
                    'leaves %d cell(s) and a %s flag, or just a %s flag;'
                    ' comment ( %s )'
                    % (corr.cond[0], 'true' if corr.cond[1] else 'false',
                       'false' if corr.cond[1] else 'true',
                       declared.src.strip())))
            for (line, st, kind) in ([] if corr is not None
                                     else self.exits):
                top = st.stack[-1] if st.stack else None
                dep = st.depth()
                if is_cond(top):
                    # leaves a flag, and more under it one way or the other
                    poss = {dep + top[1], dep + top[2]}
                    if not poss <= ok_depths:
                        d.reports.append((line, 'effect',
                            'leaves %s cells at %s, comment says %s'
                            % (sorted(poss), kind, declared.src.strip())))
                elif dep not in ok_depths:
                    d.reports.append((line, 'effect',
                        'net %+d at %s (takes %d, leaves %d); comment ( %s )'
                        ' is %d in, %s out'
                        % (dep - declared.n_in, kind, declared.n_in, dep,
                           declared.src.strip(), declared.n_in,
                           '/'.join(str(x) for x in sorted(ok_depths)))))
        else:
            if len(set(plain)) > 1 and not conds and corr is None:
                d.reports.append((d.line, 'exits',
                                  'exits leave different depths: %s'
                                  % ', '.join('%+d' % p for p in
                                              sorted(set(plain)))))

    def report(self, line, kind, msg):
        self.d.reports.append((line, kind, msg))

    def merge(self, a, b, line, what):
        """Join two control paths."""
        if a.dead and b.dead:
            return a
        if a.dead:
            return b
        if b.dead:
            return a
        ca = a.stack and is_cond(a.stack[-1])
        cb = b.stack and is_cond(b.stack[-1])
        if a.depth() != b.depth() or ca or cb:
            if a.rdepth != b.rdepth:
                la = a.stack and is_lit(a.stack[-1])
                lb = b.stack and is_lit(b.stack[-1])
                if la and lb and a.stack[-1][1] != b.stack[-1][1]:
                    raise Bail('return stack depends on a flag')
                self.report(line, 'rstack',
                            '%s: paths leave different return stack depths'
                            % what)
                raise Report()

            def flag_depths(s_):
                top = s_.stack[-1] if s_.stack else None
                dd = s_.depth()
                if is_lit(top):
                    return (dd, None) if top[1] else (None, dd)
                if is_cond(top):
                    return (dd + top[1], dd + top[2])
                return (dd, dd)
            fa, fb = flag_depths(a), flag_depths(b)
            res_d = []
            for k in (0, 1):
                vals = set(v for v in (fa[k], fb[k]) if v is not None)
                if len(vals) > 1:
                    self.report(line, 'branch',
                                '%s: paths leave different depths (%+d and'
                                ' %+d relative to entry)'
                                % (what, a.depth(), b.depth()))
                    raise Report()
                res_d.append(vals.pop() if vals else None)
            rt, rf = res_d
            res = a.copy()
            res.under = max(a.under, b.under)
            if rt is None or rf is None or rt == rf:
                dd = rt if rt is not None else rf
                top = OPAQUE
                if rt is None:
                    top = LIT_FALSE
                elif rf is None:
                    top = LIT_TRUE
                res.stack = [OPAQUE] * (dd + res.under)
                if res.stack:
                    res.stack[-1] = top
                return res
            base = min(rt, rf)
            res.stack = [OPAQUE] * (base + res.under)
            if not res.stack:
                raise Bail('flag below the starting depth')
            res.stack[-1] = ('cond', rt - base, rf - base)
            return res
        if a.rdepth != b.rdepth:
            self.report(line, 'rstack',
                        '%s: paths leave different return stack depths'
                        % what)
            raise Report()
        # keep the common shape; tags only where both agree
        res = a.copy()
        if len(a.stack) != len(b.stack):
            n = min(len(a.stack), len(b.stack))
            res.stack = [OPAQUE] * 0
            res.under = max(a.under, b.under)
            res.stack = [OPAQUE] * (a.depth() + res.under)
        else:
            res.stack = [x if x == y else OPAQUE
                         for x, y in zip(a.stack, b.stack)]
        return res

    def find_matching(self, toks, i, end, mids=()):
        """From toks[i] (an opener) find its closer; returns (mid_indices,
        close_index).  Nesting follows all control words."""
        depth = 0
        mids_found = []
        j = i
        while j < end:
            x = toks[j].text
            if x in ('if', 'begin', 'do', '?do', 'case', '[:', 'of'):
                depth += 1
            elif x in ('then', 'until', 'again', 'repeat', 'loop', '+loop',
                       'endcase', ';]', 'endof'):
                depth -= 1
                if depth == 0:
                    return mids_found, j
            elif depth == 1 and x in mids:
                mids_found.append(j)
            j += 1
        raise Bail('unbalanced control structure')

    def _run(self, toks, i, end, st, locals_, do_depth):
        """Interpret toks[i:end] from state st; returns the state after."""
        d = self.d
        while i < end:
            t = toks[i]
            x = t.text
            if st.dead:
                # skip to end of this sequence
                return st
            if self.trace is not None and x != '(':
                print('  %5d  depth %+d  rstack %+d   %s'
                      % (t.line, st.depth(), st.rdepth, x))
            # ---- comments and compile-time brackets
            if x == '(':
                i += 1
                continue
            if x == '[':
                j = i + 1
                while j < end and toks[j].text != ']':
                    j += 1
                if j >= end:
                    raise Bail('unclosed [')
                i = j + 1
                continue
            if x == 'literal':
                st.push()
                i += 1
                continue
            if x == '2literal':
                st.pushn(2)
                i += 1
                continue
            if x in ('[if]', '[else]', '[then]', '[ifdef]', '[ifndef]',
                     '[defined]', '[undefined]'):
                raise Bail('conditional compilation')
            if x in IMMEDIATE_UNKNOWN or x in ('immediate', 'recurse'):
                if x == 'recurse' and d.declared is not None:
                    self.apply(st, d.declared, t)
                    i += 1
                    continue
                raise Bail('construct not modelled: ' + x)
            # ---- locals
            if x == '{':
                j = i + 1
                names = []
                dbl = False
                addr = False
                seen_dash = False
                while j < end and toks[j].text != '}':
                    y = toks[j].text
                    if y == '--':
                        seen_dash = True
                    elif not seen_dash:
                        if y in ('D:', 'd:'):
                            dbl = True
                        elif y == 'W:':
                            pass
                        elif y == 'W^':
                            addr = True
                        elif y == 'D^':
                            dbl = True
                            addr = True
                        elif y.endswith(':') and len(y) > 1:
                            raise Bail('typed local ' + y)
                        else:
                            names.append((y, 2 if dbl else 1,
                                          1 if addr else (2 if dbl else 1)))
                            dbl = False
                            addr = False
                    j += 1
                if j >= end:
                    raise Bail('unclosed {')
                if st.rdepth != 0:
                    self.report(t.line, 'locals-rstack',
                                'locals declared with %d cell(s) on the'
                                ' return stack' % st.rdepth)
                for (nm, cells, refcells) in reversed(names):
                    if nm in BUILTIN:
                        d.notes.append((t.line, 'shadow',
                                        'local %s hides the word %s for the'
                                        ' rest of the definition' % (nm, nm)))
                    vals = st.popn(cells)
                    if any(is_cond(v) for v in vals):
                        raise Bail('conditional value stored in a local')
                    locals_[nm] = (cells, refcells)
                i = j + 1
                continue
            if x in ('to', '+to') and i + 1 < end:
                nm = toks[i + 1].text
                if nm in locals_:
                    st.popn(locals_[nm][0])
                    if st.rdepth != 0:
                        self.report(t.line, 'locals-rstack',
                                    'local %s set with %d cell(s) on the'
                                    ' return stack' % (nm, st.rdepth))
                elif nm in self.values2:
                    st.popn(2)
                else:
                    st.popn(1)
                i += 2
                continue
            if x in locals_ and t not in self.word_uses:
                st.pushn(locals_[x][1])
                if st.rdepth != 0:
                    self.report(t.line, 'locals-rstack',
                                'local %s used with %d cell(s) on the'
                                ' return stack' % (x, st.rdepth))
                i += 1
                continue
            # ---- literals
            nc = number_cells(x)
            if nc and not NUM_RE.match(x) \
                    and (x in self.words or x in BUILTIN):
                nc = 0
            if nc:
                if nc == 1 and x in ('0', '-1'):
                    st.push(LIT_FALSE if x == '0' else LIT_TRUE)
                else:
                    st.pushn(nc)
                i += 1
                continue
            if x in ('true', 'false') and x not in locals_:
                st.push(LIT_TRUE if x == 'true' else LIT_FALSE)
                i += 1
                continue
            if x in STRING_WORDS:
                k = STRING_WORDS[x]
                if k < 0:
                    raise Bail('abort"')
                st.pushn(k)
                i += 1
                continue
            if x in ('char', '[char]'):
                st.push()
                i += 2
                continue
            if x in ("'", "[']"):
                if i + 1 >= end:
                    raise Bail('tick at end')
                nm = toks[i + 1].text
                # ['] x ?raise never returns
                if i + 2 < end and toks[i + 2].text == '?raise':
                    st.dead = True
                    return st
                kind, eff = self.lookup(nm, d.file, t.line)
                if kind == 'ok' and eff.cond is None:
                    st.push(('xt', eff.n_out - eff.n_in, eff.n_in))
                else:
                    st.push(('xt', None, None))
                i += 2
                continue
            if x in ('averts', 'triggers'):
                v = st.pop()
                if is_cond(v):
                    raise Bail('conditional value consumed by ' + x)
                i += 2
                continue
            # ---- quotations
            if x == '[:':
                mids, close = self.find_matching(toks, i, end)
                if toks[close].text != ';]':
                    raise Bail('unbalanced quotation')
                sub_locals = dict(locals_)
                sub = State(0)
                saved_exits = self.exits
                self.exits = []
                body_end = self._run(toks, i + 1, close, sub, sub_locals, 0)
                sub_exits = self.exits
                self.exits = saved_exits
                if not body_end.dead:
                    sub_exits.append((toks[close].line, body_end, 'end'))
                deltas = set()
                unders = 0
                for (_, s, _) in sub_exits:
                    if s.rdepth != 0:
                        self.report(toks[close].line, 'rstack',
                                    'quotation leaves return stack off by %+d'
                                    % s.rdepth)
                    if s.stack and is_cond(s.stack[-1]):
                        deltas.add(None)
                    else:
                        deltas.add(s.depth())
                    unders = max(unders, s.under)
                if len(deltas) > 1 and None not in deltas:
                    self.report(t.line, 'exits',
                                'quotation exits leave different depths: %s'
                                % ', '.join('%+d' % p for p in
                                            sorted(deltas)))
                    raise Report()
                if len(deltas) == 1 and None not in deltas:
                    st.push(('xt', deltas.pop(), unders))
                else:
                    st.push(('xt', None, None))
                i = close + 1
                continue
            # ---- control flow
            if x == 'if':
                mids, close = self.find_matching(toks, i, end,
                                                 mids=('else',))
                if toks[close].text != 'then':
                    raise Bail('if without then')
                flag = st.pop()
                tstate, fstate = split_flag(st, flag)
                if mids:
                    e = mids[0]
                    tstate = self._run(toks, i + 1, e, tstate, locals_,
                                       do_depth)
                    fstate = self._run(toks, e + 1, close, fstate, locals_,
                                       do_depth)
                else:
                    tstate = self._run(toks, i + 1, close, tstate, locals_,
                                       do_depth)
                st = self.merge(tstate, fstate, toks[close].line,
                                'if at line %d' % t.line)
                i = close + 1
                continue
            if x == 'begin':
                mids, close = self.find_matching(toks, i, end,
                                                 mids=('while',))
                cx = toks[close].text
                d0, r0 = st.depth(), st.rdepth
                if cx == 'until' and not mids:
                    body = self._run(toks, i + 1, close, st.copy(), locals_,
                                     do_depth)
                    if body.dead:
                        st = body
                    else:
                        flag = body.pop()
                        body, again_state = split_flag(body, flag)
                        self.check_loop(again_state, d0, r0,
                                        toks[close].line,
                                        'begin at line %d ... until' % t.line)
                        st = body
                    i = close + 1
                    continue
                if cx == 'again' and not mids:
                    body = self._run(toks, i + 1, close, st.copy(), locals_,
                                     do_depth)
                    if not body.dead:
                        self.check_loop(body, d0, r0, toks[close].line,
                                        'begin at line %d ... again' % t.line)
                    st = body.copy()
                    st.dead = True
                    i = close + 1
                    continue
                if cx == 'repeat' and len(mids) == 1:
                    w = mids[0]
                    cond = self._run(toks, i + 1, w, st.copy(), locals_,
                                     do_depth)
                    if cond.dead:
                        st = cond
                        i = close + 1
                        continue
                    flag = cond.pop()
                    body, after = split_flag(cond, flag)
                    body = self._run(toks, w + 1, close, body, locals_,
                                     do_depth)
                    if not body.dead:
                        self.check_loop(body, d0, r0, toks[close].line,
                                        'begin at line %d ... while ... repeat'
                                        % t.line)
                    st = after
                    i = close + 1
                    continue
                raise Bail('loop form not modelled')
            if x in ('do', '?do'):
                mids, close = self.find_matching(toks, i, end)
                cx = toks[close].text
                if cx not in ('loop', '+loop'):
                    raise Bail('do without loop')
                vals = st.popn(2)
                if any(is_cond(v) for v in vals):
                    raise Bail('conditional value at do')
                d0, r0 = st.depth(), st.rdepth
                body = self._run(toks, i + 1, close, st.copy(), locals_,
                                 do_depth + 1)
                if not body.dead:
                    if cx == '+loop':
                        body.pop()
                    self.check_loop(body, d0, r0, toks[close].line,
                                    'do at line %d ... %s' % (t.line, cx))
                # after the loop the stack is as before it
                i = close + 1
                continue
            if x == 'case':
                mids, close = self.find_matching(toks, i, end)
                if toks[close].text != 'endcase':
                    raise Bail('case without endcase')
                st = self.run_case(toks, i, close, st, locals_, do_depth)
                i = close + 1
                continue
            if x in ('then', 'else', 'until', 'again', 'while', 'repeat',
                     'loop', '+loop', 'of', 'endof', 'endcase', ';]'):
                raise Bail('stray ' + x)
            if x == 'unloop':
                i += 1          # a no-op in zeptoforth
                continue
            if x == 'leave':
                st = st.copy()
                st.dead = True
                return st
            if x == 'exit':
                self.exits.append((t.line, st.copy(), 'exit'))
                st = st.copy()
                st.dead = True
                return st
            # ---- return stack
            if x == '>r':
                v = st.pop()
                if is_cond(v):
                    raise Bail('conditional value to return stack')
                st.rdepth += 1
                i += 1
                continue
            if x == 'r>':
                st.push()
                st.rdepth -= 1
                i += 1
                continue
            if x == 'r@':
                st.push()
                i += 1
                continue
            if x == 'rdrop':
                st.rdepth -= 1
                i += 1
                continue
            if x == '2>r':
                st.popn(2)
                st.rdepth += 2
                i += 1
                continue
            if x == '2r>':
                st.pushn(2)
                st.rdepth -= 2
                i += 1
                continue
            if x == '2r@':
                st.pushn(2)
                i += 1
                continue
            # ---- stack words that carry tags
            if x == 'dup':
                v = st.pop()
                if is_cond(v):
                    raise Bail('dup of conditional value')
                if v is OPAQUE:
                    v = new_same()
                st.push(v)
                st.push(v)
                i += 1
                continue
            if x == 'drop':
                v = st.pop()
                if is_cond(v):
                    raise Bail('drop of conditional value')
                i += 1
                continue
            if x == 'swap':
                a = st.pop()
                b = st.pop()
                if is_cond(a) or is_cond(b):
                    raise Bail('swap of conditional value')
                st.push(a)
                st.push(b)
                i += 1
                continue
            if x == 'over':
                a = st.pop()
                b = st.pop()
                if is_cond(a) or is_cond(b):
                    raise Bail('over of conditional value')
                st.push(b)
                st.push(a)
                st.push(b)
                i += 1
                continue
            if x == 'nip':
                a = st.pop()
                b = st.pop()
                if is_cond(b):
                    raise Bail('nip of conditional value')
                st.push(a)
                i += 1
                continue
            if x == '?dup':
                v = st.pop()
                if is_cond(v):
                    st.push(('cond', v[1] + 1, v[2], True))
                else:
                    st.push(('cond', 1, 0, True))
                i += 1
                continue
            if x in ('0=', 'not') and st.stack and is_cond(st.stack[-1]):
                v = st.pop()
                st.push(('cond', v[2], v[1]))
                i += 1
                continue
            if x in ('0=', 'not') and st.stack and is_lit(st.stack[-1]):
                v = st.pop()
                st.push(LIT_FALSE if v[1] else LIT_TRUE)
                i += 1
                continue
            if x in ('0<>',) and st.stack and is_cond(st.stack[-1]):
                i += 1
                continue
            if x == '?raise':
                v = st.pop()
                if is_cond(v):
                    st.pushn(v[2])      # it returns only when the flag is 0
                elif is_xt(v) or (is_lit(v) and v[1]):
                    st = st.copy()      # never 0, so it always raises
                    st.dead = True
                    return st
                i += 1
                continue
            if x in NORETURN:
                st = st.copy()
                st.dead = True
                return st
            # ---- combinators
            if x in COMBINATORS:
                pops, xtpos, gives, pushes = COMBINATORS[x]
                vals = st.popn(pops + 1)        # top first
                xt = vals[xtpos]
                if any(is_cond(v) for v in vals):
                    raise Bail('conditional value at ' + x)
                if not is_xt(xt) or xt[1] is None:
                    raise Bail('effect of executed word not known at ' + x)
                st.pushn(gives)
                need = xt[2] or 0
                if x == 'try':
                    # 0 and the word's results, or the exception with the
                    # stack pointer back where it was before the word ran
                    delta = xt[1]
                    if delta <= 0:
                        st.popn(need)
                        st.pushn(need + delta)
                        st.push(('cond', -delta, 0))
                    else:
                        st.push(('cond', 0, delta))
                    i += 1
                    continue
                # apply the quotation: consumes `need`, leaves need + delta
                st.popn(need)
                st.pushn(need + xt[1])
                st.pushn(pushes)
                i += 1
                continue
            # ---- ordinary words
            kind, eff = self.lookup(x, d.file, t.line)
            if kind != 'ok':
                raise Bail(eff)
            self.apply(st, eff, t)
            i += 1
        return st

    def apply(self, st, eff, t):
        vals = st.popn(eff.n_in)
        for v in vals:
            if is_cond(v):
                raise Bail('conditional value consumed by ' + t.text)
            if is_xt(v) and v[1] not in (0, None):
                raise Bail('quotation with a stack effect passed to '
                           + t.text)
            if is_xt(v) and v[1] is None:
                raise Bail('quotation of unknown effect passed to ' + t.text)
        st.pushn(eff.n_out)
        if eff.cond:
            st.pop() if eff.n_out > 0 else None
            st.push(cond_of(eff.cond[0], eff.cond[1]))
            if eff.n_out == 0:
                raise Bail('conditional effect with no flag')

    def check_loop(self, body, d0, r0, line, what):
        if body.depth() != d0:
            self.report(line, 'loop',
                        '%s: each pass changes the depth by %+d'
                        % (what, body.depth() - d0))
            raise Report()
        if body.rdepth != r0:
            self.report(line, 'rstack',
                        '%s: each pass changes the return stack by %+d'
                        % (what, body.rdepth - r0))
            raise Report()

    def run_case(self, toks, i, close, st, locals_, do_depth):
        """case ... of ... endof ... endcase with the selector on top."""
        # split into clauses at depth 1
        j = i + 1
        depth = 0
        clauses = []        # (start_of_test, of_index, endof_index)
        seg_start = i + 1
        of_idx = None
        while j < close:
            x = toks[j].text
            if x in ('if', 'begin', 'do', '?do', 'case', '[:'):
                depth += 1
            elif x in ('then', 'until', 'again', 'repeat', 'loop', '+loop',
                       'endcase', ';]'):
                depth -= 1
            elif depth == 0 and x == 'of':
                of_idx = j
            elif depth == 0 and x == 'endof':
                if of_idx is None:
                    raise Bail('endof without of')
                clauses.append((seg_start, of_idx, j))
                seg_start = j + 1
                of_idx = None
            j += 1
        if of_idx is not None:
            raise Bail('of without endof')
        if st.stack and is_cond(st.stack[-1]):
            raise Bail('conditional value as case selector')
        results = []
        base = st.copy()
        for (ts, oi, ei) in clauses:
            test = self._run(toks, ts, oi, base.copy(), locals_, do_depth)
            if test.dead:
                continue
            if test.depth() != base.depth() + 1:
                self.report(toks[oi].line, 'case',
                            'of at line %d: test leaves depth %+d, expected'
                            ' selector plus one value'
                            % (toks[oi].line, test.depth() - base.depth()))
                raise Report()
            test.popn(2)            # test value and selector
            body = self._run(toks, oi + 1, ei, test, locals_, do_depth)
            results.append((toks[ei].line, body))
        dflt = self._run(toks, seg_start, close, base.copy(), locals_,
                         do_depth)
        if not dflt.dead:
            v = dflt.pop()          # endcase drops the selector
            if is_cond(v):
                raise Bail('conditional value at endcase')
        if seg_start == close and results:
            # no default clause: taken as a case that lists every value
            # it can be given
            dflt.dead = True
        out = dflt
        for (line, body) in results:
            out = self.merge(out, body, line,
                             'case at line %d' % toks[i].line)
        return out


# ----------------------------------------------------------------------
# Driver
# ----------------------------------------------------------------------

DOC_HEAD = re.compile(r'^#####\s+`([^`]+)`\s*$')


def load_docs(root, words):
    ddir = os.path.join(root, 'docs')
    for base, _, files in os.walk(ddir):
        for fn in files:
            if not fn.endswith('.md'):
                continue
            path = os.path.join(base, fn)
            try:
                lines = open(path, encoding='utf-8',
                             errors='replace').read().split('\n')
            except OSError:
                continue
            for k, line in enumerate(lines):
                m = DOC_HEAD.match(line)
                if not m:
                    continue
                name = m.group(1)
                for nxt in lines[k + 1:k + 3]:
                    s = nxt.strip()
                    if s.startswith('(') and s.endswith(')'):
                        eff = parse_effect(s[1:-1])
                        words[name].append((os.path.relpath(path, root), k + 1,
                                            eff, 'doc'))
                        break


EFFECT_LINE = re.compile(r'^(\S+)\s+\((.*)\)\s*$')


def load_effects(path):
    """Read stack effects given by hand, one per line as
    name ( before -- after ).  They take precedence over everything
    else known about the name.  Blank lines and lines starting with a
    backslash are ignored."""
    given = {}
    for ln, line in enumerate(open(path, encoding='utf-8'), 1):
        line = line.strip()
        if not line or line.startswith('\\'):
            continue
        m = EFFECT_LINE.match(line)
        eff = parse_effect(m.group(2)) if m else None
        if eff is None:
            sys.exit('%s:%d: expected  name ( before -- after )'
                     % (path, ln))
        given[m.group(1)] = eff
    return given


def promote_shadows(an, defs):
    """A local named after a core word hides that word.  Where a
    definition with such a local is reported, and is clean when one use of
    the name is read as the word instead, say so: the word was probably
    meant somewhere."""
    for d in defs:
        if not (d.notes and d.reports):
            continue
        names = set(m.split()[1] for (_, _, m) in d.notes)
        close = next((k for k, t in enumerate(d.toks) if t.text == '}'), 0)
        uses = [t for t in d.toks[close + 1:] if t.text in names]
        saved = (d.reports, d.notes, d.status, d.inferred)
        hits = []
        for t in uses:
            an.word_uses = (t,)
            an.analyze(d)
            if d.status == 'ok' and not d.reports:
                hits.append(t)
        an.word_uses = ()
        d.reports, d.notes, d.status, d.inferred = saved
        for name in sorted(set(t.text for t in hits)):
            d.reports.append((d.line, 'shadowed',
                              'balances if one use of %s is the word and'
                              ' not the local of that name' % name))


def read_baseline(path):
    """The report keys recorded in a baseline file.  Lines starting with #
    are comments."""
    try:
        with open(path, encoding='utf-8') as f:
            lines = [line.rstrip('\n') for line in f]
    except FileNotFoundError:
        sys.exit('%s: no such baseline; write one with --write-baseline %s'
                 % (path, path))
    return set(k for k in lines if k and not k.startswith('#'))


def write_baseline(path, keys):
    with open(path, 'w', encoding='utf-8') as f:
        f.write('# stackcheck baseline: file, definition and kind of each'
                ' report accepted\n# as known.  Written by'
                ' stackcheck.py --write-baseline; do not edit by hand.\n')
        for k in sorted(keys):
            f.write(k + '\n')


def github_escape(text, is_property=False):
    """Escape text for a GitHub Actions workflow command."""
    text = text.replace('%', '%25').replace('\r', '%0D').replace('\n', '%0A')
    if is_property:
        text = text.replace(':', '%3A').replace(',', '%2C')
    return text


def print_github(shown):
    """Print each report as a workflow command, which GitHub shows against
    the line of the file in a pull request and in the run summary."""
    for (path, ln, kind, name, msg) in shown:
        title = 'stackcheck %s%s' % (kind, ': ' + name if name else '')
        print('::warning file=%s,line=%d,title=%s::%s'
              % (github_escape(path, True), ln, github_escape(title, True),
                 github_escape(msg)))


def write_github_summary(path, counts, shown, hidden, stale):
    """Append the result to the run summary page as Markdown."""
    with open(path, 'a', encoding='utf-8') as f:
        f.write('### stackcheck\n\n')
        f.write('%d definitions: %d clean, %d reported, %d skipped.\n\n'
                % counts)
        f.write('New reports: **%d**. In the baseline: %d.\n'
                % (len(shown), hidden))
        if stale:
            f.write('\nBaseline entries no longer reported: %d.'
                    ' Rewrite the baseline to drop them.\n' % stale)
        if shown:
            f.write('\n| Location | Kind | Definition | Report |\n'
                    '| --- | --- | --- | --- |\n')
            for (file, ln, kind, name, msg) in shown:
                f.write('| `%s:%d` | %s | `%s` | %s |\n'
                        % (file, ln, kind, name, msg.replace('|', '\\|')))


def report_key(file, name, kind):
    """What identifies a report from one run to the next.  Line numbers
    are left out, as they move whenever the file above them is edited."""
    return '%s\t%s\t%s' % (file, name, kind)


def main():
    import argparse
    ap = argparse.ArgumentParser(
        description='Follow the data stack through every definition in the'
        ' .fs files under each PATH and print the definitions whose body'
        ' contradicts its stack comment or is unbalanced.  Run from the'
        ' root of a zeptoforth tree: stack effects are also read from'
        ' docs/words/.',
        epilog='Exit status is 1 when anything is reported, otherwise 0.')
    ap.add_argument('paths', nargs='*', metavar='PATH',
                    help='files or directories (default: src extra test)')
    ap.add_argument('--json', metavar='FILE',
                    help='also write reports and skipped definitions as JSON')
    ap.add_argument('--kind', action='append', metavar='KIND',
                    help='report only this kind; may be repeated (effect,'
                    ' branch, loop, rstack, exits, locals-rstack,'
                    ' method-comment, unterminated-string, shadowed).  shadow, a'
                    ' local named after a core word, is shown only when'
                    ' asked for like this.')
    ap.add_argument('--exclude', action='append', metavar='TEXT', default=[],
                    help='leave out reports for paths containing TEXT; may'
                    ' be repeated.  The files are still read for their'
                    ' stack comments.')
    ap.add_argument('--effects', metavar='FILE', action='append', default=[],
                    help='stack effects for words the checker cannot work'
                    ' out, one per line as  name ( before -- after ); may'
                    ' be repeated')
    ap.add_argument('--baseline', metavar='FILE',
                    help='leave out the reports recorded in FILE, so that'
                    ' only new ones are printed')
    ap.add_argument('--write-baseline', metavar='FILE',
                    help='record every report of this run in FILE')
    ap.add_argument('--format', choices=('text', 'github'), default='text',
                    help='github: also print each report as a GitHub'
                    ' Actions annotation')
    ap.add_argument('--trace', metavar='NAME',
                    help='print the depth before each word of the'
                    ' definitions called NAME, and what was concluded')
    ap.add_argument('--skipped', action='store_true',
                    help='list the skipped definitions and why')
    opts = ap.parse_args()
    out_json = opts.json
    root = os.getcwd()
    paths = []
    targets = opts.paths or ROOT_DIRS
    for tgt in targets:
        if os.path.isfile(tgt):
            paths.append(tgt)
            continue
        for base, _, files in os.walk(tgt):
            for fn in sorted(files):
                if fn.endswith('.fs'):
                    paths.append(os.path.join(base, fn))
    paths.sort()
    problems = []
    defs = []
    words = defaultdict(list)
    values2 = set()
    load_docs(root, words)
    for p in paths:
        toks = tokenize(p, problems)
        scan_file(p, toks, defs, words, values2)
    # declared effects of colon definitions
    for d in defs:
        d.declared = parse_effect(d.comment)
        # a definition whose body starts with locals may carry its effect
        # there instead
        if d.declared is None and d.comment is None and d.toks \
                and d.toks[0].text == '{':
            body = []
            for t in d.toks[1:]:
                if t.text == '}':
                    break
                body.append(t.text)
            d.declared = parse_effect(' '.join(body))
        if not d.is_noname:
            words[d.name].append((d.file, d.line, d.declared, 'colon'))
    # a method implementation with no comment of its own takes the
    # method's declared effect
    for d in defs:
        if d.is_noname and d.method and d.declared is None:
            effs = set()
            for (f, l, eff, kind) in words.get(d.method, []):
                if kind == 'method' and eff is not None:
                    effs.add(eff.key())
            if len(effs) == 1:
                k = effs.pop()
                d.declared = Effect(k[0], k[1], k[2], 'method ' + d.method)
    # a method's declaration against the comments on its implementations
    impls = defaultdict(list)
    for d in defs:
        if d.is_noname and d.method and d.comment is not None:
            e = parse_effect(d.comment)
            if e is not None:
                impls[d.method].append((d, e))
    for name, lst in impls.items():
        decl = [(k, c) for k, c in enumerate(words.get(name, []))
                if c[3] == 'method' and c[2] is not None]
        if not decl:
            continue
        keys = set(e.key() for (_, e) in lst)
        dkeys = set(c[2].key() for (_, c) in decl)
        if len(keys) == 1 and len(dkeys) == 1 and keys != dkeys:
            (k, c) = decl[0]
            d0, e0 = lst[0]
            problems.append((c[0], c[1], 'method-comment',
                             'method %s is declared ( %s ) but its %d'
                             ' implementation(s) are commented ( %s ),'
                             ' first at %s:%d'
                             % (name, c[2].src.strip(), len(lst),
                                e0.src.strip(), d0.file, d0.line)))
            for (k, c) in decl:
                words[name][k] = (c[0], c[1], e0, c[3])
    given = {}
    for path in opts.effects:
        given.update(load_effects(path))
    an = Analyzer(words, values2, given)
    # two passes, so that effects inferred for uncommented definitions in
    # the first are available to their callers in the second
    for rnd in range(8):
        for d in defs:
            an.analyze(d)
        changed = 0
        for d in defs:
            if d.is_noname:
                continue
            # an uncommented definition takes its computed effect; so
            # does one whose comment the body contradicts, so that the
            # contradiction is reported once and not again at every
            # caller.  Decided afresh each round: a comment that only
            # looked wrong because of a callee's wrong comment is taken
            # back once the callee has been put right.
            wrong = any(k == 'effect' for (_, k, _) in d.reports)
            other = any(k != 'effect' for (_, k, _) in d.reports)
            want = d.declared
            if d.inferred is not None and not other \
                    and (d.declared is None or wrong):
                want = d.inferred
            lst = words[d.name]
            for k, (f, l, eff, kind) in enumerate(lst):
                if f == d.file and l == d.line and kind == 'colon':
                    old = eff.key() if eff is not None else None
                    new = want.key() if want is not None else None
                    if old != new:
                        lst[k] = (f, l, want, kind)
                        changed += 1
        if not changed:
            break
    promote_shadows(an, defs)
    if opts.trace:
        an.trace = opts.trace
        for d in defs:
            base_name = d.name.replace(' (implementation)', '')
            if base_name != opts.trace:
                continue
            print('%s:%d: %s, comment ( %s )'
                  % (d.file, d.line, d.name, (d.comment or '').strip()))
            an.analyze(d)
            print('  -> %s%s' % (d.status,
                                 '' if not d.reports else ', reported:'))
            for (line, kind, msg) in d.reports:
                print('     %d: [%s] %s' % (line, kind, msg))
        an.trace = None
        return 0

    def wanted(path, kind):
        if opts.kind:
            if kind not in opts.kind:
                return False
        elif kind == 'shadow':
            return False        # a note, shown only when asked for
        return not any(x in path for x in opts.exclude)

    # everything reportable, as (path, line, kind, name, message)
    found = []
    for (path, ln, kind, msg) in problems:
        found.append((path, ln, kind, '', msg))
    for d in defs:
        for (line, kind, msg) in d.reports + d.notes:
            found.append((d.file, line, kind, d.name, msg))
    found.sort(key=lambda r: (r[0], r[1]))
    keys = set(report_key(r[0], r[3], r[2])
               for r in found if r[2] != 'shadow')
    if opts.write_baseline:
        write_baseline(opts.write_baseline, keys)
    known = set()
    if opts.baseline:
        known = read_baseline(opts.baseline)
    shown = [r for r in found if wanted(r[0], r[2])
             and report_key(r[0], r[3], r[2]) not in known]
    hidden = sum(1 for r in found if wanted(r[0], r[2])) - len(shown)

    total = len(defs)
    ok = sum(1 for d in defs if d.status == 'ok' and not d.reports)
    rep = [d for d in defs if d.reports]
    skipped = [d for d in defs if d.status and d.status.startswith('skipped')]
    reasons = defaultdict(int)
    for d in skipped:
        r = d.status[len('skipped: '):]
        r = re.sub(r': .*', '', r)
        reasons[r] += 1
    print('definitions: %d   clean: %d   reported: %d   skipped: %d'
          % (total, ok, len(rep), len(skipped)))
    for r, c in sorted(reasons.items(), key=lambda p: -p[1])[:12]:
        print('  skipped, %s: %d' % (r, c))
    by_kind = defaultdict(int)
    for r in shown:
        by_kind[r[2]] += 1
    print('reports shown: %d%s'
          % (len(shown), '   (%d more in the baseline)' % hidden
             if opts.baseline else ''))
    for k, c in sorted(by_kind.items(), key=lambda p: -p[1]):
        print('  %s: %d' % (k, c))
    # only a run over the whole tree can tell that an entry has gone
    stale = len(known - keys) if not opts.paths else 0
    if stale:
        print('baseline entries no longer reported: %d' % stale)
    print()
    for (path, ln, kind, name, msg) in shown:
        if name:
            print('%s:%d: [%s] %s: %s' % (path, ln, kind, name, msg))
        else:
            print('%s:%d: [%s] %s' % (path, ln, kind, msg))
    if opts.format == 'github':
        print_github(shown)
        summary = os.environ.get('GITHUB_STEP_SUMMARY')
        if summary:
            counts = (total, ok, len(rep), len(skipped))
            write_github_summary(summary, counts, shown, hidden, stale)
    if opts.skipped:
        print()
        for d in sorted(skipped, key=lambda d: (d.file, d.line)):
            if any(x in d.file for x in opts.exclude):
                continue
            print('%s:%d: skipped %s: %s'
                  % (d.file, d.line, d.name, d.status[len('skipped: '):]))
    if out_json:
        data = {
            'reports': [
                {'file': r[0], 'line': r[1], 'kind': r[2], 'name': r[3],
                 'msg': r[4]} for r in shown],
            'skipped': [
                {'file': d.file, 'line': d.line, 'name': d.name,
                 'why': d.status} for d in skipped],
        }
        json.dump(data, open(out_json, 'w'), indent=1)
    return 1 if shown else 0


if __name__ == '__main__':
    try:
        sys.exit(main())
    except BrokenPipeError:
        # the reader of a pipe went away, as with "| head"
        os.dup2(os.open(os.devnull, os.O_WRONLY), sys.stdout.fileno())
        sys.exit(1)
