#!/usr/bin/env python
"""
align_lyrics.py -- automatic word/syllable-level lyric timing for type!beat.

Given a song (mp3/wav/...) and its lyrics (plain text, or a line-level LRC),
produces:

  <stem>.lrc            line-level LRC (drop-in for the game's current LrcParser)
  <stem>.words.lrc      enhanced LRC with <mm:ss.xx> word tags
  <stem>.syllables.lrc  enhanced LRC with syllable-level tags (normalized text)
  <stem>.timing.json    rich word+syllable timings with confidence scores
  vocals.wav            the isolated vocals stem, 16 kHz mono (a --no-separate run writes none;
                        a --separate-only run writes nothing else)
  report.txt            QC report (vs reference times if available)

Pipeline:
  1. ffmpeg decode -> wav
  2. Demucs (htdemucs) two-stem separation -> isolated vocals   [cached]
  3. resample vocals to 16 kHz mono
  4. wav2vec2 CTC emissions via torchaudio MMS_FA, computed in overlapping
     chunks and stitched (full-song attention would blow up CPU RAM); since
     version 6 the posteriors of several such passes ("views", --quality)
     are averaged, and every view is cached in the work dir
  5. CTC Viterbi alignment of normalized lyric characters, with '*'
     wildcards between lines absorbing unlisted vocals
  6. anchoring:
       --anchors ref   (version 6) one banded whole-song alignment in which
                       each section's letters live inside [its stamp, the next
                       stamp), softened by a per-song stamp error model (lead,
                       late stamps, onset prior, per-line left walls) and an
                       even-pacing prior; unstamped lines join the section of
                       the stamped line above them and are placed by a section
                       graph; garbage paths are replaced by even pacing
       --anchors auto  (version 6) a duration-aware banded Viterbi over the
                       whole song, run twice around the song's measured pace;
                       lines without evidence are flagged "estimated"
       --anchors none  single global pass
       --vocal-mode estimated (version 7, a stamped file only, chosen per song)
                       no acoustic path: every line paced evenly from its
                       stamp plus the song's stamp lead
       (version 8)     the demucs child runs with PYTHONUTF8/PYTHONIOENCODING set, so a
                       non-Latin song title no longer kills the separation on Windows
       --evidence fused (version 10, opt-in; the default is version 9 unchanged)
                       English lyrics also get a second acoustic model: the QMUL
                       singing-trained phoneme CTC (Huang, Benetos, Ewert; DALI, MIT
                       licensed, 57 MB) on the same stem. Its evidence goes through the
                       same decoders (pseudo-letters, a constant '*' at -2 nats in stamped
                       modes), and inside the stamped decoder as a per-letter emission
                       product on the MMS_FA letters; --fuse median3 takes each word's
                       median start of the three paths (auto: the QMUL path alone).
                       --fuse qmul under stamps keeps version 9's start where the QMUL
                       path's is more than 5 s from it. Words
                       where the MMS_FA and QMUL paths disagree by more than 200 ms carry
                       "review": true. Other languages (--lyrics-language, else a
                       conservative English detector), missing dependencies (phonemizer,
                       espeakng-loader) or missing weights fall back to version 9 with a
                       logged reason. Measured on the ranked-map corpus in
                       bench/altmodels (RESULTS.md, results/exp_*.md).
       (version 11)    the fused path's espeak-ng start-up can no longer end the whole run.
                       espeak reads its data dir through the narrow (ANSI) C API, so on Windows
                       a data path with a non-ASCII character (an install under a user profile
                       named José) sent it to the default compiled into the espeakng-loader
                       wheel (D:/a/espeakng-loader/...) and then to C exit(1), which no except
                       or finally survives, so version 9 never took over. espeak_data_path
                       hands espeak an ASCII path (a versioned copy in a typebeat folder
                       under %ProgramData% when its own is not) or raises first, and
                       espeak_probe starts espeak in a child process before this one does,
                       so any start-up failure is the usual logged fall back to version 9.
                       Every output is unchanged.
       --separate-only (version 11, no lyrics needed) stops after step 3: the song is decoded
                       and separated exactly as an alignment run does it (same work-dir caches,
                       --demucs-model, --device, --threads) and only vocals.wav is written to
                       -o, no timing. The game runs it for imports that never align (line or
                       word stamps, TTML, blank maps), so the editor still gets a vocals waveform.
  7. char spans -> syllables (authored hyphens first, then the rules of the
     song's language: SYLLABLE_CUTS, JA_SYLLABLES, LANG_SYLLABLES; else pyphen
     + naive fallback) -> words -> lines; end times extended through sustained
     voiced audio (RMS gate); a validator repairs/rejects impossible output

Confidence: each word carries `score` = mean margin (0..1) between the
aligned char and the model's argmax at those frames. High = the model
actually hears this word here. `prob` = raw mean char probability.

Version 2 (2026-09-28), decided on the ranked-map corpus (84 maps, 20.6k
words, the maps' own timings as truth; see typebeat-lyriclab/bench):
  - ref windows lost their 0.75 s / 0.5 s slack: with slack, a line whose
    first syllables repeat the previous line's last ones latched onto that
    tail. Word starts within 200 ms of the map: 85% -> 90% (exact stamps),
    74% -> 87% (stamps 250 ms early, how mappers actually stamp).
  - ref mode no longer replaces a low-margin line by even pacing; the CTC
    path is kept. Even pacing was governing a third of all lines, most of
    which had usable evidence. The five maps it loses on are screamed or
    effect-heavy vocals; a detector for garbage paths is the follow-up.
  - accented letters are folded (è -> e) instead of dropped (which made "è"
    an untimed word and aligned "perché" as "perch").
  - authored hyphens are syllable boundaries ("pa-pa-ta-ta" aligns and splits
    at the hyphens); pyphen is only consulted for unhyphenated words.
  - runs of three or more identical letters collapse to one for ALIGNMENT
    only ("piiiiiii" -> "pi"); display text is untouched.
  - CTC emissions are cached in the work dir, so a re-run after nudging a
    stamp takes seconds instead of a model pass.
  - "pin the first word to its stamp" was measured and REJECTED: it only
    helps when stamps are exact acoustic onsets and hurts with human stamps.

Version 3 (2026-09-28): sparse anchors. ref mode no longer needs EVERY line
stamped (it used to fall back to auto on a single missing stamp): a stamped
line opens a section, the unstamped lines after it join that section, and the
section is aligned inside exactly [its stamp, the next stamp) as one CTC
target with '*' between its lines. A fully stamped file gives byte-identical
output to version 2. Ranked corpus (85 maps, 20.8k words), word starts within
200 ms with stamps 250 ms early: every line 88%, every second line 85%, every
fourth line 83%, no stamps (auto) 67%.

Version 4 (2026-09-28): garbage-path detector. ref mode still keeps the CTC
path, unless its SHAPE says the model found nothing (garbage_reasons): most
words sung one letter per frame ("crammed"), the whole line under 0.6x the
song's median time per letter ("fast"), or a stamped line whose path opens
0.8 s or more after its stamp while no slower than the median ("late", every
word piled at the far end of the window). Such a line is paced at the song's
median rate from its stamp PLUS the song's stamp lead (how late confident
lines start after their stamps: ~0 for exact stamps, ~250 ms for a mapper who
taps early) and flagged estimated. Without the lead, even pacing from an early
stamp lost on every map, the five effect-heavy ones included. A margin
threshold was measured and rejected again: at 0.03 it costs 1 point with exact
stamps and 2 to 6 with human ones. Shinigiwa Satellite (the worst of the five)
is NOT recovered: its wrong paths look like singing, spread at the song's pace.
Ranked corpus, word starts within 200 ms: exact 89.5% -> 90.2%, human 87.8% ->
88.0%, every second stamp 86.5% -> 86.9% (exact) / 85.5% -> 85.8% (human).

Version 5 (2026-09-29): soft even-pacing prior (backlog 325). After the unbiased pass has measured
the song's pace and stamp lead, every stamped section is aligned again with a log-prior on each
letter: free within 0.1 s of where even pacing from the stamp (plus the lead) puts it, then 0.5
nats per frame per second further, saturating 1 s beyond (realign_with_pacing_prior; version 5,
removed in version 6). The model's
evidence still wins wherever it is clear; the prior only settles paths the emissions barely
prefer, which is what Shinigiwa-class lines are: their wrong paths have a normal shape and a
margin a threshold cannot separate (backlog 302), but they sit inside a near-flat ridge of the
emissions. The prior runs on the per-position emission matrix (prior_columns; version 5, removed
in version 6): same Viterbi,
prob and margin still read off the unbiased emissions. Weight 0 reproduces version 4 exactly.
Ranked corpus (85 maps, 20.8k words), word starts within 200 ms: exact 90.2% -> 90.8%, human
88.0% -> 89.0%, every second stamp 86.9% -> 88.2% (exact) / 85.8% -> 86.7% (human), auto
byte-identical; a two-fold split by set tunes to the same setting and gains out of fold on every
variant. Shinigiwa Satellite 46% -> 51% (exact) / 46% -> 50% (human, where even pacing itself
tops out at 52%). REJECTED on the same data: a heavy prior recovers Shinigiwa (63% at weight 8,
76% when pacing fills the window) but costs 12 points or more corpus-wide, because most songs
sing unevenly and their evidence is just as quiet; gating the heavy prior by line margin, by song
margin or by how many nats it costs the path trades lines both ways again (the best gate reaches
Shinigiwa 56% for less corpus gain than no gate, and does not survive the split). An uncapped
prior wrecks slow choral maps (Locus Iste 54% -> 17%), hence the cap.

Version 6 (2026-09-30): new evidence and new decoders, two independent changes measured on the same
corpus (bench/exp/v6: PORTING.txt, EVIDENCE.txt, FINAL.txt). EVIDENCE: the emissions are the
average of the posteriors of several MMS_FA passes ("views") over the same audio instead of one pass.
The default tier (--quality fast) runs two passes of a dynamically int8-quantised copy of the model,
one on the stock 30 s chunk grid and one on a grid shifted by 15 s, so every chunk seam of one pass
is heard from inside a chunk by the other; int8 makes the two passes cost about what version 5's
single fp32 pass cost (1.1x at 6 threads, 0.9x at 2). --quality full averages eight views (four
chunk grids, a loudness-levelled copy of the stem and one shifted by 15 s, a 150 Hz high-passed copy,
the full mix) for about 4x the model time; --quality single is version 5's single fp32 pass. The
fused matrix keeps version 5's shape and its constant '*' column, so prob, margin and everything
downstream read it exactly as they read the single pass. DECODERS: stamped files (fully or sparsely
stamped) are aligned by ONE banded whole-song Viterbi instead of a forced alignment per window: each
section's letters live in [its stamp, the next stamp) softly, not exactly. A per-song stamp error
model measured on the section openers of a first pass sets the lead (how late confident lines start
after their stamps), an onset prior on each section's first letter, per-line left walls where an
opener is heard before its stamp and, when the confident openers say the stamps are LATE, opens every
section's left wall by that much; version 5's even-pacing prior is laid out syllable by syllable, and
an unstamped line inside a section is placed by a section graph (letter spacing costs, a soft minimum
gap between lines, confidently heard lines as anchors). Plain lyrics are aligned by a duration-aware
banded Viterbi: a first pass measures the song's pace in frames per letter, a second pass charges
in-line gaps, letter-to-letter skips and voiced audio swallowed by the '*' between lines at that pace
(the '*' charge only when the lyric sheet repeats its lines, so a chorus written once can still skip
its unlisted repeats), with a compaction guard against squeezing blind lines. Both decoders are
bounded in memory and time per call (linear in song length) and never raise: the stamped one falls
back to even pacing per section, the auto one to an even layout over the voiced audio. "estimated"
keeps its version 5 meaning in both modes (paced by a fallback, or an auto line whose letters' margin
is under 0.08). Ranked corpus (85 maps, 20.8k words), word starts within 200 ms, version 5 -> 6 on the
fast tier: exact stamps 90.84% -> 92.20%, human 88.97% -> 91.07%, every second stamp 88.21% -> 90.91%
(exact) / 86.69% -> 90.24% (human), every eighth human stamp 80.66% -> 86.52%, auto 66.76% -> 83.11%;
all 14 variants (13 stamped and auto) gain, on both halves of the corpus split by set id (half A the
even ids, half B the odd, the split every constant was tuned out of sample on), and every bootstrap
interval excludes 0. With evidence off (--quality single) the decoders alone give 91.69 / 90.58 / 90.00 / 89.10
/ 80.08 on the first five; full gives 92.75 / 92.01 / 91.57 / 91.11 / 85.50. Stamps 300 ms late (a
mapper stamping on reaction, never tuned on) go from 67.13% (version 5) to 82.34% (version 6 with
evidence off) and 82.41% (fast). REJECTED: the full mix as a
view of the middle tier (it helps one half of the corpus and not the other), a leading-edge bonus for
auto (moves one choral map, costs 0.58 pooled), letting a stamp's window spill with no margin (a trade
between exact and human stamps), a late-stamp call on 3 openers (false late calls on exact stamps).
Int8 output depends on the torch thread count and the quantised engine (about 0.3 nats per frame in
the low-probability classes, the per-frame argmax identical), which moves a score by up to about 0.5
points on a stamped variant and 1 on auto: noise, not a regression. The engine is part of each int8
view's cache name, the thread count deliberately is not (a re-run at another --threads reuses the
views on disk; the count that produced them is stored with them and reported). Where int8 cannot run (a GPU, or a torch build with no quantised
engine) the same views run in fp32, which scores the same at about twice the time. KNOWN FAILURE
MODES (measured, none a crash): voiced non-lyric audio before the vocals (a leaky or unseparated
intro) can pull plain lyrics into it, because the RMS voicing gate calls it sung (60 s of intro before
the song: auto loses about 4 points of its own score, 5 to 7 maps collapse; stamped files are
unaffected; a 136 s voiced intro collapses Mili's Between Two Worlds on fused evidence); an
abbreviated lyric sheet (each chorus written once) gains about +6 instead of +14 in auto; the free
leading '*' lets an unheard slow opening drift late (slow choral songs); the voiced '*' can drag
unstamped lines across a long instrumental inside a sparse section. Inputs with more words than the
audio has milliseconds still fail the output validator, as they must.

Version 7 (2026-10-02): --vocal-mode estimated (backlog 354), a mapper-chosen per-song mode for
vocals the acoustic model cannot follow. Every line of a stamped file is paced evenly from its stamp
plus the song's stamp lead at the song's median letter length (align_estimated_mode); the emissions
are read only by the stamped decoder's unbiased first pass, for those two numbers, and no CTC path is
kept. It is never a default and never an automatic fallback: on the ranked corpus (85 maps, 20.8k
words, single-tier emissions, word starts within 200 ms) it scores 60.66% under exact stamps against
the stamped decoder's 91.69%, and 56.02% against 90.58% under human stamps. Its case is the
Shinigiwa class: Shinigiwa Satellite 55.0% -> 75.2% (exact) and 51.3% -> 59.3% (human), where backlog
346 measured version 5's even-pacing oracle at 71.9% and about 52%; Now Is Gold 57.3% -> 59.1% exact
but 54.3% -> 52.4% human, so its value tracks stamp quality. The first pass earns its cost: without
it (80 ms a letter, no lead) Shinigiwa falls to 54.6% (exact) and 10.9% (human). Without the flag
every output is version 6's; the version is bumped so the game knows the flag exists.

Version 12 (2026-11-13): --engine w2vbert, the default. The letter evidence is a model trained on
full mixes (mrfakename/w2v-bert-2.0-music-lyrics-ctc, MIT), read from the song as it is through the
same decoders, with the crammed-line test off and the model's start lag removed; see the notes
above W2VBERT_REPO. --engine mms is version 11, and the fallback when the transformers package or
the model's files are missing. Needs transformers (setup installs it); 2.3 GB of weights once.

Version 14 (2026-12-20): on the processor (--device cpu), the timing model runs CONVERTED, through
ONNX Runtime: the same weights in another format (MODEL_FILES, ONNX_CONVERSION), about a third
faster than the published model in PyTorch. The alignment is the same to rounding: no word of 1,012
moved on the owner's PC and none of 6,182 in the trial's container (typebeat-lyriclab,
bench/onnx_trial). Setup installs onnxruntime and fetches the converted model in place of the
published one, and once it is in place and checked the published model (2.3 GB) is deleted. Without
onnxruntime (a platform with no wheel), or whenever the converted model cannot be fetched or fails,
the run is the PyTorch one of version 13, fetching the published model again if it has to. A GPU
run (--device cuda) is unchanged.

Also version 14: on a graphics card through WebGPU, where the installed ONNX Runtime has it (setup
installs its WebGPU build on Windows x64, Apple Silicon Macs and Linux x64). Each run first gives the
card a short fixed clip and keeps it only if its answer matches the processor's and it is clearly
faster (card_or_processor); otherwise, and whenever the card fails during the run, the processor
does the work. NVIDIA installs keep their CUDA build of PyTorch.

Also version 14: Demucs on the graphics card the same way, in its own install (setup installs the
WebGPU build there too, where it exists, with the converted network). Its Fourier transforms stay in
PyTorch and its own chunking drives the converted network (demucs_on_card); the card is checked on
a fixed clip against the published model before each separation, and the separation is Demucs on
the processor as before whenever the card is missing, fails the check or fails during the run.

Version 15 (2026-12-22): setup installs exact package versions only, each checked against its hash
(packages.lock and the torch lock files), and an update renews ffmpeg with them. ffmpeg is told to
read audio formats only, so a file that merely calls itself a song cannot make it open other files
(ensure_wav). The alignment is version 14's.

Version 16: word and inner syllable starts are placed by a small network that reads the timing model's
hidden states and the mix's loudness (START_REFINER, BOUNDARY_HEAD) instead of a fixed lag per first
sound, and plain lyrics are decoded with values fitted on the full mix (W2V_SET 2). The timing model
answers for 18 s of the song at a time where it answered for 26. On the processor it runs on 8 bit
weights (PROCESSOR_INT8, 589 MB); for a graphics card its weights are downloaded in half precision
(CONVERTED_WEIGHTS); a card that cannot be used is found out before any weights are fetched or opened
(CARD_VERDICT); and an install that has found no card, or only a software one, for a week or more
deletes version 15's 2.3 GB weights once the 8 bit ones have aligned a song (retire_shipped_weights).
Songs the import gives as Japanese are cut into kana sounds and those in Russian, Bulgarian and the
like on their vowels (JA_SYLLABLES, LANG_SYLLABLES), English words are cut by how a pronouncing
dictionary says them (SYLLABLE_CUTS), and timing.json no longer marks a line as "estimated"
(MARK_ESTIMATED; what is said about that mark above is of the versions before). Demucs
runs in this process on the processor. The rest is run time alone, with the same output: DECODE_LEAN,
THREADS_AUTO, LEAN_IMPORTS, FFMPEG_MODE, FILES_WHEN_NEEDED. Each of these is a constant that can be
set back to what version 15 does.
"""

import os
import sys


# Thread count when --threads is absent. None: 8, as version 14. "logical": the number of processors
# this process may run on, at most THREADS_CAP, for every pool (OpenMP, BLAS, torch, ONNX Runtime).
# The converted model only: vocal isolation, the published model and the version 11 engine keep 8.
THREADS_AUTO = "logical"
THREADS_CAP = 8


def default_threads():
    """Threads when --threads is absent (THREADS_AUTO). Standard library only."""
    if THREADS_AUTO is None:
        return 8
    try:
        n = len(os.sched_getaffinity(0))
    except (AttributeError, OSError):
        n = os.cpu_count() or 8
    return max(1, min(THREADS_CAP, n))


def argv_threads(argv):
    """The --threads value on a command line, read before argparse runs (see below); None when it
    is absent or not a whole number (argparse then reports the error itself). Pure."""
    for i, a in enumerate(argv):
        v = argv[i + 1] if a == "--threads" and i + 1 < len(argv) else (a[10:] if a.startswith("--threads=") else None)
        if v is not None:
            return v if v.isdigit() else None
    return None


# The OpenMP / BLAS pools size themselves from these when their library loads, and numpy loads below,
# at import time. Run as a script, the command line's --threads (default 8) is therefore applied HERE,
# before argparse, as version 5 applied it by importing numpy only inside main; main sets it again
# before torch loads. Imported as a module (the lab scripts), the caller's environment wins and 8 is
# only the default.
if __name__ == "__main__":
    os.environ["OMP_NUM_THREADS"] = os.environ["MKL_NUM_THREADS"] = argv_threads(sys.argv[1:]) or (
        "8" if THREADS_AUTO is None or "--separate-only" in sys.argv[1:] else str(default_threads()))
else:
    os.environ.setdefault("OMP_NUM_THREADS", "8")
    os.environ.setdefault("MKL_NUM_THREADS", "8")

import argparse
import json
import math
import re
import shutil
import subprocess
import time
import unicodedata
from dataclasses import dataclass, field
from pathlib import Path

# numpy is the version 6 decoders' only dependency beyond the standard library. It is imported here
# (after the thread defaults above) rather than inside every decoder function, but optionally, so the
# standard-library self-tests still run under a plain Python without it.
try:
    import numpy as np
except ImportError:  # pragma: no cover - plain Python running a self-test
    np = None

if sys.stdout and hasattr(sys.stdout, "reconfigure"):
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    except Exception as exc:
        print(f"fallback: stdout encoding: {type(exc).__name__}: {exc}", file=sys.stderr, flush=True)

# Bumped when the output of the same inputs changes, or when installed copies must be updated for
# another reason (13: GPU failures go to the CPU, and torch 2.7.1 for NVIDIA cards; the output is
# version 12's; 15: packages checked by hash, and an update renews ffmpeg; the output is version
# 14's; 16: see the notes at the top). The game compares the shipped copy's version with the
# installed one and offers a reinstall; `--version` prints it.
ALIGNER_VERSION = "16"

# Switches for run time, on since version 16: the output is the same with each of them off.
# LEAN_IMPORTS 1: the converted model's load imports no PyTorch model class and patches no attention
# layer (it has none), and reuses the files the engine choice checked instead of hashing them again.
LEAN_IMPORTS = True
CONVERTED_FILES = None       # set by pick_engine when LEAN_IMPORTS
# FILES_WHEN_NEEDED: the timing model's files, and with CARD_VERDICT the graphics card, are asked for once the
# song's kept letters were looked for and only when there are none, so a run that goes on kept letters asks for
# no file (the boundary head's included, which it goes without when it is not there) and opens no card. Off
# (version 15): every run asks at the engine choice. A run that does load the model asks for the same.
FILES_WHEN_NEEDED = True
# FFMPEG_MODE "pipe": the full-mix run's two ffmpeg passes joined by a pipe, with no 44.1 kHz file.
FFMPEG_MODE = "pipe"
# DECODE_LEAN: plain lyrics are decoded target by target (decode_lean) instead of frame by frame; the
# spans are proven equal per song, and the few songs where they cannot be go through decode after all.
DECODE_LEAN = True

SAMPLE_RATE = 16000
FRAME_SAMPLES = 320          # wav2vec2 stride: 20 ms at 16 kHz
FRAME_SEC = FRAME_SAMPLES / SAMPLE_RATE

TS_RE = re.compile(r"\s*\[(\d+):(\d{1,2}(?:\.\d+)?)\]\s*")
VOWELS = set("aeiouy")
HYPHENS = "-\u2010\u2011\u2012\u2013\u2014"   # authored syllable boundaries inside a word

# ref mode garbage-path detector (version 4). A path is judged by its SHAPE, never by its margin
# alone (a margin threshold trades lines evenly both ways; see the module docstring). Measured on
# the ranked-map corpus; a flagged line is paced from its stamp plus the song's robust stamp lead
# (REF LEAD_MARGIN, version 6) and marked estimated.
GARBAGE_CRAMMED_FRAC = 2 / 3   # this share of a line's multi-letter words sung one letter per frame
GARBAGE_SUB_MEDIAN = 0.6       # whole path shorter than this x the song's median time per letter
GARBAGE_LATE_S = 0.8           # a stamped line whose path opens this long after the stamp ...
GARBAGE_LATE_RATE = 1.0        # ... while no slower than the song's median pace

# ref mode even-pacing prior (version 5, kept by version 6). A log-prior per letter and frame: 0
# within PACING_PRIOR_TOL_S of where even pacing from the stamp puts the letter, then
# PACING_PRIOR_WEIGHT nats per frame for every further second, saturating PACING_PRIOR_CAP_S beyond
# the tolerance (so a slow choral line the song's median pace cannot describe is not dragged seconds
# early). Version 5 measured the plateau 0.25..1 x 0.05..0.5 s x 0.75..2 s; version 6 lays the
# expectation out syllable by syllable (REF SYL_PACE) and reads these three in its softwall pieces
# (sparse sections weigh the same prior at REF SP_PW instead of the weight).
PACING_PRIOR_WEIGHT = 0.5
PACING_PRIOR_TOL_S = 0.1
PACING_PRIOR_CAP_S = 1.0

# Version 6 evidence tiers (--quality; the recipe is bench/exp/v6/EVIDENCE.txt). A VIEW is one
# chunked MMS_FA pass over a waveform derived from the song's own audio: (waveform, offset of the
# chunk grid in seconds). "stem" is the separated vocals at 16 kHz, exactly what version 5 aligned;
# "agc" the stem levelled to a constant loudness (agc_waveform); "hp" the stem high-passed at
# HIGHPASS_HZ; "mix" the full mix at 16 kHz. An offset shortens the first chunk, so every later chunk
# seam moves by that much and falls inside a chunk of the stock grid.
EVIDENCE_VIEWS = {
    "stem": ("stem", 0.0),
    "shift": ("stem", 15.0),
    "shift75": ("stem", 7.5),
    "shift225": ("stem", 22.5),
    "agc": ("agc", 0.0),
    "agcshift": ("agc", 15.0),
    "hp": ("hp", 0.0),
    "mix": ("mix", 0.0),
}
# The tiers, in fusion order (the order changes nothing beyond float rounding; it is fixed so a
# re-run is bit-identical). "single" is version 5's one fp32 pass with no fusion. "fast" costs about
# what that pass cost (the two views run int8). "mid" adds the two views that helped most on one half
# of the corpus and confirmed on the other (the mix view did not confirm, so it is only in "full").
# "full" is every view, about 4x the model time of "fast". Measured on the ranked corpus with the
# version 6 decoders (within 200 ms, exact / human stamps / auto): single 91.69 / 90.58 / 80.08,
# fast 92.20 / 91.07 / 83.11, mid 92.44 / 91.65 / 84.31, full 92.75 / 92.01 / 85.50.
QUALITY_TIERS = {
    "single": ["stem"],
    "fast": ["stem", "shift"],
    "mid": ["stem", "shift", "shift225", "agc"],
    "full": ["stem", "shift75", "shift", "shift225", "agc", "agcshift", "hp", "mix"],
}
DEFAULT_QUALITY = "fast"
AGC_WINDOW_S = 0.4           # agc: the loudness envelope is a moving average over +-this
AGC_FLOOR = 0.1              # ... floored at this x the song's 95th percentile frame RMS
AGC_PEAK = 0.9               # ... and the levelled waveform peak-normalised to this
HIGHPASS_HZ = 150.0          # hp: two biquad high-passes at this cutoff (4th order)


def log(msg: str) -> None:
    print(f"[{time.strftime('%H:%M:%S')}] {msg}", flush=True)


def fallback(where: str, exc: BaseException) -> None:
    """One stderr line from a broad handler that carries on without what it tried, so a run that
    degraded says where and why in the output the game keeps. Changes nothing else."""
    print(f"fallback: {where}: {type(exc).__name__}: {exc}", file=sys.stderr, flush=True)


# --------------------------------------------------------------------------
# Lyrics parsing / normalization
# --------------------------------------------------------------------------

@dataclass
class Word:
    display: str                 # original text as shown to the player
    norm: str = ""               # normalized alignable chars (concat of tokens)
    tokens: list = field(default_factory=list)   # list[str] alignable tokens
    start_ms: int = 0
    end_ms: int = 0
    score: float = 0.0           # margin confidence 0..1
    prob: float = 0.0            # raw mean char probability
    untimed: bool = False
    syllables: list = field(default_factory=list)  # list[dict]
    authored: bool = False       # the display carries hyphens: tokens ARE the syllables
    review: bool = False         # version 10, fused evidence only: the two evidence paths disagree
    letters: list = field(default_factory=list)  # SYLLABLE_FILL only: every letter's first frame and probability; never written out


@dataclass
class Line:
    display: str
    words: list                  # list[Word]
    ref_ms: float | None = None  # hand-authored start time, if input was LRC
    start_ms: int = 0
    end_ms: int = 0
    estimated: bool = False      # True when timing was interpolated
    margin: float = 0.0


def parse_lyrics(path: Path):
    """Returns (lines, ref_end_ms). Accepts plain text or LRC-stamped lines."""
    lines: list[Line] = []
    ref_end_ms = None
    for raw in path.read_text(encoding="utf-8-sig").splitlines():
        s = raw.strip()
        if not s:
            continue
        ref = None
        m = TS_RE.match(s)
        while m:
            ref = (int(m.group(1)) * 60 + float(m.group(2))) * 1000.0
            s = s[m.end():].strip()
            m = TS_RE.match(s)
        if not s:
            if ref is not None:
                ref_end_ms = ref   # bare timestamp = end marker
            continue
        if re.fullmatch(r"\[[^\]]*\]", s):
            continue  # section header like [Chorus]
        words = [Word(display=w) for w in s.split()]
        lines.append(Line(display=s, words=words, ref_ms=ref))
    return lines, ref_end_ms


def fold_accents(text: str) -> str:
    """è -> e, ñ -> n: decompose and drop the combining marks. The MMS_FA dictionary is a-z plus
    apostrophe, so an accented letter that is not folded is DROPPED by the dictionary filter,
    which used to make "è" an untimed word and align "perché" as "perch"."""
    return "".join(ch for ch in unicodedata.normalize("NFKD", text) if not unicodedata.combining(ch))


def collapse_runs(text: str) -> str:
    """Three or more identical letters in a row become one, for the ALIGNMENT text only: a
    stretched "piiiiiii" is one sung vowel, and CTC would otherwise demand a blank between every
    pair. Doubles are kept ("carry", "brr"): no word carries a triple, so nothing real is lost."""
    return re.sub(r"(.)\1{2,}", r"\1", text)


def split_fragments(display: str) -> list:
    """The pieces an authored hyphen separates ("pa-ta-pim" -> ["pa", "ta", "pim"]); pieces with
    no word character are dropped. A word without hyphens is one fragment."""
    parts = [p for p in re.split(f"[{re.escape(HYPHENS)}]", display) if re.search(r"\w", p)]
    return parts if len(parts) > 1 else [display]


# Letters that are no accented a to z, spelled as the game spells them when it stores a lyric (its
# LyricBeatmap.SPECIAL_LETTERS and Romaniser.LATIN_EXTRAS). TEXT_TRANSLIT False (version 14): they are
# dropped before aligning, so "straße" is aligned as "strae"; True: spelled out.
TEXT_TRANSLIT = False
TEXT_TRANSLIT_MAP = {"ß": "ss", "æ": "ae", "œ": "oe", "ø": "o", "ł": "l", "đ": "d", "þ": "th", "ð": "d", "ı": "i",
                     "ŋ": "ng", "ĸ": "k", "ħ": "h", "ŧ": "t", "ſ": "s", "ƒ": "f", "ə": "e", "ʻ": "'", "ʼ": "'"}


def normalize_word(display: str, dict_chars: set, num2words_fn) -> list:
    """Display word -> list of alignable tokens (letters/apostrophes only)."""
    w = unicodedata.normalize("NFKC", display).lower()
    w = fold_accents(w)
    if TEXT_TRANSLIT:
        w = "".join(TEXT_TRANSLIT_MAP.get(ch, ch) for ch in w)
    w = w.replace("’", "'").replace("‘", "'").replace("`", "'")
    tokens = []
    for part in re.split(r"(\d+)", w):
        if not part:
            continue
        if part.isdigit():
            spelled = num2words_fn(int(part))
            tokens.extend(t for t in re.split(r"[\s,\-]+", spelled) if t)
        else:
            tokens.append(part)
    out = []
    for t in tokens:
        t = collapse_runs("".join(ch for ch in t if ch in dict_chars))
        if t:
            out.append(t)
    return out


# Numbers written in digits: LANG_NUMBERS spells them in the language the caller names (set_text_language)
# where num2words' words for it are Latin letters; off (version 14), and for every other language, in English.
LANG_NUMBERS = False
NUM2WORDS_LANG = {"french": "fr", "german": "de", "spanish": "es", "italian": "it", "portuguese": "pt",
                  "hungarian": "hu", "dutch": "nl", "polish": "pl"}


def number_words(num2words_fn):
    """num2words_fn itself, or with LANG_NUMBERS and a language of NUM2WORDS_LANG one that spells in it."""
    code = NUM2WORDS_LANG.get(TEXT_LANG) if LANG_NUMBERS else None
    if code is None:
        return num2words_fn

    def spelled(n):
        try:
            words = fold_accents(num2words_fn(n, lang=code).lower())
            words = "".join(TEXT_TRANSLIT_MAP.get(ch, ch) for ch in words)
            if re.fullmatch(r"[a-z' ,\-]+", words):
                return words
        except Exception as exc:
            fallback(f"numbers in {TEXT_LANG}", exc)
        return num2words_fn(n)

    return spelled


def normalize_display(display: str, dict_chars: set, num2words_fn):
    """A display word -> (tokens, authored). Authored hyphens make each fragment ONE token that
    is also one syllable; otherwise the word normalizes as a whole and pyphen decides the split."""
    frags = split_fragments(display)
    if len(frags) == 1:
        return normalize_word(display, dict_chars, num2words_fn), False
    tokens = ["".join(normalize_word(f, dict_chars, num2words_fn)) for f in frags]
    return [t for t in tokens if t], True


# Pinned by `--self-test-normalize` (standard library only, like the syllable self-test).
NORMALIZE_CASES = {
    # accents fold instead of vanishing
    "è": ["e"], "perché": ["perche"], "señor": ["senor"], "naïve": ["naive"],
    # stretched vowels collapse; doubles survive
    "piiiiiiiii": ["pi"], "brr": ["brr"], "carry": ["carry"], "Nooooo!": ["no"],
    # authored hyphens are the syllables
    "pa-ta-pim": ["pa", "ta", "pim"], "Patapi-pi,": ["patapi", "pi"], "well-known": ["well", "known"],
    # everything else is unchanged
    "don't": ["don't"], "Hello,": ["hello"],
}


def self_test_normalize() -> int:
    dict_chars = set("abcdefghijklmnopqrstuvwxyz'")
    failed = []
    for word, want in NORMALIZE_CASES.items():
        got, _ = normalize_display(word, dict_chars, lambda n: str(n))
        if got != want:
            failed.append((word, got, want))
    for word, got, want in failed:
        print(f"FAIL {word!r}: got {got}, expected {want}")
    print(f"normalize self-test: {len(NORMALIZE_CASES) - len(failed)}/{len(NORMALIZE_CASES)}")
    return 1 if failed else 0


# --------------------------------------------------------------------------
# Syllabification
# --------------------------------------------------------------------------

# A final "-es" is pronounced (rather than silent) when the stem already ends in a sibilant,
# because there is no way to say the plural without it: "wishes", "faces", "boxes" are two,
# while "makes" and "hopes" are one.
SIBILANT_ES = ("ses", "zes", "xes", "ches", "shes", "ges", "ces")


def vowel_groups(word: str) -> list:
    """
    Runs of vowel letters in `word`, as (start, end) index pairs: one group is one syllable
    nucleus before the silent-ending corrections.

    Two refinements around 'y', which is the only letter that is a vowel some of the time:

    * A word-initial 'y' before another vowel is a CONSONANT glide, so "yes" and "you" are one
      nucleus, not two.
    * Elsewhere a 'y' directly before another vowel ENDS its run rather than merging with it,
      because that pair spans a real syllable break: "cry|ing", "play|er", "dy|ing". A 'y' after
      a vowel still merges, which is right for the diphthongs: "day", "they", "boy".
    """
    groups = []
    i = 0
    while i < len(word):
        if word[i] == "y" and i == 0 and i + 1 < len(word) and word[i + 1] in VOWELS:
            i += 1                        # glide, not a nucleus
            continue
        if word[i] in VOWELS:
            j = i
            while j < len(word) and word[j] in VOWELS:
                j += 1
                if word[j - 1] == "y" and j < len(word) and word[j] in VOWELS:
                    break                 # "y" + vowel is a break, not a diphthong
            groups.append((i, j))
            i = j
        else:
            i += 1
    return groups


def syllable_count(tok: str) -> int:
    """
    How many syllables `tok` has, from its spelling. Always at least 1.

    This is vowel-group counting with the refinements English actually needs, and it exists
    because the alignment underneath is CHARACTER level (the MMS_FA dictionary is a-z plus
    apostrophe), so there are no phonemes to read a syllable count off: spelling is the only
    evidence available, and the alignment only supplies the times once the split is decided.

    Corrections applied to the raw nucleus count, each firing only when the final 'e' opened a
    nucleus of its OWN (in "value", "cities" and "played" it merely extends the run before it,
    so it never added a count to cancel):

    * silent final 'e': "life", "breathe" and "fire" are one, not two. The exception is a
      consonant plus "-le", where the l becomes syllabic and the group stands: "table",
      "little", "people" are two, while "while" and "smile" are one.
    * silent final "-ed", unless the stem ends in t or d, which forces the vowel to be said:
      "breathed" is one, "wanted" and "needed" are two.
    * silent final "-es", unless the stem ends in a sibilant (see SIBILANT_ES).
    * a final syllabic consonant, which carries a syllable with no vowel letter to show for it:
      "rhythm" and "prism" are two. Kept narrow (-sm and -thm only), where it is unambiguous.

    Known imperfect, because spelling alone cannot settle it: "every" counts 3 (dictionaries
    list both 2 and 3, and it is usually sung as 2), "fire" and "hour" count 1 though they are
    often sung as 2, and any word whose vowel letters lie about its pronunciation. The count is
    only ever used to decide HOW MANY parts a word may split into, never where they fall, so an
    error costs a subdivision rather than a wrong time.
    """
    w = "".join(ch for ch in tok.lower() if ch.isalpha())
    if not w:
        return 1

    groups = vowel_groups(w)
    n = len(groups)
    if n == 0:
        return 1

    starts = {g[0] for g in groups}

    if w.endswith("e") and len(w) - 1 in starts:
        # Consonant + "-le" keeps its group: the e is silent but the l is syllabic.
        if not (len(w) >= 3 and w.endswith("le") and w[-3] not in VOWELS):
            n -= 1
    elif w.endswith("ed") and len(w) >= 3 and len(w) - 2 in starts:
        if w[-3] not in "td":
            n -= 1
    elif w.endswith("es") and len(w) >= 3 and len(w) - 2 in starts:
        if not w.endswith(SIBILANT_ES):
            n -= 1

    if w.endswith("sm") or w.endswith("thm"):
        n += 1

    return max(1, n)


def naive_syllables(tok: str, limit: int = 0) -> list:
    """
    Vowel-group splitter fallback. Keeps concat(parts) == tok.

    `limit` caps the number of parts at the true syllable count. The nuclei the counting rules
    discount are always TRAILING ones (a silent final e, -ed or -es), so the surplus is folded
    into the last part rather than dropped.
    """
    groups = vowel_groups(tok)
    if len(groups) <= 1:
        return [tok]
    bounds = []
    for k in range(1, len(groups)):
        prev_end = groups[k - 1][1]
        cur_start = groups[k][0]
        if cur_start <= prev_end:
            bounds.append(cur_start)
        elif cur_start - prev_end == 1:
            bounds.append(prev_end)      # single consonant opens next syllable
        else:
            bounds.append(cur_start - 1)  # cluster: last consonant moves right
    parts = []
    prev = 0
    for b in bounds:
        b = max(prev + 1, min(b, len(tok) - 1))
        parts.append(tok[prev:b])
        prev = b
    parts.append(tok[prev:])
    parts = [p for p in parts if p] or [tok]
    if limit and len(parts) > limit:
        parts = parts[:limit - 1] + ["".join(parts[limit - 1:])]
    return parts


# Syllables of songs whose language the caller names (--lyrics-language; the detector is never asked, as
# it calls some English songs not English). JA_SYLLABLES cuts romaji into its kana sounds: "closed"
# (ka|set|to, kon|ni|chi|wa, mo|u), "mora" (the same with n on its own: ko|n|ni|chi|wa), "long" ("closed"
# with a long vowel in one: mou); a word that is no romaji is cut as before, and so is a common English one
# that could be read as romaji (life, time), but for ROMAJI_TOO. LANG_SYLLABLES "cyrillic"
# cuts the romanised words of CYRILLIC_LANGS on vowel groups, without the English silent e; "all" does so
# for every other language but Japanese, by its own hyphenation dictionary where PYPHEN_LANG has one
# (measured, and no clear gain for them). "off": version 14's cuts.
JA_SYLLABLES = "long"
LANG_SYLLABLES = "cyrillic"
CYRILLIC_LANGS = ("russian", "bulgarian", "ukrainian", "belarusian", "macedonian")
PYPHEN_LANG = {"french": "fr", "german": "de_DE", "spanish": "es", "italian": "it_IT", "portuguese": "pt_PT",
               "hungarian": "hu_HU", "dutch": "nl_NL", "polish": "pl_PL"}
TEXT_LANG = None                 # set by set_text_language: the named language, None for English or none
ROMAJI_TOO = ("made",)           # words of ENGLISH_COMMON that a Japanese lyric mostly means as its own
ROMAJI_UNIT = re.compile(r"(?:ky|gy|sh|ch|ts|dz|j|ny|hy|by|py|my|ry|[kgsztdnhbpmrywfvl])?y?[aiueo]")


def set_text_language(flag) -> None:
    """Take the song's language from --lyrics-language for the syllable and number switches."""
    global TEXT_LANG
    name = fused_language_name(flag) if flag else ""
    TEXT_LANG = None if name in ("", "english", "unknown") else name


def romaji_syllables(tok: str, rule: str):
    """tok cut into its kana sounds by JA_SYLLABLES' rule, or None when it is no romaji. Pure."""
    w, parts, i = tok.lower(), [], 0
    while i < len(w):
        m = ROMAJI_UNIT.match(w, i)
        if m:
            unit = m.group()
            if rule == "long" and parts and len(unit) == 1 and parts[-1][-1] + unit in ("ou", "oo", "uu", "ee", "ei", "aa", "ii"):
                parts[-1] += unit
            else:
                parts.append(unit)
            i = m.end()
            continue
        after = w[i + 1:i + 2]
        if w[i] in "nm" and (not after or after not in "aiueoy"):
            if rule == "mora" or not parts:
                parts.append(w[i])
            else:
                parts[-1] += w[i]
        elif parts and after and (after == w[i] or w[i:i + 3] == "tch" or w[i] == "'"):
            parts[-1] += w[i]                    # the first of a doubled consonant closes the sound before it
        else:
            return None
        i += 1
    out, at = [], 0
    for p in parts:
        out.append(tok[at:at + len(p)])
        at += len(p)
    return out or None


def language_syllables(tok: str):
    """The parts of tok by TEXT_LANG's own rules, or None for version 14's."""
    if TEXT_LANG == "japanese":
        english = tok.lower() in ENGLISH_COMMON and tok.lower() not in ROMAJI_TOO
        return romaji_syllables(tok, JA_SYLLABLES) if JA_SYLLABLES != "off" and not english else None
    if TEXT_LANG is None or LANG_SYLLABLES == "off" or (LANG_SYLLABLES == "cyrillic" and TEXT_LANG not in CYRILLIC_LANGS):
        return None
    if len(vowel_groups(tok)) <= 1:
        return [tok]
    dic = pacing_pyphen(PYPHEN_LANG[TEXT_LANG]) if TEXT_LANG in PYPHEN_LANG else None
    if dic is not None:
        cand = [p for p in dic.inserted(tok).split("-") if p]
        if len(cand) > 1 and "".join(cand) == tok:
            return cand
    return naive_syllables(tok)


def syllabify_token(tok: str, pyphen_dic) -> list:
    """
    Split `tok` into syllable text parts, with concat(parts) == tok always.

    syllable_count decides HOW MANY parts; pyphen only decides WHERE they fall. That division
    matters: pyphen is a Liang hyphenation dictionary, so it is good at boundaries but returns a
    single part both for a genuine monosyllable AND for any word it has no pattern for, and the
    two are indistinguishable. Treating "no hyphen" as "fall back to splitting on vowel groups"
    is what used to cut "life" into "li|fe" and "breathe" into "breat|he", while "remember" came
    back correctly subdivided because pyphen did have a pattern for it.
    """
    parts = language_syllables(tok)
    if parts is not None:
        return parts
    if syllable_count(tok) <= 1:
        return [tok]

    if pyphen_dic is not None:
        cand = [p for p in pyphen_dic.inserted(tok).split("-") if p]
        if len(cand) > 1 and "".join(cand) == tok:
            return cand

    parts = naive_syllables(tok, syllable_count(tok))
    return parts if "".join(parts) == tok else [tok]


# English words cut by how they are said and not by their spelling alone. SYLLABLE_CUTS "dictionary": how many
# syllables a word has, and round which letters, comes from the CMU Pronouncing Dictionary, kept as a small network
# over a letter and its neighbours (SYLLABLE_NET) and the words that gets wrong (SYLLABLE_WORDS); between two of them
# the hyphenation dictionary says where the cut falls, else the consonants do. Words that already have that many
# parts keep version 15's. Only for songs whose language is English or not named, and only where the written
# syllables are made (assemble): the pacing of stamped lyrics keeps the cuts it was tuned with. "off": version 15's
# cuts. Both texts are made from the dictionary's words and their phones alone, with 84 forms of them that it has not
# (siren's, misdirection); no map went into them.
SYLLABLE_CUTS = "dictionary"
# The two texts below are made from the CMU Pronouncing Dictionary (github.com/cmusphinx/cmudict), whose licence asks for this notice:
#
#   Copyright (C) 1993-2015 Carnegie Mellon University. All rights reserved.
#
#   Redistribution and use in source and binary forms, with or without
#   modification, are permitted provided that the following conditions
#   are met:
#
#   1. Redistributions of source code must retain the above copyright
#      notice, this list of conditions and the following disclaimer.
#      The contents of this file are deemed to be source code.
#
#   2. Redistributions in binary form must reproduce the above copyright
#      notice, this list of conditions and the following disclaimer in
#      the documentation and/or other materials provided with the
#      distribution.
#
#   This work was supported in part by funding from the Defense Advanced
#   Research Projects Agency, the Office of Naval Research and the National
#   Science Foundation of the United States of America, and by member
#   companies of the Carnegie Mellon Sphinx Speech Consortium. We acknowledge
#   the contributions of many volunteers to the expansion and improvement of
#   this dictionary.
#
#   THIS SOFTWARE IS PROVIDED BY CARNEGIE MELLON UNIVERSITY ``AS IS'' AND
#   ANY EXPRESSED OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO,
#   THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR
#   PURPOSE ARE DISCLAIMED.  IN NO EVENT SHALL CARNEGIE MELLON UNIVERSITY
#   NOR ITS EMPLOYEES BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
#   SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
#   LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
#   DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
#   THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
#   (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
#   OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
SYLLABLE_NET = '4,8,96;eZ2I%^StjUM?I0W4ZDB7jyYPu<~kEF9k3riCqFm3R=xE!akP^;H8&@{ma!N-F*Y~5FuzDU%RP2IU_GX_JGies<GKj8vObc!IX(6|C@!Zw3Nq=nWG<FMWWC+LIyXc-yfExMQ8uT$%{cJ0Ww}K+b10ibQn|gn&^_5MQMF(?Kr(ti7`*;G2f8LVU%=+NF|-r8AHZQf?KGh}{J0c1Mz}&ZJUq2DUo4L||Fyq6I<Uk%0kJSPG%sm8SwJMfvL#74D8T-`r@S*ZXF7_tnl;5do-ql(1T$Q;Mm4>_WizcU(mMYuc)KV&F}xwQ89~*$8?HS))i$#|BcmHO!MA=qb2`(v?m6SI+dSvA0KOl-Vm<G>9l`25{3LR?7e1suX*vQt{;170oG#0@|G_mh47yc3(=((w(L8Xt+qrVG-9EszZ9OJF3bTbfH#iZkalG@nCOzW6kvE&XFt-jY?>G&(2sYU`vAfeX>^+S-fH&8@WWW}%ATUL_2)x%l0x>s0zqt51V7j%qK0G|DuB{-wd_LE`y*4o*bhu+bm%MB%q`h;rKQv@H8@yb#6S|<hUcM2!AhJ)eIW&u^eX2#WLM)jzV6arCc&Fy61h74^n5YjW`LG!-l_hvATC$?8vNYx_;VfJ-$P`^IDlE~O52cW>p|312AfhR&{U&&%Vkla$<S#L=lq0M#1tM=SCaqqvH7?LIZ?FL&{Vt)U<*e(mFEFVxlCaz^2d>~St1-(Zhp=p@H>3|R=`7%|7A$-ya5O!#S~P$#E;Jvfj5e<>XetM<T`(XY4X;WpA~fg{JTe(Du`PxvyE7~>izQ7g(IgiY?l7J)f2kxe*{D(@zm^K9LNV4UEVLZ6BCHFgJ}lg^ZYeP)l`DiLMlmR`fv#OCORJ71%OOoI#i{bJMXWruh^p_dJ1yZZWUOSXD=l-Xu`0B#{i6`Fd8l}!>#XXma;>?gEi^c(e<>@l*sWl(zO6^9Xt2L8g)XKpR<UxeoiO#OaxkB-VXfyd$|^RluBr2_A26gO$u$En<fu^`LnEZCI<WAYQm)0VM>FgxPc1<($tDY_VI=t_6DJLoK{7?FyQBm-zAYNH&ampK3@)Lm;jfOcf~$QrE-Dl<_AsI-iLrsIH7l(o*(X3P8Z5#arYycOVJo{Z6D-uJ)3nhj03t&w)SyP4HWv9M6RM#uzAuq4D5eXoA|kydGO+e5Rw<{k(xgovQm$;TV=n8d2CJm2SS!CYho~^9T&$2S6)TH094JOD$}V0io-JoE*(}m4RV=bDYAI#1S+wG*jGrW-bTE;vgfp<H<S<4v6s{1hNwMIxfGx-`^R!zeq$WVDSuUJ55VKaZ1vFhO<1l+ODk@?z@3MHO6|Y(_IW^ias;nq1ezIpLnV#?y)Tg;8%(i!~%dr2hy(_t})h@THZ7O0HI;@>1G%HIf*eP5x+%2XsJRq;I@G;k=gRrJFnJD?7hN%NHgRFF|RjsWu(5&*Z9I)st_c8IUsI3^Yq%!0$i!KMXoG}q339J<`EieADr7q(#=rOz=fh_SZ5-xI_R;0b7l&$xt;W3daps>*^P$$-`uB^76)~#zYJe1z7(VY@8Y$_)$>$AhA2{0Y7lCDKDWRS=ykuo}@7MkL#+AJa{aHx%~$+Q_LLZmaUH!0*NVlnrr3a8mDHZ0|-5vYAEWUK?Gx~&f!zOvM^L#k{qd#QIUiLNTL(5D|Psx67L&@E=PPN-8e;3f^U0jy@QD5)Q@i7)7=VJJ>5QY{OvQ?kS?->Y(|>ML0(i79X~cdzlQ7o=-0ys#CpWUCmid@#SVB&)=%52dNBuAyPD4XCFp^^iTCN-nCcdZ8{Ufv^y(buss>m$7i6;T*OvD6CK|KeR0^Jg7dfS210l;3}Ch)G}8oAS@-I;jezHBdP^1Hy%)^wJXyp@h2s%WvFeaJ1r(HG9eE$^Cjjj#U_}jfU8=qhM_X4)hlK#p|7@|&?{st#H}u|ej;Be<*EWO8mF%^kSTyHD;`)Yax>a6b0$@+Sga4KSt+h3LouW+Z=qf-$TTM{GA-pNk)^sI@2f;E^DKz4U8=V*6fEVjD=#gpAE_9$JuVro!n6!5@UMI+535!&L@=5#F{}VBCZbTMv!>51p{_oxlp*6RQ8aES<}UQHY9df6S)fO&o2>q>2Q6qN3n{v_04?1uAe}}j3@~=FQZ7L%AgOwwHZaGqC9PO4sxV(HD6si3`!MUPb*DHi94n?VOs=0SGbDMeL@k^!kg?mX;4MC?6*R9gb~O5=AuYG7!!8-5`Ks_Q>oI()l{CdHEUk~MS+yxIN-A|Rd@MPjKQW*&K_dpQST4OUIkRIN1}VNPX0LUv=c)BCtsjuG2Bc*suCW)cCM`6kE-b4u?<@AK;-^Y1tgH^G52!7zwk6vs+c5?%&#juNF)hWbF{&b@9V~{E=A*nRzaeWcjHNIzi6<8=e<AQ3y)j)Z>8%qmzOIKe7a43Wm8_$(2rWpg39k#M7_ir^?=Wm7S0LLj%`>p9L@<vr04}1W6s**+8Za&_oHHRMkuFgz^sG}c5iEiq2`Dr%&MDb4!!*LJ=&Ka3zA4Ex1Fmi?t)iKz8?dUa3Zu}pGBsMDI4sID6R9MvG_gjh2`~UK3@SY^N~5SDnKG~-rz(1<HL?ArVJ%xP8L}xf|1p9x{HiCV!6#*}kFF!GPNER4@2}0HzcQ0Be5RGJm@HASBeL19ODg%bMl{&7`!8apAgZ)6U9eiNcdFyEUZ4i80<_Sw0yJT<d8hR)Z7vrp1uGP+)iDyX$S&_JbFN^l`Khm{k2D=7iM05#4KFP!i8Na<>@L16kS`H4S0?2!xG0?#zMxyJEHCh^Xe`SrmMm#1VlGvvud=kQXRQINfGzr|R<1LtjWpaPM=i^-3!n+DtuWyv0kX#~d@#bO?VOCTRxE5Xi>Qt>EGvVpQ?a|LS~5bjyDruw+b(G|2D2A2(=U!LT``ZK4JP#?Z?gwA?;DsYi>-k$ATKPe0J9RSk}=b!dMxWL;49#*+cNyF-Kc!D+bD=8ZnRP|wy)f%Xf;?K_^y()gswg%ge0x22`V104KWU|=B&w}12aY{X)psIOe#Pu-lGXC9W5`bQLo@Dv#Iy0aHj#K>LtIPXE6~it1$kvzOaC-3oFv8Whx4>tF-Acv#h<d?5-6uJTE0SZ8E|zJ||z2U9jJ=q%kzD{-!Og#G3~okTmctBCs|wX`l!r*D{r^p)$3l_p)oP$FMZC&@~^f!YrSw)vIi#jw9);j;vd)XR*8wK(L`L9HELbtEvDpfF`{#k14t<I<Tv!E-&ybvZdfLBr*oGv?&X-Orst&*|Uc>?=mPQ<SRKH(X06^HLQ*@hA_{n=CYG4AF&&qps8jqb*O-#UbGJ^C@+yJU?vqTxF8Ft3^H~nXsuDOzB2tSQYnhEFSYiejH+EQ88uZeg0(w0j~R=zFDVVHXSR5>CNY(=JSuy$lO;&8>6O2w2`G#*I59b_)3PMALn#oa^|XI7-?92KMx`|{butny?=o7bEHu@yPq*!}Ott5<#4X3HA*fU<;xP)a9IEp!8M1n@R<J0dGc~HQkFT$>db3-xPcRL%moI^^#xX3ekTD*oCNXU<J2Mooc%)6RO0=<`WvTqM39sfbAF!vW?6G+&RWzooA*xa^G%K{Iaw!iw`nJ+F^QUpGs54`!3$+3(DX5;QU$Aee37a^j04v<4z^=@)j4@&?-K3YYhBHqu3@C{x{IWza1gqXDFS3#_!LA1_N+9|(IIvwVx~oPp?6xr`39K+BBQLD57p$!;rZ8tTXOe5N`YbglO)1(l=BRqG7py!m9;kmULMYubC#qpJd?&CfX(0I}FDc(Kaj)2`_MTlNek$rHPcmSo7pA&5NH9CHORf|#<T9%!0w%C9fhDA>-mMcXT`5wl%QbGZkFH0hLa^MV*DwGW$1y`LTdEQ+@~WUNfi1u!g(?6tHLDFRF(Jh+=(4%7G@t1hI;7XF!6@*l%b<(1*s9v3p|2>WbhU)BHZcSz6f^{`_%MjG)-bp$$t|&{AEtIJx3NaCCM%4suqt~i{wSg-E3lxj$}FfcB`+1FFsqd^6tAtd1TIn>PqMx%GpVqxeXe^f=`Q{)`7>B6)iK00izsEUKeZbwDKy?Bm9W+*`YlkbgRx{X!ldn}R3w_XajZrtaIqt>HZbO`l`I9TEh!&1Td#>Mjwy|vB`qW`gfH`_=&b@RBC!&zG!g<dD>NFd$gYd4cQQP*wXkZa*QhkHDzu>~J~F2)P$a-DZm)>4gep@m2QFi)fUhsOd#)|4<~8jxOE1qb>ZutopRu_x#jc2?UNFclttN^xBQD4!pD5j)YOfBd`?JfW{jhMXyfND{x-6k6i84|#oG3xBZLfQ&88c-pA1t1&&M*$NvnG<SF(xw^FRolPy`|!(ek$88>My}9gQG^U=rF*l|E_AZ%_plg$S;<!im!n%#ievELagsFK&@LYLYbbhB&mO}G$h(CUa?59Brr`a&N8a3nkY)J8!k+;N3^#k6s`WQS1%?i*r`0M7c9{=O*J_*Kr9`#n6DrwuC3NI9k5!l-mY9NLpGHpj3+%dbuGiW88h3k7_A?!_o?o&gEHu-f;2U;9ymxZ>bGsKL8t&UCop%dA*Ta0-ljG&i!cK+^Dw12pEf-<-7AEuGB*A(#4u(xCNhUF53?`0fG%vNqbxhKsI#^*MJ(U5H#o(xGp3-drYj_*WU|I5+%v8%Os=3PQnjTtpRc<#L8(R)7O}!L!8hD6-zyU{F|c|yaWf$-)~u{Ho}tOBnKZO3^eaL$<s?Toz%oBA*|H8UDYBfeg)45f#x!7<XRgq(L@d*-ZLxPO&#_!DNfn+ji!Gz4C@XU{S+qK?3$W3#b})>qcPJ~ZR52bkoHdoOW-*Md*R2GyR;*GmZZBOb)+^mAUMH%l$FNi)n=+5Eo-jDC2r-~EoUw<j%&-SA3bZ+>qAY4Bb{ylen=p&C+k#;<n>JA`GBMVoW~i+!%Cc`Lz%&9Sw=s4vL^3obsI@q%&8vAXsWQVc_$~gY8Zhj(IjyI*$gP*Lr!(<0`M6NB1T0E5z_P5W@-3D!NV?IrC@hVs4YCa~Ml8&%O{>SQOt^+Mb+e>37cp0{UNC+&MzL2hU?{;e61UtoSTfr&O|||sM=jL0thCCpm?r?UEGGA;&#<!**)~Hn3pAH3{V=e#AF+qD9;rt*2CMwD1FwTHi8<t~8aWKB7c|qb*D#_mHndH!A2`{kdo(j5=P{iyCAfXE7p(v>(=)~_Z>4akM>dJH%Bx+nC$+RSCaD{?^($MhpSXUq1h}28Pcg`_zA=)b9IRC{CN{IOsV)yO<grPwSgxBe-Zlc2q_IydCa>f+s<LIRg)!K+2`zi29IU`JgtSMoXs%4GwYLv7GcB_*LNqKh;<v>mc`gnV6D|w23A8G-$gzqY_Amym`ZLq2O))pH0W^24X|33*B(=Y&JUS&V$hYUL;5UG%WU`_&=ri0fPn>%y|1&!>9W=DBP&bn+9WNy)M6#)*COA_lcCE5BpQfBMtt_{;DLRWWOSpchdo~X+II!R<>?kL+Gb63GayJ<)Q?IZoi7F@{J+V$MfixeoO&cyW3$rG*pDyS!c&sk8;4+{aaxt4UAG9$srL20QzBlMKxhMfGelvzGAFvmwWGx&i?5_(lG_nJ<m#_099kD?(_A;`ikTJxwgs{Y_D>TlIZL^3kWVa(M+^L%|+PZkPRx(Gqi7+ChtFkDsBe*lG0xWp6;xI@qG`Nl_7OT`SRxb;z7BjxAR5V$%fhe`GV6ob;r7$usYOrjux2(G?__UHR3N+I)CAIdlI<PP@bOze8H8L-+Of|2ofUb5j|Fh#V4k^~LrlkZkRH&{r>$IvfDJU}^1}hY`7$H$A#-%~GfVDTYL9IzP8n4PLtF*bbOEVxWUM*a)wXFEETc#1TU^S2{YM6Wu#j<#&7BYe{{w{c(5;1JEI5oyJbgjBE@HHALk~9S_F*QUqyR(!n4lpJ(kT)H$%`G-G7Ot(a1t2!4CM)@_AULABu(WEoD5=vQ3$|pkyt9<7@*IOQa<C999kpt-$FOQHv$P|r1}=H8Rx$w~-nWFf_OQpYNU_|fV<yTllC~o=-7V3xhc>w};<hjrEVbx1?XGLIxVRp&JT_P}04-v#$gjOK{gs-sK{j)={537O3Ap&OMXjnfWgrPPDX640uPhs|o;FLac`G8Yv^RmW0Ik!hF|>Cm!7fp;cQga63!H*42sT%?jI?_$ski4QIJ4`p8#6L8KB^xx&LY`1yR>&O?YR0d-n0R+sxV12aW8o?LLv+;FEaHqt0f95*|AQjKq)CR)HV5|MYJHSQZqELII&GF<1&b_yDXC~7p?;(HLzr|3bDE>p0QFXt|{a$U@>(k@vAm5T`<|Nz^lkO*R+8(*Q%Btc{UoY%&|r&k+3W<!X$Mn|1L>3__HvtH!%^dO{y|56EJtJEHPxUY%Jv<vohtX^ElHrUaayh`7yzzUaLo@@3ZcxaW0BBtUCEM2PpfdpEWT#&9SPf>9r!V0<CMXJ+R0(4XBJUB|07}HZu>pk+ushI45MbRkW@y(<r1g&9*hPJFW+^12AqayP+p2oHP}+s4_IL!ZN6@6S6V14KHUi-Y~JaGCH=eN;G7&0k)QmA1!;eLn&UX+b^X%6ftnABrkq7jW>TK5G?Vr5i*Oh7PJ$l12HhM3pPC|Nh&ipRkc?*j<<}h{V-0g4Y(V$^t8!14zgycZaL{Nu&lnd0J&f;i#ZIiXtXgi>bI-29JhP0emDZIv7;ljY_eOb)wtO#>o~Qw-ZC62#j;YcLak-D@36nBoiVvI$u9G<9JIl)3n>A%|Fo*Npsho;9l0d47aaGqtC#>H{<#LO0j#~GL^bcN)vfq6l&sj9m@vFEfViEgg0R7{@i^SH=9#v#1hq6W@wi$r1+<i^TD8cu8Z_Cn1+)P&a5z9Ufi_Ssny~4tI=W`A^sizre6~oroVBdEsWt^AT(jREK{p66U9lCjH?9|@)Fa@tR4%r)0zL^Vle3^N3NYWTxuo_jm^%-+el+|w_PLfaU@%0w6}PFjR61?8-M4wSX)z2r@+KQ32e{%aMK$NRPPjj-j<iHH3a>i4leEsa8L)`3)3+x$KeVQ|o3CIjPA=po%DdDr@jcNwUpzvxQn&T9;<{wEUAgA2?<)4O^|C^!>^uuQ9=T6461NIAkUJDQ95O<#iZQ`4!Y$;Q4zujCLaZ$<`6?H%urwC7(<~%7^E4B<yEU}5(lkW54YtE5rZDC)pROLM4lrE3massy+AM83j<nY?;<F*9j<DM?2RD(e*fp25sW=q26+31n0yOI{k~T0XMl!%O36&_hF}cmJNHyTJt1~UUr6}LEVLE%btuzg+dLbjKBQ=Y$Su`!RM7v78__=R1f3qaIPp5yp@go7ZH?`L)=PnB*=eX!PU9oqvBsI=7j<|riBro(SF(jg_RX5kM%eZc=;5KTm>M|=bEU?(Lt~FFPhdOQ>!7MK|xwE{rh%|n(Av7Q_fG>?V9<=c^FfjJ6s5MeHJT`JS(K?B;5iv<Jz^>x25xU(cZ#I6lPO#y&ttjIh)v+14Q#LL(LN#DC2ChD;tuPcY1~j`k#I}pJU^w+FwKRdV;VAJd3^QFVV5?XxL$&lU1Gt*5ytDQ)4z)5MKe-yQI;}~qk1-iAgE>g7f;87HsIdDa*D%|-w=RP-6Rsbv47eY(ZZ(ZI`mF6L#xMIe_#_c5k+QcYu(h$ZJh4WobS=a+)gZ1TmM#&pTdu&c)iW|WF1fF+FE}l;8nB1DsI|$a>9XFm%d9ReII{q(`>sv1iz=I?Qm%R^616rm{5gZTNU};P<1@k$r!vGQ3a_}Zy*Y<Dcsb#<X}6)GU@J?od9++H8?q9xM>MTDC9&46*tBdijjW9>5f|$;vM&6dv$1_CXe&OnB&g_`?Xe3geJ*Y}4zPr**ETN~_&5wQoHe2`TDY(^;W*>3a2+e9`7<9Zsx)LaA2C*~b+To%9<?^LFgXgd;;fIY%b|z4xG`2T6S?@http7A39-$wPp-1L$g!ug?Kr}?NGu67b~afp9HfFUIl9lc$FGXFRxHw~)wl~XQne(m!LV|?9Vrs5d$?D(S1xU}&N6bW47aVfkuhL2-Zq*ynY1dkx-d;J4z;g1zBe1NS~ZHYOSb;3nKYC-P`j8g(XYU^%(m6GLNzb3f2zzfu(#4EdNBGqEgNDrzpsO~Vl|JX<1Vu@gFJ*U5;GV$wzb@~M6Y=`FF7MNldZEZH?k`-MmR92H?(p!1vlV2jXQ}N2r#j*uP*|yCp4@yMXvQQfiUTsXR8S^qA@u<fwma5V=|_&pS0w#7`PX<q%bWq-MD!vjw!o1$1FQ2?yu}6z&A*-2{&u0#I2q$tTui$KQ#BT$}#3D$1e=A06A|r!>#cyBseEJTsv+tn6m9UYOv$AF}0&EpfCqAG_`uRw6zVlg){oF%%-F>G^r>kk+bKiqB0h+MKKID&n79l0X59G$~rl=ovf9#+_AVfSu52thcnJ4mAD8o2DURRK&$F9M=%gHSgaB<7`4+dpfp^z%(8$aqB8`k!ncRA1F<|Xm@$U2dN}Mb$TNXDMLU(Rm^XntW-~~vkEkfKX0>%O6DEADOf-QuqdiHjdbIsBfH%lD95`yVq_N+oL@Gb8XsF?|z%VQ|zqk7_WV@^}-!AgB$hRf0(zZn}jV%wfWVE}iNvy-9<ts)Z*05ADM6}R0pE0#HF|hzOJ-1LW%{joWj-&vgmawk7axjxEKQX8*k~svrSS8T16tY^e;<sC|Y_;((jXHNTx437pOD^aq=(iEA*SB6b7B{7|sW11lCN^F!v@X25__TVpsjtttU^k4dU@<AL(KWN5{<!tDzpu$Oy0V-&e6aDRWVKASM6D*ZytZ+#eJ;_khP5*`0<2%NlryoozprdIjw&RptT#^?+N>urJ2(|BJ-J_<q___`1F+q&Ca!5H_%nK}JvjX`%QlU(;IqB8cCm;w6tuoE)3HvphBaKFskor6?zus<EIPRxP&BHpv^*d-+qAN<gc-861+GUhP%h&gq%~SN0606Sm9<(iH?<fx;j-1Y;;n@<ajr<VNH?`OIJph1Hm?{m)Tw|kdNQ3io-K1a;kxxR%e0iT)-2mKXu1a}u`$myftIN-4>?OZmbpi<F0~&qvbcM?-mtwcASj8d<2G5aSGl#c7c%Lz3bkB2uC@%Yf3_yMQMA{iO}KO-`myq(jWZmv%rZQ<W3Du{3N0xzx3;jT%eJC2RkTbgm9Z}{%eB+1k+>MBCNd%*#<sdI2sm=G(4_gU;jwJDQLj0(o-2DY&NFAOq%!I-ZnQr&+Az>GODs<^&arr~A~6xIG$zC<=QNzN1veu!0I*pq{-g;p>@=Y%gf)h(8ZiSb>ntR;W39lkaIpEQSt4^V?<~MF%PzmLW;CKMnzw2zrzhMoj<@MH>@@+YZ8R7z!?x`)X1L$5DmDl(+pl4{EHiAlf;sY}2r{j*VXeNj6gu}ZKQ{9t`#Ex|TD9S>K`!jLLAt}ZjI+foJ}C?|R-#d}Hm%sO7P`^8yearM#v$IcWwq(1;Wzs@#Wk8QL%C=(=_+(G=QZRlfG>rztfv?@`7-UU04gG)XE>s=wlz|(mbQDdY(2xa4>3QsTsIW56TFtVyD(s;jV)m`mAUq{J2fM)1~nqIc)XG^eK=OQU$CAzN3Cr(iLB?WL^KvO7`VBy5je0lH8d5qM5)THX}NJY4=o(1<tl`;J2TxZSu~_Aim{q5&$$IAIy03wI<VU?7PnKYd@|!OK(t3U_AiJr4Kkj$+$205Br#jCbhOShWiX(&B{$Qh_cUEHjJJENIy6JBqp(~t?<?CasI(z6E4Q?@3@H$@-Ysmn;<rVxw=WwffifVn_O}5ju(8)Tc{AHI1Gs~*va-!J0=S|vz%kyWrLhL5y0=3jMK^x5sxOSPkh2UeKQeBy-?A;c5~}bbay6Z|t}@oKjWuktzp|*H4<2|q%rgL=y}P(JGdA!wNjEMrtgf}PU@q0QwyYqsmA10D39+Uwy0MTh-KSeB+&K^~ma$baA~qX1%(m9FfU!R~wYAJC9<)6)=($|8H>Sm^WVRr%L9s3}6}qysSh^v#4>|}p>^SYRX*8ZRp0yb;wJ*=FFEG}%gfeuv6uQ+p#k7mKO}81WuebfFUno|xQ#G)*B`nsgTdR6DATo%whc&LUd^FWH`m<%V%CZ@^1vDMEDJ!3}jIbrK^f{0<yBfJF0Jt-=ZY&-wCp#S|PPA;WH8@l`#59~W{-a(sATBkvRIp#G;k36lakMn8S2z|ne=;haG&2q_y|==!3@z_5r>gHIK`1mTI5e2CK`m&eT{%=ZbuyZ`iLfx9#xzwlB{vVdj<AdyKsYruO(bo!Pq{@l=sioaEiBP6kGV@UbhJCO`88!I@V9X`<1eNz-mTg-k33el)vuZ`{iGf`=_SIo$2mu^2s7ibCb(KPsw`bG>nu+loVrdoqOmZskvm?hK{ZUQ?>a0lvL%u-XFSI*t+6PwC^sHAW;pD%K(d{xm9j@U@V3pTQlj~;tF8wvXtmj@^{whN)HRqk;WzQ6jx=$xud~vr@3>8^$T!k6e>W1iT`MTMpQ!~f<GALmOS6tKi7c%GCbhJyTeJ7Fd$>|9ZK`E3=(*0YWV9PA#wZoHHn<+Q_NlxyZ>_*G6+3jbG%%927Apd&@;v>t*t3Eu#<6ImUM?{$V6|N`7PKfV3@{J0IJho0__W}xpsWn9_&58o)1%cmxV5UV1}&DhrZF5i{j@x?S}ahirnRx6*)-cT(5gr<4z-1~q%(r8^Rv}AUbGxEH!Yem+O1cz-?L0ANV7?_r!)Mr+PO3=%{K2h5iw3RP&W>w_ArXI4>+JW;V|GZcC(4LzB0h89Htz!x3K%F>#0DlW17scpDa=|KC4SEKD24N54OBA9;=qF)3BtUg}KqSOEfq&7`S#eRJV*cj=gR#K(Rrz`LaebWxUlXK{;Ni=eAL}TeKjx!L_HQ1G5n_POR&(bG#3@e!0adC$!45L$`6cIlbGo|G4WUi!z9}WiN><4!MUmKqy`-e7MlLhqj%$;xg;3DKC<<^)=fs?YLex7q)IMe6~n6|16EQLNO^5D>aX_iL4d3UN|nZ7Bm^TjJfbU(=IExxv8xrZX)Y6DX<f)@u@|#-7Wws8MN6t!YxIzW2Y@POQQv-AUIpG<Dbf^pR$KAa5`Ny1~U|_j<iWK#xzwTbTy~BGO)8Y1}X$Jt0!$L$UAJc6{K0MnXy+lSveTA)3CHC#yV3dOgM@pwXg{%!!*CG%rrzc;xyZ|3olPKs5>ycZ82Y_7%fjPxw(ln6s!X`Xglk*S|#hdIHw&nR<Y+AU^!PU-7GjHzq0=%MY9y8`8&I>{V=vM=)C+jU^aUzw749tjk3Tq)Gi>Wj52RE&o_Fqmm)Q{12Y#fhCTbXS~3hNJ~ZnWVz(@~yfy%@G&gFnRU;oXel%S(jWyY{gfpi#bU6C0-z0abH96xnOEs#kk}xbWu`qU`*qwBzjG#g?pEfG76SHx!e=!;_qd2-T2R6j0JvtGr$~cz0h&MJammz#2!nB<?6)2B10XP`CQ?)a#xHV9&ttFT_q_&i_1~f7-$u(pzcs2_-4m!cGsI|H|ptO`NZ8n`Sg0+h*->vyHWGUn;Ksmj&4K_o#cq9O{A+2_oi7?$YtRE_{$t{$woUydB$*3u{XEd!WIJLJnMlDUP_%<vufwSASPPktyg(=3kRJE43D>U&X{iMIK@vd|*#jd2Oi>z!ZlC(H7!Lh3rCZHrQrYK`9C8A&@K)C5NOS53GS-0;sx~)hpaJIdyz%9`wWG{uUMJs@`+P2}eajlj(8Mm7;7O>5%A|zNb?6Q)&<~1`k%C3kjfVH2Z>@Zd&=eArjBsr(DcQ8~fS1vl0b*u?8PA(&}c($lFsWoo25->$KaI-qE5Ty+y+Ost@MYWN&FEnkp47mX<sW@FU46q%vuQld4o3OYyT)QhUQ?^Yua<v7y1u;^sM6{o+q`Igo6Sc#!LNWv~Kre8$RyN11E4B`?5IA7FU$tzoi#32Oxiz4%OE4cSWwg4sNH7ewEVU0ZAh=mJ54{_+AhUlmV7ZB{*E1!n#<fnda4_PpVKvh>Gc&}v12?g!mAI9tr?<<e?zZN+lDCVtLACO@R<SfTqbv_LZ!py@{xiR=g^A>?y)aQbC@`uy#3xNSMl}>K?lns+XEGPIRw>sp)3|3cIW~qmx;Sbut1~k+pej17urRf?z$(cw+BMm@HL!3neKqZsdZ$FD11x1Q(KJT2|1(K2c`iz<nY9+M=rHs&{<v<oY%Nl<PCFs7usE}`udp90y*Vf`^EfLt#-4(=B_;<kdM_KaRWll}lq#{Zf3v|eX0k9fim=+N&9f9UEH!s6LNtFgv^lW2N3#knP_9}uQL4?ZX)nFBr8OWjShy&--?GXmZ?H78La@R!#kGX64z4ApXsn8>DX?m-{w3<J>ak-bvaD9J1UM|Q!#HK4t*A7uzAt2;O&A`syRexlY^|m;2{te=d9oxV*)!}a#i-t~6t-5hRi&dQoU&uKsWh3hBDAoyjwpLG3po6%A*r>lDKU;J$)|Cl>aYE=v$S=vGpY_Mlq;FGI;w~>k2CqH>M|#^W-a6#cd-_;?Wv`;F)~^#2C2`p@fT<{c{bH8y)k~FNVdbKN;EgJ>ak#`1SChV-KC5qBCoEpA1ooXwl9h&7%pg}6R}q^R<IMX39;%j!Zb6bS~+R6NHN{9oGyhe3^6+|F)CZLRH)&xr!7UWWUPL*Y_V!E4L2M&_bjfm`llAEHL&Y3A+o(PkgPVahpP*>ohfXvM6^mTY^+eLxuwo9cCewa#<5TupeV>Q<0SE=@v3(&G&A}#*QWZa50@V-E-aI@zAkkzn<4@=Dk(0cRkQy#Vy*ckEjBf-SUD9mEUewQQZQjOF|ru5NwzhxCZ(A$t*&e}04Pr?KDFGnUbKNS2(=QVCp2X&=r=<#_%x|4C$h$}ySCvrvo0_(;5HVkle8`}$~8N*Yqf+h95MwXg|bSq{xoAY$F8xnL#!h;T{gKh(X?SMsvl3auQpz|2)I)#K{q9~88MJEHMs_~v9SoS?mB-r-YSu;Vle0<$uJzXL$Lq0)-V{a1G8l{iz$$+4l&3nEwQH`kgzW=uDUWX2P;gh;x(ExQn3!aM6+Tu5V|<9AFWs*EiqiM^tj<79WX*MK`$A&9W0kLb0-G4$u)2>H9CYfqc+PX7c`SFNiKXc;IAvWaHtcqGAXSz9I}lri!jToJ060i2rZl}ezLx__9>7s95+=i9x+R;_LxmCj3Q^WdMn&CfH6L=$23NsP8o8wq$fZ!cC5dwtSg$ZySP*~7chb~iZ<-Bpfo-v9x_HQ;VC4y#4<=MrLMoUbv5oYPMV3aAhn>j3AQh&7pz0FH7#VQNwR;je=g&%YBInstTNm%O)*BWE-s|B0yZTxgD7n-elI(&yf6c}*0z<Uy0#K1G^yOK+%;>g^R>9J`#3c*M64#U6Sf|*Vl+QC2`erwdZG*`S(v)0=&0eOgE3mQV=NRjj<No-e>9yj1UD=%DKeC>6D997v!Lj(R5NL*K{V|y!Yv=K=C<uKBCO#oNwE2@E-)=HaUdERS)y;XgQd!=F|(_-BD5ng53))#in8;u!8NM1ATM;W__i-FLA8N1N-U5mK(Y_BU9oAc@2JzWt*|Su9j>6DBeZU>UbFGGlrG6QVI)g5_c#x*DzZx<PPs*^B{kI><+U>`(=ZXWdpI^R!?QUrg|J+#akCn?_Oj-+doqBmKegwmy0CLHG_?+`S*n1sSTJ6(W3g*2y)wlu137{=Jho6GMX{N)@h}!KnKiU16|OTcZ8a*cK(aC{IyUJncCkG%oU)O%%``4GmZfK%qp*1`PO%~`wljFLt2R!t9T<JMh%#6sL$qqP<+R~6JhPamZnl3kl`YvU8L|<t3?oi4%(NUhyC^ZX3odmtK{e(vFPtbZ=QU0(hc^B&3AZXJ;Vum^$*zT^1fe0cuQ2ztoGQ6E-74NOnH4#)p|C$O$uML%J}}m($|gV}ST;hj`?Z)XcR1Rl)HmU=r?qG>oG8GxySnK$3a)##={Cx$@~MxkKCrT|wlz?-*fcpWqcWQ|;4j`dqBT1!@hzP+j3~aY6fG?%+cc#x+_kW=X*LC~l`3bcW2Jl<p(>TFORf?uDYOYOl&rp_k~C?h*s^%CkT8?9EjI_VZZu9R`KU)CMlvZeRWO^i$FcFJ2B;x4JF^!s*)sAs(J_56(6RNi__zMHoUMtd>YKH+QZkw`KP4}$Xf+8p|0wqyJCigpp0F4(SU7XEaWhaXbfZTr+pxx_LoH1((zSB0lQ#{ifH#e<Nid5hohl44J~D%>vmyAkO|5XL<ELhz0V~Kcpe4_&r7%@7+Ojb;-!P)AC?>M7I47De1~CY&9WEg(w=q|*2p^}Xp0x9=xGMrKvM3BJSg>NJD=|YZ$FJZdXsT*1qBN$lBQ&ZgPqbb!0kdB-0kopAkT2LSr=kxnxus1miL$S;NT_(R-?6`_LN3FtXRNCuFRYHVz^`<!iZC^_MXjHxdadoPeXgu2ZmkHkULaN|UoZeEBr#X5y)hvv(=2x?BP=em88K_I>8F=8>!dC+iLGy{K(1dekS>fYZ>TJ-;jp(c@+rYA?y)|wm9o2~0I^Uiq_Kyrb*w%t>954Bog-HTj4=(gzb2q77d9IycQl$PXDErSI53%{>nV*c8?n}}mM@JcjWfM5E-v%339dXbh@!_K@-2NT5i6gqF|^aRB{k!!1hvI5fh|ZeS~6*-jWx3>qqP02nJY)FUZwx9GqRYaKsPfqJ~K)*inBAO2B`M2!LwtkFtI2xWUM<ej495rh_MWxYP6cRlrB*uNH}D$oUSz~O)g_G&8;am1uRjma;+gLY^?yUs<BTme<`Uh?xpOcjj&#`>=~G;2QUCEa4<`?1udp2U$2ijNv>rvWH0Tpi?ty)o2>;YW3ZbR-Y##jHZdhKk2M!9?J)+ntuQ+%<h0nRH!aUHgDh3E8ZkbptgLgeLbY_T`K&Cji?l_wys>d9m@VNjH#J|7=C9$fys{%Ot+9S3f3|zH;xZSsOEDuY)G$x6@HKTc8?$pV3@;HW-ZQDKAhzMLE3vYz!m1{<12AwZTdx%{G`NDLW;I7N!!$)Og156ZhObC81-f~-7N*y(bu<bw(=FDsb(m2sMlFRhZnIdh{JL>08Z;rX6Sko&(=w7RJ{>nENHHufMz?pdfi<Ho`L=hZ!6j@h_pYU}L@=MNF{vFf2{dW8BD9q=95}wPNU;yFcQj-;546ZKhc-zrS-A`?1hc3rfG0ID8nYU-k0wYi)UlGOxU;G+A}h9-gf%v>`7oI@SDaKOh&CCfe6E)-Ml7K#D>1>YAuJE5MI$LPLa(c+BruCHo+&J_VXmSm#ico|NG>>~3N6tvhA^=-H=}Sa#j_)@fiQ0*YqK(^8#Na)A+S*`A~5tUdoawmZKz8!>M^LS<Ep$cvn;(R5+({Uf;5LHg0pC?v9J3nA*dX%F0_L%pe=o^Iwef0?5bR>wJ?1yfwZ}#hOFZi39Z(qTd`R#-YkqX*tL}?C@wQIL$uGUIxpZYqpW7I;4(lY%O!v<&oeZz@h*`tqb+x@S*buVtg6o`<E&RH;jAhzE2AtaZlt!apBoMw{jtNab1APbGaT2l<Sikx6SA+SqB3DLJ+H2-ShXLkt1Tud0y1u#bg|1bd^GSbpqx7{@TWYl;jP;<Ffa%tz%!#TJ1@_+`JiE}9V(+E*s;<Y^|CQB2P}`WGAdXuUooz%lqgy$0W=e@U#nBAs<Z*DlBuUKO|VU|hbYvlyf9)mA)o%R8!@}3LNshJ$*l*povR@sK`ywhgRHi<WiM4I8?r+=v#&6z`l$@3Ppwz0{;~5ZJTOcq8LtpBY_LnTGqS6(XDbc2GbxF+O*3UIqc{~YsIdyEEViq!coR$|s;E}2C@h&QMlS9&qaY)sp|h7U7_S<*Vwo&5NGhALUbTBPu_%l*DJj7sVy-qdL$dv-?X4Fo^ek<urLpg*KsOJR+$^s#Q#hD1Gcaj2UAMxri7>FW$|%_)nJO)|W2u`lRxOsPezE&0&#@A&uO?uZFfxOwM>MJ^L@>rCC9WwnODeG{v#`LUJg^G0TQl0J|0nh*qNdR&)US-MWwAsp@GxC6(K9J9)h|6ULa?JVudpVpD5~tNV=V_TzAWA&@G)I5Wu!<nXQ>yg(Js=iovq}p6*irrAS9KpLoU*&a;l82?k@nWr7+K_WUwruk*rCw{;e*wRx$&t8JoSa;;<gAcDJ-G$E@2hw=T9MUoO)m*sVn_akBQad>k{a?=3eVimu76$Eo!*uc>Pt)G)j$fiIJ!J)tuk@3H1H;iWz$U!{Gq;V$*8wXYbg7bu1>zBOgBZ5WKIMY1Qc*DA&@L>vPaGo^zlN3aMm53!G}gE1~8Ppu!T3^F&a)hrz+)3KK`e6C`inKCjdCoti!n=u<K8?juigD*+3Y_Z-l6|w6pPBY>asj%%K{;yRk<Fo6q0IlAy6tMCpKph{dBc_X-MWB};HZUbD9586J5+!h}N3UC=OD^vy#;C_G<EpPI_p*?#=BCswYBV0JE}eI?0I=gTV6IOy(;>K+i7K9~R<RDS8=hM#KQKY5<SweFYB2mSWT7{p<0i)@{Gn#988MqJ1u*0(Tdkrd%rX)!X|I(m)-<55!ZA82aU|p_=cfp!k0x|0AS^esYBl^Xa-|n5)v7`>hOFwYU91%yQZ1w@WG$E_7bRgb-mIvpK`yVcu`H9Y=%==>0yA+j^eO)^T`85UurSr4Wvw%?fwDRk3@;5V7Omc^9WoFyOt4R@VXA*93@<1yf(mjnKQa|8ZK=R0sI0rG<t>}Az$;_06tZ<FeJoidN;0jm-zvGWzO{g=qA<>@z9~1XD5gfFn<2BNL!_szg)Vv}lPZ&uNvf<Z0WiEWnz1-2+OmzRH!_$nwVk3bOD9yQ`?0*RW-zRuTr>1Epp{%LaWrTqNTm@j#w^e=8ZoP|AFLBAgf9!Qt{DU^d^Kvc7&c+887{A-J2LLE6{%dYZ!JDIlq-RuYAfw6eXlvIN2Ii`pD&%JTew=Syr;CMy)#*@J1=LjAGApzUa;pc87>kn<PaOL0xZfj!7q(6Y_CnQaI_b(gdQrhho`SEs4;ajt}wVWt1c0wl`>MSZL(vk6DcV%>a%Sxk}5^0Pbk_cbgZ4Q?lIymXRIqR<0~|<JF~kW&$J-53$W?2C?Ny0{4|3tYcapEVXpwTBCiFo5igjmqB0OIOtyqEXRXRHG_;g5TeLf_J~eqNmM=xE-XY(xmnn-ds;rbKz^s3-f-MCiz9L+(`>7)@sIHc?)GZq>&zwfB2Cf@245pZ_(5b(qSEmoG+B5E@`Ys?dK_&aCM=Y5zhA<;86{_?apRG2o!l@*z{4xcnxGcl0A*ib?yRXQs3aMhS#4ceijWQ>!yQ@~NizDf+exfxc;V14e+p`5N1t!$6ZL9*d{j5bRp|KII?6AWyXs<f3x~$ZggR5?(%Ov-zrYgj)^fPBKyR)<-kS%$o1Ec#X$+E<(Y_J$EII;#bMljqg1SB%1iLJdX?JPwnUZ6R#10+MUjjK;E$0$v-HK!k-LZrv6GcYPFk}-`aF|1gug02IynkRp=zaujsb0{^g1u$AHlCJVCUo)_zjVDGis2|rR`K?|p9W>%Dd#toD5uKJSt}BW!VX(|7n>2Q=ZK#c^Z!t?T{wy}6wX9U6d@6gg>nL}lmoTWUmn~E>p)bKPmaqphjJ0<!pROXTA*q`u_p6&NKq62oH#3kg`l~&zZZcvrlB2Ax;;}0(Eid9N-8FcygRf$=(K0lzvM^I9(k`E*5GO9H_9WseB(P{P#WF^zF0cx+K&q^-lBe=7(JB?OTB~xjIwps(9x4Mb7NlLLoi)a=$}dW)+cjV*1TCH}Uoi48U@9CT^{U>ib+L~rfhYl-MzSogmLMpw$S>e8g)00mA+QNFT&u9Kx*iLyBCKe!fUKpg;4$Vb-z}oBPBVBihc4t1u`!yf?lY#WHKK7GJF?_5c`}<a?Wl^P;wzx6|E`Rv$*3(Rg*9F&jV6$z2CecaF0V{3_$9`qzA!?t!!cy5W~`H_rl>wG*CH;bu%<(*MzUY8#j8&+5UwPscrhw4B`<q1N3a5|{xJwF0xtHY4kte?YA;5VJ+Z?q1g?=65};V5sxGCn*ef+GMJx!g%B$}my09WM?Jj$tbg%O<EiL=6rz`%c3$Q+{39U7)$gH8SIj=RSeKFWGFQa=ZPALMb%AM)0VJso80w%Jsr6_MLMlPJJlrwEANUqYMxvrz8Tev+Y6fj#NzcT8o7Bb4Pl_h2`0wzeG0yC^Mj3m(@^s{9(maP0OsjR4^L91^ryD4_92QyPJs;}ZRKOBTG3!RIle4+>~m#yP5JhXN(tg5ahS2C-WD6l^_Jt(~(G_tub(zE<D1v1Sga4iZlUM(pu7d85;t1=$0S27zTC9?M^m@crUhA+P^8LQT?%cLwePPsHNn6?A1Q?Lm)moly^D>Y>#<}9kH+AO3ba4Tz~8aPfa2`<qxoHQ0To;nq|<Tc{8!Zl$xM6>`lMYnb|uru>9V6+vsMmE~AOE?R-U^i?y@HWda126<Q3OdoZvba69e>ViSKe)s+nJ~~R3pZdm2{<vh61h^e6Skc+sk9Ne+%vefLb$uQ;5fLqy0{0mzplM51Gu)eE4Csx!MCnBLAh4AkT!(1D>!C20XFk98Mpj2^tHn<b2n?a{<tHz13AsM(l~p!S+-m-Dz+A}HaCm5Yq+kr8Z`U1Otr4LAhh?fVx0'
SYLLABLE_WORDS = 'c-maOTax3p)-?LAiPSjgYS_khb;GA^Zil{?9TG{AEM6o7l+>lspUhk!RsBau$OH%iAg&AdLveJm-5rXmb8`k4K?bSgG3e=dEDdF8?Ds`SOl~op8neCxs8gsHz+45I#oA4U@K(fOBZ;i#+p#O93A3p$S+~M!p4LZ;hngBH2u^V<#xT1T6G^1@D5bgiacsz9`FOYl!(U$chg(poe8JPYtQOa7gs!;J03XoIB67!v$<@H2D;|BZ5!!fb(gGO6c>;v!Td#m+mP8kSDk|U1%g;JKjP4)@wvZmnv8W#;A1V3S7f%NNs-j{5s)L&eRhTY^*-ws6f7T^xud&##$WN~t*qDg;n9AK4y4T-#%m9qIs^iC39U{-IC<A?b)rB+Ef&V$&M_0EEKOatfh1tYc_~q5V*P@>nWQ8Vm{vrb(kyTcrkQgP4P0=<)CPlTBhd03Wdts_90|9k0GBWCdUe#a5W@3cYe64mP@`$jQksnDKzFNEaP&Rn-<#(ib-MPq5uluHis)VYiKH6v0(;B)u9G&4s8N`qV=jdDpXutf0u-13iAX1PuUF#U4rVUib1zEgkW>*+^c--K#7iD?}wYV<6`b3LSnsg}^UyRL98U_bB4J9>Pm;ru;&nKnJDV!Iov01usZ98hBA5az(SwM6}xIO=*;iFXW`vr9Uw7A%XGG;o5^ZaBlpG-m9Mz6FDG6<0lwaV;m^v5#wvzf!Ma$J!8#&J(=NXWzpb9*fkKDS3k)l1jI9*NeL4V8XmQW7)qbJ60HyW+2_i;UE+xQ@xgayOo!C>o$584jo>JhC%mkBImCYVi0HU&D#MMm!vRjkJ);y2T@#qOS7r9mQWS;srh!!s!GU8&-fG)nFqXA5BavuMF5vK@ToPWh!H)k4|d3G>(4p9rGr=(Q;Bf)3fCFOQ-jjffbuym^=KPf&H;7-i!DD!QxP$=nd`|W<=BQQOpIZ*J3QJmKyQZ&`hqU=2)N(ZbW8PC?N3qs%K6QoL>Y}q3R86u8T()Wx4zp1?Jx?c@<Rt#=5vrTQ_VGIxyEGZc&lsGKgHzdDg#~=q2~V^?;Laq8B1J6H%$F;EnA;YB3%7Ev-Ao0>xot2j!Wu#rt%w4Yk$uV9_t#*C(^Lt`-8J0^lo0hmpyOg<omUx2Fj)*6;TR^2Mr_O!QpMT`{6boaF1+AYy4UI>i&9WI-I)I0(|6eUeM(y<q@e`TnIt3$-jXOD!8jkVOf%G|@??;!6@HwPs^E`MEC{&t<y$l=u~BM-?7b-s2td%o=UnH+1>KrNM%4-hah^LM~yUK`1ZhGH&EWW*@Y1^vrqyl(oe(XJ)?7>?{Y4EWb>;uV_raqCTA*vH?Mr@Z?5D0YH|lripTm)bm5g^sq_H*OONiOejKn_3Vx-Btxd{6waf<d5%E=328v1u@QaArD2o_r0tM1T(PhQ_@w##$n19^9z@1q<!1Vhe}qIs+BK{@rhP!IjrS0knZ--B)_icRkQdKVJR{1NHPg<D*177=O4&I#{qx%B&vit5L2wzHB1x{HQBU}ub&uvh?w$rj(%d?edFIwK%-s5L8H>bJB3~R!7WrE<?fKzz8*Y5TPg2<|QDq2bwJ5XI5c7;y*FTykt3_wX8qBe1b5Nz~o71B7o6|i9VzK;)ihQ0Kk@M1dHxm6R7S}qn#>x4`xAqN26b7TlOyU5!ggUe6(6&wboTujH=V#Johf8zohj)sYy}o+SIvTJbDqcp^-2pKg7_9*fDXkz;Q9XxpmcoW1l#esSgg<x1rBFT>(C0s2`6s(HqaWZhN_S!ozH~9vesNDGTbc7!c=;#l!AnTWQnYzN<z00WC!d_JUEZ3bwX~$Isxh*3D65sCTFLZ7mCEH39h1%9nx8bxm((KGR>ABiEj)qXMnPmFGU_AC2}C5R1IzeKHmS0Xhnq)(et>|9ua8G&iC8(4N259x(_XAu_V_kY&k7?MU0k)v2eE>X+pwvRHQQW(GFz;#o(*4YOOw<@^oB$Rs`R(LI?F#aFkpFz?H(~5u4AB?FKW37L8O6j#dwU$uvF=_PZvE;3zDZ$W|C$>y{1nekT^wRs>D(4Z=5WclNEOeNh1^XfZ9rNgG!6y0<p=Ejp4Wu!OVybSESS~Rn~xdEX<GTck~T&Y>WZ2lYzpNnl7+aM}B5Qg}UmXC{^}LRgVmqB&Q}fT47FIBPI8ml#!v(HMAlWDp1Y-Lshj>!dG7e?4}h7T|YH2iH4UxGR_U<!bMSt4orPjGqN(KUrJ%it0`U85iqPtO2ntEp<-bEW0A2Ox-$8&Y_jwx&b;>2!CG$Pmu^L;irbLy8cQOm%Gg|qdFGqH5p8H1=LcT>8?wjWs20$gt6o?ZNRBb?jg=&S{}=xsy94TvD@+h0*J>Cg`(CT15A%xZLzkkiVbp!rw4ZcoeS@S%FHn(5re^wDdle1CWMs4lZmyb@s5Z&e7&1=@bwOQb1`89=ur<Q)(vkvPZ)U4K(RQ<uT?sLh#3v|SfQJ8gWH0hiQZhuTF6l|j8p8^A<~fq2p$J{J$;KlxVS{jOOD3Vf&&|eEPM<tw4Tl`c_i&B%OLz63`OEg?(*sbxIk&z1VvPnx@rPQo5%9gs#YL91YjiAl2jp5MO}cnXr33s%6^CMVD3`8L<w$1L#dQfs#V^FZfFh`5LF}P_8rq1q1KJ-RZ!=#ZTiwt?K(v7WY};?HhQxW8$xQCLHL+-w%wkM0Gcps8a&hy;!>hT>{@tKs5iraKfV=D2ZMrupOwEeSRmQBB2foCT0|P%iBv<umQGxA?s;oLB@JBI7MeTan!<7&8Hjo)UtQFs*Cv->S+wIf`{9tSLA*pd6*_l9ue(a0dRHoDZ19jD|c%bu9WJp4m>PK~T)?0kIcs%%b=7f#XzfI#mb3O?2^>Ha<$@h_*yI=6e@qcsC?~aET)CL)R`ns{@$zZoApe>G65Ft?OhAL{WA>+TqC?!!frJ~d3!RG$v{N_5?1AZLekRbu=p`$ES9i>m?E_P6wk>!ph%!YHwF0MX|ETPog!?{jR#=gt3XlggeO(Xp3gL}}$uJE+oMSh2`)gd$@ba>Y5&Az362y@Ag^CMqY559E_Cc3=*M)Y>~)Rd#CbPXA!<rvM89nF;3_1UO#wz7m-?bVT;$gAvog?>~fKC(}?*%;9}E+Q67LX?Hf{QP9?M$__%rj?6K<^#$-+FvqsxM+Jio&#X6(T^bncpRUMFF|l`3=r9~7<=xi`(OH`Q8dp(V}OF{6vi3J6d|E4ieyxUQ6Diw)Csg2TF7erf(!d04eE#^#IS?HNOUd}_MFHZy7wEYHzv<k+HPF$G^nXZS#1w~RzNaKE49~+>FuEz8>Vy&z7~X9L5u7HnX{tqvC*)aD$!$lRC=~pHU@?fb<RKH9CgiMUTEyRQ6)Yw`R4BRenNe7BeJ?BdR7!bD@14_4zr;$*>X^p%ATTY0%6W_7vq->EbK<QgIG4YR*Kx~)E!E>3KqsX(~*dpFPTpt0i7=z=$(fu1A(;7#7^ih8mc}v#qnGsm$^fw%+jDtqhAVa8OrA1A@Sqs*l^ScWIiHSpk@YV$Bn8-;?<e$g@JFD$KJ__68#NfbS*m&q$!N9A4T!jl@YLf($N`+V^kPQS92VXIMA>TWk0W|#~e1`r#E`5$*&OwCnRMtkPQ$l8Cfe!EA{h}wWP=Z?`03M=IBll-q#y(q^-tefODXP2BHCmj0_ZNoRO}&uDGF*rdO^D=UcNP{q}Xy^YzBN2+;(H5?zOQf~CH-kMG&A5;|r0#=o=tyZ&9S6WSHczIh9+e3%)TeN-wF%noDwKgiN<I55;B@<Eh0V{r;I^BlV42dgz#W*&_vAEKT!HI10+|GhSHeQf)3GN!7Vou-rHaBCxt3K8%c(68~Ld(H;TpQyY#dxjeJTgB}dEMT_=vNv$wlz<tsM6IyTb*Yferks4`Dbsx73e;?t-S!$jj{cz9pn7w&mAd9!ww=On-9#W0jp`|=T&$H)CUQLvZentZj;xr0sp}Q8IHD!C&tIv%H2Ux$q9Hz%lb$bwfmu(DZ&l24H3PxOKT(dPrRM-6!(;C*OIDc?%7HUxNAx-rHVS$FmItwnj=~(s-Lqz)XU#vB<@Sx`PT;6Yk!;PUsBS6<GHrm+bo9kI1Pv#V;$6=X;iF$0m`oU6Uk&C9s*ggdi&LY<4V{OX^AjSTiH*7w>2k&Q_|{zHVAWmjbVbFw3q80)$ndi2SxC|8WMLRtrFwKFA@kPi2|$O$_v#{j;tJEI<L7?XwbCM;D*B;mI{;ea43HH@@l>1|CI;Ar(?SYUMCQn_>4nHZ?7SU4Yk$>-{&v2y=0x>5G;06GqCx-uI38S*R@l-!=fh0sGU>dU%}=wGElR)#auk=Kf@)}1=`<(8ND=-?Z>6WHX1$IhKc90nu9mERL<a0Az#qqRs8grM=c|Hyz6aJqhO}DhJIAtL1heJ3U*7%;MIy0ez)+xMgkzFd;rLK98Y<+uW3X}=nr<3|vu_De3g2zJ+%$xCCHNNDJ^RErP&1*CMY@XbDY5eN(c-rnxjcsH$WbCWxl&q~iwnen=E?Nh+{~wfO%)jOc{7ShuLx#8)=3wnd*^sLFj2VUyan15mg*4T@;Nl5F&D-V^GC<Cq*CawZ6|Ldh3AkZjerD*imS!yj&Nm90hJkqCmVsGrs$<{g>;?T_p_$NAVV{og)4KiOi>@u;p<rY4O=}x?ZKLGWl2v}(qSYw!*!Au5MU!m{xjY4$-h^($Rr-kBcj}haz3_A=+l$=#-3gMQEsBt$Y3@#YnnT<o>5<zYjaq?9Ga9twWbKMyf^gveBCSb*L{1H`Hi(r_`#e3{Gc#(-mfA-c$gdz55<u9oiTT{Vo@y49<WChi>g6R6Y0Dc4(fD7n_?rXu`o;`==Hj0`9xo2E?dn^v(QY^M5--^=odLYp)YeV+g8wlbsj?kzjnoycx$=_d6)G6dgbf*ijVkSp+C)a15hM5QMDSAjPYZbGP&tf!C1H8z2Q`_WUnk+^Ye<Wk%{BYViH0#$+j~rU1avmy7IDOHn?j7M%27Exf<j_sg(@!nIf2l2}+&4caP?N&^y-rM@m?;Ip%YDh;Gj5i+0Eja^TLQMX=l){UKJPKb=VH7NwpO0iU>1fjV>1H>w|^=faPDCc>6EA!g<?>lUl}K?8-Yh+N!r<-<nh*u=(=MDrX#h+<Q)XUkGZG$m8TL1F@T^bcfXRY@@%>g*M&ne*sH{P~(hhPS4J49j;y4N<Tf^j!f>www&ZIw-VpQHhcQJv!qVSA7^wW<7b1VS$vLDwB9-&7;zinX*aQv=lUjjdgUvrM6idhj^PLj>l^$?GGET2m4rE+0RP0ycp&fADqz?KKv}fB|btn3Xd$y#K*oOmKFb1F)O83mP9oTeJtxjDl-ekmD2HR5zazt&F1#%6w!iK#*35CpuXMJN@;mIS-lUUYMk{q)gv?V)iVoRy$N-trym+!Kw}yxQ<uX~Fbr%})7^DZl*8*ljTc-w5{H!GxIlT{OOb!)Jxx%gu2tkRqR+bhXa1rmty!?@tfYY0b|e>uQ=sS3r@w@ngFco?VjO_$n${H^7k9qA$#_wFSuPr^5y-ct%8gsO485}+c!?Z-x`ry44avS&=BPd76$WB2uRc&lVwpJkaNGphJq6oe_UK2jw_Lq^MImL+xMDB8Dvk&hYu(I{E?}dp2yeF5X=BMKq|0o`ia_M%6UUlAadYw<Qj^iiAaZ>J2=dj9b1P&$`qMGfFcu_zxLg8A?YT&)3mhMYwwa~K?S`XV#YztIlj$j{1UhhXQfP$S#<18TiV8Ume=bP~EH+iqM;05H+0z*0%gEJb$%##Zid{5d%{5129(^U&KTm3}X3hMw&NQvRqAXP$WD6I$GAWSbQnWrhJfV`wASXzK@cGQ|<zlN0X5qq7Od8EE3sp;Eg4Z|BMWv_NQgJch*!D<PsY7q%C)SeI95F(@_?gq&+11Q7?81(y>O{Ro|7^3-B<9y@S8)xnFP#^>dA&5Bs2(r*@!$W2dcHbKsY}zbNe6LpF3L$pOSm(<mk{maE;-pQTsDC^ex$e2vRDvRs{nGmes^-$7>eFXElWoZqk2m?c9YG0urTezrC2(-Tq~#?ESxi-rZM8@jkK91!<YeuE3?&Z-0Vh<WUp*_vegL%tKsSZk=EaoaGABDm$8&Je>^&6iI~6L&pp%2CSi$ORV89E4`f{iGB?U1adx@fMhW^=o|3KBIoN8OgoTwTx1v)vMg4eao0TY6<dI5|N3I#rG%$OJeLyy4xsR4Ui!;!=NwP9oFjLV|{4=W1CDke-*@`=Qxs^~!9_l3a(38&HGsv`~WRme^Gs#5dE~Vn;7KN7G!o8ug8*)mxG`<kcKC72R^jY64V5s!iW>&>tS4AyBxs*g*O`|JnRZ*t2wj7kuEH763WM+o5g~uc#;<{F%qC9youJm&0&|^_tvq$w4)0by%^lOMhNKVy8^vJ86Tx)%XmQPmZKDtrSo}v1K{H6rBj;ukh$>yxdvRVrit<X_)CDBJ-bB?-dni-hO<~2{Jsx`56GvYSpH>Sunn#7jEGbL`WSaz?kY4=*YV^I~m*DnzTQYs9;;1A~-WG%Sg9Lmb2s-yt}`<XG$T&3LZDo!^7YpcvDB2<l6rOIVMmKU7anUkh5E6&-fS>Qljlru(N7z6~BHHF?o%Qt4ApD~+e)cg<NqBSCwThKRSwm{MS@z?J4SGd%%{p$)}yN7U+8co;7ETwQ-tacW$8%^S~H5FYEq({IGqmdFp_IekBljf<P)a;J-baWh}5Pefm;^mX(KARo3&dGYVn|^zG;bfHs4*4Q~lQDDa7Oq6}kmh}{kry)?AeaqLCc{Pw`nQDPC;?|>W?^7<BW5iE!^u+dy@2_w<49Uq(X6H>L!Nv8tXXYT=wW6`d0))shkkv>vui`P6y1s`lQE;cyKt_9<Yw>o6QjtDoO~gE6i0Rm$S12QIybjJdd`QD_V(I5D{5UZV;k!QSqmN5cMF|5kI>(hIS6{=K4<;B8YqtT&IEzZ=lZJ4J`-N-0R+L>o=_U<d{wkTjd6#}`#~el!boi=1rzn8Y<AZIKeC~a6MjSoP{GX1yg((@*yF5bW5@NCAeXS%6G)+VxtDV0_e(r5k$Y4E-58vydi|?sr7y6>hv22YAfWGAEE{Q_ENzsdbBv+0pAoOJ!b$@LeKf9cgtL^{)K;KO22iE}`gz6toX&<zDjT_fg*+3PViDqw;*qjNW64G8B|{o5R2nknF#KnYzB+5!tZiKHuqS5CTNn4KQL+F2kkiTa3Y(JZYUy8cvYXf{May@;q*94p#;R+B6&T|P>MI*u58=*m<hvXxta>I7bIyeBXOXE#Un?8mxG0Wn6mVg%>@l#)kiN1S*Q2gR;FYMoOF*S5=vWMf)>jj?Zg%BQS6iK5p|+p6i|3VfLLbokfmt}6=tL|^`tDJ4_UeflV^551I-xb=a0qk=oL|vwy5uuRp9a^%lfOYZbcPrhi$j#E#jzl^!mb(*dk!x$bwDrSJZ^+Wjy21O&J=18k|}@4=x)stxn!ssxj7&M9rU!Km%TR6RJMKqu%`X%8@?0L*AUqw24h(q19RdSG^~}e3mn4Cn#E6<_hw&&cF$$8uyBl}qetr5el7X0eT60+{n;JbB~APS@%e$fpsLb}-BZKxe|nTY>-_w)uKlc)6cWs}!?U3Z5KKCXOClEG+02~FwB5M8{K1K!DjaQqp$h2v<Ow?Pjsw{lWe^Ug&KyvzLX8HNkw%ioFh6nHaJ8vrrGV3~vl|Qcv*?=}yFmC?;^?_4=>UhF2;*8q2iyN+n1t5#4^|U#34et$S^2tIi9X+$GV;cmqgKuGi7FbN8kW55<o1H%F|$@Qm9a4A`x)8dfI2z6vp%W#S=`ig<=zia4H5yH3>v%?LutMn3HB&)8TFWHpe%#Rmz}Agm12a%WsV@@!O|H$-nLmY0yX}y7*+l?d`T-ag5aA`n2vJxJiBp4dqQR;`xBzABp^*|D9%bYf?~)>n;Bn6J6{)8n8i8HS8<YWpFzG&C;2h0wRV_jx6uczRM}vfAe3sW)hBLFK-X7F%4rI9h^uiqd+v>SQW;;0dH*uLt#oA?83K_23$&_;vn$k<MO_>Dt60%|;bKWZY29^B;2y@wav3s-H*}XueHYOM`JM~-KkF2<S+YF3YxHwgww`kq0-E8~TqNq1X6^2TnS-2eBPp|766O=-`&!I1UChw8*XUOET`4)Y5XTgoa~q!niO|lWPsxhw#^nunAsM=O{={C=lW!J961P`az>HdWldp4f&nd*k);>_Pa0kJxRR+>VjuLBxp5v}^XK~YI(e4)w#kNm6m&&s9l5^(#VG;JBLU9iC@Er8<l+&Te*Yj{ZhhZb1%#1ar)&jYB&K2N!@J)uSoins6N?rz)@D1d&O-6eqt8BA~!K|_OB68<e0)%=*l_Eh9l->OhE-qR-VN7YB4bw&ypp~{8w+eRSpX}ev#U`#B6h7(XyFUEFJ)Okf7L9|wDgR#f(H-hs9bNW|Q(=i5tX9m$+Vzx`K>Az}h$RuU2@+U9RSb|VA*|=R9DTr%xi!x2kWsx|BgzA0zO*<5w;UE{30a2bItTS~L5-I)W9(im?4yO4$CE*vFAV#b31?<VdP&f><H$hf539h_B=zt7-qKmgUaT*jXPANe(bWtBCzfLdx~K6ms&2Nr7gWh8Y>im-ldO*-O*Hu<`TJasUznD_+ydAnGYsacAHye>L~|DeOsgp_h#szOsT77YCF7!>n@n9I4cExQ6SfHEGEsR{ESZhDwY+?dOMbRkTM7gANjceSnwcXseC|}F#gdAa(Y@Kzo|=u>)3tfLs!m<kR#zPEQzp1I)_g(FiO?$C-&9I|NRm^^z5a<n#p1|mW0KRdRf(~%n({l>Mpc~Ug;J=?4P+rCumlq6kzs2@QEaZ-PynDdBd!@Fs@5TDsiCnl8nGv%sZ)M|9}yc1!PKb#8l6VDBZp@kXCbS#4;CS0D|I;uYbu}mi4q`zqU_r9dNPH{FRQTq{VTMAJx!{52o!J@0BYA*ByfQr$59&bP<w4q0=JFd6=yPKQD{SxnzN>z+nb!cfBQk;Bs;Kl8l#M5uMTJ|=iyD$!xj4uc{nPT4<;vv)n5PdyVrzvAM8(11iCzw9omk799!0P9!M%1ZD{5Sb#|eyn#w^KZ-E-POjxA3k^98{?eb(P(`H2&l(XaH3@ZL>cs%GJs+)r$Tj4TV(93vg{>i}CqL*w@a)J%&RMuLj{iL#_{o5ty&dPLwk}H<$zUTtSjrPS{s$A~TwYg}>Vb9Ir)qd?ZeR(M+ia{BXl3?1(xDlAuFQ~k$h0`4i?Lu78UfKEuqWleMyAoLaUpki$JUXyP4>eARx_TkS(*l`q0!QS}g!zGdTNfRxZ?4g<i@pw~>UEDkCv=cXE}W2uL5F-+lAv$si344-ZQk^t|F`U;9J&{#@&k&ophMgwE*-tIJ;8O}I4j1Dwt!Hv=KrE7p>>Fe9JQ!zm@<4~d^)p4*4BslVsR$pmV^GahQ6q}F~dvBWHoPyYSK)<Jy<O=<uX$M=R8J`%`8AO3je-|qRqs~G4V9e`AdgnH<0(J3LPrSCzGL@j>t}8bJDsYa&D_)n#6afs$*k%I^?K{*7L6Ogip<tJR|)~T>4QLOK}Nz1rLS0i73K#!PP;v7N8;__qJT7E*}3kqN4tyE@$nE3i1Xk){UaNs9j!f0dmTO8|im-Q;ZWA2Gd|RwU#kA_0pfl_VsRr(czS8KFLs-pGJE95Nos~rxPisEZ7jj){Q$TYIkH02hgyI1A2Tdapb})AOs2mH`?Agy9r({4a2W~0>B2;>!w1D!F0@op~`epfBTcp&p+$hO-nzkbC%seDUb-0Asg&H3409&bw<5<_52#GQ0bCb8Sh2IHFWTUqg1tn$lVo*otY<B{694ekjq5|#8w&Awi=X>^a)y3+{{`cK@F>+nj3~$*Gepf?z==-kf<^4+O@@%&HGA}daVnwm04e)U&hpH<DobSIelj2X6Tv>bw)X%71|^^ry!%bZp$cEBD0Pomjday8-wU%&*Q_^58$HynrowIzwzy?_xe^zB`b}OwY`=&8bkalmD$6#`xEKR$UST$3AY2xOV1qZMlIO}awL%Wtf_g-N><A|@szE!McoIHp5s}Ks7-T%LA+D)s+P2EYlNhDA3a4XE@u;$P*t<eLYX#l<4zyaNx6&b&{cd#t4$pT8TO{1Wba(shg`JDS|s}!IWr7gmv(|K+}K?6bO)vDxcMfc)R~GlFhS|bq&+q?TNZr|B^(N}8`B${?9tOETjxZN;+iWUMsxPk{1ZmzDzx^!7itqP2$x6K>J>mOImXFZ=bQ;P14Y$^3nd6q=iHF-uoW{)93c~hH~`gh>xHZ37`ySfw+WJ(({;3n@cyPJxt2!1`^q+gs0<yiUd0a;4TGFC<DK+D2??$2#psnsM$BjmN`o}%6a&RhVnf*|#!`~}R=dRp89*$77Q?2rus2#%)@X$Kvqlx%Q%fgrR(!a(>QMg3%t(*i*X`6$X{3vc9RuLmUJ8poKq&K|G`^in3mx@}4<l`6w0hTZA4E09kcb`i#FW8|_ogcD?s`<dF*|&qr$h%Iu0b*TvPnnX0W|}2boW*aJQ4=I+M_1-LAt|?Cm#J*Ds<By)Vcy>VR9_SlG0#?)Tmc9%Ve@RFP)<S*D)EGGZ$Ow0j9;4uo+{=<Bn(&yWkX{v?w3>+;;i3Me>|kVNv5wgPDs|jH<l*y5{;zAcZpDuxay+>M`%yV5)-Iv{(0_K37XLniT^It&3_43|kRBTcog$MO+QtA_v@J?=1P1Wt3`mSaW%KsYO`=3-iflJLEaJ969yMuD)#*MOzC3Cg~7ZCU?2OPR|)9lp&8-Jgtmc<^x3C@o<oR{8Z?{WHE>oEG`!koq0r~wZ`!CR1RIC8qz~_qr~LrfI_8D4V9*5LFRpq`b)v}YlcC%))oGuo!T`js%pugxF?YZMm95jxRLhBw#TZpR`%JHb@7w`{6x7l>vZbWrrUg_OtP|<Po^u~oEZ1p<N4`Sh#Pr%nr&es{cOH8pZTXJ{?jY|r+0kw<ewN1<M^z3`T5yXw|}zDPR76gyJCK#%GxlSq$PvtbA9epQQx?7&GKim<0n9DXhZF=G&z%-`O}7lBvo1qzY@iC$|J!W(-3yneODeyEqd3>TeCjtxKUIOwDR2~JZQqKc>`{Bw^oDQU!I$kEdQkmJ&QGf|6bPuoVaqRIh9C{w{zJcP;X_+zLVgw`||bwc3-{~{G$f`^6jr(9qfz4G5+6P6QOme2F-MUEEWpxV4-s27E+Q_OvE(*ZxMbIu<hB^YX^4gzlIhvKSL_QaAty{5~Lm3eupg01jLP_LqVsE2(<TMWvGczKDu)tx)nKSR|g&o6I*sU7|^I%05Gv-3(?%;Sf!qZr74IS909H*X*@L}UObnGq6HGvuyRTJu+6NXF-57zGa@{wGqxh7Og@?vI*_?sHj-bK6>UzbwK=7>UL951xX(H|isZsw;449Q`rl&wv%?FKC-LD4`cmOc7#i&ethw`I9b$q8K|0SQTK1JOk;q2@wd%aYM$+@P`=GXwtvZIO)x7h@%rMxRlv=U4tjHKLCL#$cmcBNXW*pg32R%OAoedwdU<w@Z`0^L>XUX>b%ILdl{G&X2En@+RP1)mNS+@<tS334`32>IDBA99#=9-d?U}=pQSFtlP%kID#>n|mIg#fG*H$WDh6Hu2!gIot3d9)gUqZoCmrMw0&(z8EaB2O~*xx&2>NRZNC8jl}kWR~-Yp6;F`yD@K$%#aJuv=c6Y$whHbs!6IPr{1*EuP&oCbEV|LGTH}m#XErqqY0>^P&xALTVY~eCUoUyJvA<}hr)!}kAb`D(J4ZCafkM;**8SQZo`$4k>V6s$tfgvNPDg4;DEC`@+2h3j#I+{D0k$P1^VWcE;&cF(q-qWS7sRlW-JtTI^!yy1;E9kkQa^{X~a0V#jP?(pWiw%JI=$^Z(4cf>N6Mh0>9@WaaZ3tevN{IqUszToj&!BUHg{(Mt8N<nI*16mUh~>$6h7Bq1S*Iw=%;>^Uvs7LLZs8T%V-S#vgy|Y|Ap+$c-Tpks}LqvsOgnWmc@D5mA&;o?D%G_Bf3P9@~a41RdDsR6%DQs6oQa23)>F<?`H`TE!@5wYgi2XFal?NJRS~ug5;nMnEB?Hlbsnprq#BnGLi%3MHbsq{JoCXo!qWP%V`MOls0N-sS8_6w$@3F{2XBzSedL@;%aIs`LQ0z5DtFA?Kp`v0f1&Lyb=%+D%iTUbCCR(w|K_((uSyyFugQlaJ>;(|x)iNMHW~NpGG$ac7EDCdHhW*Kl|`&NgWU?qii3XlOLfdvM$*!@c$g^p2QUXSQLp@(n1u3nPUfH=i2E=5!@=+x7wh-;U<lxNW1d1$9tS`?xuu8oLsOa6L8F7(Q)|nvO^RK?Q71U%eVT_LO-Ta7Mjs=Pa@#zHA?~aarI7HI;`<(IksD8T91)=ELS07ichp1r{*JLlSvdAV)XcpZIgC#QoVdiScux+;rgp@hlx9i)TENqOAwYy7j)5=b~S1XNZm&a$HaD;*XKF3&?&!H|lcs4MiRY@r_wJ<;9F7TF$r<d{F9gC80yT9H$Un;!$TU*X6pu{`>~LX5YDQcx0JNS!t#Wj873JX<~<yDvzXe{GNACk&tPruXbZwPFy@3=3tF0cj&-(oJ&TPgc@ACe?h{9bvnrhE0}WO;Wl;{nY$HL$+j4TXSi{qiJP+F@3^0-RVEU&E9yNl5+quwBO2H3^uj1ND3fVK0L@EAdzr^}u4o2(Q|m(}iq1^(JNwJXv*kp!2u$Z0a1aP@H~+9$Q(dS=sz<~WRY+CMKiriD6*-+MAN!UHzk*{#HI2BS)!jpsQ><B<e-NG@&;76NN5w%%1Gf^!Q6}w^F;2u2vEflV)-<dddye{#_4g0tCd(o}I<0Hh^u7DB#3E>$NzaT+E%Jm0)Y)`4YF43g_h7>VQ79QX9{B{tv)cRM>g#6DO6Av=dUrY?R;VCWPpsNc+^OqN3yDU~Hu9o}T<JwbKY=S^H>QUszMl>}!2DEnb6yp7I(SWqoQi(D%0(ex>E}fq5xwTwKL$kGYDva~KNTEGJ#llD{2m{M^Hv$3*hD}yJLwq3Mp!vPFV$Yqrk@ixx)hLq$^N}|MI_-K%D%`<Bz3I!S-Fa%2XK^6$=u4zU{5@e&d8O$>yvF<1Ds=iSxm38E?=6BBry&boDTb9e!rG5*dMqi_EczI9OjTCfBnVtkNE%fm3#Akt?@$;?U0%iXEmG-hCJB>hu;kE9JgLpa|FR1744iL;5yi^8-3`dnk$DX-Qlk(RiaOVH#6mjFwaw2t#ER|KvrwHW!XQYnU7&v(F~+^`iN$fVlIu@C5}*?Y|84C=c_W>W2v)Q;`$;5ewJ2`lER$KQTlDe_@{NN^Qqwx^3rFOUxqTIQ-)wL^QEz#%7!yxpgcxpW`F<09KHAeGQZyxshX%ean~95oRWoga~XJK_V!}1#UWQGjj|IeKCX=ty{Q#FvBKnx@=D+!b*!$WvPhtaBislPGrQ*|WsSC+yp8;ydT!gMp68qk_Eh<**L?VihjK%{gec1~1Gh4+Mb{vLO+=YVu7vWSgF)J@V-2#y{`?7|t4>lSfyk4Iqo<NuPIe#(cT9rri#tFI@d&IG<I0?Zk!g57r>}Fx*!FY%rfh-EGN)9v?a5}MP8ypjR%DtP6KQOd4VZ1UJ>lbc?A^&zw#-mx#2aJL9oV}*jRzDgk>XNA%w@SiPEh$93yHJ9A4!E|l<7L?D)t?44yM%r1ffY?<0n#82O~SIQl&v{QQJ&}G=V!1{~t}Z2l-}E0LUo@?Tx1ks<~gkp|gJqm92z7o!JJSI7E61I&}Sn{K-9dr!ZIgjJ%K$UHhYk1dKQlRN9m97<qsxnUkt68i{WWnQ;8V##x0(&a9_tLV05(WyU-Ta<fNmuL1&+-JRIg==QZ-n#z%rNnmO$fr$6j8%tM1rhZ8J)&;^`$qD|`xh!g`Jnk6}G)Qsc=^lEf&Wt+kR9=j$J<`b<&dkkNr#GI$-F&{UDj(jnJ3kbGKWv8oln>O%h$m5vFGMC4gtf9j-2NY}bM5k>SJacL9gAFDncF|`$7*P;V`QV{^lJKqFLGgdu<Y2O7eH4Zq;l4HBZI7FF4{;r`VGyrHWgh%-g)wgzvSm{_CjZBHf3T8?3K~fa8O&aQL{T5DDDkkHj|aGf4DJbA@Y58%pR$sh}J;ZWVApBRv6ol#uigK0+(ILT)wp|J+YDMEN*!*0F9#FpL!=3P^f47PNex%E{cH<*^&5odLD2A+S75rJlM4$%M}n0k5HAEi9Q`v>lQbbw&!GJzi>?U1kM9?i-B!;S#^m=vz<!DcBv`RlZ|1WG=_Cj5ke!t_TkF2xL{;uqkQ*XYJ&LeAXAk?`N8=xcr*HuhoF;Lo-XtDzf*Z;W5l~f=u+M-43ZD%Ih9<d$oMO@L~VEaptSfK!qxuo#+e#23aC8JUkY<a%UfqSuLYuInM4#C08g0aJI0EYG)8O?0rdNxc3^sN1r@wbsA&&zLxs*C5CxPHKo+`Xrv|i=ZmB+C#<f^2gv|Ef=@jbem_gy_72ZC{70-QlEZ+w@vz@lt7LqE2-16IMI=p=zwn^HXInRC~p7kL-B9l1r=uTq85n*CJ=kH0A_+>okIlhOR@QtEpx?lL|Qz`~X-nIOi%DHaz4G^>YrX*fZ)V5kb)!Mowz{1W(d*CNU`woI$MS9J0&4?K(zmxQeT<w}yJRLY|OatVNmK((v1uI6c;drj7m5=Hn0WSPzZd~@<u&_{u*irDH)ClBa$(CnCw^rY^#kI|9Es*cmR!(1A1&YwZ^Kx7)Nagx@rFQwl%B>FzzvQsDvx8c$9mO}gLtG7Nihn#~1pgN?I&PI++qi)W6PhbNTW!*BDX>C$Na2ee%XEuI6tyP-pTxmGdX&!z<0Q2$a0W9W-h_mowVxjQ{ESobdA~rbU7U@uOc~5cMYiMjk35ejJv9tV;O=9#7o;6Jh-$c@skyYbb?4K`)Y$Ad!pLYs+c|bzU{|Lv=Qa!vc$A9559ZB)xyR7n#e+hzE5mR#B9GbOne<8O`~g~ut1V9?gtdQK2%2rP=W3YUZxr7d`{)iFl&+b;Wp49rb!HOOWeHp;)pn2=uG5Z_%XTrArkObaX7kP3dzUHCpfbwS9oPA21e{wyijDAtMCC?rR=CJT?{G;YpTKD1og^~595{2#<1=_LM<y{FNiqnuH|K>wtxb0u%=T!`{>?fni;oslEjS#f!_y0uf3KcbJ;4-36wtPBdjh)&z>$YDs($ig)qQ8L0*t~=%k|rgR0{gVlyTLg;WHAA^nYC-QnY@W7%<ACEyvmyYAgeIjv)2lNZhP&#xXacpl6SC^vTV8RKr>fMR!VMxDEM^7?%}-MeWRQ{nge5v?EWH<}tzV)D-G5w&Qvo3fQC3flZ(&xNN~mxCsiCVIB!+$8c;=8S(tWpEPtJ<ntfFt{dI+NHROO?YF7uk#oNu(X!0i0{`2$KX+}=+PO9y*{f+ojVg}?Kkz_qs5M8f+Mt!V-1X{LKs9sLaVUfbt#av08#>M@P>^o<{#a{8I+^1QHQI>W1|Buj29$=I{6-GbRXA-}&tBe`4Ab`b!yOD{#ZK&K&!JwEYNKYHYfByiq#L$cp2+@i!bdHvQCx2%ERs;!e<BI0`vdPu04xVZ2af`vh}c4)=Su5V;s$k{mW#ET3~cjhenP)tOY6*#RFgn$C9yHofOZ>hf1>i_`7qLElE}VXZA@jO_Pn&}O@>U8Ox9O8s=P4-BT^oThI1w-+GwUmn#2pPK)fy&R8gM}UKMBLy5i_XG^)Om7x{K+BpQCAGQQcxCL1$D&n29B<^#U%k6g$n!WFf$vv2f?Jf~Z#d}*{+)Np;=op}n3s9XbTphAq`;3jn}QBliO3EJOk?C!Nsm)yRT61P;gQb1;NZHQ<g=&>4%%Bs;MW}&_4n_H8aW@cM-p&Kn6F-EVsH(IK@qm+>9oSqhSO;%-FGn_5!Y4qw=y1tQa4QJw7?sl+*E#)dFg`rLtd%46L9II~AYj@{OFTW-B%YR$ABta^Je?_x1alQhqK8(dXk2`45eT8&HF&xHBX<cQ*yWV)OB28V*@3~UG<tb~NU~jqWT%%uYiI!ir1eeZofOaKx#6@!<Ml}&6a<k;n75el>^g5q;IS8Z8q17c(HbW!|P2zn7gV>riR_f&SLkiQoL<P%bsA{aPUgszgztbT<+Vyy?PRW~cV64%RDXLP62${T?8EYwlX_ZY3%|dGK-W*!EhpR0oo-f&!9Bv+Yrd(TUV`p1NF1h5r7hIT}QCX{8(CA!Q=auY|@q0=NlpO9^*<<&c`ZzH8ZxKI=4h_=Xrd3<EWc%r;F%^(mi#OYkkkHfk9nsPqUU=8pW7idjBNbGOQX9gFN-G5wgaLyECTnJE*bFtt1C)l>BM~D!+5AXS^jZ?XAx#2EZJW_M)mf;PKseS#Jh9(JoK4>v%u<jcyFv|?K}%D40O>izS;UT!&P;74c%wdM$1WDtlc_;2_@OkFG2|yH0g3q_izt(~MocsD9q$PA7r5E$Wcsdn=Ph0xQn;Biyzpa3&C_PgCc5nkWISpOZKp0<r<>q<B4?tBp37{wBpMtI!fU7Zx%Zio1%XbIJc%s|-k90D;O*ywRb$T<6#Q4Fr>-;rB&TWcuDA@ef3fBJT)(RK<580{Jc9?4Z>SqlZoDJm5)uQso_lG$`by(_3S`W2Umz;o;U-_BO?B$L9?FYkmvdMo?{&O1sg&8GFlj;*@Qr@zih+Xe-R$0m&PGqW;(qWxgF<sZ^l~l}84Y#=W>@gC62GD{#lHR~b!JIHBQ;2!TRm&-6CSqVOhjMx`!8Yl`!W33{r>9y+I8-5wACkIwO#Z<#>M!=f6GI(*>38zZKh+hxT8?Rk|n~^txU?1N@tAe!lHHFD<j%GW9t(|`nE_fo2jUfb{Wj4MJ2^Z%HH|a#cU<<ic&F7Xdge(Y~ikZwm$Rh*PV+sjPYb)u{}R{=`2S$p781zMLNtE(7FqUNx+oyjma`Vs}7uLqNO|P3Y40Br$FaA8zb#pf1>o<HQOke(JrGN4Nfq>nabFMP{4%}KsgeXPYj*0@f@a&m{FMhlwYFiQ)hvBM@{8;QZG+F-Wao`vxV&F`%YRn&~ZEBzEC(pZGA#Te&$+jUw@)}UCXuz-xcUtH#h-RoZbAUhx59WYvqv<KWD2t=N7e_<Bd;^eRQnK(JAO+GE$)i*liaZGsELvpkT*l*2QpSOW;twDC$tAr7r3etOL*8HroXj^6iYG^Gh~^K+Fk~2X|N;T{h+gt3Vz`ItzJpUdOo$E_2alnN63!i@M}~@b==*8m9g~{1+;H|1>h-f`U%d`35rd*>Itt3Zmw(*&l;4Bd5}S|LynP@4i6Lyj_Fc`QxGZ7f@A_MOT9NRpK~96{~JfW-XK*&kyK6bf*h)0Sf?x5((M7nh$M;oZ|j=HX}T>8fq+#5ZqLm`5219Fgd|TDSave)k`t!EL7fF6xLNp9U3~7px^y}cin#is~zO>Nq;Ee5R=UhcH#I78|QF5?%7LO37_y7IDAIXQCNVR=46p)OFA(OyqRd%<x^64)>P#N;oXik>egfApNz2`#(kjl5vFGXgQw!+<<7LFE$PKN-W{6tJF5n*PTsAHlntRr*HI<VkoGxA8D28$<wWi^g3L$mP831!oedypBZm<)?8&9hI1+)el6d%(AqCiuoA8!5MTh45I$l}Wo8FB%2oOTm_=oH1w6pu73pFGgZ8Hz^MigXQlgk^Tr7dI23kRNzrHs-t`e8zyz(kinX<F0WHM2lB8PB#~9+=!k4QaT)=(9Od1(j=>cHQ@y5rs^ZcrI3#Jh#OB{`Xg;$+h6W>dH!_mbi6=By}#Shn(N)!7Rn`X=z!kgg7`Jb#%+hMR{<q%AYZPIHw%o3<N5bq>@v#_~cSsaXMSp)Rm`GT1rcWQUiP)7e1#9{}ZtTra{o@3Cl+EGaB^A*!;GzSu6Wo)$1CD?&=@R|5u(2u8%Up6uD|=B!e;?-_*>O)9E_{z(t%;`C+!gPpB-MiNZNuI#k>=oNGw(U8%68gTk6Kn<2fs7yQF$uMtncP%i9$bbCmd1%bD2awT=Q=NfkAi@om2>OR7vHz8jh*=+=afDNED_F>+mOW_Mn2D+UNWwW!)d>$g?2;q$dI`2;MJpN1;e)+odRYOq;aAKL^r6vQ%HZsBYY^()ki{`n#*Y1IQQZ*N*<<2@X+RV!s{1^NkBresmwclxLk#~;=X!~a8{Q4Gc96!Yn&)eCGey?6&Pnpnrgl%vjTzPQz+&t%5A%~eakoyV!3Jn1mLzsA0AT*q`^;&fb)gK!nS|y&^0#<T38pM{Ul9Y3!p1Yqey3Mj`HcFScp^I}hVzvQ}bh&1R1dX~@*XxKP^jp!qb7F&cY;$s%OH;HgBh%6ji+LKSCucG|c`FUCOw^(Fem-jMHlyrjMw=D#w*`tvdW2aR%-hOeH24LE9tj-G7Pl?Xpq}$#MD1u=$xGTO6Mp`*S!mT5OWe?G@7+8H(>~E`*)-xIm5$L=^BPEt-}$HI*KBIbYVj6>jt2Q;CC_1VBQ0Dz@>NcP*cUNR@r^cj63CR{XYESv`H6nX_p3f>68Fd=bGXvQywcV`SK9h*r7fCG<ky_IiO1v+U3E3W={w@$my#V&Ma5EB4&>=Bh0auxpNkf?j@(48gtGlRN?JU!O?0Budfc+<cudS;wKnJD-{?E~nC0Sh^e;6CMwT`FT$*FIVk{39_M7Jh&Ws2S!k3rr3RQ`)F5*Y<;;jDsmq*zPCH^<gBl!Ps=l^Aa(_DRq7wNg##vtoQQ%yG)85>hgx0tD2KuBaG<70ddYx?hh?R+{wNS8V!!xd;9WS~mh>7b#To&W2XZ_x1`6Lu50$vEG2U+lESnhG6JcR)#zcy^lq@gmctGk(D$Cz?eLb_Rt1yWaKXsN>Q7t(ZU18vy&kLe+DG5seeKwL>gNv$XKGwVUVVPyT`I)Nn__f8fVE_qM<Dh7~T`B}v?XP8N<00o?}4o}$?nb&NWwJj3XnN8&?mTa*q!uPYkfi+;3I9^MZeE|DrPJv#^Q%tr6Ld_H8<X}s^n+!XR|)`?NT-a}=<dp|_Y`@ZYE?{P&1Bz?s<zw73_EA8tBRv1uBF6M!uJnR*Uy?ieoj;G?k^PWBk6C4_s#)dh#Xj)^0B>H-wZCxj`EuM{D$Pcr18u%51IfN>Z$w0HD`v%{gcBCTVH}*erIC5v_>fP}W)^|3@1<g^ssq~3QU6Tepm`F6yoRKyy7T9}*dPi=1Z|<7D<imT~{pZ&|cJDeG_uVr}{NWCnnxk3Vg#_%s3FlV5u}s(!|K}Sb>&z>8rWG0Q#y|qQ=TZxUh7Xa|ri^@AeXw+9<m-V!3|fgnV3Y<nfA44O%ED05%A-B0$Q}=kW)cPnp*mfX3{AkhZjw?a3g^Vpk@paP<J&Ao%($7z$Wa-TAt|-nb4rdo-ZWJ+oM)chpFtm6qRKOIM3ut(c^`Fv<Vp~&yscfTUxXaJedjhX?JV6`BF&fX8MD=&?^hkQ{Z1L--9l4(EwSSji?rM4`Ox=rkYx2<a>a*KhOyL<O9n#4OgZX;a$=bnp!r_@KqW*QoYs8j+0k>d(UkYHgy(xMAwX0OoH849H`7qm-zVv~-zh^&?AY@Ij%GZnPe0h~DD+8-V}{~16fU7c0d1Q-XCsD!dz+w^BZ@7$jAKc|J{D7;)*K+vK@na$y<{!{>PhA4$Y}uL(s5-0_u>ylxuUF0uG9Y$HFH0pULYByUJ^Po+;uS^RcirPn}m(<r8!TBg7Fr4BJU_0xaJNKJQN{!kcL9rNdU3<;If>7%gyDJL~Fp2=l-LOC9k<GPsL>5u@+MX1vI+JLL9^R!Fbc)=}_qM0Dw(_fyi~$3V_S^$9^D*7DFr}c8wt9Z-k@}eptGY(8={^|6x1Yf8e+l{4DjA_rg?tz}=aTe9jt{YB=xy;OU)zRN=CNWIZD-++h!;esHRdQP((4GXc5XY_KIQL*C^EMAHTpO5@{96+IuA*ib*7q>|n?X!B@1YHUO3h|}f58*)k6^`X}@uc64y9m{#Ra1cbgdcPuLm^O7b+n@tKpnk|9%@_};l?R0s($j<6XTUD5e)sN1dJA#r6_lmfe<pHyS>9AT?>N+r{{cM$eg&^xQqEZ!EdPcKIG{s0{1zf&q${{wcz~QVbdVSN*>8kScUQzQBw7etJfadUftDH!dE{wO@SxDH*D_KA>T{g?iH9;9(3Lz9F;FJ<cB;7e(&?NA9_a90Mvpgih~$aob{_|K<dZltZ+aeiO_+)g1`<^-U0u{oAN-AL@rHgMIJiYbH@4XQ@y8##fk#i9%Hg(wmlE-K3DyOu-FQaoF!I_ckUu8&_oVWZzH)AA`0AU=RF6V1>r!w6RZfLBQzpWj2K|RQG+gor<QNShQN8Qt5J}=gKu>@QeF~L#)3FeN01Kx%ItF*nj`uAZ&|VY2F~^2xc_(yS06d&K-ugHMO97NeW;lV|9!k|KJir}oH!z?8xpx&H-j;}Hc&DT1;H7YOji}uYgPmat{iuVCppW!2?4_u{1n!6H<OC1R8UhbHq);lRmX%DGWrIApAk3=1z(Zcg*)uZHv{vjYgDl@4+$J(`%!`F1=*B6)17(iRmdwoO^25H=YM$_54*BEHufOevcwp^fHv<lND>-p8Y|2FqPkdIXQL}7>#92u`yI0j-H(){I8gs&Rvc+)}sCF6?NNN!dp2jdBbkRmOhdiY}XiQ^>sN;3O%@7~^2kLx_0rc=5Oz)BxDGz03hqw=A{T=eaP&S<kW9eqC-XF@W?+50NvgZ=ap&XbQN@O6`pXJ0;G*@H}D8n5JFC^Lx=&6rO20eSsJwNxq#Wca;J9Emtm>-9Nn6{MSHg?Wo4tvy;`@lad*N<>T3pMg!z-t7$bSbppc6<riILLKRi7HAB)j$=oL^VmHr#feW_hRza5ujH0j=UT~TJ9mXqc=9q{u6!4=BV3<C66E`;{XSNg4&J;jj#9+u<<7jsi=z{S&?0G=tr*89l56NsOKTuTb<#CDp}BufQ$|Ou3g70405H-n$62tsB+P+z_B>lLWV~4Mgg1GL2JVz$rT;%e*Q#d5k1cQPRn(N1a@zU7Ni!5h-#Bexot!;jz!Pez_FmL1%p|GSs;trG?*`pL+d{S{V~VK7_y06LfPU0u11tNlbr%I^4_of@}%#aMyWb@+0Oar5lzO7<e0R~0&{fn?ZJiXwRfYg`*Mp27gRBDC&X7R7I_pF$*t!ci*kbwR0On*G6B%CA6Flbqdl_k&@zmXC)!JQ(KSosAuMcQ$Kt{p(1-`y)`G_AsoC$|ia)<dkvEqvhN5rDEQelnZs3?V2aY+)Y`O7R*fP=4ZoMMh%u-O;qvjS^Bp{73Hsb9d^Zl&tykHMETKuHSqLg*>#W5%g_hk@WK4_Tqhdt^PMT_EmfecTPeJrjlY6ryvg%PQ0lEjpc?Z6M|ok|){4tCkZie^3mL}XqcaV4%1ooFwb3@AX1hkOmL&ZgrUbrQ}7embm<2iSS7^vaCH4sZiHT@Sp{(wIdn06m(qxUbg_JZajv!hYW_Nd@O|Pn>!J{m^_nZ=tY*e8=KZ$OnLx>jz`_?TBC6y}kZ||6jY&*$ofClQM6<)jcC06o}@g=omYIJx$QdqWUOkbW<OevzIkh^iJWKtF#LTXo>GCE8FPlaWZ&p9M6Lg9_Zw$xZdc<$;KjhAv|xAB;me301wpzwuJ$g?-97RV04}A^l;BJO#YY)p6l~+Qd@`vJ->*PdZgw7yOLbtS+O2)QwASbU}Cz-Oj*j@+<rhj8Yv0PbZFKy+l&BwC_2wIT|JLdXRb#xtXGt?V%sCX5kBJ~Ix@)dD`Hl(-fPr|2~{pgSypDmH*z6Fdozdae8~a0XdNR-;PTGmNoCDKyHLG2MTAuq?h>Ta;OvU}kW}b71YOpAcB_Sfo~}*t_-tccD$VZVc{1Uck8K{=uqdl&QSNAm1^^hzoQ1A!3Dwx~jszVrsNVl*J&aKUJ)=KxgiXzY8XXax+qX3p{;0dGMqf3&{emVn<RlGbL$=n!jEu6@u$MQQe@(tEgADyit^j;eg<{q4O;j6N!8`hnEh}VHidMkxgGW%0c4GACr@$ky5D5oLJ0oWqDwb`?{AhI)tXT_4gjyTILpXSh0MX{n$@<0VHGEF*L^Q)ma#cE_Jzf16G`Ru7t2y+Rwq|k@i>=KWxrl-ZWyqKQEzdCnwTe5-2i}%EW|T=@|2=w(P<8-yZB*tK-#ud0mk(AbJblwE1UL6!rK6h|?elNCtZ(!xVrU21mhRr(UZLU0-yYs@(<nQwZ{VTuba9=>AGdjYFs4MP2Cl|NpCWH_8-q6DkD<Ao_?)AqFiUvj%mGH)ZSJziF+}tT(H<_{SF(K0D34sOI6y5DL|B{y7YRvatIAv7Rf7ej&75;|m^J%Kv{*R@B><OzbLQsMeCBkM?a+%z<D~7SYQP_)otwXz8Y`n=lCNt^c)t2%DaM7}v~cD*M9|*Y^8|3nfaoN&X|7zYV|bkR#qRBI&p*8@D;|~aNP1=Kva$=TNL(h-J(z%Hty)&sAVXEoC>^EjvN5w<{;sa0=3*9@+sdBSuD&%-`$18}L276oP=*gq&4QqS>eMYV&C!Wi?b-aKNt+$8D^jeyu)8ppcGB}$CYux_F}b>29tskYviyOzLpRco`wPb->fQ8mM6YEkUJlc4Qtx3>?*VE{1!4u%G5jFN3ZyE6%u`m8!HC>N)GcuB_<au*G89+d8)-y%+U4YH(O`?hL3!Z<>lM)EA1CC(pcRuyuh!dt<}W`zF$cI9r^v(x@mH<@^!zM9^KP{~IgiN)`cxb$lJz=fP;Gt@1_gR5cnlf{&(Q+bwz?9efsjr_Pnx|6F`vm4`lObT8VxCdyy-)E#2kUs`BUN0z)lAW9@KEyj@p<80Xo?PsVJdTxql5d8S}&&z2J5=sJ>BvTC`Gxd0Xj4O`s&Pl4NXVK-!@1;|>e-q4BwB0t=xQdV$aurB<k?vrhI0)42hhX`c?V-s?kn(G5ZKO_R1zN=-84S`Z*wM`jsb9@g<AdS*TjVF?&0K$Pc3>_PNK*r6pjMk;4?;ljfyXS{2)Q~3P$_u0Piy;Q^xjjo<u316egOV|ee^8r$T!OI(b4zISGJhKa`qZ2{LAZcgG#9QdffvGSTi`$Tn&rPYLBK^p2;iS!*mqPgjRK8e8N_a8kL3Ti|ndFt!nSEz_L2AbqF_R#U&aIUP?fsiL)}0+Kb3DvfeaigEaUA4~fXTyQOsNbsk4EI>WfwXX*Vu^Y%W%ysY2_@NkgSibjupwCgYgUi)*9fN5Sg^abQESwy!8UWO{B|4%qk`7ML95Xo1im8G|tR<VBGYuD3F#=94Zo=^p3abAF%hL7o2&94u^|ehDALz(%~SRgW9(#pQN9Wg-@q%8bAcdgfSccy_)O)K7(U(^wV}F@>JMyA;4r_n>}=rxr>|3E3Jk0@k@T8{3r<@3f>30F+tfU6@}_EE-a*~=Ku}Wik0@<DjpqMg=*_b{rs7;noOyvzMHWzGd!wmO9m0zaMmdGl$!vBm)m*UK4@n|*7lh%I$RlO=lD#T%pi2`dFUjywz89~mrsjTR_r1)E6Tvu<CB!7s=b8=bP}F!tS>J*kYQrae9GNoqH-<Ku2Kd~CTC8(H{DKAn2P&ewZ#urdp~$yl9e+}>;oRWKVdrT3+;WGxW|erK1=`^a4H@g8{+$qaQCiKsyrUffQkH7gIHgWYEoYDE9x^6_4OcWdZt0-Sq#(b5v7GIxXIYPoL(zt+t;e##PwdRV|ju(8e3y|yg{#3BfHSRaBlX7qX4-V{X(``uT^Xc14k$exxzhA07zxps+_5@axpPxdd-(@tR#{3g~<S~n+WjAuDy$MW?p2}elxKT1%TageL+(y65Q>~AiKK)WRk<{Nqf$O+OavkwvCeo;Y&8@RwLE^uc&&t@CGC(8d~0LBvLj~d$xu`)Jd<l)MR=cR)_M0)5N&_P4epWI&zITW6Xqy*DO1{PH>tdrqe5%yfb%JedUE$rYe9JZY`f)Ey8)eFF;2}Os_Y0klMG(@lBy2q{$U*FnPg-##VTozE!lm+LLFhO$|r1xON4t%|A&j7c?=gEC;>uZNwp?g?rm|%n})!g@)Typ>idXLA#;?BWA?Z@<J%@k`P^6@UnM_0Z*Q!(TyHtEZFE9Xx@_tHc|KPsaM~_2$6dNpot2Kj~0}EU(yw%3-X*Bb=WBoS?U3)Y9MEvIu5K5+Jaj>K)CZ=$XZ}MAQ>d6t!90IxX^6@Bw8D{62+TV&J#3|&-EIOqLw$9=pA!{vyp&wM}L)swLa9drP=)G&3`nb=AMz4mFmbI(klgQLwjhxaRK?vyZYpaue~k*B5y{)qAG}k<C!F#@K3gw+jrVey6Y9ln}}tQe8B>ri9B6gQ0hT6c;=<Wl6N~Ue{!f|X>#L9ZXCbM^mpcvfA}xNj@&FZY1zN_U@BdKw(V>BwS>U^_4nOZbYUl7JX*vjyl6&42GUoRuBy%VMd(4tg;{g4nlaUlJs+!i0Oe|IAqvWi+0!tO2!~!*Vh@K#YoU!9iGc$gB98rO35cI{DQoRu)_Hrp>7N!BGbqfUjm57hy}ss{BV~Wj#n!fy{S!}F!(EvyPQJc#TR8B8`zSK<bu=5a+;B_7<n?hXie4q$Mvx}oc7L-=;dxL<l!0{<>=+L&$FTSxoVL26HLSn0X7}hfDJDiP-;mx$EjGrtHA2M})LLdg4tI{{fS~JdtKoQv>!c=?8$VU6@K{$KfGM)FszF7!h$&xNCy-l1qo5HqCvD`|m|SD$$v%oRbb9I!OUWBTK687J77b55X-m%KZ*ptqlqN6~vJ((ZL@VB0lWF1L#$f^n6DO~D>BFKJkD7@!d>D=yUb4AjT)3GuD`pcrlL9PeuahcUOB3-dhWeD(^=|Ctlc~M>>B@plXCI!PcNBcqe6lB+kH+8FX2|LRT{d)cualTI-c4MCU>$HS#ysXim_`du;w^?7QADp)4lmpfNZ*#l@f0~%<Li0|Wa>@(53akXeh7j|Jsproq1(y64!qQiOZF!omZD5J?Y@4+OQASYnI<N(9q0hKbFt{e!%}#sjS<O`L7U=;JnRL4aD)~D`Me@yG-wkkzU-{k;v6bq6&Bvr3k_VLz?V@&luYJK_~O`bFOtaU2YY52P}|v?73Is!&X=)DJ>M{&G)p+~!dc2CKwB6}X5#~y=%LSz6e_ZOg^u{r>5e2&T@M6gS`Zh`mb#Tvj0$VhB=TVd6-8Og)5Y=rk0#SKaEq3iifEp}UgF8UMpou**pIXglVsnG+IKJc`xo^M?X)f7>grhu$x{~WOGNTJq}jSrGrlVKoOMq<VCMN56VC+9HBHc%J|K(yylAyzXZ38YZs0ME9CXt*sL8G!;Cdz-mC&hzR3%s2Ed&6|aZ&g00xunJsup40$170}qbyp*hNx^&^lgI)b^g@nOR>0bi>;7=ZX}(#BortwCX1<L-L8-p-7huioSq~>AuK7t&l+DAuC*fn+V~#?MZ;Ambr?oNKd;zsBpJ&fS4R7Ept|aLfjiGz`o!thXI=YQ%M?MUP{Cl=R{8lFEgZInpTtbnmnY`Ov!yf$k6{z>^NOtzd5{`T6_YLO(uSM2^Ap8Ti|xK%T)X@FCnT8fh^6m;?WVtWU(;{jcT@W7JL;VUKW5A_S1=_i0G^#QX<rowS{TthzLW>LqH!;IS{k97{fDE0-C-j%(({;i-b(-)bCxXMi>}btP*IoZP#{$0SaAaxu#N6c{P(IHS&rzI=NrkTv4heXNz|Qm^5IlYN9OHv=Gp839{Drz;#xM+*Wd$H)-Xs1*yC|>w3ny5Kn_}Tx)LT#8SRLyiI;6=qHYmkRP=C>Ic4rLy|RWB)EVi5ZcI0LS@pufS%bVXGgK#ljJv#jFsGIrh$MN)PM(_fb`Z(5=QRx_htKvr!?V_SR;KiNA1-X@_bfmJoyiY6ztryqdl9>D2-wV%i@p`b>z|}E6&MzIr^sCJFt@qrPkX3-!effHP-8fH8X;g(M_IUW{CqB$s#Jqi9eBJFdRYv%oD>8J3sH+}PKnKB<ifIz(e6AP=-6z!Fi;cpGDKUb7c@kO4o)C*X)2IsAsegB=d^x|E?yEmQ2|;I=S$EoeQ0d-S!CvUe#SVUu<dP;J#7P74^8`j^q(#KWZTc#m5w8Ppx1no@=BlXnbzLE#^=k-k&N#{nRMT9CX7pCw6?MqZ<Gr^=ax5|&xbwtqR(9Sa4bIDjWqY!zSU?S<~4)N%?s^2MzRhcoY{<^^vunxj#Qxu*DDlr&A!_woj7~-s0-^i+vaCfQUmF?1$Nqy_b$y1#R{tUULDJb4tF>wB1aeqIxcl~q4+`dJJon&r+9vzTR%6YqteWEh`jhqCNn$r^l$4A&fM|M(Y4v#pSN?)np20-xaaBoAnUcyGpE+m?%S_#yKjio7P<0U>yQz@wIM>e>LjqaEx8hS_C<T(Cm7Nff8gi&!-ROq127DQue8dkV=;Sjy?~mJGYqp)Ho_v7hF%I}PE+-Qj`yE^=lb2;`;IAzK9UqYA9(Vnf$8bNiZ`C_&Rs1_BQK3C*^Dz<M%-$&&mgCgTuuf{cXb0(Y-O^tJe*V=Px@^L9rH*y;JZW7NujlH<fZKsNvWaZIcUwrY#Tw)xv|m*fpWdAotoUA*qEF`=y>N^64%uNB%kvfbXlqdy>W3a7cFd@_M;XQ%sMn5!Jxz>t?OF`J)TA$_X?upMM=DCS%-$m-t5dSF-J)UqnePPA?O@O9##cW)*U&?M%EnJv0h0MyA<_`GRR^+jTS9~+L#^(+x<CPe|-)=v=Q;!pWhiF>!%XE0Upj*_oG5KDw_}PN0`e#Y3W8LjO>!_I#gy-R6aaYZ7%IxYa#0a!*=)Wza7sqHh|YR&#Oqj-6Hpu%zMuD&U-g=+cZgJmtkg`wu5YrXxQ7}*th+kUv}Z8ZVIYBH`<fjxfLb6v?aU@FCB{u`{Lons*jBL*zgj`_8{m7X%$;arjwJ4ZiEU2JmJYn;V{^=JqT<aQ2B-8FZ?<51r<_sIQ%Fo7$05DWleON$Hy{UN0;LaY_2-)VIxZ`i_?L_sNu+^8i7V@%7mk4z`~Ky1FQ<ZQB~zd10z9KnM-}iI+Ht}v^6fNFH}ym2r|j`ldl_N%6hOehDDAo6vKFX-bxv=y5P17bSEu42hJ=*^+*6B?;cCUbu2&B?089q`IkRI_oxPF$-RErogJ?!91UsM@VJK1jJizX?CcsA1h9#tuJI0BD;t`mJ{IkK;+kvR<?GtQudln1?{Ey<tK0BU2^5IWnq)eNfT4x7bl3~?q+)1iuZweoWv6Fu>W=wTpa4-!G1-l_3+n9g!>gR(3tm?KvkQOh!a%7w{K1do(oAsP2MeWWy-t$}nnj?2mfLZ?{y<yE5j=4Z0_spUK(2LwDk;+d?@kCQs}K?{s%KW2wA4q(D>{PC#em(pJ`~(P5VV<vP=#qCYG@ucp`{@!a}-qI2gj>I&O$SV52>^RNoxrgt{FU^Lnj5s7f$j^eaSk4`?NC_$*N_8kU=?C$CDYkDwq@LZKJ+H$RajsQd^g0r?|r*jvCi|$G3fUE&8)I-|;Af2=T#spVMybg|cQvrqm6-=u|Rde=7A>=#yR67PRw;XK^qQ0bE4XMRk>_%{93wDv>qcg{A0^h=+1_z7}o4+w{oGBRUbGWI~}SB2mg2!sLAQ{6k#IAX|tJ1PGP18&4Uz?VF`2KwWgtAh6A-i}W%+O<4Lt?@iybKdd!KN<`lHkPS{vCi$zt)Fsc>GH<0x%(6m8P$r0!o99w##`6t))148s66DYOX7?wu!sURzD3yk4q{4*~fE!PnxfE5UsfNqJ4bZhVl6E=x5|MJ@DdP|_WmJsXly_lc?+BVA;VSMzy(h3RY5enI>&^fFvd(qeZCtt5|Men%4yMDLF!65oS#Iv$%AX#(P!~(0Xo8X~J^h*AERb5x8TLX=Kp+T$AW#Jqs`|+mT3=-I#(*a`?a<8>qtsLOzF8TlCjPC9ayzdmab^jeFmj2PRjZL=G&jQ9i8$I2pl(4bO6nzcKscZKoPnPqppm!9MB(B3f}QZv)HWA8!xM%J0KJVPon24G&bAv5wA|W<`h&08glm&N%&>`A!7u1x*1+k}Pms(5I8~fFuD)G}oZ}+h$%-Uz=-N+_B3{<7@n176KgIkDTVBvq?&7|F&%+oud{xneY18mvw&67UwC&mb_xnih0s0!7;h2S^zWC+2vZ0LL{!|=t_fay?mP@he5bKb}kreO!cD6!Lzruq2ih}R9-QHt~kqpZ(B;uRUq03lyi$CzA)0eAFEA}~nM^hn;@Aj>xn!dCNo4&M7hMpBv4&zLKnwMMaB=qcs-kd1_Wm|ZKWJhIhxcQ99%1y*j(x>cb$7x#!F1?+?J>=vdem})8r|BnOd3Ml7=xn)YFF^L;Pp8lRbb7m2=<%OJ*gJ@;`pDMjY<;d+@6ZJfkz>d?1~cou7eyS_@iQ$I*NzUp1a=L_T&FR@7va5)a2q5AaVd8MQK(}NH=VbYdWkN*1*5*KI!#x^`bMv^ih8uw&ze!BJQw@u`JiwI(Yv2>rr!JIJq9XKqY~)S@_aW}_BrC)*yc+XFM~K4u+5aX%TaD??KvTjbU305u9dmhdRzch)cS1MU3Al;A8b_iBPOzd*#rv%67ljmP{ARWQO#ScJ=WR^H?;x7S58V3iqbE6xj|6Ft2(%AAwDnq@i3J=<hYqc(|dlL3?ubcY~x;yzkj^e$GC?&yxrIJ_>NSNSGhs0f5#D}hit)6rkT-~$QM-*y=z453TGIjeq$5w%2c`AX5ZGMDIMqDhQZlhytMv`HG@T%hU-yqP%!#qdDaZUYFBlQI~q^DBt?!H{_%eb{;0{J7*^t{f_A2r2EFtTLzF|6^*{ezu~OV+k2U!=yw-Wmoe@B9gtsIVLMF)eya8eweP-C0<p~3PWvJM%*8b=Z*C<<r_krQI%5&p{x=%1UV^{s0=-<8sB_5F!K0h}Wq9Yzgtc1sUcK`0!+iXI_>ptl0Hncx1Cu1>v6{e+nydR0f7G-7Ll+6Xv5tHoL5D46|rrmQ~fhk379~-r2Bi4RUUS`zSx4J1=mqFU9+Dv#eVVolfaV+k(Rt5)iYmN83r;1(_q(QTnA3k2iDTC$7zwr#^>r)d{_5d7&+wIXn>GMW+@7GH5Ic)9-aM}zI_D>j6tN0wM9)nS$KbjREbTt$$P41o9YNB5v#r)M9Me3D>vocU9dke-VQjMEKwsj|bEK_mz_f@)a#%gzq_w#xcFS9h~;@E8@V6u|hW3;DTcqJE}7;x<P8Z-FfJR_R1nUc_kg9h<C-Nn<yxkWv$ibRXW{n-bvgS4gtRXjHr^D<rAgmlzfHKMOKr*gCa^@a(|!AVg%OI=<ZkWOV4Fz?jJUwysbA3dVfht3nlm2LIzioYJ=uwE_T&Aq-p#TQs}=C9h$falH7sMV0R@Y3qk(d)AWH@qnq8+Dp928kTIAjE^>sQ!#x%reXFZy3pGTn<wS8AlD4dHZyR=6mZ)A3|F1Bc6mdj%t8%zX4rK65sbLwMDoyDbG!MoocWceY#~0cgkVc8F8V+jU$6+02e-ZJuqnL`VC`DT|SW8TMRqagAua(qkuWD$8|A0>tqH7n~4%4^#ZTW_9NbfhHG)sed4qJ6!9H2c(@gB>@T$w;GWmUJAY2`>vwzHG+(Y71HQ(P!6pGr5>#lvS(MsTe!hnUulP2AfBZJl6uHJBn#L}^{?IHo6q~sd=mTb+=!aD~)-&}uu37%As;VEJx=o{3FqC?A=XvP;6dj4JP8R)1zp(Bp5UlA?YE*~S879+fz2{I&ig1oN3JdI#c3G=pg04oHM=7V3UNRKEm=g;6#VOs`RprT05@a0n24lu)s-QX<4kh!Qt=u4LQ9V;<3)6QKa4n|MUL*MWRGLPNDaORL00f1Z8^pA4GS!ec7-_zyP0{ahXP8i2kNLV)w7;=$bw4t>^E=8Nq`dTf4K=S7ZgfJvte#y?f5N_Hy_wuy3U8}@J_?|SeO(#3Meq{il@DMg0SdkT2}jdRmH>r9km9iOu^Ii?`fzL#L1--54>j1AruD0KXUoWi-8rNlZv|s(w8x{%5w2<~%o2%qt@U^N;k8`XEVuNj(8Mwx>_n_jhw`Ct$%;xpGEe@AnMhTWs@}>q>jV(h5|0BdvCgw0<~^OtjT*E1w(id;(d^l?^eAQ1Jblxtz0c80n$Chl)BP;Q;)c3>-wdf?!BxP*Xft>btQWJn^ijka@nKJxul|kq?+CSP@CBnJyB3c{z8vwlvuq3My&T%E)YD+6?nj}vTKqunR8Tt@uZ`&N)XebXAH~mwgkfj8VNGo-x~ho4ji@#trUCU#!7&)yAI)~F$Ntf@O5`xzj~hpit%<7yPF<3Okfl6aS&pybytx+RnG6k&_TyIN@dIQ}99W1OgWT(mYS?YBz5FyiGrZtW*xnzvdh{YC+YSRe%mf*?gj<51fCZv3<)PtZU5!=|<e)v_rtm0&It!Z#qUbwpPH*JIW8L=^082VvAOD2+MA#f$vmA;l2D|H`8YDE-@@I4EL!5wuAnsyYkBEI<48^V}xp)UH4cGw_#kkWDM(%=;>a#RK{PQ7#_9DXix<r=FNAEJAdEby{3cuw{6VU+2RFH#H#GL`nR($6q0^o#ljzvDV+hw9{$^e#c!MJLU+@q~xC6CWuBCV&n&*4vneg2wQg<AQ^C6S=qniDu+;xr#b5Mt~)L|0c#e7t7Rn(H+wRBrFFP~SeXiN~hhxe@~>aPV9Bbt`@N-&^UCP<1oloqCl=#N}4G+%f#(4n=dOw>2yX4MiNB#`TO9g9K_f>&I_;pw@qM&T_SNRW*B}-RG(pj}v7y7{YCG5H2$a=_4?_RYqg`MpM>M$qnqgvVn~9)P^sjWb`CfrQ8~CoFel2^uydlZE?Od8Xrjwp7I37abD1Pn&A>*EcF>y-9+~W(Hk@1fpxX_js#M6Y5j)Ll}ekJeuHR6!zez({fy)O8k8=r$xlLkJ0(8R9Qu{4kzTG-k1fr_2k|ZP;)Vdz5Tu`oF9&2=#RF&L7ngaS2{_{^I$F88qKPn|L!BKK8`~(%5KDRx`<kCX+;WIzl8mCTAuo;qn`4Gs4+tiH7=W_}aF(q1`U!qc-usSkeb`U<*I(X|KxwYIHw<9<^tY~0nYeiXrf5+Fadb~`AUMUfUOvR_k^`Ql_0n{Z_{mqYEQ|*x2T^FUfkvZ?KdUm;{sC1)4Iagcw+3TbPSlTPGy(IR6Lf3ENIHEeJNgf_p^jztS{fi)6i1~wOY)lTj7Z#j86MBASrvO|JuR>+$?<A$6Mc=6j()CckIf09Vu2K%9kff6pw&epO*@0_gk1lO_A|^+a*Uuji)+W{f^Q<a#%ojtu209Y6|!#Is8F}{`+@QreO`E&&bK(a4U&Ic`q#r$uE5JbR9z-}r*ljqyU`*VJ;F48uiJy4-D4C6iVs22&Iy#OrIyXtx|1-&nMDOgW-M|!+C|&johlT+QkjnJjQkDe#5BWb-3<3LcI&p4E#hJE-!23}90J3zVm?eMSYFoA2PE3;nO{oOuX8^NWmE3V;af-qk34MJTUSuGcZd0og@vGzkFe}N2*xmZF<?NXWROU4RxKG~mWfp|ta@+S8S<g1&sT1hG_G#;y!D0{srV(9K1JX7mwZ#UkuSg!8&X(ohGW9QeW#&@O;_!z&Gf}N<|hO#O{ZV-c+|x7Xj*Qkgz1;6n*r_Gq}+f_%Av1_kEMw(1(PD?g(ViYwhx6D@UuVbSYze~&MD*s|Dc&Ieqm?N)4>dj!LRpzE6*cb0=i+Szi{32^u4%yoOpKrMuMgp{0)4?5v}3S@)i$EOkt=aF&b8DFXeG!>4w(%;ISmG6AX(9ET4<7a{CCTacJV`H2!kB1G*R90ocT(4V08PWRs4AwY7$7$A*H5hgbkF63Wf+j)R~iH2E43OxU^_s{i5wA7#PJC+<f;wKqE!)4qJBH2u*GWM$`3)L*^zP+vWmSK^Vl1}?3%5!X+cYpb#OY)MyQwYSHxs5PwJ1oz6{dWEAW+Er}tHbS2Bi9Pp^-<6?Wc}lHU404iTYlf$K&C--bZbr{~vnfL1U+~nK{C788zv}y}!)^HtsGUA?d)ga9BTXbb7B>37H`)@%e;h#O+3LeNB#QcM$H_d&4EJCRGMNmUdKGW1zP!D%4_8hkm5k>Tq8=0Gc49hhhZJLD9{V(rYzFg{LZ=zoC<GuJ4T3sJhFqo@<9Y!dqSh%MPW&$-MLizE7_4OYEn5T!kPV5MvOqFi@tNnD2>o|66Y9OE2wPG|o5oba9dYBLDY1Tphsg=Jh1pLSu1mAP*JbHw{VLbETN)Z`;)!IQQ}Kk-*U(_VVqi0EXhIMZ@w#{Y333C8w!8%sy@3Wv-80sNNDL1gP!D|#yTlOl2Mt#HDeBfJPu9gAuq3HGOIDwUWsL^ruxwuS;^S3FaQk?b{i#?aB;gd2a6$%7_$E(SI3du0t4}GRI6+WFh`g6j%2t4y@<gMI(H02>?x=DtG)Ve*x<G81hz=E+0|;|zG8~c$ltL78%2wpEYN$tPnN#tOK}hkJB0JW{Ag9>SeZ#%6RYL{nBdOT8>w!KZG_ZvZXw=n~3#^ptkIGh(i}i!%?+aBvavM~}lT9)!toEqzq~h$RDPnGeCQ0f`(Ah<wua!xCDTBl#pX=-QHiIq`=bQH~@HrbsP=sE=XQaa04I;H$<<i)QJOIHr=oC+NWEps>pgAwHxj?t#lCVYvtua|5u-^^!k+$znPujIh^=(s8qc{;{I%FC-UXjj$y|k(uw^<))L-D=5d)%F|VRV53ySl3`qX}MEnW5kmTKEDddXx{eE0Ut<@$f9}g&5uko<T|QY9ci4ip_W(@DG=4_1R(P4!CNz)g+)Q!uj6g9;9K`;fHdo+}0Q0!xTdb$9)MSfBWR8xwFnG;%`xu%N~XA^>})=NX4?<tEXu+b%Q?rUY~=z<CFfoT=K&vbci^A7_BD0lJ5|r5#Ds0$ryB(Nuqf`=OBHM!K8#A3j}8!;2cRsyPJO7?dGK2^lSdD;)pWaA8~m*#Vb91R1^!wraMf&@zAymcKW@<;t>%HKZ)uQAJraoscaa^2<=)>*NR)PbJ)+3C{7$!&R?@xlqr0|8&0@-1K+D|^X=;^;k7<nK7Yd$KXw<ZDhKu%Gav@w0D0jJWVRAu-_&muRc+QEQ3C_lKx0dp>zZL;47~Z>HRnTd+r3c~bdGA@8sDRNo=;39f{$W5HQGbtR7Ry6?vaJMG14Sh<vTx08?^@2`RXGAn&06O%Z6!FZO##A@xhETGkioboXtk~FR}C~>WmlHLef!n_5fjCRbj(6Z_wJ5k9$+Yy@_~I7e#)>*69_)u71x~KfFSht4Z4yFlMw5n19PZAR`8FsR5|zU~xvYy6jsv&472GU;p;oH^shD$7W|vG=OgwK=;C5<`%-Cu8AgqRUlJa;9W7H_mM&y8iFaqOv&qQBVF>t0WN_7C}crAu!u_<zqS)~%IaZ{(||VW0Ogm-DIy513EIuj_S@!E2K+L6uosxA-)R}sOdGsoDyMl7ts_DV#}N6bd88`LatiFJWs6rTs)jL&<h6ukyZ6cByF$q&i6f7K&*Ib&dEI<NQ*LyQ(C0={X_Y(?)%$n+A_eRkZ)p)>!YVmKzvn>r5Q!FvkI@zvp8!n=xPG)!0^Pv=lMn|$ASWu<eTy4(3AUaL>Kf+=-SXZAjJ_^G_gWPbC1DUx!534q&YaQS#Si-<EiepI1%`Og;l7G1*%TCIMqk+Z0Sq%iJH%&~#X-|}TO{1QiY)AwYX1_<FYUqBL9(ET-F*M*ZrlDve_T#)ZE0Q9OnF3a+9cd9OAy2M_{m}Svog(zJ|mnC;z*dHr`cnkJn-Gi2pg0-1oAcA{t&zeN<@W8IPNtn^D`Z=tT8yXEgbj~pL|!0T?>f$!Jz(KGgEO08X5Ws<6_2YLSJM$rTa!!02jf*XYFFje!e5ic}friu<eTND<XfMA+~#)4qTuSSa14p<j^7hlEyX@?t|m5o9R%QnL1R_|3rTt{W0Ja(^~o<Y#L<hdR9YB9U0^_KNRPgw!Slk9G8vrA>1jn#kfodGD&pu*e-FL-g3z2jRROUU`lhlOmIKr6xaUyy^SP32vc#!hr#-c(0glt6oTzvX?^3<oS|z!RA_KQ@39`0Di~<CXcEe7cmTo4qNr6$6IMjrSE_Bx)&TT`+zW`Ewi(gyP@q>)<#(=C&T!Nrh;<pNP}$*Bs_gtd$j0S^{CjF0GHxBq2iHC{e3aa1mv?%T`2XFtHuy@=`7@W;z)5L6HT#aP{#mV5dRHb@F>+xW3oTnov9RWth_#g(q4qBmJN^@6zCBM-Yc6MK2e}FFYGs^U7Pfo3<b{o-4z*#+PoO;ci3j_nH7zoUcyQt9w7d3WgMgl_GncBDb!tuVDlYIp=ZWa1Cv%x6)syEup_A({nRF3GB*HPmHV8$ZvTm$_$+3&j5xz<cMG5xPf`i>_6GW#KhyobwGTEDwXo2rkMUKiDs`$O`zf<nVYuWQ&&yz;JP}rwU=a!*c6oXQbp4Cp=srRf*B}r^O;glV>4a<_JW64#`K(D)CR>;Tk-cWVvic_316&lQLbQR`fjZhe)acW!lP4zl-BvOsaW5Q7fa*C-_tG7uV#RjY8B|D>1I56Mo?)9#qE$Uqu@=aGf&t*bas86d3$;GNs#LrvLFhRe}DO@|D{RI6h`v(x-QH{}U=d3R7VfDqk6PdbdMh5K`*;~}&W6&@0ixt)<5J``NS4C4a`?c<#o?5P<(3kKFl2Fmyn5PiBdi7~WY4NQVw^xfbLIAJrfhXbUqlO&t`GUYpx5#p@h|;bN(h;$<1GJi;RtN`h_hyL82fT+OXJqCThap`iduJH(j&Sl4PGYZ1tW@_#pA!9|(F4w8=EgtAoc~#lXsRSHQ>9+aq1|`QXiDVt$c#utivUu^ify3Ud_*4y%Tr&jPImYvg!E8O;1~-mid312>NQ<s6FymsK6zbAp&rErN{o!qSDi+5Fa*p6qqR)Hx6sE|-RG~`+RMrphcc2?VY`X)d)4J1#-O%L2{|UOhV*B<e{|8<WAUr$ZFHrKdaFOhYNe8gSQ`ah`@?c<KSAmt(ZZ8+KiJ8zXmf0tz<ZpMUAx7%ADS9|+zJ%gwno_q9gEEEp6&;Dwa{wxA-go_`)?QDzUlw(i*I^Mqn854SP2*{=#L(H32C^|ETzK8JUZfC=>-N!@KYwbLzzR20^{lDm`f=3`>5EMB}zPhgtj(XxLXzt0bzk36ifU}9N2MT8`GPkF{+JbnWqt3u_km6(uh|@hoPcAL;45Ur0g*-UikNN_myzp#uBf0;J*3?t96K8Z08x5V4EXL@yhbYp`59o&j?WdamY)DIj!!d)XavCrQLNyEitRVl=Zmm=cfs?ZMxnvx8B;moa$x|xFWk<jIv{FYxq2LoFJ53Ho&TnMl|`i@q2wBZ_OjW8_kPLW6h{OPG0AYP~9-#RvewIdav@ZHn&;MIBXypom`gydl2HQCbwd*>Gx!~jL~XBE*k0cvW()gFK@hl9NCMB$MaFiU=A`~PRQ%uX|(@clRn6p$(Q`=xN%n=GDncX^rOEoqbX&&-Zv_vZx7YVmue3E>Q^_^hw$YEysV<GRt*;aI5sOdR1??2ZoD%mHL`;cD?x%;adXmAerqVF@Q*0Mvp4JcWV~>H730D!XSfHW80=v(;4%PYv$0GcG;$k~cj5|ecm#4tD*gTD2F58c0X@3OM~zdnw<dmSaB7}z8dNmMyVjOYZXul57r16WEPjy%M`<4V8~fLWc=&AabbN;5Ff0g#HC=l6eP-Y^4dT1va-`9W&%v02IgvDGjLz+mm(lo0O@8Y5;6%heh|OLNE`{xEmlq>VGkkTfA(W2(@d@VSbu)5=Q21`9B<ML-UUJ0EG(qk?j`<_LHH&Y}Kl#%GDO92V{9}<G)<k2ad3>$ywkADnLJ2a)suL*uExaKas!h4S)?{#>WMNYbzNY=rk<w~*LgD%q5a-s?!<z$yF21(jPp0v6A7PtG<mz*-e$JIl5?f+v>EN=)3u%ls%gZl^71OfYa55|{`^n`;dTm~%52v2q_zmYQ>765WD(O|7i~aJr7>gCBAZ$b0XD>d%1V%N}Nn_m$%$nw7u`O}@sd;SQDBNL+%&wusk(IG0PApyP@50Y|{?Xr^5;zMH<O_Gga<HOoBm^PV0I^R<Qu=7SK!jqMF0AN}lRY5JSZr29Yru1z+IqK3jym&%#!u)={N5mxW6-BKpkGD}R3vOF)c3utvDep8JkDwq4h7$~CR`5hGZoj@VWN~a`|S?n%nHR)3@ci$dqvXfTBR1lSTpi7+fnWq=FP`!-h3=-l<X)+>{*$K>mLXDG~b`CaXuDI_Z2x~J4SSD;fY}d4z;gg5t1C^c&&Xgz%S>gAL?fn5esF1t~Gt9YVqf9#kYlc0lYSj-Z38eqz}i26C`*`?WWEFHusz3ZRwZJ^5aRpg=IuL@LR$r7(Q4^8&M3{As4~*Uo20+N0biRAruckVT~rg#C-2Lo-cOu05o$j=#6ETDaX<lhyB85=-*R?lDx(QVOB(gY%?Vb3d~0yW$>mBQ)5i6LgUeQ85%lhcu*eEOw;F3gHjy7f>9yg&uJQaL%pOw|8p@OiY;H60N+ro)j^PoXOPnfS-x|$7%}t;{af>(=$~81BJoeBm0r2d)K`@&3>erlU{20}$_D*1r%b@758e=NeTtbiQlxc;;}BuW1nUJ8;+$<hSR_Kvu`mi|SU8lD2rd)N>GQCNmbE^I=GQo%P1JU1zwq?pqrb$14DI|ww8YTj8*t2t>nMT_0@)#T81YR&>s_W@6g!nV)<JWjaKF&YDt^DrW+;hGKc{%X<%6>RI{Q7A&o6P$r^&R^CNzvoOWlY6FS;k5;<Z=Fr1l-WH8&o@eB<aNl4X~HpTKs&#{(+Nc*YAT7DN<<$_rNy)o!fZU97pG#u99vi?NdUGnBg-(6X$@u($D@N>*!zIygWy@WvzeKC*&@CtWdK<M-Ai)WSfo2ua@KvuUg*##YF_7RKxrVXV$uwQY5&(v_{U5p_p~JUlNAzF<<{7_*Ul(XW%Wmp{M$wivNiDrO|pWbnNViiTLGYTg=u=c8s7@f)MYv6y%2)6(VFXB&b5G;Z<wVr@F8)nWuHFaM4xkTcrhy4~-h?w;K7TH6zoX4+7Vw?!tbF$gftbQ#6yQKN3Na;`o!afRqF^)ULRTn2s?O?S44CE)?zI%C}wL#t=H+Cm{j(~~D0%*bQr2b5BA+s?pGd8ZBQhn3>TYzt(JvuK>^nJk`-b#5JIPX+5BTP0nW_0=JsU?h{^EQ&?q12#-Y%vzw9G684VR#~avQ(^Yn3MDLd>a>;LfdnUZBcRjh!|{dE<zi>qH0@doc*Z_zVq~@fa9>45-ly*sx$Bkb88lLCD77seY+4hqG>zWs9Ic}4Fn*)cLts3O%t!@wMznwZAf*K&=vTtd3w;LBU2r7Q{?+>S4d>(!P84&B@j`^HbA%MjB~$=|)g$N9tRg0a2w%83wl3O<y7`O%zn}EbA6*@XO6><D!mfh$_Ru(LC|Jj_Ps6WSRvXa+^g*r>eXOpg#D-N5h;MBXM+Dbb(C`-ZMqF{L`RIn_-dX-<Q<<9`(FMX@ss2owjqL^SZJ@<9s%YJ~37zLmRa|pfpFc9;SsRTIcmQ3DH+`@dKG+*ZA;)G|=gqt^uNH}(V~kX*+b{a|6QrzR$PNkx$FFud_6d?>#NGo%hE3wJd2)k?F8ef|{}SE*@3@MQOmdQBI$Bq3T=wmb^ZXgm?SvBDY+e<CooFNEsh^r_8vND}j*G^ws0jy@^@QvzEr@<D4~(i9a8>n!?3Jq5(6r`3L|6%cloQc?ni3PKi{?LS{z&)_b%JJJFkCmfy5b0Z^WTf+)SO`koAavZ)+^kr2&={fTzBbxd^1z3*x_Y%Z$|DD)}tzhmjap>bFO(6QP5lUrY3b*o8oAtV#9oZT9I2^p}Ao*>1;b@HG)7x@$WZS-(O-Wq9=`4e9DeY2RqwbBKDC0V+=k`HybP$jPh}ea&Ug5cbc2MgXg^0F|IY;PBIYoMA2++IQ-S7w#>1;J?qwPqQhj|NU&_Tz8^LM@^-d0s&|q4;}$Gz(@n>oge<{x-qd(H!!t#uJSik!@U|^4zMUDS29Jjq-zfP_vd$ZGeG|s8tIkd4C4nGZ-EVO}s!zXR-<LzRP0ulG5q;O{T^i*SUI@B<vABI`Y-%E^=e~WEq@ka%z`Vm)5yKQ~8$jLjh9U0T2fx5rD^yn|M6DO<w6*cZfx4eHdv6#5x@BXHI1($)OYBY<4$Gipn`za}U~l9fIGes`KE85QeZn&U$<qeHj8cYbz~RTu2S#om4JMx^>Z&){2vqZ};ExXftvGHS4iV<G;jvm8;ag*^S&_)U=?{!mkLH_ZX^yXGAZfhYPBH)ZO~E(*J``ZEf?q@Pqd^I*`RAe$eC9Dj_wYQbpfA-~*F$wWE$+qUrk4~%uQ`AkXaf6;bai1@xq9>XPrfsBkcgE{y;Fm9L%H$|zvK)rMknAghnnI=nd)8AY03M;ad5Hqt{RXf(tEZQcE`hYT+HJCVAQPW_!IC&VZdEH!n!KcT65rrN9^#ycW(og?GCVAm1n0gOi0wukYO*wuPsw!;2xJo0kckFj-0W48Tekhbp+oCRg-pt%=d!qmiiv04{Zr#?Kz=yzVcj2{1CmYd_)vYP*e=#Y0^f#+9ps2p6f(!1)359cN;Rj<8Ye$+r0JJfW1)BFhB$vqJi09;ZYLDPimuF>TR3n-x(rL+_N*NO#P~FKM&~E+{;b&*LK%%8}86%q<prv>ft31E)e>h$=(zL+E8aV?0^_)vLkcB?cr9vXdQ{GVN?KX=QN;6GPNOoz$^OZgubLV?mj^$zfM%xU5PN6#Pis?KIcxv{n*7;96h;*wIz|0EvADmmCqYtd5`s2=!$l9ZVVRg18^?c_Z!PKXP7}l>1;L=aA%4tgD{*`uJAjO-Z5up?z&f-R=gf`44eP=YU>p=sQvT^l-M2P<p5d1+P)zfyavP1Z72DI9n=jx;N2%t?igJdOq7=+r36^>uX@9sPp29Bt%};z${WRXz7r;^?$sV&XwY!wIstObr&$DXipQ@SFLs5W4Ro`oV`Hy#2h8u0hPUIy1qKiNV4(Jie$oV-v`07dpVc4ysh21uSu<PXI|Xpk-d@Zn@a3J>y%CAloV!=)<_TW$p9)4_N{1T#q_ZJLU@EbEfWz*4^|ZT|d-d8_d<9^g@P7WSRPXy;@=RzoL~pG3Ul;eQ-o7<+g(Rvgb#mA(bV@s1o!5hyDb7aOr3`O=!m2{eoAWx_y&giN9^g*t9WD`zn0JIN7|**T6>5bbp-=bWP1pw>U>^mHw%~!_OrUrDU@P`fY-6AFQM6cbvBvL1+2LVD!xzZ|M|f<(tH8p_gF(2SZLNm{5dCej^~XJ`eaT&_lm0>Dn7u8{C^kmfCp)P?BhY7NPRV#+pFn`UIFS=ejSum(-o|*ScC0OD$`$6QATL5Zqd#zxQx6j*lh+$Xejf?b^iUpX%R5$?h>h*Kz=^<ToFc+n@dV5dI^t$GvQbLlYjQiQ$)?D49pki>L6r{q`Z0Umc)(Yd-F`fLg2|W-&xg2OpWS`nTTR!Xi2UI6PxxXo^rHHV^cg&CX!KF;KVC~UPkE3)@sKe8Kv^B+0#O#4jGaD8^@5`Y39DttD?)2F!WJ^D8X5{WZ8JSVQ<<|Tci0F1!2QE36(K%7@ZR<}H9DWyC2y?6`}3i#E(_!n;!G#F%MsLLoOcsoA@spmPM<2VoBW7T`BA>D%RVqCFPV+{KlyOlh68b*BW{*weh7hhh-Ewk%fnyKrhjjPXrOv{m6%xmE!FWZV!`;KhV$!S>;C-J)FiK~qW)8UiHt+b*Ou2(AF-DD$Sb9enu&j~==nHQ(O4SB#r6yjjhv39uy-mn=5>XDY{?mQu3I(wXn}$FC+HZ8B9BA8BH$rtjsxz8*!gp*?+A@cG`cD%;V<?R+=DN3bJR0h#)B^j(G%Nd5=F6Wi$=pkW5v4OE&;Lo{is@hO<`^5QMu;TelOYnajf_g`=mjuI&XJp7TG8yO!Lt`xe<hX_4({sMZm7|*u}iW8aI2G8&=Z<+I?Yr4y47mTyf^XKV3NRO0~Kj%LSqmf>><<?fe>8d5Ce+nmTK%Q|1V7w@U4%=}q^yrKv}}Du$yfvF7O#g<|jW5sG(PgHV2W#DS8>*IHb|1`BuroxNWF8}F+AzF{vDdMxSI*Z*>_uFt)$tn=Q^<62{+1%m%XsNV(DLqI)jTCa)CD0FZXJ>^B7M?G?AB#1geR<nI*4z;tv2flK**fN??3g|Y^fF!Xomht}@US*1ftcRDv9$p(@z-op#6Y^-H36`BdcHY>sMnnp-pQv8%zw|&q<M>mMV)3ta{d4gz#>1cR1wSj6xPBg2_2OU0)%DpZ=_t$zi*>vB*QiT=qSgES0w?|a`_$Es#j{vEajAY6TCXJ|5nO8}dg1k19EcPL@)eh&iW7xEjaLvhRSmqeIsx*mD5YLgD^XO&)pyrwZjH|L;+F8@Gd9mvqrc_iDJZ^Hf4+IEi5+`O){B`yGUB)fjR9td0_xe~$$0b(yQ9J*k!^*Yq^G*OL{^TgihOmX*{aT^D%x_OHWMmuV4CoNrO_4}cTaunjk@|%SBXu0>Qy~?Ps{H6QSJRyLG{+FDbHFzUwQ4%dVgfID^nFxA4&&Dg{N3Nf2!AP4#n}=Y!5`xPk++#*O~$CS!>28JVnQS)*QAFOZvR3;cP@4B54VF8yvL$S>3}STW}dL@jS)BKUuMVssPm1pUq}f^{Ppuir-2S_BEQgm47_??P8ZFLS<^s?TEd>XM<X{!c!fgU4*>8d|SNo>C%_jtdFG#b`TxvnM_r7rtg#hRsN}(f3iICTKPcut2lkUVrY34eIGXoAKkCjQs3*VkkB<2i`Tls(c5G3Y9#`3?04}hce`x$@(sBM?p;+hYx5Y2l>lf@@uDMZP?*EEk!jsn!J+(qq;J0t4O_M^W&^a*^@JM!7zss34e6p{^VVFG0XNH#r>xNW`O0<SsQQ)tD86PtimwVL=jBuEgxt1P##*eD!f7RGMkzzJd5CDQ`o^-%;?-mi*sliz+esX1al8CKs_t?|'
SYLLABLE_ONSETS = frozenset(
    "b c d f g h j k l m n p q r s t v w y z bl br ch cl cr dr dw fl fr gh gl gr kl kn kr ph pl pr sc sch scr sh shr "
    "sk sl sm sn sp spl spr st str sw th thr tr tw wh wr".split())
SYLLABLE_UNSURE = re.compile(r"^[aeiouy]+$|aa|ii|uu|yy|(.)\1\1")      # spellings the network was not made for
_SYLLABLE_READ = {}              # what the two texts unpack to, by the texts themselves


def syllable_knowledge():
    """(the network's arrays or None, {word: its entry}) of SYLLABLE_NET and SYLLABLE_WORDS, unpacked once. An entry is the
    word with a capital on every letter that carries a syllable ("sOmethIng"; "_" for the apostrophe of "cOuldn_t")."""
    import base64
    import zlib

    key = (SYLLABLE_NET, SYLLABLE_WORDS)
    if _SYLLABLE_READ.get("key") != key:
        net, words = None, {}
        if SYLLABLE_NET and np is not None:
            head, data = SYLLABLE_NET.split(";", 1)
            half, dim, hidden = (int(x) for x in head.split(","))
            flat, at = np.frombuffer(base64.b85decode(data), dtype="<f2").astype(np.float64), 0
            net = [half]
            for shape in ((28, dim), (dim * (2 * half + 1), hidden), (hidden,), (hidden,), (1,)):
                size = int(np.prod(shape))
                net.append(flat[at:at + size].reshape(shape))
                at += size
            if at != len(flat):
                raise ValueError("syllable network: wrong length")
        if SYLLABLE_WORDS:
            for entry in zlib.decompress(base64.b85decode(SYLLABLE_WORDS)).decode("ascii").split("\n"):
                words[entry.replace("_", "'").lower()] = entry
        _SYLLABLE_READ.update(key=key, net=net, words=words)
    return _SYLLABLE_READ["net"], _SYLLABLE_READ["words"]


def sounded_letters(tok: str, net) -> list:
    """The letters of tok (a to z and the apostrophe) that carry a syllable, by the network."""
    half, table, a, a0, b, b0 = net
    ids = [0] * half + [27 if ch == "'" else ord(ch) - 96 for ch in tok] + [0] * half
    x = np.stack([table[ids[i:i + 2 * half + 1]].reshape(-1) for i in range(len(tok))])
    out = np.maximum(x @ a + a0, 0.0) @ b + b0[0]
    return [i for i in range(len(tok)) if out[i] > 0.0]


def cut_between(tok: str, i: int, j: int, hyphens) -> int:
    """Where the syllable of letter j begins, after the one of letter i: at the hyphenation dictionary's cut when it has one
    there, else at the consonants before j that can open a syllable. Of two consonants after a sounded vowel the first closes it. Pure."""
    inside = [c for c in hyphens if i < c <= j]
    if inside:
        return min(inside, key=lambda c: (abs(2 * c - i - j - 1), c))
    a = j
    while a - 1 > i and tok[a - 1] not in VOWELS and tok[a - 1] != "'":
        a -= 1
    run = tok[a:j]
    for k in range(len(run)):
        closes = k == 0 and len(run) > 1 and a == i + 1 and run not in ("ch", "ph", "sh", "th", "wh", "gh")
        if run[k:] in SYLLABLE_ONSETS and not closes:
            return a + k
    return j - 1 if run else j


def spoken_syllables(tok: str, pyphen_dic):
    """The parts of an English word by SYLLABLE_CUTS "dictionary", or None where version 15's cut stands: outside
    English, for a stretched or chanted spelling the dictionary has not (niight, aeiou), and where that cut has as
    many parts already."""
    if (SYLLABLE_CUTS == "off" or TEXT_LANG is not None or len(VOWELS) != 6        # more: the fused path's phones
            or not re.fullmatch(r"[a-z']*[a-z][a-z']*", tok)):
        return None
    net, words = syllable_knowledge()
    bare, skip = tok.strip("'"), len(tok) - len(tok.lstrip("'"))
    entry = words.get(bare)
    if entry is not None:
        sounded = [k for k, ch in enumerate(entry) if ch.isupper() or ch == "_"]
    elif net is None or SYLLABLE_UNSURE.search(bare):
        return None
    else:
        sounded = sounded_letters(bare, net)
    hyphens, at = [], 0
    for part in pyphen_dic.inserted(bare).split("-")[:-1] if pyphen_dic is not None else ():
        at += len(part)
        hyphens.append(at)
    cuts = sorted({cut_between(bare, i, j, hyphens) for i, j in zip(sounded, sounded[1:])})
    cuts = [0] + [c + skip for c in cuts if 0 < c < len(bare)] + [len(tok)]
    parts = [tok[a:b] for a, b in zip(cuts, cuts[1:])]
    return None if len(parts) == len(syllabify_token(tok, pyphen_dic)) else parts


# Pinned by `python align_lyrics.py --self-test-syllables`, which needs nothing but the standard
# library (every heavy import in this file lives inside main), so it runs without the venv.
SYLLABLE_CASES = {
    # The reported bug: a silent final e is not a syllable of its own.
    "life": 1, "breathe": 1, "fire": 1, "love": 1, "one": 1, "alone": 2, "the": 1,
    # ... but a consonant plus "-le" is, because the l becomes syllabic.
    "table": 2, "little": 2, "people": 2, "while": 1, "smile": 1,
    # The case that was already right, and stays right.
    "remember": 3, "beautiful": 3,
    # Silent "-ed" unless the stem ends in t or d.
    "breathed": 1, "played": 1, "wanted": 2, "needed": 2,
    # Silent "-es" unless the stem ends in a sibilant.
    "makes": 1, "goes": 1, "wishes": 2, "faces": 2, "cities": 2,
    # 'y': a glide at the front of a word, a nucleus in the middle, a diphthong after a vowel.
    "yes": 1, "you": 1, "yellow": 2, "day": 1, "they": 1, "always": 2, "eye": 1,
    "crying": 2, "trying": 2, "player": 2,
    # Syllabic consonants, which have no vowel letter at all to be counted.
    "rhythm": 2, "prism": 2,
    # Vowel runs that are one nucleus however long they look.
    "see": 1, "hour": 1, "value": 2, "a": 1,
}


def spoken_syllable_cases() -> list:
    """[(what, got, expected)] of SYLLABLE_CUTS: off says nothing; words of the table, of the network, of neither."""
    global SYLLABLE_CUTS, SYLLABLE_NET, SYLLABLE_WORDS, TEXT_LANG
    saved = SYLLABLE_CUTS, SYLLABLE_NET, SYLLABLE_WORDS, TEXT_LANG
    cut = lambda text: " ".join("|".join(spoken_syllables(w, None) or ["-"]) for w in text.split())  # noqa: E731   "-": as before
    try:
        SYLLABLE_CUTS, TEXT_LANG = "off", None
        cases = [("off", cut("something"), "-")]
        SYLLABLE_CUTS = "dictionary"
        if np is not None:
            for word in ("something", "going", "nobody", "couldn't", "love", "universe", "pretender", "lovin'", "'cause", "zzz", "'n'"):
                parts = spoken_syllables(word, None) or syllabify_token(word, None)
                cases.append((f"{word}: nothing lost", ("".join(parts), all(parts)), (word, True)))
            cases.append(("the shipped texts", cut("something going nobody love universe pretender maybe alien"),
                          "some|thing go|ing - - - - may|be a|li|en"))
            whole = lambda text: " ".join("|".join(spoken_syllables(w, None) or syllabify_token(w, None)) for w in text.split())  # noqa: E731
            cases.append(("an r that opens a syllable, and one that ends it", whole("direct directions siren fire tired hour"),
                          "di|rect di|rec|tions si|ren fire tired hour"))
            cases.append(("forms of such words that the dictionary has not", whole("siren's misdirection direction's"),
                          "si|ren's mis|di|rec|tion di|rec|tion's"))
            cases.append(("spellings nobody can look up", cut("niight aeiou zzzz"), "- - -"))
            cases.append(("not letters", cut("caf\u00e9 \u611b '"), "- - -"))
        TEXT_LANG = "french"
        cases.append(("another language", cut("something"), "-"))
        TEXT_LANG = None
        VOWELS.add("\u0254")
        try:
            cases.append(("phones, not letters", cut("maybe"), "-"))
        finally:
            VOWELS.discard("\u0254")
        import base64
        import zlib
        TEXT_LANG, SYLLABLE_NET = None, ""
        SYLLABLE_WORDS = base64.b85encode(zlib.compress(b"cOuldn_t\nEverY\nlOvIn\nmAybE")).decode()
        cases.append(("the table alone", cut("couldn't every lovin' 'every something"), "could|n't eve|ry - 'eve|ry -"))

        class Hyphens:                    # a hyphenation dictionary that knows one cut
            @staticmethod
            def inserted(tok):
                return tok.replace("maybe", "ma-ybe")
        cases.append(("the hyphenation dictionary's cut", [spoken_syllables("maybe", d) for d in (None, Hyphens)], [["may", "be"], ["ma", "ybe"]]))
    finally:
        SYLLABLE_CUTS, SYLLABLE_NET, SYLLABLE_WORDS, TEXT_LANG = saved
    return cases


def self_test_syllables() -> int:
    """Checks syllable_count against SYLLABLE_CASES; prints failures and returns an exit code."""
    failed = [(w, syllable_count(w), want) for w, want in SYLLABLE_CASES.items()
              if syllable_count(w) != want]

    # Whatever the count says, a split must never lose or invent characters.
    lossy = []
    for w in SYLLABLE_CASES:
        parts = syllabify_token(w, None)
        if "".join(parts) != w or len(parts) > syllable_count(w):
            lossy.append((w, parts))

    for w, got, want in failed:
        print(f"FAIL {w}: counted {got}, expected {want}")
    for w, parts in lossy:
        print(f"FAIL {w}: bad split {parts}")

    spoken = [case for case in spoken_syllable_cases() if case[1] != case[2]]
    for name, got, want in spoken:
        print(f"FAIL dictionary cuts, {name}: got {got}, expected {want}")

    total = len(SYLLABLE_CASES)
    bad = len(failed) + len(lossy) + len(spoken)
    print(f"syllable self-test: {total - len(failed)}/{total} counts, "
          f"{total - len(lossy)}/{total} splits")
    return 1 if bad else 0


def self_test_languages() -> int:
    """Pins the text switches for songs that are not in English (standard library only): JA_SYLLABLES,
    LANG_SYLLABLES, TEXT_TRANSLIT and LANG_NUMBERS, and that nothing changes with all four off."""
    global TEXT_TRANSLIT, LANG_NUMBERS, JA_SYLLABLES, LANG_SYLLABLES, TEXT_LANG
    saved = TEXT_TRANSLIT, LANG_NUMBERS, JA_SYLLABLES, LANG_SYLLABLES, TEXT_LANG
    chars, cases = set("abcdefghijklmnopqrstuvwxyz'"), []

    def number(n, lang="en"):
        return {"en": "ninety-nine", "de": "neunundneunzig", "fr": "\u4e5d"}[lang]

    def cut(*words):
        return "|".join("|".join(syllabify_token(w, None)) for w in words)

    romaji, others = ("shite", "kokoro", "kasetto", "konnichiwa", "mou"), ("krasna", "more", "lyubov", "straße99")
    try:
        TEXT_TRANSLIT, LANG_NUMBERS, JA_SYLLABLES, LANG_SYLLABLES = False, False, "off", "off"
        seen = {}
        for lang in (None, "english", "japanese", "russian", "german"):
            set_text_language(lang)
            seen[lang] = cut(*romaji, *others[:3]), normalize_word(others[3], chars, number_words(number))
        cases.append(("all off: the language named changes nothing", [k for k in seen if seen[k] != seen[None]], []))
        for TEXT_TRANSLIT, want in ((False, ["strae", "odz", "cur"]), (True, ["strasse", "lodz", "coeur"])):
            cases.append((f"letters spelled out: {TEXT_TRANSLIT}",
                          ["".join(normalize_word(w, chars, number)) for w in ("Straße", "Łódź", "cœur")], want))
        for LANG_NUMBERS, lang, want in ((False, "german", "ninety-nine"), (True, "german", "neunundneunzig"),
                                         (True, "french", "ninety-nine"), (True, "en", "ninety-nine")):
            set_text_language(lang)
            cases.append((f"numbers {LANG_NUMBERS} {lang}", number_words(number)(99), want))
        for JA_SYLLABLES, want in (("closed", "shi|te|ko|ko|ro|ka|set|to|kon|ni|chi|wa|mo|u"),
                                   ("mora", "shi|te|ko|ko|ro|ka|set|to|ko|n|ni|chi|wa|mo|u"),
                                   ("long", "shi|te|ko|ko|ro|ka|set|to|kon|ni|chi|wa|mou")):
            set_text_language("Japanese")
            cases.append((f"romaji {JA_SYLLABLES}", cut(*romaji), want))
            cases.append((f"romaji {JA_SYLLABLES}: an English word as before", syllabify_token("night", None), ["night"]))
            cases.append((f"romaji {JA_SYLLABLES}: English that reads as romaji", [len(syllabify_token(w, None)) for w in ("life", "time", "made")],
                          [1, 1, 2]))
            set_text_language("english")
            cases.append((f"romaji {JA_SYLLABLES}: an English song as before", cut(*romaji), seen[None][0][:len(cut(*romaji))]))
        for LANG_SYLLABLES in ("off", "cyrillic", "all"):
            set_text_language("russian")
            cases.append((f"vowel groups {LANG_SYLLABLES}", syllabify_token("krasna", None), ["kras", "na"]))
            cases.append((f"no silent e {LANG_SYLLABLES}", len(syllabify_token("more", None)), 1 if LANG_SYLLABLES == "off" else 2))
            set_text_language("spanish")
            cases.append((f"no silent e, Spanish {LANG_SYLLABLES}", len(syllabify_token("more", None)), 2 if LANG_SYLLABLES == "all" else 1))
    finally:
        TEXT_TRANSLIT, LANG_NUMBERS, JA_SYLLABLES, LANG_SYLLABLES, TEXT_LANG = saved
    return _check_all("languages", cases)


# --------------------------------------------------------------------------
# Audio helpers (ffmpeg CLI)
# --------------------------------------------------------------------------

def run_ffmpeg(args: list) -> None:
    subprocess.run(["ffmpeg", "-y", "-v", "error"] + args, check=True)


def on_gpu_or_cpu(what: str, device: str, run):
    """run(device), and when that fails on a GPU, for ANY reason, run("cpu") instead: a card the
    installed torch was not built for, too little memory, a driver fault, a wrong result. Which error
    it was does not matter and is never matched on, since the list would always be one short. A
    failure that had nothing to do with the GPU simply happens again on the CPU and is raised from
    there. `what` opens the log line and is the stage the retry belongs to."""
    import gc

    if str(device).startswith("cpu"):
        return run(device)
    try:
        return run(device)
    except Exception as exc:
        why = (f"exit code {exc.returncode}" if isinstance(exc, subprocess.CalledProcessError)
               else f"{type(exc).__name__}: {exc}".splitlines()[0][:200])
    # outside the except block, so the failed run's tensors are no longer held by its traceback
    log(f"{what}: failed on {device} ({why}); running it on the CPU instead")
    gc.collect()
    try:
        import torch
        torch.cuda.empty_cache()
    except Exception:
        pass                     # only a courtesy to whatever else uses the card
    return run("cpu")


# Audio only: a map's "song.mp3" can be a playlist, which opens any path it names, a network share included.
# Goes before the "-i" of every ffmpeg command that reads a map's file.
FFMPEG_AUDIO_ONLY = ("-format_whitelist", "mp3,ogg,wav,w64,flac,aac,mov,matroska")


def ensure_wav(src: Path, dst: Path, rate: int, channels: int) -> None:
    """Converts src to a PCM wav at dst unless dst is already newer than src. Written to a
    per-process temporary name and renamed into place, so two runs sharing a work dir (the same
    song in two anchor modes at once) never read a file another one is still writing: ffmpeg -y
    truncates in place, and a reader meeting a half-rewritten wav decodes a full-length file with
    the wrong samples in it."""
    if dst.exists() and dst.stat().st_mtime >= src.stat().st_mtime:
        return
    dst.parent.mkdir(parents=True, exist_ok=True)
    tmp = dst.with_name(f"{dst.stem}.{os.getpid()}.part{dst.suffix}")
    try:
        run_ffmpeg([*FFMPEG_AUDIO_ONLY,
                    "-i", str(src), "-ac", str(channels), "-ar", str(rate),
                    "-c:a", "pcm_s16le", str(tmp)])
        os.replace(tmp, dst)
    finally:
        if tmp.exists():
            tmp.unlink()


def ensure_wav_piped(src: Path, dst: Path) -> None:
    """FFMPEG_MODE "pipe": what ensure_wav to 44.1 kHz stereo and then ensure_wav of that to 16 kHz
    mono make, with the 44.1 kHz samples passed through a pipe instead of a file. The same samples
    reach the second ffmpeg as raw 16-bit stereo, so its output is the same. Skipped, written and
    renamed as ensure_wav does; both processes are waited for, and a failure of either raises
    CalledProcessError as run_ffmpeg does."""
    if dst.exists() and dst.stat().st_mtime >= src.stat().st_mtime:
        return
    dst.parent.mkdir(parents=True, exist_ok=True)
    tmp = dst.with_name(f"{dst.stem}.{os.getpid()}.part{dst.suffix}")
    first_cmd = ["ffmpeg", "-y", "-v", "error", *FFMPEG_AUDIO_ONLY, "-i", str(src), "-ac", "2", "-ar", "44100",
                 "-c:a", "pcm_s16le", "-f", "s16le", "-"]
    second_cmd = ["ffmpeg", "-y", "-v", "error", "-f", "s16le", "-ar", "44100", "-ac", "2", "-i", "-",
                  "-ac", "1", "-ar", str(SAMPLE_RATE), "-c:a", "pcm_s16le", str(tmp)]
    first = second = None
    try:
        first = subprocess.Popen(first_cmd, stdout=subprocess.PIPE)
        second = subprocess.Popen(second_cmd, stdin=first.stdout)
        first.stdout.close()                    # the second process holds the only reading end
        second_code = second.wait()
        first_code = first.wait()
        # the second first: when it stops, the first fails too, on the closed pipe
        if second_code != 0:
            raise subprocess.CalledProcessError(second_code, second_cmd)
        if first_code != 0:
            raise subprocess.CalledProcessError(first_code, first_cmd)
        os.replace(tmp, dst)
    finally:
        for proc in (second, first):
            if proc is not None and proc.poll() is None:
                proc.kill()
                proc.wait()
        if tmp.exists():
            tmp.unlink()


def persist_vocals_stem(out_dir: Path, stem: str, vocals_wav: Path) -> Path:
    """Copies the isolated vocals stem into the output dir so a caller can keep it beside the map's
    audio (backlog 392: the editor draws a waveform of the vocals alone from it).

    The stem is the 16 kHz mono wav Demucs produced for the alignment, copied as `vocals.wav`; the
    game re-encodes it to `vocals.ogg` when it has an encoder, because 16 kHz mono PCM is about
    1.9 MB a minute and a map a mapper downloads should not carry that for a view-only surface. The
    name is fixed (`vocals`, no per-song stem) so the game can find it without reading the document.
    """
    out_dir.mkdir(parents=True, exist_ok=True)
    dst = out_dir / "vocals.wav"
    shutil.copyfile(vocals_wav, dst)
    log(f"vocals stem written to {dst}")
    return dst


def separate_vocals(song_wav: Path, work: Path, model: str, device: str,
                    threads: int) -> Path:
    out = work / model / song_wav.stem / "vocals.wav"
    if out.exists() and out.stat().st_mtime >= song_wav.stat().st_mtime:
        log(f"separation: cached ({out})")
        return out
    if model == "htdemucs":
        # in place from our mirror first, so the Demucs child finds it and makes no request
        # (MODEL_FILES); any other --demucs-model is still fetched by Demucs itself
        model_file_path("htdemucs", prefix="separation: ")
    # version 14: on the graphics card where this environment can, else Demucs as before
    try:
        return _separate_vocals(song_wav, out, work, model, device, threads)
    finally:
        if _DEMUCS_BAGS:
            import gc
            _DEMUCS_BAGS.clear()        # so a run that aligns after separating does not hold Demucs
            gc.collect()


def _separate_vocals(song_wav: Path, out: Path, work: Path, model: str, device: str, threads: int) -> Path:
    why = demucs_card_missing(model, device)
    if why is None:
        try:
            if demucs_on_card(song_wav, out, work, threads):
                return out
        except Exception as exc:
            if DEMUCS_CARD_VERDICT != "off":
                demucs_card_verdicts(work).forget()    # a card that passed and then failed is checked again
            fallback("separation on the graphics card, running Demucs on the processor", exc)
            log(f"separation: the graphics card failed ({type(exc).__name__}); running Demucs on the processor")
        if not DEMUCS_IN_PROCESS:
            _DEMUCS_BAGS.clear()        # the child loads its own; do not hold a second copy beside it
    elif str(device).startswith("cpu") and model == "htdemucs":
        log(f"separation: on the processor ({why})")
    env = dict(os.environ)
    env["OMP_NUM_THREADS"] = str(threads)
    env["MKL_NUM_THREADS"] = str(threads)
    # demucs prints the track path ("Separating track ...") through the child's own stdout,
    # which on Windows defaults to the console code page (cp1252) and raises UnicodeEncodeError
    # on a Japanese or Chinese title, killing the separation before it starts. The game sets
    # these for the whole run too; repeated here so a direct invocation behaves the same.
    env["PYTHONUTF8"] = "1"
    env["PYTHONIOENCODING"] = "utf-8"

    def demucs(dev):
        log(f"separation: running demucs ({model}) on {dev} ...")
        if DEMUCS_IN_PROCESS and str(dev).startswith("cpu"):
            demucs_write_vocals(demucs_published(model, threads), song_wav, out, guard=False)
            return out
        subprocess.run(
            [sys.executable, "-m", "demucs.separate", "--two-stems", "vocals",
             "-n", model, "-d", dev, "-o", str(work), str(song_wav)],
            check=True, env=env)
        if not out.exists():
            raise RuntimeError(f"demucs did not produce {out}")
        return out

    return on_gpu_or_cpu("separation", device, demucs)


def audio_stem(audio: Path) -> str:
    """The per-song name of every work-dir file and output (the audio file's own name, made safe)."""
    return re.sub(r"[^\w\-]+", "_", audio.stem).strip("_")


def separate_only(audio: Path, out_dir: Path, work: Path, model: str, device: str, threads: int,
                  *, to_wav=ensure_wav, separate=separate_vocals, persist=persist_vocals_stem) -> Path:
    """--separate-only: the audio half of an alignment run and nothing else (backlog 414). The song
    is decoded, separated and resampled exactly as main() does it, through the same work-dir file
    names, so a later alignment of the same song reuses this separation and the other way round; the
    16 kHz mono stem is then written to out_dir as vocals.wav. No lyrics, no model, no timing.json.
    The three steps are parameters only so the self-test can run the plumbing without ffmpeg or
    Demucs. Returns the written stem."""
    stem = audio_stem(audio)
    work.mkdir(parents=True, exist_ok=True)
    song_wav = work / f"{stem}.wav"
    to_wav(audio, song_wav, 44100, 2)
    vocals = separate(song_wav, work, model, device, threads)
    wav16 = work / f"{stem}.vocals16k.wav"
    to_wav(vocals, wav16, SAMPLE_RATE, 1)
    return persist(out_dir, stem, wav16)


# --------------------------------------------------------------------------
# Emissions + forced alignment
# --------------------------------------------------------------------------

def chunk_bounds(n: int, win: int, off: int = 0) -> list:
    """(start, length) in samples of each chunk of an n-sample waveform: the first chunk is `off`
    samples long when off > 0 (a shifted grid), else `win`; every later chunk is `win`; the last one
    ends at n. Standard library only."""
    bounds, pos = [], 0
    first = off if off > 0 else win
    while pos < n:
        step = first if pos == 0 else win
        bounds.append((pos, step))
        pos += step
    return bounds


def compute_emissions(model, wav, device, window_s: float, context_s: float, offset_s: float = 0.0,
                      progress=None):
    """
    Chunked wav2vec2 forward, stitched so frame g covers samples ~[g*320, g*320+400). Each chunk is
    run with context_s of audio either side and only its own frames are kept. offset_s shortens the
    first chunk and so moves every later seam (version 6's shifted views); 0 is version 5's grid,
    byte for byte. progress(frames) is called once per chunk; without it each chunk is logged.
    A model that also gives the boundary head's features (BOUNDARY_HEAD) has them joined the same
    way and left in BOUNDARY_FEATS.
    """
    import torch

    global BOUNDARY_FEATS
    BOUNDARY_FEATS = None
    sides = [] if getattr(model, "gives_boundary", False) else None
    n = wav.size(1)
    win = int(window_s * SAMPLE_RATE) // FRAME_SAMPLES * FRAME_SAMPLES
    ctx = int(context_s * SAMPLE_RATE) // FRAME_SAMPLES * FRAME_SAMPLES
    off = int(offset_s * SAMPLE_RATE) // FRAME_SAMPLES * FRAME_SAMPLES
    bounds = chunk_bounds(n, win, off)
    chunks = []
    with torch.inference_mode():
        for ci, (pos, step) in enumerate(bounds, 1):
            s = max(0, pos - ctx)
            e = min(n, pos + step + ctx)
            em, side = model(wav[:, s:e].to(device))
            em = em[0].cpu()  # [F, V]
            head = (pos - s) // FRAME_SAMPLES
            if pos + step >= n:
                kept = em[head:]
            else:
                kept = em[head:head + step // FRAME_SAMPLES]
            chunks.append(kept)
            if sides is not None:
                sides.append(side[0].cpu()[head:head + kept.size(0)])
            if progress is None:
                log(f"emissions: chunk {ci}/{len(bounds)} frames={kept.size(0)}")
            else:
                progress(kept.size(0))
    emission = torch.cat(chunks, dim=0)
    if sides is not None:
        BOUNDARY_FEATS = torch.cat(sides, dim=0).float().numpy()
    return torch.log_softmax(emission.float(), dim=-1)


def agc_waveform(wav):
    """
    The "agc" views' waveform: the stem levelled to a constant loudness, so a quiet verse reaches
    the model as loud as the chorus. Per 20 ms frame RMS; a centred moving average of the power over
    +-AGC_WINDOW_S; floored at AGC_FLOOR x the 95th percentile RMS (silence is not amplified into
    noise); the gain p95 / envelope interpolated per sample; peak-normalised to AGC_PEAK.

    A stem digitally silent in 95% of its frames or more has no loudness to level to (p95 is 0, and
    0 / 0 would turn the whole view into NaN, which the fusion would spread to every frame); it
    raises, so the caller leaves the view out as it does any failed view. The epsilon floor on the
    envelope only guards the division: on real audio p95 x AGC_FLOOR is far above it, so the output
    is unchanged.
    """
    import torch

    x = wav[0]
    nf = x.numel() // FRAME_SAMPLES
    rms = x[: nf * FRAME_SAMPLES].reshape(nf, FRAME_SAMPLES).pow(2).mean(1).sqrt()
    k = max(1, int(AGC_WINDOW_S / FRAME_SEC))
    ker = torch.ones(1, 1, 2 * k + 1) / (2 * k + 1)
    env = torch.nn.functional.conv1d(rms.pow(2).view(1, 1, -1), ker, padding=k).view(-1).sqrt()
    p95 = float(torch.quantile(rms, 0.95)) if nf else 0.0
    if not p95 > 0:
        raise ValueError("the stem is digitally silent in 95% of its frames or more; nothing to level")
    env = torch.clamp(env, min=max(p95 * AGC_FLOOR, 1e-8))
    g = p95 / env
    gs = torch.nn.functional.interpolate(g.view(1, 1, -1), size=x.numel(), mode="linear",
                                         align_corners=False).view(-1)
    y = x * gs
    y = y / max(1e-6, float(y.abs().max())) * AGC_PEAK
    return y.unsqueeze(0)


def highpass_waveform(wav):
    """The "hp" view's waveform: the stem through two 150 Hz biquad high-passes (4th order), which
    takes the low end a leaky separation leaves under the voice."""
    import torchaudio.functional as taf

    return taf.highpass_biquad(taf.highpass_biquad(wav, SAMPLE_RATE, HIGHPASS_HZ), SAMPLE_RATE, HIGHPASS_HZ)


def fit_frames(lp, T: int):
    """A view padded (its last frame repeated) or trimmed to the stem view's T frames. Shifted grids
    give T or T +- 1 frames, the mix can differ by a little more."""
    import torch

    if lp.size(0) < T:
        lp = torch.cat([lp, lp[-1:].repeat(T - lp.size(0), 1)])
    return lp[:T]


def fuse_views(lps):
    """
    The version 6 fusion: [T, 29] view matrices of one song -> one [T, 29] float32 matrix in the
    same layout. Per view the '*' column (the last; the model appends it) is dropped and the model's
    own 28-class log-posteriors recovered; their PROBABILITIES are averaged (accumulated one view at a
    time in float64, so the peak memory is two matrices whatever the view count); then the '*' column
    is appended as 0 and the rows renormalised exactly as the single pass is. That keeps the '*'
    column at the constant -ln 2 the decoders are calibrated on (see the Version 6 docstring). Pure.
    """
    import torch

    p = None
    for lp in lps:
        q = torch.log_softmax(lp[:, :-1].double(), dim=-1)
        p = q.exp() if p is None else p + q.exp()
    f = torch.log(p / len(lps))
    q = torch.log_softmax(f, dim=-1)
    s = torch.zeros(q.size(0), 1, dtype=q.dtype)
    return torch.log_softmax(torch.cat([q, s], 1), dim=-1).float()


def int8_engine(torch):
    """The quantised engine dynamic int8 runs on, set as torch's current one; None when this torch
    build has none (ARM builds without qnnpack). The default engine is kept when it is usable."""
    engines = [e for e in torch.backends.quantized.supported_engines if e and e != "none"]
    current = torch.backends.quantized.engine
    if current in engines:
        return current
    for cand in ("x86", "fbgemm", "qnnpack", "onednn"):
        if cand in engines:
            try:
                torch.backends.quantized.engine = cand
                return cand
            except Exception as exc:
                fallback(f"quantized engine {cand}", exc)
                continue
    return None


def quantize_int8(model):
    """
    The int8 model of the fused tiers: dynamic quantisation of the Linear layers only (the
    transformer projections, feed-forward and output head; the convolutional feature extractor and
    the layer norms stay fp32), about 1.5 s once per process. Probed on 1 s of silence, because a
    build whose engine cannot run it raises only at the first forward. Raises on any failure.
    """
    import torch

    qmodel = torch.ao.quantization.quantize_dynamic(model, {torch.nn.Linear}, dtype=torch.qint8)
    with torch.inference_mode():
        qmodel(torch.zeros(1, SAMPLE_RATE))
    return qmodel


EMISSION_LABELS = 29   # MMS_FA's 28 labels plus the '*' the model appends (with_star=True)


def view_cache_name(key: str, window_s: float, context_s: float, view: str, prec: str, engine=None) -> str:
    """
    The file one view's emissions are cached under in the work dir. key: the content address of the
    audio the view is computed from (the stem's for every view but "mix", which has its own). The
    fp32 stem view keeps version 5's name, so either version reuses the other's pass; every other
    view adds its name and precision, so an fp32 fallback never reads an int8 entry or the other way
    round, and an int8 view its quantised engine, because engines differ in output. The torch thread
    count is deliberately NOT in the name, although int8 output moves with it (about 0.3 nats per
    frame, bench/exp/v6/EVIDENCE.txt, Numerics): a re-run at another --threads reuses the views on
    disk instead of paying for them again and moving words by that noise. The count that produced
    a view is stored inside its file (evidence_emissions). Pure.
    """
    base = f"emissions_{key}_w{window_s:g}_c{context_s:g}_star"
    if prec == "fp32":
        return f"{base}.pt" if view == "stem" else f"{base}_{view}_fp32.pt"
    return f"{base}_{view}_q8-{engine}.pt"


def read_view(path) -> tuple:
    """(the matrix, the thread count kept with it or None, whether it is a whole finite [T, 29] one) of one
    cached view (view_cache_name). Raises when the file cannot be read."""
    import torch

    obj = torch.load(path, weights_only=True)
    lp, threads = (obj.get("lp"), obj.get("threads")) if isinstance(obj, dict) else (obj, None)
    return lp, threads, (torch.is_tensor(lp) and lp.dim() == 2 and lp.size(1) == EMISSION_LABELS
                         and bool(torch.isfinite(lp).all()))


def evidence_emissions(quality, wav, audio_key, work: Path, device: str, window_s: float,
                       context_s: float, mix_wav=None, quant: str = "auto"):
    """
    The emission matrix the decoders read, for one --quality tier (QUALITY_TIERS), with every
    view's pass cached in `work`. wav: the stem at 16 kHz, [1, N]; audio_key: the content address
    of its samples; mix_wav(): the full mix at 16 kHz, [1, M], or None when the stem IS the mix
    (--no-separate), which drops the mix view. Returns (log_probs [T, 29] float32, info for the
    timing.json meta).

    Precision: int8 on the CPU (quant "auto" or "int8"); fp32 on any other device, with --quant
    fp32, for the single tier, and when this torch build cannot run int8 (no quantised engine, or
    the probe fails), which is logged: the SAME views run, never fewer. quant "int8" (testing) fails
    loudly instead of falling back, on a GPU and on the single tier included.

    Cache (content-addressed, so a re-run after nudging a stamp costs no model pass): one file per
    view, named by view_cache_name. An int8 file holds {"lp": matrix, "threads": the torch thread
    count that produced it}, which the meta reports (torch_threads; a list when the views on disk
    came from different counts); an fp32 file holds the bare matrix, version 5's format. Writes go
    to a temporary file renamed into place, so a run killed mid-write (the game kills the process
    on cancel) leaves no truncated entry; an entry that does not load as a finite [T, 29] matrix is
    logged, deleted and recomputed. The model is loaded only when a view is missing.

    Log order: when a view is missing, "loading MMS_FA aligner model" comes BEFORE the first
    "emissions:" line, as in version 5. The game's import screen (ImportProgressParser) opens a
    stage the first time it sees the stage's keyword and never walks back, so a tier or "cached"
    line ahead of the load would open the aligning stage first, and every chunk's progress would
    then land on the loading row.

    A failed view other than the stem one (an exception, or a non-finite matrix) is logged, left
    out of the fusion and not cached; the stem view on the stock grid defines T, and its failure is
    the import's failure, as in version 5.
    """
    import gc

    import torch
    import torchaudio

    views = [v for v in QUALITY_TIERS[quality] if not (v == "mix" and mix_wav is None)]
    cpu = str(device).startswith("cpu")
    if quant == "int8" and (quality == "single" or not cpu):
        raise SystemExit("--quant int8: int8 runs only on the CPU and only on a fused tier (not --quality single)")
    threads = torch.get_num_threads()
    notes = []   # logged after the model load (see Log order)
    engine = None
    if quality == "single" or quant == "fp32":
        prec = "fp32"
    elif not cpu:
        # dynamic int8 is a CPU feature; a GPU runs the same views in fp32 (the same quality)
        prec = "fp32"
        notes.append(f"emissions: {len(views)} views in fp32 on {device} (int8 quantisation is CPU-only)")
    else:
        prec = "int8"
        engine = int8_engine(torch)
        if engine is None:
            if quant == "int8":
                raise SystemExit("--quant int8: this torch build has no quantised engine")
            prec = "fp32"
            notes.append(f"WARNING: this torch build has no int8 quantisation engine; the {len(views)} views "
                         f"run in fp32 (the same quality, about twice the time)")

    mix = {}

    def mix_view():
        if "wav" not in mix:
            import hashlib
            mix["wav"] = mix_wav()
            mix["key"] = hashlib.sha256(mix["wav"].numpy().tobytes()).hexdigest()[:16]
        return mix["wav"], mix["key"]

    def cache_path(view):
        key = mix_view()[1] if view == "mix" else audio_key
        return work / view_cache_name(key, window_s, context_s, view, prec, engine)

    def read_cached():
        """The views already on disk at the current precision: ({view: matrix}, {view: threads or
        None}, the lines to log). Nothing is logged here (see Log order)."""
        got, made, lines = {}, {}, []
        for v in views:
            p = cache_path(v)
            if not p.exists():
                continue
            try:
                lp, th, ok = read_view(p)
            except Exception as exc:
                fallback(f"cached view {p.name}", exc)
                ok = False
            if not ok:
                lines.append(f"emissions: cache unreadable ({p.name}), recomputing")
                try:
                    p.unlink()
                except OSError:
                    pass
                continue
            got[v], made[v] = lp, th
            lines.append(f"emissions: cached ({p.name})")
        return got, made, lines

    def save(v, lp):
        path = cache_path(v)
        tmp = path.with_name(f"{path.name}.{os.getpid()}.tmp")
        try:
            torch.save({"lp": lp, "threads": threads} if prec == "int8" else lp, tmp)
            os.replace(tmp, path)
        except Exception as exc:
            # a cache that cannot be written (disk full, a locked file) costs the next run a pass,
            # never this one its result
            log(f"WARNING: could not cache the {v} view ({type(exc).__name__}: {exc})")
            try:
                tmp.unlink()
            except OSError:
                pass

    got, made, cached = read_cached()
    missing = [v for v in views if v not in got]
    model = None
    if missing:
        if LETTER_MODEL is not None:      # version 12: the full-mix model, in MMS_FA's layout
            size = download_size(LETTER_MODEL_KEYS() if LETTER_MODEL_KEYS is not None else MODEL_COMPONENTS["aligner"])
            log(f"loading the full-mix aligner model (first run downloads ~{size})...")
            model = LETTER_MODEL().to(device).eval()
        else:
            log("loading MMS_FA aligner model (first run downloads ~1.2 GB)...")
            # in place from our mirror first, so torchaudio finds it and makes no request (MODEL_FILES)
            model_file_path("mms_fa", prefix="loading MMS_FA aligner model: ")
            model = torchaudio.pipelines.MMS_FA.get_model(with_star=True).to(device).eval()
        if prec == "int8":
            try:
                qmodel = quantize_int8(model)
            except Exception as exc:
                if quant == "int8":
                    raise SystemExit(f"--quant int8: int8 quantisation failed ({type(exc).__name__}: {exc})")
                notes.append(f"WARNING: int8 quantisation failed on this machine ({type(exc).__name__}: {exc}); "
                             f"the {len(views)} views run in fp32 (the same quality, about twice the time)")
                prec, engine = "fp32", None
                got, made, cached = read_cached()
                missing = [v for v in views if v not in got]
            else:
                # the fp32 model (about 1.2 GB) is not needed again: the working set falls to ~1 GB
                model = qmodel
                del qmodel
                gc.collect()
                log(f"int8 model ready ({engine} engine, {threads} threads)")
    log(f"emissions: quality {quality} ({len(views)} view(s))")
    for line in notes + cached:
        log(line)

    if missing:
        def waveform(view):
            kind = EVIDENCE_VIEWS[view][0]
            if kind == "stem":
                return wav
            if kind == "agc":
                return agc_waveform(wav)
            if kind == "hp":
                return highpass_waveform(wav)
            return mix_view()[0]

        win = int(window_s * SAMPLE_RATE) // FRAME_SAMPLES * FRAME_SAMPLES
        total = 0
        for v in missing:
            n = mix_view()[0].size(1) if EVIDENCE_VIEWS[v][0] == "mix" else wav.size(1)
            off = int(EVIDENCE_VIEWS[v][1] * SAMPLE_RATE) // FRAME_SAMPLES * FRAME_SAMPLES
            total += len(chunk_bounds(n, win, off))
        done = [0]
        for v in missing:
            label = f"{v}, {prec}" if len(views) > 1 else None

            def progress(frames, label=label):
                done[0] += 1
                log(f"emissions: chunk {done[0]}/{total} frames={frames}" + (f" ({label})" if label else ""))
            try:
                lp = compute_emissions(model, waveform(v), device, window_s, context_s,
                                       EVIDENCE_VIEWS[v][1], progress)
                if not bool(torch.isfinite(lp).all()):
                    raise RuntimeError("non-finite emissions")
            except Exception as exc:
                # on a GPU every view's failure goes to the caller, which repeats the run on the CPU
                # (on_gpu_or_cpu; the views already made are cached) rather than lose the view
                if v == "stem" or not cpu:
                    raise
                log(f"emissions: the {v} view failed ({type(exc).__name__}: {exc}); fusing the others")
                continue
            if v != "stem":
                lp = fit_frames(lp, got["stem"].size(0))
            save(v, lp)
            got[v], made[v] = lp, (threads if prec == "int8" else None)
    if model is not None:
        del model
        gc.collect()

    T = got["stem"].size(0)
    used = [v for v in views if v in got]
    lps = [fit_frames(got[v], T) for v in used]
    info = {"quality": quality, "views": used, "quant": prec}
    if prec == "int8":
        counts = sorted({made[v] for v in used if made.get(v) is not None})
        info.update(quant_engine=engine, torch_threads=counts[0] if len(counts) == 1 else counts)
    if len(lps) == 1:
        return lps[0], info
    log(f"emissions: fused {len(lps)} views ({', '.join(used)}; {prec})")
    return fuse_views(lps), info


def build_targets(line_items, dictionary, star_id):
    """line_items: [(global_line_idx, Line)]. '*' before/between/after lines."""
    char_ids, owners = [], []

    def star():
        if star_id is not None:
            char_ids.append(star_id)
            owners.append(None)

    star()
    for li, ln in line_items:
        for wi, w in enumerate(ln.words):
            for ch in w.norm:
                char_ids.append(dictionary[ch])
                owners.append((li, wi))
        star()
    return char_ids, owners


def align_window(log_probs, f0, f1, char_ids, owners):
    """Force-align char_ids to log_probs[f0:f1]. Returns {(li,wi): [span]}
    with frame indices shifted to global, span = (start_f, end_f, prob, margin)."""
    import torch
    import torchaudio.functional as taf

    window = log_probs[f0:f1]
    targets = torch.tensor([char_ids], dtype=torch.int32)
    alignments, scores = taf.forced_align(window.unsqueeze(0), targets, blank=0)
    spans = taf.merge_tokens(alignments[0], scores[0].exp(), blank=0)
    if len(spans) != len(char_ids):
        raise RuntimeError(f"got {len(spans)} spans for {len(char_ids)} chars")
    frame_max = window.max(dim=-1).values  # [F]
    out = {}
    for k, sp in enumerate(spans):
        if owners[k] is None:
            continue
        lp = window[sp.start: sp.end, sp.token]
        margin = float((lp - frame_max[sp.start: sp.end]).exp().mean())
        out.setdefault(owners[k], []).append(
            (sp.start + f0, sp.end + f0, float(sp.score), margin))
    return out


def even_letter_frames(line, f0, f1, char_dur_f) -> list:
    """
    Where even pacing from frame f0 puts each alignable letter of `line` (the start frame of each,
    in target order): synthesize_line_spans' layout (the song's median letter length, 80 ms between
    words, squeezed into [f0, f1) when the line would not fit). Standard library only.
    """
    n_chars = sum(len(w.norm) for w in line.words if not w.untimed)
    n_words = sum(1 for w in line.words if not w.untimed)
    if n_chars == 0:
        return []
    gap_f = 4
    want = n_chars * char_dur_f + max(0, n_words - 1) * gap_f
    scale = min(max(f1 - f0, 10), want) / want
    pos, out = float(f0), []
    for w in line.words:
        if w.untimed:
            continue
        for _ in w.norm:
            out.append(pos)
            pos += char_dur_f * scale
        pos += gap_f * scale
    return out


# --------------------------------------------------------------------------
# Voiced-region gate
# --------------------------------------------------------------------------

def frame_rms(wav):
    import numpy as np

    x = wav[0].numpy()
    n_frames = len(x) // FRAME_SAMPLES
    x = x[: n_frames * FRAME_SAMPLES].reshape(n_frames, FRAME_SAMPLES)
    return np.sqrt((x ** 2).mean(axis=1))


def voiced_mask(rms):
    import numpy as np

    p10 = float(np.percentile(rms, 10))
    p95 = float(np.percentile(rms, 95))
    thresh = max(3.0 * p10, 0.05 * p95, 1e-3)
    return rms > thresh


# Where the auto decoder's "somebody is singing" mask comes from. "rms" is the mix energy gate above,
# for every reader. "letters" (w2vbert engine only) builds it from the timing model's own output, the
# folded letter probability 1 - exp(lp[:, 0] + ln 2). With "rms" nothing below is read.
VOICED_SOURCE = "rms"
VAD = dict(TH_LETTERS=0.5,    # voiced where the dilated letter probability is above this
           R=10,              # dilation radius, frames
           CLOSE=25,          # unvoiced runs of at most this many frames between voiced ones are filled
           MIN_RUN=5)         # voiced runs shorter than this are dropped
# The readers that take the model mask, "+" separated; the others keep the rms mask. Names: letter
# (auto letter cost), star (auto inner '*' count, LB and both bonuses), guide (auto pass 1 band),
# pace (auto pace estimate), fill (auto fallback layout). Everything else always reads the rms mask.
VOICED_READERS = "letter+star+guide+pace+fill"
VOICED_READER_NAMES = ("letter", "star", "guide", "pace", "fill")


def dilate(x, r):
    """Running maximum over 2r + 1 frames, the edges padded with the edge value."""
    x = np.asarray(x)
    r = int(r)
    if r <= 0 or len(x) == 0:
        return x.copy()
    return np.lib.stride_tricks.sliding_window_view(np.pad(x, r, mode="edge"), 2 * r + 1).max(-1)


def _runs(m):
    """(starts, ends, values) of the runs of equal values in the bool array m, ends exclusive."""
    m = np.asarray(m, dtype=bool)
    if len(m) == 0:
        return np.zeros(0, int), np.zeros(0, int), np.zeros(0, bool)
    cut = np.nonzero(m[1:] != m[:-1])[0] + 1
    starts = np.concatenate([[0], cut])
    ends = np.concatenate([cut, [len(m)]])
    return starts, ends, m[starts]


def close_runs(m, gap):
    """Fill the False runs of length <= gap that have True on both sides."""
    out = np.array(m, dtype=bool)
    if gap is None or gap <= 0:
        return out
    starts, ends, vals = _runs(out)
    for a, b, val in zip(starts, ends, vals):
        if not val and a > 0 and b < len(out) and b - a <= gap:
            out[a:b] = True
    return out


def drop_runs(m, shortest):
    """Clear the True runs shorter than `shortest` frames."""
    out = np.array(m, dtype=bool)
    if shortest is None or shortest <= 1:
        return out
    starts, ends, vals = _runs(out)
    for a, b, val in zip(starts, ends, vals):
        if val and b - a < shortest:
            out[a:b] = False
    return out


def _as_numpy(x):
    return x.detach().cpu().numpy() if hasattr(x, "detach") else np.asarray(x)


def model_voiced_mask(log_probs):
    """The "letters" mask as a bool [T] array. log_probs: the [T, 29] emissions (column 0 the folded
    "rest" after the second log_softmax). Steps: the letter probability dilated by R, threshold, close
    unvoiced runs of at most CLOSE frames, drop voiced runs shorter than MIN_RUN."""
    lp = _as_numpy(log_probs)
    letters = np.clip(1.0 - np.exp(lp[:, 0].astype(np.float64) + np.log(2.0)), 0.0, 1.0)
    m = close_runs(dilate(letters, VAD["R"]) > VAD["TH_LETTERS"], VAD["CLOSE"])
    return drop_runs(m, VAD["MIN_RUN"])


def voicing_masks(rms, log_probs, engine):
    """{reader: mask} for every name in VOICED_READER_NAMES, plus "rms": voiced_mask(rms) itself (the
    report line and the fused path read it). Every reader gets that same array object unless the
    engine is "w2vbert", VOICED_SOURCE is not "rms" and the reader is in VOICED_READERS. A model mask
    has exactly the emissions' frame count."""
    voiced = voiced_mask(rms)
    masks = {name: voiced for name in VOICED_READER_NAMES}
    masks["rms"] = voiced
    if engine != "w2vbert" or VOICED_SOURCE == "rms":
        return masks
    m = voiced_bool(model_voiced_mask(log_probs), _as_numpy(log_probs).shape[0])
    wanted = set(filter(None, str(VOICED_READERS).split("+")))
    unknown = wanted - set(VOICED_READER_NAMES)
    if unknown:
        raise ValueError(f"VOICED_READERS names unknown readers: {sorted(unknown)}")
    for name in wanted:
        masks[name] = m
    return masks


# --------------------------------------------------------------------------
# Output formatting
# --------------------------------------------------------------------------

def fmt_ts(ms: float, bracket: bool) -> str:
    cs = int(round(ms / 10.0))
    mm, rest = divmod(cs, 6000)
    body = f"{mm:02d}:{rest // 100:02d}.{rest % 100:02d}"
    return f"[{body}]" if bracket else f"<{body}>"


# Whether a line of timing.json that was placed without evidence carries "estimated": true (every line of
# --vocal-mode estimated does). False: no line carries the key. The log and report.txt count and name such
# lines either way, and nothing in this file reads the mark of a written document.
MARK_ESTIMATED = False


def write_outputs(out_dir: Path, stem: str, audio_name: str, lines: list,
                  song_end_ms: int, meta: dict):
    out_dir.mkdir(parents=True, exist_ok=True)

    plain = [f"{fmt_ts(ln.start_ms, True)} {ln.display}" for ln in lines]
    plain.append(fmt_ts(lines[-1].end_ms, True))
    (out_dir / f"{stem}.lrc").write_text("\n".join(plain) + "\n", encoding="utf-8")

    rows = []
    for ln in lines:
        parts = [fmt_ts(ln.start_ms, True)]
        for w in ln.words:
            parts.append(f"{fmt_ts(w.start_ms, False)}{w.display}")
        parts.append(fmt_ts(ln.end_ms, False))
        rows.append(" ".join(parts))
    (out_dir / f"{stem}.words.lrc").write_text("\n".join(rows) + "\n", encoding="utf-8")

    rows = []
    for ln in lines:
        parts = [fmt_ts(ln.start_ms, True)]
        for w in ln.words:
            frag = "".join(f"{fmt_ts(s['start_ms'], False)}{s['text']}" for s in w.syllables)
            parts.append(frag if frag else w.display)
        parts.append(fmt_ts(ln.end_ms, False))
        rows.append(" ".join(parts))
    (out_dir / f"{stem}.syllables.lrc").write_text("\n".join(rows) + "\n", encoding="utf-8")

    doc = {
        "version": 2,
        "audio": audio_name,
        "engine": meta,
        "song_end_ms": song_end_ms,
        "lines": [
            {
                "text": ln.display,
                "start_ms": ln.start_ms,
                "end_ms": ln.end_ms,
                "margin": round(ln.margin, 3),
                **({"estimated": True} if ln.estimated and MARK_ESTIMATED else {}),
                **({"ref_ms": int(ln.ref_ms)} if ln.ref_ms is not None else {}),
                "words": [
                    {
                        "text": w.display,
                        "norm": w.norm,
                        "start_ms": w.start_ms,
                        "end_ms": w.end_ms,
                        "score": round(w.score, 3),
                        "prob": round(w.prob, 3),
                        **({"untimed": True} if w.untimed else {}),
                        **({"review": True} if w.review else {}),
                        "syllables": w.syllables,
                    }
                    for w in ln.words
                ],
            }
            for ln in lines
        ],
    }
    (out_dir / f"{stem}.timing.json").write_text(
        json.dumps(doc, ensure_ascii=False, indent=1), encoding="utf-8")


def validate_and_repair(lines: list, song_end_ms: int) -> list:
    """
    The loader collapses a run of identical word spans into zero-length points, so an output must
    never carry two timed words at the same start, a word that ends before it starts, or a time
    outside the song. Trivial cases are repaired in place (a 1 ms nudge, a 20 ms minimum width)
    and reported; a structural failure (lines out of order) raises, because the map it would
    produce is wrong in a way no nudge fixes.
    """
    notes = []
    prev_start = -1
    for li, ln in enumerate(lines):
        timed = [w for w in ln.words if not w.untimed]
        for w in timed:
            if w.start_ms <= prev_start:
                notes.append(f"line {li + 1}: '{w.display}' started at/before the previous word; nudged +{prev_start + 1 - w.start_ms} ms")
                w.start_ms = prev_start + 1
            if w.end_ms < w.start_ms + 20:
                w.end_ms = w.start_ms + 20
            if w.syllables:
                w.syllables[0]["start_ms"] = w.start_ms
                for k in range(1, len(w.syllables)):
                    if w.syllables[k]["start_ms"] <= w.syllables[k - 1]["start_ms"]:
                        w.syllables[k]["start_ms"] = w.syllables[k - 1]["start_ms"] + 1
                for k in range(len(w.syllables) - 1):
                    w.syllables[k]["end_ms"] = w.syllables[k + 1]["start_ms"]
                w.syllables[-1]["end_ms"] = max(w.syllables[-1]["end_ms"], w.end_ms)
            if w.start_ms > song_end_ms:
                raise RuntimeError(f"line {li + 1}: '{w.display}' is timed at {w.start_ms} ms, after the song ends ({song_end_ms} ms)")
            prev_start = w.start_ms
        if timed:
            ln.start_ms = timed[0].start_ms
            ln.end_ms = max(ln.end_ms, max(w.end_ms for w in timed))
    # A line with no alignable characters at all ("...", a bare number the dictionary lost) carries
    # no timing (0 ms, as it always has) and is dropped by the loader, so it takes no part here.
    placed = [(i, ln) for i, ln in enumerate(lines) if any(not w.untimed for w in ln.words)]
    for (pi, prev), (ci, cur) in zip(placed, placed[1:]):
        if cur.start_ms < prev.start_ms:
            raise RuntimeError(f"lines {pi + 1} and {ci + 1} are out of order ({prev.start_ms} ms then {cur.start_ms} ms)")
    return notes


def write_report(out_dir: Path, lines: list, voiced, mode: str, extra=None):
    import numpy as np

    rows = []
    deltas = []
    for i, ln in enumerate(lines):
        d = None
        if ln.ref_ms is not None:
            d = ln.start_ms - ln.ref_ms
            deltas.append(d)
        tag = "EST" if ln.estimated else "   "
        rows.append(
            f"{i + 1:3d} {tag} m={ln.margin:.2f}  auto={ln.start_ms / 1000.0:7.2f}s"
            + (f"  ref={ln.ref_ms / 1000.0:7.2f}s  delta={d / 1000.0:+6.2f}s" if d is not None else "")
            + f"  | {ln.display[:52]}")
    n_words = sum(len(ln.words) for ln in lines)
    onset_voiced = 0
    for ln in lines:
        for w in ln.words:
            f0 = int(w.start_ms / 1000.0 / FRAME_SEC)
            if voiced[max(0, f0 - 1): f0 + 3].any():
                onset_voiced += 1

    out = [f"anchor mode: {mode}", "",
           "=== lines (EST = interpolated, m = acoustic margin 0..1) ==="]
    out.extend(rows)
    if deltas:
        a = np.abs(np.array(deltas)) / 1000.0
        sgn = np.array(deltas) / 1000.0
        out.append("")
        out.append(f"lines with reference: {len(deltas)}")
        out.append(f"mean |delta|:   {a.mean():.3f}s   median |delta|: {np.median(a):.3f}s"
                   f"   max |delta|: {a.max():.3f}s")
        out.append(f"median signed delta: {np.median(sgn):+.3f}s "
                   f"(auto minus hand; positive = auto is later)")
        out.append(f"within 300ms: {(a <= 0.3).mean() * 100:.0f}%    "
                   f"within 500ms: {(a <= 0.5).mean() * 100:.0f}%    "
                   f"within 1s: {(a <= 1.0).mean() * 100:.0f}%")
    out.append("")
    out.append(f"word onsets in voiced audio: {onset_voiced}/{n_words} "
               f"({onset_voiced / max(1, n_words) * 100:.0f}%)")
    est = [f"  line {i + 1}: {ln.display[:50]}" for i, ln in enumerate(lines) if ln.estimated]
    out.append("")
    out.append(f"=== estimated (evidence-free) lines: {len(est)} ===")
    out.extend(est or ["  (none)"])
    if extra:
        # version 10: the fused evidence path's section (never written on the default path)
        out.append("")
        out.extend(extra)
    text = "\n".join(out)
    (out_dir / "report.txt").write_text(text, encoding="utf-8")
    return text


# --------------------------------------------------------------------------
# Timing assembly
# --------------------------------------------------------------------------

def median_char_dur_frames(per_word, lines) -> float:
    import numpy as np

    durs = []
    for (li, wi), spans in per_word.items():
        w = lines[li].words[wi]
        if not spans or len(w.norm) == 0:
            continue
        margin = float(np.mean([sp[3] for sp in spans]))
        if margin >= 0.3:
            durs.append((spans[-1][1] - spans[0][0]) / len(w.norm))
    return float(np.median(durs)) if durs else 4.0  # frames (~80 ms default)


def synthesize_line_spans(line, li, f0, f1, char_dur_f, per_word):
    """Evenly pace a line's chars across [f0, f1) (interpolation fallback)."""
    n_chars = sum(len(w.norm) for w in line.words if not w.untimed)
    n_words = sum(1 for w in line.words if not w.untimed)
    if n_chars == 0:
        return
    gap_f = 4  # 80 ms between words
    want = n_chars * char_dur_f + max(0, n_words - 1) * gap_f
    span = min(max(f1 - f0, 10), want)
    scale = span / want
    pos = float(f0)
    for wi, w in enumerate(line.words):
        if w.untimed:
            continue
        spans = []
        for _ in w.norm:
            e = pos + char_dur_f * scale
            spans.append((int(round(pos)), max(int(round(e)), int(round(pos)) + 1), 0.0, 0.0))
            pos = e
        per_word[(li, wi)] = spans
        pos += gap_f * scale
    line.estimated = True


def assemble(lines, per_word, voiced, offset_ms, pyphen_dic, n_frames_total):
    """per_word spans -> word/syllable/line times. Spans: (start_f, end_f, prob, margin)."""
    import numpy as np

    def frame_ms(f):
        return f * FRAME_SEC * 1000.0 + offset_ms

    flat_words = [(li, wi, w) for li, ln in enumerate(lines)
                  for wi, w in enumerate(ln.words)]
    timed = [(li, wi, w) for li, wi, w in flat_words
             if not w.untimed and (li, wi) in per_word]

    for idx, (li, wi, w) in enumerate(timed):
        ws = per_word[(li, wi)]
        raw_start_f, raw_end_f = ws[0][0], ws[-1][1]
        next_start_f = (per_word[(timed[idx + 1][0], timed[idx + 1][1])][0][0]
                        if idx + 1 < len(timed) else n_frames_total)
        cap = min(max(next_start_f, raw_end_f), raw_end_f + 75, n_frames_total)
        e = raw_end_f
        while e < cap and e < len(voiced) and voiced[e]:
            e += 1
        if SYLLABLE_FILL:
            w.letters = [(sp[0], sp[2]) for sp in ws]
        w.start_ms = int(round(frame_ms(raw_start_f)))
        w.end_ms = int(round(frame_ms(max(e, raw_end_f))))
        frames = np.array([max(1, sp[1] - sp[0]) for sp in ws], dtype=float)
        w.prob = float(np.average([sp[2] for sp in ws], weights=frames))
        w.score = float(np.average([sp[3] for sp in ws], weights=frames))

        w.syllables = []
        base = 0
        for tok in w.tokens:
            # An authored fragment IS a syllable; only unhyphenated words consult pyphen.
            parts = [tok] if w.authored else spoken_syllables(tok, pyphen_dic) or syllabify_token(tok, pyphen_dic)
            off = 0
            for p in parts:
                seg = ws[base + off: base + off + len(p)]
                w.syllables.append({
                    "text": p,
                    "start_ms": int(round(frame_ms(seg[0][0]))),
                    "end_ms": int(round(frame_ms(seg[-1][1]))),
                })
                off += len(p)
            base += len(tok)
        for si in range(len(w.syllables) - 1):
            w.syllables[si]["end_ms"] = max(w.syllables[si]["end_ms"],
                                            w.syllables[si + 1]["start_ms"])
        if w.syllables:
            w.syllables[-1]["end_ms"] = max(w.syllables[-1]["end_ms"], w.end_ms)

    # words with no spans at all (untimed or skipped) inherit previous end
    prev_end = 0
    for li, wi, w in flat_words:
        if w.untimed or (li, wi) not in per_word:
            w.start_ms = w.end_ms = prev_end
            w.syllables = []
            w.untimed = True
        else:
            prev_end = w.end_ms

    for idx in range(len(timed) - 1):
        w, nxt = timed[idx][2], timed[idx + 1][2]
        if nxt.start_ms > w.start_ms:
            w.end_ms = min(w.end_ms, nxt.start_ms)

    for li, ln in enumerate(lines):
        tw = [w for w in ln.words if not w.untimed]
        if tw:
            ln.start_ms = tw[0].start_ms
            ln.end_ms = max(w.end_ms for w in tw)
            ln.margin = float(np.mean([w.score for w in tw]))
    for i in range(len(lines) - 1):
        if lines[i].end_ms > lines[i + 1].start_ms and lines[i + 1].start_ms > lines[i].start_ms:
            lines[i].end_ms = lines[i + 1].start_ms


# --------------------------------------------------------------------------
# Anchoring strategies
# --------------------------------------------------------------------------

def line_margin_of(per_word, lines, li) -> float:
    import numpy as np

    vals = []
    weights = []
    for wi, w in enumerate(lines[li].words):
        spans = per_word.get((li, wi))
        if spans:
            vals.append(np.mean([sp[3] for sp in spans]))
            weights.append(len(w.norm))
    return float(np.average(vals, weights=weights)) if vals else 0.0


def ref_sections(lines) -> list:
    """
    Sparse anchors (version 3): a stamped line opens a SECTION and every unstamped line after it
    joins that section, so a lyrics file may stamp only its section starts. Lines before the first
    stamp form a leading section that opens at the top of the song. With every line stamped, each
    section is one line and ref mode is exactly what it was.
    """
    sections = []
    for i, ln in enumerate(lines):
        if ln.ref_ms is not None or not sections:
            sections.append([i])
        else:
            sections[-1].append(i)
    return sections


def self_test_sections() -> int:
    """Pins ref_sections (standard library only, like the other self-tests). None = unstamped."""
    cases = [
        ([0, 1000, 2000], [[0], [1], [2]]),                  # fully stamped: one line each, as in v2
        ([0, None, None, 5000, None], [[0, 1, 2], [3, 4]]),  # section starts only
        ([None, None, 3000, None], [[0, 1], [2, 3]]),        # leading unstamped lines open at 0
        ([0, None, None], [[0, 1, 2]]),                      # one stamp is enough
        ([], []),
    ]
    failed = 0
    for stamps, want in cases:
        got = ref_sections([Line(display="x", words=[], ref_ms=s) for s in stamps])
        if got != want:
            failed += 1
            print(f"FAIL {stamps}: got {got}, expected {want}")
    print(f"sections self-test: {len(cases) - failed}/{len(cases)}")
    return 1 if failed else 0


def path_shape(word_spans, char_dur: float) -> dict:
    """
    The shape of one line's CTC path. `word_spans` is the line's placed words in order, each a
    list of char spans (start_f, end_f, ...); `char_dur` is the song's median frames per letter.

      crammed  share of the multi-letter words whose letters sit in consecutive frames (the word
               spans at most letters + 1 frames): nobody sings a word at 20 ms a letter, the
               path parked the word on whatever frames were left
      rate     frames from the first letter to the last, over letters x char_dur: 1.0 is the
               song's own median pace, 0.4 is the line squeezed into 40% of the time it needs
      start_f  the frame the path opens on
    Standard library only, so the self-test runs without the venv.
    """
    multi = [spans for spans in word_spans if len(spans) >= 2]
    crammed = (sum(1 for s in multi if s[-1][1] - s[0][0] <= len(s) + 1) / len(multi)) if multi else 0.0
    letters = sum(len(s) for s in word_spans)
    extent = word_spans[-1][-1][1] - word_spans[0][0][0]
    return {"crammed": crammed, "rate": extent / max(1e-6, letters * char_dur),
            "start_f": word_spans[0][0][0]}


def garbage_reasons(shape: dict, late_f=None) -> list:
    """
    Why a ref-mode path is garbage, empty when it is kept. `late_f` is how many frames after the
    line's expected onset (its stamp plus the song's stamp lead) the path opens, or None for a
    line that does not open its section (its stamp, if any, says nothing about where it starts).

      crammed  most words sung one letter per frame (GARBAGE_CRAMMED_FRAC)
      fast     the whole line far faster than the song's median pace (GARBAGE_SUB_MEDIAN)
      late     the words piled at the far end of the window: the path skips the stamp by more
               than GARBAGE_LATE_S while running no slower than the median, so it is not a
               slow line that merely starts late
    """
    reasons = []
    if shape["crammed"] >= GARBAGE_CRAMMED_FRAC - 1e-9:
        reasons.append("crammed")
    if shape["rate"] < GARBAGE_SUB_MEDIAN:
        reasons.append("fast")
    if late_f is not None and late_f * FRAME_SEC >= GARBAGE_LATE_S - 1e-9 and shape["rate"] < GARBAGE_LATE_RATE:
        reasons.append("late")
    return reasons


def self_test_garbage() -> int:
    """Pins the shape detector on synthetic paths (standard library only)."""
    def word(start, letters, step):
        return [(start + k * step, start + k * step + 1, 0.0, 0.0) for k in range(letters)]

    def line(starts_letters, step):
        return [word(s, n, step) for s, n in starts_letters]

    cd = 4.0                                            # song median: 4 frames (80 ms) a letter
    sung = line([(0, 4), (20, 5), (44, 3)], 4)          # letters 4 frames apart: rate 53/48 = 1.10
    crammed = line([(0, 4), (20, 5), (44, 3)], 1)       # every word in consecutive frames, spread out: rate 0.98
    two_of_three = [word(0, 4, 1), word(6, 5, 1), word(22, 3, 4)]   # rate 31/48 = 0.65
    one_of_three = [word(0, 4, 1), word(20, 5, 4), word(44, 3, 4)]  # a single crammed word is kept
    fast = line([(0, 4), (9, 5), (20, 3)], 2)           # blanks between letters, but rate 25/48 = 0.52
    brisk = line([(0, 4), (16, 5), (36, 3)], 3)         # rate 43/48 = 0.90: not fast, not slow
    slow = line([(0, 4), (40, 5), (80, 3)], 6)          # rate 93/48 = 1.94: a drawn-out line
    cases = [
        ("sung at the song's pace", sung, None, []),
        ("crammed words", crammed, None, ["crammed"]),
        ("two of three crammed", two_of_three, None, ["crammed"]),
        ("one crammed word", one_of_three, None, []),
        ("sub-median pace", fast, None, ["fast"]),
        ("piled late after its stamp", brisk, 50, ["late"]),
        ("late by exactly 0.8 s", brisk, 40, ["late"]),
        ("late by less than 0.8 s", brisk, 39, []),
        ("late but slow", slow, 50, []),
        ("late at the song's pace", sung, 50, []),
        ("late, not a section opener", brisk, None, []),
        ("crammed, fast and late", fast[:1] + [word(9, 5, 1), word(20, 3, 1)], 60, ["crammed", "fast", "late"]),
    ]
    failed = 0
    for name, path, late, want in cases:
        got = garbage_reasons(path_shape(path, cd), late)
        if got != want:
            failed += 1
            print(f"FAIL {name}: got {got}, expected {want} (shape {path_shape(path, cd)})")
    print(f"garbage self-test: {len(cases) - failed}/{len(cases)}")
    return 1 if failed else 0


def line_word_spans(per_word, lines, i) -> list:
    """Line i's placed words in order, each its list of char spans."""
    return [per_word[(i, wi)] for wi in range(len(lines[i].words)) if (i, wi) in per_word]


# --------------------------------------------------------------------------
# Version 6 decoders: shared helpers
# --------------------------------------------------------------------------
#
# Ported from bench/exp/v6/impl_v6.py (PORTING.txt is the spec) with no change of behaviour: on the
# ranked corpus the port reproduces bench/exp/v6's word starts on every map, variant and evidence
# tier. Two decoders, both numpy only, both bounded in memory and time per call and neither
# ever raising: the AUTO decoder for plain lyrics (align_auto) and the STAMPED decoder for any file
# with a stamp (align_ref). Nothing is kept between calls (the pacing prior's pyphen dictionary
# aside), and the emissions and the voiced mask passed in are never written.
#
# Two calibration dependencies every constant below was tuned on, so do NOT "fix" either without
# re-tuning them all (bench/exp/v6/PORTING.txt section 11): the '*' column is the constant -ln 2 at
# every frame (the double log_softmax of compute_emissions produces it and fuse_views keeps it), and
# "margin" (read_spans, line_margin_of) is exp(lp - frame max) where that max is always the '*'
# column, so margin = 2 x the model's own letter probability, not a margin over the runner-up.
# Calibrated on both: AUTO EDGE_BONUS, SV, STAR_A, STAR_CAP, PACE_MARGIN, DEAD_MARGIN; REF ANCH_M,
# LW_MARGIN, LEAD_MARGIN, ONSET_MARGIN; and median_char_dur_frames' 0.3.

def voiced_bool(voiced, T):
    """The RMS voiced mask as a bool array of exactly T frames (False past its end)."""
    v = np.zeros(T, dtype=bool)
    m = min(T, len(voiced))
    v[:m] = np.asarray(voiced[:m], dtype=bool)
    return v


def unvoiced_letter_cost(voiced_b, nats, dtype):
    """Per frame, what a letter pays for sitting there: `nats` where the RMS mask calls the frame
    unvoiced, else 0. Subtracted from the letter's log score (auto: AUTO LETTER_U, float64;
    stamped: REF LU and SP_LU, float32)."""
    return np.where(voiced_b, 0.0, float(nats)).astype(dtype)


def read_spans(runs, lab, owner, L, fmax):
    """Decoded spans -> {(li, wi): [(start_f, end_f, prob, margin), ...]} in lyric order.
    runs: (k, a, b) per decoded state or target k, frames [a, b) global. lab[k]: the emission column
    k reads; owner[k]: its (line, word) or None (skipped). prob = mean exp(log prob of the column),
    margin = mean exp(log prob - frame max), both read off the UNBIASED emissions L (a numpy array or
    a torch tensor, whichever the caller decoded; fmax = L's per-frame max), exactly as version 5
    read them. The auto decoder hands in its float64 copy, the stamped one the float32 tensor: keep
    it that way, the published numbers depend on it."""
    out = {}
    for k, a, b in runs:
        own = owner[k]
        if own is None:
            continue
        col = L[a:b, int(lab[k])]
        if isinstance(col, np.ndarray):
            prob, margin = np.exp(col).mean(), np.exp(col - fmax[a:b]).mean()
        else:
            prob, margin = col.exp().mean(), (col - fmax[a:b]).exp().mean()
        out.setdefault(own, []).append((a, b, float(prob), float(margin)))
    return out


def estimate_pace(per_word, lines, voiced):
    """The song's frames per letter: median (line span / letters) over the confident lines of a
    first pass (mean letter margin >= PACE_MARGIN, >= PACE_CHARS letters), blended geometrically with
    voiced frames / letters / VOICED_DIV when there are fewer than PACE_NLINES of them; clamped to
    PACE_MIN..PACE_MAX. Guarded against an empty mask and zero spans."""
    ests = []
    for i, ln in enumerate(lines):
        letters = [sp for wi in range(len(ln.words)) if (i, wi) in per_word for sp in per_word[(i, wi)]]
        if len(letters) >= AUTO["PACE_CHARS"] and np.mean([sp[3] for sp in letters]) >= AUTO["PACE_MARGIN"]:
            e = (letters[-1][1] - letters[0][0]) / len(letters)
            if e > 0:
                ests.append(e)
    ntot = sum(len(w.norm) for ln in lines for w in ln.words if not w.untimed)
    pv = max(1e-6, float(np.asarray(voiced, dtype=bool).sum()) / max(1, ntot) / AUTO["VOICED_DIV"])
    k = len(ests)
    if k >= AUTO["PACE_NLINES"]:
        p = float(np.median(ests))
    elif k:
        w = k / AUTO["PACE_NLINES"]
        p = float(np.exp(w * np.log(np.median(ests)) + (1 - w) * np.log(pv)))
    else:
        p = pv
    return min(AUTO["PACE_MAX"], max(AUTO["PACE_MIN"], p))


# --------------------------------------------------------------------------
# Version 6 decoders: AUTO (plain lyrics), the duration-aware banded Viterbi
# --------------------------------------------------------------------------
#
# THE DECODER (decode) runs the CTC graph of build_targets ('*' before, between and after the lines)
# as a max-product Viterbi, one vector step per frame, with costs torchaudio's forced_align cannot
# express:
#   letters        lp(letter) - LETTER_U at frames the RMS voiced mask calls unvoiced
#   in-line blank  a counted state: free for GK x pace frames, then GAP_G nats per frame
#   letter->letter a direct step with no blank between two letters of a line costs SKIP_C
#   inner '*'      a counted state over VOICED frames: SV x pace of them free, then STAR_A nats per
#                  voiced frame, never more than STAR_A x STAR_CAP x pace in all (the cap: a chorus the
#                  lyrics write once can still be skipped; STAR_CAP_UNIQ = 0 instead, no voiced cost at
#                  all, when the lyrics repeat almost no line); a line break inside continuous singing
#                  (an inner '*' with no unvoiced frame) pays LB once
#   edge '*'       the leading and trailing '*' pay nothing; the trailing one earns EDGE_BONUS per voiced
#                  frame (voiced audio the lyrics do not list belongs outside the lyric span), the
#                  leading one LEAD_BONUS (0: of two equally good placements, e.g. a chorus the lyrics
#                  write once, the earliest wins); a '*' beside a line with no alignable letters ("&&&",
#                  "...") is priced like the trailing one
# The blanks next to every '*' are removed, so the gap between two lines is always the '*'.
#
# AUTO = pass 1 (letter voicing cost only) -> pace (frames per letter: median span / letters of the
# confident lines, blended with voiced frames / letters when there are few) -> pass 2 with every
# duration constant scaled by the pace. COMPACTION GUARD: when the edge bonus makes COMPACT_GUARD or
# more of the lines (>= 6 letters) newly faster than half the measured pace, it is squeezing blind
# lyrics to earn voiced frames (a slow choral song with no evidence), and pass 2 is redone without it.
#
# BOUNDED RESOURCES. Each decode runs inside a band of states per frame: BAND_HW targets either side of
# a guide (pass 1: the targets spread in proportion to the voiced frames; pass 2: the pass-1 path). A
# pass-1 path that runs along its band's edge is decoded again around itself (at most twice).
# Backpointers are stored for the band only, so memory and time are linear in song length. The band
# is narrowed further when it would exceed BUDGET_MB of backpointers or BUDGET_SF state-frames, and
# the CALL is bounded too: all its decodes together use at most BUDGET_CALL_SF state-frames (the
# recentres, a retry and the guard's alternative run only when they fit; without room for pass 2 the
# pass-1 path is the result). None of the resource constants binds on the corpus.
#
# FALLBACKS. A decode with no path (lyrics longer than the audio can hold) or any other failure
# (memory included) lays the words out evenly over the voiced audio (or over all frames); every
# alignable word is placed, inside the audio, in lyric order, and no pile of words at the last frame
# can be nudged past the end by the output validator. Lines the fallbacks placed, and lines whose
# letters' margin is below DEAD_MARGIN, are flagged estimated (version 5's semantics).
#
# The constants were tuned out of sample on the fast tier, on two halves of the corpus split by set id
# (half A the even ids, half B the odd; pooled auto within-200 83.11, A 86.74, B 79.43); the neighbours
# quoted are pooled scores. Auto is the sensitive decoder (about 1 point on half B per half-step of
# LETTER_U or EDGE_BONUS),
# so a change of the int8 engine, the thread count or the model must be re-checked on auto.
AUTO = dict(
    LETTER_U=1.5,        # nats per unvoiced frame on a letter (1.0: 82.62, 2.0: 82.89; half A would pick
                         # 1.0 by 0.03, which costs half B 1.03, so not a plateau: kept at 1.5)
    GK=3.0,              # in-line blank free for GK x pace frames ... (2.5 / 4: 82.82; both halves pick 3)
    GAP_G=0.15,          # ... then this many nats per frame (0.1: 83.07, 0.3: 82.65)
    SKIP_C=3.0,          # direct letter-to-letter step (1.5: 82.99, 6: 82.62)
    SV=25.0,             # inner '*': SV x pace voiced frames free ... (15: 82.81, 40: 82.70)
    STAR_A=0.2,          # ... then this many nats per voiced frame ... (0.1: 82.50, 0.3: 83.09)
    STAR_CAP=50.0,       # ... charged for at most STAR_CAP x pace voiced frames (None: no cap; 10: 82.50,
                         # 25: 82.63, 100: 83.10, none: 83.14; half B picks 50). Complete lyrics only:
    STAR_CAP_UNIQ=0.0,   # the cap instead when the lyrics repeat (almost) no line (an abbreviated sheet: a
                         # chorus written once is sung several times, so skipping its unlisted repeats
                         # must be cheap): 0 = the inner voiced '*' is free (abbreviated lyrics 80.71;
                         # 5: 80.49, 50: 78.45); complete lyrics are identical on all 85 maps
    UNIQ_DUP=0.1,        # ... "almost no line": at most this share of the lines repeats an earlier one
    LB=3.0,              # an inner '*' that covers no unvoiced frame pays this once (0: 82.37, 6: 82.87)
    EDGE_BONUS=0.05,     # nats per voiced frame credited to the trailing '*' (and EMPTY_EDGE ones). A
                         # PEAK, not a plateau: 0 / 0.025 / 0.1 cost half B 1.67 / 1.61 / 0.37
    LEAD_BONUS=0.0,      # the same for the leading '*' (0: lyrics start as early as the evidence allows;
                         # 0.05: 82.53, half B -1.15)
    EMPTY_EDGE=True,     # the '*' beside a line with no alignable letters is priced like an edge
    COMPACT_GUARD=0.3,   # drop the edge bonus when it pushes this share of lines under half pace (off:
                         # 83.07; 0.2 to 0.4 identical)
    PACE_MARGIN=0.25,    # pace: confident lines have mean letter margin >= this ... (0.15: 83.03)
    PACE_CHARS=6,        # ... and at least this many letters
    PACE_NLINES=5,       # with fewer confident lines, blend with the voiced estimate
    VOICED_DIV=1.2,
    PACE_MIN=3.0,
    PACE_MAX=30.0,
    BAND_HW=600,         # band half-width in targets (None: exact whenever the budgets allow); the exact
                         # paths stay within 400 targets of their guides on the corpus
    BUDGET_MB=200.0,     # backpointer bytes per decode
    BUDGET_SF=1.0e8,     # state-frames per decode (the time budget of one decode)
    BUDGET_CALL_SF=2.5e8,  # state-frames all the decodes of one align call may use together (~20 s)
    BAND_MIN=50,         # narrowest band (targets either side) the budgets may impose
    DENSE_MAX=0.5,       # more targets than this share of the frames (2.5x the densest real song): no
                         # decode, the even layout
    BAND=None,           # testing only: force this band half-width
    DEAD_MARGIN=0.08,    # a line whose letters' mean margin is below this is flagged estimated (version
                         # 5's DEAD_MARGIN, same value and units; it moves no time)
    GAP_G_WORD=None,     # the gap cost of a blank between two letters of ONE word (None: GAP_G there too);
                         # a long pause between words is ordinary, inside a word it is a letter that ran away
)

# A second set of values for the plain lyrics decoder and its voicing mask, fitted on the w2v-BERT
# evidence of the full mix (the values above were fitted on MMS_FA letters of the vocals stem). main
# applies it only when the engine is w2vbert, before the voicing mask and any decoder, so the mms
# engine and the fused path keep the values above. Keys: "NAME" for a module constant, "NAME.key"
# for one entry of a dict constant. W2V_SET False (0): nothing changes. True (1): W2V_OVERRIDES. 2:
# W2V_OVERRIDES and on top of them W2V_OVERRIDES_2, the dearer pause inside a word.
W2V_SET = 2
W2V_OVERRIDES = {
    # the mask: the model's own letters say where someone sings (the mix energy gate says where it is
    # loud); every plain lyrics reader takes it but the letter cost, which does worse on it
    "VOICED_SOURCE": "letters",
    "VOICED_READERS": "star+guide+pace+fill",
    "VAD.TH_LETTERS": 0.4,     # flat from 0.3 to 0.8
    "VAD.R": 10,
    "VAD.CLOSE": 50,
    "VAD.MIN_RUN": 0,
    # the costs that the model's one frame letters made too dear
    "AUTO.SKIP_C": 0.0,        # a step from letter to letter without a blank is free (flat from -0.5 to 0.5)
    "AUTO.GAP_G": 0.04,        # flat from 0.02 to 0.06
}
W2V_OVERRIDES_2 = {
    "VAD.CLOSE": 0,            # a silence between two lines is no singing, however short
    "AUTO.GAP_G_WORD": 0.15,   # flat from 0.08 to 0.3
}


def w2v_set_values(level):
    """The values of W2V_SET's level as one dict (False or 0: none)."""
    if level not in (0, 1, 2):
        raise ValueError(f"W2V_SET: no level {level!r}")
    return {**(W2V_OVERRIDES if level else {}), **(W2V_OVERRIDES_2 if level == 2 else {})}


def w2v_override_targets(overrides=None):
    """[(name, entry or None)] for every key of the set; raises KeyError on a key that names no
    constant or no entry, so a misspelt set fails before any audio work."""
    out = []
    for key in (W2V_OVERRIDES if overrides is None else overrides):
        name, _, entry = key.partition(".")
        if name not in globals() or not name.isupper():
            raise KeyError(f"W2V_OVERRIDES: {name!r} is no constant")
        if entry:
            table = globals()[name]
            if not isinstance(table, dict) or entry not in table:
                raise KeyError(f"W2V_OVERRIDES: {name} has no entry {entry!r}")
        out.append((name, entry or None))
    return out


def apply_w2v_overrides(overrides=None):
    """Set every value of the set (W2V_OVERRIDES unless given)."""
    overrides = W2V_OVERRIDES if overrides is None else overrides
    for (name, entry), value in zip(w2v_override_targets(overrides), overrides.values()):
        if entry is None:
            globals()[name] = value
        else:
            globals()[name][entry] = value


ANEG = -1e30              # the auto decoder's float64 "minus infinity"


class Infeasible(RuntimeError):
    pass


# --- the banded decoder

def graph(char_ids, star_id):
    n = len(char_ids)
    S = 2 * n + 1
    tok = np.zeros(S, dtype=np.int64)
    is_star = np.zeros(S, dtype=bool)
    is_letter = np.zeros(S, dtype=bool)
    skip = np.zeros(S, dtype=bool)
    for k, cid in enumerate(char_ids):
        s = 2 * k + 1
        tok[s] = cid
        is_star[s] = cid == star_id
        is_letter[s] = cid != star_id
        skip[s] = k > 0 and char_ids[k - 1] != cid
    inb = np.zeros(S, dtype=bool)
    for k in range(1, n):
        if char_ids[k - 1] != star_id and char_ids[k] != star_id:
            inb[2 * k] = True
    return S, tok, is_star, is_letter, skip, inb


def band_halfwidth(T, n_targets):
    """None when the exact decode of T frames x n_targets fits the budgets, else the band
    half-width in targets that does. Raises Infeasible when not even the narrowest band fits."""
    S = 2 * n_targets + 1
    bps = 2.0 if T < 65535 else 3.0                        # backpointer bytes per state, about
    budget_b = AUTO["BUDGET_MB"] * 1e6
    if T * S * bps <= budget_b and T * S <= AUTO["BUDGET_SF"]:
        return None
    w = min(budget_b / (T * bps), AUTO["BUDGET_SF"] / T)      # states
    hw = int(w // 4)                                       # half-width in targets
    if hw < AUTO["BAND_MIN"]:
        raise Infeasible(f"no band fits the budget ({T} frames x {S} states)")
    return hw


def make_band(center, hw, n_targets):
    """State band [lo, hi) per frame around a per-frame target index `center` (float, T values),
    hw targets either side, monotone. The centre is first clipped into the feasible corridor (target k
    can be live at frame t only when k <= t and n - 1 - k <= T - 1 - t), so a guide that runs ahead of
    or behind every possible path (lyrics packed against the audio) still gives a band that holds one."""
    S = 2 * n_targets + 1
    c = np.asarray(center, dtype=np.float64)
    tt = np.arange(len(c), dtype=np.float64)
    c = np.clip(c, n_targets - len(c) + tt, tt)
    c = np.maximum.accumulate(c)
    lo = np.clip(2 * np.floor(c - hw).astype(np.int64), 0, S)
    hi = np.clip(2 * np.ceil(c + hw).astype(np.int64) + 3, 0, S)
    return np.maximum.accumulate(lo), np.maximum.accumulate(hi)


def cells_of(T, n_targets, band):
    """State-frames (the time and backpointer measure) a decode of T frames x n_targets would visit,
    inside `band` (None: the exact decode), exactly as decode() bounds its frames."""
    S = 2 * n_targets + 1
    tt = np.arange(T)
    lo = np.maximum(0, 2 * (n_targets - T + tt) + 1)
    hi = np.minimum(S, 2 * tt + 2)
    if band is not None:
        lo = np.maximum(lo, band[0])
        hi = np.minimum(hi, band[1])
        hi = np.maximum(hi, np.minimum(lo + 1, S))
    return float(np.maximum(hi - lo, 0).sum())


def voiced_guide(voiced, n_targets):
    """Per frame, the target index the lyrics would reach if their targets were spread in
    proportion to the voiced frames (a guide for the band of a long song's first pass)."""
    v = np.asarray(voiced, dtype=np.float64)
    cv = np.cumsum(v) / max(1.0, v.sum()) if v.sum() > 0 else np.linspace(0, 1, len(v))
    return cv * (n_targets - 1)


def fast_share(spans, owners, pace):
    """Share of lines (>= 6 letters) whose span is under half the song's pace per letter."""
    first, last, cnt = {}, {}, {}
    for k, own in enumerate(owners):
        if own is None:
            continue
        li = own[0]
        first.setdefault(li, spans[k][0])
        last[li] = spans[k][1]
        cnt[li] = cnt.get(li, 0) + 1
    r = [(last[i] - first[i]) / cnt[i] < 0.5 * pace for i in cnt if cnt[i] >= 6]
    return float(np.mean(r)) if r else 0.0


def touches(spans, band, T, n_targets):
    """True when a banded path runs along its band's edge somewhere (the band may have cut it)."""
    S = 2 * n_targets + 1
    st = 2 * path_center(spans, T) + 1
    lo, hi = band
    return bool(np.any((lo > 0) & (st < lo + 4)) or np.any((hi < S) & (st > hi - 5)))


def path_center_mid(band, T):
    """The per-frame target index at the middle of a band (to widen it in place)."""
    return (band[0] + band[1]) / 4.0


def path_center(spans, T):
    """Per frame, the target index of a decoded path (blank frames between two targets: k + 0.5)."""
    p = np.zeros(T)
    for k, (a, b) in enumerate(spans):
        p[a:b] = k
        if k + 1 < len(spans):
            p[b:spans[k + 1][0]] = k + 0.5
    return p


def decode(lp, char_ids, star_id, voiced, letter_u=0.0, gap_k=0, gap_g=0.0, skip_c=0.0,
           star_v=0, star_a=0.0, star_cap=None, edge_bonus=0.0, lead_bonus=0.0, lb=0.0, empty_edge=False,
           band=None, letter_voiced=None):
    """lp [T, V] float64 (align_lyrics' doubly normalised emissions, '*' column included, read
    only); char_ids from build_targets (starting and ending with '*'). Returns one (start_f, end_f)
    span per target.
    gap_g: nats per frame, one number or one per in-line blank in order (word_gap_costs).
    band: optional (lo, hi) state arrays per frame (make_band) to decode inside; without it the
    decode is exact. letter_voiced: the mask the letter cost reads (None: `voiced`, which always
    feeds the '*' sub-states, LB and the bonuses). Raises Infeasible when there is no path."""
    T = lp.shape[0]
    n = len(char_ids)
    if n == 0:
        return []
    if char_ids[0] != star_id or char_ids[-1] != star_id:
        raise ValueError("targets must start and end with '*'")
    if T < n:
        raise Infeasible("fewer frames than targets")
    S, tok, is_star, is_letter, skip, inb = graph(char_ids, star_id)
    B_idx = np.nonzero(inb)[0]
    St_idx = np.nonzero(is_star)[0]
    L_idx = np.nonzero(is_letter)[0]
    nB, nS, nL = len(B_idx), len(St_idx), len(L_idx)

    v = voiced_bool(voiced, T)
    upen = unvoiced_letter_cost(v if letter_voiced is None else voiced_bool(letter_voiced, T), letter_u, np.float64)
    L_tok = tok[L_idx]
    eb = lp[:, 0]
    Cb = np.concatenate([[0.0], np.cumsum(eb)])            # Cb[t + 1] = sum of eb[0..t]
    es = lp[:, star_id]
    Cs = np.concatenate([[0.0], np.cumsum(es)])            # star emission, cumulative
    Cv = np.concatenate([[0.0], np.cumsum(v.astype(np.float64))])
    Cst = np.stack([Cs, Cs + lead_bonus * Cv, Cs + edge_bonus * Cv])   # inner, leading, trailing

    # in-line blanks: entries of the last K frames are fresh (free), older ones long (gap_g/frame);
    # sliding max of the fresh entries by blocks of K (van Herk / Gil-Werman)
    K = int(max(1, gap_k)) if np.any(np.asarray(gap_g) > 0) else 1
    gap_each = np.ndim(gap_g) > 0
    Hcur = np.full((nB, K), ANEG)
    Hprev = np.full((nB, K), ANEG)
    sufV = np.full((nB, K + 1), ANEG)
    sufA = np.zeros((nB, K + 1), dtype=np.int64)
    preV = np.full(nB, ANEG)
    preA = np.zeros(nB, dtype=np.int64)
    arK = np.arange(K)
    Lval = np.full(nB, ANEG)
    Lent = np.zeros(nB, dtype=np.int64)
    Bval_all = np.full(nB, ANEG)
    wr_cur = [nB, 0]                                       # Hcur rows written in this block
    wr_prev = [nB, 0]                                      # Hprev rows (written in the last block)

    # '*': sub-state = voiced frames swallowed so far (0..V, the top one merged and paying star_a
    # per voiced frame). Stored values exclude the cumulative star emission (Cst: plus the bonus
    # for the edge kinds), so a sub-state carries the entry score and moves only on voiced frames.
    V = int(max(0, star_v)) if star_a > 0 else 0
    M = V + 1
    if M == 2:
        M = 3                                              # keep a distinct count-1 sub-state
    top_rate = star_a if star_a > 0 else 0.0
    # the cap: a '*' may instead pay star_a x C once, at entry, into a free sub-state (column M);
    # the Viterbi max over both gives exactly star_a x clip(count - V, 0, C)
    use_sat = star_cap is not None and star_a > 0 and M > 1
    sat_cost = star_a * int(max(0, star_cap)) if use_sat else 0.0
    is_edge = np.zeros(nS, dtype=bool)
    kind = np.zeros(nS, dtype=np.int64)
    if nS:
        is_edge[0] = True
        is_edge[-1] = True
        kind[-1] = 2
        kind[0] = 1
        if empty_edge:
            # a '*' next to another '*' stands beside a line with no alignable letters ("...", a
            # symbol line): the lyrics mark unlisted audio there, so it is priced like an edge
            ks = (St_idx - 1) // 2
            nb = np.zeros(nS, dtype=bool)
            nb[:-1] |= np.diff(ks) == 1
            nb[1:] |= np.diff(ks) == 1
            inner = nb & ~is_edge
            is_edge[inner] = True
            kind[inner] = 2
    lbv = np.where(is_edge, 0.0, lb)
    trv = np.where(is_edge, 0.0, top_rate)                # the edge '*' pay no voiced cost
    satc = np.where(is_edge, 0.0, sat_cost)
    use_lb = lb > 0
    Z1 = np.full((nS, M + 1), ANEG)                         # seen an unvoiced frame (or lb off)
    Z1E = np.zeros((nS, M + 1), dtype=np.int64)            # (column M: the capped sub-state)
    if use_lb:
        Z0 = np.full((nS, M + 1), ANEG)                     # every frame so far voiced
        Z0E = np.zeros((nS, M + 1), dtype=np.int64)
    Sval_all = np.full(nS, ANEG)

    # bands
    odt = np.uint16 if T < 65535 else np.uint32
    tt = np.arange(T)
    lo_t = np.maximum(0, 2 * (n - T + tt) + 1)
    hi_t = np.minimum(S, 2 * tt + 2)
    if band is not None:
        lo_t = np.maximum(lo_t, band[0])
        hi_t = np.minimum(hi_t, band[1])
        hi_t = np.maximum(hi_t, np.minimum(lo_t + 1, S))
    aL = np.searchsorted(L_idx, lo_t); bL = np.searchsorted(L_idx, hi_t)
    aB = np.searchsorted(B_idx, lo_t); bB = np.searchsorted(B_idx, hi_t)
    aS = np.searchsorted(St_idx, lo_t); bS = np.searchsorted(St_idx, hi_t)
    oL = np.concatenate([[0], np.cumsum(bL - aL)])
    oB = np.concatenate([[0], np.cumsum(bB - aB)])
    oS = np.concatenate([[0], np.cumsum(bS - aS)])
    capL, capB, capS = int(oL[-1]), int(oB[-1]), int(oS[-1])
    bpL = np.zeros(capL, dtype=np.uint8)
    offB = np.zeros(capB, dtype=odt)
    offS = np.zeros(capS, dtype=odt)

    Lm2 = L_idx - 2
    Bm1 = B_idx - 1
    prev_is_letter = np.zeros(nL, dtype=bool)
    prev_is_letter[:] = is_letter[np.maximum(Lm2, 0)] & (Lm2 >= 0)
    skipmask = np.where(skip[L_idx], np.where(prev_is_letter, -skip_c, 0.0), ANEG)
    delta = np.full(S, ANEG)
    prev_lo = 0

    for t in range(T):
        a_l, b_l, a_b, b_b, a_s, b_s = aL[t], bL[t], aB[t], bB[t], aS[t], bS[t]
        lo = lo_t[t]
        if lo > prev_lo:
            delta[prev_lo:lo] = ANEG
            prev_lo = lo

        # ---- letters
        Li = L_idx[a_l:b_l]
        if t == 0:
            newL = np.full(b_l - a_l, ANEG)
            argL = np.zeros(b_l - a_l, dtype=np.uint8)
        else:
            a0 = delta[Li]
            a1 = delta[Li - 1]
            a2 = delta[Li - 2] + skipmask[a_l:b_l]
            argL = (a1 > a0).astype(np.uint8)
            newL = np.maximum(a0, a1)
            m2 = a2 > newL
            argL[m2] = 2
            np.maximum(newL, a2, out=newL)
        eL = lp[t, L_tok[a_l:b_l]] - upen[t]
        newL += eL
        bpL[oL[t]:oL[t + 1]] = argL

        # ---- stars
        if b_s > a_s:
            sl = slice(a_s, b_s)
            si = St_idx[sl]
            if t == 0:
                entry = np.where(si == 1, 0.0, ANEG)
            else:
                entry = np.where(si >= 3, delta[np.maximum(si - 2, 0)], ANEG)
            base = Cst[kind[sl], t]                           # stored = actual - cum emission
            ent = entry - base
            if M == 1:
                if use_lb and v[t]:
                    tk = ent > Z0[sl][:, 0]
                    Z0[sl, 0] = np.where(tk, ent, Z0[sl][:, 0])
                    Z0E[sl, 0] = np.where(tk, t, Z0E[sl][:, 0])
                else:
                    if use_lb:
                        Y, YE = Z0[sl], Z0E[sl]
                        tk = Y[:, 0] > Z1[sl][:, 0]
                        Z1[sl, 0] = np.where(tk, Y[:, 0], Z1[sl][:, 0])
                        Z1E[sl, 0] = np.where(tk, YE[:, 0], Z1E[sl][:, 0])
                        Z0[sl] = ANEG
                    tk = ent > Z1[sl][:, 0]
                    Z1[sl, 0] = np.where(tk, ent, Z1[sl][:, 0])
                    Z1E[sl, 0] = np.where(tk, t, Z1E[sl][:, 0])
            elif v[t]:
                if use_lb:
                    groups = ((Z1, Z1E), (Z0, Z0E))
                else:
                    groups = ((Z1, Z1E),)
                for gi, (ZZ, ZZE) in enumerate(groups):
                    Zs, ZEs = ZZ[sl], ZZE[sl]
                    tr = trv[sl]
                    topv = np.maximum(Zs[:, M - 2], Zs[:, M - 1] - tr)
                    topE = np.where(Zs[:, M - 2] >= Zs[:, M - 1] - tr, ZEs[:, M - 2], ZEs[:, M - 1])
                    Zs[:, 2:M - 1] = Zs[:, 1:M - 2].copy()
                    ZEs[:, 2:M - 1] = ZEs[:, 1:M - 2].copy()
                    Zs[:, M - 1] = topv
                    ZEs[:, M - 1] = topE
                    if use_lb and gi == 0:
                        Zs[:, 1] = Zs[:, 0]
                        ZEs[:, 1] = ZEs[:, 0]
                    else:
                        tk = ent > Zs[:, 0]
                        Zs[:, 1] = np.where(tk, ent, Zs[:, 0])
                        ZEs[:, 1] = np.where(tk, t, ZEs[:, 0])
                    Zs[:, 0] = ANEG
                    if use_sat and not (use_lb and gi == 0):
                        es_ = ent - satc[sl]
                        tk = es_ > Zs[:, M]
                        Zs[:, M] = np.where(tk, es_, Zs[:, M])
                        ZEs[:, M] = np.where(tk, t, ZEs[:, M])
                    ZZ[sl] = Zs
                    ZZE[sl] = ZEs
            else:
                Zs, ZEs = Z1[sl], Z1E[sl]
                if use_lb:
                    Y, YE = Z0[sl], Z0E[sl]
                    tk = Y > Zs
                    Zs = np.where(tk, Y, Zs)
                    ZEs = np.where(tk, YE, ZEs)
                    Z0[sl] = ANEG
                tk = ent > Zs[:, 0]
                Zs[:, 0] = np.where(tk, ent, Zs[:, 0])
                ZEs[:, 0] = np.where(tk, t, ZEs[:, 0])
                if use_sat:
                    es_ = ent - satc[sl]
                    tk = es_ > Zs[:, M]
                    Zs[:, M] = np.where(tk, es_, Zs[:, M])
                    ZEs[:, M] = np.where(tk, t, ZEs[:, M])
                Z1[sl] = Zs
                Z1E[sl] = ZEs
            Zs, ZEs = Z1[sl], Z1E[sl]
            W1 = Zs
            zb = W1.argmax(axis=1)
            rr = np.arange(b_s - a_s)
            sv = W1[rr, zb]
            se = ZEs[rr, zb]
            if use_lb:
                W0 = Z0[sl] - lbv[sl][:, None]
                zb0 = W0.argmax(axis=1)
                sv0 = W0[rr, zb0]
                t0 = sv0 > sv
                sv = np.where(t0, sv0, sv)
                se = np.where(t0, Z0E[sl][rr, zb0], se)
            sval = sv + Cst[kind[sl], t + 1]
            sval = np.where(sval < ANEG / 2, ANEG, sval)
            Sval_all[sl] = sval
            offS[oS[t]:oS[t + 1]] = t - se

        # ---- in-line blanks
        if nB and b_b > a_b:
            pos = t % K
            if pos == 0 and t > 0:
                Hprev, Hcur = Hcur, Hprev
                wr_prev, wr_cur = wr_cur, wr_prev
                if wr_cur[1] > wr_cur[0]:
                    Hcur[wr_cur[0]:wr_cur[1]] = ANEG
                wr_cur = [nB, 0]
                r0 = a_b
                r1 = min(nB, int(np.searchsorted(B_idx, min(S, hi_t[t] + 2 * K + 2))))
                r0 = min(r0, r1)
                if r1 > r0:
                    rev = Hprev[r0:r1, ::-1]
                    cm = np.maximum.accumulate(rev, axis=1)
                    idx = np.maximum.accumulate(np.where(rev == cm, arK[None, :], 0), axis=1)
                    sufV[r0:r1, :K] = cm[:, ::-1]
                    sufA[r0:r1, :K] = (K - 1 - idx)[:, ::-1] + (t - K)
                preV[:] = ANEG
            sl = slice(a_b, b_b)
            if t > 0:
                old = Hprev[sl, pos] + Cb[t]
                lv = Lval[sl]
                takeL = old > lv
                lv = np.maximum(lv, old)
                Lent[sl] = np.where(takeL, t - K, Lent[sl])
                Lval[sl] = lv + eb[t] - (gap_g[sl] if gap_each else gap_g)
                new = delta[Bm1[sl]] - Cb[t]
            else:
                Lval[sl] = Lval[sl] + eb[t]
                new = np.full(b_b - a_b, ANEG)
            Hcur[sl, pos] = new
            wr_cur = [min(wr_cur[0], a_b), max(wr_cur[1], b_b)]
            pv = preV[sl]
            takeP = new > pv
            preV[sl] = np.maximum(pv, new)
            preA[sl] = np.where(takeP, t, preA[sl])
            svv = sufV[sl, pos + 1]
            useS = svv > preV[sl]
            fres = np.where(useS, svv, preV[sl]) + Cb[t + 1]
            freA = np.where(useS, sufA[sl, pos + 1], preA[sl])
            lv = Lval[sl]
            useL = lv > fres
            bval = np.where(useL, lv, fres)
            bval = np.where(bval < ANEG / 2, ANEG, bval)
            Bval_all[sl] = bval
            offB[oB[t]:oB[t + 1]] = t - np.where(useL, Lent[sl], freA)

        # ---- commit
        delta[Li] = np.where(newL < ANEG / 2, ANEG, newL)
        if b_s > a_s:
            delta[St_idx[a_s:b_s]] = Sval_all[a_s:b_s]
        if nB and b_b > a_b:
            delta[B_idx[a_b:b_b]] = Bval_all[a_b:b_b]

    s = S - 2
    if delta[s] <= ANEG / 2:
        raise Infeasible("no path")
    Lpos = np.full(S, -1)
    Lpos[L_idx] = np.arange(nL)
    Spos = np.full(S, -1)
    Spos[St_idx] = np.arange(nS)
    Bpos = np.full(S, -1)
    Bpos[B_idx] = np.arange(nB)
    starts = np.full(n, -1, dtype=np.int64)
    ends = np.full(n, -1, dtype=np.int64)
    t = T - 1
    while t >= 0:
        if is_star[s]:
            j = Spos[s]
            tau = t - int(offS[oS[t] + j - aS[t]])
            k = (s - 1) // 2
            starts[k], ends[k] = tau, t + 1
            t, s = tau - 1, s - 2
        elif inb[s]:
            j = Bpos[s]
            tau = t - int(offB[oB[t] + j - aB[t]])
            t, s = tau - 1, s - 1
        else:
            j = Lpos[s]
            k = (s - 1) // 2
            if ends[k] < 0:
                ends[k] = t + 1
            starts[k] = t
            a = int(bpL[oL[t] + j - aL[t]])
            t, s = t - 1, s - a
    if (starts < 0).any() or s != -1:
        raise Infeasible("backtrace did not reach the first target")
    return [(int(a), int(b)) for a, b in zip(starts, ends)]


# --- the same decode, target by target
#
# decode() steps through the frames and pays the cost of dozens of numpy calls on each of them.
# decode_lean() finds the same path the other way round: target by target, each step one operation
# over all frames at once (a few calls per target, and a song has far fewer targets than frames).
# Within one target the best path into frame t is a maximum over the frames it may have been entered
# at, and every cost of the graph is a sum of cumulative sums plus a term that depends on the time
# since the entry, so with values kept relative to those sums
#   a letter        is a running maximum over its entries,
#   an in-line blank is the larger of a sliding maximum over the last K entries (free) and a running
#                   maximum over the older ones on a ramp of gap_g per frame,
#   a '*'           is the same over VOICED frames, with the cap as a second running maximum and the
#                   line break cost LB on entries since the last unvoiced frame.
#
# WHY THE SPANS ARE EQUAL. The sums are added in another order than in decode(), so values differ in
# their last bits, and decode() settles exact ties by its own order. So nothing is taken on trust:
# walking back, every choice on the path (where the target was entered, and from which state) must
# beat every other choice by more than the rounding of both decoders together can move it (`eps`,
# bounded from the song's own sums, about 1e-6 nats). Then decode() made the same choice. When one
# choice on the path is closer than that, _decode_by_target raises Unsure and decode() does the work.

class Unsure(Exception):
    pass


def decode_lean(lp, char_ids, star_id, voiced, **kw):
    """decode's spans (same arguments, same Infeasible), or None when they are not certain to be
    decode's to the frame: a choice too close to call, or this way failed (no torch, no memory, which
    torch reports as a RuntimeError). Any failure is decode's to answer: from here it would cost the
    song its alignment (align_auto's even layout)."""
    try:
        return _decode_by_target(lp, char_ids, star_id, voiced, **kw)
    except Infeasible:
        raise
    except Exception:
        return None


def _decode_by_target(lp, char_ids, star_id, voiced, letter_u=0.0, gap_k=0, gap_g=0.0, skip_c=0.0,
                      star_v=0, star_a=0.0, star_cap=None, edge_bonus=0.0, lead_bonus=0.0, lb=0.0, empty_edge=False,
                      band=None, letter_voiced=None):
    import torch                                           # its running maximum is three times numpy's speed
    T, n = lp.shape[0], len(char_ids)
    if n == 0:
        return []
    if char_ids[0] != star_id or char_ids[-1] != star_id:
        raise ValueError("targets must start and end with '*'")
    if T < n:
        raise Infeasible("fewer frames than targets")
    INF, S, tt = np.inf, 2 * n + 1, np.arange(T)
    star = np.asarray(char_ids) == star_id
    v = voiced_bool(voiced, T)
    upen = unvoiced_letter_cost(v if letter_voiced is None else voiced_bool(letter_voiced, T), letter_u, np.float64)

    # the constants, as decode reads them
    K = int(max(1, gap_k)) if np.any(np.asarray(gap_g) > 0) else 1
    V = int(max(0, star_v)) if star_a > 0 else 0
    free = 2 if V == 1 else V                              # voiced frames a '*' swallows for nothing
    priced = star_a > 0 and free > 0
    capped = priced and star_cap is not None
    cap = star_a * int(max(0, star_cap)) if capped else 0.0
    edge = np.zeros(n, dtype=bool)
    kind = np.zeros(n, dtype=np.int64)                     # inner, leading, trailing
    edge[0] = edge[-1] = True
    kind[-1] = 2
    kind[0] = 1
    if empty_edge:
        near = np.zeros(n, dtype=bool)
        near[1:] |= star[1:] & star[:-1]
        near[:-1] |= star[1:] & star[:-1]
        near &= ~edge
        edge |= near
        kind[near] = 2
    gap = [None] * n                                       # gap_g of the blank before a letter
    blanks = [k for k in range(1, n) if not (star[k] or star[k - 1])]
    for j, k in enumerate(blanks):
        gap[k] = float(gap_g[j] if np.ndim(gap_g) > 0 else gap_g)

    # cumulative sums. Every value below is relative to Cb, the blank's; D[t] turns such a value into
    # one relative to the target's own emissions (entering at t), and back (leaving before t)
    def total(x):
        return np.concatenate([[0.0], np.cumsum(x)])

    Cb, Cs, Cv = total(lp[:, 0]), total(lp[:, star_id]), total(v.astype(np.float64))
    Cu = total(np.broadcast_to(upen, (T,)))
    D_star = [Cb - Cs, Cb - (Cs + lead_bonus * Cv), Cb - (Cs + edge_bonus * Cv)]
    D_letter = {}
    letter_max = letter_up = 0.0
    for c in set(char_ids) - {star_id}:
        C = total(lp[:, c])
        letter_max = float(np.maximum(letter_max, np.abs(C).max()))     # np.maximum keeps a NaN, max() drops it
        letter_up = max(letter_up, float(lp[:, c].max()))
        D_letter[c] = Cb - (C - Cu)
    # the largest sums of blanks, of '*' and of one letter, and the most a path can gain on its way
    of_blank = float(np.abs(Cb).max())
    of_star = float(np.abs(Cs).max() + (abs(lead_bonus) + abs(edge_bonus)) * Cv[-1])
    of_letter = letter_max + float(np.abs(Cu).max())
    gains = T * (letter_up + max(0.0, -skip_c)) + float((abs(lead_bonus) + abs(edge_bonus)) * Cv[-1])
    gains += float(np.maximum(lp[:, [0, star_id]], 0.0).sum())   # 0 for log probabilities
    if not np.isfinite(of_blank + of_star + of_letter + gains):
        raise Unsure("emissions")

    # the frames [first, last) in which each target, and the blank before it, is inside the band
    lo = np.maximum(0, 2 * (n - T + tt) + 1)
    hi = np.minimum(S, 2 * tt + 2)
    if band is not None:
        lo = np.maximum(lo, band[0])
        hi = np.minimum(hi, band[1])
        hi = np.maximum(hi, np.minimum(lo + 1, S))
        if np.any(np.diff(lo) < 0) or np.any(np.diff(hi) < 0):
            raise Unsure("band")
    states = 2 * np.arange(n)
    a, b = (np.searchsorted(e, states + 1, side="right").tolist() for e in (hi, lo))
    ba, bb = (np.searchsorted(e, states, side="right").tolist() for e in (hi, lo))

    # work rows over the frames with P cells of minus infinity in front, for windows that begin before 0
    P = K + 1

    def row():
        r = np.full(P + T + 2, -INF)
        return r, torch.from_numpy(r)

    (x, tx), (w1, _), (w2, _), (z, tz), (older, t_older), (m, tm), (A, tA), (M, tM) = (row() for _ in range(8))
    where = torch.empty(P + T + 2, dtype=torch.int64)      # cummax insists on giving the places too

    def running_max(src, dst, i, j):
        torch.cummax(src[P + i:P + j], 0, out=(dst[P + i:P + j], where[P + i:P + j]))

    doublings, width = [], 1
    while 2 * width <= K:
        doublings.append(width)
        width *= 2
    if K > width:
        doublings.append(K - width)                        # two overlapping windows make the last one
    ramps = {g: g * np.arange(T + 2, dtype=np.float64) for g in {gap[k] for k in blanks} if g > 0}

    # inner '*': the oldest entry that is still free at each frame, and the last unvoiced frame
    simple = not priced or (capped and cap == 0)           # no voiced cost, or one that is never dearer than 0
    quiet = np.maximum.accumulate(np.where(v, -1, tt))
    if not simple:
        oldest = np.searchsorted(Cv[:T], Cv[1:] - free, side="left")

        def windows(at, i, j):
            """The maxima of entries[i..j] at the frames `at`, by window length: {level: (at, end of the
            first half, end of the second)}, the halves 2 ** level long and overlapping."""
            ok = j >= i
            at, i, j = at[ok], i[ok], j[ok]
            level = np.frexp((j - i + 1).astype(np.float64))[1] - 1
            return {int(q): (at[level == q], i[level == q] + (1 << int(q)) - 1, j[level == q]) for q in np.unique(level)}

        to_now = windows(tt, oldest, tt)
        to_quiet = windows(tt[v], oldest[v], quiet[v]) if lb > 0 else {}

    def inner_star(e):
        """Best value per frame of an inner '*' whose entries are e [T]."""
        best = torch.cummax(torch.from_numpy(e), 0)[0].numpy()
        if lb > 0:
            before = np.where(quiet >= 0, best[quiet], -INF)     # entries up to the last unvoiced frame
        if not simple:
            now, then, half = np.full(T, -INF), np.full(T, -INF), e
            for q in range(max([*to_now, *to_quiet]) + 1):
                if q:
                    s = 1 << (q - 1)
                    half = np.concatenate([half[:s], np.maximum(half[s:], half[:-s])])
                for plan, out in ((to_now, now), (to_quiet, then)):
                    if q in plan:
                        at, i, j = plan[q]
                        out[at] = np.maximum(half[i], half[j])
            paid = np.concatenate([[-INF], torch.cummax(torch.from_numpy(e + star_a * Cv[:T]), 0)[0].numpy()])
            price = star_a * (Cv[1:] - free)
            np.maximum(now, paid[oldest] - price, out=now)
            if capped:
                np.maximum(now, best - cap, out=now)
            if lb > 0:
                np.maximum(then, paid[np.minimum(oldest, quiet + 1)] - price, out=then)
                if capped:
                    np.maximum(then, before - cap, out=then)
                before = then
            best = now
        return np.where(v, np.maximum(before, best - lb), best) if lb > 0 else best

    # ---- forward. X keeps what every target is entered with: X[at[k] + t] = the value of target k - 1
    # after frame t - 1, relative to Cb, for t in [a[k - 1] + 1, b[k - 1])
    at, cells = [0] * (n + 1), 0
    for k in range(1, n):
        at[k] = cells - (a[k - 1] + 1)
        cells += max(0, b[k - 1] - a[k - 1] - 1)
    X = np.empty(cells)
    clean = 0                                              # x, w1 and w2 hold minus infinity before this frame
    for k in range(n):
        ak, bk = a[k], b[k]
        if bk <= ak:
            raise Infeasible("no path")
        u = a[k - 1] + 1 if k else 0                       # the first frame an entry can come at
        f = max(ak, u)
        A[P + ak:P + f] = -INF
        if star[k]:
            D = D_star[kind[k]]
            if k == 0:
                M[P + ak:P + bk] = 0.0 if ak == 0 else -INF      # entered at frame 0 or never
            elif edge[k] or (simple and lb <= 0):
                np.add(x[P + f:P + bk], D[f:bk], out=A[P + f:P + bk])
                running_max(tA, tM, ak, bk)
            else:
                e = np.full(T, -INF)
                np.add(x[P + f:P + bk], D[f:bk], out=e[f:bk])
                M[P + ak:P + bk] = inner_star(e)[ak:bk]
        else:
            D = D_letter[char_ids[k]]
            if star[k - 1]:
                np.add(x[P + f:P + bk], D[f:bk], out=A[P + f:P + bk])
            else:
                src, t_src = x, tx
                if ba[k] > u:                              # the band reaches the blank later than its letter
                    src = x.copy()
                    src[:P + ba[k]] = -INF
                    t_src = torch.from_numpy(src)
                g = gap[k]
                if g <= 0:
                    running_max(t_src, tm, u, bk)
                else:
                    y, spare = src, (w1, w2)
                    for s in doublings:
                        np.maximum(y[P + u:P + bk], y[P + u - s:P + bk - s], out=spare[0][P + u:P + bk])
                        y, spare = spare[0], spare[::-1]
                    np.add(src[P + u:P + bk], ramps[g][u:bk], out=z[P + u:P + bk])
                    running_max(tz, t_older, u, bk)
                    h = min(u + K, bk)
                    m[P + u:P + h] = y[P + u:P + h]
                    np.subtract(older[P + h - K:P + bk - K], ramps[g][h - K + 1:bk - K + 1], out=m[P + h:P + bk])
                    np.maximum(y[P + h:P + bk], m[P + h:P + bk], out=m[P + h:P + bk])
                m[P + u - 1] = -INF
                if bb[k] < bk:
                    m[P + max(u, bb[k] - 1):P + bk] = -INF       # the band leaves the blank before its letter
                into = A[P + f:P + bk]
                if char_ids[k - 1] == char_ids[k]:         # two equal letters: only through the blank
                    np.add(m[P + f - 1:P + bk - 1], D[f:bk], out=into)
                else:
                    direct = x[P + f:P + bk]
                    if skip_c != 0:
                        direct = np.subtract(direct, skip_c, out=into)
                    np.maximum(m[P + f - 1:P + bk - 1], direct, out=into)
                    np.add(into, D[f:bk], out=into)
            running_max(tA, tM, ak, bk)
        if k < n - 1:
            out = X[at[k + 1] + ak + 1:at[k + 1] + bk]
            np.subtract(M[P + ak:P + bk - 1], D[ak + 1:bk], out=out)
            for r in (x, w1, w2):
                r[P + clean:P + ak + 1] = -INF
            clean = ak + 1
            x[P + ak + 1:P + bk] = out
    final = float(M[P + T - 1]) if b[-1] >= T else -INF
    if final == -INF:
        raise Infeasible("no path")
    D_end = float(Cb[T] - D_star[kind[-1]][T])             # what decode's own last value has on top of `final`

    # ---- back, with proof. How far rounding can move a value, in units of 2^-53, each operation being off
    # by at most its result. `height`: no value on a path worth looking at is larger, since from any point
    # on it can only fall to `final`, but for the gains. decode adds twice a frame at most, once to a '*'
    # it charges for, and a sum's own additions count once per frame; then 4 operations per blank, 8 per
    # '*'. This function: the sums' additions once per frame, and per target 3 on the letter's sum and 4
    # for its D, 8 with the ramps. Two values are compared, each off in both, and half as much again
    height = abs(final + D_end) + gains
    slope = T * float(np.max(np.abs(gap_g), initial=0.0)) + float(Cv[-1]) * abs(star_a) + cap + abs(lb) + abs(skip_c)
    theirs = T * (4 * height + float(np.abs(lp).max()) + abs(letter_u) + of_blank + 2 * of_star) + n * (8 * height + 4 * of_blank + 8 * of_star)
    mine = T * (of_letter + of_blank + of_star) + (n + 2) * (7 * (height + of_letter) + 12 * (height + of_blank + of_star + slope))
    eps = 1.5 * 2 * (theirs + mine) * 2.0 ** -53

    def clear_best(s):
        """(place, value) of the largest entry of s; Unsure when another is as large but for eps."""
        i = int(s.argmax())
        best = s[i]
        if best == -INF or (i and s[:i].max() >= best - eps) or (i + 1 < len(s) and s[i + 1:].max() >= best - eps):
            raise Unsure("tie")
        return i, float(best)

    # what a blank costs by its length, laid out so that a slice of it ends at length 1
    fades = {g: g * np.maximum(0.0, np.arange(T, 0, -1) - K) for g in ramps}
    spans = [None] * n
    runs = {}                                              # {first target of a run of '*': (last, entered, left)}
    t = T - 1
    for k in range(n - 1, 0, -1):
        if runs and k >= min(runs):
            continue
        if not a[k] <= t < b[k]:
            raise Unsure("range")
        if star[k] and star[k - 1]:
            # two or more '*' in a row (a line without letters between them): which of them holds a frame
            # makes no difference to the sums, so only decode's rounding can say (see _split_runs)
            j = k
            while j and star[j - 1]:
                j -= 1
            if not (edge[j:k + 1].all() or (not priced and lb <= 0)) or (edge_bonus != 0 and np.any(kind[max(j, 1):k + 1] != kind[k])):
                raise Unsure("run")
            f = 0
            if j:
                u, e = a[j - 1] + 1, b[j - 1]
                f, h = max(a[j], u), min(t + 1 - (k - j), e)
                if h <= f:
                    raise Unsure("range")
                f += clear_best(X[at[j] + f:at[j] + h] + D_star[kind[j]][f:h])[0]
            runs[j] = (k, f, t)
            t = f - 1
            continue
        u, e = a[k - 1] + 1, b[k - 1]                      # entries come at frames [u, e)
        came = X[at[k] + u:at[k] + e]
        if star[k]:
            f, h = max(a[k], u), min(t + 1, e)
            if h <= f:
                raise Unsure("range")
            s = came[f - u:h - u] + D_star[kind[k]][f:h]
            if not edge[k]:
                if priced:
                    c = star_a * np.maximum(0.0, Cv[t + 1] - Cv[f:h] - free)
                    s -= np.minimum(c, cap) if capped else c
                if lb > 0:
                    s[max(0, int(quiet[t]) + 1 - f):] -= lb
            tau = f + clear_best(s)[0]
            spans[k] = (tau, t + 1)
            t = tau - 1
            continue
        # a letter: its value rose for the last time when it was entered
        D, after = D_letter[char_ids[k]], at[k + 1] + 1
        value = X[after + t] + D[t + 1]
        reach = 32
        while True:
            f = max(a[k], t - reach)
            lower = np.nonzero(X[after + f:after + t] + D[f + 1:t + 1] < value - eps)[0]
            if len(lower) or f == a[k]:
                break
            reach *= 4
        tau = f + int(lower[-1]) + 1 if len(lower) else f
        # from the letter or '*' before it, or from the blank between, entered at frame `blank`
        jump = 0.0 if star[k - 1] else INF if char_ids[k - 1] == char_ids[k] else skip_c

        def entry(j):
            """Entering at frame j: (straight, through the blank, the blanks' values by their first frame,
            that of the first of them)."""
            straight = came[j - u] - jump if u <= j < e else -INF
            f, h = max(u, ba[k]), min(j, e)
            if star[k - 1] or j >= bb[k] or h <= f:
                return straight, -INF, None, f
            s = came[f - u:h - u]
            if gap[k] > 0:
                s = s - fades[gap[k]][T - j + f:T - j + h]
            return straight, float(s.max()), s, f

        direct, through, s, blank = entry(tau)
        if abs(max(through, direct) + D[tau] - value) > eps or abs(through - direct) <= eps:
            raise Unsure("tie")
        if t > tau:
            # and no later entry comes near. An upper bound of them all settles nearly every letter (old
            # blanks at the cost they had at tau, blanks entered since then for nothing), else each is asked
            bound = np.full(t - tau, through)
            f, h = max(tau, u), min(t + 1, e)
            if h > f:
                if jump < INF and h > tau + 1 and tau + 1 >= u:
                    np.maximum(bound[:h - tau - 1], came[tau + 1 - u:h - u] - jump, out=bound[:h - tau - 1])
                if not star[k - 1]:
                    new = np.full(t - tau, -INF)
                    fresh = came[f - u:min(h, t) - u]
                    new[f - tau:f - tau + len(fresh)] = fresh
                    np.maximum(bound, np.maximum.accumulate(new), out=bound)
            close = np.nonzero(bound + D[tau + 1:t + 1] >= value - eps)[0] + tau + 1
            if any(max(entry(int(j))[:2]) + D[j] >= value - eps for j in close):
                raise Unsure("tie")
        spans[k] = (tau, t + 1)
        if direct > through:
            t = tau - 1
        else:
            t = blank + clear_best(s)[0] - 1
    if 0 not in runs:
        if not a[0] <= t < b[0]:
            raise Unsure("range")
        spans[0] = (0, t + 1)
    if runs:
        value = _split_runs(spans, runs, lp, char_ids, star, a, b, v, upen, K, gap, skip_c, star_a if priced else 0.0, free,
                            cap if capped else None, lb, edge, [(Cs, Cs + lead_bonus * Cv, Cs + edge_bonus * Cv)[i] for i in kind], Cb, Cv, quiet)
        if abs(value - final - D_end) > eps:
            raise Unsure("value")
    return spans


def _split_runs(spans, runs, lp, char_ids, star, a, b, v, upen, K, gap, skip_c, star_a, free, cap, lb, edge, sums, Cb, Cv, quiet):
    """Fills in the spans of runs of '*' ({first target: (last, frame entered, last frame)}), given all the
    others. Every split of a run costs the same, so decode's own rounding chose one: the numbers it held
    along the path are made again here, operation by operation, and its choice among equal numbers is
    repeated. sums: per target the cumulative star emission it is priced by. Returns the path's value."""
    value, k, n = 0.0, 0, len(spans)
    while k < n:
        C = sums[k]
        if k in runs:
            last, first, t = runs[k]
            held, since, entries = C[first + 1:b[k] + 1] + ((value if k else 0.0) - C[first]), first, []
            for j in range(k + 1, last + 1):               # held[i]: the value of the '*' before after frame since + i
                C = sums[j]
                f, h = max(a[j], since + 1), min(b[j - 1], t + 1)
                if h <= f:
                    raise Unsure("run")
                e = held[f - 1 - since:h - 1 - since] - C[f:h]
                entries.append((f, e))
                best = np.maximum.accumulate(e)
                best = np.concatenate([best, np.full(max(0, min(b[j], t + 1) - h), best[-1])])
                held, since = best + C[f + 1:f + 1 + len(best)], f
            if t - since >= len(held):
                raise Unsure("run")
            value = float(held[t - since])
            for j in range(last, k, -1):
                f, e = entries.pop()
                e = e[:max(0, t + 1 - f)]
                if len(e) == 0:
                    raise Unsure("run")
                equal = (f + np.nonzero(e == e.max())[0]).tolist()
                tau = equal[0] if len(equal) == 1 else _first_of_equals(equal, t, v, Cv, star_a > 0, free, lb > 0, int(quiet[t]))
                spans[j] = (tau, t + 1)
                t = tau - 1
            if t < first:
                raise Unsure("run")
            spans[k] = (first, t + 1)
            k = last + 1
            continue
        f, h = spans[k]
        if star[k]:
            entry = kept = float((value if k else 0.0) - C[f])
            sung = int(Cv[h] - Cv[f])
            if star_a > 0 and not edge[k]:
                for _ in range(sung - free):
                    kept -= star_a
                if cap is not None:
                    kept = max(kept, entry - cap)
            if lb > 0 and not edge[k] and sung == h - f:
                kept -= lb
            value = float(kept + C[h])
        else:
            blank = spans[k - 1][1]
            if blank == f:
                value += 0.0 if star[k - 1] else -skip_c
            else:
                value = float(value - Cb[blank])
                if f - blank <= K:
                    value = float(value + Cb[f])
                else:
                    value = float(value + Cb[blank + K])
                    for x in lp[blank + K:f, 0].tolist():
                        value = value + x - gap[k]
            for x in (lp[f:h, char_ids[k]] - upen[f:h]).tolist():
                value += x
        k += 1
    return value


def _first_of_equals(equal, t, v, Cv, counted, free, split, quiet):
    """Which of the entries `equal` (frames, of one value to the bit, nothing larger before frame t)
    decode reports for a '*' at frame t. counted: it keeps them by the voiced frames since (a column
    each, the last one for `free` or more); split: entries since the last unvoiced frame are apart (LB)."""
    if not counted:
        if split:
            raise Unsure("run")
        return equal[0]
    at, cols, top = set(equal), ({}, {}), [None, None]     # {voiced frames before the entry: entry}, and the last column
    for j in range(equal[0], t + 1):
        before = int(Cv[j])
        if v[j]:
            for i in (0, 1):
                moved = cols[i].pop(before + 1 - free, None)
                top[i] = top[i] if moved is None else moved
            if j in at:
                cols[split].setdefault(before, j)
        else:
            if split:
                for g, e in cols[1].items():
                    cols[0].setdefault(g, e)
                top[0] = top[1] if top[0] is None else top[0]
                cols[1].clear()
                top[1] = None
            if j in at:
                cols[0].setdefault(before, j)
    for i in (0, 1):
        if cols[i]:
            return cols[i][max(cols[i])]
        if top[i] is not None:
            return top[i]
    raise Unsure("run")


def to_per_word(spans, owners, lp, char_ids):
    """One span per target (frames of lp, float64) -> per_word, via the shared read_spans."""
    return read_spans(((k, a, b) for k, (a, b) in enumerate(spans)), char_ids, owners, lp, lp.max(axis=1))


def dup_share(lines):
    """Share of the lines (with alignable letters) whose text repeats an earlier line's. A lyric sheet
    that repeats (almost) no line writes each chorus once while the song sings it several times."""
    seen, dup, tot = set(), 0, 0
    for ln in lines:
        key = " ".join(w.norm for w in ln.words if not w.untimed and w.norm)
        if not key:
            continue
        tot += 1
        dup += key in seen
        seen.add(key)
    return dup / tot if tot else 0.0


def duration_costs(pace, star_cap=None):
    """The pass-2 costs at the song's pace. star_cap: the voiced-'*' cap in pace units (default AUTO
    STAR_CAP; align_auto passes STAR_CAP_UNIQ for lyrics that repeat almost no line)."""
    eb = AUTO["EDGE_BONUS"]
    cap = AUTO["STAR_CAP"] if star_cap is None else star_cap
    return dict(empty_edge=AUTO["EMPTY_EDGE"], letter_u=AUTO["LETTER_U"], gap_k=int(round(AUTO["GK"] * pace)), gap_g=AUTO["GAP_G"],
                skip_c=AUTO["SKIP_C"], star_v=int(round(AUTO["SV"] * pace)), star_a=AUTO["STAR_A"],
                star_cap=None if cap is None else int(round(cap * pace)),
                edge_bonus=eb, lead_bonus=AUTO["LEAD_BONUS"], lb=AUTO["LB"])


def word_gap_costs(owners, inside, between):
    """decode's gap_g per in-line blank, in order: `inside` where the letters on both sides belong to
    one word, else `between`."""
    return np.array([inside if a == b else between for a, b in zip(owners, owners[1:])
                     if a is not None and b is not None], dtype=np.float64)


# --- fallbacks and helpers

def spread(items, f0, f1, voiced, per_word):
    """Words items = [(li, wi, letters)] laid out in order over [f0, f1) (0 <= f0 < f1 <= T):
    one letter per frame step over the voiced frames when they are enough, else over all frames,
    else (fewer frames than letters) word starts spread evenly, a word's letters packed behind its
    start. Used only where no decode placed the words."""
    N = sum(c for *_, c in items)
    if N == 0:
        return
    f0 = max(0, int(f0))
    f1 = max(int(f1), f0 + 1)
    fr = np.nonzero(np.asarray(voiced[f0:f1], dtype=bool))[0] + f0
    if len(fr) < N:
        fr = np.arange(f0, f1)
    F = len(fr)
    if F >= N:
        pos = [int(fr[(j * F) // N]) for j in range(N)] + [f1]
        j = 0
        for li, wi, c in items:
            spans = []
            for _ in range(c):
                a = pos[j]
                spans.append((a, max(a + 1, min(pos[j + 1], a + 10, f1)), 0.0, 0.0))
                j += 1
            per_word[(li, wi)] = spans
        return
    W = len(items)
    for i, (li, wi, c) in enumerate(items):
        a = int(fr[(i * F) // W])
        nxt = int(fr[((i + 1) * F) // W]) if i + 1 < W and ((i + 1) * F) // W < F else f1
        room = max(1, nxt - a)
        per_word[(li, wi)] = [(a + (k * room) // c, a + (k * room) // c + 1, 0.0, 0.0) for k in range(c)]


def fill_missing(lines, per_word, T, voiced):
    """Every alignable word the decode did not place (normally none) is spread between the placed
    words around it, so the lyric order is kept."""
    order = [(li, wi, len(w.norm)) for li, ln in enumerate(lines) for wi, w in enumerate(ln.words)
             if not w.untimed and w.norm]
    i = 0
    while i < len(order):
        if (order[i][0], order[i][1]) in per_word:
            i += 1
            continue
        j = i
        while j < len(order) and (order[j][0], order[j][1]) not in per_word:
            j += 1
        f0 = per_word[order[i - 1][:2]][-1][1] if i > 0 else 0
        f1 = per_word[order[j][:2]][0][0] if j < len(order) else T
        f0 = min(max(0, f0), T - 1)
        f1 = min(max(f1, f0 + 1), T)
        spread(order[i:j], f0, f1, voiced, per_word)
        i = j
    return per_word


def clip_spans(per_word, T):
    for k, sps in per_word.items():
        per_word[k] = [(min(max(0, a), T - 1), min(max(b, min(max(0, a), T - 1) + 1), T), p, m)
                       for a, b, p, m in sps]
    return per_word


def settle(per_word, T):
    """Every span inside [0, T), and no pile of word starts at the end of the audio: going backwards
    from the last word, the i-th word from the end starts no later than T - 1 - i // K (K = 10
    words per frame, more only when the words outnumber the frames 10 to 1), so the output
    validator's 1 ms nudges between equal starts never push a word past the end. A no-op unless
    words crowd the last frames."""
    clip_spans(per_word, T)
    keys = sorted(per_word)
    Wn = len(keys)
    if Wn == 0 or T <= 0:
        return per_word
    K = max(10, -(-Wn // T))
    for r, k in enumerate(reversed(keys)):
        lim = max(0, T - 1 - r // K)
        sp = per_word[k]
        if sp[0][0] <= lim:
            continue
        per_word[k] = [(min(a, lim), min(a, lim) + 1, p, m) for a, b, p, m in sp]
    return per_word


# --- auto

def decode_auto(lp, char_ids, owners, lines, vv, star_id, info, masks=None):
    """Pass 1 (letter voicing cost only) -> pace -> pass 2 (the duration decode), each inside a
    band when the song is long (see the section comment above). Returns the pass-2 spans.
    masks: {reader: bool [T]} for the readers letter, star, guide and pace (None: `vv` for all)."""
    if masks is None:
        masks = {"letter": vv, "star": vv, "guide": vv, "pace": vv}
    T, n = lp.shape[0], len(char_ids)
    if n > AUTO["DENSE_MAX"] * T:
        # 2.5 times the densest real song (0.19 letters per frame): wrong lyrics, and a decode
        # would only prove there is no path at great cost. The even layout of align_auto instead.
        raise Infeasible(f"{n} targets in {T} frames")
    hb = band_halfwidth(T, n)                # None: the exact decode fits one decode's budgets
    if AUTO["BAND"] is not None:
        hw = AUTO["BAND"]
    else:
        hw = AUTO["BAND_HW"] if hb is None else (hb if AUTO["BAND_HW"] is None else min(hb, AUTO["BAND_HW"]))
    if hw is not None and 2 * hw >= n:
        hw = None                            # the band would hold every target: decode exactly
    info["band"] = hw
    # the call's budget: every decode is charged its state-frames; the optional ones (a recentred
    # first pass, a wider retry, the guard's alternative) run only when they fit next to what must
    # still run, so one call never costs more than BUDGET_CALL_SF state-frames
    left = [float(AUTO["BUDGET_CALL_SF"])]
    info["cells"] = 0.0

    def run(band, **kw):
        c = cells_of(T, n, band)
        left[0] -= c
        info["cells"] += c
        kw.update(band=band, letter_voiced=masks["letter"])
        if DECODE_LEAN:
            spans = decode_lean(lp, char_ids, star_id, masks["star"], **kw)
            if spans is not None:
                return spans
        return decode(lp, char_ids, star_id, masks["star"], **kw)

    def fits(band, reserve=0.0):
        return cells_of(T, n, band) <= left[0] - reserve

    def banded(band, reserve=0.0, **kw):
        try:
            return run(band, **kw)
        except Infeasible:
            if band is None:
                raise
            # the band cut every path (lyrics packed against the audio): the exact decode when one
            # decode's budgets allow it, else a band twice as wide but never wider than those budgets
            # allow; and only when the call's budget still holds it
            if hb is None:
                wide = None
            else:
                w = min(2 * hw, hb)
                if w <= hw:
                    raise
                wide = make_band(path_center_mid(band, T), w, n)
            if not fits(wide, reserve):
                raise
            info["retry"] = info.get("retry", 0) + 1
            return run(wide, **kw)

    def band_within(center, hw0, reserve=0.0):
        """A band around `center` of hw0 targets (None: exact), narrowed to fit what the call has
        left after `reserve`; None, False when not even BAND_MIN fits."""
        b = None if hw0 is None else make_band(center, hw0, n)
        if fits(b, reserve):
            return b, True
        w = int((left[0] - reserve) / (4.0 * T))
        if hw0 is not None:
            w = min(w, hw0 - 1)
        if w < AUTO["BAND_MIN"] or 2 * w >= n:
            return None, False
        b = make_band(center, w, n)
        return b, fits(b, reserve)

    band = None if hw is None else make_band(voiced_guide(masks["guide"], n), hw, n)
    reserve2 = cells_of(T, n, band)          # pass 2 will cost about what pass 1 does
    s1 = banded(band, reserve=reserve2, letter_u=AUTO["LETTER_U"])
    for _ in range(2):                      # a banded first pass that ran along its band: recentre
        if band is None or not touches(s1, band, T, n):
            break
        nb = make_band(path_center(s1, T), hw, n)
        if not fits(nb, reserve2):
            info["recentre_skipped"] = True
            break
        band = nb
        s1 = banded(band, reserve=reserve2, letter_u=AUTO["LETTER_U"])
    pace = estimate_pace(to_per_word(s1, owners, lp, char_ids), lines, masks["pace"])
    info["pace"] = pace
    uniq = dup_share(lines) <= AUTO["UNIQ_DUP"]
    info["uniq"] = uniq
    costs = duration_costs(pace, AUTO["STAR_CAP_UNIQ"] if uniq else None)
    if AUTO["GAP_G_WORD"] is not None:
        costs["gap_g"] = word_gap_costs(owners, AUTO["GAP_G_WORD"], AUTO["GAP_G"])
    band, ok = band_within(path_center(s1, T), hw)
    if not ok:
        info["pass2"] = "skipped (budget)"
        return s1                           # the first pass is a complete alignment
    spans = banded(band, **costs)
    g = AUTO["COMPACT_GUARD"]
    if g is not None and costs["edge_bonus"] > 0:
        # the edge bonus must not buy its voiced frames by squeezing lines far below the song's
        # measured pace: when it raises the share of lines under half pace by g or more, drop it
        fast_eb = fast_share(spans, owners, pace)
        if fast_eb >= g:
            # the alternative decodes in pass 2's band when the call can afford it,
            # else in a band around the pass-2 path narrowed to what is left, else not at all
            nb = dict(costs, edge_bonus=0.0, lead_bonus=0.0)
            if fits(band):
                gb, ok = band, True
            else:
                gb, ok = band_within(path_center(spans, T), hw if hw is not None else n)
            if ok:
                try:
                    alt = banded(gb, **nb) if gb is band else run(gb, **nb)
                except Infeasible:
                    alt = None
                if alt is not None and fast_eb - fast_share(alt, owners, pace) >= g:
                    spans = alt
                    info["guard"] = True
            else:
                info["guard"] = "skipped (budget)"
    return spans


def align_auto(lines, log_probs, dictionary, star_id, voiced, info=None, masks=None):
    """
    Plain lyrics (or a stamped file without a single stamp): the AUTO decoder over the whole song.
    Works on a float64 copy of the emissions and reads prob and margin off that copy. Never raises:
    any failure lays the words out evenly over the voiced audio. Sets line.estimated on every line
    a fallback placed and every line whose margin is under AUTO DEAD_MARGIN. `info`, when given,
    receives band / pace / cells / uniq / guard / fallback for the log. `masks` (voicing_masks) gives
    the readers letter, star, guide, pace and fill their own mask; None: `voiced` for all of them.
    """
    info = {} if info is None else info
    lp = log_probs.detach().double().numpy()            # read only (a copy unless already float64)
    T = lp.shape[0]
    vv = voiced_bool(voiced, T)
    vm = None if masks is None else {k: voiced_bool(masks[k], T) for k in ("letter", "star", "guide", "pace", "fill")}
    per_word = {}
    if T > 0:
        try:
            char_ids, owners = build_targets(list(enumerate(lines)), dictionary, star_id)
            if any(o is not None for o in owners):
                spans = decode_auto(lp, char_ids, owners, lines, vv, star_id, info, masks=vm)
                per_word = to_per_word(spans, owners, lp, char_ids)
        except Exception as exc:                 # no path (lyrics longer than the audio holds),
            per_word = {}                        # memory, anything: the even layout below
            info["fallback"] = f"{type(exc).__name__}: {exc}"
            fallback("unstamped decode, even layout", exc)
        decoded = set(per_word)
        fill_missing(lines, per_word, T, vv if vm is None else vm["fill"])   # every alignable word placed, inside the audio
        # version 5's "estimated" semantics (timing.json "estimated": true, the editor's badge): a line
        # the fallbacks laid out, or one whose letters the evidence barely supports
        for i, ln in enumerate(lines):
            keys = [(i, wi) for wi, w in enumerate(ln.words) if not w.untimed and w.norm]
            if keys and (any(k not in decoded for k in keys)
                         or line_margin_of(per_word, lines, i) < AUTO["DEAD_MARGIN"]):
                ln.estimated = True
    return settle(per_word, T)


# --------------------------------------------------------------------------
# Version 6 decoders: STAMPED, the banded whole-song softwall decoder
# --------------------------------------------------------------------------
#
# A first pass per section (align_window inside [stamp, next stamp)), a per-song stamp error model
# from the section openers (the lead: how late confident openers start after their stamps, robust over
# at least LEAD_MIN_N of them; the onset prior's mu and sigma), a per-line left wall where a wide pass
# (each section in [stamp - 1 s, next stamp + 1 s)) hears a confident opener before its stamp, and a
# song-level LATE-stamp model (the first pass cannot see a negative lead, the wide pass can: when the
# confident openers say the stamps are late, every stamped section's left wall opens by that much).
# Then ONE whole-song Viterbi in which each section's letters live in the band [left wall, next stamp
# + spill), spill = max(0, lead - X), with version 5's pacing prior laid out syllable by syllable, a
# Gaussian onset prior on each stamped section's first letter and LU nats off letters at unvoiced
# frames; then version 4's garbage-path replacement, paced from the stamp plus the robust lead.
#
# SPARSE SECTIONS: a stamped section of 2+ lines is decoded inside the same whole-song chain by
# sparse_piece, a section graph:
#   line 1: c1 [s1 s2] b c2 ... cn | G1..G20 | line 2: ... | TG   (TG = the section's closing '*')
#   * letter spacing (SPACE 2.0 / 0.75 / 0.3): a letter entered straight from the previous letter of
#     its line costs 2.0 nats (only when the two labels differ), after exactly 1 blank frame 0.75,
#     after 2 frames 0.3, after 3 or more nothing (s1, s2 one-frame blanks, b a self-looping blank);
#   * a soft minimum gap between lines: G1..G19 are one-frame '*' states, G20 self-loops; the next
#     line may start after i < GM = 20 frames at GP (1 - i / 20), GP = 8 nats scaled by
#     min(1, the shorter adjacent line's letters / GP_L0 = 10);
#   * letters: the model's log prob, the pacing prior at weight SP_PW laid out syllable-even per line
#     from line boundaries where the stamp (plus the lead) and every line the unbiased first pass heard
#     with margin >= ANCH_M anchor (the others are spread by letters + LSH_K), SP_LU nats off at
#     unvoiced frames; the section opener keeps the softwall treatment.
#
# The whole-song pass (decode_chain) is a banded CTC Viterbi over a chain of pieces: every state has a
# frame band, int8 backpointers (checkpointed above BP_BYTES), float32 arithmetic in torchaudio's
# order and tie rule, and a per-call cell budget (CELL_LIMIT per pass, CELL_BUDGET per call) with
# graceful fallbacks: a window over budget keeps no first pass and is laid out by the garbage
# replacement; a joint pass over budget halves the sparse line bands, then bands unstamped sections
# around an even letter share, then keeps the first pass. Stamps are clamped into the audio; any
# exception falls back to an even layout per section (even_fallback); sanitize keeps every span inside
# the audio and the word starts in lyric order. Every alignable word gets a span.
#
# The constants were tuned on the fast tier on the same two halves of the corpus (half A the even set
# ids, half B the odd); none depends on the evidence tier. The resource constants never bind on the corpus.
REF = {
    "X": 0.15,            # spill = max(0, lead - X) seconds past the next stamp. A TRADE, not a
                          # plateau: 0 gives human stamps +0.10 to +0.15 and costs exact stamps up to 0.16
    "LEAD_MARGIN": 0.3,   # confidence a first-pass opener needs to measure the lead (0.15 to 0.5 flat)
    "ONSET_MARGIN": 0.3,  # the same for the onset prior's mu / sigma
    "LEAD_RANGE": (-0.5, 1.0),  # plausible stamp error, seconds
    "LEAD_MIN_N": 5,      # fewer confident openers than this: lower the margin (0.15, 0.05, any); fewer
                          # at any margin: lead 0 (3 is flat, 1 costs every eighth human stamp 0.23)
    "ONSET_MIN_N": 5,     # the same for the onset prior's mu / sigma (below it: mu 0, sigma SIG_CEIL)
    "ONSET_S": 1.0,       # Gaussian onset prior on each section's first letter: sigma multiplier (0 = off;
                          # 0.5 and 2 worse on both halves)
    "ONSET_CAP": 3.0,     # nats (6 flat, 1.5 worse)
    "SIG_FLOOR": 0.04,    # seconds (0.03 to 0.06 identical)
    "SIG_CEIL": 0.4,      # seconds (untuned)
    "WALL_MAX": 0.4,      # seconds, the most a per-line left wall opens
    "LU": 1.0,            # nats off every letter at a frame the RMS mask calls unvoiced (0 to 1 flat
                          # within 0.03; kept so the published numbers stay exact)
    "LW": True,           # per-line left wall: an opener the wide pass hears confidently (margin
    "LW_MARGIN": 0.4,     # >= LW_MARGIN) at least LW_MIN frames before its stamp opens its section's
    "LW_MIN": 2,          # left wall by that much + LW_PAD frames (at most WALL_MAX), and with LW_CENTER
    "LW_PAD": 5,          # the onset prior is centred there; an opener word spread over more than
    "LW_CENTER": True,    # LW_WORD x its letters x the median letter length is not trusted
    "LW_WORD": 2.0,
    "LATE_FIX": True,     # song-level late stamps: the median signed wide-pass lead of the confident openers
    "LATE_MIN_N": 5,      # ... over at least this many of them (a trade: 3 gains stamps 300 ms late +1.55
                          # but makes false late calls on exact stamps; 8 loses them 2.10), when it is
    "LATE_MAX": 1.0,      # ... LW_MIN frames or more late, opens every stamped section's left wall by it
                          # (+ LW_PAD + sigma), at most this (s; 0.6 to 1.5 identical, never binding)
    "SYL_PACE": 1.0,      # 0 = version 5's letter-even layout; 1 = every syllable the same length (0.5
                          # worse by 0.1 to 0.2 on both halves)
    # resources
    "BLOCK": 64,          # frames per emission block
    "BP_BYTES": 48e6,     # int8 backpointers kept at once; above this the decoder checkpoints
    "CKPT": 2048,         # frames per checkpoint segment (a multiple of BLOCK)
    "CELL_LIMIT": 2.5e8,  # live (state, frame) cells above which one pass is not run (fallback)
    "CELL_BUDGET": 5e8,   # live cells all passes of one align call may use together
    "WIDE_CELLS": 2e7,    # the +-1 s wide pass runs only on windows up to this many cells
    "TA_BYTES": 48e6,     # torchaudio's dense backpointer size above which our decoder runs a window
    "FP_BAND_CELLS": 6e7,  # a window pass above this many cells is banded around an even letter share
    "FP_BAND_MIN_S": 60.0,  # ... never narrower than this (seconds either side)
    "TIE": "torchaudio",  # Viterbi tie rule, see decode_chain
    "RAISE": False,       # tests only: let an exception out of align_ref_mode instead of the even fallback
    # ---- multi-line (sparse) sections: sparse_piece
    "SPARSE": True,       # False = every section gets softwall_piece
    "SPACE": [2.0, 0.75, 0.3],  # nats for 0, 1, 2 blank frames between two letters of a line
    "GM": 20,             # soft minimum gap between two lines (frames) ... (25: -0.02)
    "GP": 8.0,            # ... leaving it after i < GM frames costs GP * (1 - i / GM) (6: -0.12, 10: +0.05)
    "GP_L0": 10,          # > 0: GP scaled by min(1, shorter adjacent line's letters / GP_L0)
    "LSH_K": 30,          # line boundaries: a line weighs its letters plus this
    "ANCH_M": 0.25,       # ... and a first-pass line margin this high makes a line start an anchor
    "SP_LU": 1.0,         # nats off letters at unvoiced frames inside sparse sections (0.5: -0.04)
    "SP_ONSET": True,     # the Gaussian onset prior on the section opener
    "SP_PW": 0.35,        # pacing weight inside sparse sections (0.15 to 0.45 within 0.15, 0.7 worse)
    "LINE_BAND_S": 20.0,  # letters of a line only within this many seconds of its prior / first-pass place
    "UNST_BAND_S": 120.0,  # over budget only: an unstamped section's letters within this many seconds of an
                           # even letter share (halved down to UNST_BAND_MIN_S until the joint pass fits)
    "UNST_BAND_MIN_S": 15.0,
}

BIGF = 1 << 40
NEG = np.float32(-np.inf) if np is not None else float("-inf")

# The pacing prior's syllable split when a caller passes a language code instead of a pyphen
# dictionary: one Pyphen per language, loaded on first use.
_PYPHEN = {}


def pacing_pyphen(pyphen_dic):
    """The pyphen dictionary the syllable-even layout splits words with: a language code loads (and
    caches) that dictionary, None when pyphen is missing; anything else is used as is (main passes the
    --language dictionary assemble splits the output with, or None, where syllabify_token falls back to
    its vowel-group split)."""
    if not isinstance(pyphen_dic, str):
        return pyphen_dic
    if pyphen_dic not in _PYPHEN:
        try:
            import pyphen
            _PYPHEN[pyphen_dic] = pyphen.Pyphen(lang=pyphen_dic)
        except Exception as exc:
            fallback(f"hyphenation dictionary {pyphen_dic}", exc)
            _PYPHEN[pyphen_dic] = None
    return _PYPHEN[pyphen_dic]


# --- chain decoder

class Piece:
    """One section's states and costs (see the section comment above).

    skip: float32 [n], the cost of entering state i from i - 2 (-inf: no such edge).
    stay: None (every state self-loops for free) or float32 [n], the cost of staying in state i
          for one more frame (-inf: a one-frame state).
    step: None (every state is entered from i - 1 for free) or float32 [n], the cost of that edge.
    jumps: {d: float32 [n]} for d >= 3, the cost of entering state i from i - d (-inf: none).
    An edge whose source lies before the piece's first state reaches into the previous piece."""

    def __init__(self, lab, owner, lo, hi, skip, emit, stay=None, step=None, jumps=None, groups=None):
        self.n = len(lab)
        self.lab = np.asarray(lab, dtype=np.int64)
        self.owner = owner
        self.lo = np.asarray(lo, dtype=np.int64)
        self.hi = np.asarray(hi, dtype=np.int64)
        self.skip = np.asarray(skip, dtype=np.float32)
        self.emit = emit
        self.stay = None if stay is None else np.asarray(stay, dtype=np.float32)
        self.step = None if step is None else np.asarray(step, dtype=np.float32)
        self.jumps = {int(d): np.asarray(c, dtype=np.float32) for d, c in (jumps or {}).items()}
        if any(d < 3 for d in self.jumps):
            raise ValueError("jumps are for d >= 3; d = 1 is step, d = 2 is skip")
        # groups: {key: (dst [g], src [g, W], cost [g, W])}, piece-local state indices. Sparse long
        # edges: state dst[r] may be entered from any src[r, :] at cost[r, :] (pad with src = dst,
        # cost -inf). dst sorted ascending, unique per key; 3 <= dst - src <= 127. A group edge
        # wins only when strictly better than every step/skip/jump into that state.
        self.groups = {}
        for key, (gd, gs, gc) in (groups or {}).items():
            gd = np.asarray(gd, dtype=np.int64)
            if len(gd) == 0:
                continue
            gs = np.asarray(gs, dtype=np.int64).reshape(len(gd), -1)
            gc = np.asarray(gc, dtype=np.float32).reshape(len(gd), -1)
            dd = gd[:, None] - gs
            live = gc > NEG
            if (np.diff(gd) <= 0).any() or (live & ((dd < 3) | (dd > 127))).any():
                raise ValueError("group edges: dst sorted and unique, 3 <= dst - src <= 127")
            self.groups[key] = (gd, gs, gc)


def plain_emit(lab):
    lab = np.asarray(lab, dtype=np.int64)

    def emit(lp, t0, t1, a, b):
        return lp[t0:t1][:, lab[a:b]]
    return emit


def fixed_piece(labels, prev_label=None):
    """A run of free CTC states: [blank, labels[0], blank, labels[1], ...] (used for the chain's
    leading [blank, '*'] and, with labels = [], for the final blank)."""
    lab, skip = [], []
    prev = prev_label
    for x in labels:
        lab += [0, x]
        skip += [NEG, NEG if (prev is None or prev == x) else 0.0]
        prev = x
    return lab, skip


def ctc_piece(labels, owners, lo_t, hi_t, prior_fn, prev_label):
    """CTC states for targets `labels` (letters and '*'), each preceded by a blank. owners: (li, wi)
    for a letter, None for a star. lo_t, hi_t: raw band per target (stars: free). prior_fn(t0, t1,
    pos) -> float32 [t1 - t0, len(pos)] is the prior of letter positions pos (-inf off the band),
    or None. A CTC path cannot tell adjacent identical letters apart, so they share one prior column,
    the max over the run."""
    n_t = len(labels)
    lab = np.zeros(2 * n_t, dtype=np.int64)
    owner = [None] * (2 * n_t)
    lo = np.zeros(2 * n_t, dtype=np.int64)
    hi = np.full(2 * n_t, BIGF, dtype=np.int64)
    skip = np.full(2 * n_t, NEG, dtype=np.float32)
    letter_state, letter_pos = [], []
    pos = 0
    prev = prev_label
    for j, (x, own) in enumerate(zip(labels, owners)):
        s = 2 * j + 1
        lab[s] = x
        owner[s] = own
        if prev is not None and x != prev:
            skip[s] = 0.0
        if own is not None:
            letter_state.append(s)
            letter_pos.append(pos)
            pos += 1
        prev = x
    letter_state = np.array(letter_state, dtype=np.int64)
    n_let = len(letter_state)
    # runs of identical adjacent targets among letters (a star breaks a run: stars are never letters)
    run_id = np.arange(n_let)
    for q in range(1, n_let):
        if letter_state[q] == letter_state[q - 1] + 2 and lab[letter_state[q]] == lab[letter_state[q - 1]]:
            run_id[q] = run_id[q - 1]
    runs = {}
    for q in range(n_let):
        runs.setdefault(run_id[q], []).append(q)
    multi = [m for m in runs.values() if len(m) > 1]
    run_lo = np.array([min(lo_t[q] for q in runs[run_id[q]]) for q in range(n_let)], dtype=np.int64) if n_let else np.zeros(0, np.int64)
    run_hi = np.array([max(hi_t[q] for q in runs[run_id[q]]) for q in range(n_let)], dtype=np.int64) if n_let else np.zeros(0, np.int64)
    if n_let:
        lo[letter_state] = run_lo
        hi[letter_state] = run_hi
    state_to_q = np.full(2 * n_t, -1, dtype=np.int64)
    state_to_q[letter_state] = np.arange(n_let)

    def emit(lp, t0, t1, a, b):
        E = lp[t0:t1][:, lab[a:b]]
        if prior_fn is None or n_let == 0:
            return E
        qs = state_to_q[a:b]
        sel = qs >= 0
        if not sel.any():
            return E
        q = qs[sel]
        q_lo, q_hi = int(q[0]), int(q[-1]) + 1
        # widen to whole runs at the edges
        while q_lo > 0 and run_id[q_lo - 1] == run_id[q_lo]:
            q_lo -= 1
        while q_hi < n_let and run_id[q_hi] == run_id[q_hi - 1]:
            q_hi += 1
        P = prior_fn(t0, t1, np.arange(q_lo, q_hi))
        if multi:
            for m in multi:
                if m[-1] < q_lo or m[0] >= q_hi:
                    continue
                cm = P[:, m[0] - q_lo]
                for x in m[1:]:
                    cm = np.maximum(cm, P[:, x - q_lo])
                for x in m:
                    P[:, x - q_lo] = cm
        cols = np.nonzero(sel)[0]
        E[:, cols] = E[:, cols] + P[:, q - q_lo]
        return E

    return Piece(lab, owner, lo, hi, skip, emit)


class Chain:
    def __init__(self, parts):
        """parts: [(lab, owner, lo, hi, skip, emit)] or Piece objects, in chain order."""
        labs, owners, los, his, skips, spans = [], [], [], [], [], []
        off = 0
        for p in parts:
            labs.append(p.lab)
            owners.extend(p.owner)
            los.append(p.lo)
            his.append(p.hi)
            skips.append(p.skip)
            spans.append((off, off + p.n, p.emit))
            off += p.n
        self.n = off
        self.lab = np.concatenate(labs)
        self.owner = owners
        self.lo = np.concatenate(los)
        self.hi = np.concatenate(his)
        self.skip = np.concatenate(skips)
        self.parts = spans
        # general transitions: None where every piece keeps the CTC default (free stay, free step)
        self.stay = self._join(parts, "stay", 0.0)
        self.step = self._join(parts, "step", 0.0)
        ds = sorted({d for p in parts for d in p.jumps})
        self.jumps = []
        for d in ds:
            arr = np.full(self.n, NEG, dtype=np.float32)
            o = 0
            for p in parts:
                if d in p.jumps:
                    arr[o:o + p.n] = p.jumps[d]
                o += p.n
            self.jumps.append((d, arr))
        self.D = max([2] + ds)
        # groups merged per key across pieces (global state indices)
        gk = {}
        o = 0
        for p in parts:
            for key, (gd, gs, gc) in getattr(p, "groups", {}).items():
                gk.setdefault(key, []).append((gd + o, gs + o, gc))
            o += p.n
        self.groups = []
        for key in sorted(gk):
            items = gk[key]
            W = max(x[1].shape[1] for x in items)
            gd = np.concatenate([x[0] for x in items])
            gs = np.concatenate([np.concatenate([x[1], np.repeat(x[0][:, None], W - x[1].shape[1], 1)], 1)
                                 for x in items])
            gc = np.concatenate([np.concatenate([x[2], np.full((len(x[0]), W - x[2].shape[1]), NEG, np.float32)], 1)
                                 for x in items])
            dd = gd[:, None] - gs
            self.groups.append((gd, gs, gc, np.where(gc > NEG, dd, 0).astype(np.int8)))

    @staticmethod
    def _join(parts, name, default):
        if all(getattr(p, name) is None for p in parts):
            return None
        return np.concatenate([getattr(p, name) if getattr(p, name) is not None
                               else np.full(p.n, default, dtype=np.float32) for p in parts])

    def emissions(self, lp, t0, t1, a, b):
        E = np.empty((t1 - t0, b - a), dtype=np.float32)
        for s0, s1, emit in self.parts:
            if s1 <= a or s0 >= b:
                continue
            x0, x1 = max(a, s0), min(b, s1)
            E[:, x0 - a:x1 - a] = emit(lp, t0, t1, x0 - s0, x1 - s0)
        return E


def free_piece(lab, skip):
    n = len(lab)
    return Piece(lab, [None] * n, np.zeros(n, np.int64), np.full(n, BIGF, np.int64), skip, plain_emit(lab))


def decode_chain(chain, lp, F0, F1, allow=None):
    """Viterbi of the chain over frames [F0, F1). Returns (path states per frame, stats) or
    (None, stats) when no path respects the bands or the pass is over budget.

    Tie rule. torchaudio's forced_align keeps x0 (stay) on a tie x1 == x2 > x0, which is not the
    max. Ties are common late in a long song: the alphas reach -1e4 where float32's step is 1e-3,
    so a blank with probability near 1 adds nothing and a blank cell equals the letter before it.
    Where x0 is -inf the rule kills a live cell. The dense version then pays a -1e4 wall instead
    (a letter placed outside its band; 1 map of 85 on stem ref, set 120); in a band there is no
    such cell. TIE "torchaudio" (default) decodes with torchaudio's rule, which reproduces the dense
    path wherever the dense path respects its walls, and only if that finds no path decodes again
    with the exact rule; TIE "exact" always uses the exact rule (a true max on those ties)."""
    path, stats = _decode_chain(chain, lp, F0, F1, REF["TIE"] == "exact", allow)
    if path is None and stats["mode"] in ("flat", "checkpoint") and REF["TIE"] != "exact":
        path, stats = _decode_chain(chain, lp, F0, F1, True, allow)
        stats["rescued"] = path is not None
    return path, stats


def _decode_chain(chain, lp, F0, F1, exact, allow=None):
    S = chain.n
    stats = {"cells": 0, "mode": "none"}
    if F1 - F0 < 1 or S < 2:
        return None, stats
    lo_n = np.clip(np.maximum.accumulate(chain.lo), F0, F1)
    hi_n = np.clip(np.minimum.accumulate(chain.hi[::-1])[::-1], F0, F1)
    frames = np.arange(F0, F1)
    act_lo = np.searchsorted(hi_n, frames, side="right")
    act_hi = np.searchsorted(lo_n, frames, side="right")
    width = act_hi - act_lo
    if (width <= 0).any() or act_lo[0] > 0 or act_hi[-1] < S - 1 or act_hi[0] < 1:
        return None, stats
    cells = int(width.sum())
    stats["cells"] = cells
    if cells > REF["CELL_LIMIT"] or (allow is not None and not allow(cells)):
        stats["mode"] = "over_budget"
        return None, stats
    B = int(REF["BLOCK"])
    store_all = cells <= REF["BP_BYTES"]
    C = max(B, int(REF["CKPT"]) // B * B)
    stats["mode"] = "flat" if store_all else "checkpoint"
    PAD = chain.D
    skip, stay, step, jumps = chain.skip, chain.stay, chain.step, chain.jumps
    nF = F1 - F0
    # group edges: the live rows of each group set per frame (dst inside [act_lo, act_hi))
    groups = [(gd, gs + PAD, gc, gdd, np.searchsorted(gd, act_lo), np.searchsorted(gd, act_hi))
              for gd, gs, gc, gdd in chain.groups]

    def run(i0, i1, A, bp_out, snaps):
        """frames F0+i0 .. F0+i1-1 (i0 >= 1 means A holds alpha of frame i0-1). bp_out: (buf, off)
        where off[i] indexes frame i's backpointers (local to the buffer), or None. snaps: dict to
        fill with alpha slices at segment ends, or None."""
        prev_lo = act_lo[i0 - 1] if i0 > 0 else act_lo[0]
        for b0 in range(i0, i1, B):
            b1 = min(b0 + B, i1)
            a = int(act_lo[b0])
            bb = int(act_hi[b1 - 1])
            E = chain.emissions(lp, F0 + b0, F0 + b1, a, bb)
            for i in range(b0, b1):
                lo, hi = int(act_lo[i]), int(act_hi[i])
                row = E[i - b0, lo - a:hi - a]
                if i == 0:
                    A[PAD:PAD + S] = NEG
                    A[PAD] = row[0]
                    if hi > 1:
                        A[PAD + 1] = row[1]
                    prev_lo = lo
                    continue
                x0 = A[PAD + lo:PAD + hi]
                if stay is not None:
                    x0 = x0 + stay[lo:hi]
                x1 = A[PAD + lo - 1:PAD + hi - 1]
                if step is not None:
                    x1 = x1 + step[lo:hi]
                x2 = A[PAD + lo - 2:PAD + hi - 2] + skip[lo:hi]
                c2 = (x2 > x1) & (x2 > x0)
                c1 = (x1 > x0) & (x1 > x2)
                if exact:
                    # torchaudio keeps x0 on a float32 tie x1 == x2 > x0; where x0 is -inf that
                    # kills a live cell. The exact rule takes x1 there (see decode_chain's doc).
                    c1 |= (~c2) & (~c1) & (x0 == NEG) & (x1 > NEG)
                best = np.where(c2, x2, np.where(c1, x1, x0))
                bp = c1.view(np.int8) + 2 * c2.view(np.int8)
                for d, cost in jumps:   # longer edges win only when strictly better
                    xd = A[PAD + lo - d:PAD + hi - d] + cost[lo:hi]
                    better = xd > best
                    if better.any():
                        best = np.where(better, xd, best)
                        bp = np.where(better, np.int8(d), bp)
                for gd, gsp, gc, gdd, g_r0, g_r1 in groups:
                    r0, r1 = int(g_r0[i]), int(g_r1[i])
                    if r1 <= r0:
                        continue
                    cx = A[gsp[r0:r1]] + gc[r0:r1]
                    kk = cx.argmax(axis=1)
                    rows = np.arange(r1 - r0)
                    v = cx[rows, kk]
                    dl = gd[r0:r1] - lo
                    better = v > best[dl]
                    if better.any():
                        best = best.copy()
                        bp = bp.copy()
                        best[dl[better]] = v[better]
                        bp[dl[better]] = gdd[r0:r1][rows, kk][better]
                new = best + row
                if bp_out is not None:
                    buf, off = bp_out
                    o = off[i]
                    buf[o:o + hi - lo] = bp
                if lo > prev_lo:
                    A[PAD + prev_lo:PAD + lo] = NEG
                A[PAD + lo:PAD + hi] = new
                prev_lo = lo
                if snaps is not None and (i + 1) % C == 0:
                    snaps[i] = A[PAD + lo:PAD + hi].copy()
        return A

    def backtrack(i_end, i_start, s, buf, off, path):
        """fill path[i] for i in [i_start, i_end] given state s at i_end; returns the state at
        i_start - 1 (or s at i_start when i_start == 0)."""
        for i in range(i_end, i_start - 1, -1):
            path[i] = s
            if i == 0:
                break
            s -= int(buf[off[i] + s - act_lo[i]])
        return s

    A = np.full(S + PAD, NEG, dtype=np.float32)
    path = np.empty(nF, dtype=np.int64)
    if store_all:
        off = np.zeros(nF + 1, dtype=np.int64)
        off[1:] = np.cumsum(width)
        buf = np.empty(int(off[-1]), dtype=np.int8)
        run(0, nF, A, (buf, off), None)
        final = _final_state(A, PAD, S, act_lo[-1], act_hi[-1])
        if final is None:
            return None, stats
        backtrack(nF - 1, 0, final, buf, off, path)
        return path, stats
    snaps = {}
    run(0, nF, A, None, snaps)
    final = _final_state(A, PAD, S, act_lo[-1], act_hi[-1])
    if final is None:
        return None, stats
    s = final
    seg_starts = list(range(0, nF, C))
    for i0 in reversed(seg_starts):
        i1 = min(i0 + C, nF)
        A2 = np.full(S + PAD, NEG, dtype=np.float32)
        if i0 > 0:
            snap = snaps[i0 - 1]
            A2[PAD + act_lo[i0 - 1]:PAD + act_hi[i0 - 1]] = snap
        off = np.zeros(i1 - i0 + 1, dtype=np.int64)
        off[1:] = np.cumsum(width[i0:i1])
        buf = np.empty(int(off[-1]), dtype=np.int8)
        offg = np.full(nF, 0, dtype=np.int64)  # frame -> offset (only this segment's entries used)
        offg[i0:i1] = off[:-1]
        run(i0, i1, A2, (buf, offg), None)
        s = backtrack(i1 - 1, i0, s, buf, offg, path)   # now the state at frame i0 - 1
    return path, stats


def _final_state(A, PAD, S, lo, hi):
    x1 = A[PAD + S - 1] if S - 1 < hi else NEG
    x2 = A[PAD + S - 2] if lo <= S - 2 < hi else NEG
    if x1 == NEG and x2 == NEG:
        return None
    return S - 1 if x1 > x2 else S - 2


def spans_from_path(chain, path, F0, log_probs, frame_max):
    """{(li, wi): [(start_f, end_f, prob, margin), ...]} from a state path; prob and margin are read
    off the unbiased emissions (the float32 tensor) by the shared read_spans."""
    if path is None:
        return None
    change = np.nonzero(np.diff(path))[0] + 1
    starts = np.concatenate([[0], change])
    ends = np.concatenate([change, [len(path)]])
    runs = ((int(path[st]), st + F0, en + F0) for st, en in zip(starts.tolist(), ends.tolist()))
    out = read_spans(runs, chain.lab, chain.owner, log_probs, frame_max)
    return out


def spend(ctx, cells, reserve=0.0):
    """Charge a pass's live cells to the call's budget; False (nothing charged) when the pass would
    exceed CELL_LIMIT or leave less than `reserve` for what must still run."""
    if cells > REF["CELL_LIMIT"] or cells > ctx["budget"] - reserve:
        return False
    ctx["budget"] -= cells
    return True


def window_align(ctx, f0, f1, char_ids, owners, reserve=0.0):
    """align_window over [f0, f1): torchaudio when its dense backpointers are small, else our
    banded decoder (same float32 arithmetic and tie rule, bounded memory). Raises RuntimeError when
    no path exists, as align_window does, or when the pass does not fit the budget."""
    log_probs, lp_np, frame_max = ctx["log_probs"], ctx["lp"], ctx["frame_max"]
    f0, f1 = max(0, f0), min(ctx["T"], f1)
    S = 2 * len(char_ids) + 1
    n_let = sum(1 for o in owners if o is not None)
    cells = (f1 - f0) * S
    Wf = 0
    if cells > REF["FP_BAND_CELLS"] and n_let and f1 > f0 and owners[0] is None:
        # a huge window (a long song with very few stamps): letters only within Wf frames of
        # where an even letter share puts them, Wf as wide as FP_BAND_CELLS allows (>= FP_BAND_MIN_S)
        # (the floor gives way when even it would not fit 80 % of one pass's CELL_LIMIT)
        fit = int(0.8 * REF["CELL_LIMIT"] / (4 * n_let))
        Wf = max(min(int(REF["FP_BAND_MIN_S"] / FRAME_SEC), fit), int(REF["FP_BAND_CELLS"] / (4 * n_let)))
        if 2 * Wf >= f1 - f0:
            Wf = 0
        else:
            cells = min(cells, (f1 - f0) * (int(4 * Wf * n_let / (f1 - f0)) + 8))
    if f1 <= f0 or not spend(ctx, cells, reserve):
        raise RuntimeError("window empty or over budget")
    if not Wf and ((f1 - f0) * S <= REF["TA_BYTES"] or not char_ids or owners[0] is not None):
        return align_window(log_probs, f0, f1, char_ids, owners)
    lab0, sk0 = fixed_piece([char_ids[0]])
    body_lab = char_ids[1:]
    body_own = owners[1:]
    lo_t, hi_t = [0] * n_let, [BIGF] * n_let
    if Wf:
        span = f1 - f0
        lo_t = [int(f0 + span * q / n_let) - Wf for q in range(n_let)]
        hi_t = [int(f0 + span * (q + 1) / n_let) + Wf for q in range(n_let)]
    body = ctc_piece(body_lab, body_own, lo_t, hi_t, None, char_ids[0])
    tail = free_piece([0], [NEG])
    chain = Chain([free_piece(lab0, sk0), body, tail])
    path, _ = decode_chain(chain, lp_np, f0, f1)
    if path is None:
        raise RuntimeError("no path")
    return spans_from_path(chain, path, f0, log_probs, frame_max)


# --- the stamp error model and the softwall pieces

def syl_even_letter_frames(line, f0, f1, char_dur_f, mix, pyphen_dic):
    """
    even_letter_frames laid out by SYLLABLE: at mix 1 every syllable of the line gets the same share
    of the room whatever its spelling (a sung syllable's length follows the tune, not its letter
    count; REF SYL_PACE 1 beat 0.5 on both halves of the corpus), at mix 0 every letter does (which IS
    even_letter_frames). Syllables are split as assemble splits them: authored hyphens, else
    syllabify_token with pyphen_dic (see pacing_pyphen). The benchmark ran pyphen en_US; another
    --language changes the layout of this prior, and is not benchmarked.
    """
    if mix <= 0:
        return even_letter_frames(line, f0, f1, char_dur_f)
    dic = pyphen_dic
    words = [w for w in line.words if not w.untimed]
    n_chars = sum(len(w.norm) for w in words)
    if n_chars == 0:
        return []
    gap_f = 4
    want = n_chars * char_dur_f + max(0, len(words) - 1) * gap_f
    scale = min(max(f1 - f0, 10), want) / want
    sylls = []
    for w in words:
        parts = []
        for tok in w.tokens:
            ps = [tok] if w.authored else syllabify_token(tok, dic)
            parts.extend(len(p) for p in ps)
        if sum(parts) != len(w.norm):
            parts = [len(w.norm)]
        sylls.append(parts)
    n_syl = sum(len(p) for p in sylls)
    mean_l = n_chars / n_syl
    weights = [[mix * mean_l + (1 - mix) * c for c in p] for p in sylls]
    tot_w = sum(sum(x) for x in weights)
    body = n_chars * char_dur_f
    pos, out = float(f0), []
    for p, wts in zip(sylls, weights):
        for c, wt in zip(p, wts):
            room = body * wt / tot_w * scale
            for j in range(c):
                out.append(pos + room * j / c)
            pos += room
        pos += gap_f * scale
    return out


def window_bounds(lines, sections, ref_end_ms, T):
    """The section windows [stamp, next stamp) in frames, with every stamp clamped into the audio
    (f0 <= T - 25): a stamp at or past the end gave version 5 f0 > f1 and a crash. A window ends at
    the next section's CLAMPED start, so clamping a late stamp never leaves the previous window
    reaching past it. The last window ends at the end marker, else 12 s a line after its stamp."""
    cap = max(0, T - 25)

    def frame(ms):
        return min(cap, max(0, int((ms / 1000.0) / FRAME_SEC)))

    starts = [frame(lines[sec[0]].ref_ms if lines[sec[0]].ref_ms is not None else 0.0) for sec in sections]
    windows = []
    for k, sec in enumerate(sections):
        f0 = starts[k]
        if k + 1 < len(sections):
            end_f = starts[k + 1]
        else:
            head = lines[sec[0]].ref_ms
            end = ref_end_ms if ref_end_ms is not None else (head if head is not None else 0.0) + 12000.0 * len(sec)
            end_f = int((end / 1000.0) / FRAME_SEC)
        f1 = min(T, max(f0 + 25, end_f))
        windows.append((f0, f1))
    return windows


def first_pass(ctx):
    """Each section aligned alone inside its window, without priors (version 5's forced alignment):
    the unbiased evidence the stamp error model and the sparse line anchors read, and the result
    when the whole-song pass does not fit its budget. A window with no path or over its budget places
    nothing (the garbage replacement lays its lines out)."""
    lines, sections, windows = ctx["lines"], ctx["sections"], ctx["windows"]
    per_word = {}
    for (f0, f1), sec in zip(windows, sections):
        ci, ow = build_targets([(i, lines[i]) for i in sec], ctx["dictionary"], ctx["star_id"])
        try:
            per_word.update(window_align(ctx, f0, f1, ci, ow, ctx["reserve"]))
        except (RuntimeError, ValueError, IndexError):
            pass
    return per_word


def opener_leads(lines, sections, windows, per_word):
    """(frames from its stamp to the first letter, mean letter margin) of every stamped section's
    opener in the first pass: the evidence of the song's stamp error model."""
    out = []
    for (f0, _), sec in zip(windows, sections):
        if lines[sec[0]].ref_ms is None:
            continue
        ws = line_word_spans(per_word, lines, sec[0])
        chars = [sp for spans in ws for sp in spans]
        if chars:
            out.append((ws[0][0][0] - f0, sum(sp[3] for sp in chars) / len(chars)))
    return out


def plausible(pairs):
    """The (lead, margin) pairs whose lead is a plausible stamp error (REF LEAD_RANGE)."""
    lo, hi = REF["LEAD_RANGE"]
    if lo is None:
        return pairs
    return [(l, g) for l, g in pairs if lo / 0.02 <= l <= hi / 0.02]


def robust_median(pairs, margin, min_n):
    """The song's stamp lead in frames: the median lead of the plausible openers at least `margin`
    confident, lowering the bar (0.15, 0.05, any) until min_n of them count; 0 when even that finds
    fewer (then the stamps are taken at their word). Standard library only."""
    pairs = plausible(pairs)
    for m in (margin, 0.15, 0.05, -1.0):
        if m > margin:
            continue
        v = sorted(l for l, g in pairs if g >= m)
        if len(v) >= min_n:
            return float(v[len(v) // 2])
    return 0.0


def robust_mu_sigma(pairs, margin, min_n=5):
    """robust_median's cascade for the onset prior: (median lead, 1.4826 x the median absolute
    deviation, openers counted), or (0, None, 0) when fewer than min_n count at any margin."""
    pairs = plausible(pairs)
    for m in (margin, 0.15, 0.05, -1.0):
        if m > margin:
            continue
        v = sorted(l for l, g in pairs if g >= m)
        if len(v) >= min_n:
            mu = float(v[len(v) // 2])
            dev = sorted(abs(x - mu) for x in v)
            return mu, 1.4826 * float(dev[len(dev) // 2]), len(v)
    return 0.0, None, 0


def wide_pass(ctx, pad=50):
    """Each stamped section aligned alone in [stamp - pad, next stamp + pad): the opener's first
    word (signed lead, margin, extent, letters) per section."""
    lines, sections, windows = ctx["lines"], ctx["sections"], ctx["windows"]
    T = ctx["T"]
    first_word = {}
    for k, ((f0, f1), sec) in enumerate(zip(windows, sections)):
        if lines[sec[0]].ref_ms is None:
            continue
        g0, g1 = max(0, f0 - pad), min(T, f1 + pad)
        ci, ow = build_targets([(i, lines[i]) for i in sec], ctx["dictionary"], ctx["star_id"])
        try:
            if (g1 - g0) * (2 * len(ci) + 1) > REF["WIDE_CELLS"]:
                continue
            pw = window_align(ctx, g0, g1, ci, ow, ctx["reserve"])
        except (RuntimeError, ValueError, IndexError):
            continue
        ws = line_word_spans(pw, lines, sec[0])
        chars = [sp for spans in ws for sp in spans]
        if chars:
            w0 = ws[0]
            first_word[k] = (w0[0][0] - f0, sum(sp[3] for sp in w0) / len(w0), w0[-1][1] - w0[0][0], len(w0))
    return first_word


def replace_garbage_paths(lines, sections, windows, per_word, char_dur, lead):
    """
    Version 4: the path of each ref-mode line is kept UNLESS its shape says it is garbage (see
    garbage_reasons) or the aligner could not place it at all. Those lines are paced at the song's
    median rate from the one thing known to be true about them, and flagged estimated: a section
    opener from its stamp plus the song's stamp lead `lead` (frames; version 6 passes robust_median's,
    measured on at least LEAD_MIN_N openers, else 0), a line inside a sparse section from the end of
    the kept line before it. A run of replaced lines shares the room up to the next kept line (or the
    section's end) by character count.
    """
    replaced = 0
    for (f0, f1), sec in zip(windows, sections):
        stamped = lines[sec[0]].ref_ms is not None
        bad = {}
        for pos, i in enumerate(sec):
            if not any(not w.untimed for w in lines[i].words):
                continue
            ws = line_word_spans(per_word, lines, i)
            if not ws:
                bad[i] = ["unplaced"]
                continue
            late = ws[0][0][0] - (f0 + lead) if pos == 0 and stamped else None
            reasons = garbage_reasons(path_shape(ws, char_dur), late)
            if reasons:
                bad[i] = reasons
        pos = 0
        while pos < len(sec):
            if sec[pos] not in bad:
                pos += 1
                continue
            end = pos
            while end < len(sec) and sec[end] in bad:
                end += 1
            run = sec[pos:end]
            for i in run:
                for wi in range(len(lines[i].words)):
                    per_word.pop((i, wi), None)
            # the room: from the kept (or already paced) line before the run, or the stamp plus
            # the lead, to the next kept line, or the section's end
            before = [sp[1] for i in sec[:pos] for spans in line_word_spans(per_word, lines, i) for sp in spans]
            after = [sp[0] for i in sec[end:] if i not in bad for spans in line_word_spans(per_word, lines, i) for sp in spans]
            lo = max(before) if before else f0
            start = lo if before or not stamped else f0 + lead
            stop = min(after) if after else f1
            start = max(lo, min(start, stop - 10))
            counts = [max(1, sum(len(w.norm) for w in lines[i].words if not w.untimed)) for i in run]
            at = float(start)
            for i, n in zip(run, counts):
                nxt = at + (stop - start) * n / sum(counts)
                synthesize_line_spans(lines[i], i, int(round(at)), int(round(nxt)), char_dur, per_word)
                log(f"line {i + 1}: {'+'.join(bad[i])} path replaced by even pacing (estimated)")
                at = nxt
            replaced += len(run)
            pos = end
    if replaced:
        log(f"garbage paths replaced: {replaced} line(s); stamp lead {lead * FRAME_SEC * 1000:.0f} ms")


# --- the section piece (the plug-in boundary)

def section_expect(ctx, k):
    """The pacing prior's layout for section k (None when the section has no stamp, pacing is
    off, or the layout does not cover every letter)."""
    lines, sections, windows = ctx["lines"], ctx["sections"], ctx["windows"]
    sec = sections[k]
    f0, f1 = windows[k]
    if lines[sec[0]].ref_ms is None or PACING_PRIOR_WEIGHT <= 0:
        return None
    start = min(f0 + ctx["plead"], f1 - 10)
    counts = [max(1, sum(len(w.norm) for w in lines[i].words if not w.untimed)) for i in sec]
    expect, at = [], float(start)
    for i, n in zip(sec, counts):
        nxt = at + (f1 - start) * n / sum(counts)
        expect.extend(syl_even_letter_frames(lines[i], at, nxt, ctx["char_dur"], REF["SYL_PACE"], ctx["pyphen"]))
        at = nxt
    return expect


def section_band(ctx, k):
    """(lo, hi, first_hi): the band of section k's letters and of its first letter."""
    lines, sections, windows, T = ctx["lines"], ctx["sections"], ctx["windows"], ctx["T"]
    f0, f1 = windows[k]
    sec = sections[k]
    hi = min(T, f1 + ctx["spill_f"])
    stamped = lines[sec[0]].ref_ms is not None
    lo = max(0, f0 - ctx["line_left"].get(k, 0)) if stamped else f0
    return lo, hi, min(hi, f1)


def softwall_piece(ctx, k):
    """Section k as the whole-song pass sees it: its lines' letters, a '*' after each line;
    letters walled to [lo, hi) (the first letter to [lo, f1)); pacing, onset and LU priors."""
    lines, sections, windows = ctx["lines"], ctx["sections"], ctx["windows"]
    sec = sections[k]
    f0, f1 = windows[k]
    labels, owners = [], []
    for i in sec:
        for wi, w in enumerate(lines[i].words):
            for ch in w.norm:
                labels.append(ctx["dictionary"][ch])
                owners.append((i, wi))
        labels.append(ctx["star_id"])
        owners.append(None)
    n_let = sum(1 for o in owners if o is not None)
    lo, hi, first_hi = section_band(ctx, k)
    stamped = lines[sec[0]].ref_ms is not None
    expect = section_expect(ctx, k)
    if expect is not None and len(expect) != n_let:
        expect = None
    exp_arr = np.asarray(expect, dtype=np.float64) if expect is not None else None
    q_lo = np.full(n_let, lo, dtype=np.int64)
    q_hi = np.full(n_let, hi, dtype=np.int64)
    ub = ctx.get("unst_band_s")
    if ub and not stamped and n_let:
        # over budget only (joint_banded): an unstamped section's letters are walled to the whole
        # window, which no sparse line band narrows; keep each within ub seconds of an even letter share
        Wf = int(round(ub / FRAME_SEC))
        cen = lo + (hi - lo) * (np.arange(n_let) + 0.5) / n_let
        q_lo = np.maximum(lo, (cen - Wf).astype(np.int64))
        q_hi = np.maximum(q_lo + 1, np.minimum(hi, np.ceil(cen + Wf).astype(np.int64)))
    if n_let:
        q_hi[0] = min(q_hi[0], first_hi)
    onset = None
    if REF["ONSET_S"] > 0 and stamped and n_let:
        onset = (f0 + ctx["line_mu"].get(k, ctx["mu_f"]), REF["ONSET_S"] * ctx["sig_f"])
    upen = ctx["lu_pen"]
    W, TOL, CAP, FS = PACING_PRIOR_WEIGHT, PACING_PRIOR_TOL_S, PACING_PRIOR_CAP_S, FRAME_SEC

    def prior_fn(t0, t1, pos):
        tt = np.arange(t0, t1)
        if exp_arr is not None:
            t = tt.astype(np.float64)[:, None]
            excess = np.clip(np.abs(t - exp_arr[pos][None, :]) * FS - TOL, 0.0, CAP)
            v = ((-W) * excess).astype(np.float32)
        else:
            v = np.zeros((t1 - t0, len(pos)), dtype=np.float32)
        if onset is not None and pos[0] == 0:
            rows = (tt >= lo) & (tt < first_hi)
            if rows.any():
                z = (tt[rows].astype(np.float64) - onset[0]) / onset[1]
                v[rows, 0] = v[rows, 0] + (-np.minimum(0.5 * z * z, REF["ONSET_CAP"])).astype(np.float32)
        if upen is not None:
            v -= upen[t0:t1, None]
        off = (tt[:, None] < q_lo[pos][None, :]) | (tt[:, None] >= q_hi[pos][None, :])
        v[off] = NEG
        return v

    return ctc_piece(labels, owners, q_lo, q_hi, prior_fn, ctx["star_id"])


def letters_of(line):
    return max(1, sum(len(w.norm) for w in line.words if not w.untimed))


def sparse_boundaries(ctx, idx, start, end):
    """Expected start frame of each line idx[q] (the section's line boundaries): the stamp (plus lead) and every
    line the first pass heard confidently (margin >= ANCH_M) anchor; the others are spread between
    the anchors around them by letters + LSH_K. Monotone."""
    lines = ctx["lines"]
    counts = [letters_of(lines[i]) for i in idx]
    K = len(idx)
    w = [c + REF["LSH_K"] for c in counts]
    anchors = [(0, float(start))]
    for q in range(1, K):
        ws = line_word_spans(ctx["first"], lines, idx[q])
        if ws and ctx["margin"](idx[q]) >= REF["ANCH_M"]:
            anchors.append((q, float(ws[0][0][0])))
    anchors.append((K, float(end)))
    out = [float(start)]
    for q in range(1, K):
        lo = max(a for a in anchors if a[0] <= q)
        hi = min((a for a in anchors if a[0] > q), key=lambda a: a[0])
        if lo[0] == q:
            out.append(max(out[-1], lo[1]))
            continue
        frac = sum(w[lo[0]:q]) / max(1e-9, sum(w[lo[0]:hi[0]]))
        out.append(max(out[-1], lo[1] + (hi[1] - lo[1]) * frac))
    return out


def letter_spacing_costs(same_label):
    """
    Letter spacing inside a sparse section's lines: the log score of entering a letter from the
    previous letter of its line after 0, 1, .. len(SPACE) - 1 one-frame blanks, -SPACE[i] (a letter
    entered after more blank frames, through the self-looping blank, pays nothing). Two identical
    labels get no direct edge at all (NEG): CTC must separate them by a blank. Standard library only.
    """
    sp = [float(x) for x in REF["SPACE"]]
    return [NEG if same_label else -sp[0]] + [-c for c in sp[1:]]


def line_gap_costs(prev_letters, letters):
    """
    The soft minimum gap between two lines of a sparse section: what starting the next line after
    i = 1 .. GM - 1 frames of '*' costs, GP (1 - i / GM) nats, with GP scaled by min(1, the shorter
    adjacent line's letters / GP_L0) so two short lines may sit closer. After GM frames it is free.
    Standard library only.
    """
    m = max(1, int(REF["GM"]))
    gp = float(REF["GP"])
    if REF["GP_L0"]:
        gp *= min(1.0, min(prev_letters, letters) / float(REF["GP_L0"]))
    return [gp * (1.0 - gi / m) for gi in range(1, m)]


def sparse_piece(ctx, k):
    """A stamped section of 2+ lines as the sparse section graph, inside the whole-song chain:

      line 1: c1 [s1..sK] b c2 ... cn | G1..Gm | line 2: ... | TG

    c = a letter (self-loop), s = a one-frame blank, b = a self-looping blank, G = one-frame '*'
    states (Gm self-loops), TG = the closing '*'. A letter entered straight from the previous letter
    of its line costs SPACE[0] (only when the two labels differ), after i blank frames SPACE[i],
    after K+1 or more nothing. The next line may start after i < m gap frames at GP (1 - i/m).
    Frame scores: the model's log prob; on letters v5's pacing prior laid out from the lsh line
    boundaries, LU off at unvoiced frames, the section band [left wall, next stamp + spill), the
    opener's onset prior and first_hi (the softwall treatment of a section opener)."""
    lines, sections, windows = ctx["lines"], ctx["sections"], ctx["windows"]
    sec = sections[k]
    f0, f1 = windows[k]
    dic, star = ctx["dictionary"], ctx["star_id"]
    LL = []
    for i in sec:
        letters = [(dic[ch], (i, wi)) for wi, w in enumerate(lines[i].words) if not w.untimed for ch in w.norm]
        if letters:
            LL.append((i, letters))
    if lines[sec[0]].ref_ms is None or not LL:
        return softwall_piece(ctx, k)
    idx = [i for i, _ in LL]
    FS = FRAME_SEC
    lo_b, hi_b, first_hi = section_band(ctx, k)
    start = min(f0 + ctx["plead"], f1 - 10)
    bnds = sparse_boundaries(ctx, idx, start, f1)
    char_dur = ctx["char_dur"]
    expect = []
    for q, i in enumerate(idx):
        at = bnds[q]
        nxt = bnds[q + 1] if q + 1 < len(idx) else f1
        expect.extend(syl_even_letter_frames(lines[i], at, max(nxt, at + 1), char_dur, REF["SYL_PACE"],
                                             ctx["pyphen"]))
    # per-line bands (resources): within LINE_BAND_S of the layout's or the first pass's place
    band = {}
    band_s = ctx.get("line_band_s", REF["LINE_BAND_S"])
    if band_s:
        W = int(round(band_s / FS))
        for q, i in enumerate(idx):
            c0 = bnds[q]
            c1 = bnds[q + 1] if q + 1 < len(idx) else f1
            ws = line_word_spans(ctx["first"], lines, i)
            if ws:
                c0, c1 = min(c0, ws[0][0][0]), max(c1, ws[-1][-1][1])
            band[i] = (int(c0) - W, int(math.ceil(c1)) + W)

    NB = len(REF["SPACE"]) - 1               # one-frame blanks between two letters of a line
    m = max(1, int(REF["GM"]))
    lab, owner, lo, hi, stay, skip = [], [], [], [], [], []
    jumps = {}
    gap_g = ([], [], [])
    let_g = ([], [], [])
    let_state = []
    q_lo, q_hi = [], []

    def add(x, own, a=0, b=BIGF, st=0.0, sk=NEG):
        lab.append(x)
        owner.append(own)
        lo.append(a)
        hi.append(b)
        stay.append(st)
        skip.append(sk)
        return len(lab) - 1

    pending = []
    prev_n = None
    for q, (i, letters) in enumerate(LL):
        if q > 0:
            gap = line_gap_costs(prev_n, len(letters))
            pending = []
            for gi in range(1, m + 1):
                s = add(star, None, st=0.0 if gi == m else NEG)
                if gi < m:
                    pending.append((s, gap[gi - 1]))
        l_lo, l_hi = lo_b, hi_b
        if i in band:
            l_lo, l_hi = max(lo_b, band[i][0]), min(hi_b, band[i][1])
            if l_hi - l_lo < 2 * len(letters) + 2:   # never narrower than the line can use
                l_lo, l_hi = lo_b, hi_b
        prev_c = None
        for j, (x, own) in enumerate(letters):
            a_, b_ = l_lo, l_hi
            if not let_state:
                b_ = min(b_, first_hi)
            s = add(x, own, a_, b_)
            q_lo.append(a_)
            q_hi.append(b_)
            let_state.append(s)
            if j == 0 and pending:
                far = [(p, -c) for p, c in pending if s - p >= 3]
                for p, c in pending:
                    if s - p == 2:
                        skip[s] = -c
                if far:
                    gap_g[0].append(s)
                    gap_g[1].append([p for p, _ in far])
                    gap_g[2].append([c for _, c in far])
            if prev_c is not None:
                # entries: from b by step (free); from s_i after i blank frames; from prev_c direct
                srcs = [(prev_c + bi, c) for bi, c in enumerate(letter_spacing_costs(x == lab[prev_c]))]
                longs = []
                for src, c in srcs:
                    d = s - src
                    if d == 2:
                        skip[s] = c
                    elif d >= 3:
                        longs.append((src, c))
                if NB <= 3:
                    for src, c in longs:
                        jumps.setdefault(s - src, {})[s] = c
                else:
                    let_g[0].append(s)
                    let_g[1].append([src for src, _ in longs])
                    let_g[2].append([c for _, c in longs])
            if j + 1 < len(letters):
                for _ in range(NB):
                    add(0, None, st=NEG)
                add(0, None, st=0.0)
            prev_c = s
        prev_n = len(letters)
    add(star, None)
    n = len(lab)
    jarr = {}
    for d, items in jumps.items():
        arr = np.full(n, NEG, dtype=np.float32)
        for s, c in items.items():
            arr[s] = c
        jarr[d] = arr
    groups = {}
    for key, g in (("gap", gap_g), ("let", let_g)):
        if g[0]:
            W_ = max(len(x) for x in g[1])
            gs = [x + [d] * (W_ - len(x)) for d, x in zip(g[0], g[1])]
            gc = [x + [NEG] * (W_ - len(x)) for x in g[2]]
            groups[key] = (g[0], gs, gc)

    labA = np.asarray(lab, dtype=np.int64)
    st2q = np.full(n, -1, dtype=np.int64)
    st2q[np.asarray(let_state)] = np.arange(len(let_state))
    exp_arr = np.asarray(expect, dtype=np.float64) if len(expect) == len(let_state) else None
    q_lo = np.asarray(q_lo, dtype=np.int64)
    q_hi = np.asarray(q_hi, dtype=np.int64)
    onset = None
    if REF["SP_ONSET"] and REF["ONSET_S"] > 0:
        onset = (f0 + ctx["line_mu"].get(k, ctx["mu_f"]), REF["ONSET_S"] * ctx["sig_f"])
    upen = ctx["sp_lu_pen"]
    W = float(REF["SP_PW"])
    TOL, CAP = PACING_PRIOR_TOL_S, PACING_PRIOR_CAP_S

    def emit(lp, t0, t1, a, b):
        E = lp[t0:t1][:, labA[a:b]]
        qs = st2q[a:b]
        sel = qs >= 0
        tt = np.arange(t0, t1)
        if sel.any():
            qv = qs[sel]
            cols = np.nonzero(sel)[0]
            if exp_arr is not None and W > 0:
                t = tt.astype(np.float64)[:, None]
                excess = np.clip(np.abs(t - exp_arr[qv][None, :]) * FS - TOL, 0.0, CAP)
                v = ((-W) * excess).astype(np.float32)
            else:
                v = np.zeros((t1 - t0, len(qv)), dtype=np.float32)
            if onset is not None and qv[0] == 0:
                rows = (tt >= lo_b) & (tt < first_hi)
                if rows.any():
                    z = (tt[rows].astype(np.float64) - onset[0]) / onset[1]
                    v[rows, 0] = v[rows, 0] + (-np.minimum(0.5 * z * z, REF["ONSET_CAP"])).astype(np.float32)
            if upen is not None:
                v -= upen[t0:t1, None]
            off = (tt[:, None] < q_lo[qv][None, :]) | (tt[:, None] >= q_hi[qv][None, :])
            v[off] = NEG
            E[:, cols] = E[:, cols] + v
        return E

    return Piece(labA, owner, lo, hi, skip, emit, stay=stay, step=None, jumps=jarr, groups=groups)


def section_piece(ctx, k):
    if len(ctx["sections"][k]) > 1 and REF["SPARSE"]:
        return sparse_piece(ctx, k)
    return softwall_piece(ctx, k)


def joint_banded(ctx):
    """The whole-song pass. When it does not fit the budget and the song has sparse sections, the
    per-line bands of those sections are halved (down to 5 s) and the pass is tried again."""
    star = ctx["star_id"]
    band_s = REF["LINE_BAND_S"]
    sparse = REF["SPARSE"] and any(len(sec) > 1 for sec in ctx["sections"])
    unst = any(ctx["lines"][sec[0]].ref_ms is None for sec in ctx["sections"])
    ub = None
    while True:
        ctx["line_band_s"] = band_s
        ctx["unst_band_s"] = ub
        lab0, sk0 = fixed_piece([star])
        parts = [free_piece(lab0, sk0)]
        hook = ctx.get("emit_hook")     # version 10, --evidence fused only (fused_ep_hook)
        for k in range(len(ctx["sections"])):
            parts.append(section_piece(ctx, k) if hook is None else hook(section_piece(ctx, k)))
        parts.append(free_piece([0], [NEG]))
        chain = Chain(parts)
        path, stats = decode_chain(chain, ctx["lp"], 0, ctx["T"], allow=lambda cells: spend(ctx, cells))
        ctx["joint_stats"] = stats
        if path is None and stats["mode"] == "over_budget":
            if sparse and band_s and band_s / 2 >= 5.0:
                band_s = band_s / 2
                continue
            # a long unstamped section (lyrics before the first stamp) walls its letters to its whole
            # window: band them around an even letter share, narrowing until the pass fits
            if unst:
                ub = REF["UNST_BAND_S"] if ub is None else ub / 2
                if ub >= REF["UNST_BAND_MIN_S"]:
                    ctx["joint_unst_band"] = ub
                    continue
        break
    if path is None:
        return None
    return spans_from_path(chain, path, 0, ctx["log_probs"], ctx["frame_max"])


# --- safety

def even_fallback(lines, sections, windows, T, char_dur=4.0):
    """Every alignable line paced evenly inside its section window (clamped to the audio)."""
    per_word = {}
    for (f0, f1), sec in zip(windows, sections):
        idx = [i for i in sec if any(not w.untimed for w in lines[i].words)]
        if not idx:
            continue
        counts = [max(1, sum(len(w.norm) for w in lines[i].words if not w.untimed)) for i in idx]
        at = float(f0)
        for i, n in zip(idx, counts):
            nxt = at + (f1 - f0) * n / sum(counts)
            synthesize_line_spans(lines[i], i, int(round(at)), int(round(nxt)), char_dur, per_word)
            at = nxt
    return per_word


def sanitize(lines, per_word, T):
    """Every span inside the audio, and word starts that validate_and_repair can nudge apart
    without passing the end of the song. Touches nothing on a well-formed result."""
    if T <= 0:
        return per_word
    keys = [(li, wi) for li, ln in enumerate(lines) for wi, w in enumerate(ln.words)
            if not w.untimed and per_word.get((li, wi))]
    for key in keys:
        spans = per_word[key]
        fixed = []
        for sp in spans:
            a = min(max(0, int(sp[0])), T - 1)
            b = min(max(int(sp[1]), a + 1), T)
            fixed.append((a, b) + tuple(sp[2:]))
        if fixed != spans:
            per_word[key] = fixed
    # word starts in lyric order: a word that starts before an earlier word (a garbage-replaced or
    # even-fallback line laid out from a clamped stamp, out-of-order stamps) would otherwise be put
    # back in order only by validate_and_repair's 1 ms nudges, a pile of words. Each run of such
    # words is spread evenly between the latest earlier start and the next word in order.
    starts = [per_word[k][0][0] for k in keys]
    j = 0
    run_max = -1
    while j < len(keys):
        if starts[j] >= run_max:
            run_max = starts[j]
            j += 1
            continue
        e = j
        while e < len(keys) and starts[e] < run_max:
            e += 1
        lo = run_max
        hi = starts[e] if e < len(keys) else T - 1
        hi = max(hi, lo)
        m = e - j
        for q in range(m):
            s = int(lo + (hi - lo) * (q + 1) / (m + 1))
            key = keys[j + q]
            spans = per_word[key]
            d = s - spans[0][0]
            per_word[key] = [(min(T - 1, a + d), min(T, max(b + d, min(T - 1, a + d) + 1))) + tuple(sp[2:])
                             for sp in spans for a, b in [sp[:2]]]
        j = e
    # simulate validate_and_repair's +1 ms nudges; if they would pass the last frame, spread the
    # words evenly over the audio (only when lyrics are far denser than the audio can hold)
    prev = -1
    limit = int(round((T - 1) * FRAME_SEC * 1000.0))
    over = False
    for key in keys:
        ms = int(round(per_word[key][0][0] * FRAME_SEC * 1000.0))
        ms = max(ms, prev + 1)
        prev = ms
        if ms > limit:
            over = True
            break
    if over:
        n = len(keys)
        for j, key in enumerate(keys):
            s = int(j * (T - 1) / max(1, n))
            per_word[key] = [(s, s + 1, 0.0, 0.0) for _ in per_word[key]]
    return per_word


def left_walls(fw, char_dur, sig_f, stamped):
    """
    The per-section left walls of the stamp error model, from the wide pass's openers
    fw = {section: (signed lead in frames, margin, extent, letters) of its first word}: (line_left =
    {section: frames the band opens before the stamp}, line_mu = {section: the onset prior's centre
    relative to the stamp}). A section whose opener is heard confidently (LW_MARGIN, and not spread
    over more than LW_WORD x its letters x char_dur) at least LW_MIN frames before its stamp opens by
    that much + LW_PAD (at most WALL_MAX). stamped: the stamped sections' indices, in order, which
    the late-stamp model below opens. Standard library only.
    """
    line_left, line_mu = {}, {}
    for k, (l, g, ext, nl) in fw.items():
        if REF["LW_WORD"] > 0 and ext > REF["LW_WORD"] * nl * char_dur:
            g = -1.0
        if g >= REF["LW_MARGIN"] and -l >= REF["LW_MIN"]:
            line_left[k] = min(int(round(REF["WALL_MAX"] / FRAME_SEC)), int(-l) + REF["LW_PAD"])
            if REF["LW_CENTER"]:
                line_mu[k] = float(max(l, -line_left[k]))
    if REF["LATE_FIX"]:
        # SONG-LEVEL LATE STAMPS. The first pass cannot see a negative lead (its windows start at
        # the stamps), so robust_median only ever measures early stamps; the wide pass (which
        # starts 1 s before each stamp) can. When the confident wide-pass openers (the per-line
        # wall's own filters) say the song's stamps are late, open every stamped section's left
        # wall by that much (plus LW_PAD and the song's sigma, at most LATE_MAX) and centre its
        # onset prior there. A per-line wall already wider, or already centred, is kept.
        late = sorted(l for (l, g, ext, nl) in fw.values()
                      if g >= REF["LW_MARGIN"] and not (REF["LW_WORD"] > 0 and ext > REF["LW_WORD"] * nl * char_dur))
        if len(late) >= REF["LATE_MIN_N"]:
            med = float(late[len(late) // 2])
            if -med >= REF["LW_MIN"]:
                wall = min(int(round(REF["LATE_MAX"] / FRAME_SEC)), int(-med) + REF["LW_PAD"] + int(round(sig_f)))
                for k in stamped:
                    if line_left.get(k, 0) < wall:
                        line_left[k] = wall
                        if REF["LW_CENTER"] and k not in line_mu:
                            line_mu[k] = max(med, -wall)
    return line_left, line_mu


def ref_context(lines, ref_end_ms, log_probs, dictionary, star_id, voiced, pyphen_dic="en_US"):
    """The stamped decoder's per-call context: the sections, their windows, the emissions in both
    forms and the cell budget, with the joint pass's share reserved. Shared by align_ref and the
    estimated vocal mode's first pass, which reads the song's pace and stamp lead off it."""
    T = log_probs.size(0)
    lp = log_probs.detach().cpu().numpy()   # a view; never written
    sections = ref_sections(lines)
    windows = window_bounds(lines, sections, ref_end_ms, T)
    v = voiced_bool(voiced, T)
    ctx = {"lines": lines, "sections": sections, "windows": windows, "T": T,
           "log_probs": log_probs, "lp": lp, "frame_max": log_probs.max(dim=-1).values,
           "dictionary": dictionary, "star_id": star_id, "budget": float(REF["CELL_BUDGET"]),
           "pyphen": pacing_pyphen(pyphen_dic),
           # the letter cost at unvoiced frames: softwall pieces (LU) and sparse sections (SP_LU)
           "lu_pen": unvoiced_letter_cost(v, REF["LU"], np.float32) if REF["LU"] else None,
           "sp_lu_pen": unvoiced_letter_cost(v, REF["SP_LU"], np.float32) if REF["SP_LU"] else None}
    # the joint pass matters most: the window passes may not eat the cells it will need
    est = sum((f1 - f0 + 70) * (2 * sum(len(w.norm) for i in sec for w in lines[i].words) + 2 * len(sec) + 1)
              for (f0, f1), sec in zip(windows, sections))
    ctx["reserve"] = float(min(est, REF["CELL_LIMIT"]))
    return ctx


def align_ref(lines, ref_end_ms, log_probs, dictionary, star_id, voiced, pyphen_dic="en_US", emit_hook=None):
    """
    Any stamped file: the STAMPED decoder (see the section comment above). Works in float32 on the
    emission tensor and reads prob and margin off it. May raise; align_ref_mode is the entry point
    that never does. pyphen_dic: see pacing_pyphen. emit_hook (version 10, the fused path's emission
    product): Piece -> Piece, applied to every section piece of the whole-song pass; None (always, on
    the default path) leaves the pass exactly as version 9 runs it.
    """
    ctx = ref_context(lines, ref_end_ms, log_probs, dictionary, star_id, voiced, pyphen_dic)
    if emit_hook is not None:
        ctx["emit_hook"] = emit_hook
    sections, windows = ctx["sections"], ctx["windows"]
    per_word = first_pass(ctx)
    char_dur = median_char_dur_frames(per_word, lines)
    pairs = opener_leads(lines, sections, windows, per_word)
    lead = robust_median(pairs, REF["LEAD_MARGIN"], REF["LEAD_MIN_N"])
    lead_s = lead * FRAME_SEC
    spill_s = max(0.0, lead_s - REF["X"])
    mu_f, sig_f, _ = robust_mu_sigma(pairs, REF["ONSET_MARGIN"], REF["ONSET_MIN_N"])
    if sig_f is None:
        sig_f = REF["SIG_CEIL"] / FRAME_SEC
    sig_f = min(max(sig_f, REF["SIG_FLOOR"] / FRAME_SEC), REF["SIG_CEIL"] / FRAME_SEC)
    line_left, line_mu = {}, {}
    if REF["LW"]:
        stamped = [k for k, sec in enumerate(sections) if lines[sec[0]].ref_ms is not None]
        line_left, line_mu = left_walls(wide_pass(ctx), char_dur, sig_f, stamped)
    log(f"stamp model: lead {lead * FRAME_SEC * 1000:.0f} ms (onset {mu_f * FRAME_SEC * 1000:.0f} ms, "
        f"sigma {sig_f * FRAME_SEC * 1000:.0f} ms), left walls open on {len(line_left)} of {len(sections)} section(s)")
    ctx.update(char_dur=char_dur, plead=lead, spill_f=int(round(spill_s / FRAME_SEC)),
               mu_f=mu_f, sig_f=sig_f, line_left=line_left, line_mu=line_mu)
    first = dict(per_word)
    margins = {}

    def margin(i):
        if i not in margins:
            margins[i] = line_margin_of(first, lines, i)
        return margins[i]
    ctx.update(first=first, margin=margin)
    joint = joint_banded(ctx)
    if joint is not None:
        per_word = joint
    else:
        log("whole-song pass over its budget or without a path; the per-section first pass is kept")
    char_dur2 = median_char_dur_frames(per_word, lines)
    replace_garbage_paths(lines, sections, windows, per_word, char_dur2, max(0.0, lead))
    return per_word


# --------------------------------------------------------------------------
# Anchoring entry points (main calls exactly these)
# --------------------------------------------------------------------------

def align_ref_mode(lines, ref_end_ms, log_probs, dictionary, star_id, voiced, char_dur_holder=None,
                   pyphen_dic="en_US", emit_hook=None):
    """
    --anchors ref (a stamped file, fully or sparsely): the version 6 STAMPED decoder. Never raises:
    on any failure every section is paced evenly inside its (clamped) window and flagged estimated
    (REF RAISE lets the exception out instead, for tests). sanitize then keeps every span inside the
    audio and the word starts in lyric order, so validate_and_repair's 1 ms nudges never reorder
    words. char_dur_holder, when a list, receives the song's median letter length (version 5's
    signature; nothing downstream reads it). pyphen_dic: see pacing_pyphen. emit_hook: see align_ref.
    """
    T = log_probs.size(0)
    try:
        if star_id is None:
            raise RuntimeError("no '*' in the dictionary")
        per_word = align_ref(lines, ref_end_ms, log_probs, dictionary, star_id, voiced, pyphen_dic,
                             emit_hook=emit_hook)
    except Exception as exc:
        if REF["RAISE"]:
            raise
        log(f"stamped decoder failed ({type(exc).__name__}: {exc}); every section paced evenly (estimated)")
        sections = ref_sections(lines)
        windows = window_bounds(lines, sections, ref_end_ms, T)
        per_word = even_fallback(lines, sections, windows, T)
    per_word = sanitize(lines, per_word, T)
    if char_dur_holder is not None:
        char_dur_holder.append(median_char_dur_frames(per_word, lines))
    return per_word


def even_from_stamps(lines, sections, windows, char_dur, lead):
    """
    The estimated vocal mode's layout (version 7): every line paced evenly at the song's letter
    length `char_dur` (frames) from where its section opens, its stamp plus the song's stamp lead
    `lead` (frames; the leading unstamped section opens at its window, the top of the song), and
    squeezed into its window when it would not fit (synthesize_line_spans). The lines of a sparse
    section share the room from that start to the next stamp by letter count, as even_fallback
    shares it. Every placed line is flagged estimated. Standard library only.
    """
    per_word = {}
    for (f0, f1), sec in zip(windows, sections):
        idx = [i for i in sec if any(not w.untimed for w in lines[i].words)]
        if not idx:
            continue
        start = f0 + lead if lines[sec[0]].ref_ms is not None else f0
        start = max(f0, min(start, f1 - 10))
        counts = [max(1, sum(len(w.norm) for w in lines[i].words if not w.untimed)) for i in idx]
        at = float(start)
        for i, n in zip(idx, counts):
            nxt = at + (f1 - start) * n / sum(counts)
            synthesize_line_spans(lines[i], i, int(round(at)), int(round(nxt)), char_dur, per_word)
            at = nxt
    return per_word


def align_estimated_mode(lines, ref_end_ms, log_probs, dictionary, star_id, voiced, pyphen_dic="en_US"):
    """
    --vocal-mode estimated (version 7, backlog 354): the mapper's choice for a song whose vocals the
    acoustic model cannot follow (screamed, effect-heavy, Shinigiwa-class), never a default and never
    an automatic fallback. No CTC path is kept: every stamped line is paced evenly from its stamp
    plus the song's stamp lead (even_from_stamps). The emissions are still read once, by the stamped
    decoder's unbiased first pass, for the two song-level numbers the layout needs and nothing else:
    the median letter length and the robust stamp lead (robust_median over the confident section
    openers, as the garbage-path replacement uses it, floored at 0). Without them (80 ms a letter, no
    lead) it loses 4 to 25 points pooled and most of its Shinigiwa gain. Its value tracks stamp
    quality; see the module docstring's version 7 entry for the numbers. Never raises: when the
    first pass fails, the layout runs at 80 ms a letter and no lead.
    """
    T = log_probs.size(0)
    char_dur, lead = 4.0, 0.0
    try:
        if star_id is None:
            raise RuntimeError("no '*' in the dictionary")
        ctx = ref_context(lines, ref_end_ms, log_probs, dictionary, star_id, voiced, pyphen_dic)
        first = first_pass(ctx)
        char_dur = median_char_dur_frames(first, lines)
        lead = max(0.0, robust_median(opener_leads(lines, ctx["sections"], ctx["windows"], first),
                                      REF["LEAD_MARGIN"], REF["LEAD_MIN_N"]))
    except Exception as exc:
        if REF["RAISE"]:
            raise
        log(f"first pass failed ({type(exc).__name__}: {exc}); pacing at 80 ms a letter with no stamp lead")
    sections = ref_sections(lines)
    windows = window_bounds(lines, sections, ref_end_ms, T)
    log(f"estimated vocals: every line paced evenly from its stamp; stamp lead {lead * FRAME_SEC * 1000:.0f} ms, "
        f"{char_dur * FRAME_SEC * 1000:.0f} ms a letter")
    per_word = even_from_stamps(lines, sections, windows, char_dur, lead)
    return sanitize(lines, per_word, T)


def align_auto_mode(lines, log_probs, dictionary, star_id, voiced, char_dur_holder=None, masks=None):
    """
    --anchors auto (plain lyrics): the version 6 AUTO decoder (align_auto), which never raises and
    flags evidence-free lines estimated. char_dur_holder as in align_ref_mode.
    """
    info = {}
    per_word = align_auto(lines, log_probs, dictionary, star_id, voiced, info, masks=masks)
    parts = []
    if "pace" in info:
        parts.append(f"pace {info['pace'] * FRAME_SEC * 1000:.0f} ms a letter")
    if "band" in info:
        parts.append("exact decode" if info["band"] is None else f"band +-{info['band']} targets")
    if info.get("uniq"):
        parts.append("the lyrics repeat almost no line, so the voiced '*' is free")
    if info.get("guard") is True:
        parts.append("compaction guard: edge bonus dropped")
    if "fallback" in info:
        parts.append(f"even layout ({info['fallback']})")
    n_est = sum(1 for ln in lines if ln.estimated)
    log(f"auto decoder: {'; '.join(parts) or 'nothing to decode'}; {n_est} of {len(lines)} lines estimated")
    if char_dur_holder is not None:
        char_dur_holder.append(median_char_dur_frames(per_word, lines))
    return per_word


# --------------------------------------------------------------------------
# Version 6 self-tests (standard library only, like the others: `--self-test` runs every one)
# --------------------------------------------------------------------------

def _check_all(title, cases):
    """cases: [(name, got, want)]; prints the failures and a summary line, returns an exit code."""
    failed = [(name, got, want) for name, got, want in cases if got != want]
    for name, got, want in failed:
        print(f"FAIL {name}: got {got}, expected {want}")
    print(f"{title} self-test: {len(cases) - len(failed)}/{len(cases)}")
    return 1 if failed else 0


def self_test_even_letters() -> int:
    """Pins even_letter_frames, the letter-even layout under the pacing prior (at REF SYL_PACE 0)."""
    def line(*norms):
        return Line(display="x", words=[Word(display=n, norm=n) for n in norms])

    # 4 frames a letter, 4 frames between words; a window too short squeezes, a long one does not stretch
    return _check_all("even letters", [
        ("even: roomy window", even_letter_frames(line("ab", "c"), 10, 100, 4.0), [10.0, 14.0, 22.0]),
        ("even: squeezed to half", even_letter_frames(line("ab", "c"), 0, 14, 8.0), [0.0, 4.0, 10.0]),
        ("even: never under 10 frames", even_letter_frames(line("ab", "c"), 0, 4, 4.0), [0.0, 2.5, 7.5]),
        ("even: untimed words skipped", even_letter_frames(
            Line(display="x", words=[Word(display="ab", norm="ab"), Word(display="?", untimed=True),
                                     Word(display="c", norm="c")]), 0, 100, 4.0), [0.0, 4.0, 12.0]),
        ("even: nothing alignable", even_letter_frames(line(""), 0, 100, 4.0), []),
    ])


def self_test_estimated() -> int:
    """Pins even_from_stamps, the estimated vocal mode's layout: word start frames per line."""
    def line(ref, *norms):
        return Line(display="x", ref_ms=ref, words=[Word(display=n, norm=n) for n in norms])

    def starts(lines, sections, windows, char_dur, lead):
        pw = even_from_stamps(lines, sections, windows, char_dur, lead)
        return [[pw[(li, wi)][0][0] for wi in range(len(ln.words)) if (li, wi) in pw] for li, ln in enumerate(lines)]

    two = [line(0.0, "ab", "c"), line(2000.0, "d")]
    sparse = [line(0.0, "ab"), line(None, "cd")]
    flagged = [line(0.0, "ab")]
    even_from_stamps(flagged, [[0]], [(0, 100)], 4.0, 0.0)

    def written(mark):
        """The "estimated" values of timing.json for a flagged and an unflagged line, whether the other keys are
        there, and the lines' own flags after it, with MARK_ESTIMATED = mark"""
        global MARK_ESTIMATED
        import tempfile

        saved, MARK_ESTIMATED = MARK_ESTIMATED, mark
        lines = [flagged[0], line(2000.0, "cd")]
        try:
            with tempfile.TemporaryDirectory() as tmp:
                write_outputs(Path(tmp), "song", "song.mp3", lines, 5000, {})
                got = json.loads((Path(tmp) / "song.timing.json").read_text(encoding="utf-8"))["lines"]
        finally:
            MARK_ESTIMATED = saved
        return [ln.get("estimated") for ln in got], [sorted(set(ln) - {"estimated"}) for ln in got], [ln.estimated for ln in lines]

    keys = [["end_ms", "margin", "ref_ms", "start_ms", "text", "words"]] * 2
    return _check_all("estimated", [
        # 4 frames a letter and 4 between words, from the stamp plus the lead
        ("estimated: stamp + lead", starts(two, [[0], [1]], [(0, 100), (100, 200)], 4.0, 5.0), [[5, 17], [105]]),
        ("estimated: no lead", starts(two, [[0], [1]], [(0, 100), (100, 200)], 4.0, 0.0), [[0, 12], [100]]),
        # a lead that leaves no room starts 10 frames before the next stamp and squeezes the line
        ("estimated: squeezed", starts([line(0.0, "ab", "c")], [[0]], [(0, 20)], 4.0, 15.0), [[10, 18]]),
        # the leading unstamped section opens at the top of the song, never at a lead
        ("estimated: unstamped opener", starts([line(None, "ab")], [[0]], [(0, 100)], 4.0, 5.0), [[0]]),
        # a sparse section's lines share the window by letter count
        ("estimated: sparse section", starts(sparse, [[0, 1]], [(0, 100)], 4.0, 0.0), [[0], [50]]),
        ("estimated: flagged", flagged[0].estimated, True),
        ("estimated: the mark in timing.json", written(True), ([True, None], keys, [True, False])),
        ("estimated: no mark in timing.json, all else as it was", written(False), ([None, None], keys, [True, False])),
    ])


def self_test_spacing() -> int:
    """Pins the sparse section graph's costs: letter spacing (REF SPACE) and the soft minimum gap
    between two lines (REF GM, GP, GP_L0)."""
    def r(xs):
        return [round(x, 9) for x in xs]

    gap = line_gap_costs(12, 30)                         # both lines longer than GP_L0: the full GP
    return _check_all("spacing", [
        ("letters: straight from a different letter", letter_spacing_costs(False), [-2.0, -0.75, -0.3]),
        ("letters: no direct edge between identical letters", letter_spacing_costs(True)[0], float("-inf")),
        ("letters: identical letters after blanks", letter_spacing_costs(True)[1:], [-0.75, -0.3]),
        ("gap: one cost per frame short of GM", len(gap), 19),
        ("gap: GP (1 - i / GM)", r([gap[0], gap[9], gap[18]]), [7.6, 4.0, 0.4]),
        ("gap: a short line scales GP", r(line_gap_costs(5, 30)[:1]), [3.8]),
        ("gap: the shorter of the two lines counts", r(line_gap_costs(30, 2)[:1]), [1.52]),
        ("gap: never scaled up", r(line_gap_costs(10, 40)[:1]), [7.6]),
    ])


def self_test_late() -> int:
    """Pins the stamp error model's pure parts: the robust lead (robust_median's margin cascade and
    LEAD_MIN_N), the per-line left walls and the song-level late-stamp model (left_walls)."""
    def opener(lead, margin=0.5, ext=8, letters=4):
        return (lead, margin, ext, letters)

    early = [(10, 0.6), (12, 0.6), (14, 0.5), (15, 0.35), (16, 0.9)]
    late5 = {k: opener(-10) for k in range(5)}
    late4 = {k: opener(-10) for k in range(4)}
    one_early = {0: opener(-8), 1: opener(3), 2: opener(-30, margin=0.2), 3: opener(-12, ext=60)}
    walls5, mu5 = left_walls(late5, 4.0, 4.0, list(range(7)))
    walls4, _ = left_walls(late4, 4.0, 4.0, list(range(7)))
    walls1, mu1 = left_walls(one_early, 4.0, 4.0, list(range(4)))
    return _check_all("late stamps", [
        ("lead: median of five confident openers", robust_median(early, 0.3, 5), 14.0),
        ("lead: the margin cascade counts the less confident", robust_median(early[:4] + [(20, 0.1)], 0.3, 5), 14.0),
        ("lead: fewer than LEAD_MIN_N at any margin is no lead", robust_median(early[:4], 0.3, 5), 0.0),
        ("lead: implausible stamp errors are not counted", robust_median(early + [(80, 0.9)] * 3, 0.3, 5), 14.0),
        ("walls: a confident early opener opens its section", walls1, {0: 13}),
        ("walls: ... centred on it", mu1, {0: -8.0}),
        ("late: four late openers open nothing song-wide", walls4, {k: 15 for k in range(4)}),
        ("late: five late openers open every stamped section", walls5, {k: 19 for k in range(7)}),
        ("late: an opener's own centre is kept", [mu5[k] for k in range(5)], [-10.0] * 5),
        ("late: the others centre on the song's late lead", [mu5[5], mu5[6]], [-10.0, -10.0]),
        ("late: never beyond LATE_MAX", left_walls({k: opener(-80) for k in range(5)}, 4.0, 4.0, [0])[0][0], 50),
    ])


def self_test_band() -> int:
    """Pins the auto decoder's band arithmetic (band_halfwidth: the exact decode when it fits one
    decode's budgets, else the widest band that does, else Infeasible) and the chunk grids of the
    shifted views (chunk_bounds)."""
    try:
        band_halfwidth(1_000_000, 1000)
        tiny = "decoded"
    except Infeasible:
        tiny = "Infeasible"
    win = 30 * SAMPLE_RATE
    return _check_all("band", [
        ("band: a 4 minute song decodes exactly", band_halfwidth(12000, 2000), None),
        ("band: 20 minutes gets the budget's band", band_halfwidth(60000, 9645), 416),
        ("band: 3-byte backpointers past 65535 frames", band_halfwidth(70000, 20000), 238),
        ("band: no band fits the budget", tiny, "Infeasible"),
        ("chunks: the stock grid", chunk_bounds(2 * win + 100, win), [(0, win), (win, win), (2 * win, win)]),
        ("chunks: a 15 s shift", chunk_bounds(2 * win + 100, win, win // 2),
         [(0, win // 2), (win // 2, win), (3 * win // 2, win)]),
        ("chunks: a song shorter than the shift", chunk_bounds(100, win, win // 2), [(0, win // 2)]),
        ("chunks: no audio", chunk_bounds(0, win), []),
    ])


def self_test_cache() -> int:
    """Pins the emission cache's file names (view_cache_name): version 5's name for the fp32 stem
    pass, precision separation (an fp32 fallback must never read an int8 entry, nor the other way
    round), the engine in an int8 name and the thread count in none, and one name per view; and the
    command-line --threads read before numpy loads (argv_threads)."""
    def name(view, prec, engine=None, key="0123456789abcdef"):
        return view_cache_name(key, 30.0, 4.0, view, prec, engine)

    every = [name(v, p, e) for v in EVIDENCE_VIEWS for p, e in (("fp32", None), ("int8", "x86"), ("int8", "qnnpack"))]
    return _check_all("cache names", [
        ("cache: the fp32 stem pass keeps version 5's name", name("stem", "fp32"),
         "emissions_0123456789abcdef_w30_c4_star.pt"),
        ("cache: an fp32 extra view", name("shift", "fp32"), "emissions_0123456789abcdef_w30_c4_star_shift_fp32.pt"),
        ("cache: an int8 view names its engine", name("shift", "int8", "x86"),
         "emissions_0123456789abcdef_w30_c4_star_shift_q8-x86.pt"),
        ("cache: int8 and fp32 of every view differ",
         all(name(v, "fp32") != name(v, "int8", "x86") for v in EVIDENCE_VIEWS), True),
        ("cache: one name per view, precision and engine", len(set(every)), len(every)),
        ("cache: no thread count in any name", [n for n in every if re.search(r"-t\d|thread", n)], []),
        ("cache: the key is the audio's (the mix view passes its own)", name("mix", "int8", "x86", key="feedc0de").split("_")[1],
         "feedc0de"),
        ("threads: --threads N", argv_threads(["a.mp3", "l.txt", "--threads", "2"]), "2"),
        ("threads: --threads=N", argv_threads(["--threads=6", "a.mp3"]), "6"),
        ("threads: absent", argv_threads(["a.mp3", "l.txt"]), None),
        ("threads: not a number is argparse's to report", argv_threads(["--threads", "x"]), None),
        ("threads: no value", argv_threads(["--threads"]), None),
    ])


def self_test_fused() -> int:
    """Pins the pure parts of the version 10 fused evidence path (standard library only): the
    language name and detector, the QMUL column layout, the letter-to-phone DTW, the median of three
    paths, the review flags, and apply_word_starts keeping every syllable inside its word."""
    def word(text, start, end, syls):
        return Word(display=text, norm=text, start_ms=start, end_ms=end,
                    syllables=[{"text": t, "start_ms": a, "end_ms": b} for t, a, b in syls])

    lines = [Line(display="hello world", words=[word("hello", 1000, 1600, [("hel", 1000, 1300), ("lo", 1300, 1600)]),
                                                word("world", 1700, 2200, [("world", 1700, 2200)])])]
    notes = apply_word_starts(lines, [1200, 1500], 10000)
    w0, w1 = lines[0].words
    _, _, qdic, qstar, _ = qmul_columns()
    return _check_all("fused", [
        ("lang: en", fused_language_name("en"), "english"),
        ("lang: en_GB", fused_language_name("EN_gb"), "english"),
        ("lang: other names lower-cased", fused_language_name(" Japanese "), "japanese"),
        ("detect: English", detect_english(["I know you love me baby", "and you can never leave"])[0], True),
        ("detect: romaji", detect_english(["Yoru no tobari dake ga", "machi mo nemuru koro"])[0], False),
        ("detect: Spanish", detect_english(["Si senor efectos especiales", "te quiero mucho"])[0], False),
        ("detect: nothing", detect_english(["...", ""])[0], False),
        ("marks: to spaces", marks_to_spaces("r&b's (x)"), "r b's  x"),
        ("marks: an escaped mark too", marks_to_spaces("r\ue026b's \ue028x\ue029"), "r b's  x"),
        ("columns: blank 0, '*' last", (qdic[chr(PSEUDO_BASE)], qstar, qdic["*"], len(qdic)), (0, 71, 71, 72)),
        ("dtw: cat", letters_to_phones("cat", [False, True, False]), [0, 1, 2]),
        ("dtw: no phones", letters_to_phones("hm", []), [-1, -1]),
        ("median3", median3_starts([1, None, 5], [2, 3, None], [3, 4, 6]), [2, None, 5]),
        ("review", review_flags([0, 0, None], [201, 200, 0]), [True, False, False]),
        ("guard", guard_starts([0, 6001, 4000, None, 9000], [1000, 1000, 1000, 5, None], 5000),
         ([0, 1000, 4000, None, 9000], 1)),
        ("guard: none", guard_starts([0, 99999], [0, 0], None), ([0, 99999], 0)),
        ("apply: starts", (w0.start_ms, w1.start_ms), (1200, 1500)),
        ("apply: end cut at the next start", w0.end_ms, 1500),
        ("apply: syllables inside the word",
         all(w.start_ms <= x["start_ms"] < x["end_ms"] <= w.end_ms for w in (w0, w1) for x in w.syllables), True),
        ("apply: no repairs", notes, []),
    ])


def self_test_vad_mask() -> int:
    """Pins the model voicing mask's steps (dilate, close_runs, drop_runs, model_voiced_mask) and that
    voicing_masks hands every reader the rms mask itself at the default VOICED_SOURCE."""
    global VOICED_SOURCE, VAD, VOICED_READERS
    if np is None:
        print("vad mask self-test: skipped, numpy is not installed")
        return 0
    saved = (VOICED_SOURCE, dict(VAD), VOICED_READERS)

    def idx(m):
        return [int(i) for i in np.nonzero(np.asarray(m))[0]]

    spike = np.full(21, -30.0)
    spike[10] = 4.0
    cases = [
        ("vad: a spike dilated by 3", idx(dilate(spike, 3) > 0.0), list(range(7, 14))),
        ("vad: no dilation at R 0", idx(dilate(spike, 0) > 0.0), [10]),
        ("vad: edge padding keeps the length", len(dilate(spike, 25)), 21)]
    m = np.array([1] * 3 + [0] * 4 + [1] * 3 + [0] * 5 + [1] * 2, dtype=bool)
    cases += [
        ("vad: a gap of CLOSE frames is filled", idx(close_runs(m, 4)), list(range(10)) + [15, 16]),
        ("vad: a gap of CLOSE + 1 frames is not", idx(close_runs(m, 4)[10:15]), []),
        ("vad: an open gap at the end stays", idx(close_runs(np.array([1, 0, 0], dtype=bool), 5)), [0]),
        ("vad: a run of MIN_RUN - 1 is dropped", idx(drop_runs(m, 3)), [0, 1, 2, 7, 8, 9]),
        ("vad: a run of MIN_RUN is kept", idx(drop_runs(m, 2)), [0, 1, 2, 7, 8, 9, 15, 16])]
    T = 60
    lp = np.full((T, 29), -20.0, dtype=np.float32)
    lp[:, 0] = np.float32(-np.log(2.0))            # all "rest": no letter anywhere
    none = lp.copy()
    lp[30, 0] = -20.0                              # one frame of letters
    rms = np.linspace(0.0, 1.0, T + 1).astype(np.float32)
    try:
        VOICED_SOURCE, VOICED_READERS = "rms", "letter+star+guide+pace+fill"
        base = voicing_masks(rms, lp, "w2vbert")
        cases.append(("vad: the default gives every reader the rms mask itself",
                      all(base[k] is base["rms"] for k in VOICED_READER_NAMES), True))
        cases.append(("vad: the rms mask is version 14's", bool((base["rms"] == voiced_mask(rms)).all()), True))
        VAD.update(R=2, CLOSE=0, MIN_RUN=0, TH_LETTERS=0.5)
        VOICED_SOURCE = "letters"
        cases.append(("vad: no letter gives an empty mask", idx(model_voiced_mask(none)), []))
        cases.append(("vad: letters dilated", idx(model_voiced_mask(lp)), [28, 29, 30, 31, 32]))
        VOICED_SOURCE, VOICED_READERS = "letters", "letter+star"
        on = voicing_masks(rms, lp, "w2vbert")
        cases.append(("vad: only the named readers switch",
                      sorted(k for k in VOICED_READER_NAMES if on[k] is not on["rms"]), ["letter", "star"]))
        cases.append(("vad: a switched mask has the emissions' frames", len(on["letter"]), T))
        mms = voicing_masks(rms, lp, "mms")
        cases.append(("vad: the mms engine keeps the rms mask",
                      all(mms[k] is mms["rms"] for k in VOICED_READER_NAMES), True))
    finally:
        VOICED_SOURCE, VOICED_READERS = saved[0], saved[2]
        VAD.clear()
        VAD.update(saved[1])
    return _check_all("vad mask", cases)


def self_test_w2v_overrides() -> int:
    """Pins that every key of W2V_OVERRIDES names a constant (or a dict entry) and that applying a set
    changes exactly what it names."""
    cases = []
    try:
        w2v_override_targets()
        cases.append(("w2v set: every key of W2V_OVERRIDES resolves", True, True))
    except KeyError as exc:
        cases.append(("w2v set: every key of W2V_OVERRIDES resolves", str(exc), True))
    for bad in ({"AUTO.NO_SUCH_ENTRY": 1.0}, {"NO_SUCH_CONSTANT": 1.0}, {"SAMPLE_RATE.x": 1}):
        try:
            w2v_override_targets(bad)
            cases.append((f"w2v set: {next(iter(bad))} raises", False, True))
        except KeyError:
            cases.append((f"w2v set: {next(iter(bad))} raises", True, True))
    saved_auto, saved_vad, saved_src = dict(AUTO), dict(VAD), VOICED_SOURCE
    try:
        apply_w2v_overrides({"AUTO.GK": saved_auto["GK"] + 1.0, "VAD.R": saved_vad["R"] + 1, "VOICED_SOURCE": "letters"})
        cases.append(("w2v set: a dict entry is set", AUTO["GK"], saved_auto["GK"] + 1.0))
        cases.append(("w2v set: the other entries stay",
                      {k: v for k, v in AUTO.items() if k != "GK"} == {k: v for k, v in saved_auto.items() if k != "GK"}, True))
        cases.append(("w2v set: a second dict's entry is set", VAD["R"], saved_vad["R"] + 1))
        cases.append(("w2v set: a scalar constant is set", VOICED_SOURCE, "letters"))
    finally:
        AUTO.clear()
        AUTO.update(saved_auto)
        VAD.clear()
        VAD.update(saved_vad)
        globals()["VOICED_SOURCE"] = saved_src
    return _check_all("w2v set", cases)


def self_test_lost_lines() -> int:
    """Pins the gap cost inside a word (AUTO GAP_G_WORD) and the levels of W2V_SET."""
    if np is None:
        print("lost lines self-test: skipped, numpy is not installed")
        return 0
    star = 28

    def emissions(T, at):
        """[T, 29] as the aligner gets them: every column halved, the '*' at 1. at: {frame: {letter: p}}."""
        p = np.full((T, 29), 1e-9)
        for t, row in at.items():
            for k, v in row.items():
                p[t, k] = v
        p[:, 0] = 1.0 - p[:, 1:star].sum(axis=1)
        p[:, star] = 1.0
        return np.log(p) - np.log(2.0)

    cases = [("lost lines: off by default", AUTO["GAP_G_WORD"], None),
             ("lost lines: a gap cost per in-line blank",
              word_gap_costs([None, (0, 0), (0, 0), (0, 1), None, (1, 0), (1, 0), None], 0.15, 0.04).tolist(), [0.15, 0.04, 0.15])]
    # letter 1 is loud at frame 10 and faint at 40, right before letter 2: 26 frames past the free gap
    lp = emissions(60, {10: {1: 0.9}, 40: {1: 0.2}, 42: {2: 0.9}})
    quiet = np.zeros(60, dtype=bool)

    def start(gap):
        return decode(lp, [star, 1, 2, star], star, quiet, gap_k=5, gap_g=gap)[1]

    cases += [("lost lines: a cheap pause lets the first letter run away", start(0.01), (10, 11)),
              ("lost lines: one cost per blank, the same path", start(np.array([0.01])), (10, 11)),
              ("lost lines: a dear pause inside the word holds it", start(np.array([0.15])), (40, 41))]
    cases += [("lost lines: W2V_SET off", w2v_set_values(False), {}),
              ("lost lines: W2V_SET True is the first level", w2v_set_values(True) == w2v_set_values(1) == W2V_OVERRIDES, True),
              ("lost lines: the second level keeps the first", {k: v for k, v in w2v_set_values(2).items() if k not in W2V_OVERRIDES_2},
               {k: v for k, v in W2V_OVERRIDES.items() if k not in W2V_OVERRIDES_2}),
              ("lost lines: the second level's own values", {k: w2v_set_values(2)[k] for k in W2V_OVERRIDES_2}, W2V_OVERRIDES_2)]
    try:
        w2v_override_targets(w2v_set_values(2))
        cases.append(("lost lines: every key of the levels resolves", True, True))
        w2v_set_values(3)
        cases.append(("lost lines: no third level", False, True))
    except KeyError as exc:
        cases.append(("lost lines: every key of the levels resolves", str(exc), True))
    except ValueError:
        cases.append(("lost lines: no third level", True, True))
    return _check_all("lost lines", cases)


def self_test_lean() -> int:
    """Pins decode_lean to decode: small songs with every cost of the second pass, in and out of a band.
    Whatever decode_lean is certain of must be decode's own answer; an exact tie it must hand back.
    Needs numpy and torch; without them it is skipped (decode_lean hands every song back there)."""
    try:
        import numpy  # noqa: F401
        import torch  # noqa: F401
    except Exception as exc:
        print(f"lean decoder self-test: skipped ({type(exc).__name__}: {exc})")
        return 0
    rng, star = np.random.default_rng(7), 9
    certain = wrong = 0
    for k in range(120):
        ids = [star]
        for _ in range(rng.integers(1, 5)):
            ids += [int(c) for c in rng.integers(1, 5, size=rng.integers(1, 7))] + [star]
        T = int(rng.integers(len(ids), 5 * len(ids) + 30))
        lp = -6.0 * rng.random((T, 10))
        sung = np.repeat(rng.integers(0, 2, size=T), rng.integers(1, 9, size=T))[:T].astype(bool)
        costs = dict(letter_u=1.5, gap_k=int(rng.integers(0, 14)), gap_g=0.15, skip_c=float(3 * (k % 2)), star_v=int(rng.integers(0, 9)),
                     star_a=0.2, star_cap=[None, 0, 6][k % 3], edge_bonus=0.05, lb=float(3 * (k % 4 > 0)), empty_edge=True)
        if k % 5 == 0:
            costs = dict(letter_u=1.5)
        if k % 2:
            costs["band"] = make_band(np.linspace(0, len(ids) - 1, T), 4, len(ids))
        answers = []
        for f in (decode, decode_lean):
            try:
                answers.append(f(lp, ids, star, sung, **costs))
            except Infeasible as exc:
                answers.append(str(exc))
        certain += answers[1] is not None
        wrong += answers[1] not in (None, answers[0])
    flat = np.full((12, 10), -1.0)
    broken = -6.0 * rng.random((40, 10))
    broken[20, 1] = np.nan
    here, globals()["_decode_by_target"] = _decode_by_target, lambda *a, **k: [][0]
    try:
        failed = decode_lean(flat, [star, 1, star], star, np.zeros(12, dtype=bool))
    finally:
        globals()["_decode_by_target"] = here
    cases = [("lean: no answer differs from decode's", wrong, 0),
             ("lean: most songs are certain", certain > 60, True),
             ("lean: an exact tie is handed back", decode_lean(flat, [star, 1, star], star, np.zeros(12, dtype=bool)), None),
             ("lean: a NaN in a letter's column is handed back", decode_lean(broken, [star, 1, 2, star], star, np.zeros(40, dtype=bool)), None),
             ("lean: a failure is handed back", failed, None)]
    return _check_all("lean decoder", cases)


def self_test_dup() -> int:
    """Pins dup_share, which decides whether auto's voiced '*' is charged (complete lyrics) or free
    (a sheet that repeats almost no line, AUTO UNIQ_DUP)."""
    def lines(*texts):
        out = []
        for t in texts:
            words = [Word(display=w, norm=w.lower().strip(".,!?")) for w in t.split()]
            for w in words:
                w.untimed = not w.norm
            out.append(Line(display=t, words=words))
        return out

    return _check_all("dup share", [
        ("dup: nothing repeats", dup_share(lines("a b", "c d", "e")), 0.0),
        ("dup: one of three repeats", round(dup_share(lines("a b", "c", "a b")), 9), round(1 / 3, 9)),
        ("dup: punctuation and case do not count", dup_share(lines("Hey you", "hey, you!")), 0.5),
        ("dup: lines with no letters are not lines", dup_share(lines("...", "a", "...", "a")), 0.5),
        ("dup: one repeat in ten is 'almost none'",
         dup_share(lines(*"a b c d e f g h i a".split())) <= AUTO["UNIQ_DUP"], True),
        ("dup: no lyrics", dup_share([]), 0.0),
    ])


def self_test_separate_only() -> int:
    """Pins --separate-only (backlog 414, standard library only): the lyrics argument is optional
    under the flag and required without it, and separate_only's file plumbing, with ffmpeg and
    Demucs replaced by stubs that record their calls: the alignment run's work-dir names, the
    model, device and thread count passed through, vocals.wav in the output dir carrying the 16 kHz
    file's bytes, and nothing else written there."""
    import contextlib
    import io
    import tempfile

    def parsed(argv):
        err = io.StringIO()
        try:
            with contextlib.redirect_stderr(err):
                args = parse_arguments(argv)
        except SystemExit as exc:
            return f"exit {exc.code}: " + ("lyrics" if "lyrics file is required" in err.getvalue() else
                                            "contradiction" if "contradict" in err.getvalue() else err.getvalue())
        return (args.separate_only, None if args.lyrics is None else args.lyrics.name,
                None if args.out_dir is None else args.out_dir.name)

    tmp = Path(tempfile.mkdtemp(prefix="separate-selftest-"))
    try:
        audio = tmp / "My Song (live).mp3"
        audio.write_bytes(b"mp3")
        work, out = tmp / "work", tmp / "out"
        calls = []

        def to_wav(src, dst, rate, channels):
            calls.append(("wav", Path(src).name, Path(dst).name, rate, channels))
            Path(dst).parent.mkdir(parents=True, exist_ok=True)
            Path(dst).write_bytes(f"{rate}/{channels}".encode())

        def separate(song_wav, work_dir, model, device, threads):
            calls.append(("demucs", Path(song_wav).name, Path(work_dir) == work, model, device, threads))
            vocals = Path(work_dir) / model / Path(song_wav).stem / "vocals.wav"
            vocals.parent.mkdir(parents=True, exist_ok=True)
            vocals.write_bytes(b"44.1k vocals")
            return vocals

        with contextlib.redirect_stdout(io.StringIO()):
            written = separate_only(audio, out, work, "htdemucs", "cuda", 3, to_wav=to_wav, separate=separate)
        return _check_all("separate only", [
            ("args: no lyrics under the flag", parsed(["a.mp3", "--separate-only", "-o", "x"]), (True, None, "x")),
            ("args: lyrics still accepted under the flag", parsed(["a.mp3", "l.txt", "--separate-only"]), (True, "l.txt", None)),
            ("args: an ordinary run is unchanged", parsed(["a.mp3", "l.txt", "-o", "x"]), (False, "l.txt", "x")),
            ("args: no lyrics without the flag is an error", parsed(["a.mp3", "-o", "x"]), "exit 2: lyrics"),
            ("args: --no-separate contradicts it", parsed(["a.mp3", "--separate-only", "--no-separate"]),
             "exit 2: contradiction"),
            ("plumbing: the alignment run's steps and names", calls, [
                ("wav", "My Song (live).mp3", "My_Song_live.wav", 44100, 2),
                ("demucs", "My_Song_live.wav", True, "htdemucs", "cuda", 3),
                ("wav", "vocals.wav", "My_Song_live.vocals16k.wav", SAMPLE_RATE, 1)]),
            ("plumbing: vocals.wav in the output dir", written, out / "vocals.wav"),
            ("plumbing: it is the 16 kHz mono file", written.read_bytes(), f"{SAMPLE_RATE}/1".encode()),
            ("plumbing: nothing else written (no timing)", sorted(p.name for p in out.iterdir()), ["vocals.wav"]),
        ])
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def self_test_ffmpeg() -> int:
    """Pins that every ffmpeg command that reads a map's file names the formats it may read
    (FFMPEG_AUDIO_ONLY) before that file, in ensure_wav and in both of ensure_wav_piped's processes'
    commands, and that the piped second one reads nothing but raw samples (standard library only,
    ffmpeg faked)."""
    import tempfile
    from types import SimpleNamespace

    commands, real_run, real_popen = [], subprocess.run, subprocess.Popen

    def run(cmd, check):
        commands.append(cmd)
        Path(cmd[-1]).write_bytes(b"wav")

    def popen(cmd, stdin=None, stdout=None):
        commands.append(cmd)
        if cmd[-1] != "-":
            Path(cmd[-1]).write_bytes(b"wav")
        return SimpleNamespace(stdout=SimpleNamespace(close=lambda: None), wait=lambda: 0, poll=lambda: 0)

    with tempfile.TemporaryDirectory() as tmp:
        song = Path(tmp) / "song.mp3"
        song.write_bytes(b"song")
        try:
            subprocess.run, subprocess.Popen = run, popen
            ensure_wav(song, Path(tmp) / "two.wav", 44100, 2)
            ensure_wav_piped(song, Path(tmp) / "pipe.wav")
        finally:
            subprocess.run, subprocess.Popen = real_run, real_popen
        made = [(Path(tmp) / name).exists() for name in ("two.wav", "pipe.wav")]
        opening = ["ffmpeg", "-y", "-v", "error"]
        guarded = opening + ["-format_whitelist", "mp3,ogg,wav,w64,flac,aac,mov,matroska", "-i", str(song)]
        return _check_all("ffmpeg", [
            ("ffmpeg: one command, then the two of the pipe, both files made", (len(commands), made), (3, [True, True])),
            ("ffmpeg: ensure_wav reads the song as audio only", commands[0][:8], guarded),
            ("ffmpeg: ensure_wav_piped reads the song as audio only", commands[1][:8], guarded),
            ("ffmpeg: the pipe's second process reads raw samples", commands[2][:12],
             opening + ["-f", "s16le", "-ar", "44100", "-ac", "2", "-i", "-"]),
            ("ffmpeg: one input each", [c.count("-i") for c in commands], [1, 1, 1]),
        ])


def self_test_gpu_fallback() -> int:
    """Pins on_gpu_or_cpu (standard library only): whatever goes wrong on the GPU, the same work is
    done on the CPU; on the CPU a failure is raised; and --separate-only's Demucs child takes it."""
    import contextlib
    import io
    import tempfile

    def attempt(device, *failures):
        """(devices tried, result or the raised error's type)"""
        tried, queue = [], list(failures)

        def run(dev):
            tried.append(dev)
            if queue:
                raise queue.pop(0)
            return "done"
        with contextlib.redirect_stdout(io.StringIO()):
            try:
                return tried, on_gpu_or_cpu("emissions", device, run)
            except Exception as exc:
                return tried, type(exc).__name__

    class AcceleratorError(RuntimeError):
        pass

    child_died = subprocess.CalledProcessError(3221225477, ["demucs"])
    cases = [(f"gpu: {type(e).__name__} goes to the CPU", attempt("cuda", e), (["cuda", "cpu"], "done")) for e in (
        RuntimeError("CUDA error: no kernel image is available for execution on the device"), MemoryError(),
        AcceleratorError("unknown"), AssertionError("Torch not compiled with CUDA enabled"), OSError("driver"),
        ValueError("anything else"), child_died)]

    # the real separation, with the child standing in for Demucs: it dies on the card and works on the CPU
    # (with DEMUCS_IN_PROCESS off, whose processor path has no child)
    commands, real_run, real_file, real_inside = [], subprocess.run, model_file_path, DEMUCS_IN_PROCESS
    with tempfile.TemporaryDirectory() as tmp:
        song = Path(tmp) / "song.wav"
        song.write_bytes(b"song")

        def child(cmd, check, env):
            dev = cmd[cmd.index("-d") + 1]
            commands.append(dev)
            if dev != "cpu":
                raise child_died
            stem = Path(tmp) / "htdemucs" / "song" / "vocals.wav"
            stem.parent.mkdir(parents=True)
            stem.write_bytes(b"vocals")
        try:
            subprocess.run = child
            globals().update(model_file_path=lambda *a, **k: None, DEMUCS_IN_PROCESS=False)
            with contextlib.redirect_stdout(io.StringIO()):
                stem = separate_vocals(song, Path(tmp), "htdemucs", "cuda", 1).read_bytes()
        finally:
            subprocess.run = real_run
            globals().update(model_file_path=real_file, DEMUCS_IN_PROCESS=real_inside)

    return _check_all("gpu fallback", cases + [
        ("gpu: a run that works stays there", attempt("cuda"), (["cuda"], "done")),
        ("gpu: a failure that is not the card's is raised by the CPU run",
         attempt("cuda:0", RuntimeError("bad"), ValueError("bad")), (["cuda:0", "cpu"], "ValueError")),
        ("cpu: raised, never retried", attempt("cpu", RuntimeError("bad")), (["cpu"], "RuntimeError")),
        ("separation: Demucs is run again on the CPU", (commands, stem), (["cuda", "cpu"], b"vocals")),
    ])


def self_test_demucs_card() -> int:
    """Pins separate_vocals' choice between the graphics card and Demucs on the processor (version 14,
    standard library only, the card and the Demucs child faked): a card that separates writes the stem
    and no child runs; a card that declines or raises leaves it to Demucs on the processor; an NVIDIA
    run never tries the card; and demucs_card_missing's reasons."""
    import contextlib
    import io
    import tempfile

    real = {k: globals()[k] for k in ("demucs_on_card", "demucs_card_missing", "model_file_path", "DEMUCS_IN_PROCESS", "DEMUCS_CARD_VERDICT")}
    real_run = subprocess.run

    def separation(device, card):
        """(devices the Demucs child ran on, whether the card was asked, the stem's bytes)"""
        children, asked = [], []
        with tempfile.TemporaryDirectory() as tmp:
            song = Path(tmp) / "song.wav"
            song.write_bytes(b"song")
            stem = Path(tmp) / "htdemucs" / "song" / "vocals.wav"

            def child(cmd, check, env):
                children.append(cmd[cmd.index("-d") + 1])
                stem.parent.mkdir(parents=True, exist_ok=True)
                stem.write_bytes(b"processor")

            def on_card(song_wav, out, work, threads):
                asked.append(out == stem)
                if isinstance(card, BaseException):
                    raise card
                if card:
                    out.parent.mkdir(parents=True, exist_ok=True)
                    out.write_bytes(b"card")
                return card
            try:
                subprocess.run = child
                globals().update(demucs_on_card=on_card, model_file_path=lambda *a, **k: None, DEMUCS_IN_PROCESS=False,
                                 DEMUCS_CARD_VERDICT="off", demucs_card_missing=lambda model, dev: None if dev == "cpu" else "not here")
                with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                    written = separate_vocals(song, Path(tmp), "htdemucs", device, 1).read_bytes()
            finally:
                subprocess.run = real_run
                globals().update(real)
            return children, asked, written

    saved = os.environ.pop("TYPEBEAT_ALIGNER_NO_GPU", None)
    try:
        os.environ["TYPEBEAT_ALIGNER_NO_GPU"] = "1"
        switched_off = demucs_card_missing("htdemucs", "cpu")
    finally:
        os.environ.pop("TYPEBEAT_ALIGNER_NO_GPU", None)
        if saved is not None:
            os.environ["TYPEBEAT_ALIGNER_NO_GPU"] = saved

    return _check_all("demucs card", [
        ("card: it separates, no Demucs child runs", separation("cpu", True), ([], [True], b"card")),
        ("card: it declines, Demucs runs on the processor", separation("cpu", False), (["cpu"], [True], b"processor")),
        ("card: it fails, Demucs runs on the processor", separation("cpu", RuntimeError("device lost")), (["cpu"], [True], b"processor")),
        ("card: an NVIDIA run never asks it", separation("cuda", True), (["cuda"], [], b"processor")),
        ("missing: another Demucs model is not converted", demucs_card_missing("mdx_extra", "cpu"),
         "only htdemucs is converted, this run uses mdx_extra"),
        ("missing: an NVIDIA run keeps CUDA", demucs_card_missing("htdemucs", "cuda"), "this run is on cuda"),
        ("missing: the switch turns it off", switched_off, "TYPEBEAT_ALIGNER_NO_GPU is set"),
    ])


def self_test_demucs_switches() -> int:
    """Pins the separation switches (standard library only, Demucs, the card and the files faked):
    the Demucs child's command line is version 14's at the defaults; DEMUCS_IN_PROCESS writes the stem
    in this process on the processor and keeps the child for CUDA; the remembered card verdict (a
    stored refusal skips the card, an expired or foreign one does not, "off" keeps nothing);
    DEMUCS_ONNX_FETCH "first_use" fetches nothing when the probe fails."""
    import contextlib
    import io
    import tempfile

    names = ("DEMUCS_IN_PROCESS", "DEMUCS_CARD_VERDICT", "DEMUCS_ONNX_FETCH", "demucs_card_missing", "model_file_path", "demucs_published",
             "demucs_write_vocals", "demucs_card_verdicts", "adapter_fingerprint", "webgpu_probe", "model_file_present",
             "converted_session", "graphics_device_listed")
    real = {k: globals()[k] for k in names}
    real_run = subprocess.run

    def separation(device, **switches):
        """(child command lines without the paths, in-process writes as (bag, guard), stem bytes, bags held after)"""
        children, inside = [], []
        with tempfile.TemporaryDirectory() as tmp:
            song = Path(tmp) / "song.wav"
            song.write_bytes(b"song")
            stem = Path(tmp) / "htdemucs" / "song" / "vocals.wav"

            def child(cmd, check, env):
                children.append(cmd[1:-2])
                stem.parent.mkdir(parents=True, exist_ok=True)
                stem.write_bytes(b"child")

            def write(bag, song_wav, out, guard):
                inside.append((bag, guard))
                out.parent.mkdir(parents=True, exist_ok=True)
                out.write_bytes(b"inside")

            def published(name, threads):
                _DEMUCS_BAGS[name] = f"{name} at {threads}"
                return _DEMUCS_BAGS[name]
            try:
                subprocess.run = child
                globals().update({"DEMUCS_IN_PROCESS": False, **switches}, model_file_path=lambda *a, **k: None, demucs_card_missing=lambda m, d: "not here",
                                 demucs_published=published, demucs_write_vocals=write)
                with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                    written = separate_vocals(song, Path(tmp), "htdemucs", device, 3).read_bytes()
            finally:
                subprocess.run = real_run
                globals().update(real)
            return children, inside, written, dict(_DEMUCS_BAGS)

    def on_card(verdict, switch, *, fingerprint="here", age=0.0, probe=None, fetch="setup", listed=True, said=None):
        """(what demucs_on_card returned or raised, the verdict file after, whether the network was asked for),
        on a machine with a graphics device (`listed`) whose small graph opens; its lines go to `said`"""
        asked, printed = [], io.StringIO()
        with tempfile.TemporaryDirectory() as tmp:
            vf = Path(tmp) / "verdict.json"
            if verdict is not None:
                vf.write_text(json.dumps(dict(verdict, when=time.time() - age, first=time.time() - age, acts=True,
                                              key=f"rules;{fingerprint}")), encoding="utf-8")

            def network(*a, **k):
                asked.append(a[0])
                raise LookupError("the network was asked for")
            try:
                globals().update(DEMUCS_CARD_VERDICT=switch, DEMUCS_ONNX_FETCH=fetch, model_file_path=network,
                                 demucs_card_verdicts=lambda work: CardVerdicts(vf, "rules", "Demucs"), adapter_fingerprint=lambda: "here",
                                 converted_session=lambda *a, **k: None, graphics_device_listed=lambda: listed,
                                 webgpu_probe=lambda threads: probe, model_file_present=lambda key: False)
                with contextlib.redirect_stdout(printed), contextlib.redirect_stderr(io.StringIO()):
                    try:
                        got = demucs_on_card(Path(tmp) / "song.wav", Path(tmp) / "vocals.wav", Path(tmp), 3)
                    except LookupError:
                        got = "went on"
            finally:
                globals().update(real)
            if said is not None:
                said += [line.partition("] ")[2] for line in printed.getvalue().splitlines()]
            kept = json.loads(vf.read_text(encoding="utf-8")) if vf.exists() else None
            return got, kept and {k: kept[k] for k in ("kind", "why")}, asked

    default = ["--two-stems", "vocals", "-n", "htdemucs", "-d", "cpu", "-o"]
    refused = {"kind": "slow", "why": "the graphics card is not fast enough to be worth it: 1.1x the processor on the check clip"}
    said = []
    on_card(refused, "negative", said=said)
    on_card(None, "negative", probe=(False, "x", 0.3), listed=False, said=said)
    return _check_all("demucs switches", [
        ("child: version 14's command line at the defaults", separation("cpu")[0], [["-m", "demucs.separate"] + default]),
        ("in process: the processor writes the stem here, unguarded, and lets the bag go", separation("cpu", DEMUCS_IN_PROCESS=True)[1:],
         ([("htdemucs at 3", False)], b"inside", {})),
        ("in process: CUDA keeps the child", separation("cuda", DEMUCS_IN_PROCESS=True)[0:3:2], ([["-m", "demucs.separate"] + default[:5] + ["cuda", "-o"]], b"child")),
        ("verdict: a stored refusal skips the card", on_card(refused, "negative"), (False, refused, [])),
        ("verdict: the log says that it was only read, else why", said,
         ["separation: CPU (no usable graphics card, remembered from an earlier check)",
          "separation: on the processor (the graphics card is not fast enough to be worth it: 0.3x the processor on the check clip)"]),
        ("verdict: off ignores a stored refusal", on_card(refused, "off")[0], "went on"),
        ("verdict: an expired refusal is not used", on_card(refused, "negative", age=8 * 24 * 3600)[0], "went on"),
        ("verdict: another adapter's refusal is not used", on_card(refused, "negative", fingerprint="there")[0], "went on"),
        ("probe: a failed probe fetches nothing, and a slow one is noted",
         on_card(None, "negative", probe=(False, "x", 0.3), fetch="first_use"),
         (False, {"kind": "slow", "why": "the graphics card failed its check: x"}, [])),
        ("probe: a card that is only a little slow, or an error, is not noted",
         [on_card(None, "negative", probe=(False, "x", f), fetch="first_use") for f in (0.6, 0.0)], [(False, None, [])] * 2),
        ("probe: off keeps no verdict", on_card(None, "off", probe=(False, "x", 0.3), fetch="first_use"), (False, None, [])),
        ("probe: a passed probe goes on to fetch the network", on_card(None, "negative", probe=(True, None, 3.0), fetch="first_use"),
         ("went on", None, ["htdemucs_onnx"])),
    ])


def self_test_model_files() -> int:
    """Pins model_file_path's download rules (no model and no network: fake files and a fake
    downloader): our mirror first and the original second, the full sha256 before a download is
    moved into place, a wrong file deleted and fetched again, a right one never re-fetched, the
    size-only check at use for the big file, nothing left behind when both hosts fail; and the
    table itself (each library-looked-up name is the basename of the library's own URL); and a made
    file (made_model_file) through a stop at each step, a full disk and a wrong sha256."""
    import hashlib
    import tempfile
    from dataclasses import replace

    good, bad = b"type!beat model bytes", b"type!beat MODEL bytes"   # same size, different bytes
    sha = hashlib.sha256(good).hexdigest()
    mirror, upstream = "https://mirror.test/m.bin", "https://upstream.test/m.bin"

    def fetcher(*answers):
        """A download_url_to_file stand-in: answers in order, each bytes to write, an exception or a
        function of the download's destination."""
        calls, queue = [], list(answers)

        def download(url, dst, progress=True):
            calls.append(url)
            a = queue.pop(0)
            if isinstance(a, Exception):
                raise a
            if callable(a):
                a(Path(dst))
            else:
                Path(dst).write_bytes(a)
        return download, calls

    def run(answers, *, present=None, verify=None, hash_at_use=True, original=upstream):
        """(file bytes after, urls fetched, error or None, leftover .part files)"""
        MODEL_FILES["_test"] = ModelFile("_test", "m.bin", len(good), sha, mirror, original, "a test file", hash_at_use)
        try:
            with tempfile.TemporaryDirectory() as hub:
                ckpt = Path(hub) / "checkpoints"
                if present is not None:
                    ckpt.mkdir(parents=True)
                    (ckpt / "m.bin").write_bytes(present)
                download, calls = fetcher(*answers)
                err = None
                try:
                    model_file_path("_test", verify=verify, download=download, hub_dir=hub)
                except RuntimeError as exc:
                    err = str(exc)
                f = ckpt / "m.bin"
                return (f.read_bytes() if f.exists() else None, calls, err,
                        sorted(p.name for p in ckpt.glob("*.part")) if ckpt.exists() else [])
        finally:
            del MODEL_FILES["_test"]

    def patience(**switches):
        """How long a download waits on a quiet host, and what is left of the limit afterwards."""
        import socket

        names, seen = ("PROCESSOR_INT8", "BOUNDARY_HEAD", "CONVERTED_WEIGHTS"), []
        saved = {k: globals()[k] for k in names}

        def note(dst):
            seen.append(socket.getdefaulttimeout())
            raise OSError("quiet")
        try:
            globals().update({"PROCESSOR_INT8": False, "BOUNDARY_HEAD": False, "CONVERTED_WEIGHTS": "fp32"}, **switches)
            run([note, good])
            return seen + [socket.getdefaulttimeout()]
        finally:
            globals().update(saved)

    def stopped(switch):
        """What a download leaves of an earlier one that was stopped, and of another file's, with PROCESSOR_INT8 = switch."""
        global PROCESSOR_INT8, CONVERTED_WEIGHTS
        saved = PROCESSOR_INT8, CONVERTED_WEIGHTS

        def look(dst):
            for name in (f"m.bin.{dead.pid}.part", f"m.bin.{dead.pid}.part.0a.partial", f"m.bin.data.{dead.pid}.part"):
                (dst.parent / name).write_bytes(b"cut")
            raise OSError("cut")

        MODEL_FILES["_test"] = ModelFile("_test", "m.bin", len(good), sha, mirror, "", "a test file", True)
        PROCESSOR_INT8, CONVERTED_WEIGHTS = switch, "fp32"
        try:
            with tempfile.TemporaryDirectory() as hub:
                for answer in (look, good):
                    try:
                        model_file_path("_test", download=fetcher(answer)[0], hub_dir=hub)
                    except RuntimeError:
                        pass
                return sorted(p.name.replace(str(dead.pid), "N") for p in (Path(hub) / "checkpoints").iterdir())
        finally:
            PROCESSOR_INT8, CONVERTED_WEIGHTS = saved
            del MODEL_FILES["_test"]

    def with_weights(value, holding=None):
        """(a run's files, the cache prefixes, the card check's tag) with CONVERTED_WEIGHTS = value and
        PROCESSOR_INT8 off, in an install that holds a shipped weights file of `holding` bytes, where 7 is
        the right size (None: no such file)"""
        global CONVERTED_WEIGHTS, CONVERTED_IN_USE, PROCESSOR_INT8
        saved, shipped = (CONVERTED_WEIGHTS, CONVERTED_IN_USE, PROCESSOR_INT8), MODEL_FILES["w2vbert_onnx_data"]
        CONVERTED_WEIGHTS, CONVERTED_IN_USE, PROCESSOR_INT8 = value, None, False
        MODEL_FILES["w2vbert_onnx_data"] = replace(shipped, size=7)
        try:
            with tempfile.TemporaryDirectory() as hub:
                if holding is not None:
                    (Path(hub) / "checkpoints" / shipped.subdir).mkdir(parents=True)
                    (Path(hub) / "checkpoints" / shipped.subdir / shipped.name).write_bytes(bytes(holding))
                in_use = converted_in_use(hub)
            return converted_model_keys(in_use), cache_prefix(True), cache_prefix(False), converted_tag()
        finally:
            CONVERTED_WEIGHTS, CONVERTED_IN_USE, PROCESSOR_INT8 = saved
            MODEL_FILES["w2vbert_onnx_data"] = shipped

    def onnx_graph(tensors):
        """The bytes of an ONNX file holding only initializers: [(name, data type, offset, length)],
        offset None for one stored inside the graph."""
        def varint(n):
            out = b""
            while n > 0x7F:
                out, n = out + bytes([n & 0x7F | 0x80]), n >> 7
            return out + bytes([n])

        def field(number, value):
            if isinstance(value, int):
                return varint(number << 3) + varint(value)
            value = value.encode() if isinstance(value, str) else value
            return varint(number << 3 | 2) + varint(len(value)) + value

        out = b""
        for name, dtype, offset, length in tensors:
            t = field(1, 7) + field(2, dtype) + field(8, name)
            if offset is None:
                t += field(9, bytes(length))
            else:
                for k, v in (("location", "w.data"), ("offset", str(offset)), ("length", str(length))):
                    t += field(13, field(1, k) + field(2, v))
                t += field(14, 1)
            out += field(5, t)
        return field(1, 8) + field(7, field(2, "graph") + out)

    def make(answers, *, present=None, free=1 << 40, pinned=None, stop_at=None):
        """model_file_path on a made file, with fake files: (error or None, urls fetched, {file: bytes} after).
        present: {file: bytes} there before; stop_at: the named function raises KeyboardInterrupt."""
        def row(key, name, data, sub, **more):
            return ModelFile(key, name, len(data), hashlib.sha256(data).hexdigest(),
                             "" if more else f"https://mirror.test/{key}", "", "a test file", not more, sub, **more)
        pinned = made if pinned is None else pinned
        rows = [row("_layout", "g", layout_bytes, "x"), row("_hg", "g", half_bytes, "h"), row("_hd", "g.data", half_data, "h"),
                row("_made", "g.data", pinned, "x", made_from=("_layout", "_hg", "_hd"))]
        MODEL_FILES.update({r.key: r for r in rows})
        saved = globals()["expand_half_weights"], globals()["retire_made_from"], shutil.disk_usage
        try:
            with tempfile.TemporaryDirectory() as hub:
                ckpt = Path(hub) / "checkpoints"
                for name, data in (present or {}).items():
                    (ckpt / name).parent.mkdir(parents=True, exist_ok=True)
                    (ckpt / name).write_bytes(data)
                download, calls = fetcher(*answers)
                shutil.disk_usage = lambda p: type("Usage", (), {"free": free})()
                if stop_at:
                    def stop(*args):
                        if stop_at == "expand_half_weights":
                            Path(args[3]).write_bytes(b"half written")
                        raise KeyboardInterrupt
                    globals()[stop_at] = stop
                err = None
                try:
                    model_file_path("_made", download=download, hub_dir=hub)
                except (RuntimeError, KeyboardInterrupt) as exc:
                    err = str(exc) or type(exc).__name__
                return err, [u.rsplit("/", 1)[1] for u in calls], {str(p.relative_to(ckpt).as_posix()): p.read_bytes()
                                                                   for p in ckpt.rglob("*") if p.is_file()}
        finally:
            globals()["expand_half_weights"], globals()["retire_made_from"], shutil.disk_usage = saved
            for r in rows:
                del MODEL_FILES[r.key]

    def finished_elsewhere(dst):
        """Another run puts the made file in place while this one downloads, and the download fails."""
        (dst.parent.parent / "x" / "g.data").write_bytes(made)
        raise OSError("cut")

    def leftovers_of_graph():
        with tempfile.TemporaryDirectory() as d:
            for name in (f"g.{dead.pid}.part", f"g.{dead.pid}.part.0a.partial", "g.data.7.part", "g.data.7.part.0a.partial",
                         "g.99999999999999999999.part"):
                (Path(d) / name).write_bytes(b"cut")
            delete_leftovers(Path(d), "g")
            return sorted(p.name for p in Path(d).iterdir())

    made_rows = []
    if np is not None:             # writing the made file needs numpy; the other rows run without it
        # a made file in small: weights a (kept in full), b and c (stored in half precision)
        a, b, c = np.arange(3, dtype="<f4") / 7, np.linspace(-2, 2, 50, dtype="<f4"), np.linspace(0, 6.8, 200, dtype="<f4")
        layout_bytes = onnx_graph([("a", 1, 0, 12), ("inside", 1, None, 8), ("b", 1, 12, 200), ("c", 1, 212, 800)])
        half_bytes = onnx_graph([("a", 1, 0, 12), ("inside", 1, None, 8), ("b__half", 10, 12, 100), ("c__half", 10, 112, 400)])
        half_data = a.tobytes() + b.astype("<f2").tobytes() + c.astype("<f2").tobytes()
        made = a.tobytes() + b.astype("<f2").astype("<f4").tobytes() + c.astype("<f2").astype("<f4").tobytes()
        done = {"x/g": layout_bytes, "x/g.data": made}
        halves = {"x/g": layout_bytes, "h/g": half_bytes, "h/g.data": half_data}
        all_three = [layout_bytes, half_bytes, half_data]
        full_disk, wrong_hash = make([], present=halves, free=10), make([], present=halves, pinned=bytes(len(made)))
        dead = subprocess.Popen([sys.executable, "-c", ""])
        dead.wait()
        made_rows = [
            ("made: downloaded, written in the layout graph's order, and the half precision files deleted",
             make(all_three), (None, ["_layout", "_hg", "_hd"], done)),
            ("made: already there, nothing fetched or written", make([], present=done), (None, [], done)),
            ("made: stopped while writing, nothing under the real name", make([], present=halves, stop_at="expand_half_weights"),
             ("KeyboardInterrupt", [], halves)),
            ("made: killed while writing, the next run deletes the leftovers and does it again without a download",
             make([], present={**halves, f"x/g.data.{dead.pid}.part": b"half written", f"h/g.data.{dead.pid}.part.0a.partial": b"cut"}),
             (None, [], done)),
            ("made: stopped before the half precision files were deleted, they stay and the made file is right",
             make([], present=halves, stop_at="retire_made_from"), ("KeyboardInterrupt", [], {**halves, **done})),
            ("... and the next run deletes them", make([], present={**halves, **done}), (None, [], done)),
            ("made: wrong size, made again from a new download", make([half_bytes, half_data], present={**done, "x/g.data": b"short"}),
             (None, ["_hg", "_hd"], done)),
            ("made: damaged half precision weights are fetched again first",
             make([half_data], present={**halves, "h/g.data": bytes(len(half_data))}), (None, ["_hd"], done)),
            ("made: deleting a graph's leftovers leaves those of the weights file beside it alone", leftovers_of_graph(),
             ([] if os.name == "nt" else ["g.99999999999999999999.part"])    # digits that are no process id: Windows only asks whether the file is open
             + ["g.data.7.part", "g.data.7.part.0a.partial"]),
            ("made: another run finished during this run's download, which failed: its file is used",
             make([layout_bytes, half_bytes, finished_elsewhere]), (None, ["_layout", "_hg", "_hd"], {**done, "h/g": half_bytes})),
            ("made: disk full, no made file, the download kept, the error names the file",
             (full_disk[1:], "g.data could not be fetched" in full_disk[0]), (([], halves), True)),
            ("made: wrong sha256, no made file, the error says so", (wrong_hash[1:], "sha256" in wrong_hash[0]), (([], halves), True)),
        ]

    def with_int8(card, processor_int8=True):
        """(the files a run starts from, a processor run's graph file, the cache prefix, the card
        check's tag) with PROCESSOR_INT8 set and CONVERTED_WEIGHTS "fp32", where a card can (card) or cannot
        be tried"""
        global PROCESSOR_INT8, INT8_TRIED, CONVERTED_WEIGHTS, card_possible, model_file_path
        saved = PROCESSOR_INT8, INT8_TRIED, CONVERTED_WEIGHTS, card_possible, model_file_path
        PROCESSOR_INT8, CONVERTED_WEIGHTS, card_possible = processor_int8, "fp32", lambda: card
        model_file_path = lambda key, **more: Path(key)
        try:
            return first_converted_keys(), str(processor_graph(Path("the card's"))), cache_prefix(True), converted_tag()
        finally:
            PROCESSOR_INT8, INT8_TRIED, CONVERTED_WEIGHTS, card_possible, model_file_path = saved

    def without_int8_files(card):
        """(the files' folder and graph a run starts from, a processor run's graph, the cache prefix) with
        PROCESSOR_INT8 set and its files not to be had, where a card can (card) or cannot be tried"""
        global PROCESSOR_INT8, INT8_FAILED, INT8_TRIED, CONVERTED_WEIGHTS, card_possible, model_file_path, fallback
        saved = PROCESSOR_INT8, INT8_FAILED, INT8_TRIED, CONVERTED_WEIGHTS, card_possible, model_file_path, fallback
        noted = []

        def path(key, **more):
            if key == "w2vbert_onnx_q":
                raise RuntimeError("refused")
            return Path("small" if key in converted_model_keys("fp32")[:3] else "weights") / key

        PROCESSOR_INT8, INT8_FAILED, CONVERTED_WEIGHTS, card_possible, model_file_path = True, False, "fp32", lambda: card, path
        fallback = lambda where, exc: noted.append(where)
        try:
            files = w2vbert_converted_files()
            graph = processor_graph(files[1])
            return tuple(map(str, files)), str(graph), w2vbert_converted_files() == files, cache_prefix(True), len(noted)
        finally:
            PROCESSOR_INT8, INT8_FAILED, INT8_TRIED, CONVERTED_WEIGHTS, card_possible, model_file_path, fallback = saved

    def after_int8_run(holding, switch=True, failed=False, tried=True):
        """(whether a run whose 8 bit graph failed is done again on the other converted weights, the graph it
        then starts from, the cache prefix, how often it was noted) in an install that holds `holding`;
        tried False: the run failed before it came to its 8 bit graph"""
        names = ("PROCESSOR_INT8", "INT8_FAILED", "INT8_TRIED", "CONVERTED_WEIGHTS", "CONVERTED_FILES", "card_possible", "model_file_path", "model_file_present", "fallback",
                 "_BOUNDARY_LOADED")
        saved, noted = {k: globals()[k] for k in names}, []
        globals().update(PROCESSOR_INT8=switch, INT8_FAILED=failed, INT8_TRIED=tried, CONVERTED_WEIGHTS="fp32", CONVERTED_FILES=("small", "w2vbert_onnx_q"), card_possible=lambda: False,
                         model_file_path=lambda key, **more: Path(key), model_file_present=lambda key: key in holding,
                         fallback=lambda where, exc: noted.append(where), _BOUNDARY_LOADED={"None": None})
        try:
            again = int8_run_failed(RuntimeError("no such kernel"))
            return again, str(w2vbert_converted_files()[1]), CONVERTED_FILES is None, cache_prefix(True), len(_BOUNDARY_LOADED), len(noted)
        finally:
            globals().update(saved)

    def lines(*keys):
        """The log's lines when these files of the table are fetched (nothing is: the download fails)."""
        import contextlib
        import io

        printed = io.StringIO()
        with tempfile.TemporaryDirectory() as hub, contextlib.redirect_stdout(printed):
            for key in keys:
                try:
                    model_file_path(key, download=fetcher(OSError("refused"), OSError("refused"))[0], hub_dir=hub)
                except RuntimeError:
                    pass
        return [line.partition("] ")[2] for line in printed.getvalue().splitlines() if " downloading " in line]

    def loading(**state):
        """The size the loading line and setup's give for a run's files, by the switches: (a run that starts, one that
        keeps to the processor after its card failed)"""
        names = ("CONVERTED_WEIGHTS", "CONVERTED_IN_USE", "PROCESSOR_INT8", "INT8_FAILED", "card_possible")
        saved = {k: globals()[k] for k in names}
        try:
            globals().update({"CONVERTED_WEIGHTS": "fp32", "CONVERTED_IN_USE": None, "PROCESSOR_INT8": False, "INT8_FAILED": False,
                              "card_possible": lambda: False}, **state)
            return download_size(first_converted_keys()), download_size(first_converted_keys(card=False))
        finally:
            globals().update(saved)

    from urllib.parse import urlparse
    dead = subprocess.Popen([sys.executable, "-c", ""])
    dead.wait()
    failed_both = run([OSError("refused"), OSError("expired certificate")])
    return _check_all("model files", [
        ("missing: fetched from our mirror only", run([good])[:2], (good, [mirror])),
        ("present and right: nothing fetched", run([], present=good)[:2], (good, [])),
        ("present, wrong size: deleted and fetched again", run([good], present=b"short")[:2], (good, [mirror])),
        ("present, wrong bytes, hashed at use: fetched again", run([good], present=bad)[:2], (good, [mirror])),
        ("present, wrong bytes, big file: its size is all a run checks", run([], present=bad, hash_at_use=False)[:2], (bad, [])),
        ("... and setup's full check replaces it", run([good], present=bad, verify=True, hash_at_use=False)[:2], (good, [mirror])),
        ("mirror down: the original host", run([OSError("refused"), good])[:2], (good, [mirror, upstream])),
        ("mirror serves wrong bytes: deleted, the original host", run([bad, good])[:2], (good, [mirror, upstream])),
        ("a quiet host: waited for without end, and with a switch that brings files a run can do without for DOWNLOAD_STALL_S",
         [patience(), patience(PROCESSOR_INT8=True), patience(BOUNDARY_HEAD=True), patience(CONVERTED_WEIGHTS="half-download")],
         [[None, None]] + [[DOWNLOAD_STALL_S, None]] * 3),
        ("both fail: no file and no .part left", (failed_both[0], failed_both[3]), (None, [])),
        ("what a stopped download left is deleted by the next one of that file, with the 8 bit weights on",
         [stopped(False), stopped(True)], [["m.bin", "m.bin.N.part", "m.bin.N.part.0a.partial", "m.bin.data.N.part"], ["m.bin", "m.bin.data.N.part"]]),
        ("both fail: the error names the file and both hosts",
         all(s in (failed_both[2] or "") for s in ("m.bin", "mirror.test", "upstream.test")), True),
        ("wrong bytes from both: the error says so", "sha256" in (run([bad, bad])[2] or ""), True),
        ("only on our mirror: fetched from it", run([good], original="")[:2], (good, [mirror])),
        ("only on our mirror, and it is down: no other host tried, the error names it",
         (run([OSError("refused")], original="")[1], "mirror.test" in (run([OSError("refused")], original="")[2] or "")), ([mirror], True)),
        ("log: a download's line gives the size of the file that is fetched",
         lines("w2vbert_onnx_data", "w2vbert_onnx_h_data", "w2vbert_onnx_q_data", "w2vbert_onnx_q", "htdemucs_onnx", "w2vbert_bhead"),
         [f"downloading the {what} from dl.typebeat.sh" for what in (
             "converted full-mix aligner model (2.3 GB)", "converted full-mix aligner model (1.2 GB)", "converted full-mix aligner model (585 MB)",
             "converted full-mix aligner model's graph", "converted htdemucs network (174 MB)", "full-mix aligner model's boundary head (131 KB)")]),
        ("log: what a first run downloads, by the weights it takes",
         [loading(), loading(CONVERTED_WEIGHTS="half-download", CONVERTED_IN_USE="half-download"),
          loading(CONVERTED_WEIGHTS="half-download", CONVERTED_IN_USE="half-download", PROCESSOR_INT8=True, card_possible=lambda: True),
          loading(PROCESSOR_INT8=True), loading(PROCESSOR_INT8=True, INT8_FAILED=True)],
         [("2.3 GB",) * 2, ("1.2 GB",) * 2, ("1.2 GB", "590 MB"), ("590 MB",) * 2, ("2.3 GB",) * 2]),
        ("log: ... of the published model, and of Demucs with and without its converted network",
         [download_size(k) for k in (MODEL_COMPONENTS["aligner"], ("htdemucs", "htdemucs_onnx"), ("htdemucs",))], ["2.3 GB", "260 MB", "84 MB"]),
        ("table: torchaudio and Demucs look their files up by their URL's basename",
         [(k, MODEL_FILES[k].name == Path(urlparse(MODEL_FILES[k].upstream).path).name) for k in ("mms_fa", "htdemucs")],
         [("mms_fa", True), ("htdemucs", True)]),
        ("table: every file has a mirror copy under MODEL_MIRROR, or is made here from files that have",
         all(m.mirror.startswith(MODEL_MIRROR + "/") if not m.made_from
             else m.mirror == m.upstream == "" and all(MODEL_FILES[k].mirror.startswith(MODEL_MIRROR + "/") for k in m.made_from)
             for m in MODEL_FILES.values()), True),
        ("table: only the big files skip the hash at use", [k for k, m in MODEL_FILES.items() if not m.hash_at_use],
         ["mms_fa", "w2vbert_model", "w2vbert_onnx_data", "htdemucs_onnx", "w2vbert_onnx_h_data", "w2vbert_onnx_x_data", "w2vbert_onnx_q_data"]),
        ("switch: the shipped weights have version 14's files and names, and an install's set is the switch's",
         (with_weights("fp32"), MODEL_COMPONENTS["aligner-onnx"]),
         ((("w2vbert_config", "w2vbert_preprocessor", "w2vbert_vocab", "w2vbert_onnx", "w2vbert_onnx_data"), "wo", "wb", ONNX_CONVERSION),
          with_weights(CONVERTED_WEIGHTS)[0])),
        ("switch: without the 8 bit processor weights a card changes no file, graph or name",
         [with_int8(card, False) for card in (True, False)], [(converted_model_keys("fp32"), "the card's", "wo", ONNX_CONVERSION)] * 2),
        ("switch: 8 bit processor weights: only they are fetched where no card can be tried",
         with_int8(False), (converted_model_keys("int8"), "w2vbert_onnx_q", "wo-q", ONNX_CONVERSION)),
        ("switch: 8 bit processor weights: a card's own weights first where one can, and its check keeps its name",
         with_int8(True), (converted_model_keys("fp32"), "w2vbert_onnx_q", "wo-q", ONNX_CONVERSION)),
        ("switch: 8 bit processor weights that cannot be fetched: the run goes on with the other converted ones, noted once",
         [without_int8_files(card) for card in (False, True)],
         [(("small", str(Path("weights") / "w2vbert_onnx")), str(Path("weights") / "w2vbert_onnx"), True, "wo", 1)] * 2),
        ("switch: 8 bit weights that fail to open or run: the converted weights this install holds do the run, noted once",
         after_int8_run(converted_model_keys("fp32")), (True, "w2vbert_onnx", True, "wo", 1, 1)),
        ("... and the boundary head, blamed first, is tried again when its file is there",
         after_int8_run((*converted_model_keys("fp32"), "w2vbert_bhead"))[4:], (0, 1)),
        ("... without them, with the switch off and a second time: no, and nothing is noted",
         [after_int8_run(*a)[::5] for a in ((converted_model_keys("fp32")[:4],), (converted_model_keys("fp32"), False),
                                            (converted_model_keys("fp32"), True, True))], [(False, 0)] * 3),
        ("... a run that failed before it came to them is done again on them, held or not",
         [after_int8_run(k, tried=False) for k in (converted_model_keys("fp32"), ())], [(True, "w2vbert_onnx_q", False, "wo-q", 1, 1)] * 2),
        ("table: the 8 bit weights are on our mirror only, in a folder of their own beside their graph",
         ([MODEL_FILES[k].upstream for k in ("w2vbert_onnx_q", "w2vbert_onnx_q_data")] == ["", ""]
          and MODEL_FILES["w2vbert_onnx_q"].subdir == MODEL_FILES["w2vbert_onnx_q_data"].subdir
          not in (MODEL_FILES["w2vbert_onnx"].subdir, MODEL_FILES["w2vbert_onnx_h"].subdir)), True),
        *made_rows,
        ("switch: half precision as the download only: the shipped graph in a folder of its own, own names",
         with_weights("half-download"), (("w2vbert_config", "w2vbert_preprocessor", "w2vbert_vocab", "w2vbert_onnx_x", "w2vbert_onnx_x_data"),
                                         "wo-x", "wb", ONNX_CONVERSION + "-w16x")),
        ("... an install that holds the shipped weights keeps them and version 14's names",
         with_weights("half-download", 7), with_weights("fp32")),
        ("... a shipped weights file of the wrong size does not count", with_weights("half-download", 5), with_weights("half-download")),
        ("table: the made file has the shipped weights' name and size, another sha256 and another folder",
         [getattr(MODEL_FILES["w2vbert_onnx_x_data"], k) == getattr(MODEL_FILES["w2vbert_onnx_data"], k)
          for k in ("name", "size", "sha256", "subdir")], [True, True, False, False]),
        ("table: the half precision weights are on our mirror only, in a folder of their own beside their graph",
         ([MODEL_FILES[k].upstream for k in ("w2vbert_onnx_h", "w2vbert_onnx_h_data")] == ["", ""]
          and MODEL_FILES["w2vbert_onnx_h"].subdir == MODEL_FILES["w2vbert_onnx_h_data"].subdir
          != MODEL_FILES["w2vbert_onnx"].subdir), True),
        ("table: the converted models are on our mirror only, beside each other",
         ([MODEL_FILES[k].upstream for k in ("w2vbert_onnx", "w2vbert_onnx_data", "htdemucs_onnx")] == ["", "", ""]
          and MODEL_FILES["w2vbert_onnx"].subdir == MODEL_FILES["w2vbert_onnx_data"].subdir), True),
        ("table: a processor install fetches the converted model and the published small files, not the published weights",
         (set(MODEL_COMPONENTS["aligner-onnx"]) == set(MODEL_COMPONENTS["aligner"]) - {"w2vbert_model"}
          | set(converted_model_keys(CONVERTED_WEIGHTS)[3:])), True),
        ("table: only a Demucs install with the graphics card runtime fetches the converted Demucs network",
         ([k for k, c in MODEL_COMPONENTS.items() if "htdemucs_onnx" in c], MODEL_COMPONENTS["demucs-onnx"]),
         (["demucs-onnx"] if DEMUCS_ONNX_FETCH == "setup" else [],
          ("htdemucs", "htdemucs_onnx") if DEMUCS_ONNX_FETCH == "setup" else ("htdemucs",))),
        ("table: each component names files the table has", all(k in MODEL_FILES for c in MODEL_COMPONENTS.values() for k in c), True),
        ("table: the aligner's install fetches its own model and not Demucs's",
         ("w2vbert_model" in MODEL_COMPONENTS["aligner"], "htdemucs" in MODEL_COMPONENTS["aligner"]), (True, False)),
        ("table: version 12's files sit in their own folder, under their Hugging Face names",
         {MODEL_FILES[k].subdir for k in MODEL_COMPONENTS["aligner"]} == {W2VBERT_DIR}
         and all(MODEL_FILES[k].upstream.endswith("/" + MODEL_FILES[k].name) for k in MODEL_COMPONENTS["aligner"]), True),
    ])


def self_test_files_when_needed() -> int:
    """Pins pick_engine and what FILES_WHEN_NEEDED changes (standard library only, the files, the card and the
    packages faked): how many files a run asks for and how often it asks for the card, on kept letters and
    without, when the files can be had and when they cannot."""
    names = ("w2vbert_missing", "converted_missing", "model_file_path", "model_file_present", "card_refused", "log", "fallback", "PROCESSOR_INT8", "CARD_FILES_FAILED",
             "INT8_FAILED", "CONVERTED_WEIGHTS", "CONVERTED_IN_USE", "LEAN_IMPORTS", "CONVERTED_FILES", "FILES_WHEN_NEEDED", "BOUNDARY_HEAD",
             "BOUNDARY_HEAD_FILE", "BOUNDARY_WEIGHTS", "BOUNDARY_FEATS", "_BOUNDARY_LOADED", "_BOUNDARY_REFUSED", "card_possible")
    real = {k: globals()[k] for k in names}
    small, full, int8 = ("w2vbert_config", "w2vbert_preprocessor", "w2vbert_vocab"), ("w2vbert_onnx", "w2vbert_onnx_data"), ("w2vbert_onnx_q", "w2vbert_onnx_q_data")

    def run(work, kept=None, refused=(), package=None, there=False, switch=True, held=(), damaged=()):
        """work(): (what it returned, the files asked for, how often the card was asked for, whether the log warns).
        kept: the letters kept by the converted model (True) and the published one (False); refused: the files
        that cannot be had; package: why the converted model cannot run here; there: a card can be tried;
        switch: PROCESSOR_INT8; held: the files that are here, by their size; damaged: those of them with other bytes."""
        asked, cards, lines = [], [], []

        def path(key, **more):
            asked.append(key)
            if key in refused:
                raise RuntimeError("refused")
            return Path("folder") / key

        def card():
            cards.append(1)
            return there
        globals().update(w2vbert_missing=lambda: None, converted_missing=lambda device: package, model_file_path=path,
                         model_file_present=lambda key, full=False: key in held and not (full and key in damaged),
                         card_possible=card, log=lines.append, fallback=lambda where, exc: None, PROCESSOR_INT8=switch, INT8_FAILED=False, CARD_FILES_FAILED=False, CONVERTED_WEIGHTS="fp32",
                         CONVERTED_IN_USE=None, LEAN_IMPORTS=True, CONVERTED_FILES=None, FILES_WHEN_NEEDED=kept is not None, BOUNDARY_HEAD=True,
                         BOUNDARY_HEAD_FILE=None, BOUNDARY_WEIGHTS=None, BOUNDARY_FEATS=None, _BOUNDARY_LOADED={}, _BOUNDARY_REFUSED=set())
        try:
            got = work(None if kept is None else lambda converted: converted in kept)
            return got, tuple(asked), len(cards), any("WARNING" in x for x in lines)
        finally:
            globals().update(real)

    def picked(kept):
        """What pick_engine gives, the graph the run starts from and whether it leaves the card alone."""
        return pick_engine("cpu", kept), CONVERTED_FILES and CONVERTED_FILES[1].name, CARD_FILES_FAILED

    pick = lambda kept: pick_engine("cpu", kept)                            # noqa: E731
    head = lambda kept: boundary_features(None, "wo0", Path("nowhere"), "cpu", 10, again=False)      # noqa: E731
    published = MODEL_COMPONENTS["aligner"]
    every = (*full, *int8, "w2vbert_model")
    return _check_all("files when needed", [
        ("off: a run asks for its files and the card, kept letters or not", run(pick), (("w2vbert", True, False), small + int8, 1, False)),
        ("on, kept letters: no file, no card", run(pick, (True,)), (("w2vbert", True, True), (), 0, False)),
        ("on, nothing kept: as off", run(pick, ()), run(pick)),
        ("on, kept letters, files not to be had: none asked for", run(pick, (True,), every), (("w2vbert", True, True), (), 0, False)),
        ("on, nothing kept, files not to be had: as off, version 11's engine", (run(pick, (), every), run(pick, (), every)[0]),
         (run(pick, None, every), ("mms", False, False))),
        ("on, the published model's letters kept: only the converted one's files are tried", run(pick, (False,), every),
         (("w2vbert", False, True), run(pick, None, every)[1][:-len(published)], run(pick, None, every)[2], False)),
        ("on, no ONNX Runtime, the published model's letters kept: no file", run(pick, (False,), every, "none here"), (("w2vbert", False, True), (), 0, False)),
        ("a card's weights not to be had: the 8 bit ones on the processor", run(picked, (), full[1:], there=True)[:2],
         ((("w2vbert", True, False), "w2vbert_onnx_q", True), small + full + small + int8)),
        ("... nor those: the published model", run(picked, (), (full[1], int8[1]), there=True)[0], (("w2vbert", False, False), None, True)),
        ("... without the 8 bit switch: the published model, as version 15", run(picked, (), full[1:], there=True, switch=False)[:2],
         ((("w2vbert", False, False), None, False), small + full + published)),
        ("... to be had: the card's", run(picked, (), there=True)[0], (("w2vbert", True, False), "w2vbert_onnx", False)),
        ("off, letters kept, the head's file missing: asked for", run(head, None, ("w2vbert_bhead",))[:2], (None, ("w2vbert_bhead",))),
        ("on, letters kept, the head's file missing: not asked for", run(head, (True,), ("w2vbert_bhead",)), (None, (), 0, False)),
        ("on, letters kept, the head's file damaged: not asked for", run(head, (True,), held=("w2vbert_bhead",), damaged=("w2vbert_bhead",)), (None, (), 0, False)),
    ])


def self_test_card_verdict() -> int:
    """Pins CARD_VERDICT (standard library only, the card, ONNX Runtime and the clock faked): what stops a
    run before a model's weights are read, which refusals are kept and when a run may rely on them, what
    ends them, and that a card that passes is never remembered; and graphics_drivers noticing an update."""
    import contextlib
    import io
    import tempfile

    hour, day = 3600.0, 86400.0
    names = ("CARD_VERDICT", "_CARD_REFUSED", "_NO_CARD_FOR", "CARD_VERDICT_DIR", "timing_card_verdicts", "adapter_fingerprint", "converted_session",
             "graphics_device_listed", "webgpu_probe", "fallback", "PROCESSOR_INT8", "INT8_FAILED", "BOUNDARY_HEAD", "CONVERTED_WEIGHTS",
             "card_possible", "model_file_path", "SETUP_SIZE", "retire_published_model")
    real, real_time = {k: globals()[k] for k in names}, time.time

    def runs(*steps, switch="refusals"):
        """One install over several runs, each step (seconds since the first run, machine, what the full check
        finds or None): per run "kept", "adapter" or "software" when the card is refused before the
        weights are read, else "checked"."""
        out = []
        with tempfile.TemporaryDirectory() as tmp:
            try:
                for at, machine, found in steps:
                    here = {"adapter": True, "device": True, "speed": 5.0, "key": "a", **machine}
                    opened = []

                    def open_small(graph, threads, card):
                        opened.append(card)
                        if not here["adapter"]:
                            raise RuntimeError("the session runs on ['CPUExecutionProvider'], not the graphics card")

                    globals().update(CARD_VERDICT=switch, _CARD_REFUSED=None, CARD_VERDICT_DIR=Path(tmp), adapter_fingerprint=lambda: here["key"],
                                     timing_card_verdicts=lambda: CardVerdicts(Path(tmp) / "v.json", "rules", "the test"),
                                     converted_session=open_small, graphics_device_listed=lambda: here["device"],
                                     webgpu_probe=lambda threads: (False, "x", here["speed"]), fallback=lambda where, exc: None)
                    time.time = lambda: 1e9 + at
                    why = card_refused()
                    if card_refused() != why:
                        out.append("two answers in one run")
                    if why is None:
                        out.append("checked")
                        kept = timing_card_verdicts()
                        if found == "pass":
                            kept.forget()
                        elif found == "numbers":
                            kept.keep("numbers", "wrong")
                        elif found is not None and found != "error":
                            kept.keep("slow", "slow", faster=found)
                    else:
                        out.append("adapter" if "session runs on" in why else "kept" if not opened else "software")
            finally:
                time.time = real_time
                globals().update(real)
        return out

    def drivers(change):
        """Whether graphics_drivers answers differently after `change` on a made up Linux root."""
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for name, text in (("sys/module/nvidia/version", "580.1"), ("usr/lib64/libv.so", "one"),
                               ("usr/share/vulkan/icd.d/v.json", '{"ICD": {"library_path": "libv.so"}}')):
                (root / name).parent.mkdir(parents=True, exist_ok=True)
                (root / name).write_text(text)
            before = graphics_drivers(tmp)
            change(root)
            return bool(before) and before != graphics_drivers(tmp)

    def says(*steps):
        """What each run of one install logs on a machine whose card is refused before the weights are read:
        steps of (seconds since the first run, whether there is an adapter)."""
        from types import SimpleNamespace

        runtime, no_gpu, printed = sys.modules.get("onnxruntime"), os.environ.pop("TYPEBEAT_ALIGNER_NO_GPU", None), io.StringIO()
        sys.modules["onnxruntime"] = SimpleNamespace(get_available_providers=lambda: ["WebGpuExecutionProvider"], __version__="0")
        with tempfile.TemporaryDirectory() as tmp:
            try:
                for at, adapter in steps:
                    def open_small(graph, threads, card):
                        if not adapter:
                            raise RuntimeError("no adapter")
                    globals().update(CARD_VERDICT="refusals", _CARD_REFUSED=None, CARD_VERDICT_DIR=Path(tmp), adapter_fingerprint=lambda: "a",
                                     converted_session=open_small,
                                     timing_card_verdicts=lambda: CardVerdicts(Path(tmp) / "v.json", "rules", "the test"),
                                     graphics_device_listed=lambda: False, webgpu_probe=lambda threads: (False, "x", 0.2), fallback=lambda where, exc: None)
                    time.time = lambda: 1e9 + at
                    with contextlib.redirect_stdout(printed):
                        card_or_processor(Path("graph"), 1, None, Path(tmp))
            finally:
                time.time = real_time
                globals().update(real)
                if no_gpu is not None:
                    os.environ["TYPEBEAT_ALIGNER_NO_GPU"] = no_gpu
                if runtime is None:
                    del sys.modules["onnxruntime"]
                else:
                    sys.modules["onnxruntime"] = runtime
        return [line.partition("] ")[2] for line in printed.getvalue().splitlines()]

    def reads(**change):
        """Whether a run relies on a software adapter's verdict whose file was changed (a None takes the entry out)."""
        with tempfile.TemporaryDirectory() as tmp:
            try:
                globals().update(adapter_fingerprint=lambda: "a")
                kept = CardVerdicts(Path(tmp) / "v.json", "rules", "the test")
                time.time = lambda: real_time() - hour
                kept.keep("software", "slow", faster=0.1)
                time.time = real_time                                             # found twice, an hour apart
                kept.keep("software", "slow", faster=0.1)
                v = dict(json.loads(kept.path.read_text(encoding="utf-8")), **change)
                kept.path.write_text(json.dumps({k: x for k, x in v.items() if x is not None}), encoding="utf-8")
                return kept.read() is not None
            finally:
                time.time = real_time
                globals().update(real)

    def full_disk():
        """The files in the work folder after a note that could not be put in place, and whether that raised."""
        with tempfile.TemporaryDirectory() as tmp:
            at = Path(tmp) / "note.json"
            at.mkdir()                                     # nothing can be moved to this name
            try:
                write_note(at, {"kind": "none"})
            except OSError:
                return sorted(p.name for p in Path(tmp).iterdir()), True
            return sorted(p.name for p in Path(tmp).iterdir()), False

    def setup(adapter, told=True):
        """(what print_download_size leaves on standard output, what it and then ensure_model_files say on the
        error output, the last file fetched, whether a verdict is kept) in a processor install; told: the second
        process is given the size"""
        size, out, err = io.StringIO(), io.StringIO(), io.StringIO()
        with tempfile.TemporaryDirectory() as tmp:
            def open_small(graph, threads, card):
                if not adapter:
                    print("the runtime's own words")
                    raise RuntimeError("no adapter")

            def again(size=""):
                """A process of its own, as setup starts them."""
                globals().update(CARD_VERDICT="refusals", PROCESSOR_INT8=True, INT8_FAILED=False, BOUNDARY_HEAD=False, CONVERTED_WEIGHTS="fp32",
                                 _CARD_REFUSED=None, CARD_VERDICT_DIR=Path(tmp), adapter_fingerprint=lambda: "a", converted_session=open_small,
                                 card_possible=lambda: card_refused() is None, model_file_path=lambda key, **more: Path(key),
                                 timing_card_verdicts=lambda: CardVerdicts(Path(tmp) / "v.json", "rules", "the test"),
                                 graphics_device_listed=lambda: False, webgpu_probe=lambda threads: (False, "x", 0.2),
                                 SETUP_SIZE=size, retire_published_model=lambda: None)
            try:
                with contextlib.redirect_stderr(err):
                    again()
                    with contextlib.redirect_stdout(size):
                        print_download_size("aligner-onnx")
                    again(size.getvalue().strip() if told else "")
                    with contextlib.redirect_stdout(out):
                        got = ensure_model_files(component="aligner-onnx")
            finally:
                globals().update(real)
            return size.getvalue(), err.getvalue().count("no adapter"), str(got[-1]), (Path(tmp) / "v.json").exists()

    gone, soft = {"adapter": False}, {"device": False, "speed": 0.7}
    linux = [("drivers: the kernel module's version and the Vulkan library are part of the key, an unchanged machine is the same",
              [drivers(lambda r: (r / "sys/module/nvidia/version").write_text("580.2")),
               drivers(lambda r: (r / "usr/lib64/libv.so").write_text("another")), drivers(lambda r: None)], [True, True, False])
             ] if sys.platform.startswith("linux") else []
    return _check_all("card verdict", [
        ("a note that cannot be put in place leaves nothing beside it", full_disk(), (["note.json"], True)),
        ("off: nothing is asked and nothing is kept", runs((0, gone, None), (0, soft, None), (hour, {}, "numbers"), (3 * hour, {}, None), switch="off"),
         ["checked"] * 4),
        ("no adapter: refused, never kept, so a card that appears is checked at once", runs((0, gone, None), (1, gone, None), (2, {}, "pass")),
         ["adapter", "adapter", "checked"]),
        ("software adapter: refused on every run, relied on once found twice, an hour apart, for its time only",
         runs((0, soft, None), (1, soft, None), (2 * hour, soft, None), (3 * hour, soft, None), (6 * day, soft, None), (8 * day, soft, None), (9 * day, soft, None)),
         ["software", "software", "software", "kept", "kept", "software", "kept"]),
        ("log: a run that asked gives the reason, one that only read the kept refusal says that it did",
         [says((0, False), (2 * hour, False)), says((0, True), (2 * hour, True), (3 * hour, True))],
         [["timing model: on the processor (the graphics card failed its check: RuntimeError: no adapter)"] * 2,
          ["timing model: on the processor (the graphics card is not fast enough to be worth it: 0.2x the processor on the check clip)"] * 2
          + ["timing model: CPU (no usable graphics card, remembered from an earlier check)"]]),
        ("... so one slow moment of a card that is not listed is gone on the next run", runs((0, soft, None), (1, {"device": False}, "pass")),
         ["software", "checked"]),
        ("no device listed but a card's speed, or an error in the small graph: the full check decides",
         runs((0, {"device": False}, "pass"), (1, {"device": False, "speed": 0.0}, "pass")), ["checked"] * 2),
        ("wrong numbers: relied on once found twice, an hour apart",
         runs((0, {}, "numbers"), (60, {}, "numbers"), (2 * hour, {}, "numbers"), (3 * hour, {}, None), (6 * day, {}, None)),
         ["checked", "checked", "checked", "kept", "kept"]),
        ("... after its time one check more, and one refusal renews it",
         runs((0, {}, "numbers"), (hour, {}, "numbers"), (8 * day, {}, "numbers"), (9 * day, {}, None)), ["checked", "checked", "checked", "kept"]),
        ("a pass in between starts the count again", runs((0, {}, "numbers"), (hour, {}, "pass"), (2 * hour, {}, "numbers"), (2 * hour + 1, {}, None)),
         ["checked"] * 4),
        ("two refusals of different kinds are not the same one twice", runs((0, {}, "numbers"), (hour, {}, 0.1), (hour + 1, {}, None)), ["checked"] * 3),
        ("far too slow is kept as wrong numbers are, a little too slow never",
         [runs((0, {}, f), (2 * hour, {}, f), (3 * hour, {}, None))[-1] for f in (0.2, 0.5, 1.4)], ["kept", "checked", "checked"]),
        ("an error is never kept", runs((0, {}, "error"), (2 * hour, {}, "error"), (4 * hour, {}, None)), ["checked"] * 3),
        ("a pass is never remembered", runs((0, {}, "pass"), (hour, {}, "pass"), (2 * hour, {}, None)), ["checked"] * 3),
        ("another adapter, driver or version, and a clock set back: checked again",
         [runs((0, soft, None), (hour, soft, None), (hour + at, {"key": key}, None))[-1] for at, key in ((1, "a"), (1, "b"), (-1, "a"))],
         ["kept", "checked", "checked"]),
        ("a file without its reason or time is no verdict",
         [reads(), reads(why=None), reads(why=5), reads(when=None), reads(when=float("nan")), reads(acts=None)], [True] + [False] * 5),
        ("setup: the size alone on standard output, the rest of what asking for the card says beside it, and a refusal kept",
         [setup(False), setup(True)], [("590 MB\n", 1, "w2vbert_onnx_q_data", False), ("590 MB\n", 0, "w2vbert_onnx_q_data", True)]),
        ("setup: the card is asked for again only by a fetch that is not told the size", setup(False, told=False), ("590 MB\n", 2, "w2vbert_onnx_q_data", False)),
        *linux,
    ])


def self_test_shipped_weights() -> int:
    """Pins when the shipped full precision weights are deleted (standard library only; the card, the clock, the
    model folder and the files faked): SHIPPED_WEIGHTS_KEPT_S after the first of the runs that found no card,
    by a run that asked and aligned on the 8 bit weights, that one file only, and never while anything about
    them, the card or the 8 bit files is in doubt; and which files later runs then take."""
    import contextlib
    import hashlib
    import io
    import tempfile
    from dataclasses import replace
    from types import SimpleNamespace

    day, start = 86400.0, 1.8e9
    names = ("CARD_VERDICT", "PROCESSOR_INT8", "CONVERTED_WEIGHTS", "CONVERTED_IN_USE", "INT8_FAILED", "INT8_TRIED", "CONVERTED_RAN_ON", "_CARD_REFUSED",
             "_NO_CARD_FOR", "CARD_VERDICT_DIR", "timing_card_verdicts", "adapter_fingerprint", "converted_session", "graphics_device_listed",
             "webgpu_probe", "fallback", "shipped_weights")
    real, rows, real_time, torch_here = {k: globals()[k] for k in names}, dict(MODEL_FILES), time.time, sys.modules.get("torch")
    big = MODEL_FILES["w2vbert_onnx_data"]
    big_at = f"{big.subdir}/{big.name}"
    none, soft, card, busy = "none", "software", "card", "busy"       # busy: a card that is listed and does not open

    def runs(*steps, before=lambda hub, work: None, after=lambda hub, work: None):
        """One install that holds every form of the weights, over several runs, each (days since the first, what
        asking for the card finds, {what else is different}): (per run "deleted", "kept" or "gone" for the shipped
        weights, the files deleted in all, the lines printed)"""
        out, printed = [], io.StringIO()
        with tempfile.TemporaryDirectory() as tmp:
            hub, work = Path(tmp) / "hub" / "checkpoints", Path(tmp) / "work"
            for key in (*converted_model_keys("fp32"), "w2vbert_onnx_q", "w2vbert_onnx_q_data", "w2vbert_onnx_x", "w2vbert_onnx_x_data", "w2vbert_model"):
                data = key.encode()
                MODEL_FILES[key] = replace(rows[key], size=len(data), sha256=hashlib.sha256(data).hexdigest())
                path = hub / rows[key].subdir / rows[key].name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(data)
                os.utime(path, (start - day, start - day))
            files = lambda: {p.relative_to(hub).as_posix() for p in hub.rglob("*") if p.is_file()}
            all_files = files()
            sys.modules["torch"] = SimpleNamespace(hub=SimpleNamespace(get_dir=lambda: str(hub.parent)))
            try:
                before(hub, work)
                for at, found, *other in steps:
                    other, held = dict(*other), (hub / big_at).is_file()

                    def open_small(graph, threads, card):
                        if found in (none, busy):
                            raise RuntimeError("no adapter")

                    globals().update({"CARD_VERDICT": "refusals", "PROCESSOR_INT8": True, "INT8_FAILED": False, "INT8_TRIED": True,
                                      "CONVERTED_RAN_ON": "onnxruntime", "CONVERTED_WEIGHTS": "half-download"}, CONVERTED_IN_USE=None, _CARD_REFUSED=None, _NO_CARD_FOR=None,
                                     CARD_VERDICT_DIR=work, adapter_fingerprint=lambda: "a", converted_session=open_small,
                                     timing_card_verdicts=lambda: CardVerdicts(work / "v.json", "rules", "the test"),
                                     graphics_device_listed=lambda: found in (card, busy), webgpu_probe=lambda threads: (False, "x", 0.2),
                                     fallback=lambda where, exc: None)
                    globals().update({k: v for k, v in other.items() if k in names})
                    time.time = lambda: start + at * day
                    with contextlib.redirect_stdout(printed):
                        if other.get("asks", True):                      # False: TYPEBEAT_ALIGNER_NO_GPU, or no graphics runtime
                            if card_refused() is None and "full" in other:
                                timing_card_verdicts().keep("numbers", other["full"])      # what the full check found
                        if other.get("ends", True):                      # False: setup, a run on kept letters, one that failed
                            retire_shipped_weights()
                    out.append("gone" if not held else "kept" if (hub / big_at).is_file() else "deleted")
                after(hub, work)
                gone = all_files - files()
            finally:
                time.time = real_time
                globals().update(real)
                MODEL_FILES.clear()
                MODEL_FILES.update(rows)
                if torch_here is None:
                    sys.modules.pop("torch", None)
                else:
                    sys.modules["torch"] = torch_here
        return out, sorted(gone), [line.partition("] ")[2] for line in printed.getvalue().splitlines()]

    def deleted(*steps, **k):
        return runs(*steps, **k)[0]

    def spoil(key, data=None):
        """A `before` that gives a file other bytes, or takes it away."""
        def do(hub, work):
            path = hub / rows[key].subdir / rows[key].name
            path.unlink() if data is None else path.write_bytes(data)
        return do

    def note(text):
        def do(hub, work):
            work.mkdir()
            (work / NO_CARD_FILE).write_text(text, encoding="utf-8")
        return do

    def linked(hub, work):
        """The weights are a link to a file somewhere else."""
        path, other = hub / big_at, hub.parent / "elsewhere"
        os.replace(path, other)
        path.symlink_to(other)

    def linked_folder(hub, work):
        """The folder of the weights is a link to one somewhere else."""
        folder, other = (hub / big_at).parent, hub.parent / "elsewhere"
        os.replace(folder, other)
        folder.symlink_to(other, target_is_directory=True)

    def no_delete(hub, work):
        """Another run has the weights open, and the system refuses to delete them."""
        class Open(type(Path())):
            def unlink(self, missing_ok=False):
                if self.name == big.name:
                    raise PermissionError("in use")
                super().unlink(missing_ok=missing_ok)
        globals()["shipped_weights"] = lambda: Open(hub / big_at)

    def later():
        """After a deletion: the weights a run takes, whether one whose 8 bit weights fail is done again on other
        converted ones (no: the published model does it), and the weights taken when they cannot be had"""
        got = []

        def after(hub, work):
            globals().update(CONVERTED_IN_USE=None, INT8_FAILED=False, INT8_TRIED=True)
            os.replace(hub / rows["w2vbert_onnx_x_data"].subdir / big.name, hub / "aside")      # an install that never had them
            got.append([MODEL_FILES[k].subdir for k in first_converted_keys()[4:]])
            got.append(int8_run_failed(RuntimeError("failed")))
            globals().update(INT8_FAILED=True)
            got.append([MODEL_FILES[k].subdir for k in first_converted_keys()[4:]])
        runs((0, none), (7, none), after=after)
        return got

    waited = ((0, none), (7, none))
    links = [("weights kept elsewhere, behind a link to them or to their folder, are left alone",
              [deleted(*waited, before=link) for link in (linked, linked_folder)], [["kept"] * 2] * 2)] if os.name != "nt" else []
    return _check_all("shipped weights", [
        ("no adapter: deleted by the first run 7 days after the first that found none, that file alone, with one line",
         runs((0, none), (3, none), (6.9, none), (7, none), (8, none)),
         (["kept", "kept", "kept", "deleted", "gone"], [big_at], [f"removed w2vbert.onnx.data ({size_words(len('w2vbert_onnx_data'))})"])),
        ("the line's size for the file as shipped", f"removed {big.name} ({size_words(big.size)})", "removed w2vbert.onnx.data (2.3 GB)"),
        ("a software adapter: the same, by a run that asked, not by one that read the kept refusal",
         deleted((0, soft), (0.1, soft), (7.05, soft), (7.2, soft)), ["kept", "kept", "kept", "deleted"]),
        ("setup asks too and deletes nothing itself", deleted((0, none, {"ends": False}), (7, none, {"ends": False}), (7.1, none)), ["kept", "kept", "deleted"]),
        ("one run is never enough", deleted((30, none)), ["kept"]),
        ("a card in between starts the count again", deleted((0, none), (3, card), (7, none), (13.9, none), (14, none)), ["kept"] * 4 + ["deleted"]),
        ("the other kind of refusal starts it again", deleted((0, none), (7, soft), (14.5, soft)), ["kept", "kept", "deleted"]),
        ("a card now: kept, however long there was none", deleted((0, none), (8, card)), ["kept"] * 2),
        ("a card that is there and does not open, at two moments or in between: kept",
         [deleted((0, busy), (8, busy)), deleted((0, none), (3, busy), (8, none)), deleted((0, none), (8, busy))], [["kept"] * 2, ["kept"] * 3, ["kept"] * 2]),
        ("a card refused for its numbers, by the full check or by what is kept of it: kept",
         deleted((0, none), (1, card, {"full": "wrong"}), (1.1, card, {"full": "wrong"}), (8, none), (9, card)), ["kept"] * 5),
        ("a clock set back starts it again", deleted((0, none), (-1, none), (5.9, none), (6, none)), ["kept"] * 3 + ["deleted"]),
        ("a first date from before the weights were there does not count",
         deleted((0, none), (7, none), before=note(json.dumps({"kind": "none", "since": 1e9}))), ["kept", "deleted"]),
        ("a note that cannot be read, or without a date, does not count",
         [deleted((0, none), before=note(text)) for text in ("", "{", "[]", '{"kind": "none"}', '{"kind": "none", "since": NaN}', '{"kind": "none", "since": "x"}',
                                                             '{"since": 1799990000}')], [["kept"]] * 7),
        ("... a good one does", deleted((7, none), before=note(json.dumps({"kind": "none", "since": start}))), ["deleted"]),
        ("a run that did not ask for the card", deleted((0, none), (8, none, {"asks": False})), ["kept"] * 2),
        ("a run that did not align on the 8 bit weights: they failed, the graph was never opened, no model ran, a card did it",
         [deleted((0, none), (8, none, other)) for other in ({"INT8_FAILED": True}, {"INT8_TRIED": False}, {"CONVERTED_RAN_ON": None},
                                                             {"CONVERTED_RAN_ON": "onnxruntime-webgpu"}, {"ends": False})], [["kept"] * 2] * 5),
        ("either switch off: kept", [deleted((0, none), (8, none, {switch: off})) for switch, off in (("PROCESSOR_INT8", False), ("CARD_VERDICT", "off"))],
         [["kept"] * 2] * 2),
        ("8 bit files that are missing, cut short or damaged, their graph too, or a small file: kept",
         [deleted(*waited, before=spoil(key, data)) for key, data in (
             ("w2vbert_onnx_q_data", None), ("w2vbert_onnx_q_data", b"short"), ("w2vbert_onnx_q_data", bytes(len("w2vbert_onnx_q_data"))),
             ("w2vbert_onnx_q", None), ("w2vbert_onnx_q", bytes(len("w2vbert_onnx_q"))), ("w2vbert_vocab", None))], [["kept"] * 2] * 6),
        ("a file of that name with another size is not the shipped one", deleted(*waited, before=spoil("w2vbert_onnx_data", b"other")), ["kept"] * 2),
        ("no shipped weights: nothing to do, no line", runs(*waited, before=spoil("w2vbert_onnx_data"))[::2], (["gone"] * 2, [])),
        ("the system refuses to delete them: kept, no line", runs(*waited, before=no_delete), (["kept"] * 2, [], [])),
        ("later runs: the 8 bit weights; the published model when they fail; the half precision download when they cannot be had",
         later(), [[rows["w2vbert_onnx_q"].subdir], False, [rows["w2vbert_onnx_x"].subdir]]),
        *links,
    ])


def self_test_attention() -> int:
    """Pins attention_by_distance: on a small random model of the same kind (needs torch and
    transformers; skipped without them), the rewritten layers give the published layers' output to
    rounding, on a window with a padded last frame, on a window longer than the distance limits, and
    on a second window of another length after the first; and a layer asked for its attention
    weights runs as published."""
    try:
        import torch
        from transformers import Wav2Vec2BertConfig, Wav2Vec2BertForCTC
    except Exception as exc:
        print(f"attention self-test: skipped ({type(exc).__name__}: {exc})")
        return 0
    torch.manual_seed(0)
    config = Wav2Vec2BertConfig(hidden_size=32, num_hidden_layers=2, num_attention_heads=4, intermediate_size=64,
                                feature_projection_input_dim=16, position_embeddings_type="relative_key",
                                left_max_position_embeddings=6, right_max_position_embeddings=2, vocab_size=12,
                                add_adapter=False, conv_depthwise_kernel_size=3)
    published, rewritten = Wav2Vec2BertForCTC(config).eval(), Wav2Vec2BertForCTC(config).eval()
    rewritten.load_state_dict(published.state_dict())
    make_index = attention_by_distance(rewritten)

    def compare(frames, pad):
        x = torch.randn(1, frames, 16)
        mask = torch.ones(1, frames, dtype=torch.long)
        if pad:
            mask[0, -1] = 0
        with torch.no_grad():
            want = published(input_features=x, attention_mask=mask).logits
            make_index(frames, x.device)
            got = rewritten(input_features=x, attention_mask=mask).logits
        return round(float((want - got).abs().max()), 6)

    with torch.no_grad():
        make_index(9, torch.device("cpu"))
        weights = rewritten(input_features=torch.randn(1, 9, 16), output_attentions=True).attentions
    return _check_all("attention", [
        ("a window with a padded last frame", compare(9, True), 0.0),
        ("a window longer than the distance limits", compare(23, False), 0.0),
        ("the next window, of another length", compare(14, True), 0.0),
        ("asked for its weights: the published layer, which returns them", all(w is not None for w in weights), True),
    ])


def self_test_espeak() -> int:
    """Pins the version 11 espeak-ng start-up guards (standard library only): espeak_data_path's
    decision order on scratch trees with an injected platform and cache root, and espeak_probe
    turning a child that ends in os._exit(1) (what espeak's C exit(1) looks like from outside), or
    hangs, into a RuntimeError, once per process and arguments."""
    import tempfile

    def outcome(fn):
        try:
            return fn()
        except RuntimeError as exc:
            return f"RuntimeError: {exc}"

    def raises(fn):
        got = outcome(fn)
        return isinstance(got, str) and got.startswith("RuntimeError: ")

    tmp = tempfile.mkdtemp(prefix="espeak-selftest-")
    try:
        def tree(*parts, phontab=True):
            d = os.path.join(tmp, *parts)
            os.makedirs(os.path.join(d, "voices"))
            Path(d, "voices", "en").write_text("en", encoding="utf-8")
            if phontab:
                Path(d, "phontab").write_bytes(b"phontab")
            return d

        lab = tree("lab", "espeak-ng-data")
        jose = tree("Jos\u00e9", "espeak-ng-data")
        bare = tree("bare", "espeak-ng-data", phontab=False)
        cache = os.path.join(tmp, "cache")
        sub = os.path.join(cache, ESPEAK_CACHE_SUBDIR)
        dest = os.path.join(sub, "espeak-ng-data-0.0.test")

        def pick(src, root="", tag="0.0.test", windows=True):
            return outcome(lambda: espeak_data_path(src, windows=windows, cache_root=root, tag=tag))

        cases = [
            ("ascii: is_ascii_path", (is_ascii_path("C:/lab/x"), is_ascii_path("C:/Jos\u00e9/x")), (True, False)),
            ("not Windows: a non-ASCII path passes through", pick(jose, windows=False), jose),
            ("no phontab: raises", raises(lambda: espeak_data_path(bare, windows=False)), True),
            ("non-ASCII on Windows, no cache root: raises", raises(lambda: espeak_data_path(
                jose, windows=True, cache_root="")), True),
            ("non-ASCII cache root: raises before creating anything",
             (raises(lambda: espeak_data_path(jose, windows=True, cache_root=os.path.join(tmp, "Jos\u00e9-cache"),
                                              tag="t")),
              os.path.exists(os.path.join(tmp, "Jos\u00e9-cache"))), (True, False)),
        ]
        # the cases below need an ASCII scratch dir (a profile named José has none under TEMP)
        if resolves_ascii(tmp):
            first = pick(jose, root=cache)
            Path(dest, "marker").write_text("kept", encoding="utf-8")
            again = pick(jose, root=cache)
            stray = os.path.join(sub, "espeak-ng-data-s")
            os.makedirs(stray)
            Path(sub, "espeak-ng-data-f").write_text("a file where the copy goes", encoding="utf-8")
            a_file = os.path.join(tmp, "a-file")
            Path(a_file).write_text("x", encoding="utf-8")
            cases += [
                ("ascii: passes through on Windows", pick(lab), lab),
                ("non-ASCII: copied to the cache", first, dest),
                ("copy: the whole tree", Path(dest, "voices", "en").is_file(), True),
                ("copy: reused, not copied again", (again, Path(dest, "marker").is_file()), (dest, True)),
                ("copy: a stray tree without phontab is replaced",
                 (pick(jose, root=cache, tag="s"), Path(stray, "phontab").is_file()), (stray, True)),
                ("copy: a failed rename raises and leaves no temporary",
                 (raises(lambda: espeak_data_path(jose, windows=True, cache_root=cache, tag="f")),
                  [n for n in os.listdir(sub) if n.endswith(".tmp")]), (True, [])),
                ("copy: a cache root that cannot be written raises",
                 raises(lambda: espeak_data_path(jose, windows=True, cache_root=a_file, tag="t")), True),
            ]
            # an ASCII name that resolves to a non-ASCII dir (a junction; phonemizer resolves it)
            link = os.path.join(tmp, "link")
            try:
                import _winapi
                _winapi.CreateJunction(os.path.dirname(jose), link)
            except Exception:
                link = None
            if link:
                cases.append(("ASCII junction to a non-ASCII dir: copied",
                               pick(os.path.join(link, "espeak-ng-data"), root=cache, tag="j"),
                               os.path.join(sub, "espeak-ng-data-j")))

        exits = [sys.executable, "-c", "import os, sys; sys.stderr.write('Error processing file phontab' + chr(10)); "
                                       "sys.stderr.flush(); os._exit(1)"]
        calls = os.path.join(tmp, "probe-calls.txt")
        counted = [sys.executable, "-c", f"open({calls!r}, 'a').write('x'); import os; os._exit(1)"]
        cases += [
            ("probe: a passing child", outcome(lambda: espeak_probe("lib", "data", cmd=[sys.executable, "-c", "pass"])),
             None),
            ("probe: a child ending in exit(1) raises, naming the exit code and its last line",
             outcome(lambda: espeak_probe("lib", "data", cmd=exits)),
             "RuntimeError: espeak-ng failed its start-up check in a child process "
             "(exit code 1: Error processing file phontab)"),
            ("probe: a hung child raises",
             outcome(lambda: espeak_probe("lib", "data", cmd=[sys.executable, "-c", "import time; time.sleep(30)"],
                                          timeout=1.0)),
             "RuntimeError: espeak-ng failed its start-up check in a child process (no answer within 1 s)"),
            ("probe: once per process and arguments",
             (raises(lambda: espeak_probe("lib", "data", cmd=counted)),
              raises(lambda: espeak_probe("lib", "data", cmd=counted)),
              Path(calls).read_text(encoding="utf-8")), (True, True, "x")),
        ]
        return _check_all("espeak", cases)
    finally:
        link = os.path.join(tmp, "link")
        if os.path.isdir(link):
            os.rmdir(link)          # the junction alone, never what it points at
        shutil.rmtree(tmp, ignore_errors=True)


# --------------------------------------------------------------------------
# Version 10: the opt-in fused evidence path (--evidence fused)
# --------------------------------------------------------------------------
#
# Nothing in this section runs, and none of its dependencies (phonemizer, espeakng_loader, the
# QMUL weights) is imported or loaded, unless --evidence fused is on the command line; the default
# path never calls into it. See the module docstring's version 10 entry for what it does and the
# measured effects.

FUSED_REVIEW_MS = 200            # |version 9 start - QMUL path start| above this flags a word "review"
FUSED_STAR_PENALTY = {"ref": 2.0, "auto": 0.0}   # the QMUL path's constant '*' column: -penalty nats
FUSED_EP_WEIGHT = 1.0            # the emission product: w * max(log P_QMUL(phone), floor) per letter
FUSED_EP_FLOOR = -8.0
FUSED_GUARD_MS = {"ref": 5000, "auto": None}   # --fuse qmul only: a QMUL-path start this far
                                 # from version 9's keeps version 9's (None: no guard); guard_starts
FUSE_CHOICES = ("median3", "qmul", "ep")
FUSED_ENGLISH_ASCII = 0.9        # the language detector: this share of letters ASCII ...
FUSED_ENGLISH_COMMON = 0.2       # ... and this share of word tokens among ENGLISH_COMMON

# QMUL multilingual (Jiawen Huang, Emmanouil Benetos, Sebastian Ewert; ISMIR 2025 LBD; MIT), a mel
# CRNN trained with CTC on 16 kHz DALI vocals: 69 espeak IPA phones, ' ' (69, between words), unk
# (70, any phone outside the inventory) and blank (71). The checkpoint is fetched once from a pinned
# commit and checked against its sha256.
QMUL_COMMIT = "ca1a3923d6c8bf7d20eefa1080f3f104a6173d38"
QMUL_URL = ("https://raw.githubusercontent.com/jhuang448/LyricsAlignment-Multilingual/"
            f"{QMUL_COMMIT}/checkpoints/checkpoint_Baseline")
QMUL_SHA256 = "d541bde0a0e2759c5eac1ee7b70e06169a2aada504bc2359a98c7de4344d4dfe"
QMUL_FILE = f"qmul_multilingual_baseline_{QMUL_COMMIT[:10]}.pt"
QMUL_SR = 22050
QMUL_N_FFT = 512
QMUL_MEL_HOP = 256
QMUL_POOL_T = 3
QMUL_HOP_S = QMUL_POOL_T * QMUL_MEL_HOP / QMUL_SR      # 768 / 22050 s per output frame
# output frame k is the max-pool of mel frames 3k .. 3k + 2 (centred on samples (3k + 1) * 256), so
# its 768-sample cell starts 128 samples before 768k
QMUL_OFFSET_S = -(QMUL_MEL_HOP // 2) / QMUL_SR
QMUL_PROB_FLOOR = 5.5e-11        # the authors add uniform(1e-11, 1e-10) before the log: its mean
QMUL_CNN_CHUNK = 1500            # output frames per CNN chunk (exact: the CNN sees +-3 mel frames)
QMUL_IPA = ['a', 'aɪ', 'aʊ', 'b', 'd', 'dʒ', 'e', 'ee', 'eɪ', 'eː', 'f', 'h', 'i', 'iː', 'j',
            'k', 'l', 'm', 'n', 'o', 'oʊ', 'oː', 'p', 'r', 's', 'ss', 't', 'ts', 'tʃ', 'tː',
            'u', 'uː', 'v', 'w', 'x', 'y', 'z', 'æ', 'ç', 'ð', 'ŋ', 'ɐ', 'ɑː', 'ɑːɹ', 'ɑ̃',
            'ɔ', 'ɔː', 'ɔ̃', 'ə', 'ɚ', 'ɛ', 'ɛ̃', 'ɜ', 'ɜː', 'ɡ', 'ɣ', 'ɪ', 'ɲ', 'ɹ', 'ɾ', 'ʁ',
            'ʃ', 'ʊ', 'ʊɹ', 'ʌ', 'ʒ', 'ʝ', 'β', 'θ', ' ']
QMUL_VOCAB = QMUL_IPA + ["unk", "blank"]
QMUL_SEP, QMUL_UNK, QMUL_BLANK = 69, 70, 71
# Every QMUL column the decoders place becomes one pseudo-letter from the CJK Unified Ideographs
# block: alphabetic (syllable_count keeps it), caseless and matched by no pyphen pattern.
PSEUDO_BASE = 0x4E00
IPA_VOWEL_LEADS = set("aeiouyæɐɑɒɔəɚɛɜɞɘɤɨɪɯɵøœɶʉʊʌ")
LETTER_VOWELS = set("aeiouy")

# The ~150 most common words of English song lyrics, minus the short ones that are just as common
# in romaji or the other big lyric languages (a, i, no, to, me, so, do, in, on, an, am, he, man, go,
# oh, yeah): a romaji or Spanish sheet must not read as English through its particles.
ENGLISH_COMMON = frozenset("""
the and you it is of that my your we for with this all what don't can when are know just like love
but not be was have will they she her his him there from out up get got now one time never every
baby see say way make take want need feel heart night day down let come if how why where who would
could should been had has our us them their then than only still back into over away too more here
can't won't i'm i'll i've i'd you're you'll you've we're we'll they're that's there's it's what's
she's he's gonna wanna think tell give keep look life world eyes mind light right something nothing
everything always really good little some about because cause were did does didn't doesn't isn't
ain't said at by or as ever again around through without inside tonight forever together alone
hold home dream fall run stay leave find found lost free bring remember believe everybody someone
anything maybe girl boy hand hands face these those which while same other another even much many
own new old made knew let's myself yourself far long last
""".split())


def fused_language_name(name: str) -> str:
    """The game's canonical language name ('english', 'japanese', ...) from --lyrics-language,
    lower-cased; English codes (en, en-us, en_GB, ...) read as 'english'. Pure."""
    n = (name or "").strip().lower()
    if n in ("en", "eng") or re.fullmatch(r"en[-_][a-z]{2}", n):
        return "english"
    return n


def detect_english(texts) -> tuple:
    """The conservative detector behind --evidence fused when --lyrics-language is absent: English
    only when the lyrics are ASCII-dominant (FUSED_ENGLISH_ASCII of their letters) AND at least
    FUSED_ENGLISH_COMMON of their word tokens are ENGLISH_COMMON words. texts: the lyric lines.
    Returns (is_english, ascii share of letters, common-word share of tokens). Standard library only."""
    letters = [c for t in texts for c in t if c.isalpha()]
    ascii_share = sum(1 for c in letters if c.isascii()) / len(letters) if letters else 0.0
    toks = []
    for t in texts:
        for w in t.replace("’", "'").replace("‘", "'").lower().split():
            w = re.sub(r"^[^\w']+|[^\w']+$", "", w).strip("'")
            if any(c.isalpha() for c in w):
                toks.append(w)
    common = sum(1 for w in toks if w in ENGLISH_COMMON) / len(toks) if toks else 0.0
    return (bool(toks) and ascii_share >= FUSED_ENGLISH_ASCII and common >= FUSED_ENGLISH_COMMON,
            ascii_share, common)


def fused_plan(lines, mode: str, vocal_mode: str, lyrics_language, fuse: str) -> dict:
    """Decides whether --evidence fused applies to this song (logged either way). It applies to an
    aligned stamped (ref) or plain (auto) song whose language is English: given by
    --lyrics-language, else by detect_english. Returns {"apply", "meta", ...}; the meta goes into the
    timing.json engine block whether or not the path applies, so the game can see why."""
    import copy

    meta = {"evidence": "mms", "evidence_requested": "fused"}
    plan = {"apply": False, "fuse": fuse, "meta": meta}
    if lyrics_language:
        lang, how = fused_language_name(lyrics_language), "flag"
    else:
        ok, a, c = detect_english([ln.display for ln in lines])
        lang = "english" if ok else "unknown"
        how = f"detected (ASCII share {a:.2f} of letters, common English share {c:.2f} of words)"
    meta.update(lyrics_language=lang, lyrics_language_source=how)
    if lang != "english":
        log(f"fused evidence: lyrics language {lang} ({how}); only English is validated, "
            f"running the version 9 path")
        meta["evidence_note"] = "not English"
        return plan
    if vocal_mode != "aligned" or mode not in ("ref", "auto"):
        why = f"vocal mode {vocal_mode}" if vocal_mode != "aligned" else f"anchor mode {mode}"
        log(f"fused evidence: not available with {why}; running the version 9 path")
        meta["evidence_note"] = f"not available with {why}"
        return plan
    log(f"fused evidence: lyrics language english ({how}); fuse {fuse}")
    plan.update(apply=True, pristine=copy.deepcopy(lines))
    return plan


# --- evidence -> the decoders' matrix (the same construction the bench validated)

def fused_lse(x, axis: int = 1):
    m = x.max(axis=axis, keepdims=True)
    m = np.where(np.isfinite(m), m, 0.0)
    return (m + np.log(np.exp(x - m).sum(axis=axis, keepdims=True))).squeeze(axis)


def fused_resample(logp, hop_s: float, offset_s: float, n_out: int, frame_s: float = FRAME_SEC):
    """[T, V] log-posteriors whose frame k covers offset_s + [k, k + 1) x hop_s -> [n_out, V] on the
    decoders' frame_s grid (frame g covers [g, g + 1) x frame_s), each target frame the
    overlap-weighted mean of the source PROBABILITIES, then the log, renormalised per frame (a
    20 ms frame straddling two source frames holds a mixture of what each heard). Frames outside
    the source repeat its edge frame. numpy only."""
    T, V = logp.shape
    if abs(hop_s - frame_s) < 1e-12 and abs(offset_s) < 1e-12:
        if T >= n_out:
            return logp[:n_out]
        return np.concatenate([logp, np.repeat(logp[-1:], n_out - T, axis=0)], axis=0)
    X = np.exp(logp.astype(np.float64))
    C = np.concatenate([np.zeros((1, V)), np.cumsum(X, axis=0)], axis=0)
    edges = (np.arange(n_out + 1) * frame_s - offset_s) / hop_s
    u = np.clip(edges, 0.0, float(T))

    def cum(x):
        k = np.minimum(np.floor(x).astype(np.int64), T - 1)
        return C[k] + (x - k)[:, None] * X[k]

    a, b = u[:-1], u[1:]
    width = b - a
    out = np.empty((n_out, V))
    ok = width > 1e-9
    out[ok] = (cum(b[ok]) - cum(a[ok])) / width[ok, None]
    left = (~ok) & (edges[:-1] < 0.5 * T)
    out[left] = X[0]
    out[(~ok) & ~left] = X[T - 1]
    out = np.log(np.maximum(out, 1e-38))
    out -= fused_lse(out)[:, None]
    return out.astype(np.float32)


def qmul_columns():
    """The QMUL columns the decoders see, in matrix order after the blank: every column but the
    blank and the word separator (merged into the blank). Returns (tokens, char_of {column: pseudo
    letter}, dictionary {char: matrix column, '*' last}, star_id, vowel_chars). Pure."""
    tokens = [c for c in range(len(QMUL_VOCAB)) if c not in (QMUL_BLANK, QMUL_SEP)]
    char_of = {c: chr(PSEUDO_BASE + j) for j, c in enumerate(tokens, start=1)}
    dictionary = {chr(PSEUDO_BASE): 0}
    dictionary.update({ch: j for j, ch in enumerate(char_of.values(), start=1)})
    star_id = len(tokens) + 1
    dictionary["*"] = star_id
    # a word's syllables are its vowel-phone groups (syllabify_token reads VOWELS); the unk class
    # counts as a vowel (on English lyrics 98 % of the phones it stands for are vowels)
    vowel_cols = {i for i, v in enumerate(QMUL_VOCAB) if i != QMUL_BLANK and v and v[0] in IPA_VOWEL_LEADS}
    vowel_cols.add(QMUL_UNK)
    vowels = {char_of[c] for c in vowel_cols if c in char_of}
    return tokens, char_of, dictionary, star_id, vowels


def qmul_prepare(logp, n_frames: int, star_penalty: float):
    """QMUL log-posteriors [Tq, 72] on its own grid -> float32 [n_frames, 72] on the 20 ms grid:
    blank first, the 70 placed columns, then a constant '*' column of -star_penalty, renormalised
    (MMS_FA's untrained '*' is the same construction with penalty 0). numpy only."""
    tokens, _, _, _, _ = qmul_columns()
    lp = logp.astype(np.float32).copy()
    cols = [QMUL_BLANK, QMUL_SEP]
    lp[:, QMUL_BLANK] = fused_lse(lp[:, cols].astype(np.float64)).astype(np.float32)
    lp = lp[:, [QMUL_BLANK] + tokens]
    lp = fused_resample(lp, QMUL_HOP_S, QMUL_OFFSET_S, n_frames)
    full = np.concatenate([lp.astype(np.float64), np.full((len(lp), 1), -float(star_penalty))], axis=1)
    return np.ascontiguousarray((full - fused_lse(full)[:, None]).astype(np.float32))


# --- lyrics -> QMUL pseudo-letters

def fused_normalise_word(word: str) -> str:
    """Lower-case, curly apostrophes to straight, accents stripped."""
    w = word.replace("’", "'").replace("‘", "'").replace("`", "'").lower()
    return "".join(c for c in unicodedata.normalize("NFD", w) if unicodedata.category(c) != "Mn")


def marks_to_spaces(w: str) -> str:
    """Punctuation but the apostrophe to spaces, and private characters (Co), which the game stores
    a mark the mapper escaped as (R\\&B)."""
    return "".join(" " if unicodedata.category(c)[0] == "P" and c != "'" or unicodedata.category(c) == "Co" else c
                   for c in w).strip()


# --- espeak-ng start-up (version 11)
#
# espeak-ng opens its data dir through the narrow (ANSI) C file API. On Windows a data path with any
# non-ASCII character (espeakng-loader installed under a user profile named José) therefore cannot
# be read, espeak falls back to the default compiled into the espeakng-loader wheel (its CI build
# dir, D:/a/espeakng-loader/...), and espeak_Initialize calls C exit(1) when phontab is not there
# either: the process ends with no except or finally running, so fused_stage never fell back to
# version 9. espeak_data_path hands espeak an ASCII path or raises before espeak is touched, and
# espeak_probe starts espeak in a child process first, so any other exit inside espeak's start-up
# is a RuntimeError (and the usual logged fall back) too. An 8.3 short name is no way round it:
# phonemizer's EspeakWrapper resolves the data path it is given (pathlib's resolve), which turns a
# short name back into the long one before espeak sees it.

ESPEAK_CACHE_SUBDIR = "typebeat"    # the ASCII copy: <ProgramData>/typebeat/espeak-ng-data-<tag>
ESPEAK_PROBE_TIMEOUT_S = 15.0       # a child Python, phonemizer's import and one word: about 1 s
_ESPEAK_PROBES = {}                 # one probe per process and (library, data path, command)


def is_ascii_path(path) -> bool:
    return all(ord(c) < 128 for c in str(path))


def resolves_ascii(path) -> bool:
    """The path, and what it resolves to (what phonemizer hands espeak), are both ASCII."""
    return is_ascii_path(path) and is_ascii_path(os.path.realpath(path))


def espeak_data_tag(src: str) -> str:
    """The ASCII copy's name tag: the espeakng-loader version (file-name safe), so an upgrade never
    reads an older copy; without readable metadata, a hash of the source's phontab instead."""
    try:
        from importlib.metadata import version
        tag = re.sub(r"[^A-Za-z0-9._-]", "_", version("espeakng-loader"))
        if tag:
            return tag
    except Exception as exc:
        fallback("espeak data tag, hashing phontab", exc)
    import hashlib
    with open(os.path.join(src, "phontab"), "rb") as f:
        return "h" + hashlib.sha256(f.read()).hexdigest()[:16]


def espeak_data_path(src=None, *, windows=None, cache_root=None, tag=None) -> str:
    """The espeak-ng data dir to hand espeak, or a RuntimeError raised before espeak is touched.
    In order, the first that applies:
      1. src (default espeakng_loader.get_data_path()) without phontab: RuntimeError;
      2. src itself, when the platform is not Windows or src resolves to an ASCII path;
      3. a copy at <cache_root>/typebeat/espeak-ng-data-<tag> (cache_root default %ProgramData%,
         tag default espeak_data_tag), only when cache_root is set and resolves to an ASCII path:
         reused when its phontab exists, else copied once into a temporary sibling that is renamed
         into place, so an interrupted or concurrent copy never leaves a half tree under the final
         name;
      4. RuntimeError.
    The keyword arguments exist for the self-test."""
    if src is None:
        import espeakng_loader
        src = espeakng_loader.get_data_path()
    src = str(src)
    windows = sys.platform == "win32" if windows is None else windows

    def has_phontab(d):
        return os.path.isfile(os.path.join(d, "phontab"))

    if not has_phontab(src):
        raise RuntimeError(f"the espeak-ng data has no phontab ({src})")
    if not windows or resolves_ascii(src):
        return src
    root = os.environ.get("ProgramData", "") if cache_root is None else str(cache_root)
    if not root or not resolves_ascii(root):
        raise RuntimeError(f"the espeak-ng data path is not ASCII ({src}) and there is no ASCII folder "
                           f"to copy it to (ProgramData: {root or 'unset'})")
    dest = os.path.join(root, ESPEAK_CACHE_SUBDIR, f"espeak-ng-data-{tag or espeak_data_tag(src)}")
    if has_phontab(dest):
        return dest
    tmp = f"{dest}.{os.getpid()}.tmp"
    try:
        os.makedirs(os.path.dirname(dest), exist_ok=True)
        shutil.rmtree(tmp, ignore_errors=True)
        shutil.copytree(src, tmp)
        if os.path.isdir(dest) and not has_phontab(dest):   # not a copy this function made
            shutil.rmtree(dest)
        try:
            os.rename(tmp, dest)
        except OSError:
            if not has_phontab(dest):  # unless a concurrent run renamed its own copy in first
                raise
    except OSError as exc:
        raise RuntimeError(f"could not copy the espeak-ng data to an ASCII folder ({dest}: {exc})") from None
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    if not has_phontab(dest):
        raise RuntimeError(f"the espeak-ng data copy has no phontab ({dest})")
    log(f"fused evidence: the espeak-ng data path is not ASCII, copied it to {dest}")
    return dest


_ESPEAK_PROBE_CODE = """\
import sys
from phonemizer.backend.espeak.wrapper import EspeakWrapper
if sys.argv[1]:
    EspeakWrapper.set_library(sys.argv[1])
if sys.argv[2]:
    EspeakWrapper.set_data_path(sys.argv[2])
from phonemizer.backend import EspeakBackend
from phonemizer.separator import Separator
out = EspeakBackend("en-us", language_switch="remove-flags").phonemize(
    ["hello"], separator=Separator(phone=";", word=" "), strip=True)
sys.exit(0 if out and out[0].strip() else 3)
"""


def espeak_probe(library, data_path, *, cmd=None, timeout: float = ESPEAK_PROBE_TIMEOUT_S) -> None:
    """Starts espeak-ng with this library and data dir (None: phonemizer's own default) and
    phonemizes one word in a CHILD process; raises RuntimeError when the child exits non-zero or
    does not answer within timeout seconds. espeak calls C exit() on some start-up failures, which
    in this process would end the run with no except or finally running. Once per process and
    arguments. cmd replaces the child's command line (the self-test)."""
    key = (library, data_path, tuple(cmd) if cmd else None)
    if key not in _ESPEAK_PROBES:
        argv = list(cmd) if cmd else [sys.executable, "-c", _ESPEAK_PROBE_CODE, library or "", data_path or ""]
        env = dict(os.environ, PYTHONUTF8="1", PYTHONIOENCODING="utf-8")
        try:
            r = subprocess.run(argv, capture_output=True, text=True, encoding="utf-8", errors="replace",
                               env=env, timeout=timeout)
            tail = [s.strip() for s in f"{r.stdout}\n{r.stderr}".splitlines() if s.strip()]
            err = None if r.returncode == 0 else f"exit code {r.returncode}" + (f": {tail[-1]}" if tail else "")
        except subprocess.TimeoutExpired:
            err = f"no answer within {timeout:g} s"
        except OSError as exc:
            err = f"could not start: {exc}"
        _ESPEAK_PROBES[key] = err
    if _ESPEAK_PROBES[key]:
        raise RuntimeError(f"espeak-ng failed its start-up check in a child process ({_ESPEAK_PROBES[key]})")


class QmulTokenizer:
    """English espeak IPA (phonemizer's EspeakBackend, en-us), one phone per QMUL inventory entry,
    an unknown phone -> the trained unk class. Raises ImportError when phonemizer or the espeak-ng
    library (espeakng_loader, or PHONEMIZER_ESPEAK_LIBRARY) is missing, and RuntimeError when espeak
    cannot be given an ASCII data path or fails its start-up in a child process (espeak_data_path,
    espeak_probe), both before espeak is started in this process."""

    def __init__(self):
        from phonemizer.backend.espeak.wrapper import EspeakWrapper
        if not os.environ.get("PHONEMIZER_ESPEAK_LIBRARY"):
            import espeakng_loader
            library, data = espeakng_loader.get_library_path(), espeak_data_path()
            espeak_probe(library, data)
            EspeakWrapper.set_library(library)
            EspeakWrapper.set_data_path(data)
        else:
            espeak_probe(None, None)
        from phonemizer.backend import EspeakBackend
        from phonemizer.punctuation import Punctuation
        from phonemizer.separator import Separator
        self.ids = {p: i for i, p in enumerate(QMUL_IPA)}
        self._punct = Punctuation(';:,.!"?()-')
        self._sep = Separator(phone=";", word=" ")
        self._backend = EspeakBackend("en-us", language_switch="remove-flags")
        self._cache = {}

    def phones(self, word: str) -> list:
        w = marks_to_spaces(self._punct.remove(fused_normalise_word(word)))
        if not any(c.isalnum() for c in w):
            return []
        s = self._backend.phonemize([w], separator=self._sep, strip=True)[0]
        return [p for chunk in s.split(" ") for p in chunk.split(";") if p]

    def tokenize(self, word: str) -> list:
        if word not in self._cache:
            out = []
            for p in self.phones(word):
                i = self.ids.get(p, QMUL_UNK)
                if i != QMUL_SEP:
                    out.append(i)
            self._cache[word] = out
        return list(self._cache[word])


def spell_digits(frag: str, num2words_fn) -> list:
    """A fragment with digits -> its pieces with every number spelled out (as normalize_word spells
    them for MMS_FA). Pure given num2words."""
    if not re.search(r"\d", frag):
        return [frag]
    out = []
    for part in re.split(r"(\d+)", frag):
        if part.isdigit():
            out += [t for t in re.split(r"[\s,\-]+", num2words_fn(int(part))) if t]
        elif part:
            out.append(part)
    return out


def qmul_groups(display: str, tokenize, num2words_fn):
    """One display word -> (token groups as QMUL column lists, authored). Authored hyphen fragments
    are tokenized one by one and stay separate groups (each is one syllable, as for MMS_FA)."""
    frags = split_fragments(display)
    gs = [[i for piece in spell_digits(f, num2words_fn) for i in tokenize(piece) if i != QMUL_SEP] for f in frags]
    return [g for g in gs if g], len(frags) > 1


def qmul_lines(pristine, tokenize, num2words_fn):
    """The freshly parsed lyrics with QMUL pseudo-letter tokens (a deep copy; pristine is not touched)."""
    import copy

    _, char_of, _, _, _ = qmul_columns()
    lines = copy.deepcopy(pristine)
    for ln in lines:
        for w in ln.words:
            gs, authored = qmul_groups(w.display, tokenize, num2words_fn)
            toks = ["".join(char_of[i] for i in g if i in char_of) for g in gs]
            w.tokens = [t for t in toks if t]
            w.authored = authored
            w.norm = "".join(w.tokens)
            w.untimed = not w.norm
    return lines


def mms_lines(pristine, dict_chars, num2words_fn):
    """The freshly parsed lyrics normalised for MMS_FA exactly as main normalises them (a deep copy)."""
    import copy

    lines = copy.deepcopy(pristine)
    for ln in lines:
        for w in ln.words:
            w.tokens, w.authored = normalize_display(w.display, dict_chars, num2words_fn)
            w.norm = "".join(w.tokens)
            if not w.norm:
                w.untimed = True
    return lines


# --- the emission product (ep): QMUL's phone evidence added to each MMS_FA letter state

def letters_to_phones(letters: str, phone_is_vowel: list) -> list:
    """Monotone DTW of a word's letters against its phones (vowel letters a e i o u y to vowel phones
    and consonants to consonants at no cost, any other pairing 1, the apostrophe 0.5): per letter,
    the index of the first phone on the path (-1 for every letter when there is no phone). Pure."""
    n, m = len(letters), len(phone_is_vowel)
    if m == 0:
        return [-1] * n
    C = [[0.5 if ch == "'" else (0.0 if (ch in LETTER_VOWELS) == v else 1.0) for v in phone_is_vowel]
         for ch in letters]
    inf = float("inf")
    D = [[inf] * (m + 1) for _ in range(n + 1)]
    D[0][0] = 0.0
    for i in range(1, n + 1):
        for j in range(1, m + 1):
            D[i][j] = C[i - 1][j - 1] + min(D[i - 1][j - 1], D[i - 1][j], D[i][j - 1])
    i, j = n, m
    first = [m - 1] * n
    while i > 0 and j > 0:
        first[i - 1] = j - 1
        moves = [(D[i - 1][j - 1], i - 1, j - 1), (D[i - 1][j], i - 1, j), (D[i][j - 1], i, j - 1)]
        _, i, j = min(moves, key=lambda x: x[0])
    return first


def ep_columns(lines, tokenize, num2words_fn) -> dict:
    """{(line, word): [QMUL matrix column per letter of w.norm, -1 where none]} for MMS_FA lines."""
    _, char_of, dictionary, _, _ = qmul_columns()
    vow = {i for i, v in enumerate(QMUL_VOCAB) if i != QMUL_BLANK and v and v[0] in IPA_VOWEL_LEADS} | {QMUL_UNK}
    out = {}
    for i, ln in enumerate(lines):
        for wi, w in enumerate(ln.words):
            if w.untimed or not w.norm:
                continue
            gs, _ = qmul_groups(w.display, tokenize, num2words_fn)
            ph = [c for g in gs for c in g if c in char_of]
            if not ph:
                continue
            cols = [dictionary[char_of[c]] for c in ph]
            first = letters_to_phones(w.norm, [c in vow for c in ph])
            out[(i, wi)] = [cols[j] if j >= 0 else -1 for j in first]
    return out


def fused_ep_hook(pcols: dict, qx, star_id: int, errors: list):
    """The stamped decoder's emit_hook for the emission product. qx: float32 [T, C + 1], the
    weighted, floored QMUL log-probs with a zero column last; each letter state of a section piece
    gets qx's column of the phone its letter aligns to added to its emissions. A piece the hook
    cannot read is left as it is (counted in errors)."""
    Z = qx.shape[1] - 1

    def hook(p):
        try:
            pc = np.full(p.n, Z, dtype=np.int64)
            cnt = {}
            for s, own in enumerate(p.owner):
                if own is None or p.lab[s] == 0 or p.lab[s] == star_id:
                    continue
                c = cnt.get(own, 0)
                cnt[own] = c + 1
                cols = pcols.get(tuple(own))
                if cols is not None and c < len(cols) and cols[c] >= 0:
                    pc[s] = cols[c]
            if (pc == Z).all():
                return p
            orig = p.emit

            def emit(lp, t0, t1, a, b):
                E = orig(lp, t0, t1, a, b)
                sub = pc[a:b]
                sel = np.nonzero(sub != Z)[0]
                if len(sel):
                    E = np.array(E, dtype=np.float32, copy=True)
                    E[:, sel] += qx[t0:t1][:, sub[sel]]
                return E
            p.emit = emit
        except Exception as exc:
            if not errors:
                fallback("ep section product", exc)
            errors.append(1)
        return p
    return hook


# --- combining the paths

def median3_starts(a, b, c) -> list:
    """Per word, the median of three start lists (None: that path did not time the word). A word
    fewer than three paths timed keeps the first list's start (version 9's). Pure."""
    out = []
    for x, y, z in zip(a, b, c):
        if x is None or y is None or z is None:
            out.append(x)
        else:
            out.append(sorted((x, y, z))[1])
    return out


def apply_word_starts(lines, starts, song_end_ms: int) -> list:
    """Moves every timed word of `lines` (in place) to its new start in `starts` (one per word in
    lyric order; None keeps it), its end and syllables by the same offset; word ends are then cut
    at the next word's start as assemble cuts them, line spans rebuilt from their words, and
    validate_and_repair keeps starts strictly increasing and every end after its start. Returns the
    repair notes. Pure (standard library)."""
    flat = [w for ln in lines for w in ln.words]
    for w, s in zip(flat, starts):
        if s is None or w.untimed:
            continue
        d = int(s) - w.start_ms
        if d:
            w.start_ms += d
            w.end_ms += d
            for syl in w.syllables:
                syl["start_ms"] += d
                syl["end_ms"] += d
    timed = [w for w in flat if not w.untimed]
    for w, nxt in zip(timed, timed[1:]):
        if nxt.start_ms > w.start_ms:
            w.end_ms = min(w.end_ms, nxt.start_ms)
    for w in timed:
        # a word whose end was cut keeps its syllables inside it, their proportions kept
        if w.syllables and w.syllables[-1]["end_ms"] > w.end_ms:
            s0, old_len = w.start_ms, max(1, w.syllables[-1]["end_ms"] - w.start_ms)
            for syl in w.syllables:
                for k in ("start_ms", "end_ms"):
                    syl[k] = s0 + (syl[k] - s0) * (w.end_ms - s0) // old_len
    for ln in lines:
        tw = [w for w in ln.words if not w.untimed]
        if tw:
            ln.start_ms = tw[0].start_ms
            ln.end_ms = max(w.end_ms for w in tw)
    for i in range(len(lines) - 1):
        if lines[i].end_ms > lines[i + 1].start_ms and lines[i + 1].start_ms > lines[i].start_ms:
            lines[i].end_ms = lines[i + 1].start_ms
    return validate_and_repair(lines, song_end_ms)


def guard_starts(fused_starts, v9_starts, guard_ms) -> tuple:
    """Per word: the fused start, unless it is more than guard_ms from version 9's, when version 9's
    is kept (guard_ms None: no guard). fused_stage applies it to --fuse qmul under line stamps
    only. Ranked corpus, English maps, exact stamps: the QMUL path alone moves 26 words more than
    5 s from version 9's start, 1 of them to within 200 ms of the map and 12 of them away from a
    correct version 9 start (within 200 ms 95.13 -> 95.16 %, MAE 126 -> 110 ms with the guard).
    The median needs two paths to agree and made only 5 such moves (all on one song, none right),
    and the guard made those words worse; the ep path's large moves were mostly right (3 of 5).
    Plain lyrics are unguarded: there version 9 is the path that fails. Returns (starts, number
    of words guarded). Pure."""
    if guard_ms is None:
        return list(fused_starts), 0
    out, n = [], 0
    for f, v in zip(fused_starts, v9_starts):
        if f is not None and v is not None and abs(f - v) > guard_ms:
            out.append(v)
            n += 1
        else:
            out.append(f)
    return out, n


def review_flags(v9_starts, qmul_starts, threshold_ms: int = FUSED_REVIEW_MS) -> list:
    """Per word: True when both paths timed it and their starts are more than threshold_ms apart. Pure."""
    return [a is not None and b is not None and abs(a - b) > threshold_ms for a, b in zip(v9_starts, qmul_starts)]


def word_starts(lines) -> list:
    return [None if w.untimed else w.start_ms for ln in lines for w in ln.words]


# --- the QMUL model

def qmul_network(n_class: int = 72):
    """The QMUL CRNN (the authors' model.py structure with identical parameter names, so the
    checkpoint loads with strict=True): one conv, one residual CNN block, a (2, 3) max-pool, a linear
    to 256, three BiLSTMs and the classifier. forward_chunked runs the CNN part in time chunks with
    enough overlap to be exact (it sees +-3 mel frames), so the peak memory does not grow with the
    song's length (the whole-song CNN activations of a 5-minute song are over a gigabyte)."""
    import torch
    import torch.nn as nn
    import torch.nn.functional as F

    n_feats, rnn_dim, dropout = 32, 256, 0.1

    class CNNLayerNorm(nn.Module):
        def __init__(self, n_feats):
            super().__init__()
            self.layer_norm = nn.LayerNorm(n_feats)

        def forward(self, x):
            x = x.transpose(2, 3).contiguous()
            x = self.layer_norm(x)
            return x.transpose(2, 3).contiguous()

    class ResidualCNN(nn.Module):
        def __init__(self, in_channels, out_channels, kernel, stride, dropout, n_feats):
            super().__init__()
            self.cnn1 = nn.Conv2d(in_channels, out_channels, kernel, stride, padding=kernel // 2)
            self.cnn2 = nn.Conv2d(out_channels, out_channels, kernel, stride, padding=kernel // 2)
            self.dropout1 = nn.Dropout(dropout)
            self.dropout2 = nn.Dropout(dropout)
            self.layer_norm1 = CNNLayerNorm(n_feats)
            self.layer_norm2 = CNNLayerNorm(n_feats)

        def forward(self, x):
            residual = x
            x = self.cnn1(self.dropout1(F.gelu(self.layer_norm1(x))))
            x = self.cnn2(self.dropout2(F.gelu(self.layer_norm2(x))))
            return x + residual

    class BidirectionalLSTM(nn.Module):
        def __init__(self, rnn_dim, hidden_size, dropout, batch_first):
            super().__init__()
            self.BiLSTM = nn.LSTM(input_size=rnn_dim, hidden_size=hidden_size, num_layers=1,
                                  batch_first=batch_first, bidirectional=True)
            self.dropout = nn.Dropout(dropout)

        def forward(self, x):
            x, _ = self.BiLSTM(x)
            return self.dropout(x)

    class AcousticModel(nn.Module):
        def __init__(self):
            super().__init__()
            self.n_class = n_class
            self.cnn_layers = nn.Sequential(nn.Conv2d(1, n_feats, 3, stride=1, padding=1), nn.ReLU())
            self.rescnn_layers = nn.Sequential(ResidualCNN(n_feats, n_feats, kernel=3, stride=1, dropout=dropout,
                                                           n_feats=128))
            self.maxpooling = nn.MaxPool2d(kernel_size=(2, QMUL_POOL_T))
            self.fully_connected = nn.Linear(n_feats * 64, rnn_dim)
            # As published: only the first BiLSTM is batch_first; with batch 1 the second and third
            # see a length-1 sequence per frame (frame-wise), which is how the weights were trained.
            self.bilstm = nn.Sequential(
                BidirectionalLSTM(rnn_dim=rnn_dim, hidden_size=rnn_dim, dropout=dropout, batch_first=True),
                BidirectionalLSTM(rnn_dim=rnn_dim * 2, hidden_size=rnn_dim, dropout=dropout, batch_first=False),
                BidirectionalLSTM(rnn_dim=rnn_dim * 2, hidden_size=rnn_dim, dropout=dropout, batch_first=False))
            self.classifier = nn.Sequential(nn.Linear(rnn_dim * 2, n_class))

        def front(self, x):                          # (1, 1, 128 mels, T) -> (1, T // 3, 256)
            x = self.maxpooling(self.rescnn_layers(self.cnn_layers(x)))
            sizes = x.size()
            x = x.view(sizes[0], sizes[1] * sizes[2], sizes[3]).transpose(1, 2)
            return self.fully_connected(x)

        def forward(self, x):
            return self.classifier(self.bilstm(self.front(x)))

        def forward_chunked(self, x, chunk: int = QMUL_CNN_CHUNK):
            n_mel = x.size(3)
            n_out = n_mel // QMUL_POOL_T
            parts = []
            for o0 in range(0, n_out, chunk):
                o1 = min(n_out, o0 + chunk)
                m0 = max(0, QMUL_POOL_T * o0 - 2 * QMUL_POOL_T)
                m1 = min(n_mel, QMUL_POOL_T * o1 + 2 * QMUL_POOL_T)
                y = self.front(x[:, :, :, m0:m1])
                k0 = o0 - m0 // QMUL_POOL_T
                parts.append(y[:, k0:k0 + (o1 - o0)])
            return self.classifier(self.bilstm(torch.cat(parts, dim=1)))

    return AcousticModel()


# --------------------------------------------------------------------------
# Model weights: our mirror first, the original host second
# --------------------------------------------------------------------------

# The three checkpoints the aligner runs on are mirrored on type!beat's own download host (the
# public bucket behind dl.typebeat.sh; NOTICE.txt beside them carries their licences), so an install
# no longer depends on the original hosts: on 2026-11-12 dl.fbaipublicfiles.com served an expired
# certificate and a first import failed with it. Each file is put in torch hub's checkpoint dir
# under the name its library looks up there (the basename of the library's own URL), and
# torch.hub.load_state_dict_from_url uses a file already present without making a request, so once
# the files are in place torchaudio (MMS_FA) and Demucs (htdemucs, in its subprocess, which inherits
# the environment and with it TORCH_HOME) never contact their hosts. Every download is checked
# against the full sha256 before it is moved into place. A changed file needs a new name as well as
# a new sha256, because the libraries find their files by name. No ALIGNER_VERSION bump for any of
# this: the bytes, and so the output, are the same (backlog 414's rule).
MODEL_MIRROR = "https://dl.typebeat.sh/aligner/models"


@dataclass(frozen=True)
class ModelFile:
    key: str
    name: str             # the file name in torch hub's checkpoint dir, the one its library looks up
    size: int             # bytes
    sha256: str
    mirror: str           # our copy, tried first
    upstream: str         # the original, tried when ours fails; "" for a file only we host
    what: str             # how the log names it ("{size}": this row's, by size_words)
    hash_at_use: bool     # hash a file already present on every use, not only at setup and update
                          # (cheap for the small ones; the big ones have their size checked instead)
    subdir: str = ""      # a folder of its own inside the checkpoint dir (version 12's model, which
                          # transformers loads from a directory), or "" for the dir itself
    made_from: tuple = () # a file no host serves, written on this machine from these keys' files
                          # (made_model_file); () for a file that is downloaded


MODEL_FILES = {m.key: m for m in (
    ModelFile("mms_fa", "model.pt", 1_262_047_414,
              "20ef12963ab4924bef49ac4fc7f58ad5da2ee43b2c11bc8c853c9b90ecdbc680",
              f"{MODEL_MIRROR}/mms_fa/model.pt",
              "https://dl.fbaipublicfiles.com/mms/torchaudio/ctc_alignment_mling_uroman/model.pt",
              "the MMS_FA letter model (1.2 GB)", False),
    ModelFile("htdemucs", "955717e8-8726e21a.th", 84_141_911,
              "8726e21a993978c7ba086d3872e7608d7d5bfca646ca4aca459ffda844faa8b4",
              f"{MODEL_MIRROR}/htdemucs/955717e8-8726e21a.th",
              "https://dl.fbaipublicfiles.com/demucs/hybrid_transformer/955717e8-8726e21a.th",
              "the htdemucs vocal separation model (84 MB)", True),
    ModelFile("qmul", QMUL_FILE, 57_491_286, QMUL_SHA256,
              f"{MODEL_MIRROR}/qmul/{QMUL_FILE}", QMUL_URL,
              "the QMUL multilingual weights (57 MB)", True),
)}


def sha256_file(path: Path) -> str:
    import hashlib

    h = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def size_words(size: int, about: bool = False) -> str:
    """A size in bytes as the log gives it: "131 KB", "585 MB", "1.2 GB"; `about` rounds from 100 up to tens ("590 MB")."""
    unit, scale = next(((u, s) for u, s in (("GB", 1e9), ("MB", 1e6)) if size >= s), ("KB", 1e3))
    n = size / scale
    return f"{n:.1f} GB" if unit == "GB" else f"{round(n, -1) if about and n >= 100 else n:.0f} {unit}"


def download_size(keys) -> str:
    """What an install that has none of these MODEL_FILES downloads for them, in size_words' round figures. A file
    made on this machine counts as the files it is made from."""
    fetched = dict.fromkeys(k for key in keys for k in (MODEL_FILES[key].made_from or (key,)))
    return size_words(sum(MODEL_FILES[k].size for k in fetched), about=True)


def model_file_problem(path: Path, m: ModelFile, full: bool):
    """What is wrong with the file at path as a copy of m, or None: its size, then (when full) its
    sha256. Standard library only."""
    size = path.stat().st_size
    if size != m.size:
        return f"is {size} bytes, expected {m.size}"
    if full:
        got = sha256_file(path)
        if got != m.sha256:
            return f"has sha256 {got}, expected {m.sha256}"
    return None


def model_file_path(key: str, *, verify=None, progress: bool = True, prefix: str = "",
                    download=None, hub_dir=None) -> Path:
    """MODEL_FILES[key] in torch hub's checkpoint dir, downloaded first when it is missing or wrong.
    A file already there is accepted on its size, plus its full sha256 when verify is True (None:
    the entry's hash_at_use). A wrong one is deleted, named in the log, and downloaded again. A
    download goes to a .part file, from our mirror and then the original host, and is moved into
    place only when its full sha256 matches; one that does not is deleted. Raises when neither
    host yields the file. prefix leads every log line, so the game's import screen files the lines
    under the step that needs the file ("separation: ", "loading MMS_FA aligner model: "); progress
    is torch's own download bar. download and hub_dir exist only for the self-test."""
    from urllib.parse import urlparse

    m = MODEL_FILES[key]
    if download is None or hub_dir is None:
        import torch

        download = download or torch.hub.download_url_to_file
        hub_dir = hub_dir or torch.hub.get_dir()
    d = Path(hub_dir) / "checkpoints"
    if m.subdir:
        d = d / m.subdir
    path = d / m.name
    if path.exists():
        problem = model_file_problem(path, m, m.hash_at_use if verify is None else verify)
        if problem is None:
            if m.made_from:
                retire_made_from(m, hub_dir)
            return path
        path.unlink()
        log(f"{prefix}{m.name} in {d} {problem}; deleted, fetching it again")
    if m.made_from:
        return made_model_file(m, path, prefix=prefix, progress=progress, download=download, hub_dir=hub_dir)
    d.mkdir(parents=True, exist_ok=True)
    if PROCESSOR_INT8 or CONVERTED_WEIGHTS != "fp32":
        delete_leftovers(d, m.name)                  # of imports cancelled during the download, up to 585 MB each
    tmp = path.with_name(f"{path.name}.{os.getpid()}.part")
    failures = []
    for url in (u for u in (m.mirror, m.upstream) if u):
        host = urlparse(url).netloc
        log(f"{prefix}downloading {m.what.format(size=size_words(m.size))} from {host}")
        try:
            with stall_limit():
                download(url, str(tmp), progress=progress)
            problem = model_file_problem(tmp, m, True)
            if problem is None:
                os.replace(tmp, path)
                return path
            failures.append(f"{host}: the file {problem}")
            log(f"{prefix}{m.name} from {host} {problem}; deleted")
        except Exception as exc:
            failures.append(f"{host}: {type(exc).__name__}: {exc}")
            log(f"{prefix}{m.name} could not be fetched from {host} ({type(exc).__name__}: {exc})")
        finally:
            if tmp.exists():
                tmp.unlink()
    raise RuntimeError(f"{m.name} could not be fetched ({'; '.join(failures)})")


# A download on which nothing has arrived for this long is given up. torch's download waits for ever on a host that
# answers and then goes quiet, which would hold up a run for a file it can do without: the boundary head's, or the
# 8 bit weights where the install holds others. Only with a switch that brings such files (stall_limit).
DOWNLOAD_STALL_S = 60


def stall_limit():
    """A context in which a network read or connection that gets nothing for DOWNLOAD_STALL_S raises. Slow downloads are
    not cut: every piece that arrives starts the wait again."""
    import contextlib
    import socket

    @contextlib.contextmanager
    def limited():
        before = socket.getdefaulttimeout()
        socket.setdefaulttimeout(DOWNLOAD_STALL_S)
        try:
            yield
        finally:
            socket.setdefaulttimeout(before)

    return limited() if PROCESSOR_INT8 or BOUNDARY_HEAD or CONVERTED_WEIGHTS != "fp32" else contextlib.nullcontext()


# print_download_size's answer, which the setup scripts hand to the process that then fetches ("": not asked)
SETUP_SIZE = ""


def component_keys(component: str) -> tuple:
    """The files ensure_model_files puts in place for an install component: MODEL_COMPONENTS', or for a processor
    install the converted weights this one takes (first_converted_keys), with BOUNDARY_HEAD's file. Which weights
    those are can take asking for the graphics card; with SETUP_SIZE they are the ones it stands for and nothing is
    asked again."""
    def with_head(keys):
        return keys + (boundary_head_keys(component == "aligner-onnx") if BOUNDARY_HEAD and component in ("aligner", "aligner-onnx") else ())

    if component == "aligner-onnx" and (PROCESSOR_INT8 or CONVERTED_WEIGHTS == "half-download"):
        for weights in ("int8", converted_in_use()) if SETUP_SIZE and PROCESSOR_INT8 else ():
            keys = with_head(converted_model_keys(weights))
            if download_size(keys) == SETUP_SIZE:
                return keys
        return with_head(first_converted_keys())          # an install holding the shipped weights keeps them
    return with_head(MODEL_COMPONENTS[component])


def ensure_model_files(keys=None, *, component: str = "aligner", verify: bool = True, progress: bool = False) -> list:
    """The files one install COMPONENT runs on (MODEL_COMPONENTS: "aligner", the default, or
    "demucs"), or exactly `keys`, in place and checked, for the setup scripts, their update mode
    and the server worker: each is hashed in full when verify, and fetched when missing or wrong.
    Tries every file before raising, so one failure does not hold the others back, then raises
    naming the ones that failed. Once the converted timing model ("aligner-onnx") is in place, the
    published one it replaces is deleted. Returns the paths."""
    paths, failed = [], []
    for key in (keys or component_keys(component)):
        try:
            paths.append(model_file_path(key, verify=verify, progress=progress))
        except Exception as exc:
            failed.append(f"{MODEL_FILES[key].name} ({exc})")
    if failed:
        raise RuntimeError("model files not in place: " + "; ".join(failed))
    for p in paths:
        log(f"model file ready: {p}")
    if keys is None and component == "aligner-onnx":
        retire_published_model()
    return paths


def print_download_size(component: str) -> None:
    """For the setup scripts, whose line about the model files gives the size before ensure_model_files starts:
    the only line on standard output is what a new install of `component` downloads here ("590 MB"). What
    asking for the graphics card prints goes to the error output, which setup shows as it shows this."""
    import contextlib

    with contextlib.redirect_stdout(sys.stderr):
        size = download_size(component_keys(component))
    print(size, flush=True)


ONNX_FLOAT, ONNX_FLOAT16 = 1, 10      # TensorProto.DataType


def onnx_weight_table(graph: Path) -> dict:
    """{name: (ONNX data type, offset, length)} of every initializer the ONNX graph file keeps in its
    external data file, in the graph's order. A minimal reader of ONNX's protobuf, standard library
    only (the aligner's install has no onnx package): ModelProto field 7 (graph), GraphProto field 5
    (initializer), TensorProto fields 2 (data_type), 8 (name), 13 (external_data: key 1, value 2)
    and 14 (data_location, 1 = external). Initializers stored inside the graph are left out. Raises
    ValueError on bytes it cannot read."""
    buf = Path(graph).read_bytes()

    def varint(i):
        shift = value = 0
        while True:
            if i >= len(buf) or shift > 63:
                raise ValueError(f"{Path(graph).name}: a number runs past the end at byte {i}")
            b = buf[i]
            value |= (b & 0x7F) << shift
            i += 1
            if b < 0x80:
                return value, i
            shift += 7

    def fields(start, end):
        """(field number, value) pairs of one message: an int for a varint, (start, end) for bytes."""
        i = start
        while i < end:
            key, i = varint(i)
            wire = key & 7
            if wire == 0:
                value, i = varint(i)
            elif wire == 2:
                n, i = varint(i)
                value, i = (i, i + n), i + n
            elif wire in (1, 5):
                value, i = None, i + (8 if wire == 1 else 4)
            else:
                raise ValueError(f"{Path(graph).name}: wire type {wire} at byte {i}")
            if i > end:
                raise ValueError(f"{Path(graph).name}: a field runs past its message at byte {i}")
            yield key >> 3, value

    text = lambda span: buf[span[0]:span[1]].decode("utf-8")
    table = {}
    for f, graph_span in fields(0, len(buf)):
        if f != 7:
            continue
        for g, tensor in fields(*graph_span):
            if g != 5:
                continue
            name, dtype, external, entries = "", 0, 0, {}
            for t, value in fields(*tensor):
                if t == 2:
                    dtype = value
                elif t == 8:
                    name = text(value)
                elif t == 14:
                    external = value
                elif t == 13:
                    entry = dict(fields(*value))
                    entries[text(entry.get(1, (0, 0)))] = text(entry.get(2, (0, 0)))
            if external == 1:
                table[name] = (dtype, int(entries.get("offset", 0)), int(entries["length"]))
    return table


def expand_half_weights(layout_graph: Path, half_graph: Path, half_data: Path, out: Path, size: int) -> None:
    """Writes `out`: the external weights file of layout_graph (`size` bytes, laid out as that graph
    says), made from a copy of the same weights in which some are stored in half precision
    (half_graph and its file half_data: a weight named N stored as float16 is the initializer
    "N__half"). Every float16 weight is widened to float32 (exact: every float16 value is a float32
    value) and written at N's place; every other weight is copied byte for byte. Holds one weight in
    memory at a time. Raises ValueError when the two graphs do not describe the same weights or
    layout_graph's weights do not fill `size` bytes exactly, OSError when a file cannot be read or
    written."""
    want, have = onnx_weight_table(layout_graph), onnx_weight_table(half_graph)
    spans = sorted(want.items(), key=lambda kv: kv[1][1])
    end = 0
    for name, (dtype, offset, length) in spans:
        if dtype != ONNX_FLOAT or offset != end:
            raise ValueError(f"{name}: type {dtype} at byte {offset}, expected float32 at byte {end}")
        end = offset + length
    if end != size:
        raise ValueError(f"the weights end at byte {end}, expected {size}")
    with open(half_data, "rb") as src, open(out, "wb") as dst:
        for name, (_, offset, length) in spans:
            if name in have and have[name][0] == ONNX_FLOAT and have[name][2] == length:
                half = False
                _, at, n = have[name]
            elif name + "__half" in have and have[name + "__half"][0] == ONNX_FLOAT16 and 2 * have[name + "__half"][2] == length:
                half = True
                _, at, n = have[name + "__half"]
            else:
                raise ValueError(f"{name}: not in {Path(half_graph).name} as float32 or float16 of the same size")
            src.seek(at)
            data = src.read(n)
            if len(data) != n:
                raise ValueError(f"{name}: {Path(half_data).name} ends at byte {at + len(data)}, before {at + n}")
            dst.write(np.frombuffer(data, dtype="<f2").astype("<f4").tobytes() if half else data)
        dst.flush()
        os.fsync(dst.fileno())


# A leftover of a stopped expansion or download is deleted by the next expansion. Whose it is stands in
# its name (the process id); where that cannot be asked, or the id was given to another program since, a
# file nobody has written to for this long is a leftover too.
MADE_PART_STALE_S = 600


def made_model_file(m: ModelFile, path: Path, *, prefix: str, progress: bool, download, hub_dir) -> Path:
    """model_file_path for a file made on this machine (m.made_from = (the graph whose layout it has,
    the half precision graph, the half precision weights); see expand_half_weights): the three are
    fetched as usual, the half precision weights hashed in full before they are read, and the file is
    written to a .part file in its own folder, checked against its full sha256 and only then moved
    into place, after which the half precision files are deleted (retire_made_from). A stop at any
    point leaves either no file under the real name or a right one, so a later run finishes the job
    or does it again. Needs m.size bytes free beside the half precision weights (peak: both). Raises
    on failure in model_file_path's words, leaving no .part file and keeping the half precision
    weights for the next try. When another run put the file in place meanwhile, that one is used."""
    from urllib.parse import urlparse

    layout_key, half_graph_key, half_key = m.made_from
    d = path.parent
    d.mkdir(parents=True, exist_ok=True)
    half_m = MODEL_FILES[half_key]
    for part in (m, *(MODEL_FILES[key] for key in m.made_from)):
        delete_leftovers(Path(hub_dir) / "checkpoints" / part.subdir, part.name)
    fetch = dict(prefix=prefix, download=download, hub_dir=hub_dir)
    try:
        layout = model_file_path(layout_key, progress=False, **fetch)
        half_graph = model_file_path(half_graph_key, progress=False, **fetch)
        half = model_file_path(half_key, verify=True, progress=progress, **fetch)
    except Exception:
        if path.exists() and model_file_problem(path, m, False) is None:
            return path
        raise
    log(f"model file ready: {half}")
    host = urlparse(half_m.mirror).netloc
    tmp = path.with_name(f"{path.name}.{os.getpid()}.part")
    try:
        if shutil.disk_usage(d).free < m.size:
            import errno
            raise OSError(errno.ENOSPC, os.strerror(errno.ENOSPC), str(d))
        log(f"{prefix}writing out the full-mix aligner model (about half a minute)...")
        expand_half_weights(layout, half_graph, half, tmp, m.size)
        problem = model_file_problem(tmp, m, True)
        if problem is None:
            os.replace(tmp, path)
            retire_made_from(m, hub_dir)
            return path
        failure = f"{host}: the file {problem}"
        log(f"{prefix}{m.name} from {host} {problem}; deleted")
    except Exception as exc:
        if path.exists() and model_file_problem(path, m, False) is None:
            return path
        failure = f"{host}: {type(exc).__name__}: {exc}"
        log(f"{prefix}{m.name} could not be fetched from {host} ({type(exc).__name__}: {exc})")
    finally:
        if tmp.exists():
            tmp.unlink()
    raise RuntimeError(f"{m.name} could not be fetched ({failure})")


def delete_leftovers(folder: Path, name: str) -> None:
    """Deletes what stopped runs left of `name` in folder: "<name>.<process id>.part", and torch's own
    file inside such a download ("....part.<hex>.partial"). A file of a run that is still going stays:
    Windows refuses to delete a file that is open, elsewhere the process id is asked. A name that goes
    on with anything but a process id belongs to another file ("w2vbert.onnx.data" beside
    "w2vbert.onnx") and is left alone. Best effort."""
    for p in folder.glob(f"{name}.*.part*"):
        try:
            pid = p.name[len(name) + 1:].split(".")[0]
            if not pid.isdigit():
                continue
            if os.name != "nt" and int(pid) != os.getpid() and time.time() - p.stat().st_mtime < MADE_PART_STALE_S:
                try:
                    os.kill(int(pid), 0)                 # signal 0: asks only whether the process is there
                    continue
                except ProcessLookupError:
                    pass
            p.unlink()
        except (OSError, ValueError, OverflowError):     # the last two: digits that are no process id
            pass


def retire_made_from(m: ModelFile, hub_dir) -> None:
    """Once a made file is in place: deletes the half precision files it was written from
    (m.made_from[1:]) with their folder, and leftovers of stopped runs. Quiet and best effort: what
    is left is deleted by a later run that finds the made file in place."""
    d = Path(hub_dir) / "checkpoints"
    delete_leftovers(d / m.subdir, m.name)
    for src in (MODEL_FILES[key] for key in m.made_from[1:]):
        delete_leftovers(d / src.subdir, src.name)
        try:
            (d / src.subdir / src.name).unlink(missing_ok=True)
            if src.subdir:
                (d / src.subdir).rmdir()                 # refused while the other file is still there
        except OSError:
            pass


def qmul_weights_path():
    """The QMUL checkpoint in torch hub's checkpoint dir (where torchaudio keeps MMS_FA), fetched on
    first use (see MODEL_FILES) and checked against QMUL_SHA256 on every call. Raises on any
    failure; a bad file is deleted so the next run fetches it again."""
    return model_file_path("qmul", prefix="fused evidence: ", progress=False)


def qmul_evidence(wav, audio_key: str, work: Path, device: str):
    """QMUL log-posteriors, float32 [Tq, 72] on QMUL's own grid (QMUL_HOP_S, QMUL_OFFSET_S), for the
    16 kHz stem the MMS_FA views were computed from (wav [1, N]), upsampled to the model's 22050 Hz
    (the model was trained on 16 kHz audio upsampled the same way). Cached in the work dir by the
    audio's content address and the weights' hash, written atomically like the MMS_FA views."""
    import warnings

    import torch
    import torchaudio

    cache = work / f"qmul_{audio_key}_{QMUL_SHA256[:12]}.npy"
    if cache.exists():
        try:
            lp = np.load(cache)
            if lp.ndim == 2 and lp.shape[1] == len(QMUL_VOCAB) and np.isfinite(lp).all():
                log(f"fused evidence: QMUL evidence cached ({cache.name})")
                return lp
        except Exception as exc:
            fallback(f"QMUL cache {cache.name}", exc)
        log(f"fused evidence: QMUL cache unreadable ({cache.name}), recomputing")
    weights = qmul_weights_path()
    t0 = time.time()
    state = torch.load(weights, map_location="cpu", weights_only=True)
    model = qmul_network(len(QMUL_VOCAB))
    model.load_state_dict(state["model_state_dict"])
    model.eval().to(device)
    with warnings.catch_warnings():
        warnings.simplefilter("ignore")              # 128 mels on 257 bins: one empty filter, as published
        mel = torchaudio.transforms.MelSpectrogram(sample_rate=QMUL_SR, n_mels=128, n_fft=QMUL_N_FFT).to(device)
    with torch.no_grad():
        x = torchaudio.functional.resample(wav.reshape(1, -1).float(), SAMPLE_RATE, QMUL_SR)
        out = model.forward_chunked(mel(x.to(device)).unsqueeze(1))
        lp = torch.log_softmax(out, dim=2)[0].float().cpu().numpy()
    lp = np.logaddexp(lp, np.float32(np.log(QMUL_PROB_FLOOR))).astype(np.float32)
    log(f"fused evidence: QMUL multilingual pass, {lp.shape[0]} frames in {time.time() - t0:.1f}s")
    tmp = cache.with_name(f"{cache.name}.{os.getpid()}.tmp.npy")
    try:
        np.save(tmp, lp)
        os.replace(tmp, cache)
    except Exception as exc:
        log(f"WARNING: could not cache the QMUL evidence ({type(exc).__name__}: {exc})")
        try:
            tmp.unlink()
        except OSError:
            pass
    return lp


# --- the fused stage

def fused_decode(lines, mode: str, ref_end_ms, lp, dictionary: dict, star_id: int, voiced, pyphen_dic,
                 offset_ms: float, song_end_ms: int, vowel_chars=(), emit_hook=None):
    """One decode exactly as main runs it (the mode's decoder, assemble, validate_and_repair) on
    `lines` (already tokenized for `dictionary`) and the float32 matrix lp [T, C]. vowel_chars:
    pseudo-letters syllabify_token must read as vowels, added to VOWELS for the call only."""
    import torch

    t = torch.from_numpy(lp)
    added = set(vowel_chars) - VOWELS
    VOWELS.update(added)
    try:
        if mode == "ref":
            per_word = align_ref_mode(lines, ref_end_ms, t, dictionary, star_id, voiced, pyphen_dic=pyphen_dic,
                                      emit_hook=emit_hook)
        else:
            per_word = align_auto_mode(lines, t, dictionary, star_id, voiced)
        assemble(lines, per_word, voiced, offset_ms, pyphen_dic, t.size(0))
        validate_and_repair(lines, song_end_ms)
    finally:
        VOWELS.difference_update(added)
    return lines


def fused_stage(plan: dict, lines, mode: str, ref_end_ms, wav, audio_key: str, work: Path, device: str,
                voiced, log_probs, dictionary: dict, star_id: int, pyphen_dic, offset_ms: float,
                song_end_ms: int, dict_chars, num2words_fn):
    """--evidence fused, after the version 9 decode (`lines`, final): the QMUL path, the ep path
    and their combination. Returns (lines, report section); on any failure logs one WARNING and
    returns the version 9 lines unchanged (the meta then says why)."""
    import copy

    meta = plan["meta"]
    fuse = plan["fuse"]
    applied = "qmul" if mode == "auto" else fuse
    t0 = time.time()
    try:
        try:
            tok = QmulTokenizer()
        except ImportError as exc:
            raise RuntimeError(f"a dependency is missing ({exc}); install phonemizer and espeakng-loader") from None
        qlp_raw = on_gpu_or_cpu("fused evidence", device, lambda dev: qmul_evidence(wav, audio_key, work, dev))
        n = len(voiced)
        tokens, char_of, qdic, qstar, qvowels = qmul_columns()
        penalty = FUSED_STAR_PENALTY[mode]
        v9_starts = word_starts(lines)

        log(f"fused evidence: decoding the QMUL path ('*' penalty {penalty:g})")
        ql = fused_decode(qmul_lines(plan["pristine"], tok.tokenize, num2words_fn), mode, ref_end_ms,
                          qmul_prepare(qlp_raw, n, penalty), qdic, qstar, voiced, pyphen_dic, offset_ms,
                          song_end_ms, vowel_chars=qvowels)
        q_starts = word_starts(ql)
        if len(q_starts) != len(v9_starts):
            raise RuntimeError("the QMUL path's lyrics do not match")

        el, ep_errors = None, []
        if applied in ("median3", "ep"):
            log(f"fused evidence: decoding the ep path (weight {FUSED_EP_WEIGHT:g}, floor {FUSED_EP_FLOOR:g})")
            T = log_probs.size(0)
            q0 = qmul_prepare(qlp_raw, n, 0.0)[:, :-1].astype(np.float64)
            q0 = q0 - fused_lse(q0)[:, None]
            if len(q0) < T:
                q0 = np.concatenate([q0, np.repeat(q0[-1:], T - len(q0), axis=0)], axis=0)
            qx = (FUSED_EP_WEIGHT * np.maximum(q0[:T], FUSED_EP_FLOOR)).astype(np.float32)
            qx = np.concatenate([qx, np.zeros((T, 1), np.float32)], axis=1)
            el = mms_lines(plan["pristine"], dict_chars, num2words_fn)
            hook = fused_ep_hook(ep_columns(el, tok.tokenize, num2words_fn), qx, star_id, ep_errors)
            el = fused_decode(el, mode, ref_end_ms, log_probs.detach().cpu().numpy(), dictionary, star_id, voiced,
                              pyphen_dic, offset_ms, song_end_ms, emit_hook=hook)
            if ep_errors:
                log(f"fused evidence: {len(ep_errors)} section(s) of the ep path decoded without the product")

        ep_starts = word_starts(el) if el is not None else None
        if applied == "ep":
            raw = ep_starts
        elif applied == "qmul":
            raw = q_starts
        else:
            raw = median3_starts(v9_starts, q_starts, ep_starts)
        guard_ms = FUSED_GUARD_MS[mode] if applied == "qmul" else None
        new, n_guarded = guard_starts(raw, v9_starts, guard_ms)
        if applied == "ep":
            out = el
            if n_guarded:
                for note in apply_word_starts(out, new, song_end_ms):
                    log(f"validator (fused): {note}")
        else:
            out = copy.deepcopy(lines)
            members = [ql] if applied == "qmul" else [lines, ql, el]
            for i, ln in enumerate(out):
                votes = sum(1 for m in members if m[i].estimated)
                ln.estimated = votes * 2 > len(members)
            for note in apply_word_starts(out, new, song_end_ms):
                log(f"validator (fused): {note}")
        flags = review_flags(v9_starts, q_starts)
        flat = [w for ln in out for w in ln.words]
        for w, f in zip(flat, flags):
            w.review = bool(f) and not w.untimed
        n_review = sum(1 for w in flat if w.review)
        moved = sum(1 for a, w in zip(v9_starts, flat) if a is not None and not w.untimed and w.start_ms != a)
    except Exception as exc:
        log(f"WARNING: fused evidence failed ({type(exc).__name__}: {exc}); keeping the version 9 path")
        meta["evidence_note"] = f"failed: {type(exc).__name__}: {exc}"[:300]
        return lines, None

    if plan.get("paths_file"):
        def spans(ls):
            # per word [start_ms, end_ms, [[syllable text, start_ms, end_ms], ...]], None if untimed
            return None if ls is None else [
                None if w.untimed else [w.start_ms, w.end_ms, [[x["text"], x["start_ms"], x["end_ms"]] for x in w.syllables]]
                for ln in ls for w in ln.words]

        try:
            Path(plan["paths_file"]).parent.mkdir(parents=True, exist_ok=True)
            Path(plan["paths_file"]).write_text(json.dumps({
                "anchor_mode": mode, "fuse_applied": applied, "guard_ms": guard_ms,
                "words": [w.display for ln in lines for w in ln.words],
                "v9": v9_starts, "qmul": q_starts, "ep": ep_starts, "combined": raw, "guarded": new,
                "spans": {"v9": spans(lines), "qmul": spans(ql), "ep": spans(el), "out": spans(out)},
            }), encoding="utf-8")
        except Exception as exc:
            log(f"WARNING: could not write the fused paths ({type(exc).__name__}: {exc})")

    meta.update(evidence="fused", fuse=fuse, fuse_applied=applied)
    meta.pop("evidence_requested", None)
    meta.update({
        "qmul_weights": QMUL_URL,
        "qmul_weights_sha256": QMUL_SHA256,
        "qmul_star_penalty": FUSED_STAR_PENALTY[mode],
        **({"ep_weight": FUSED_EP_WEIGHT, "ep_floor": FUSED_EP_FLOOR} if applied in ("median3", "ep") else {}),
        **({"guard_ms": guard_ms, "guarded_words": n_guarded} if guard_ms is not None else {}),
        "review_threshold_ms": FUSED_REVIEW_MS,
        "review_words": n_review,
    })
    if mode == "auto" and fuse != "qmul":
        meta["fuse_note"] = "auto mode: the ep path has no hook in the auto decoder, so the QMUL path is used alone"
    guarded = f", {n_guarded} kept at version 9 by the {guard_ms / 1000:g} s guard" if guard_ms is not None else ""
    log(f"fused evidence: fuse {applied}, {moved} word start(s) moved from version 9{guarded}, {n_review} word(s) "
        f"flagged for review; {time.time() - t0:.0f}s")
    rows = [f"=== review (version 9 and QMUL starts more than {FUSED_REVIEW_MS} ms apart): {n_review} words ==="]
    for li, ln in enumerate(out):
        for wi, w in enumerate(ln.words):
            if w.review:
                k = sum(len(x.words) for x in out[:li]) + wi
                rows.append(f"  line {li + 1}: '{w.display}' at {w.start_ms / 1000.0:.2f}s "
                            f"(version 9 {v9_starts[k] / 1000.0:.2f}s, QMUL {q_starts[k] / 1000.0:.2f}s)")
    if n_review == 0:
        rows.append("  (none)")
    head = [f"evidence: fused (fuse {applied}; {moved} of {sum(1 for s in v9_starts if s is not None)} word starts "
            f"moved from version 9{guarded})", ""]
    return out, head + rows


# --------------------------------------------------------------------------
# Main
# --------------------------------------------------------------------------

# --------------------------------------------------------------------------
# Version 12: the full-mix letter model (--engine w2vbert, the default)
# --------------------------------------------------------------------------
# mrfakename/w2v-bert-2.0-music-lyrics-ctc (MIT): w2v-BERT 2.0 pretrained further on music, then
# letter CTC on full mixes. It hears the words through the band, so the alignment reads the song as
# it is and not the separated vocals. Measured on the ranked corpus (bench/altmodels/RESULTS.md,
# fourth round; 35 independent English maps, word starts within 200 ms, through these decoders):
# exact stamps 95.6 % (version 11: 94.1), plain lyrics 92.7 % (85.3), words over 500 ms off under
# plain lyrics 3.9 % (10.5). 24 maps in other languages: stamps 95.0 % (91.8), plain 85.5 % (80.9).
#
# What the engine changes, and nothing else:
#   - the letter evidence is this model's, one fp32 pass over the MIX in 26 s windows with 2 s of
#     context (it was trained on windows of up to 30 s), mapped into MMS_FA's label layout: a
#     letter's column adds every Latin character of the model's inventory that folds to it, and
#     the blank takes everything else (the model's blank, its word delimiter, other scripts);
#   - GARBAGE_CRAMMED_FRAC is off: this model's posteriors are sharp, one frame per letter, which
#     is exactly what the "crammed" test reads as an evidence-free line (with it on, 15 of 34
#     lines of a clean song were replaced by even pacing);
#   - the QMUL evidence (--evidence fused) is not run: it needs the stem and was tuned as MMS_FA's
#     partner;
#   - every word start is moved earlier by the model's own lag for the word's first sound
#     (START_LAG_MS, measured on the 35 maps, the same in both anchor modes), and inner syllable
#     starts likewise.
# Separation still runs unless --no-separate is given, only so that the vocals stem is written
# beside the outputs as before; the alignment does not read it. --engine mms is version 11.
W2VBERT_REPO = "mrfakename/w2v-bert-2.0-music-lyrics-ctc"
W2VBERT_REV = "1be91455793f86de803ac0707303a0998e423ce1"
W2VBERT_FILES = {   # name: (bytes, sha256)
    "config.json": (1863, "e6783eb91bda47dac26e32c7ed0abf8cbaf8d558b28fa3e85788030b76b11e55"),
    "preprocessor_config.json": (275, "8e6281aad64f97e40534135a59dcc5d33571efae376f2a25adf5551951897ab4"),
    "vocab.json": (12488, "2d9fa2ffb8a0b24ddc33cd30b6a7217dcda08a0a55115d50df9cd9ee23aae6ff"),
    "model.safetensors": (2325850852, "4293e75411c7fca47d553a0237fefe37694bf004253e9e4fe6fd7c84483d5b9d"),
}
W2VBERT_DIR = f"w2v-bert-2.0-music-lyrics-ctc-{W2VBERT_REV[:10]}"
# The four files in the mirrored table (MODEL_FILES): type!beat's copy first, then the pinned
# revision on Hugging Face, every download checked against its full sha256.
MODEL_FILES.update({m.key: m for m in (
    ModelFile(f"w2vbert_{key}", name, W2VBERT_FILES[name][0], W2VBERT_FILES[name][1],
              f"{MODEL_MIRROR}/w2vbert/{W2VBERT_REV[:10]}/{name}",
              f"https://huggingface.co/{W2VBERT_REPO}/resolve/{W2VBERT_REV}/{name}",
              what, W2VBERT_FILES[name][0] <= (1 << 24), W2VBERT_DIR)
    for key, name, what in (("config", "config.json", "the full-mix aligner model's config"),
                            ("preprocessor", "preprocessor_config.json", "the full-mix aligner model's audio settings"),
                            ("vocab", "vocab.json", "the full-mix aligner model's letters"),
                            ("model", "model.safetensors", "the full-mix aligner model (2.3 GB)"))
)})

# What each install component puts in place (the setup scripts, their update mode and the server
# worker call ensure_model_files with one): the aligner's version 12 engine, and Demucs's model for
# the vocals stem. MMS_FA and the QMUL weights are fetched on first use only, by a run that falls
# back to --engine mms.
MODEL_COMPONENTS = {
    "aligner": ("w2vbert_config", "w2vbert_preprocessor", "w2vbert_vocab", "w2vbert_model"),
    "demucs": ("htdemucs",),
}
# The two models converted to ONNX for ONNX Runtime (typebeat-lyriclab bench/onnx_trial: the timing
# model above and Demucs's network, exported once by the kit's conversion 6d0fb45 and checked there
# against the published models on the processor and a graphics card). Converted by type!beat, so our
# mirror is their only host. No component names them yet, so nothing fetches them: they are here
# ahead of the aligner using them.
ONNX_CONVERSION = "6d0fb45"
MODEL_FILES.update({m.key: m for m in (
    ModelFile("w2vbert_onnx", "w2vbert.onnx", 1_451_251,
              "f7322334e8efe1c2e5126fdc03dc4f6b269750477ee86ca53ae551d7dc972dce",
              f"{MODEL_MIRROR}/w2vbert-onnx/{ONNX_CONVERSION}/w2vbert.onnx", "",
              "the converted full-mix aligner model's graph", True, f"w2vbert-onnx-{ONNX_CONVERSION}"),
    ModelFile("w2vbert_onnx_data", "w2vbert.onnx.data", 2_325_743_204,
              "cf7253dbe3dba4197ecf96d3f9f6ba5ae8dbb9283759a74b5da1815648e2009e",
              f"{MODEL_MIRROR}/w2vbert-onnx/{ONNX_CONVERSION}/w2vbert.onnx.data", "",
              "the converted full-mix aligner model (2.3 GB)", False, f"w2vbert-onnx-{ONNX_CONVERSION}"),
    ModelFile("htdemucs_onnx", "htdemucs_core.onnx", 174_435_203,
              "14d5de6317b97daf70ffd26e5b749f3d1bf34994188a73c90b7a75ddf7a235b0",
              f"{MODEL_MIRROR}/htdemucs-onnx/{ONNX_CONVERSION}/htdemucs_core.onnx", "",
              "the converted htdemucs network (174 MB)", False, f"htdemucs-onnx-{ONNX_CONVERSION}"),
)})

# How an install gets the converted timing model's weights: "fp32", conversion 6d0fb45 as shipped;
# "half-download", the same weights fetched in half precision (every weight of 4,096 elements or more
# rounded to about three significant digits; the file is half the size). Once in place they are
# written out, once, as a full precision weights file in the shipped graph's own layout (the rounded
# weights widened back to float32: expand_half_weights), and the shipped graph runs on that, so a run
# has version 14's graph, open time and memory. The shipped graph (fetched again, 1.45 MB) and the
# written file sit in a folder of their own, so the written file is never read as the shipped weights
# (same name and size); cached output and the card check carry their own names (cache_prefix,
# converted_tag); and the half precision files are deleted once the written one is checked. An install
# that already holds the shipped weights keeps them and runs version 14 as it is (converted_in_use), so
# output changes with "half-download" only where the shipped weights are absent.
CONVERTED_WEIGHTS = "half-download"
MODEL_FILES.update({m.key: m for m in (
    ModelFile("w2vbert_onnx_h", "w2vbert.onnx", 1_503_681,
              "6208b7d0a55a4c55548378b5c163cbb422ab55480bbee8cf05dc766c09d14dac",
              f"{MODEL_MIRROR}/w2vbert-onnx/{ONNX_CONVERSION}-w16/w2vbert.onnx", "",
              MODEL_FILES["w2vbert_onnx"].what, True, f"w2vbert-onnx-{ONNX_CONVERSION}-w16"),
    ModelFile("w2vbert_onnx_h_data", "w2vbert.onnx.data", 1_163_760_228,
              "56e13b3ea55d5bc42c24b83faa20e1b52bf6a15bd90e54242f6b8cb7b5b77b22",
              f"{MODEL_MIRROR}/w2vbert-onnx/{ONNX_CONVERSION}-w16/w2vbert.onnx.data", "",
              "the converted full-mix aligner model ({size})", False, f"w2vbert-onnx-{ONNX_CONVERSION}-w16"),
)})
MODEL_FILES.update({m.key: m for m in (
    ModelFile("w2vbert_onnx_x", "w2vbert.onnx", MODEL_FILES["w2vbert_onnx"].size, MODEL_FILES["w2vbert_onnx"].sha256,
              MODEL_FILES["w2vbert_onnx"].mirror, "", MODEL_FILES["w2vbert_onnx"].what, True,
              f"w2vbert-onnx-{ONNX_CONVERSION}-w16x"),
    ModelFile("w2vbert_onnx_x_data", "w2vbert.onnx.data", MODEL_FILES["w2vbert_onnx_data"].size,
              "80a119d5deb10129da12d38df52a1e09f114e353dcb97b9da0047f8bc9600ddf",
              "", "", MODEL_FILES["w2vbert_onnx_data"].what, False, f"w2vbert-onnx-{ONNX_CONVERSION}-w16x",
              made_from=("w2vbert_onnx_x", "w2vbert_onnx_h", "w2vbert_onnx_h_data")),
)})

# True: when the converted timing model runs on the processor, it runs on 8 bit weights with integer
# matrix products (Q8: the feed forward, attention projection and pointwise convolution weights as
# int8 with a scale per output channel and a 7 bit range, so that processors with and without the
# newer integer instructions give the same products; the inputs of each product are quantised per
# call, the letter head and the distance tables stay in floating point). A graphics card still runs
# CONVERTED_WEIGHTS and is still checked against them on the processor, so an install that can use
# a card fetches the 8 bit files only on the first run that lands on the processor, and an install
# that cannot fetches nothing else. When the 8 bit files cannot be had, the run goes on with
# CONVERTED_WEIGHTS (processor_graph, w2vbert_converted_files); when they are there and fail to open or
# to run, with the converted weights the install holds, if it does (int8_run_failed). Output changes
# with True, on processor runs.
PROCESSOR_INT8 = True
INT8_FAILED = False          # set for the rest of a run once its 8 bit files could not be fetched, or failed
INT8_TRIED = False           # set once a run has its 8 bit graph in hand to open it (processor_graph)
CARD_FILES_FAILED = False    # set for the rest of a run once a card's weights could not be had and the 8 bit ones took their place
MODEL_FILES.update({m.key: m for m in (
    ModelFile("w2vbert_onnx_q", "w2vbert.onnx", 4_506_528,
              "c6f17281eca73832d98975b498a915bf0a9a7de5349180952aa021a94fc97662",
              f"{MODEL_MIRROR}/w2vbert-onnx/{ONNX_CONVERSION}-q8/w2vbert.onnx", "",
              MODEL_FILES["w2vbert_onnx"].what, True, f"w2vbert-onnx-{ONNX_CONVERSION}-q8"),
    ModelFile("w2vbert_onnx_q_data", "w2vbert.onnx.data", 584_782_436,
              "8aca8a45fe82f1bb60ceb2fd5e4aa3dc612e15e9ddd2c4fc6522e7c48e18f292",
              f"{MODEL_MIRROR}/w2vbert-onnx/{ONNX_CONVERSION}-q8/w2vbert.onnx.data", "",
              "the converted full-mix aligner model ({size})", False, f"w2vbert-onnx-{ONNX_CONVERSION}-q8"),
)})


def converted_model_keys(weights: str) -> tuple:
    """The files a converted run reads with CONVERTED_WEIGHTS = weights, or with weights "int8" those
    of PROCESSOR_INT8: the published model's three small files and the converted graph with its weights."""
    return (("w2vbert_config", "w2vbert_preprocessor", "w2vbert_vocab")
            + {"fp32": ("w2vbert_onnx", "w2vbert_onnx_data"), "half-download": ("w2vbert_onnx_x", "w2vbert_onnx_x_data"),
               "int8": ("w2vbert_onnx_q", "w2vbert_onnx_q_data")}[weights])


# Which weights this run's converted model reads (converted_in_use), decided once per run.
CONVERTED_IN_USE = None


def converted_in_use(hub_dir=None) -> str:
    """CONVERTED_WEIGHTS, except that with "half-download" an install that already holds the shipped
    full precision weights (by their size, the check at use) keeps them and runs version 14's files:
    "fp32". Decided on the first call of a run and kept (hub_dir only for the self-test)."""
    global CONVERTED_IN_USE
    if CONVERTED_WEIGHTS != "half-download":
        return CONVERTED_WEIGHTS
    if CONVERTED_IN_USE is None:
        m = MODEL_FILES["w2vbert_onnx_data"]
        if hub_dir is None:
            import torch
            hub_dir = torch.hub.get_dir()
        p = Path(hub_dir) / "checkpoints" / m.subdir / m.name
        CONVERTED_IN_USE = "fp32" if p.is_file() and p.stat().st_size == m.size else "half-download"
    return CONVERTED_IN_USE


def card_possible() -> bool:
    """Whether a run in this environment can try the graphics card for the converted timing model
    (with CARD_VERDICT, only while nothing refuses the card before its weights are read)."""
    if os.environ.get("TYPEBEAT_ALIGNER_NO_GPU") == "1" or CARD_FILES_FAILED:
        return False
    try:
        import onnxruntime as ort
        if "WebGpuExecutionProvider" not in ort.get_available_providers():
            return False
    except Exception:
        return False
    return card_refused() is None


def first_converted_keys(card: bool = True) -> tuple:
    """The files a converted run starts from: converted_in_use's, or with PROCESSOR_INT8 the 8 bit
    ones where no card can be tried, or is to be (`card`), until fetching them failed in this run."""
    return converted_model_keys("int8" if PROCESSOR_INT8 and not INT8_FAILED and not (card and card_possible()) else converted_in_use())


# Version 14: what a processor install fetches instead of "aligner" (setup picks it when onnxruntime
# installed): the published model's three small files, which the feature extractor and the letter
# folding read, and the converted model. "aligner" stays the published set, for GPU installs, for the
# fallback, and for the server worker, which warms the default.
MODEL_COMPONENTS["aligner-onnx"] = converted_model_keys(CONVERTED_WEIGHTS)
# Version 14: what a Demucs install fetches when setup put ONNX Runtime's WebGPU build in: the
# published model, which the processor and the card check still use, and the converted network.
# DEMUCS_ONNX_FETCH "setup" (version 14) fetches both at setup; "first_use" fetches the published model
# only, and the converted network at the first separation whose graphics card passes webgpu_probe.
# Read here, at import, because setup runs ensure_model_files in a fresh process.
DEMUCS_ONNX_FETCH = "first_use"
MODEL_COMPONENTS["demucs-onnx"] = ("htdemucs", "htdemucs_onnx") if DEMUCS_ONNX_FETCH == "setup" else ("htdemucs",)
W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S = 18.0, 1.0
# ms the model's word starts sit after the ranked start, by the word's first sound (median of the
# words within 150 ms; ref and auto agree to within 2 ms)
START_LAG_MS = {"vowel": 68, "stop": 42, "fricative": 36, "affricate": 36, "nasal": 45, "liquid/glide": 50}
START_LAG_DEFAULT_MS = 49
LETTER_MODEL = None          # set by main() for the version 12 engine: a callable returning the model
LETTER_MODEL_KEYS = None     # beside it, for the size in the loading line: a callable returning its files (None: the published model's)


def demucs_installed() -> bool:
    """Whether this environment can run Demucs (version 12: it is installed on its own). Standard library only."""
    import importlib.util
    return importlib.util.find_spec("demucs") is not None


def w2vbert_missing():
    """Why the version 12 engine cannot run in this environment, or None."""
    try:
        import transformers  # noqa: F401
    except Exception as exc:
        return f"the transformers package is not installed ({type(exc).__name__}: {exc})"
    return None


def converted_missing(device: str):
    """Why this run cannot use the converted timing model (version 14), or None: it is for the
    processor only, needs onnxruntime, and TYPEBEAT_ALIGNER_PUBLISHED=1 turns it off."""
    if not str(device).startswith("cpu"):
        return f"it runs on the processor and this run is on {device}"
    if os.environ.get("TYPEBEAT_ALIGNER_PUBLISHED") == "1":
        return "TYPEBEAT_ALIGNER_PUBLISHED is set"
    try:
        import onnxruntime  # noqa: F401
    except Exception as exc:
        return f"the onnxruntime package is not installed ({type(exc).__name__}: {exc})"
    return None


def w2vbert_converted_files(keys=None):
    """(the folder of the published model's small files, the converted model's .onnx) in torch hub's
    checkpoint dir, fetched on first use from type!beat's mirror, every download checked: those of
    first_converted_keys, or `keys`. When those are the 8 bit ones and cannot be fetched, the files
    of converted_in_use, which an older install holds. The other way round too: when the weights a card
    runs cannot be had (no network, no room to write them out), a run with PROCESSOR_INT8 leaves the card alone and
    takes the 8 bit ones, which an install that had no card so far holds. The 2.3 GB published weights are not
    fetched. Raises on failure."""
    global CARD_FILES_FAILED
    keys = keys or first_converted_keys()
    if keys == converted_model_keys("int8"):
        try:
            return converted_files(keys)
        except Exception as exc:
            int8_failed(exc)
            return converted_files(converted_model_keys(converted_in_use()))
    try:
        return converted_files(keys)
    except Exception as exc:
        if not PROCESSOR_INT8 or INT8_FAILED:
            raise
        fallback("the graphics card check, running on the processor", exc)
        log(f"timing model: on the processor (the graphics card failed its check: {type(exc).__name__}: {exc})")
        CARD_FILES_FAILED = True
    return converted_files(converted_model_keys("int8"))


def int8_failed(exc: BaseException) -> None:
    """Notes, once per run, that the 8 bit files could not be fetched or run: the run goes on without them."""
    global INT8_FAILED
    INT8_FAILED = True
    fallback("the 8 bit timing model, running the other converted weights on the processor", exc)


def int8_run_failed(exc: BaseException) -> bool:
    """After a run of the converted model failed: whether to do it again on the processor. When it ran
    on, or was opening, the 8 bit weights: with the converted weights this install holds (those of
    converted_in_use, in place by their size); nothing is fetched for it, and without them the published
    model does the run, as after any other failure of the converted one. When it never came to the 8 bit
    weights (the card check's own processor run failed, which reads the full weights and needs more than
    twice the memory): with those."""
    global CONVERTED_FILES
    if not PROCESSOR_INT8 or INT8_FAILED:
        return False
    if not INT8_TRIED:
        fallback("the graphics card check, running on the processor", exc)
    again = not INT8_TRIED or all(model_file_present(k) for k in converted_model_keys(converted_in_use()))
    if again and INT8_TRIED:
        int8_failed(exc)
        CONVERTED_FILES = None                            # LEAN_IMPORTS: main's choice was the 8 bit graph
    if BOUNDARY_HEAD_FILE or model_file_present("w2vbert_bhead"):
        _BOUNDARY_LOADED.clear()                          # load_w2vbert blamed the head's output first: it is tried again, by the published model too
    return again


def pick_engine(device: str, kept=None) -> tuple:
    """(the engine, whether its timing model is the converted one, whether the run goes on kept letters): the
    version 12 engine with its files in place, fetched when missing, the converted model's (version 14) before
    the published one's; without either, version 11's ("mms"). What stands in the way is logged. kept(converted),
    with FILES_WHEN_NEEDED: whether this song's letters by that model are kept, which then need no file."""
    global CONVERTED_FILES
    converted = False
    why = w2vbert_missing()
    if why is None:
        # version 14: the converted model on the processor, when this run can have it
        why_not = converted_missing(device)
        if why_not is None:
            if kept is not None and kept(True):
                return "w2vbert", True, True
            try:
                files = w2vbert_converted_files()
                if LEAN_IMPORTS:
                    CONVERTED_FILES = files
                converted = True
            except Exception as exc:
                why_not = f"its files could not be fetched ({type(exc).__name__}: {exc})"
        if why_not is not None and str(device).startswith("cpu"):
            log(f"timing model: the published one in PyTorch, as the converted one is unavailable: {why_not}")
    if why is None and not converted:
        if kept is not None and kept(False):
            return "w2vbert", False, True
        try:
            w2vbert_weights_dir()
        except Exception as exc:
            why = f"the model's files could not be fetched ({type(exc).__name__}: {exc})"
    if why is not None:
        log(f"WARNING: the full-mix engine is unavailable: {why}; aligning with version 11's engine (--engine mms)")
        return "mms", converted, False
    return "w2vbert", converted, False


def converted_files(keys) -> tuple:
    """w2vbert_converted_files for exactly `keys`. Raises on failure."""
    small = None
    for key in keys:
        path = model_file_path(key, prefix="loading the full-mix aligner model: ", progress=MODEL_FILES[key].size > (1 << 24))
        if key == "w2vbert_preprocessor":
            small = path.parent
        if key in ("w2vbert_onnx", "w2vbert_onnx_x", "w2vbert_onnx_q"):
            graph = path
    return small, graph


def processor_graph(graph: Path) -> Path:
    """The converted model's .onnx for a run on the processor, given the one a card would run: the
    same, or with PROCESSOR_INT8 the 8 bit one, fetched when missing. When that fails the run keeps
    the graph it has, which the processor runs too."""
    global INT8_TRIED
    if not PROCESSOR_INT8 or INT8_FAILED:
        return graph
    try:
        graph = converted_files(converted_model_keys("int8"))[1]
        INT8_TRIED = True
    except Exception as exc:
        int8_failed(exc)
    return graph


def converted_tag() -> str:
    """The converted model's weights by name, for files made from its answers: ONNX_CONVERSION for
    the shipped weights (version 14's names), with "-w16x" for the shipped graph on the expanded half
    precision weights ("half-download" where they are in use)."""
    return ONNX_CONVERSION + ("-w16x" if converted_in_use() == "half-download" else "")


def cache_prefix(converted: bool) -> str:
    """What the timing model's cached output names start with: "wo" for the converted model, "wb" for
    the published one, as version 14; a model run otherwise adds "-" and one letter per switch that
    is on ("x": CONVERTED_WEIGHTS "half-download" where its expanded weights are in use; "q":
    PROCESSOR_INT8, unless its files could not be fetched). The "-" is no hex digit, so it never reads
    as part of the audio key that follows, and the base keeps the converted and published names apart."""
    if not converted:
        return "wb"
    letters = ("x" if converted_in_use() == "half-download" else "") + ("q" if PROCESSOR_INT8 and not INT8_FAILED else "")
    return "wo" + ("-" + letters if letters else "")


class ConvertedLetterNet:
    """The converted timing model in the published one's place: called as
    net(input_features=..., attention_mask=...) and answering .logits, on ONNX Runtime's processor
    provider. An answer that is not all numbers is refused, so the run falls back rather than align
    on it. With `boundary` the graph is boundary_graph's and the answer also carries .boundary."""

    def __init__(self, graph: Path, threads: int, card: bool = False, session=None, boundary: bool = False):
        import torch

        self.session = session or converted_session(graph, threads, card)
        self.outputs = ["logits", BOUNDARY_OUTPUT] if boundary else ["logits"]
        self._anchor = torch.nn.Parameter(torch.zeros(1), requires_grad=False)

    def eval(self):
        return self

    def to(self, *args, **kwargs):
        return self

    def parameters(self):
        return iter([self._anchor])

    def __call__(self, input_features=None, attention_mask=None, **more):
        import torch
        from types import SimpleNamespace

        x = np.ascontiguousarray(input_features.detach().cpu().numpy(), dtype=np.float32)
        mask = (np.ones(x.shape[:2], dtype=np.int64) if attention_mask is None
                else np.ascontiguousarray(attention_mask.detach().cpu().numpy(), dtype=np.int64))
        got = self.session.run(self.outputs, {"input_features": x, "attention_mask": mask})
        logits = np.asarray(got[0], dtype=np.float32)
        if not np.isfinite(logits).all():
            raise RuntimeError(f"the converted model answered with something not a number on a window of {x.shape[1]} frames")
        if len(got) > 1:
            return SimpleNamespace(logits=torch.from_numpy(logits), boundary=torch.from_numpy(np.asarray(got[1], dtype=np.float32)))
        return SimpleNamespace(logits=torch.from_numpy(logits))


def converted_session(graph: Path, threads: int, card: bool):
    """An ONNX Runtime session on the converted model: on the processor, or (card) on the graphics card
    through WebGPU, with the processor taking any operation the card cannot (as the trial ran it,
    asking for the high-performance adapter where there are two). Raises when the card is asked for
    and the session does not use it."""
    import onnxruntime as ort

    options = ort.SessionOptions()
    if threads:
        options.intra_op_num_threads = threads
    source = graph if isinstance(graph, (bytes, bytearray)) else str(graph)    # a path, or the model itself
    if not card:
        return ort.InferenceSession(source, sess_options=options, providers=["CPUExecutionProvider"])
    session = ort.InferenceSession(source, sess_options=options,
                                   providers=[("WebGpuExecutionProvider", {"powerPreference": "high-performance"}),
                                              "CPUExecutionProvider"])
    if "WebGpuExecutionProvider" not in session.get_providers():
        raise RuntimeError(f"the session runs on {session.get_providers()}, not the graphics card")
    return session


# What the converted model ran on in this run ("onnxruntime" on the processor, "onnxruntime-webgpu"
# on the card), for the output's engine block; None when it did not run.
CONVERTED_RAN_ON = None

# How much faster than the processor the card has to be on the check clip to be used (version 14).
CARD_FASTER_BY = 1.5
# The same bar with PROCESSOR_INT8: the check times CONVERTED_WEIGHTS on the processor, and the 8 bit
# weights the run would use there took 0.62 of that time on an AMD EPYC (4 threads, no VNNI):
# 1.5 / 0.62.
CARD_FASTER_BY_INT8 = 2.4
# How far apart the card's and the processor's log-probabilities may be on the check clip. The trial
# measured 5e-4 on the RX 9070 XT and 1.5e-3 between the processor and the published model; a card
# that computes wrongly is off by whole units (DirectML's fused Demucs: noise above the signal).
CARD_LOGPROB_LIMIT = 2e-2

# Whether a run may leave the graphics card alone without opening the timing model's weights on it.
# "off" (version 14): the full check on every run. "refusals": before any weights are fetched or opened,
#   1. a refusal kept from earlier runs (CardVerdicts) is taken, else
#   2. a graph of 447 bytes is opened on the card (adapter_refusal). No adapter: the processor, found
#      afresh on every run and never kept, as it costs under 0.1 s. A software adapter (ONNX Runtime
#      lists no graphics device, and the card runs the graph slower than the processor): the processor,
#      and noted.
# After that the full check runs as in version 14, and its refusals are noted only when they last: an
# answer with wrong numbers, or a card slower than CARD_VERDICT_SLOW times the processor. Every refusal
# has to be found twice, CARD_VERDICT_APART_S or more apart, before a run relies on it, so one bad moment
# (memory taken by the game, a busy card) decides nothing for later runs. An error (memory, a lost
# device, a session that does not open) and a card between that speed and the bar are never kept. A card
# that passes is never remembered: it is checked on every run, and a pass deletes what was kept.
CARD_VERDICT = "refusals"
CARD_VERDICT_MAX_AGE_S = 7 * 24 * 3600
CARD_VERDICT_APART_S = 3600
CARD_VERDICT_SLOW = 0.5
_CARD_REFUSED = None         # (why or None, how) once card_refused has decided it for this run; how: "kept" or adapter_refusal's
CARD_REMEMBERED = "CPU (no usable graphics card, remembered from an earlier check)"      # the log's words for "kept"


def card_refused():
    """With CARD_VERDICT: why this run leaves the card alone before its weights are read (the text the
    log gives as the reason), or None. Decided once per run, so the files a run fetches and the device
    it runs on follow from one answer."""
    global _CARD_REFUSED
    if CARD_VERDICT == "off":
        return None
    if _CARD_REFUSED is None:
        kept = timing_card_verdicts()
        v = kept.read()
        _CARD_REFUSED = (v["why"], "kept") if v is not None else adapter_refusal(default_threads(), kept)
        note_no_card(_CARD_REFUSED[1])
    return _CARD_REFUSED[0]


def timing_card_verdicts() -> "CardVerdicts":
    """The timing model's kept verdict, for the weights a card would run (converted_tag), the ONNX Runtime
    version, the check's limits and the aligner's version, in CARD_VERDICT_DIR."""
    import onnxruntime as ort

    bar = CARD_FASTER_BY_INT8 if PROCESSOR_INT8 else CARD_FASTER_BY
    return CardVerdicts(CARD_VERDICT_DIR / f"card_verdict_{converted_tag()}_{ort.__version__}.json",
                        f"{ALIGNER_VERSION}|{bar:g}|{CARD_LOGPROB_LIMIT:g}|{CARD_VERDICT_SLOW:g}", "the timing model")


CARD_VERDICT_DIR = Path(__file__).parent / "work"      # --work-dir's default, for the setup scripts; main sets it


def write_note(path: Path, note: dict) -> None:
    """Writes a small JSON file, whole or not at all: a write that fails (a full disk) raises and leaves nothing beside it."""
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_name(f"{path.name}.{os.getpid()}.part")
    try:
        tmp.write_text(json.dumps(note), encoding="utf-8")
        os.replace(tmp, path)
    finally:
        if tmp.exists():
            tmp.unlink()


class CardVerdicts:
    """One model's graphics card verdict in a small JSON file: {"kind", "why", "faster", "first",
    "when", "acts", "key"}. It holds only for the same key: `rules` (whatever else the verdict
    depends on) with adapter_fingerprint. Reading or writing never stops a run: at worst there is no verdict."""

    def __init__(self, path: Path, rules: str, what: str):
        self.path, self.rules, self.what = path, rules, what

    def key(self) -> str:
        return f"{self.rules};{adapter_fingerprint()}"

    def _stored(self):
        try:
            v = json.loads(self.path.read_text(encoding="utf-8"))
            return v if v["key"] == self.key() else None
        except Exception:
            return None

    def read(self):
        """The refusal a run may rely on: this machine's, younger than CARD_VERDICT_MAX_AGE_S and found
        often enough; else None."""
        v = self._stored()
        try:
            return v if (v is not None and v["acts"] and 0 <= time.time() - float(v["when"]) <= CARD_VERDICT_MAX_AGE_S
                         and isinstance(v["why"], str)) else None
        except Exception:
            return None

    def keep(self, kind: str, why: str, faster=None) -> None:
        """Notes a refusal ("software", "numbers" or "slow"), which counts once the same one was first found
        CARD_VERDICT_APART_S or longer ago. "slow" at CARD_VERDICT_SLOW or more is not noted, and leaves
        nothing behind."""
        if kind == "slow" and not faster < CARD_VERDICT_SLOW:
            return self.forget()
        now, before = time.time(), self._stored()
        try:
            first = float(before["first"]) if before is not None and before["kind"] == kind and float(before["first"]) <= now else now
        except Exception:
            first = now
        try:
            write_note(self.path, {"kind": kind, "why": why, "faster": faster, "first": first, "when": now,
                                   "acts": now - first >= CARD_VERDICT_APART_S, "key": self.key()})
        except Exception as exc:
            fallback(f"keeping the graphics card check's verdict for {self.what}", exc)

    def forget(self) -> None:
        try:
            self.path.unlink()
        except Exception:
            pass


def adapter_refusal(threads: int, kept: CardVerdicts, where: str = "the graphics card check, running on the processor"):
    """(why the graphics card is refused before a model's weights are read, how it was found), or
    (None, None): WEBGPU_PROBE_ONNX does not open on it (no adapter, or no device: "none"), or it is a
    software adapter (see CARD_VERDICT: "software"), which is noted in `kept`. The reasons, and `where`
    for the fallback line, read as the full check's do."""
    import base64

    try:
        converted_session(base64.b64decode(WEBGPU_PROBE_ONNX), threads, card=True)
    except Exception as exc:
        fallback(where, exc)
        return f"the graphics card failed its check: {type(exc).__name__}: {exc}", "none"
    if graphics_device_listed():
        return None, None
    _, _, faster = webgpu_probe(threads)
    if not 0 < faster < 1:
        return None, None                # not a software adapter, or an error: the full check decides
    why = f"the graphics card is not fast enough to be worth it: {faster:.1f}x the processor on the check clip"
    kept.keep("software", why, faster=faster)
    return why, "software"


def graphics_device_listed() -> bool:
    """Whether ONNX Runtime lists a graphics device on this machine. It lists hardware only (Windows:
    no software and no remote adapter; Linux: /sys/class/drm, then the PCI bus). True when it cannot say."""
    try:
        import onnxruntime as ort
        return any(d.device.type == ort.OrtHardwareDeviceType.GPU for d in ort.get_ep_devices())
    except Exception:
        return True


def card_check_audio():
    """The fixed clip a card is checked on: about 6 s of generated sound with a voice-like spread of
    harmonics, the same on every machine, and an odd number of the extractor's 10 ms frames, so its
    last model frame is padding and the padding mask is checked too."""
    rate, n = SAMPLE_RATE, 400 + 160 * 600
    t = np.arange(n, dtype=np.float64) / rate
    pitch = 140 + 60 * np.sin(2 * np.pi * 0.7 * t)
    phase = 2 * np.pi * np.cumsum(pitch) / rate
    voice = sum(np.sin(k * phase) / k for k in range(1, 9)) * (0.6 + 0.4 * np.sin(2 * np.pi * 3.1 * t))
    noise = np.random.default_rng(14).standard_normal(n) * 0.02
    return (0.2 * voice / np.abs(voice).max() + noise).astype(np.float32)


def card_or_processor(graph: Path, threads: int, extractor, work: Path):
    """The session the converted model runs on in this run: the graphics card when ONNX Runtime has
    WebGPU, the card's answer on card_check_audio matches the processor's (every value a number,
    log-probabilities within CARD_LOGPROB_LIMIT) and it is at least CARD_FASTER_BY faster; else
    None, meaning the processor. The processor's answer and time are made once and kept in the work
    dir (per model conversion and runtime version); the card is checked on every run, so a new driver
    is checked too (CARD_VERDICT can refuse it before that, never pass it). TYPEBEAT_ALIGNER_NO_GPU=1 keeps the run on the processor."""
    import onnxruntime as ort

    if os.environ.get("TYPEBEAT_ALIGNER_NO_GPU") == "1":
        log("timing model: on the processor (TYPEBEAT_ALIGNER_NO_GPU is set)")
        return None
    if "WebGpuExecutionProvider" not in ort.get_available_providers():
        log("timing model: on the processor (this ONNX Runtime has no graphics card support)")
        return None
    why = card_refused()
    if why is not None:
        log(f"timing model: {CARD_REMEMBERED}" if _CARD_REFUSED[1] == "kept" else f"timing model: on the processor ({why})")
        return None
    verdicts = timing_card_verdicts() if CARD_VERDICT != "off" else None
    feats = extractor(card_check_audio(), sampling_rate=SAMPLE_RATE, return_tensors="np")
    inputs = {"input_features": np.ascontiguousarray(feats["input_features"], dtype=np.float32),
              "attention_mask": np.ascontiguousarray(feats["attention_mask"], dtype=np.int64)}

    def answer(session):
        t0 = time.perf_counter()
        out = np.asarray(session.run(["logits"], inputs)[0], dtype=np.float32)
        return out, time.perf_counter() - t0

    def log_probs(logits):
        shifted = logits - logits.max(axis=-1, keepdims=True)
        return shifted - np.log(np.exp(shifted).sum(axis=-1, keepdims=True))

    kept = work / (f"card_check_{converted_tag()}_{ort.__version__}.npz" if THREADS_AUTO is None
                   else f"card_check_{converted_tag()}_{ort.__version__}_t{threads}.npz")
    try:
        with np.load(kept) as f:
            reference, processor_s = f["log_probs"], float(f["seconds"])
    except Exception:
        t0 = time.time()
        processor = converted_session(graph, threads, card=False)
        answer(processor)                                  # the first call sets things up; the second is timed
        logits, processor_s = answer(processor)
        del processor
        reference = log_probs(logits)
        try:
            np.savez(kept, log_probs=reference, seconds=processor_s)
        except Exception as exc:
            fallback("keeping the processor's answer for the graphics card check", exc)
        log(f"timing model: the processor's answer for the graphics card check, made in {time.time() - t0:.1f}s")
    lasting = False                                        # whether a failure is about the card's numbers
    try:
        t0 = time.time()
        card = converted_session(graph, threads, card=True)
        answer(card)                                       # the first call compiles the card's shaders
        logits, card_s = answer(card)
        lasting = True
        if not np.isfinite(logits).all():
            raise RuntimeError("its answer holds something not a number")
        off = float(np.abs(log_probs(logits) - reference).max())
        if not off <= CARD_LOGPROB_LIMIT:
            raise RuntimeError(f"its answer differs from the processor's by {off:.3g} (the limit is {CARD_LOGPROB_LIMIT:g})")
    except Exception as exc:
        fallback("the graphics card check, running on the processor", exc)
        why = f"the graphics card failed its check: {type(exc).__name__}: {exc}"
        if verdicts is not None and lasting:
            verdicts.keep("numbers", why)
        log(f"timing model: on the processor ({why})")
        return None
    faster = processor_s / max(card_s, 1e-6)
    if faster < (CARD_FASTER_BY_INT8 if PROCESSOR_INT8 else CARD_FASTER_BY):
        why = f"the graphics card is not fast enough to be worth it: {faster:.1f}x the processor on the check clip"
        if verdicts is not None:
            verdicts.keep("slow", why, faster=faster)
        log(f"timing model: on the processor ({why})")
        return None
    if verdicts is not None:
        verdicts.forget()
    log(f"timing model: on the graphics card through WebGPU ({faster:.1f}x the processor on the check clip; "
        f"checked in {time.time() - t0:.1f}s, answer within {off:.2g} of the processor's)")
    return card


def demucs_card_missing(model: str, device: str):
    """Why this separation cannot try the graphics card (version 14), or None: only htdemucs is
    converted; an NVIDIA install (--device cuda) keeps Demucs on CUDA; it needs ONNX Runtime's WebGPU
    build; TYPEBEAT_ALIGNER_NO_GPU=1 turns it off."""
    if model != "htdemucs":
        return f"only htdemucs is converted, this run uses {model}"
    if not str(device).startswith("cpu"):
        return f"this run is on {device}"
    if os.environ.get("TYPEBEAT_ALIGNER_NO_GPU") == "1":
        return "TYPEBEAT_ALIGNER_NO_GPU is set"
    try:
        import onnxruntime as ort
    except Exception as exc:
        return f"the onnxruntime package is not installed ({type(exc).__name__})"
    if "WebGpuExecutionProvider" not in ort.get_available_providers():
        return "this ONNX Runtime has no graphics card support"
    return None


# The difference between the card's vocals and the published model's on the check clip has to sit at
# least this far below the stem: 60 dB is a thousandth of its level. The trial measured 126 dB on the
# RX 9070 XT and 92 to 96 dB on the processor; DirectML's wrong stem was 103 dB ABOVE the stem.
DEMUCS_CARD_MIN_DB = 60.0
# During a separation, a stem whose largest sample is more than this many times the song's is not audio.
DEMUCS_STEM_PEAK_FACTOR = 4.0


def demucs_hosted(model, session):
    """HTDemucs (demucs 4.0.1) with its network on an ONNX Runtime session: the Fourier transforms on
    either side stay in PyTorch, run with the model's own helpers, and the converted network
    (htdemucs_onnx) does the middle of HTDemucs.forward. demucs's own apply_model drives it like the
    model itself, so its chunking, overlap and shift are Demucs's. Every chunk is padded to the
    training length (7.8 s), so the network's shapes are fixed. From the trial (bench/onnx_trial,
    demucs_core.py), where the same split with the network left in PyTorch gave the published output
    to the last bit."""
    import torch
    import torch.nn.functional as F

    class Hosted(torch.nn.Module):
        def __init__(self):
            super().__init__()
            self.m = model

        def __getattr__(self, name):                      # segment, samplerate, sources, valid_length ...
            try:
                return super().__getattr__(name)
            except AttributeError:
                return getattr(super().__getattr__("m"), name)

        def forward(self, mix):
            m = self.m
            training_length = int(m.segment * m.samplerate)
            length_pre_pad = None
            if mix.shape[-1] < training_length:
                length_pre_pad = mix.shape[-1]
                mix = F.pad(mix, (0, training_length - length_pre_pad))
            z = m._spec(mix)
            mag = m._magnitude(z).to(mix.device)
            x, xt = session.run(["x", "xt"], {"mix": np.ascontiguousarray(mix.detach().cpu().numpy(), dtype=np.float32),
                                               "mag": np.ascontiguousarray(mag.detach().cpu().numpy(), dtype=np.float32)})
            x = torch.from_numpy(np.asarray(x, dtype=np.float32))
            xt = torch.from_numpy(np.asarray(xt, dtype=np.float32))
            x = m._ispec(m._mask(z, x), training_length)
            x = xt + x
            if length_pre_pad:
                x = x[..., :length_pre_pad]
            return x

    return Hosted().eval()


def demucs_check_audio(rate: int, n: int):
    """The fixed clip the card is checked on for Demucs: n samples of generated stereo at `rate`, a
    voice-like spread of harmonics over a low chord and a little noise, the same on every machine,
    normalised as demucs.separate normalises a song. Shape [1, 2, n]."""
    t = np.arange(n, dtype=np.float64) / rate
    pitch = 220 + 80 * np.sin(2 * np.pi * 0.5 * t)
    phase = 2 * np.pi * np.cumsum(pitch) / rate
    voice = sum(np.sin(k * phase) / k for k in range(1, 12)) * (0.5 + 0.5 * np.sin(2 * np.pi * 2.3 * t) ** 2)
    chord = sum(np.sin(2 * np.pi * f * t) for f in (110.0, 138.6, 164.8)) / 3
    rng = np.random.default_rng(14)
    left = 0.5 * voice / np.abs(voice).max() + 0.3 * chord + 0.02 * rng.standard_normal(n)
    right = 0.5 * voice / np.abs(voice).max() + 0.3 * np.roll(chord, 441) + 0.02 * rng.standard_normal(n)
    wav = np.stack([left, right])
    ref = wav.mean(0)
    return ((wav - ref.mean()) / ref.std()).astype(np.float32)[None]


# Separation settings, on since version 16.
# True: on the processor, Demucs runs inside this process (the model loaded once, the vocals written
# alone) instead of `python -m demucs.separate` in a child. CUDA keeps the child.
DEMUCS_IN_PROCESS = True
# Remember the graphics card check's verdict in the work dir. "off": check on every separation;
# "negative": leave a card alone by the same rules as CARD_VERDICT "refusals" (the small graph first,
# then only refusals that last are kept).
DEMUCS_CARD_VERDICT = "negative"
# DEMUCS_ONNX_FETCH "first_use" (set next to MODEL_COMPONENTS): how much faster than the processor the
# card has to be on the probe before the converted network is fetched.
DEMUCS_PROBE_MIN_FASTER = 1.0

# A model with no weights, y = a b b ... b, 16 MatMuls on two [1, 512, 512] inputs (ONNX, opset 17, 447
# bytes), so a WebGPU session can be tried before a model is fetched or opened. A chain, because one
# MatMul mostly measures the copies to and from the card and calls a good card slower than the processor.
WEBGPU_PROBE_ONNX = (
    "CAgSADqyAwoSCgFhCgFiEgJtMSIGTWF0TXVsChMKAm0xCgFiEgJtMiIGTWF0TXVsChMKAm0yCgFiEgJtMyIGTWF0TXVsChMKAm0z"
    "CgFiEgJtNCIGTWF0TXVsChMKAm00CgFiEgJtNSIGTWF0TXVsChMKAm01CgFiEgJtNiIGTWF0TXVsChMKAm02CgFiEgJtNyIGTWF0"
    "TXVsChMKAm03CgFiEgJtOCIGTWF0TXVsChMKAm04CgFiEgJtOSIGTWF0TXVsChQKAm05CgFiEgNtMTAiBk1hdE11bAoVCgNtMTAK"
    "AWISA20xMSIGTWF0TXVsChUKA20xMQoBYhIDbTEyIgZNYXRNdWwKFQoDbTEyCgFiEgNtMTMiBk1hdE11bAoVCgNtMTMKAWISA20x"
    "NCIGTWF0TXVsChUKA20xNAoBYhIDbTE1IgZNYXRNdWwKEwoDbTE1CgFiEgF5IgZNYXRNdWwSBXByb2JlWhkKAWESFAoSCAESDgoC"
    "CAEKAwiABAoDCIAEWhkKAWISFAoSCAESDgoCCAEKAwiABAoDCIAEYhkKAXkSFAoSCAESDgoCCAEKAwiABAoDCIAEQgQKABAR")


def webgpu_probe(threads: int):
    """(ok, why, faster): runs WEBGPU_PROBE_ONNX on the graphics card through WebGPU and on the
    processor, on fixed inputs uniform in [0, 1), `b` scaled so the products keep their size. ok when
    the card session really uses the card, its answer is all numbers and within 1e-3 of the
    processor's largest value, and it is at least DEMUCS_PROBE_MIN_FASTER times faster (median of 3
    runs each, after one set-up run)."""
    import base64

    graph = base64.b64decode(WEBGPU_PROBE_ONNX)
    rng = np.random.default_rng(14)
    inputs = {"a": rng.random((1, 512, 512), dtype=np.float32), "b": rng.random((1, 512, 512), dtype=np.float32) / 256}

    def timed(session):
        session.run(["y"], inputs)
        times, got = [], None
        for _ in range(3):
            t0 = time.perf_counter()
            got = np.asarray(session.run(["y"], inputs)[0], dtype=np.float32)
            times.append(time.perf_counter() - t0)
        return got, sorted(times)[1]

    try:
        card_y, card_s = timed(converted_session(graph, threads, card=True))
    except Exception as exc:
        return False, f"{type(exc).__name__}: {exc}".splitlines()[0][:200], 0.0
    cpu_y, cpu_s = timed(converted_session(graph, threads, card=False))
    faster = cpu_s / max(card_s, 1e-9)
    if not np.isfinite(card_y).all():
        return False, "the probe's answer holds something not a number", faster
    off = float(np.abs(card_y - cpu_y).max())
    if not off <= 1e-3 * float(np.abs(cpu_y).max()):
        return False, f"the probe's answer differs from the processor's by {off:.3g}", faster
    if faster < DEMUCS_PROBE_MIN_FASTER:
        return False, f"the probe ran {faster:.2f}x the processor", faster
    return True, None, faster


def model_file_present(key: str, full: bool = False) -> bool:
    """Whether MODEL_FILES[key] is in torch hub's checkpoint dir with its size, with full also its sha256; nothing is fetched."""
    import torch

    m = MODEL_FILES[key]
    d = Path(torch.hub.get_dir()) / "checkpoints"
    path = (d / m.subdir if m.subdir else d) / m.name
    try:
        return model_file_problem(path, m, full) is None
    except OSError:
        return False


def adapter_fingerprint() -> str:
    """What identifies this machine's graphics setup for a kept card verdict: the devices ONNX Runtime
    lists (vendor, ids and what it reports of each, but for Windows' LUID, which is new after every
    restart), the installed graphics drivers with their versions, and the platform string."""
    import platform

    parts = []
    try:
        import onnxruntime as ort

        for d in ort.get_ep_devices():
            h = d.device
            told = sorted((k, v) for k, v in dict(h.metadata).items() if k != "LUID")
            parts.append(f"{d.ep_name}|{h.type}|{h.vendor}|{h.vendor_id}|{h.device_id}|{told}")
    except Exception:
        pass
    try:
        parts += graphics_drivers()
    except Exception:
        pass
    return ";".join(sorted(set(parts)) + [platform.platform()])


def graphics_drivers(root: str = "/") -> list:
    """The installed graphics drivers, one text each, so that an update of one is noticed. Standard
    library only. Windows: name and version of every display adapter's driver in the registry. Linux: the
    version of the kernel's graphics modules that tell one, and size and time of every Vulkan driver's
    manifest and library, with the variables that choose among them (the kernel's own drivers change with
    its release, in the platform string). macOS: nothing, as its drivers come with the system. What cannot
    be read is left out. root is for the self-test."""
    found = []
    if sys.platform == "win32":
        import winreg

        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE,
                            r"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}") as adapters:
            for i in range(winreg.QueryInfoKey(adapters)[0]):
                name = winreg.EnumKey(adapters, i)
                if not name.isdigit():
                    continue
                try:
                    with winreg.OpenKey(adapters, name) as one:
                        found.append("driver|" + "|".join(str(winreg.QueryValueEx(one, v)[0]) for v in ("DriverDesc", "DriverVersion")))
                except OSError:
                    pass
    elif sys.platform.startswith("linux"):
        for version in sorted(Path(root).glob("sys/module/*/version")):
            if version.parent.name in ("nvidia", "amdgpu", "i915", "xe", "nouveau", "radeon"):
                try:
                    found.append(f"driver|{version.parent.name}|{version.read_text().strip()}")
                except OSError:
                    pass
        chosen = [os.environ.get(k, "") for k in ("VK_DRIVER_FILES", "VK_ICD_FILENAMES")]
        manifests = [Path(p) for c in chosen for p in c.split(os.pathsep) if p]
        homes = [Path(root) / "usr/share/vulkan/icd.d", Path(root) / "usr/local/share/vulkan/icd.d", Path(root) / "etc/vulkan/icd.d",
                 Path(os.environ.get("XDG_DATA_HOME") or Path.home() / ".local/share") / "vulkan/icd.d"]
        for m in sorted({*manifests, *(m for home in homes for m in home.glob("*.json"))}):
            try:
                library = json.loads(m.read_text(encoding="utf-8"))["ICD"]["library_path"]
                files = [m, *([Path(library)] if os.path.isabs(library) else [m.parent / library] if os.sep in library else
                              [p for d in ("usr/lib/x86_64-linux-gnu", "usr/lib/aarch64-linux-gnu", "usr/lib64", "usr/lib")
                               for p in (Path(root) / d / library,) if p.exists()][:1])]
                found.append(f"vulkan|{m}|{library}|" + "|".join(f"{f.stat().st_size},{f.stat().st_mtime_ns}" for f in files if f.exists()))
            except Exception:
                pass
        if any(chosen):
            found.append(f"vulkan|{chosen}")
    return found


def demucs_card_verdicts(work: Path) -> CardVerdicts:
    """Demucs's kept verdict (DEMUCS_CARD_VERDICT), per conversion, ONNX Runtime and torch version."""
    import onnxruntime as ort
    import torch

    return CardVerdicts(work / f"demucs_card_verdict_{ONNX_CONVERSION}_{ort.__version__}_{torch.__version__}.json",
                        f"{ALIGNER_VERSION}|{CARD_FASTER_BY:g}|{DEMUCS_CARD_MIN_DB:g}|{CARD_VERDICT_SLOW:g}", "Demucs")


# The published Demucs models this process has loaded, by name, on the processor in eval mode
# (demucs_published); emptied when a separation ends.
_DEMUCS_BAGS = {}


def demucs_published(name: str, threads: int):
    """demucs's get_model(name), loaded once per process, on the processor, in eval mode, with torch
    at `threads`."""
    import torch
    from demucs.pretrained import get_model

    torch.set_num_threads(max(1, threads))
    if name not in _DEMUCS_BAGS:
        bag = get_model(name)
        bag.cpu()
        bag.eval()
        _DEMUCS_BAGS[name] = bag
    return _DEMUCS_BAGS[name]


def demucs_write_vocals(bag, song_wav: Path, out: Path, *, guard: bool) -> None:
    """demucs.separate's own steps for one song (load_track, normalise, apply_model with its
    defaults: one random shift, 25 % overlap; un-normalise), then the vocals alone written to out as
    16-bit wav with rescale clipping, atomically. With guard, a stem that is not numbers or far louder
    than the song raises (the card path's checks)."""
    import torch
    from demucs.apply import apply_model
    from demucs.audio import save_audio
    from demucs.separate import load_track

    vocals_at = list(bag.sources).index("vocals")
    wav = load_track(song_wav, bag.audio_channels, bag.samplerate)
    song_peak = float(wav.abs().max())
    ref = wav.mean(0)
    wav -= ref.mean()
    wav /= ref.std()
    sources = apply_model(bag, wav[None], device="cpu", shifts=1, split=True, overlap=0.25, progress=True)[0]
    sources *= ref.std()
    sources += ref.mean()
    vocals = sources[vocals_at]
    if guard:
        if not bool(torch.isfinite(vocals).all()):
            raise RuntimeError("the separated vocals hold something not a number")
        peak = float(vocals.abs().max())
        if peak > DEMUCS_STEM_PEAK_FACTOR * max(song_peak, 1e-9):
            raise RuntimeError(f"the separated vocals peak at {peak:.3g} against the song's {song_peak:.3g}: not audio")
    out.parent.mkdir(parents=True, exist_ok=True)
    tmp = out.with_name(f"{out.stem}.{os.getpid()}.part{out.suffix}")
    try:
        save_audio(vocals, str(tmp), samplerate=bag.samplerate, clip="rescale", bits_per_sample=16, as_float=False)
        os.replace(tmp, out)
    finally:
        if tmp.exists():
            tmp.unlink()


def demucs_on_card(song_wav: Path, out: Path, work: Path, threads: int) -> bool:
    """Version 14: separates song_wav into out (vocals.wav, as demucs.separate writes it) with the
    converted network on the graphics card, and returns True; returns False, writing nothing, when the
    card should not be used. Before each separation the card runs demucs_check_audio, one chunk long,
    and is used only when its vocals differ from the published model's by at least DEMUCS_CARD_MIN_DB
    below the stem, every value a number, and it is at least CARD_FASTER_BY faster than the published
    model on the processor. The published model's answer and time are made once and kept in the work
    dir (per conversion and torch version); the card is checked every time, so a new driver is
    checked too (DEMUCS_CARD_VERDICT can refuse it before that, never pass it). The separation is
    demucs.separate's own, step for step (demucs_write_vocals), with the model's network on the card.
    A stem that is not numbers or far louder than the song raises, and the caller runs Demucs on the
    processor. With DEMUCS_ONNX_FETCH "first_use" the converted network is fetched only after
    webgpu_probe passes."""
    verdicts = demucs_card_verdicts(work) if DEMUCS_CARD_VERDICT != "off" else None
    if verdicts is not None:
        remembered = verdicts.read()
        refused, how = (remembered["why"], "kept") if remembered is not None else adapter_refusal(
            threads, verdicts, "the graphics card check for Demucs, running Demucs on the processor")
        if refused is not None:
            log(f"separation: {CARD_REMEMBERED}" if how == "kept" else f"separation: on the processor ({refused})")
            return False
    if DEMUCS_ONNX_FETCH == "first_use" and not model_file_present("htdemucs_onnx"):
        ok, why, faster = webgpu_probe(threads)
        if not ok:
            why = f"the graphics card failed its check: {why}"
            if verdicts is not None and faster > 0:
                verdicts.keep("numbers" if "answer" in why else "slow", why, faster=faster)
            log(f"separation: on the processor ({why})")
            return False
    graph = model_file_path("htdemucs_onnx", prefix="separation: ")
    import torch

    bag = demucs_published("htdemucs", threads)
    model = bag.models[0]
    model.cpu().eval()
    vocals_at = list(bag.sources).index("vocals")
    clip = torch.from_numpy(demucs_check_audio(model.samplerate, int(model.segment * model.samplerate)))

    def timed(run):
        t0 = time.perf_counter()
        with torch.no_grad():
            got = run(clip)
        return got[0, vocals_at].numpy().astype(np.float64), time.perf_counter() - t0

    kept = work / f"demucs_check_{ONNX_CONVERSION}_{torch.__version__}.npz"
    try:
        with np.load(kept) as f:
            reference, processor_s = f["vocals"], float(f["seconds"])
    except Exception:
        t0 = time.time()
        timed(model)                                      # the first call sets things up; the second is timed
        reference, processor_s = timed(model)
        try:
            work.mkdir(parents=True, exist_ok=True)
            np.savez(kept, vocals=reference, seconds=processor_s)
        except Exception as exc:
            fallback("keeping the published model's answer for the graphics card check", exc)
        log(f"separation: the processor's answer for the graphics card check, made in {time.time() - t0:.1f}s")
    lasting = False                                       # whether a failure is about the card's numbers
    try:
        t0 = time.time()
        hosted = demucs_hosted(model, converted_session(graph, threads, card=True))
        timed(hosted)                                     # the first call compiles the card's shaders
        got, card_s = timed(hosted)
        lasting = True
        if not np.isfinite(got).all():
            raise RuntimeError("its answer holds something not a number")
        mix = clip[0].numpy().astype(np.float64)
        level = max(float((reference ** 2).mean()), float((mix ** 2).mean()) / 100.0, 1e-20)
        db = float(10 * np.log10(level / max(float(((got - reference) ** 2).mean()), 1e-30)))
        if not db >= DEMUCS_CARD_MIN_DB:
            raise RuntimeError(f"its vocals differ from the published model's by {db:.1f} dB below the stem "
                               f"(the limit is {DEMUCS_CARD_MIN_DB:g})")
    except Exception as exc:
        fallback("the graphics card check for Demucs, running Demucs on the processor", exc)
        why = f"the graphics card failed its check: {type(exc).__name__}: {exc}"
        if verdicts is not None and lasting:
            verdicts.keep("numbers", why)
        log(f"separation: on the processor ({why})")
        return False
    faster = processor_s / max(card_s, 1e-6)
    if faster < CARD_FASTER_BY:
        why = f"the graphics card is not fast enough to be worth it: {faster:.1f}x the processor on the check clip"
        if verdicts is not None:
            verdicts.keep("slow", why, faster=faster)
        log(f"separation: on the processor ({why})")
        return False
    if verdicts is not None:
        verdicts.forget()
    log(f"separation: on the graphics card through WebGPU ({faster:.1f}x the processor on the check clip; "
        f"checked in {time.time() - t0:.1f}s, difference {db:.0f} dB below the stem)")

    bag.models[0] = hosted
    try:
        demucs_write_vocals(bag, song_wav, out, guard=True)
    finally:
        bag.models[0] = model
    return True


# The shipped full precision weights (2.3 GB) on an install that moved to the 8 bit ones (PROCESSOR_INT8 with
# CARD_VERDICT). A card that passes runs on them, and the full check, which ends or renews a refusal for
# wrong numbers or speed, reads them, so those installs keep them. So does an install whose card is there and
# does not open (busy, out of memory, a broken driver): ONNX Runtime lists it. Where there is no adapter or only
# a software adapter nothing reads them any more: such a run deletes them (retire_shipped_weights) when it asked
# the card itself, found the same as SHIPPED_WEIGHTS_KEPT_S or longer ago, and aligned its song on the 8 bit
# weights. When those fail later, the run falls back on the published model and fetches it; a card
# that appears fetches its own weights again.
SHIPPED_WEIGHTS_KEPT_S = 7 * 24 * 3600
NO_CARD_FILE = "no_card_since.json"          # beside the kept verdict: {"kind", "since"}
_NO_CARD_FOR = None                          # for how many seconds this install has had no card, by a run that asked


def shipped_weights():
    """The shipped full precision weights file of this install, by its folder, name and size, or None. What a
    link inside the checkpoint dir leads to, the file's or its folder's, is not the install's own file."""
    import torch

    m = MODEL_FILES["w2vbert_onnx_data"]
    hub = Path(torch.hub.get_dir()) / "checkpoints"
    path = hub / m.subdir / m.name
    own = os.path.realpath(path) == os.path.join(os.path.realpath(hub), m.subdir, m.name)
    return path if own and path.is_file() and path.stat().st_size == m.size else None


def note_no_card(how) -> None:
    """Keeps since when every run that asked for a graphics card found none, or a software adapter (`how`,
    adapter_refusal's), while the install holds the shipped weights. Anything else found starts it again
    with the next refusal: a card, one that ONNX Runtime lists but that did not open, the other of the two, a
    clock set back, a file that cannot be read, or a time before the weights were there. A run that only read
    the kept verdict ("kept") asked nothing and changes nothing. Best effort and silent: at worst the weights
    stay."""
    global _NO_CARD_FOR
    _NO_CARD_FOR = None
    if how == "kept" or not PROCESSOR_INT8:
        return
    path = CARD_VERDICT_DIR / NO_CARD_FILE
    try:
        weights = shipped_weights() if how in ("none", "software") and not graphics_device_listed() else None
        if weights is None:
            path.unlink(missing_ok=True)
            return
        now, since = time.time(), None
        try:
            v = json.loads(path.read_text(encoding="utf-8"))
            if v["kind"] == how and weights.stat().st_mtime <= float(v["since"]) <= now:
                since = float(v["since"])
        except Exception:
            pass
        if since is None:
            path.unlink(missing_ok=True)                  # so that a write that fails leaves no older date
            since = now
            write_note(path, {"kind": how, "since": since})
        _NO_CARD_FOR = now - since
    except Exception:
        pass


def aligned_on_int8() -> bool:
    """Whether the letters this run just made are the 8 bit weights': the model ran, on the processor, on them."""
    return PROCESSOR_INT8 and INT8_TRIED and not INT8_FAILED and CONVERTED_RAN_ON == "onnxruntime"


def retire_shipped_weights() -> None:
    """At the end of a run that aligned on the 8 bit weights (aligned_on_int8), whose session on them is the only
    one it opened: deletes the shipped full precision weights by the rule above SHIPPED_WEIGHTS_KEPT_S, and
    no other file. The 8 bit files are hashed in full first. Best effort and silent: Windows refuses to
    delete a file that another run has open."""
    if CARD_VERDICT == "off" or not aligned_on_int8() or _NO_CARD_FOR is None or _NO_CARD_FOR < SHIPPED_WEIGHTS_KEPT_S:
        return
    try:
        import torch

        weights = shipped_weights()
        if weights is None:
            return
        for m in (MODEL_FILES[key] for key in converted_model_keys("int8")):
            if model_file_problem(Path(torch.hub.get_dir()) / "checkpoints" / m.subdir / m.name, m, True) is not None:
                return
        size = weights.stat().st_size
        weights.unlink()
        log(f"removed {weights.name} ({size_words(size)})")
        (CARD_VERDICT_DIR / NO_CARD_FILE).unlink(missing_ok=True)
    except Exception:
        pass


def retire_published_model() -> None:
    """Deletes the published timing model's 2.3 GB weights, which only a fallback would read (and
    which a fallback fetches again): as soon as setup or an update has the converted model in place
    (ensure_model_files), and after a run that aligned with it, for weights a fallback left. Only the
    file with the published name and size in its own folder. Best effort."""
    try:
        import torch

        m = MODEL_FILES["w2vbert_model"]
        path = Path(torch.hub.get_dir()) / "checkpoints" / m.subdir / m.name
        if path.exists() and path.stat().st_size == m.size:
            path.unlink()
            log(f"removed {m.name} (2.3 GB): the converted model does its work now, and a fallback fetches it again")
    except Exception as exc:
        fallback("removing the published model after the converted one ran", exc)


def w2vbert_weights_dir():
    """The model's four files in torch hub's checkpoint dir, in a folder of their own: fetched on
    first use from type!beat's mirror, else the pinned revision (see MODEL_FILES), every download
    checked against its sha256 and deleted on a mismatch; afterwards the small files are re-checked
    on each call and the 2.3 GB one by its size. Raises on failure. Returns the folder."""
    path = None
    for key in MODEL_COMPONENTS["aligner"]:
        path = model_file_path(key, prefix="loading the full-mix aligner model: ", progress=MODEL_FILES[key].size > (1 << 24))
    return path.parent


def attention_by_distance(net):
    """Rewrites one step of the model's 24 attention layers into an equivalent that is far cheaper
    and never builds the layer's largest temporary. The output is the same to rounding: on four songs
    every word and syllable time came out the same to the millisecond, and one word's confidence in
    its last digit. So this is no new version: it is only faster (about a quarter to a half per song
    on the processor). See bench/onnx_trial in typebeat-lyriclab, "What the conversion changes".

    Each layer adds a learned score for how far apart two frames are, with the distance clamped to
    -64 .. +8, so there are only 73 distinct distances. As published, the layer looks up the 64
    numbers of each distance for every PAIR of frames (a [frames, frames, 64] table, about 430 MB for
    one 26 s window) and multiplies the queries into it. Here the queries are multiplied into the 73
    distances first ([frames, 73]) and each pair then picks its value, from one table of distances
    made once per window and shared by all 24 layers.

    Returns the function that makes that table, which the caller runs before each window. A layer
    of another kind than this model's, or asked for its attention weights, runs as published."""
    import torch
    from transformers.models.wav2vec2_bert import modeling_wav2vec2_bert as M

    published = M.Wav2Vec2BertSelfAttention.forward
    shared = {}

    def forward(self, hidden_states, attention_mask=None, relative_position_embeddings=None, output_attentions=False, **more):
        index = shared.get("index")
        if more:
            return published(self, hidden_states, attention_mask, relative_position_embeddings, output_attentions, **more)
        if (self.position_embeddings_type != "relative_key" or relative_position_embeddings is not None or output_attentions
                or index is None or index.size(-1) != hidden_states.size(1) or index.device != hidden_states.device):
            return published(self, hidden_states, attention_mask, relative_position_embeddings, output_attentions)
        batch = hidden_states.size(0)
        q = self.linear_q(hidden_states).view(batch, -1, self.num_heads, self.head_size).transpose(1, 2)
        k = self.linear_k(hidden_states).view(batch, -1, self.num_heads, self.head_size).transpose(1, 2)
        v = self.linear_v(hidden_states).view(batch, -1, self.num_heads, self.head_size).transpose(1, 2)
        scores = torch.matmul(q, k.transpose(-2, -1)) / math.sqrt(self.head_size)
        per_distance = torch.matmul(q, self.distance_embedding.weight.to(q.dtype).transpose(0, 1))
        index_here = index.expand(batch, self.num_heads, -1, -1)
        scores = scores + torch.gather(per_distance, 3, index_here) / math.sqrt(self.head_size)
        if attention_mask is not None:
            scores = scores + attention_mask
        out = torch.matmul(self.dropout(torch.softmax(scores, dim=-1)), v)
        out = out.transpose(1, 2).reshape(batch, -1, self.num_heads * self.head_size)
        return self.linear_out(out), None

    limits = None
    # A converted model in the published one's place (no PyTorch layers at all) is left as it is.
    for module in (net.modules() if hasattr(net, "modules") else ()):
        if isinstance(module, M.Wav2Vec2BertSelfAttention) and module.position_embeddings_type == "relative_key":
            module.forward = forward.__get__(module, type(module))
            limits = (module.left_max_position_embeddings, module.right_max_position_embeddings)

    def make_index(frames: int, device) -> None:
        if limits is None:
            return
        pos = torch.arange(frames, dtype=torch.long, device=device)
        distance = torch.clamp(pos.view(1, -1) - pos.view(-1, 1), -limits[0], limits[1]) + limits[0]
        shared["index"] = distance.view(1, 1, frames, frames)

    return make_index


def load_w2vbert(converted: bool = False, threads: int = 0, card: bool = False, work: Path = None):
    """The model behind MMS_FA's interface: forward(waveform [1, N]) -> (log-probabilities
    [1, frames, 28 labels + the star column], None), frame g starting at sample g * 320. With
    `converted`, the timing model is the converted one on ONNX Runtime (version 14, see
    ConvertedLetterNet), with `card` on the graphics card when it passes its check
    (card_or_processor, which keeps the processor's answer in `work`); everything around it is the
    same code. With BOUNDARY_HEAD the second value is the boundary head's features [1, frames, k]
    and the module says so (gives_boundary); without its file, or on a form of the model that no
    head was accepted for (boundary_head), the run goes on without them."""
    import json
    import unicodedata

    import torch
    import torchaudio
    if LEAN_IMPORTS and converted:
        from transformers import SeamlessM4TFeatureExtractor
    else:
        from transformers import SeamlessM4TFeatureExtractor, Wav2Vec2BertForCTC

    global CONVERTED_RAN_ON, BOUNDARY_WEIGHTS
    if converted:
        d, graph = CONVERTED_FILES if (LEAN_IMPORTS and CONVERTED_FILES) else w2vbert_converted_files()
    else:
        d = w2vbert_weights_dir()
    vocab = json.loads((d / "vocab.json").read_text(encoding="utf-8"))
    extractor = SeamlessM4TFeatureExtractor.from_pretrained(str(d))
    bhead = None
    if converted:
        def open_net(head_for):
            """(the card's session or None, the net, the weights it reads, the head whose output it has)
            on the card's or the processor's graph, each with the output of the head accepted for its own
            weights (head_for: weights -> head or None)."""
            session = None
            if card and work is not None and not CARD_FILES_FAILED:
                weights = "int8" if PROCESSOR_INT8 and not INT8_FAILED and not card_possible() else converted_in_use()
                head = head_for(weights)
                session = card_or_processor(graph if head is None else boundary_graph(graph, head), threads, extractor, work)
            if session is None:
                here = processor_graph(graph)                       # may find that the 8 bit files cannot be had
                weights = "int8" if PROCESSOR_INT8 and not INT8_FAILED else converted_in_use()
                head = head_for(weights)
            else:
                here = graph
            return session, ConvertedLetterNet(here if head is None else boundary_graph(here, head), threads, session=session,
                                               **({"boundary": True} if head is not None else {})), weights, head

        net = None
        if BOUNDARY_HEAD:
            try:
                session, net, BOUNDARY_WEIGHTS, bhead = open_net(boundary_head)
            except Exception as exc:
                fallback("the converted model with the boundary head's output", exc)
                _BOUNDARY_LOADED.update(dict.fromkeys([*BOUNDARY_HEADS, str(BOUNDARY_HEAD_FILE)]))      # the rest of the run without one
        if net is None:
            session, net, _, _ = open_net(lambda weights: None)
        CONVERTED_RAN_ON = "onnxruntime-webgpu" if session is not None else "onnxruntime"
    else:
        net = Wav2Vec2BertForCTC.from_pretrained(str(d)).eval()
        BOUNDARY_WEIGHTS = "fp32"          # the shipped conversion holds the published weights
        bhead = boundary_head(BOUNDARY_WEIGHTS)
        if bhead is not None:
            seen = {}                      # each read layer's last answer
            for k in bhead["layers"]:
                net.wav2vec2_bert.encoder.layers[k].register_forward_hook(
                    lambda module, given, answer, k=k: seen.__setitem__(k, answer[0]))
    if LEAN_IMPORTS and converted:
        def attention_index(frames, device):           # the converted model has no layer to feed
            return None
    else:
        attention_index = attention_by_distance(net)
    labels = torchaudio.pipelines.MMS_FA.get_labels(star=None)
    folded = {}
    for tok, i in vocab.items():
        if len(tok) != 1:
            continue
        base = "".join(c for c in unicodedata.normalize("NFKD", tok).lower() if not unicodedata.combining(c))
        base = {"’": "'", "‘": "'", "`": "'"}.get(base, base)
        if len(base) == 1:
            folded.setdefault(base, []).append(i)
    groups = [torch.tensor(folded.get(ch, []), dtype=torch.long) for ch in labels[1:]]

    class AsMmsFa(torch.nn.Module):
        def __init__(self):
            super().__init__()
            self.net = net
            self.gives_boundary = bhead is not None

        def side(self, answer, want):
            """The boundary head's features of the window just run, [1, want, k]: from the converted
            graph, or projected here from the published model's layers."""
            if converted:
                b = answer.boundary[0]
            else:
                b = torch.cat([seen[k][0].float() @ torch.from_numpy(P).to(seen[k].device).T
                               + torch.from_numpy(p).to(seen[k].device) for k, P, p in bhead["projection"]], dim=-1)
                seen.clear()
            if b.size(0) < want:
                b = torch.cat([b, torch.from_numpy(bhead["zero"]).to(b).expand(want - b.size(0), -1)], dim=0)
            return b[:want][None]

        def forward(self, waveforms, lengths=None):
            n = waveforms.size(1)
            feats = extractor(waveforms[0].detach().cpu().numpy(), sampling_rate=SAMPLE_RATE, return_tensors="pt")
            dev = next(self.net.parameters()).device
            attention_index(feats["input_features"].shape[1], dev)
            answer = self.net(**{k: v.to(dev) for k, v in feats.items()})
            lp = torch.log_softmax(answer.logits[0].float(), dim=-1)
            cols = [torch.logsumexp(lp[:, g.to(dev)], dim=-1) if len(g) else lp.new_full((lp.size(0),), -30.0)
                    for g in groups]
            letters = torch.stack(cols, dim=-1)
            rest = torch.log1p(-torch.exp(torch.logsumexp(letters, dim=-1)).clamp(max=1.0 - 1e-6))
            out = torch.cat([rest[:, None], letters, torch.zeros_like(rest)[:, None]], dim=-1)
            want = max(1, (n - 400) // FRAME_SAMPLES + 1)
            if out.size(0) < want:                         # the stacked filterbank can be a frame short
                pad = out.new_full((want - out.size(0), out.size(1)), -30.0)
                pad[:, 0] = 0.0
                pad[:, -1] = 0.0
                out = torch.cat([out, pad], dim=0)
            return out[:want][None], self.side(answer, want) if bhead is not None else None

    return AsMmsFa().eval()


def first_sound(word: str) -> str:
    """The class of a word's (or syllable's) first sound, by its letters."""
    w = re.sub(r"[^a-z']", "", word.lower()).lstrip("'")
    if not w:
        return "other"
    if w[0] in "aeiou":
        return "vowel"
    if w[:2] in ("th", "sh") or w[0] in "fsvzh":
        return "fricative"
    if w[:2] == "ch" or w[0] == "j":
        return "affricate"
    if w[0] in "bdgkptcq":
        return "stop"
    if w[0] in "mn":
        return "nasal"
    if w[0] in "lrwy":
        return "liquid/glide"
    return "other"


def remove_start_lag(lines: list) -> int:
    """Moves every aligned word start, and every inner syllable start, earlier by START_LAG_MS for
    its first sound. A start never passes the one before it, a word that now begins inside the
    previous word's span shortens that span, and lines the decoder paced (estimated) are left as
    they are: their starts are not the model's. Returns how many word starts moved. Pure."""
    moved = 0
    prev = None
    for ln in lines:
        for w in ln.words:
            if w.untimed:
                continue
            if not ln.estimated:
                lag = START_LAG_MS.get(first_sound(w.norm or w.display), START_LAG_DEFAULT_MS)
                new = max(prev.start_ms + 1 if prev is not None else 0, w.start_ms - lag)
                if new < w.start_ms:
                    w.start_ms = new
                    moved += 1
                    if prev is not None and prev.end_ms > new:
                        prev.end_ms = new
                        if prev.syllables:
                            prev.syllables[-1]["end_ms"] = new
                if w.syllables:
                    w.syllables[0]["start_ms"] = w.start_ms
                    for k in range(1, len(w.syllables)):
                        s = w.syllables[k]
                        lag = START_LAG_MS.get(first_sound(s["text"]), START_LAG_DEFAULT_MS)
                        s["start_ms"] = max(w.syllables[k - 1]["start_ms"] + 1, s["start_ms"] - lag)
                        w.syllables[k - 1]["end_ms"] = s["start_ms"]
            prev = w
        timed = [w for w in ln.words if not w.untimed]
        if timed and not ln.estimated:
            ln.start_ms = timed[0].start_ms
    return moved


def self_test_lag() -> int:
    """Pins remove_start_lag (standard library only)."""
    def mk(text, a, b, syl=None):
        return Word(display=text, norm=text, start_ms=a, end_ms=b, syllables=[dict(x) for x in (syl or [])])

    a = mk("and", 1000, 1200)
    b = mk("tomorrow", 1200, 2000, [{"text": "to", "start_ms": 1200, "end_ms": 1400},
                                    {"text": "mor", "start_ms": 1400, "end_ms": 1700},
                                    {"text": "row", "start_ms": 1700, "end_ms": 2000}])
    c = mk("be", 2010, 2300)
    d = mk("x", 2011, 2400)
    paced = Line(display="paced", words=[mk("oh", 5000, 5200)], estimated=True)
    ln = Line(display="l", words=[a, b, c, d])
    n = remove_start_lag([ln, paced])
    got = [("moved", n, 4), ("vowel start", a.start_ms, 932), ("stop start", b.start_ms, 1158),
           ("previous span shortened", a.end_ms, 1158),
           ("syllable starts", [s["start_ms"] for s in b.syllables], [1158, 1355, 1650]),
           ("syllable ends follow", [s["end_ms"] for s in b.syllables], [1355, 1650, 1968]),
           ("a shortened word ends at the next start", b.end_ms, 1968),
           ("stop after a long word", c.start_ms, 1968), ("never before the previous start", d.start_ms, 1969),
           ("line start follows", ln.start_ms, 932), ("paced line untouched", paced.words[0].start_ms, 5000)]
    failed = [(k, v, want) for k, v, want in got if v != want]
    for k, v, want in failed:
        print(f"lag self-test FAILED: {k}: {v!r}, expected {want!r}")
    print(f"lag self-test: {len(got) - len(failed)}/{len(got)}")
    return 1 if failed else 0


# Start refiner (on since version 16: version 14's lag table runs while START_REFINER is False). A
# small network reads 7 frames of the model's letter output and the mix's energy around each
# start and moves it to where a person hears it, earlier or later. Fitted on ranked maps whose timings
# owe nothing to any aligner; the weights live in this file, so the copy a player gets carries them.
START_REFINER = True
START_REFINER_LOW_MARGIN = True   # also refine decoded lines flagged estimated only by their margin
START_REFINER_VERSION = "sr1"
START_REFINER_NET = (            # the weights in sr_unpack's text form
    "39,16,8;"
    "i71xqW0bpb+XveGm+SO+v7y8PpZ9JrS+/a72JlknK7WrttYptiQlv8u3+imIFI2/gbncKHqgaL8GNEQ0MDIlI1ou"
    "nDGvCq0wkDEHNRAxdzcQMkEuLDPQN/Qx0y7cMWw3pzFBLxg2xDMvMSUvqDXhN6gway6KNWc4XjBkLdwztThTMKss"
    "4zTwNhI3UTaDL8g0FTZPI6c18TEGMdg1GDVkK3a01ibyN++3Bjh7OtwpJLSBqBc4FKdOL9stIrXtLUg1TCxTNGWx"
    "zzM/MO4tNi/AtbawgyXTMX4qsbVRNL6w3bVNMVetEy/itm0oPbJAsjyyEzuRsSaxPCjULuiroyqvsag2FK/sMVy1"
    "7LJbMVs0Ri+CJhK1Gi31MyOknzB/siOoCjTss0Ex1LiZMVu4UrAgpbSwxrAQObOuMzEHpMSlgzHmK7Mp5LG1MEIu"
    "1iDerxu5cTTNpa8vyKq8tUUx/7A8skgp4rTVsSm0wrGitBq4/bXxOlKwjK3Gsx4z/LLQKO2g57Txsve1uDZ9r9ut"
    "/Kk2sLy18DIorgUayygutPcsh7LYLqmyCjQBLpExBbYFt+4wA7Qbsie6CK8vuSyw+ajDKT6epilJrhSsUi0jtIG2"
    "QLRxNjwwKTAJrGqo+iwopy+2YLLPsfUlSbLgLAWz/7gUOUAzQ6mysBophjaStJokMirHrN833LBCrtUaIzZ4pjqq"
    "MTP+tGarZDFzLVi2LjKxOOI5b7R8NrMwza4OKeUyEbCXtCMoPCxJO1ms+ie2rgoaTyy/JYisMRawrRix/bRWODM0"
    "oS4opZYseSxDL5sjibJ8KyOoOTC3rMSu0zC4Km49brRQMMaxzy1qKJss4akoL1MxJDRqNGM66akzNJu12Cy0N1Mx"
    "t6MaL3c1qiNKqKa5JbigN4e4dzUyuW60hDVhNfqwzyd2sE47UDZSNjQq6qfiqoMw06RekXmqlieQs9E2FTDnKL+s"
    "U6oaNIqrNJyBrRcl4iTKp3in9JwdOHw3miyHs42px7RprKUwEjD5J58vXzESIz4Z7TDoM0QxwiyDsRK12bXLMsM1"
    "RbE4rvGoVLgQtsOurrKtHby3y7DWMlop17LRNmm4wrTsNA03QzB5qdWw4Cy1saappK8CMBg1Xytvq6Ax17OdqEMx"
    "JZ0FKKGlAKrFKtOsyC9UsX4qoznIuRitzCz9sBaxkTCLsf+sqyahr7Iq3bWorIgxArBpKBukhCm6NAkyGjFRtfu0"
    "NaUztNSwDbM5uf01x7i/snmrTi/nss2u1rVrOPc2+jO+o82snrB5MKKy5yxAsRkqYDj5KomwmjKAszqyGTB+qryZ"
    "DKsIr6eelabBLBawCrabNh+zTqX0NcQx07GvsUCsArN0MuMvD7WKrsA0dC39LrYpKC23Lf2ucTaDNAkpsTRpqV04"
    "FLgYMP8tPDFJrbu3RrR5Mis0hzTmtKAvFbabuXusSyDWLLUwZ7LSqdIy/ipxMGWuGa3QuUEtqLAZMNkyXKZbtews"
    "06ZrsOmw2KzWMdEwlKsqKTu2ZDS9L4wr3TUzsoy1CC+jtscdc7iNoiewpS+JIeGvYLUCMOAw5rhirSOo+yQuLYi0"
    "+K9TrrocYzCQm4snQi+3Ks2ttqP8sSQ2Uq1NqjQserWNNRIudS8JMWWgfS3RriU1pJ2MswY2cy4PqeMoPyQstsKn"
    "Vbezr7YuajKErRmvZKjWMQewQ7WBpI6zVjEqvIC0LrKcthszgSl7L4IsM6LIrzStQ7Rwr7axjb9dJY0xjDPqLiMy"
    "Er3Fq+ow37JbLW6kAbARNOSxujWPpEM1NDSvse+0CyxsNWi2GDMWsjawfzCItqOvqThMseYnx7SWOIO4qrafsX+3"
    "KDSVNPCqIKxwMVU1DjOPqvS6Qbm4tCS0cjT/LPk2wLhNtxWvXDl9N6GwILbeJvgy1jJQMn6uCahcu/SuCjjvNTS4"
    "5KR7M+yv1zMGtJK2u7ZXNpcuPptxNmwzfTA4rxE4IS27psYxG62FMDgs/LC/uKgxODHgLNOvjS+iMcu21bQJNUs2"
    "2LD4MGQ04CGdres4YTSZMVw0OCQkMfqvYTjAOGSs9K0XtrytB7tKudO0kCjMud219rIxMHKzXbY+LQ6427B4tgOi"
    "vbd2ua6ylLUhr9S2EzUsMtq4ETGML3y0b6HDuKsw2DNNlnA2iC0/NCQy4DQ0ttGyDDaLthO2gJ6zsES4ejFFM/Wr"
    "8zMnMYSxvrEDM5SrLTDvra2xxymxIq68k7irsAUpVLZvJ9ipaDeevPs11bkuObQ2JKenOnYxgqzBsQs4FbKbNIW3"
    "orVUNd85q7fTtA=="
)

# ---- start refiner core: begin ----
SR_HALF = 3                    # frames each side of the raw start: a window of 7 frames
SR_FRAME_MS = 20.0
SR_CLASSES = ("vowel", "stop", "fricative", "affricate", "nasal", "liquid/glide", "other")
SR_SHIFT_RANGE = (-200, 100)   # ms, the furthest a start moves earlier and later
SR_SCALE = 50.0                # ms per unit of the network's output
SR_AUDIBLE = 0.03              # share of the loudest frame's energy under which a frame is silence


def sr_channels(lp, rms):
    """Per frame signals of one song, [T, 3] float32: letter mass (one minus the rest column), the
    mix's energy and its step. lp: [T, 29] log probabilities as the aligner holds them (column 0
    "rest", every column log(p / 2)); rms: the mix's energy per 20 ms frame. Energy is taken
    relative to the song's median frame energy, so a louder or quieter master gives the same
    values (where most of the file is silence, the median of its audible frames); frames of rms
    missing at the end repeat its last frame. Pure."""
    lp = np.asarray(lp, dtype=np.float32)
    n = lp.shape[0]
    e = np.asarray(rms, dtype=np.float32).reshape(-1)[:n]
    if len(e) < n:
        e = np.concatenate([e, np.full(n - len(e), e[-1] if len(e) else 0.0, np.float32)])
    mass = np.log(np.clip(1.0 - 2.0 * np.exp(lp[:, 0]), 1e-5, 1.0)) / 5.0
    level = np.float32(np.median(e))
    if n and level < SR_AUDIBLE * e.max():
        level = np.float32(np.median(e[e >= SR_AUDIBLE * e.max()]))
    energy = np.log(e / (level + np.float32(1e-8)) + np.float32(1e-3)) / 3.0
    step = np.concatenate([np.zeros(1, np.float32), np.diff(energy)]) if n else energy
    return np.stack([mass, energy, step], axis=1).astype(np.float32)


def sr_inputs(chans, lp, frames, columns, facts):
    """Network inputs, [n, 7 * 4 + facts] float32. For item i (a word or an inner syllable): its
    raw start frame frames[i], the lp column of its first letter columns[i] (-1: none), and its
    facts[i]. Per frame of the window: letter mass, energy, energy step, own letter. Frames before
    the song or after it read as silence: no letter, the lowest energy, no step. Pure."""
    lp = np.asarray(lp, dtype=np.float32)
    n_frames = chans.shape[0]
    frames = np.asarray(frames, dtype=np.int64).reshape(-1)
    columns = np.asarray(columns, dtype=np.int64).reshape(-1)
    offs = np.arange(-SR_HALF, SR_HALF + 1)
    idx = frames[:, None] + offs[None, :]
    inside = (idx >= 0) & (idx < n_frames)
    safe = np.clip(idx, 0, max(n_frames - 1, 0))
    silence = np.array([np.log(1e-5) / 5.0, np.log(1e-3) / 3.0, 0.0], np.float32)
    win = np.where(inside[:, :, None], chans[safe], silence[None, None, :])
    own = lp[safe, np.clip(columns, 0, lp.shape[1] - 1)[:, None]]
    own = np.where(inside & (columns[:, None] >= 0), np.clip(own, -10.0, 0.0) / 5.0, -2.0)
    win = np.concatenate([win, own[:, :, None].astype(np.float32)], axis=2)
    facts = np.asarray(facts, dtype=np.float32).reshape(len(frames), -1)
    return np.concatenate([win.reshape(len(frames), -1), facts], axis=1).astype(np.float32)


def sr_facts(cls, opener, gap_ms, length, inner):
    """One item's facts: first sound class (an index of SR_CLASSES) one hot, whether it opens its
    line, the gap in ms to the raw start before it (None: none), its letter count, whether it is
    an inner syllable. Pure."""
    v = [0.0] * len(SR_CLASSES)
    v[cls] = 1.0
    gap = 3.0 if gap_ms is None else min(3.0, max(0.0, gap_ms / 1000.0))
    return v + [1.0 if opener else 0.0, gap / 3.0, min(length, 12) / 12.0, 1.0 if inner else 0.0]


def sr_unpack(spec):
    """Weights from their text form "in,h1,h2,...;<base64 of float16 values>": the inputs' mean
    and spread, then per layer its matrix and bias, row major. Pure (standard library and numpy)."""
    import base64

    head, data = spec.split(";", 1)
    sizes = [int(s) for s in head.split(",")] + [1]
    flat = np.frombuffer(base64.b64decode(data), dtype="<f2").astype(np.float64)
    out, pos = {}, 0

    def take(*shape):
        nonlocal pos
        k = int(np.prod(shape))
        a = flat[pos:pos + k].reshape(shape)
        pos += k
        return a

    out["mu"], out["sd"] = take(sizes[0]), take(sizes[0])
    out["layers"] = [(take(a, b), take(b)) for a, b in zip(sizes, sizes[1:])]
    if pos != len(flat):
        raise ValueError("start refiner weights: wrong length")
    return out


def sr_predict(net, x):
    """Shift in whole ms per row of x (inputs from sr_inputs), clipped to SR_SHIFT_RANGE. Float64
    arithmetic on the float16 weights. Pure."""
    h = (np.asarray(x, dtype=np.float64) - net["mu"]) / net["sd"]
    for k, (w, b) in enumerate(net["layers"]):
        h = h @ w + b
        if k + 1 < len(net["layers"]):
            h = np.maximum(h, 0.0)
    shift = np.rint(h[:, 0] * SR_SCALE)
    return np.clip(shift, SR_SHIFT_RANGE[0], SR_SHIFT_RANGE[1]).astype(np.int64)
# ---- start refiner core: end ----


def decoded_line(ln) -> bool:
    """Whether every timed word of a line was placed by a decoder. The even layouts of the
    fallbacks (fill_missing, synthesize_line_spans) carry prob 0, a decoded letter never does."""
    timed = [w for w in ln.words if not w.untimed]
    return bool(timed) and all(w.prob > 0.0 for w in timed)


def refine_items(lines, dictionary, offset_ms=0.0):
    """What the refiner reads, in lyric order: (word, syllable index, frame, letter column, facts)
    for every timed word of a line it may move (not estimated, or estimated only by its margin
    with START_REFINER_LOW_MARGIN) and every inner syllable of such a word. Pure."""
    items = []
    prev_raw = None
    for ln in lines:
        use = not ln.estimated or (START_REFINER_LOW_MARGIN and decoded_line(ln))
        opener = True
        for w in ln.words:
            if w.untimed:
                continue
            if use:
                parts = [(0, w.norm or w.display, w.start_ms, prev_raw)]
                for k in range(1, len(w.syllables)):
                    parts.append((k, w.syllables[k]["text"], w.syllables[k]["start_ms"], w.syllables[k - 1]["start_ms"]))
                for k, text, start, before in parts:
                    letters = re.sub(r"[^a-z']", "", text.lower())
                    col = dictionary.get(letters[0], -1) if letters else -1
                    cls = SR_CLASSES.index(first_sound(text))
                    facts = sr_facts(cls, opener and k == 0, None if before is None else start - before, len(letters), k > 0)
                    items.append((w, k, int(np.rint((start - offset_ms) / SR_FRAME_MS)), col, facts))
            prev_raw = w.start_ms
            opener = False
    return items


def refine_starts(lines, log_probs, rms, dictionary, offset_ms=0.0, song_end_ms=None, bfeat=None, head=None) -> int:
    """In place of remove_start_lag: every start of the lines refine_items picks moves by the
    network's shift, earlier or later (SR_SHIFT_RANGE). A word start stays after the previous
    word's start and its last syllable's start, and at least 20 ms before its own end; a later move
    never passes song_end_ms (the validator refuses a word there); a word that now begins inside the previous word's span shortens it; inner syllables stay in order and
    inside their word. Paced lines are left as they are. With the boundary head's features `bfeat`
    and its weights `head` the shift is the head's, except where it lies more than
    BOUNDARY_MAX_APART_MS from the network's. Returns how many word starts moved."""
    if not START_REFINER_NET:
        return 0
    lp = np.asarray(log_probs.numpy() if hasattr(log_probs, "numpy") else log_probs, dtype=np.float32)
    items = refine_items(lines, dictionary, offset_ms)
    if not items:
        return 0
    chans, frames, columns, facts = sr_channels(lp, rms), *([it[k] for it in items] for k in (2, 3, 4))
    shift = sr_predict(sr_unpack(START_REFINER_NET), sr_inputs(chans, lp, frames, columns, facts))
    if head is not None:
        finer = boundary_shift(head, bfeat, chans, lp, frames, columns, facts)
        shift = np.where(np.abs(finer - shift) <= BOUNDARY_MAX_APART_MS, finer, shift)
    shift_of = {(id(it[0]), it[1]): int(s) for it, s in zip(items, shift)}
    last = float("inf") if song_end_ms is None else song_end_ms
    moved = 0
    prev = None
    for ln in lines:
        for w in ln.words:
            if w.untimed:
                continue
            if (id(w), 0) in shift_of:
                lo = 0 if prev is None else max([prev.start_ms] + [s["start_ms"] for s in prev.syllables[-1:]]) + 1
                new = max(lo, min(w.start_ms + shift_of[(id(w), 0)], max(w.start_ms, min(w.end_ms - 20, last))))
                if new != w.start_ms:
                    if prev is not None and prev.end_ms > new:
                        prev.end_ms = new
                        if prev.syllables:
                            prev.syllables[-1]["end_ms"] = new
                    w.start_ms = new
                    moved += 1
                if w.syllables:
                    w.syllables[0]["start_ms"] = w.start_ms
                    n = len(w.syllables)
                    for k in range(1, n):
                        s = w.syllables[k]
                        want = min(s["start_ms"] + shift_of.get((id(w), k), 0), max(s["start_ms"], w.end_ms - (n - k)))
                        s["start_ms"] = max(w.syllables[k - 1]["start_ms"] + 1, want)
                        w.syllables[k - 1]["end_ms"] = s["start_ms"]
            prev = w
    if song_end_ms is not None:
        # Every word pushed on by the ones before it (lines crowded against the song's end) leaves a millisecond for each
        # word after it, as it did before this step: the validator refuses a word after the end, and with it the song.
        for left, w in enumerate(w for ln in reversed(lines) for w in reversed(ln.words) if not w.untimed):
            if w.start_ms > song_end_ms - left:
                w.start_ms = song_end_ms - left
    return moved


def self_test_refiner() -> int:
    """Pins the start refiner: the features, the clamps of refine_starts, which lines it reads,
    place_starts' switch, and the shipped weights on fixed inputs."""
    global START_REFINER, START_REFINER_NET, START_REFINER_LOW_MARGIN
    if np is None:
        print("refiner self-test: skipped, numpy is not installed")
        return 0
    import base64

    got = []
    lp = np.full((40, 29), np.log(0.5), dtype=np.float32)
    lp[:, 1:] = -20.0
    lp[10:14, 0] = np.log(0.05)              # letters sung over frames 10 to 13
    lp[10:14, 1] = np.log(0.4)               # all of them "a"
    rms = np.full(40, 0.01, dtype=np.float32)
    rms[8:20] = 0.2
    ch = sr_channels(lp, rms)
    got.append(("letter mass", [round(float(v), 4) for v in ch[[0, 11], 0]], [-2.3026, -0.0211]))
    got.append(("energy relative to the song", bool(np.allclose(ch, sr_channels(lp, rms * 30.0), atol=1e-5)), True))
    quiet = sr_channels(np.concatenate([lp, np.repeat(lp[-1:], 60, 0)]), np.concatenate([rms, np.zeros(60, np.float32)]))
    got.append(("a long silence does not move the energy", round(float(quiet[11, 1]), 4), round(float(ch[11, 1]), 4)))
    x = sr_inputs(ch, lp, [11, 1, 39], [1, 1, -1], [sr_facts(0, True, None, 3, False)] * 3)
    got.append(("inputs", x.shape, (3, 39)))
    got.append(("own letter, then silence before the song", [round(float(x[0, 15]), 4), round(float(x[1, 3]), 4),
                                                             round(float(x[1, 1]), 4)], [-0.1833, -2.0, -2.3026]))

    def const(ms, inner_ms=None):   # a network giving ms for words, inner_ms (default ms) for inner syllables
        inner_ms = ms if inner_ms is None else inner_ms
        w1 = [0.0, 0.0] * 38 + [0.0, 1.0]            # unit 0: a constant 1; unit 1: the inner syllable flag
        vals = [0.0] * 39 + [1.0] * 39 + w1 + [1.0, 0.0] + [ms / SR_SCALE, (inner_ms - ms) / SR_SCALE] + [0.0]
        return "39,2;" + base64.b64encode(np.array(vals, dtype="<f2").tobytes()).decode("ascii")

    def mk(text, a, b, syl=None, prob=0.5):
        return Word(display=text, norm=text, start_ms=a, end_ms=b, prob=prob, syllables=[dict(s) for s in (syl or [])])

    def song():
        a = mk("go", 1000, 1300, [{"text": "go", "start_ms": 1000, "end_ms": 1300}])
        b = mk("away", 1300, 1700, [{"text": "a", "start_ms": 1300, "end_ms": 1500},
                                     {"text": "way", "start_ms": 1500, "end_ms": 1700}])
        c = mk("now", 1702, 1760, [{"text": "now", "start_ms": 1702, "end_ms": 1760}])
        low = Line(display="low", words=[mk("so", 3000, 3200, [{"text": "so", "start_ms": 3000, "end_ms": 3200}])],
                   estimated=True)
        paced = Line(display="paced", words=[mk("oh", 5000, 5200, prob=0.0)], estimated=True)
        return [Line(display="l", words=[a, b, c]), low, paced]

    dic = {ch_: i for i, ch_ in enumerate("-aienoutsrmkldghybpwcvjzf'qx")}
    saved = (START_REFINER, START_REFINER_NET, START_REFINER_LOW_MARGIN)
    try:
        if START_REFINER_NET:         # the shipped weights: words, then the same frames as inner syllables
            xs = [sr_inputs(ch, lp, [9, 10, 11, 25], [1, 1, 1, 2], [sr_facts(0, not i, 400, 3, i)] * 4) for i in (False, True)]
            got.append(("shipped weights", [sr_predict(sr_unpack(START_REFINER_NET), v).tolist() for v in xs],
                        [[-49, -77, -119, 9], [-49, -77, -134, 13]]))
        START_REFINER_NET = const(-60, -30)
        L = song()
        n = refine_starts(L, lp, rms, dic)
        a, b, c = L[0].words
        got += [("earlier moves", n, 4), ("word starts", [a.start_ms, b.start_ms, c.start_ms], [940, 1240, 1642]),
                ("previous span shortened", [a.end_ms, a.syllables[-1]["end_ms"], b.end_ms], [1240, 1240, 1642]),
                ("inner syllable", [s["start_ms"] for s in b.syllables], [1240, 1470]),
                ("low-margin line refined", L[1].words[0].start_ms, 2940), ("paced line untouched", L[2].words[0].start_ms, 5000)]
        START_REFINER_NET = const(80)
        L = song()
        refine_starts(L, lp, rms, dic)
        a, b, c = L[0].words
        got += [("later moves stop 20 ms before the word's end", [a.start_ms, b.start_ms, c.start_ms], [1080, 1380, 1740]),
                ("inner syllables later, inside the word", [s["start_ms"] for s in b.syllables], [1380, 1580])]
        L = song()[:1]                                     # the other lines lie after that end
        refine_starts(L, lp, rms, dic, 0.0, 1710)
        got.append(("later moves stop at the song's end", L[0].words[2].start_ms, 1710))
        for ms, inner in ((80, 80), (0, 0), (-60, 80)):       # three words of two syllables in the song's last 6 ms
            START_REFINER_NET = const(ms, inner)
            L = [Line(display="l", words=[mk("away", 1705 + 2 * k, 1760, [{"text": "a", "start_ms": 1705 + 2 * k, "end_ms": 1730},
                                                                       {"text": "way", "start_ms": 1730, "end_ms": 1760}]) for k in range(3)])]
            refine_starts(L, lp, rms, dic, 0.0, 1710)
            validate_and_repair(L, 1710)                      # raises on a word after the song's end
            starts = [w.start_ms for w in L[0].words]
            got.append((f"words crowded at the song's end stay in order inside it, {ms} ms", starts == sorted(set(starts)) and starts[-1] <= 1710, True))
        START_REFINER_NET = const(80)
        START_REFINER_LOW_MARGIN = False
        L = song()
        refine_starts(L, lp, rms, dic)
        got.append(("low-margin line left when switched off", L[1].words[0].start_ms, 3000))
        START_REFINER_NET = const(-200, 0)
        L = song()
        L[0].words[0].syllables = [{"text": "g", "start_ms": 1000, "end_ms": 1250}, {"text": "o", "start_ms": 1250, "end_ms": 1300}]
        refine_starts(L, lp, rms, dic)
        got.append(("never before the previous word's last syllable", L[0].words[1].start_ms, 1251))
        START_REFINER = False
        L, ref = song(), song()
        remove_start_lag(ref)
        validate_and_repair(ref, 9000)
        note, _ = place_starts(L, "w2vbert", "aligned", lp, rms, dic, 9000)
        got.append(("switch off: the lag table", [w.start_ms for ln in L for w in ln.words], [w.start_ms for ln in ref for w in ln.words]))
        START_REFINER = True
        got.append(("other engines: no start step", place_starts(song(), "mms", "aligned", lp, rms, dic, 9000), (None, [])))
    finally:
        START_REFINER, START_REFINER_NET, START_REFINER_LOW_MARGIN = saved
    failed = [(k, v, want) for k, v, want in got if v != want]
    for k, v, want in failed:
        print(f"refiner self-test FAILED: {k}: {v!r}, expected {want!r}")
    print(f"refiner self-test: {len(got) - len(failed)}/{len(got)}")
    return 1 if failed else 0


# Boundary head (on since version 16: nothing below runs and no file of it is read or fetched while
# BOUNDARY_HEAD is False). A small head on the timing model's own hidden states, which the letters
# are read from and which every run computes and drops: a linear projection of each 20 ms frame to
# a few values inside the model run, and after decoding a window of them around each start, with the
# signals the start refiner reads, gives a distribution over where the start really is, in 5 ms
# steps. It moves the starts the refiner would move, under the same clamps; where the two are more
# than BOUNDARY_MAX_APART_MS apart the refiner's answer stands. Trained on the refiner's maps.
# One file holds it all (boundary_head): the converted model's graph is given its extra output on this
# machine (boundary_graph).
# What a layer holds moves a little with the window and the weights the model runs with, so a head is
# only read on the forms of the model it was accepted for: BOUNDARY_HEADS names them per file, a file may
# name them itself ("forms" in its meta), and where both do both must agree. On any other form there is no
# head and the refiner places the starts (boundary_head).
BOUNDARY_HEAD = True
BOUNDARY_HEAD_FILE = None          # a head file to read instead of the table's (the bench)
MODEL_FILES["w2vbert_bhead"] = ModelFile(
    "w2vbert_bhead", "boundary_head_bh1.npz", 131_236, "b4a1005a991e24d9c88fad6cfcf9ac4ddd38e3bfd239dfc32fd88d0c75975b22",
    f"{MODEL_MIRROR}/w2vbert-bhead/boundary_head_bh1.npz", "", "the full-mix aligner model's boundary head ({size})", True)
BOUNDARY_MAX_APART_MS = 120        # the head may pick a far peak: keeps the share within 200 ms where the refiner has it
BOUNDARY_OUTPUT = "boundary"       # the name of the graph's extra output
BOUNDARY_LAYER = "/net/wav2vec2_bert/encoder/layers.{}/final_layer_norm/LayerNormalization_output_0"
BOUNDARY_FEATS = None              # the features of the last model pass, [frames, k] float32 (compute_emissions)
# The weights the features in hand were made with (load_w2vbert, boundary_features): "fp32", "half",
# "half-download" or "int8". None: nothing ran, CONVERTED_WEIGHTS is meant (the bench says it otherwise).
BOUNDARY_WEIGHTS = None
# {key in MODEL_FILES: (version, the forms of the model it was accepted for, each (weights, window, context in s))}.
# "fp32" is also the published model in PyTorch, "half" both ways of having the half precision weights.
BOUNDARY_HEADS = {
    "w2vbert_bhead": ("bh1", (("fp32", 26.0, 2.0), ("fp32", 18.0, 1.0), ("half", 18.0, 1.0), ("int8", 18.0, 1.0))),
}
_BOUNDARY_LOADED = {}              # {key of BOUNDARY_HEADS or the bench's file: the head, or None when it cannot be used}
_BOUNDARY_REFUSED = set()          # the forms already logged as having no head


def boundary_form(weights: str = None) -> tuple:
    """The form of the timing model a head is accepted for: (weights, window, context) of this run."""
    weights = weights or BOUNDARY_WEIGHTS or converted_in_use()
    return {"half-download": "half"}.get(weights, weights), float(W2VBERT_WINDOW_S), float(W2VBERT_CONTEXT_S)


def boundary_head_key(weights: str = None):
    """The key in BOUNDARY_HEADS of the file accepted for this form of the model, or None."""
    form = boundary_form(weights)
    return next((key for key, (_, forms) in BOUNDARY_HEADS.items() if form in forms), None)


def boundary_weights(converted: bool) -> list:
    """The weights this run's timing model may read, a card's first: the features kept for a song can
    come from either, as its letters can."""
    return ["fp32"] if not converted else [converted_in_use()] + (["int8"] if PROCESSOR_INT8 and not INT8_FAILED else [])


def boundary_head_keys(converted: bool) -> tuple:
    """The head files an install fetches with the timing model's."""
    return tuple(dict.fromkeys(filter(None, map(boundary_head_key, boundary_weights(converted)))))


def boundary_head(weights: str = None, note: bool = True):
    """The weights of the head accepted for this form of the model (boundary_form) as a dict, or None: with
    the switch off, when no head was accepted for it (logged with `note`), or when its file cannot be had or
    read (each logged once; the run then goes on as it would without the switch)."""
    if not BOUNDARY_HEAD:
        return None
    form = boundary_form(weights)
    key = str(BOUNDARY_HEAD_FILE) if BOUNDARY_HEAD_FILE else boundary_head_key(weights)
    if key is not None and key not in _BOUNDARY_LOADED:
        try:
            _BOUNDARY_LOADED[key] = read_boundary_head(BOUNDARY_HEAD_FILE or model_file_path(
                key, prefix="loading the full-mix aligner model: ", progress=False))
        except Exception as exc:
            fallback("the boundary head's file", exc)
            _BOUNDARY_LOADED[key] = None
    head = _BOUNDARY_LOADED.get(key)
    if key is not None and head is None:
        return None
    if head is None or form not in head["forms"]:
        if note and form not in _BOUNDARY_REFUSED:
            _BOUNDARY_REFUSED.add(form)
            fallback("the boundary head's file", LookupError(form))
        return None
    return head


def read_boundary_head(path) -> dict:
    """The head's file: per layer read a projection P [k, 1024] and p [k]; `pad` [k], a
    frame outside the song; the window head's weights; and `meta`, JSON with the layers, the window
    in frames, the tolerance the answer is read with and, in files made since version 15, its "version" and "forms".
    A file the table knows by its sha256 has the table's version, and only the forms both name; one that neither
    the table nor its meta gives a form is accepted for none."""
    import hashlib
    import json

    with np.load(path, allow_pickle=False) as z:
        w = {k: z[k] for k in z.files}
    meta = json.loads(str(w.pop("meta")))
    head = {k: v.astype(np.float32) for k, v in w.items()}
    head["layers"], head["win"], head["tol"] = list(meta["layers"]), tuple(meta["win"]), float(meta["tol"])
    sha = hashlib.sha256(Path(path).read_bytes()).hexdigest()
    row = next((BOUNDARY_HEADS[k] for k in BOUNDARY_HEADS if MODEL_FILES[k].sha256 == sha), None)
    own = None if meta.get("forms") is None else [(w, float(a), float(b)) for w, a, b in meta["forms"]]
    head["version"] = row[0] if row else str(meta.get("version", "own"))
    head["forms"] = tuple(f for f in (row[1] if row else own or ()) if own is None or f in own)
    head["projection"] = [(k, np.ascontiguousarray(head.pop(f"P{i}")), head.pop(f"p{i}")) for i, k in enumerate(head["layers"])]
    head["zero"] = np.concatenate([p for _, _, p in head["projection"]])      # the projection of a frame of zeros
    head["id"] = hashlib.sha256(b"".join(P.tobytes() + p.tobytes() for _, P, p in head["projection"])).hexdigest()[:8]
    if not all(np.isfinite(v).all() for k, v in head.items() if isinstance(v, np.ndarray)):
        raise ValueError(f"{Path(path).name} holds something not a number")
    return head


def boundary_graph(graph: Path, head: dict) -> Path:
    """The converted model's graph with one more output, [1, frames, k]: the head's projections of
    the layers it reads, joined. Written once beside `graph`, whose folder holds the weights file
    both read, under a name that carries the projection. The nodes that give the letters are
    untouched: a serialized ONNX model followed by a second one reads as the two merged, so the
    new nodes, weights and output are only put behind the file's own bytes."""
    data = Path(graph).read_bytes()
    missing = [k for k, _, _ in head["projection"] if BOUNDARY_LAYER.format(k).encode() not in data]
    if missing:
        raise ValueError(f"{Path(graph).name} has no layer {missing}")
    data += boundary_patch(head)
    out = Path(graph).with_name(f"{Path(graph).stem}_{head['version']}_{head['id']}.onnx")

    def written():
        return out.is_file() and out.stat().st_size == len(data) and out.read_bytes() == data

    if not written():
        tmp = out.with_name(f"{out.name}.{os.getpid()}.part")
        try:
            tmp.write_bytes(data)
            os.replace(tmp, out)
        except OSError:
            if not written():                              # else another run wrote it meanwhile and has it open (Windows)
                raise
        finally:
            if tmp.exists():
                tmp.unlink()
    return out


def boundary_patch(head: dict) -> bytes:
    """The bytes boundary_graph adds: a ModelProto that holds only a graph with a MatMul and an Add
    per layer read, a Concat when there are several, their weights and the output. Standard library
    only, like onnx_weight_table. Pure."""
    def varint(n):
        out = b""
        while n > 0x7F:
            out, n = out + bytes([n & 0x7F | 0x80]), n >> 7
        return out + bytes([n])

    def field(number, value):
        if isinstance(value, int):
            return varint(number << 3) + varint(value)
        value = value.encode() if isinstance(value, str) else value
        return varint(number << 3 | 2) + varint(len(value)) + value

    def node(op, name, inputs, output, more=b""):          # GraphProto.node: input 1, output 2, name 3, op_type 4
        return field(1, b"".join(field(1, i) for i in inputs) + field(2, output) + field(3, name) + field(4, op) + more)

    def weight(name, a):                                   # GraphProto.initializer: dims 1, data_type 2, name 8, raw_data 9
        return field(5, b"".join(field(1, int(d)) for d in a.shape) + field(2, ONNX_FLOAT) + field(8, name)
                     + field(9, np.ascontiguousarray(a, dtype="<f4").tobytes()))

    parts, sums = [], []
    for k, P, p in head["projection"]:
        base = f"/{BOUNDARY_OUTPUT}/{k}"
        out = f"{base}/Add_output_0" if len(head["projection"]) > 1 else BOUNDARY_OUTPUT
        parts += [weight(f"{base}/weight", P.T), weight(f"{base}/bias", p),
                  node("MatMul", f"{base}/MatMul", [BOUNDARY_LAYER.format(k), f"{base}/weight"], f"{base}/MatMul_output_0"),
                  node("Add", f"{base}/Add", [f"{base}/MatMul_output_0", f"{base}/bias"], out)]
        sums.append(out)
    if len(sums) > 1:
        axis = field(5, field(1, "axis") + field(3, 2) + field(20, 2))     # attribute: name 1, i 3, type 20 (2: an int)
        parts.append(node("Concat", f"/{BOUNDARY_OUTPUT}/Concat", sums, BOUNDARY_OUTPUT, axis))
    dims = [field(1, field(1, 1)), field(1, field(2, "frames")), field(1, field(1, len(head["zero"])))]
    kind = field(1, field(1, ONNX_FLOAT) + field(2, b"".join(dims)))
    parts.append(field(12, field(1, BOUNDARY_OUTPUT) + field(2, kind)))
    return field(7, b"".join(parts))


def boundary_features(wav, key: str, work: Path, device: str, frames: int, again: bool = True, converted: bool = True):
    """The head's features of this song, [frames, k] float32, or None (the starts are then placed
    without the head); BOUNDARY_WEIGHTS then says which weights made them, so boundary_head() gives their
    head. Kept in the work dir beside the letters, under a name of their own that carries the window, the
    context, the weights and the head's version and projection: from there, else from the model pass this
    run just made (BOUNDARY_FEATS), else, for a song whose letters were kept before the head was there and
    with `again`, from one more model pass, whose letters are dropped, so no word moves by which
    pass made them. key is the letters' own (cache_prefix and the audio's)."""
    global BOUNDARY_WEIGHTS
    if not BOUNDARY_HEAD:
        return None

    def path_of(head, weights):
        return work / (f"boundary_{key}_w{W2VBERT_WINDOW_S:g}_c{W2VBERT_CONTEXT_S:g}_{boundary_form(weights)[0]}_"
                       f"{head['version']}_{head['id']}.npy")

    def usable(a, head):
        return a is not None and a.shape == (frames, len(head["zero"])) and bool(np.isfinite(a).all())

    def one_more_pass(dev):
        model = LETTER_MODEL().to(dev).eval()
        if not getattr(model, "gives_boundary", False):    # opened without the extra output: a pass would give nothing
            return None
        compute_emissions(model, wav, dev, W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S)
        return BOUNDARY_FEATS

    # this run's own model pass says the weights; a run on kept letters looks for features of any it could have made
    if BOUNDARY_WEIGHTS and BOUNDARY_FEATS is None:         # the model ran and no head was accepted for its form: again would give nothing
        again = False
    forms = [BOUNDARY_WEIGHTS] if BOUNDARY_WEIGHTS else boundary_weights(converted)
    if FILES_WHEN_NEEDED and not BOUNDARY_WEIGHTS and not BOUNDARY_HEAD_FILE:        # the model did not run: no file is asked for
        absent = {w: k for w in forms for k in [boundary_head_key(w)] if k is not None and not model_file_present(k, full=True)}
        forms = [w for w in forms if w not in absent]
        if not forms:
            fallback("the boundary head's file", FileNotFoundError(MODEL_FILES[next(iter(absent.values()))].name))
            return None
    accepted = [(w, h) for w in forms for h in [boundary_head(w, note=False)] if h is not None]
    if not accepted:
        if not BOUNDARY_WEIGHTS:
            boundary_head(forms[0])                         # says so
        return None
    for weights, head in accepted:
        path = path_of(head, weights)
        try:
            kept = np.load(path, allow_pickle=False).astype(np.float32)
            if usable(kept, head):
                BOUNDARY_WEIGHTS = weights
                return kept
        except FileNotFoundError:
            pass
        except Exception as exc:
            fallback(f"kept boundary features {path.name}", exc)
    try:
        weights, head = accepted[0]
        feats = BOUNDARY_FEATS
        if not usable(feats, head) and again:
            feats = on_gpu_or_cpu("emissions", device, one_more_pass)
            weights, head = BOUNDARY_WEIGHTS, boundary_head()       # of the pass just made
        if head is None or not usable(feats, head):
            if feats is not None:
                raise ValueError(f"features of shape {feats.shape}, {frames} frames wanted, or not all numbers")
            return None
        path = path_of(head, weights)
        feats = feats.astype(np.float16)                  # what is kept is what this run uses too
        if not np.isfinite(feats).all():
            raise ValueError("features out of half precision's range")
    except Exception as exc:
        fallback("the boundary head's features", exc)
        return None
    tmp = path.with_name(f"{path.name}.{os.getpid()}.tmp")
    try:
        with open(tmp, "wb") as f:
            np.save(f, feats)
        os.replace(tmp, path)
    except Exception as exc:
        fallback("keeping the boundary head's features", exc)
        try:
            tmp.unlink()
        except OSError:
            pass
    return feats.astype(np.float32)


def forget_boundary_pass() -> None:
    """Before a stage that may read kept letters: no model pass has made this run's features yet, whatever an
    attempt that failed opened. Without it a run whose 8 bit weights failed, and that then found its letters
    kept, looked for the 8 bit weights' features and went on without the head."""
    global BOUNDARY_FEATS, BOUNDARY_WEIGHTS
    BOUNDARY_FEATS = BOUNDARY_WEIGHTS = None


def gelu(x):
    """x times the normal distribution function, float32: erf by Abramowitz and Stegun 7.1.26, within
    1.5e-7 of it (numpy has none). Pure."""
    z = np.abs(x) * np.float32(0.7071067811865476)
    t = 1.0 / (1.0 + np.float32(0.3275911) * z)
    tail = t * (np.float32(0.254829592) + t * (np.float32(-0.284496736) + t * (np.float32(1.421413741)
                + t * (np.float32(-1.453152027) + t * np.float32(1.061405429))))) * np.exp(-z * z)
    return x * np.where(x >= 0, 1.0 - 0.5 * tail, 0.5 * tail).astype(np.float32)


def boundary_shift(head, bfeat, chans, lp, frames, columns, facts, with_mass=False):
    """The head's shift in whole ms for each start: the time, relative to its raw frame, with the
    most of the head's distribution within `tol` ms of it. chans is sr_channels' answer; frames,
    columns and facts are refine_items'. A frame outside the song reads as silence. `with_mass`: also how
    much of the distribution that is. Pure."""
    a, b = head["win"]
    n = min(chans.shape[0], bfeat.shape[0])
    frames, columns = np.asarray(frames, dtype=np.int64), np.asarray(columns, dtype=np.int64)
    facts = np.asarray(facts, dtype=np.float32).reshape(len(frames), -1)
    mid = a * SR_FRAME_MS + 5.0 * (np.arange(4 * (b - a + 1)) + 0.5)          # the bins' middles, ms from the raw frame
    grid = np.arange(mid[0], mid[-1], 2.5)
    near = np.clip((head["tol"] + 2.5 - np.abs(grid[:, None] - mid[None])) / 5.0, 0.0, 1.0)
    silence = np.array([np.log(1e-5) / 5.0, np.log(1e-3) / 3.0, 0.0], np.float32)
    out, held = [], []
    for i in range(0, len(frames), 1024):
        idx = frames[i:i + 1024, None] + np.arange(a, b + 1)[None]
        inside = ((idx >= 0) & (idx < n))[:, :, None]
        safe, col, f = np.clip(idx, 0, n - 1), columns[i:i + 1024], facts[i:i + 1024]
        own = np.clip(lp[safe, np.maximum(col, 0)[:, None]], -10.0, 0.0) / 5.0
        own = np.where(inside[:, :, 0] & (col[:, None] >= 0), own, -2.0)[:, :, None].astype(np.float32)
        x = np.concatenate([np.where(inside, bfeat[safe], head["pad"]), np.where(inside, chans[safe], silence), own], axis=2)
        u = gelu(x @ head["A"].T + head["a"] + (f @ head["E"].T)[:, None])
        u = np.pad(u, ((0, 0), (1, 1), (0, 0)))
        u = gelu(sum(u[:, j:u.shape[1] - 2 + j] @ head["C"][:, :, j].T for j in range(3)) + head["c"])
        logits = (u @ head["O"].T + head["o"]).reshape(len(f), -1) + head["B"][np.argmax(f[:, :len(SR_CLASSES)], axis=1)]
        p = np.exp(logits - logits.max(axis=1, keepdims=True), dtype=np.float64)
        p /= p.sum(axis=1, keepdims=True)
        share = p @ near.T
        out.append(np.rint(grid[np.argmax(share, axis=1)]))
        held.append(share.max(axis=1))
    shift = np.concatenate(out).astype(np.int64)
    return (shift, np.concatenate(held)) if with_mass else shift


def self_test_boundary() -> int:
    """Pins the boundary head: the window and its edges, the read of the answer, when the refiner's
    answer stands, later moves, what happens without features, and the kept features file."""
    global BOUNDARY_HEAD, BOUNDARY_HEAD_FILE, BOUNDARY_FEATS, BOUNDARY_WEIGHTS, BOUNDARY_HEADS, LETTER_MODEL, START_REFINER, \
        START_REFINER_NET, W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S, PROCESSOR_INT8, INT8_FAILED, CONVERTED_WEIGHTS, fallback
    if np is None:
        print("boundary self-test: skipped, numpy is not installed")
        return 0
    import base64
    import hashlib
    import math
    import tempfile

    got = []
    x = np.linspace(-5, 5, 41, dtype=np.float32)
    want = np.array([v * 0.5 * (1.0 + math.erf(v / math.sqrt(2.0))) for v in x])
    got.append(("gelu", bool(np.abs(gelu(x) - want).max() < 1e-5), True))

    def head_of(slope):
        """A head whose answer rises with the one feature it reads (slope), at the frame's third phase."""
        k = len(SR_CLASSES)
        h = {"win": (-12, 6), "tol": 30.0, "layers": [23], "id": "test", "pad": np.zeros(1, np.float32), "zero": np.zeros(1, np.float32),
             "projection": [(23, np.zeros((1, 1024), np.float32), np.zeros(1, np.float32))],
             "A": np.zeros((2, 5), np.float32), "a": np.zeros(2, np.float32), "E": np.zeros((2, 11), np.float32),
             "C": np.zeros((2, 2, 3), np.float32), "c": np.zeros(2, np.float32), "O": np.zeros((4, 2), np.float32),
             "o": np.zeros(4, np.float32), "B": np.zeros((k, 76), np.float32)}
        h["A"][0, 0] = 1.0
        h["C"][0, 0, 1] = 1.0
        h["O"][2, 0] = slope
        return h

    lp = np.full((60, 29), np.log(0.5), dtype=np.float32)
    lp[:, 1:] = -20.0
    rms = np.full(60, 0.1, np.float32)
    chans = sr_channels(lp, rms)
    fact = sr_facts(0, True, None, 3, False)
    feats = np.zeros((60, 1), np.float32)
    feats[27, 0] = 5.0
    # frame 27 is 3 frames before the raw frame 30; its third phase lies 12.5 ms in: -47.5 ms. The first
    # candidate that holds the whole peak lies 27.5 ms before it (the tolerance, softened by half a bin).
    got.append(("the read of a lone peak", boundary_shift(head_of(20.0), feats, chans, lp, [30], [1], [fact]).tolist(), [-75]))
    got.append(("windows past the song's ends", boundary_shift(head_of(20.0), feats, chans, lp, [2, 59], [1, -1], [fact] * 2).shape, (2,)))
    try:
        import json
        with tempfile.TemporaryDirectory() as d:
            h = head_of(20.0)
            k = h["projection"][0]

            def write(name, **more):
                np.savez(Path(d) / name, P0=k[1], p0=k[2], meta=json.dumps({"layers": [23], "win": [-12, 6], "tol": 30.0, **more}),
                         **{n: h[n] for n in ("pad", "A", "a", "E", "C", "c", "O", "o", "B")})
                return str(Path(d) / name)
            write("h.npz", forms=[["fp32", 26, 2], ["int8", 26, 2]], version="t1")
            saved = (BOUNDARY_HEAD, BOUNDARY_HEAD_FILE, BOUNDARY_FEATS, START_REFINER, START_REFINER_NET, BOUNDARY_WEIGHTS, BOUNDARY_HEADS,
                     W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S, PROCESSOR_INT8, INT8_FAILED, CONVERTED_WEIGHTS, fallback)
            try:
                W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S, PROCESSOR_INT8, INT8_FAILED, CONVERTED_WEIGHTS = 26.0, 2.0, False, False, "fp32"
                BOUNDARY_WEIGHTS = None
                BOUNDARY_HEAD, BOUNDARY_HEAD_FILE = False, str(Path(d) / "h.npz")
                got.append(("off: no head", boundary_head(), None))
                BOUNDARY_HEAD = True
                read = boundary_head()
                got.append(("the file read back", (read["win"], read["tol"], len(read["id"])), ((-12, 6), 30.0, 8)))
                graph = Path(d) / "w2vbert.onnx"
                graph.write_bytes(b"\x08\x08" + BOUNDARY_LAYER.format(23).encode())
                made = boundary_graph(graph, read)
                got.append(("the graph keeps its own bytes in front", made.read_bytes().startswith(graph.read_bytes()), True))
                BOUNDARY_FEATS = feats
                first = boundary_features(None, "wo0", Path(d), "cpu", 60)
                BOUNDARY_FEATS = None
                got.append(("features kept and read back", bool(np.array_equal(first, boundary_features(None, "wo0", Path(d), "cpu", 60))), True))
                plain = type("Plain", (), {"to": lambda self, dev: self, "eval": lambda self: self})     # no extra output
                before, passes = (LETTER_MODEL, compute_emissions), []
                try:
                    LETTER_MODEL, globals()["compute_emissions"] = plain, lambda *a, **k: passes.append(1)
                    got.append(("a model without the output is not run again",
                                (boundary_features(None, "wo1", Path(d), "cpu", 60), len(passes)), (None, 0)))
                finally:
                    LETTER_MODEL, globals()["compute_emissions"] = before
                got.append(("features of another length are not used", boundary_features(None, "wo0", Path(d), "cpu", 61, again=False), None))

                # a head is read on the forms of the model it was accepted for and on no other
                notes = []
                fallback = lambda where, exc: notes.append(str(exc))

                def reads(weights, window, context, file="h.npz"):
                    global W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S, BOUNDARY_HEAD_FILE
                    BOUNDARY_HEAD_FILE, W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S = file and str(Path(d) / file), window, context
                    try:
                        found = boundary_head(weights)
                        return found and found["version"]
                    finally:
                        BOUNDARY_HEAD_FILE, W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S = str(Path(d) / "h.npz"), 26.0, 2.0
                write("none.npz")
                got.append(("forms: its own weights and window only",
                            [reads(*f) for f in (("fp32", 26.0, 2.0), ("int8", 26.0, 2.0), ("half", 26.0, 2.0), ("fp32", 18.0, 1.0), ("fp32", 26.0, 1.0))],
                            ["t1", "t1", None, None, None]))
                got.append(("forms: a refusal is noted once", (reads("half", 26.0, 2.0), len(notes)), (None, 3)))
                got.append(("forms: a file that names none is refused", reads("fp32", 26.0, 2.0, "none.npz"), None))
                shipped_rows = BOUNDARY_HEADS
                try:
                    for key, name, forms in (("_a", "h.npz", (("fp32", 26.0, 2.0),)), ("_b", "none.npz", (("half", 18.0, 1.0),))):
                        data = (Path(d) / name).read_bytes()
                        MODEL_FILES[key] = ModelFile(key, name, len(data), hashlib.sha256(data).hexdigest(), "", "", "a test file", True)
                        BOUNDARY_HEADS = {**(BOUNDARY_HEADS if key != "_a" else {}), key: (key, forms)}
                        _BOUNDARY_LOADED.clear()
                    got.append(("forms: the table picks the file by the form, half precision either way",
                                [(w, boundary_head_key(w)) for w in ("fp32", "half", "int8")], [("fp32", "_a"), ("half", None), ("int8", None)]))
                    W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S = 18.0, 1.0
                    got.append(("... at the other window", [boundary_head_key(w) for w in ("fp32", "half", "half-download")], [None, "_b", "_b"]))
                    W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S = 26.0, 2.0
                    got.append(("forms: table and file must both name it", [reads("fp32", 26.0, 2.0), reads("int8", 26.0, 2.0)], ["_a", None]))
                    got.append(("forms: a file the table knows takes the table's", reads("half", 18.0, 1.0, "none.npz"), "_b"))
                finally:
                    BOUNDARY_HEADS = shipped_rows
                    for key in ("_a", "_b"):
                        MODEL_FILES.pop(key, None)
                    _BOUNDARY_LOADED.clear()
                W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S, BOUNDARY_FEATS = 18.0, 1.0, feats
                got.append(("a window without a head: no features, kept or fresh", boundary_features(None, "wo0", Path(d), "cpu", 60), None))
                W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S = 26.0, 2.0
                PROCESSOR_INT8, BOUNDARY_WEIGHTS = True, "int8"
                boundary_features(None, "wo2", Path(d), "cpu", 60)
                BOUNDARY_FEATS, BOUNDARY_WEIGHTS = None, None
                found = boundary_features(None, "wo2", Path(d), "cpu", 60, again=False)
                got.append(("kept features say which weights made them", (found is not None, BOUNDARY_WEIGHTS,
                            [p.name.split("_")[4] for p in Path(d).glob("boundary_wo2_*")]), (True, "int8", ["int8"])))
                # the 8 bit weights opened and failed, and the other weights' letters are kept: their features are found
                BOUNDARY_FEATS, BOUNDARY_WEIGHTS = feats, "fp32"
                boundary_features(None, "wo3", Path(d), "cpu", 60)
                BOUNDARY_FEATS, BOUNDARY_WEIGHTS, INT8_FAILED = None, "int8", True
                stale = boundary_features(None, "wo3", Path(d), "cpu", 60)
                BOUNDARY_WEIGHTS = "int8"
                forget_boundary_pass()
                found = boundary_features(None, "wo3", Path(d), "cpu", 60)
                got.append(("kept features are found after an attempt that failed", (stale, found is not None, BOUNDARY_WEIGHTS), (None, True, "fp32")))
                PROCESSOR_INT8, INT8_FAILED, BOUNDARY_WEIGHTS = False, False, None

                def song(start):
                    return [Line(display="l", words=[Word(display="go", norm="go", start_ms=start, end_ms=start + 300, prob=0.5,
                                                          syllables=[{"text": "go", "start_ms": start, "end_ms": start + 300}])])]
                vals = [0.0] * 39 + [1.0] * 39 + [0.0] * 39 + [0.0] + [0.0] + [0.0]        # a refiner that moves nothing
                START_REFINER_NET = "39,1;" + base64.b64encode(np.array(vals, dtype="<f2").tobytes()).decode("ascii")
                START_REFINER = True
                dic = {"g": 1, "o": 2}

                def placed(start, features):
                    L = song(start)
                    place_starts(L, "w2vbert", "aligned", lp, rms, dic, 1200, 0.0, features)
                    return L[0].words[0].start_ms
                got.append(("an earlier move", placed(600, feats), 525))
                got.append(("a later move", placed(480, feats), 525))
                got.append(("too far from the refiner: its answer", placed(720, feats), 720))
                got.append(("no features: the refiner", placed(600, None), 600))
                BOUNDARY_HEAD = False
                got.append(("off: features change nothing", placed(600, feats), 600))
            finally:
                (BOUNDARY_HEAD, BOUNDARY_HEAD_FILE, BOUNDARY_FEATS, START_REFINER, START_REFINER_NET, BOUNDARY_WEIGHTS, BOUNDARY_HEADS,
                 W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S, PROCESSOR_INT8, INT8_FAILED, CONVERTED_WEIGHTS, fallback) = saved
                _BOUNDARY_LOADED.clear()
                _BOUNDARY_REFUSED.clear()
    except Exception as exc:
        got.append(("no exception", f"{type(exc).__name__}: {exc}", ""))
    failed = [(k, v, want) for k, v, want in got if v != want]
    for k, v, want in failed:
        print(f"boundary self-test FAILED: {k}: {v!r}, expected {want!r}")
    print(f"boundary self-test: {len(got) - len(failed)}/{len(got)}")
    return 1 if failed else 0


# Syllable fill (off by default: nothing below runs while SYLLABLE_FILL is False). The cuts of syllabify_token come from
# spelling, and its dictionary never leaves one letter alone at a word's start or two at its end, so "nobody"
# comes out as no|body and "going" in one piece. With the switch on, the places where a syllable of the
# aligner's cut could be cut once more (fill_places) are put to the boundary head: a small network weighs
# what it hears there, the letters' own timing inside the word and the spelling, and a place it finds likely enough
# becomes a syllable start at the time the head gives. This happens after every start is placed, so no word start and
# no start of a syllable the aligner had already cut moves. It needs the boundary head's features; words cut by
# hand (hyphens) or by the rules of a named language (language_syllables) are left alone. Fitted on ranked maps
# whose timings owe nothing to any aligner. Meant for the cuts of SYLLABLE_CUTS "off": after the dictionary's cuts
# few places are left, and of the starts added there only 6 in 10 meet one of the mapper's.
SYLLABLE_FILL = False
SYLLABLE_FILL_VERSION = "sf1"
SYLLABLE_FILL_MIN = 0.3            # the network's answer from which a place becomes a start
SYLLABLE_FILL_ROOM_MS = 30         # a start this close to the start before or after it is not added
SYLLABLE_FILL_NET = (              # the weights in sr_unpack's text form
    "58,16;"
    "5y8COdQzIh7/IukfziktI8EScRx3FyIiIh4uL58iTx4QH2YSAAAAAAAAAAAmNBE03zGIHIMwCzFECBo7oCk4Lx0qjTdzNys6zjpV"
    "NrQ4ZTZtM50vAzyiNxM+/jnPOGE0SjnBtWgoXi28LT85oTMHwe67lihDNb434TbwLG4vmi2pMoUvZio1LGYq9i7wLA01Oy8CLUwt"
    "ZipmKmYqZipmKgM39zYxNkAskjXUNWYqDTWQMhA10zItMo4xuja1NZQ24Dc+ONE0OjL7OwE5eTwdPN8w4zgiNjk2azA1MP0u+jhN"
    "Nxg6UDvzMf+mF6xqr3C3ty85tzOwbrfzsccuk7KAKB+lDaxzNVCyFStILMI0eDewrOw00jSgMPiuhbMxrGKxoKeXJzG29S2Cp/uy"
    "i6/rtPosqiKCtoUueS4yL0MxUi1lllQoRrT8KCaxz6fJrS2yD6UttIqu+K4/s+SuBK5mscyvz61bMYO3pTCdKQMviqkaMXud667Y"
    "LT6sphXELwEvl6VorQawviqaLAizR7C5I3StJ7UosJK0IrVFrUguXywiKfQwNa7XtSmqaS8ssCUwcDCbL2ctdh3noEguLzI1rR8o"
    "PapbNm0utanUskAxu7KYsUe1h7GRrpgwj7UJJb4phSgDuPCuzyHxsrGxUK2RsfCtXLD1sAq0na8TrJmxNK6EtDywK60KuEmu+qOA"
    "Lw+wtiYdso6t1yT/sJmot6uGoWEn0bLdrPml4ytisiixla89ql+z/qbtsYOxHadGoY602yzWlI+l+baQNmEyBzPOLKknGa5SLCUy"
    "JrHdrQi1s7RkNAisrDAPuHyhqaz+rTKwBy1SKfisNaqoqP0kazDFLUkjvy+ArBUoOKmWuDe38bVSt7YrUbdlMag0YCyNroyyQqQa"
    "OOCybqYrMq6uhLN4r8MxLKTZHJovgaqhJhgkDjBxMQK0RbGNLr+sxLExsp2yHLHZsy0o1rVDpu4iV7ElMBonxS0brrokzzJEK4iw"
    "ezScrNGusjC6KxOyyqqVrKiwdDGgKpuqzqilLaI2MSumNTazrzHrNfcevrCyNg6vWLG6rOOuPK7ruKupqCL8KeapZ6ifJrMqJijj"
    "ql6o7CtoIRUslihNKQcfSKdGq+Ge+BlsIDageKukq10oaSONK7MrLKRaKMWiyCsTJicecBflqeoq26q1qfyh0Z6sow6r/KevGjAp"
    "tR6rqPIqO6nFnZqo5KQooWihN6pvKg2oT6b7JYkkVak5pnArc6D2q5yti6ytqVOSnqz+M60sei98Lq8qcqsvMN2w1a9uJLksdy1z"
    "ruQtAq1/sVw1Gi0pNXYsmTW5txa18DT5qg6zUC6Vp3oxTrYjNHguyrVaqyC3+bAZsA8sFjGGNYytgjAatr2w4Y+uHeiwlrKlIWSx"
    "Viuls/qztJv3owMkVq/OqsSyazUjNVMz8DGRMJUsCrZntC4yoDHEshgMsDELs5QvvDAWrciwpTGJrVclgLP9MHc0l6zRrdk0qSpR"
    "upIshayBrM2wPK1MOD+mi640sO+mg62nNIQ0vqiUIdk0rasKtLOqRLDLNGywfjgAKnKy1SqypSCpRS6Mr/Q48zQrsnu24auerV+1"
    "9qVhNTi0cp9dLrkrw6xUuHqeurSXs9Cm0CjFvFq0erRFuh+1E7Ioq7W1IyrMMy8086wLL7Gr2CvqpwIzLKnENbC4IDAgNJwnjLid"
    "KwMxLi7ysXAy7LOXq/qrhqXMLOuvqraSNVW0sZWAMAIyADPUM4mqkhSYtb6rF7UzuNqrFjGetJqnJa4XtqW1g7WKNtktJDEYpJOv"
    "lhjEuDg2KSz1LlErUy9GOkqt6jhVOJg2eZ/TtUCv8ahbtWAvBDW1Mls2jxqhMkg0XbDXqG2x/yUuMm8qXjHqtX0xYTSVu9GuLbik"
    "KT+zrLYkMYCtrLNetX+tkTTmsGOgkSlvNBIyBjK5rtMpF7ZhL+EpXaxksaGqQLcnsKKzCbUHMnMicK20N+0lm6rqtK6vlzQ4nJq8"
    "qwzqI020TbdeKQaunbwPrI+vbKwksCa5YadovOu03LhEqZOpdL/SuOStNL/zutS8brl1uGguBbx8MPG7S7tWupCtgq43vOC5UyzG"
    "u1GrCTDWpnWu1LRfMIovBa2hL2kxe7UrLqesZ7AUt+AmfzQbrrsto7GPrX6xq7LrJ8a0JLIBr1G2pjJeswu1pqCvL24xKDTIqmwt"
    "katwqPc1JC2bs0UwAC5ErGC2NrXQKQocbysXrS6s7aGspJEvk5+ZMV2mXbVaMLazNLVgtyqxBThXsruuvK8mNzGrdbjANNmx9bPh"
    "Ois5zqYZM6i0gjN+tL04SjpbNRSwkDbQNG+ffjKLtrqvirH6vBi4IC7is6Kwda/prZ6wmjhUNWK1Iyw2K8snjTIaK2szyTHtKqA0"
    "Rzalt82xWa0MO5I4qLcXMccreKgDOJEuJzXGMDgsvzhFtJOINLAWJKYsey4Jo0USNCZqMlyubTQSMM81aTDWo+0y9CpRqbEuvysb"
    "McYqd7DGMUmn6DWCsOCcmTI3Mj6uSrbMrjm1WSzYNfqrLDCqt8+s0ypZsq2zEDGkNyas7KzGpgu9fyzit3G0e6wCuIiqabJptZIg"
    "qTRGMGe0ciQeLKAs0jTlNZSxTrUvshm3Waw9uOC0pzRSJz0qGLZYs7gpYbYNKDGkeqG2NvewfTEHuG+xYbQpNUE4cLlesFmznLY/"
    "sfww1a3hrluufjIis/kyjq6JNJgykTPrkDa2LjQeNVMnkqz9J7kjbq3GtLkxzK/Ytdqtl5uNuhwlJKfXrm6d9jHzLOcwXR2vuh40"
    "b6TaMhkyNLMCswO45K3Mpia8DzlDtUq1AbXVtg81AbaftXS2BrixuOczETQJtZ61qTXWtagj"
)
# ---- syllable fill core: begin ----
FILL_KINDS = ("runs", "silent", "pair", "n't")
FILL_PAIRS = ("oi", "ia", "ie", "io", "iu", "ui", "ua", "ue", "eo", "ea", "ei", "eu", "oe", "uo", "ye", "ya", "yi", "yo")
FILL_ONSETS = frozenset(("th", "ch", "sh", "ph", "wh") + tuple(c + "r" for c in "bcdfgkpt") + tuple(c + "l" for c in "bcdfgkpt"))


def fill_places(norm, starts) -> list:
    """Where the syllables of a word (its letters, and the offsets its syllables start at) could be cut once
    more: [(offset, kind)]. "runs": between two runs of vowels, a single consonant going to the second syllable, a
    cluster split before its last letter, or before its last two where they are said together (FILL_ONSETS); "silent": the same where
    syllable_count takes the later vowel for a silent one; "pair": between two vowels that can be two syllables
    (go|ing, ru|in, not qu|een); "n't": before that n, and nowhere else in that syllable. Pure."""
    out = set()
    for a, b in zip(starts, list(starts[1:]) + [len(norm)]):
        part = norm[a:b]
        if part.endswith("n't") and len(part) > 4 and part[-4] not in VOWELS:
            out.add((b - 3, "n't"))
            continue
        groups, count = vowel_groups(part), syllable_count(part)
        for k in range(1, len(groups)):
            end, nxt = groups[k - 1][1], groups[k][0]
            c = nxt if nxt <= end else end if nxt - end == 1 else nxt - 1
            if nxt - 2 >= end and part[nxt - 2:nxt] in FILL_ONSETS:
                c = nxt - 2
            if part[c:c + 1] == "'" and c + 1 < nxt:
                c += 1
            if 0 < c < len(part):
                out.add((a + c, "runs" if k < count else "silent"))
        out.update((a + i + 1, "pair") for u, v in groups for i in range(u, v - 1)
                   if part[i:i + 2] in FILL_PAIRS and part[max(0, i - 1):i + 1] != "qu")
    return sorted(out)


def fill_facts(norm, starts, c, kind, letters, start_ms, end_ms, next_ms, weak, shift, mass, own, energy, column) -> list:
    """The network's inputs for one place: first what the spelling says, then what the audio does. letters: (first
    frame, probability) per letter; start_ms, end_ms, next_ms: the word's raw span and the next word's start;
    weak: the line was read weakly; shift, mass: the head's answer for this place and its share; own: log probabilities [frames, 29], column:
    the letter's; energy: sr_channels' second signal. Pure."""
    size = len(norm)
    a = max(s for s in starts if s < c)
    b = min([s for s in starts if s > c] + [size])
    before = norm[c - 1]
    x = [float(kind == k) for k in FILL_KINDS] + [float(kind == "pair" and norm[c - 1:c + 1] == p) for p in FILL_PAIRS]
    sound = first_sound(norm[c:b])
    x += [float(sound == k) for k in SR_CLASSES]
    x += [float(before in VOWELS), float(before in "lrwmn"), float(c - a == 1), float(b - c == 1), (c - a) / 5, (b - c) / 5,
          float(a == 0), float(b == size), len(starts) / 4, float(norm[c:b].endswith("e"))]

    def span(ms):
        return min(max(ms, 0.0), 2000.0) / 500.0
    at = letters[c][0]
    t, t0, t1 = SR_FRAME_MS * at, SR_FRAME_MS * letters[a][0], SR_FRAME_MS * letters[b][0] if b < size else next_ms
    heard = own[max(0, at - 1):at + 2, max(column, 0)].max()
    here, since = energy[min(len(energy) - 1, at)], energy[letters[a][0]:at + 1]
    return x + [span(t - start_ms), span(t - t0), span(t - SR_FRAME_MS * letters[c - 1][0]), span(t1 - t), span(end_ms - t), span(next_ms - start_ms),
                span(next_ms - end_ms), float(mass), shift / 100.0, 2.0 * float(letters[c][1]), max(-10.0, float(heard)) / 5.0, float(here), float(here - since.min()),
                float(since.max() - here), size / 10.0, span(SR_FRAME_MS * (letters[-1][0] - at)), float(np.log(1e-4 + max(0.0, t - t0) / 1000.0)),
                float(np.log(1e-2 + max(0.0, t1 - t) / 1000.0)), float(weak)]
# ---- syllable fill core: end ----


def fill_rows(lines, log_probs, rms, dictionary, offset_ms, bfeat, head) -> list:
    """[(word, offset, the start in ms the head gives it, the network's inputs)] for every place of every
    word the start step may move. Reads the lines as assemble left them, before any start moves."""
    lp = np.asarray(log_probs.numpy() if hasattr(log_probs, "numpy") else log_probs, dtype=np.float32)
    timed = [(ln, w) for ln in lines for w in ln.words if not w.untimed]
    found = []
    for i, (ln, w) in enumerate(timed):
        letters = w.letters
        if w.authored or not letters or len(letters) != len(w.norm) or (ln.estimated and not (START_REFINER_LOW_MARGIN and decoded_line(ln))):
            continue
        if any(language_syllables(tok) is not None for tok in w.tokens):
            continue
        starts = [0]
        for s in w.syllables[:-1]:
            starts.append(starts[-1] + len(s["text"]))
        next_ms = timed[i + 1][1].start_ms - offset_ms if i + 1 < len(timed) else w.end_ms - offset_ms + 1000.0
        for c, kind in fill_places(w.norm, starts):
            text = w.norm[c:min([s for s in starts if s > c] + [len(w.norm)])]
            gap = SR_FRAME_MS * (letters[c][0] - letters[max(s for s in starts if s < c)][0])
            found.append((ln, w, starts, c, kind, next_ms, letters[c][0], dictionary.get(text[0], -1),
                          sr_facts(SR_CLASSES.index(first_sound(text)), False, gap, len(text), True)))
    if not found:
        return []
    chans = sr_channels(lp, rms)
    frames, columns, facts = ([f[k] for f in found] for k in (6, 7, 8))
    shift = sr_predict(sr_unpack(START_REFINER_NET), sr_inputs(chans, lp, frames, columns, facts))
    finer, mass = boundary_shift(head, bfeat, chans, lp, frames, columns, facts, with_mass=True)
    shift = np.where(np.abs(finer - shift) <= BOUNDARY_MAX_APART_MS, finer, shift)
    return [(w, c, int(SR_FRAME_MS * frame + offset_ms) + int(s),
             fill_facts(w.norm, starts, c, kind, w.letters, w.start_ms - offset_ms, w.end_ms - offset_ms, next_ms, ln.estimated, int(s), m, lp, chans[:, 1], column))
            for (ln, w, starts, c, kind, next_ms, frame, column, _), s, m in zip(found, shift, mass)]


def fill_chosen(rows) -> list:
    """[(word, offset, start in ms)] of the rows the network finds likely enough."""
    if not rows or not SYLLABLE_FILL_NET:
        return []
    net = sr_unpack(SYLLABLE_FILL_NET)
    h = (np.asarray([r[3] for r in rows], dtype=np.float64) - net["mu"]) / net["sd"]
    for k, (w, b) in enumerate(net["layers"]):
        h = (np.maximum(h, 0.0) if k else h) @ w + b
    return [r[:3] for r, v in zip(rows, h[:, 0]) if v >= np.log(SYLLABLE_FILL_MIN / (1.0 - SYLLABLE_FILL_MIN))]


def fill_syllables(chosen) -> int:
    """Cut the chosen places: the syllable that holds the offset ends where the new one starts. A start that is not at least
    SYLLABLE_FILL_ROOM_MS after the start before it and before the next one (or the word's end) is not added. Returns how
    many were. No other time changes."""
    added = 0
    for w, c, start in chosen:
        at = 0
        for k, s in enumerate(w.syllables):
            if at < c < at + len(s["text"]):
                end = w.syllables[k + 1]["start_ms"] if k + 1 < len(w.syllables) else w.end_ms
                if s["start_ms"] + SYLLABLE_FILL_ROOM_MS <= start <= end - SYLLABLE_FILL_ROOM_MS:
                    w.syllables[k:k + 1] = [{**s, "text": s["text"][:c - at], "end_ms": start}, {**s, "text": s["text"][c - at:], "start_ms": start}]
                    added += 1
                break
            at += len(s["text"])
    return added


def self_test_fill() -> int:
    """Pins the syllable fill: where a word can be cut once more, what is left alone, what an added start changes and what it
    does not, the switch, and the shipped weights on fixed inputs."""
    global SYLLABLE_FILL, SYLLABLE_FILL_NET, START_REFINER_NET, JA_SYLLABLES
    if np is None:
        print("fill self-test: skipped, numpy is not installed")
        return 0
    import base64

    got = []
    for word, starts, want in (
            ("nobody", [0, 2], ["nobo|dy"]), ("going", [0], ["go|ing"]), ("queen", [0], []), ("shouldn't", [0], ["should|n't"]), ("don't", [0], []),
            ("struggled", [0], ["strug|gled"]), ("mythology", [0, 7], ["my|thology", "mytho|logy"]), ("abracadabra", [0, 4], ["a|bracadabra", "abraca|dabra", "abracada|bra"]),
            ("maybe", [0], ["may|be"]), ("love", [0], ["lo|ve"]), ("the", [0], []), ("nevermore", [0, 3, 5], ["nevermo|re"])):
        got.append((f"places in {word}", [f"{word[:c]}|{word[c:]}" for c, _ in fill_places(word, starts)], want))

    def flat(answer):
        """A network of the fill's 58 inputs that says `answer` (its logit) to everything."""
        return "58,1;" + base64.b64encode(np.array([0.0] * 58 + [1.0] * 58 + [0.0] * 58 + [0.0] + [0.0] + [answer], dtype="<f2").tobytes()).decode("ascii")
    still = "39,1;" + base64.b64encode(np.array([0.0] * 39 + [1.0] * 39 + [0.0] * 39 + [0.0, 0.0, 0.0], dtype="<f2").tobytes()).decode("ascii")
    k = len(SR_CLASSES)
    head = {"win": (-12, 6), "tol": 30.0, "pad": np.zeros(1, np.float32), "A": np.zeros((2, 5), np.float32), "a": np.zeros(2, np.float32),
            "E": np.zeros((2, 11), np.float32), "C": np.zeros((2, 2, 3), np.float32), "c": np.zeros(2, np.float32), "O": np.zeros((4, 2), np.float32),
            "o": np.zeros(4, np.float32), "B": np.zeros((k, 76), np.float32)}
    head["B"][:, 48] = 20.0                                # a head that finds every start 2.5 ms after its raw frame; read within 30 ms: 25 ms before
    lp = np.full((200, 29), np.log(0.5), dtype=np.float32)
    lp[:, 1:] = -20.0
    rms, feats = np.full(200, 0.1, np.float32), np.zeros((200, 1), np.float32)
    dic = {c: i + 1 for i, c in enumerate("abcdefghijklmnopqrstuvwxyz'")}

    def word(text, cuts, frames, start, end, **more):
        parts = [text[a:b] for a, b in zip(cuts, cuts[1:] + [len(text)])]
        at = [20 * frames[c] for c in cuts] + [end]
        return Word(display=text, norm=text, tokens=[text], start_ms=start, end_ms=end, prob=0.5, letters=[(f, 0.5) for f in frames],
                    syllables=[{"text": p, "start_ms": a, "end_ms": b} for p, a, b in zip(parts, at, at[1:])], **more)

    def song(**more):
        return [Line(display="l", words=[word("going", [0], [20, 22, 40, 41, 42], 400, 1000, **more), word("nobody", [0, 2], [60, 62, 70, 72, 90, 91], 1200, 2000)])]

    def heard(L):
        return [(s["text"], s["start_ms"], s["end_ms"]) for w in L[0].words for s in w.syllables]
    saved = (SYLLABLE_FILL, SYLLABLE_FILL_NET, START_REFINER_NET, JA_SYLLABLES, TEXT_LANG, globals()["boundary_head"])
    try:
        START_REFINER_NET = still
        globals()["boundary_head"] = lambda *a, **b: head

        def placed(on, net, **more):
            global SYLLABLE_FILL, SYLLABLE_FILL_NET
            SYLLABLE_FILL, SYLLABLE_FILL_NET = on, net
            L = song(**more)
            place_starts(L, "w2vbert", "aligned", lp, rms, dic, 4000, 0.0, feats)
            return L
        off, no, yes = placed(False, flat(9.0)), placed(True, flat(-9.0)), placed(True, flat(9.0))
        got.append(("off: the aligner's own cuts", [s[0] for s in heard(off)], ["going", "no", "body"]))
        got.append(("on, nothing found: the same lines", heard(no) == heard(off), True))
        got.append(("on: the places are cut", [s[0] for s in heard(yes)], ["go", "ing", "no", "bo", "dy"]))
        got.append(("no start that was there moves", set(s[1] for s in heard(off)) <= set(s[1] for s in heard(yes))
                    and [(w.start_ms, w.end_ms) for w in off[0].words] == [(w.start_ms, w.end_ms) for w in yes[0].words], True))
        got.append(("every syllable ends where the next begins", all(a["end_ms"] == b["start_ms"] for w in yes[0].words for a, b in zip(w.syllables, w.syllables[1:])), True))
        got.append(("a word cut by hand is left alone", [s[0] for s in heard(placed(True, flat(9.0), authored=True))], ["going", "no", "bo", "dy"]))
        JA_SYLLABLES = "long"
        set_text_language("japanese")
        L = [Line(display="l", words=[word("kokoro", [0, 2, 4], [20, 22, 40, 41, 60, 61], 400, 1400), word("moia", [0, 2], [80, 81, 90, 95], 1600, 2200)])]
        SYLLABLE_FILL, SYLLABLE_FILL_NET = True, flat(9.0)
        got.append(("words cut by a named language's rules are left alone", fill_rows(L, lp, rms, dic, 0.0, feats, head), []))
        set_text_language(None)
        w = word("going", [0], [20, 22, 40, 41, 42], 400, 1000)
        got.append(("no room: not added", (fill_syllables([(w, 2, 429)]), fill_syllables([(w, 2, 971)]), len(w.syllables), fill_syllables([(w, 2, 430)]), len(w.syllables)), (0, 0, 1, 1, 2)))
        moved = [fill_rows(song(), lp, rms, dic, offset, feats, head) for offset in (0.0, 0.0)]
        for ln in (later := song()):
            for w in ln.words:
                w.start_ms, w.end_ms = w.start_ms + 500, w.end_ms + 500
        shifted = fill_rows(later, lp, rms, dic, 500.0, feats, head)
        got.append(("an offset moves the starts and changes no input", ([r[2] + 500 for r in moved[0]], [r[3] for r in moved[0]]) == ([r[2] for r in shifted], [r[3] for r in shifted]), True))
        SYLLABLE_FILL_NET = saved[1]
        net = sr_unpack(SYLLABLE_FILL_NET)
        got.append(("the shipped weights fit the inputs", (len(net["mu"]), len(moved[0][0][3]), bool(all(np.isfinite(a).all() for l in net["layers"] for a in l))), (58, 58, True)))
    except Exception as exc:
        got.append(("no exception", f"{type(exc).__name__}: {exc}", ""))
    finally:
        SYLLABLE_FILL, SYLLABLE_FILL_NET, START_REFINER_NET, JA_SYLLABLES = saved[:4]
        globals()["TEXT_LANG"], globals()["boundary_head"] = saved[4:]
    failed = [(k, v, want) for k, v, want in got if v != want]
    for k, v, want in failed:
        print(f"fill self-test FAILED: {k}: {v!r}, expected {want!r}")
    print(f"fill self-test: {len(got) - len(failed)}/{len(got)}")
    return 1 if failed else 0


def place_starts(lines, engine, vocal_mode, log_probs, rms, dictionary, song_end_ms, offset_ms=0.0, bfeat=None):
    """The start step after the first validation, called by main and by the bench harness alike,
    so a switch here holds for both: the boundary head when it is on and has its features (bfeat,
    boundary_features), else the refiner when START_REFINER is on, else version 14's lag
    table, then a second validation. Only the w2v-BERT engine in aligned vocal mode takes it.
    Returns (the log line, the validator's notes); (None, []) when the step does not run."""
    if engine != "w2vbert" or vocal_mode != "aligned":
        return None, []
    head = boundary_head() if bfeat is not None and START_REFINER_NET else None
    if head is not None:
        chosen = fill_chosen(fill_rows(lines, log_probs, rms, dictionary, offset_ms, bfeat, head)) if SYLLABLE_FILL else []
        moved = refine_starts(lines, log_probs, rms, dictionary, offset_ms, song_end_ms, bfeat, head)
        fill_syllables(chosen)
        note = f"start refiner: {moved} word starts moved"
    elif START_REFINER and START_REFINER_NET:
        moved = refine_starts(lines, log_probs, rms, dictionary, offset_ms, song_end_ms)
        note = f"start refiner: {moved} word starts moved"
    else:
        moved = remove_start_lag(lines)
        note = f"start lag: {moved} word starts moved earlier by the model's lag for their first sound"
    return note, validate_and_repair(lines, song_end_ms)


def build_parser() -> argparse.ArgumentParser:
    """The command line. A function of its own so the self-test can parse with it."""
    ap = argparse.ArgumentParser(description="Word/syllable-level lyric aligner")
    ap.add_argument("audio", type=Path)
    # Required for every run but --separate-only (parse_arguments enforces it): argparse cannot
    # make a positional conditional on a flag.
    ap.add_argument("lyrics", type=Path, nargs="?", default=None)
    ap.add_argument("--separate-only", action="store_true",
                    help="only separate the vocals: write the isolated stem to -o as vocals.wav and "
                         "stop (no lyrics needed, no timing written; the separation is cached in the "
                         "work dir like an alignment run's)")
    ap.add_argument("-o", "--out-dir", type=Path, default=None)
    ap.add_argument("--work-dir", type=Path, default=Path(__file__).parent / "work")
    ap.add_argument("--engine", choices=["w2vbert", "mms"], default="w2vbert",
                    help="w2vbert (default, version 12): a letter model trained on full mixes reads "
                         "the song as it is; mms: version 11 (MMS_FA on the separated vocals, with "
                         "--evidence fused the QMUL model beside it). Falls back to mms, with a "
                         "warning, when the transformers package or the model's files are missing")
    ap.add_argument("--no-separate", action="store_true",
                    help="align against the full mix (faster, less accurate)")
    ap.add_argument("--demucs-model", default="htdemucs")
    ap.add_argument("--device", default="cpu")
    ap.add_argument("--threads", type=int, default=8 if THREADS_AUTO is None else None)
    ap.add_argument("--window-s", type=float, default=30.0)
    ap.add_argument("--context-s", type=float, default=4.0)
    ap.add_argument("--offset-ms", type=float, default=0.0,
                    help="constant added to all output times")
    ap.add_argument("--anchors", choices=["auto", "ref", "none"], default=None,
                    help="ref: the stamped decoder, each section inside its stamps (a stamped line "
                         "opens a section, unstamped lines join the section above them); "
                         "auto: the whole-song decoder for plain lyrics; none: single pass "
                         "(diagnostics). Default: ref when any line has a timestamp, else auto.")
    ap.add_argument("--vocal-mode", choices=["aligned", "estimated"], default="aligned",
                    help="aligned: the anchor mode's decoder (default); estimated: a stamped file's "
                         "lines are paced evenly from their stamps (plus the song's stamp lead) and "
                         "no acoustic path is kept, for vocals the model cannot follow. Chosen per "
                         "song by the mapper; it scores far below aligned on ordinary songs. Needs "
                         "line stamps: without any, the song is aligned as usual.")
    ap.add_argument("--language", default="en_US", help="pyphen hyphenation language")
    # "mid" works but is left out of the help: fast is the default and full the opt-in.
    ap.add_argument("--quality", choices=list(QUALITY_TIERS), default=DEFAULT_QUALITY,
                    metavar="{fast,full,single}",
                    help="evidence tier: fast = two int8 passes on offset chunk grids (default, "
                         "about the cost of one fp32 pass); full = eight passes (about 4x the "
                         "model time of fast, most accurate); single = one fp32 pass, no fusion")
    # Testing and diagnostics only: auto = int8 on the CPU when this torch build can run it, else
    # fp32; int8 = fail loudly when it cannot (no quantised engine, a failed probe, a GPU device or
    # --quality single, which is fp32 by definition); fp32 = every view in fp32.
    ap.add_argument("--quant", choices=["auto", "int8", "fp32"], default="auto", help=argparse.SUPPRESS)
    # Version 10, opt-in: without --evidence fused every output is version 9's.
    ap.add_argument("--evidence", choices=["mms", "fused"], default="mms",
                    help="mms: MMS_FA evidence only (default, version 9); fused: also run the QMUL "
                         "multilingual phoneme model on the same stem and combine (English only; "
                         "needs phonemizer and espeakng-loader, downloads 57 MB of weights once)")
    ap.add_argument("--lyrics-language", default=None, metavar="NAME",
                    help="the map's lyric language (english, japanese, spanish, ...); with --evidence "
                         "fused only English takes the fused path. Absent: a conservative detector decides")
    ap.add_argument("--fuse", choices=list(FUSE_CHOICES), default="median3",
                    help="with --evidence fused: median3 = per-word median of the version 9, QMUL and "
                         "emission-product starts (default); qmul = the QMUL path alone; ep = MMS_FA "
                         "with the QMUL emission product. Plain lyrics (auto) always use the QMUL path")
    ap.add_argument("--fused-paths", type=Path, default=None, metavar="FILE",
                    help="with --evidence fused: also write every path's word starts (version 9, QMUL, "
                         "ep, their combination before and after the guard) and each path's word and "
                         "syllable spans to this JSON file, for benchmarking; the outputs are unchanged")
    return ap


def parse_arguments(argv=None):
    """Parses a command line (sys.argv when None). The lyrics file is required unless
    --separate-only is given, and --separate-only refuses --no-separate (there would be nothing to
    do); both are argparse errors, exit code 2, like any other bad command line."""
    ap = build_parser()
    args = ap.parse_args(argv)
    if args.separate_only and args.no_separate:
        ap.error("--separate-only and --no-separate contradict each other")
    if not args.separate_only and args.lyrics is None:
        ap.error("the lyrics file is required (only --separate-only runs without one)")
    args.threads_given = args.threads is not None and THREADS_AUTO is not None
    if args.threads is None:
        args.threads = 8 if args.separate_only else default_threads()
    return args


def resolve_device(device: str, torch) -> str:
    """The game passes --device cuda for an environment built with the CUDA wheels; a driver that
    went missing since must not cost the player the import, so the run falls back to the CPU. A card
    that is there but cannot do the work is only found by using it: see on_gpu_or_cpu."""
    if not str(device).startswith("cuda"):
        return device
    try:
        usable = torch.cuda.is_available()
    except Exception as exc:
        fallback("CUDA check", exc)
        usable = False
    if not usable:
        log(f"WARNING: --device {device} was requested but torch sees no usable CUDA device "
            f"here (torch {torch.__version__}); running on the CPU instead")
        return "cpu"
    return device


def main():
    global LETTER_MODEL, LETTER_MODEL_KEYS, GARBAGE_CRAMMED_FRAC, CARD_VERDICT_DIR, CONVERTED_RAN_ON
    args = parse_arguments()
    CARD_VERDICT_DIR = args.work_dir

    t0 = time.time()
    os.environ["OMP_NUM_THREADS"] = str(args.threads)
    os.environ["MKL_NUM_THREADS"] = str(args.threads)

    if args.separate_only:
        if not demucs_installed():
            raise SystemExit("--separate-only needs Demucs, which this environment does not have (it is installed on its own)")
        # Demucs runs in a child process, but on the device this one decides, so the CUDA check is
        # the alignment run's. torch is in every environment that can run Demucs at all.
        import torch
        args.device = resolve_device(args.device, torch)
        if args.lyrics is not None:
            log("separate-only: the lyrics file is not read")
        out_dir = args.out_dir or (Path(__file__).parent / "out" / audio_stem(args.audio))
        separate_only(args.audio, out_dir, args.work_dir, args.demucs_model, args.device, args.threads)
        log(f"separation: done, total time: {time.time() - t0:.0f}s")
        return

    import soundfile as sf
    import torch
    import torchaudio
    from num2words import num2words

    try:
        import pyphen
        pyphen_dic = pyphen.Pyphen(lang=args.language)
    except Exception as exc:
        fallback(f"hyphenation dictionary {args.language}", exc)
        pyphen_dic = None

    torch.set_num_threads(args.threads)
    args.device = resolve_device(args.device, torch)

    stem = audio_stem(args.audio)
    out_dir = args.out_dir or (Path(__file__).parent / "out" / stem)
    work = args.work_dir
    work.mkdir(parents=True, exist_ok=True)

    # ---- lyrics
    lines, ref_end_ms = parse_lyrics(args.lyrics)
    n_words = sum(len(ln.words) for ln in lines)
    # Sparse anchors (version 3): ONE stamped line is enough for ref mode; the unstamped lines are
    # placed inside their section's window (see ref_sections).
    n_stamped = sum(1 for ln in lines if ln.ref_ms is not None)
    has_ref = n_stamped > 0
    mode = args.anchors or ("ref" if has_ref else "auto")
    if mode == "ref" and not has_ref:
        log("WARNING: --anchors ref requested but no line has a stamp; using auto")
        mode = "auto"
    stamped = f" ({n_stamped} of {len(lines)} lines stamped)" if mode == "ref" and n_stamped < len(lines) else ""
    log(f"lyrics: {len(lines)} lines, {n_words} words; anchor mode: {mode}{stamped}")
    # The estimated vocal mode paces from the stamps, so it needs ref mode; anything else is aligned
    # as usual and the output records the mode that actually ran.
    vocal_mode = args.vocal_mode
    if vocal_mode == "estimated" and mode != "ref":
        log(f"WARNING: --vocal-mode estimated needs line stamps (anchor mode ref, here {mode}); aligning as usual")
        vocal_mode = "aligned"
    # version 10: decided (and logged) here, before the lyrics are normalised for MMS_FA
    # version 12: the engine is decided here, so that a missing package or model costs a warning
    # and version 11's result, never the import
    engine, converted, on_kept = args.engine, False, False
    files_later = FILES_WHEN_NEEDED and engine == "w2vbert" and w2vbert_missing() is None
    if files_later:                               # the packages decide here, the files below, once the song's key is known
        converted = converted_missing(args.device) is None
    elif engine == "w2vbert":
        engine, converted, on_kept = pick_engine(args.device)

    def pytorch_threads():
        """THREADS_AUTO: a model that runs in PyTorch keeps version 14's 8 threads, as its output moves
        with the count (the version 11 engine's int8 passes and, in the last digits, the published model)."""
        if THREADS_AUTO is not None and not args.threads_given and args.threads != 8:
            args.threads = 8
            os.environ["OMP_NUM_THREADS"] = os.environ["MKL_NUM_THREADS"] = "8"
            torch.set_num_threads(8)

    if not converted:
        pytorch_threads()

    def plan_fused():
        plan = None
        if args.evidence == "fused" and engine == "mms":
            plan = fused_plan(lines, mode, vocal_mode, args.lyrics_language, args.fuse)
        elif args.evidence == "fused":
            log("fused evidence: not run by the full-mix engine (it belongs to --engine mms)")
        if plan is not None:
            plan["paths_file"] = args.fused_paths
        return plan

    fused = plan_fused()

    # ---- audio prep
    # Demucs is installed on its own since version 12 (the aligner's install no longer carries it):
    # without it there is nothing to separate, so the run reads the mix and writes no vocals stem.
    # Worded to claim no import screen stage.
    if not args.no_separate and not demucs_installed():
        log("vocals stem: not written, vocal isolation is not part of this install; reading the full mix")
        args.no_separate = True
    song_wav = work / f"{stem}.wav"
    if args.no_separate and engine == "w2vbert" and FFMPEG_MODE == "pipe":
        # FFMPEG_MODE: no 44.1 kHz file; nothing below reads it on this path
        wav16 = work / f"{stem}.mix16k.wav"
        ensure_wav_piped(args.audio, wav16)
    else:
        ensure_wav(args.audio, song_wav, 44100, 2)
        if args.no_separate:
            align_src = song_wav
            wav16 = work / f"{stem}.mix16k.wav"
        else:
            # THREADS_AUTO: Demucs keeps 8 threads, as in --separate-only, which reuses this stem
            align_src = separate_vocals(song_wav, work, args.demucs_model, args.device,
                                        args.threads if THREADS_AUTO is None or args.threads_given else 8)
            wav16 = work / f"{stem}.vocals16k.wav"
        ensure_wav(align_src, wav16, SAMPLE_RATE, 1)
    # version 12 reads the mix; the stem above is then only kept for persist_vocals_stem
    src16 = wav16
    if engine == "w2vbert" and not args.no_separate:
        src16 = work / f"{stem}.mix16k.wav"
        ensure_wav(song_wav, src16, SAMPLE_RATE, 1)

    def read_song(path):
        """(the samples [1, N], their length in seconds) of the 16 kHz file the engine reads"""
        data, sr = sf.read(path, dtype="float32")
        assert sr == SAMPLE_RATE
        samples = torch.from_numpy(data).unsqueeze(0)
        log(f"audio: {samples.size(1) / SAMPLE_RATE:.1f}s at 16k mono ({path.name})")
        return samples, samples.size(1) / SAMPLE_RATE

    wav, dur_s = read_song(src16)

    # ---- dictionary (the model itself is loaded only if an emission view is not cached)
    dictionary = torchaudio.pipelines.MMS_FA.get_dict()
    star_id = dictionary.get("*", max(dictionary.values()) + 1)
    dict_chars = {k for k in dictionary if len(k) == 1 and (k.isalpha() or k == "'")}

    # ---- normalize
    set_text_language(args.lyrics_language)
    spell_number = number_words(num2words)
    dropped = set()
    for ln in lines:
        for w in ln.words:
            w.tokens, w.authored = normalize_display(w.display, dict_chars, spell_number)
            w.norm = "".join(w.tokens)
            if not w.norm:
                w.untimed = True
                dropped.add(w.display)
    if dropped:
        log(f"untimed words (no alignable chars): {sorted(dropped)}")

    # ---- emissions (cached per view: the model passes depend on the audio alone, not on the
    # lyrics or the anchor mode, and they are the slow part of every re-run after a stamp is nudged)
    import hashlib

    def key_of(samples):
        return hashlib.sha256(samples.numpy().tobytes()).hexdigest()[:16]

    audio_key = key_of(wav)

    def mix_wav():
        mix16 = work / f"{stem}.mix16k.wav"
        ensure_wav(song_wav, mix16, SAMPLE_RATE, 1)
        mdata, msr = sf.read(mix16, dtype="float32")
        assert msr == SAMPLE_RATE
        return torch.from_numpy(mdata).unsqueeze(0)

    if files_later:
        def letters_kept(by_converted):
            """Whether evidence_emissions will find this song's letters by that model, so that no model is loaded"""
            try:
                return read_view(work / view_cache_name(cache_prefix(by_converted) + audio_key[:14], W2VBERT_WINDOW_S,
                                                        W2VBERT_CONTEXT_S, "stem", "fp32"))[2]
            except Exception:
                return False

        engine, converted, on_kept = pick_engine(args.device, letters_kept)
        if not converted:
            pytorch_threads()
        if engine == "mms":                        # version 11's engine after all: it reads the vocals where there are any
            fused = plan_fused()
            if src16 != wav16:
                wav, dur_s = read_song(wav16)
                audio_key = key_of(wav)
    # the name this song's letters are kept under. The features go under the same one, as a rerun looks for both by it: when
    # loading the model finds that the 8 bit files cannot be had, cache_prefix answers otherwise from there on
    letters_key = None
    # the tier line is logged inside, after the model load when there is one (see its Log order)
    if engine == "w2vbert":
        LETTER_MODEL = (lambda: load_w2vbert(converted=True, threads=args.threads, card=True, work=work)) if converted else load_w2vbert
        LETTER_MODEL_KEYS = first_converted_keys if converted else None
        GARBAGE_CRAMMED_FRAC = 2.0                 # never: see the version 12 notes
        if W2V_SET:
            apply_w2v_overrides(w2v_set_values(W2V_SET))

        def emissions(dev):
            nonlocal letters_key
            # the converted model's views are cached apart, so a fallback never reads them as the published one's
            forget_boundary_pass()                 # an attempt that failed does not speak for this one's kept letters
            letters_key = cache_prefix(converted) + audio_key[:14]
            return evidence_emissions("single", wav, letters_key, work, dev,
                                      W2VBERT_WINDOW_S, W2VBERT_CONTEXT_S, None, "fp32")
    else:
        def emissions(dev):
            return evidence_emissions(args.quality, wav, audio_key, work, dev, args.window_s,
                                      args.context_s, None if args.no_separate else mix_wav, args.quant)

    def run_emissions():
        """The stage, and once more on the processor when the 8 bit weights failed or were not reached (int8_run_failed)."""
        global LETTER_MODEL, LETTER_MODEL_KEYS
        try:
            return on_gpu_or_cpu("emissions", args.device, emissions)
        except Exception as exc:
            if not converted or CONVERTED_RAN_ON == "onnxruntime-webgpu" or not int8_run_failed(exc):
                raise
        LETTER_MODEL, LETTER_MODEL_KEYS = lambda: load_w2vbert(converted=True, threads=args.threads), lambda: first_converted_keys(card=False)
        return on_gpu_or_cpu("emissions", args.device, emissions)

    try:
        try:
            log_probs, evidence = run_emissions()
        except Exception as exc:
            if not converted or CONVERTED_RAN_ON != "onnxruntime-webgpu":
                raise
            # version 14: the card failed during the run; the converted model does it again on the processor
            fallback("the graphics card during the run, running the converted model on the processor", exc)
            log(f"timing model: the graphics card failed ({type(exc).__name__}); running on the processor")
            LETTER_MODEL, LETTER_MODEL_KEYS = lambda: load_w2vbert(converted=True, threads=args.threads), lambda: first_converted_keys(card=False)
            CONVERTED_RAN_ON = None
            log_probs, evidence = run_emissions()
    except Exception as exc:
        if not converted:
            raise
        # version 14: whatever went wrong with the converted model, the published one does the run
        fallback("the converted timing model, running the published one instead", exc)
        log(f"timing model: the converted one failed ({type(exc).__name__}); running the published one in PyTorch")
        converted = False
        pytorch_threads()
        LETTER_MODEL, LETTER_MODEL_KEYS = load_w2vbert, None
        log_probs, evidence = on_gpu_or_cpu("emissions", args.device, emissions)
    int8_aligned = converted and aligned_on_int8()        # not a run on kept letters
    log(f"emissions: {log_probs.size(0)} frames x {log_probs.size(1)} labels")
    bfeat = None
    if BOUNDARY_HEAD and engine == "w2vbert":
        bfeat = boundary_features(wav, letters_key, work, args.device, log_probs.size(0),
                                  again=vocal_mode == "aligned", converted=converted)

    rms = frame_rms(wav)
    # VOICED_SOURCE "rms" (the default): every entry is voiced_mask(rms), one array
    masks = voicing_masks(rms, log_probs, engine)
    voiced = masks["rms"]

    # ---- align per anchor mode (version 6: both decoders never raise; see their entry points)
    if vocal_mode == "estimated":
        per_word = align_estimated_mode(lines, ref_end_ms, log_probs, dictionary, star_id, voiced,
                                        pyphen_dic=pyphen_dic)
    elif mode == "ref":
        per_word = align_ref_mode(lines, ref_end_ms, log_probs, dictionary, star_id, voiced,
                                  pyphen_dic=pyphen_dic)
    elif mode == "auto":
        per_word = align_auto_mode(lines, log_probs, dictionary, star_id, voiced, masks=masks)
    else:
        char_ids, owners = build_targets(list(enumerate(lines)), dictionary, star_id)
        per_word = align_window(log_probs, 0, log_probs.size(0), char_ids, owners)

    # ---- assemble timings + outputs
    assemble(lines, per_word, voiced, args.offset_ms, pyphen_dic, log_probs.size(0))

    song_end_ms = int(dur_s * 1000)
    repairs = validate_and_repair(lines, song_end_ms)
    for note in repairs:
        log(f"validator: {note}")
    note, more = place_starts(lines, engine, vocal_mode, log_probs, rms, dictionary, song_end_ms, args.offset_ms,
                              bfeat)
    if note is not None:
        log(note)
        for note in more:
            repairs.append(note)
            log(f"validator: {note}")
    report_extra = None
    if fused is not None and fused["apply"]:
        lines, report_extra = fused_stage(fused, lines, mode, ref_end_ms, wav, audio_key, work, args.device, voiced,
                                          log_probs, dictionary, star_id, pyphen_dic, args.offset_ms, song_end_ms,
                                          dict_chars, num2words)
    meta = {
        "separator": ("none" if args.no_separate else args.demucs_model),
        "aligner": ("w2v-BERT 2.0 music lyrics CTC on the full mix (forced alignment)" if engine == "w2vbert"
                    else "torchaudio MMS_FA (wav2vec2 CTC forced alignment)"),
        "letter_model": engine,
        # version 14: only when it ran, so a PyTorch run's engine block carries no new key
        **({"letter_runtime": CONVERTED_RAN_ON or "onnxruntime"} if converted else {}),
        **({"letter_variant": cache_prefix(converted)} if converted and cache_prefix(converted) != "wo" else {}),
        # only when it ran, so a run with the switch off carries no new key
        **({"start_refiner": START_REFINER_VERSION} if START_REFINER and START_REFINER_NET and engine == "w2vbert"
           and vocal_mode == "aligned" else {}),
        **({"boundary_head": boundary_head()["version"]} if bfeat is not None and vocal_mode == "aligned" else {}),
        **({"syllable_fill": SYLLABLE_FILL_VERSION} if SYLLABLE_FILL and bfeat is not None and vocal_mode == "aligned" else {}),
        "aligner_version": ALIGNER_VERSION,
        "anchor_mode": mode,
        # only when it ran, so an aligned run's engine block carries no new key
        **({"vocal_mode": vocal_mode} if vocal_mode != "aligned" else {}),
        **evidence,
        "language": args.language,
        "offset_ms": args.offset_ms,
        "repairs": len(repairs),
        # version 10: only when --evidence fused was asked for (fused_plan, fused_stage)
        **(fused["meta"] if fused is not None else {}),
    }
    write_outputs(out_dir, stem, args.audio.name, lines, song_end_ms, meta)
    # Keep the isolated vocals stem beside the outputs (backlog 392). Only when this run actually
    # separated them: a --no-separate run aligned on the full mix, so wav16 IS the mix and there is
    # no vocals stem to persist.
    if not args.no_separate:
        try:
            persist_vocals_stem(out_dir, stem, wav16)
        except Exception as e:
            log(f"WARNING: could not write the vocals stem ({e})")
    report = write_report(out_dir, lines, voiced, mode, report_extra)
    print()
    print(report)
    log(f"outputs written to {out_dir}")
    if converted and not on_kept:                  # on kept letters nothing says that the converted model's files are there
        retire_published_model()
        if int8_aligned:
            retire_shipped_weights()
    log(f"total time: {time.time() - t0:.0f}s")


if __name__ == "__main__":
    if "--version" in sys.argv:
        print(ALIGNER_VERSION)
        sys.exit(0)
    if "--self-test-syllables" in sys.argv:
        sys.exit(self_test_syllables())
    if "--self-test-languages" in sys.argv:
        sys.exit(self_test_languages())
    if "--self-test-normalize" in sys.argv:
        sys.exit(self_test_normalize())
    if "--self-test-sections" in sys.argv:
        sys.exit(self_test_sections())
    if "--self-test-garbage" in sys.argv:
        sys.exit(self_test_garbage())
    # --self-test-pacing is the version 5 name: the prior's pure parts it pinned are gone, and what
    # is left of it (even_letter_frames) is the even-letters test
    if "--self-test-even-letters" in sys.argv or "--self-test-pacing" in sys.argv:
        sys.exit(self_test_even_letters())
    if "--self-test-spacing" in sys.argv:
        sys.exit(self_test_spacing())
    if "--self-test-estimated" in sys.argv:
        sys.exit(self_test_estimated())
    if "--self-test-late" in sys.argv:
        sys.exit(self_test_late())
    if "--self-test-band" in sys.argv:
        sys.exit(self_test_band())
    if "--self-test-dup" in sys.argv:
        sys.exit(self_test_dup())
    if "--self-test-cache" in sys.argv:
        sys.exit(self_test_cache())
    if "--self-test-fused" in sys.argv:
        sys.exit(self_test_fused())
    if "--self-test-espeak" in sys.argv:
        sys.exit(self_test_espeak())
    if "--self-test-separate" in sys.argv:
        sys.exit(self_test_separate_only())
    if "--self-test-model-files" in sys.argv:
        sys.exit(self_test_model_files())
    if "--self-test-vad-mask" in sys.argv:
        sys.exit(self_test_vad_mask())
    if "--self-test-w2v-set" in sys.argv:
        sys.exit(self_test_w2v_overrides())
    if "--self-test-lost-lines" in sys.argv:
        sys.exit(self_test_lost_lines())
    if "--self-test-lag" in sys.argv:
        sys.exit(self_test_lag())
    if "--self-test-refiner" in sys.argv:
        sys.exit(self_test_refiner())
    if "--self-test-boundary" in sys.argv:
        sys.exit(self_test_boundary())
    if "--self-test-fill" in sys.argv:
        sys.exit(self_test_fill())
    if "--self-test-attention" in sys.argv:
        sys.exit(self_test_attention())
    if "--self-test-demucs-card" in sys.argv:
        sys.exit(self_test_demucs_card())
    if "--self-test-files-when-needed" in sys.argv:
        sys.exit(self_test_files_when_needed())
    if "--self-test-card-verdict" in sys.argv:
        sys.exit(self_test_card_verdict())
    if "--self-test-shipped-weights" in sys.argv:
        sys.exit(self_test_shipped_weights())
    if "--self-test-demucs-switches" in sys.argv:
        sys.exit(self_test_demucs_switches())
    if "--self-test" in sys.argv:
        sys.exit(max(self_test_syllables(), self_test_languages(), self_test_normalize(), self_test_sections(), self_test_garbage(),
                     self_test_even_letters(), self_test_estimated(), self_test_spacing(), self_test_late(), self_test_band(),
                     self_test_dup(), self_test_vad_mask(), self_test_w2v_overrides(), self_test_lost_lines(), self_test_lean(),
                     self_test_cache(), self_test_fused(), self_test_espeak(), self_test_separate_only(), self_test_ffmpeg(),
                     self_test_model_files(), self_test_gpu_fallback(), self_test_lag(), self_test_refiner(), self_test_boundary(),
                     self_test_fill(), self_test_attention(),
                     self_test_demucs_card(), self_test_demucs_switches(), self_test_card_verdict(),
                     self_test_files_when_needed(), self_test_shipped_weights()))
    main()
