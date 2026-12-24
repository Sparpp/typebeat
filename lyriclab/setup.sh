#!/usr/bin/env bash
# One-time environment setup for the vendored lyriclab aligner (see README.md).
# POSIX counterpart of setup.ps1 (Linux/macOS). Creates .venv beside this script with the
# pinned dependency set. torch is pinned per device, for the reasons setup.ps1 gives: 2.5.1 for
# the CPU, 2.7.1 (CUDA 12.8) for NVIDIA. Python 3.11 pinned for wheel coverage.
#
# Always uv, never the player's own Python: uv (on PATH, else a pinned copy in .uv/, else that
# pinned copy downloaded now with curl or wget, the same version setup.ps1 pins) fetches a managed
# CPython 3.11 by itself, so whatever python3 the system has, or none, is irrelevant. Do NOT fall
# back to "any python3": torch 2.5.1 publishes wheels for CPython 3.9 to 3.12 only, so a 3.13+
# venv can never install it, while the uv-managed 3.11 works everywhere (backlog 349).
#
# The pinned uv is checked twice: a uv on PATH or in .uv/ is used only when it reports UV_VERSION
# (otherwise the pinned one is downloaded), and a downloaded archive is unpacked only when its sha256 is the one pinned
# for it below (the release's own .sha256 files). Both change with UV_VERSION, as do setup.ps1's.
#
# Usage: setup.sh [cpu|cuda] [--component=aligner|--component=demucs] [--plan-only] [--update]
#   cpu (default) or cuda (CUDA 12.8 torch wheels).
#   --component=aligner (default) | --component=demucs (aligner version 12): which INSTALL this
#   folder becomes. Since version 12 the aligner reads the full mix and no longer needs Demucs, so
#   the two are installed apart, each in a folder of its own (the game keeps one for each): the
#   aligner's packages and its model, or Demucs and its model (htdemucs, 84 MB) for the editor's
#   vocals waveform and an import's isolated vocals. Both build the same Python and torch, and each
#   writes the sentinel for itself.
#   --plan-only prints which uv would be used (or downloaded) and exits without changing anything.
#   It decides by presence alone; a real run also checks that the chosen uv answers --version and
#   falls through to the next candidate when it does not, so a stale uv on PATH or a damaged .uv/
#   copy heals instead of failing every retry the same way.
#   --update, on a COMPLETED install (the sentinel present), brings the existing venv up to this
#   script's dependency set in place (the aligner dependencies, then the fused-evidence pair, then
#   the model files), then exits. The torch line is not re-run and the venv and sentinel are never
#   removed, so it costs a few small downloads at most, plus any model file not yet in place (the
#   1.2 GB letter model on an install that never aligned). This is how the game's Update button gives
#   an existing install the packages a newer aligner adds. A failure exits 1 with the usual
#   sentence but leaves the install as it was: the aligner still runs (version 10 runs its version
#   9 path without the pair). Without a sentinel, --update is an ordinary full setup.
#
# Fused evidence (aligner version 10, its English path): phonemizer and espeakng-loader are
# installed by their OWN uv call after the required set, best effort, and are deliberately NOT in
# the import check below, which is what gates the sentinel. The aligner falls back to its version 9
# path when they are missing, so a platform with no espeakng-loader wheel (or a resolver that
# rejects them) still gets a working aligner instead of a failed setup.
#
# Model files: the aligner's three checkpoints (MMS_FA 1.2 GB, htdemucs 84 MB, the fused path's
# QMUL 57 MB) are fetched by align_lyrics.ensure_model_files into torch hub's checkpoint dir, from
# type!beat's own mirror first and the original hosts second, each checked against its full sha256
# (the table, URLs and hashes live in align_lyrics.py alone, MODEL_FILES). Best effort like the pair:
# a failure is one WARNING line, and the first import that needs a file fetches it the same way.
#
# Failure output: one plain sentence on stderr that starts "setup failed:", says what failed and
# what the player can do (retry, check the connection, or install later from Settings), then the
# raw detail on a few following lines. The game keeps only the last lines of the output for its
# log, so the sentence comes first and the detail stays short enough not to push it out; the
# failing tool's own output (a uv resolver error, a pip traceback) is already printed above it.
#
# ffmpeg: align_lyrics.py shells out to an `ffmpeg` on PATH. The imageio-ffmpeg wheel's
# bundled static build is linked into the venv's bin dir; the game prepends that dir to
# PATH when it runs the aligner.
#
# Setup sentinel (backlog 353): the LAST act of a fully successful run writes
# .venv/.typebeat-setup-ok (the pinned Python and torch versions, the device and a UTC timestamp).
# The game treats the aligner as installed only when that file exists beside the venv's python, so
# a run that died or was killed part way reads as "needs repair" instead of "installed". Nothing
# may be added after the sentinel write except the final message; tests/test_setup_sh.sh pins the
# ordering. A .venv WITHOUT the sentinel is treated as incomplete and rebuilt from scratch (the game
# probes such a venv's imports first and writes the sentinel itself when they load).
set -euo pipefail

cd "$(dirname "$0")"

UV_VERSION='0.13.13'
# The sha256 of uv-$1.tar.gz, the UV_VERSION archive for one target (see the header).
uv_sha256() {
    case "$1" in
        x86_64-unknown-linux-musl)  echo '926d1122d4033fc7ff0d710d65430d98fdb2fad1fd527ee7fb78ad244910a271' ;;
        aarch64-unknown-linux-musl) echo 'f6eab0649a3544e687ef5ecacac27130054fbbb53251f9bc97302bd10cd95fbe' ;;
        x86_64-apple-darwin)        echo '3d03adbdd9f943190a6cc21042396d084f5389a2f2fdeea947616ed8f39d90f5' ;;
        aarch64-apple-darwin)       echo '9e859ab62a9ad9a37ad8f33bb6982fd1529f1d6cd166355b77eb30fec703a5e5' ;;
    esac
}
PYTHON_VERSION='3.11'
SENTINEL='.venv/.typebeat-setup-ok'
# The required packages besides torch for each component, and the aligner's optional fused-evidence
# pair (see the header). The same lists, spelled the same way, are in setup.ps1; the game's tests
# pin both. Expanded unquoted, so each splits into one argument per package.
ALIGNER_PACKAGES='soundfile==0.14.0 pyphen==0.19.0 num2words==0.5.14 tqdm==4.70.1 transformers==4.49.0 imageio-ffmpeg==0.8.2'
DEMUCS_PACKAGES='demucs==4.0.1 soundfile==0.14.0 tqdm==4.70.1 imageio-ffmpeg==0.8.2'
FUSED_PACKAGES='phonemizer==3.6.0 espeakng-loader==0.2.4'
# ONNX Runtime (aligner version 14, processor installs only; see setup.ps1's header): best effort,
# not in the import check, and when it went in the converted model files are fetched instead of the
# published weights. Its WebGPU build, which also runs the model on the graphics card, where one exists
# (Apple Silicon on macOS 14 and later, Linux x64), the plain build elsewhere; uv picks by the venv's
# own Python. Markers have no "not": the second line spells out the first one's opposite. A Demucs
# install on the processor gets the WebGPU build alone (RUNTIME_GPU), and where it went in also the
# converted network (the "demucs-onnx" set); see setup.ps1's header.
RUNTIME_GPU="onnxruntime-webgpu==1.27.0; (sys_platform == 'darwin' and platform_machine == 'arm64') or (sys_platform == 'linux' and platform_machine == 'x86_64')"
RUNTIME_CPU="onnxruntime==1.27.0; (sys_platform != 'darwin' or platform_machine != 'arm64') and (sys_platform != 'linux' or platform_machine != 'x86_64')"
RUNTIME_INSTALLED=0

COMPONENT='aligner'
DEVICE='cpu'
PLAN_ONLY=0
UPDATE=0
# True while --update refreshes a completed install, which a failure must leave in place.
UPDATING=0
for arg in "$@"; do
    case "$arg" in
        cpu|cuda) DEVICE="$arg" ;;
        --plan-only) PLAN_ONLY=1 ;;
        --update) UPDATE=1 ;;
        --component=aligner|--component=demucs) COMPONENT="${arg#--component=}" ;;
        *) echo "setup failed: unknown argument '$arg' (expected cpu, cuda, --component=aligner, --component=demucs, --plan-only or --update)" >&2; exit 1 ;;
    esac
done

# The component's packages, import check (its own modules, never the optional pair) and words.
if [ "$COMPONENT" = 'demucs' ]; then
    PACKAGES="$DEMUCS_PACKAGES"
    IMPORTS='torch, torchaudio, demucs, soundfile'
    LABEL='Demucs'
    DEPS='the Demucs dependencies'
else
    PACKAGES="$ALIGNER_PACKAGES"
    IMPORTS='torch, torchaudio, soundfile, pyphen, num2words, transformers'
    LABEL='the aligner'
    DEPS='the aligner dependencies'
fi

# What the player can do about a failure. Anything that downloads can fail on the network; the
# rest can only be retried. Either way the game's Settings page offers the install again later.
RETRY_NETWORK="check your internet connection and retry, or install $LABEL later from Settings"
RETRY_PLAIN="retry, or install $LABEL later from Settings"

case "$DEVICE" in
    cpu)  TORCH_VERSION='2.5.1'; TORCH_INDEX='https://download.pytorch.org/whl/cpu' ;;
    cuda) TORCH_VERSION='2.7.1'; TORCH_INDEX='https://download.pytorch.org/whl/cu128' ;;
esac
# Exits 0 when torch computes on the card, 3 when it sees no card at all, anything else when it sees one it cannot use.
GPU_CHECK="import sys, torch; sys.exit(3 if not torch.cuda.is_available() else 0 if float((torch.ones(8, device='cuda') * 2).sum()) == 16 else 1)"

# uv installs only files whose hash is in the lock files beside this script (see setup.ps1). Expanded unquoted.
TORCH_LOCK="torch-$DEVICE.lock"
LOCKED="--require-hashes --require-build-hashes --preview-features build-dependency-hashes -c packages.lock -b packages.lock"

PY=".venv/bin/python"

# The failure report (see the header): fail WHAT [ADVICE] [DETAIL...] prints the sentence, then up
# to five detail lines, on stderr. Drops any half-built venv so the next attempt starts clean (the
# sentinel is inside .venv, so it can never outlive a failed run), then exits 1. Under --update
# the venv is a completed install that still works, so it is kept.
fail() {
    local what="$1" advice="${2:-$RETRY_PLAIN}" shown=0 line
    echo "setup failed: $what; $advice." >&2
    shift
    if [ $# -gt 0 ]; then shift; fi
    for line in "$@"; do
        [ -n "$line" ] || continue
        [ "$shown" -lt 5 ] || break
        echo "  detail: $line" >&2
        shown=$((shown + 1))
    done
    [ "$PLAN_ONLY" -eq 1 ] || [ "$UPDATING" -eq 1 ] || rm -rf .venv
    exit 1
}

# True when $1 runs and answers --version; says which way it went, for the log.
uv_runs() {
    local version
    if version="$("$1" --version 2>&1)"; then
        echo "uv at $1: $version"
        return 0
    fi
    echo "uv at $1 does not run: $version"
    return 1
}

# True when $1 reports the pinned UV_VERSION ("uv 0.13.13", perhaps with a build note after it);
# says so when it does not, for the log.
uv_is_pinned() {
    local version
    version="$("$1" --version 2>&1)" || return 1
    case "$version" in
        "uv $UV_VERSION"|"uv $UV_VERSION "*) return 0 ;;
    esac
    echo "uv at $1 is not the pinned $UV_VERSION ($version)"
    return 1
}

# The sha256 of file $1, from whichever of sha256sum (Linux) or shasum (macOS) is installed.
sha256_of() {
    local sum
    if command -v sha256sum >/dev/null 2>&1; then
        sum="$(sha256sum "$1")" || return 1
    elif command -v shasum >/dev/null 2>&1; then
        sum="$(shasum -a 256 "$1")" || return 1
    else
        return 1
    fi
    echo "${sum%% *}"
}

# Torch and what it depends on (see setup.ps1 on the index strategy).
install_torch() {
    # shellcheck disable=SC2086
    "$UV" pip install --python "$PY" $LOCKED --index "$TORCH_INDEX" --index-strategy unsafe-best-match -r "$TORCH_LOCK" || fail 'installing torch failed' "$RETRY_NETWORK" "exit code $?; the tool's own output is above"
}

# An update calls this too: a new imageio-ffmpeg names its binary after ffmpeg's version, and the old one is gone.
provision_ffmpeg() {
    echo 'provisioning ffmpeg into the venv...'
    "$PY" -c "import imageio_ffmpeg, os; src = imageio_ffmpeg.get_ffmpeg_exe(); dst = '.venv/bin/ffmpeg'; os.path.lexists(dst) and os.remove(dst); os.symlink(src, dst)" || fail 'provisioning ffmpeg failed' "$RETRY_PLAIN" "exit code $?; the tool's own output is above"
}

# The sentinel the game reads as "installed".
write_sentinel() {
    printf 'python=%s\ntorch=%s\ndevice=%s\ncomponent=%s\ncreated=%s\n' "$PYTHON_VERSION" "$TORCH_VERSION" "$DEVICE" "$COMPONENT" "$(date -u +%Y-%m-%dT%H:%M:%SZ)" > "$SENTINEL" || fail 'writing the setup sentinel failed'
}

# The fused-evidence pair. Best effort (see the header): a failure is one WARNING line, and the
# return status says whether the packages went in.
install_fused_evidence() {
    local rc=0
    echo 'installing the fused-evidence packages...'
    # shellcheck disable=SC2086
    "$UV" pip install --python "$PY" $LOCKED --excludes "$TORCH_LOCK" $FUSED_PACKAGES || rc=$?
    if [ "$rc" -ne 0 ]; then
        echo "WARNING: the fused-evidence packages could not be installed (exit code $rc); the aligner runs its version 9 path without them"
        return 1
    fi
    return 0
}

# ONNX Runtime. Best effort: a failure is one WARNING line, and RUNTIME_INSTALLED says whether it
# went in, which decides the model files fetched next.
install_runtime() {
    local rc=0
    if [ "$UPDATING" -eq 1 ]; then
        echo 'removing the old ONNX Runtime...'
        "$UV" pip uninstall --python "$PY" onnxruntime onnxruntime-webgpu || true
    fi
    echo 'installing ONNX Runtime...'
    # shellcheck disable=SC2086
    if [ "$COMPONENT" = 'demucs' ]; then
        "$UV" pip install --python "$PY" $LOCKED --excludes "$TORCH_LOCK" "$RUNTIME_GPU" || rc=$?
    else
        "$UV" pip install --python "$PY" $LOCKED --excludes "$TORCH_LOCK" "$RUNTIME_GPU" "$RUNTIME_CPU" || rc=$?
    fi
    if [ "$rc" -ne 0 ]; then
        if [ "$COMPONENT" = 'demucs' ]; then
            echo "WARNING: ONNX Runtime could not be installed (exit code $rc); Demucs runs on the processor"
        else
            echo "WARNING: ONNX Runtime could not be installed (exit code $rc); the aligner runs the published model in PyTorch"
        fi
        return 0
    fi
    if [ "$COMPONENT" = 'demucs' ]; then
        # Demucs's line has no build for every platform: whether one went in is asked of the venv.
        "$PY" -c "import importlib.util, sys; sys.exit(0 if importlib.util.find_spec('onnxruntime') else 1)" || return 0
    fi
    RUNTIME_INSTALLED=1
    return 0
}

# What a new install of model file set $1 downloads, as the aligner words it ("590 MB"), or nothing when it does not
# say: its switches decide, and asking may open the graphics card, whose messages are shown as they come. The fetch is
# given the answer, so that it does not ask again.
download_size() {
    "$PY" -c "import align_lyrics; align_lyrics.print_download_size('$1')" | grep -E '^[0-9.]+ [MG]B$' | tail -n 1 || true
}

# The model files through the aligner's own ensure_model_files (see the header), each one hashed in
# full, so a file already in place is kept and a damaged one is replaced. Best effort: one WARNING
# line on failure, after which the first import that needs a file fetches it itself.
fetch_model_files() {
    local rc=0 model_set="$COMPONENT" size=''
    if [ "$COMPONENT" = 'demucs' ] && [ "$RUNTIME_INSTALLED" -eq 1 ]; then
        model_set='demucs-onnx'
        size="$(download_size "$model_set")"
        # 84 MB: the converted network is not fetched here, only the published model, as in the next case
        if [ "$size" = '84 MB' ]; then echo 'fetching the model files Demucs needs (84 MB the first time)...'
        else echo "fetching the model files Demucs needs (~${size:-260 MB})..."; fi
    elif [ "$COMPONENT" = 'demucs' ]; then
        echo 'fetching the model files Demucs needs (84 MB the first time)...'
    elif [ "$RUNTIME_INSTALLED" -eq 1 ]; then
        model_set='aligner-onnx'
        size="$(download_size "$model_set")"
        echo "fetching the model files the aligner needs, its converted model (about ${size:-2.3 GB} the first time)..."
    else
        echo 'fetching the model files the aligner needs (about 2.3 GB the first time)...'
    fi
    "$PY" -c "import align_lyrics; align_lyrics.SETUP_SIZE='$size'; align_lyrics.ensure_model_files(component='$model_set')" || rc=$?
    if [ "$rc" -ne 0 ]; then
        echo "WARNING: the model files could not all be fetched (exit code $rc); the first import that needs one fetches it instead"
    fi
    return 0
}

if [ "$PLAN_ONLY" -eq 0 ] && [ -f "$SENTINEL" ]; then
    if [ "$UPDATE" -eq 0 ]; then
        echo 'lyriclab environment already present'
        exit 0
    fi
    UPDATING=1
fi

# torch 2.5.1 publishes no macOS x86_64 wheel (the last one was 2.2), so on an Intel Mac, or on an
# Apple Silicon one running this under Rosetta, the torch install can never succeed. Said before
# anything is downloaded or removed, so a retry does not fetch uv and a CPython only to fail the same
# way. --plan-only still prints the plan (it changes nothing).
if [ "$PLAN_ONLY" -eq 0 ] && [ "$(uname -s)" = Darwin ] && [ "$(uname -m)" = x86_64 ]; then
    if [ "$(sysctl -n sysctl.proc_translated 2>/dev/null || echo 0)" = 1 ]; then
        fail 'torch 2.5.1, which the aligner needs, has no build for Intel Macs, and this setup runs under Rosetta' \
            "run the Apple Silicon build of the game and install the aligner from Settings again; until then imports use your lyrics' line stamps"
    fi
    fail 'torch 2.5.1, which the aligner needs, has no build for Intel Macs' \
        "the local auto-aligner needs an Apple Silicon Mac, and imports use your lyrics' line stamps instead"
fi

if [ "$PLAN_ONLY" -eq 0 ] && [ "$UPDATING" -eq 0 ] && [ -e .venv ]; then
    echo 'removing an incomplete environment left by an earlier setup...'
    rm -rf .venv || fail 'the incomplete environment left by an earlier setup could not be removed' \
        'close anything that might be using the aligner folder and retry, or install the aligner later from Settings'
fi

# Prefer an existing uv; otherwise the pinned local copy; otherwise download that copy. A real run
# only keeps a candidate that actually runs and is the pinned version (see
# --plan-only in the header).
UV=''
if command -v uv >/dev/null 2>&1 && { [ "$PLAN_ONLY" -eq 1 ] || { uv_runs "$(command -v uv)" && uv_is_pinned "$(command -v uv)"; }; }; then
    UV="$(command -v uv)"
elif [ -x .uv/uv ]; then
    if [ "$PLAN_ONLY" -eq 1 ] || { uv_runs "$PWD/.uv/uv" && uv_is_pinned "$PWD/.uv/uv"; }; then
        UV="$PWD/.uv/uv"
    else
        echo 'the uv copy in .uv is damaged or an older one, downloading the pinned one...'
        rm -rf .uv
    fi
fi

if [ -z "$UV" ]; then
    case "$(uname -s)" in
        Linux)  OS_TRIPLE='unknown-linux-musl' ;; # static build: no glibc version dependency
        Darwin) OS_TRIPLE='apple-darwin' ;;
        *) fail "no uv build for $(uname -s)" 'install uv (https://docs.astral.sh/uv/) and retry' ;;
    esac
    case "$(uname -m)" in
        x86_64|amd64)  ARCH='x86_64' ;;
        aarch64|arm64) ARCH='aarch64' ;;
        *) fail "no uv build for $(uname -m)" 'install uv (https://docs.astral.sh/uv/) and retry' ;;
    esac
    UV_URL="https://github.com/astral-sh/uv/releases/download/$UV_VERSION/uv-$ARCH-$OS_TRIPLE.tar.gz"
    UV_SHA256="$(uv_sha256 "$ARCH-$OS_TRIPLE")"
fi

if [ "$PLAN_ONLY" -eq 1 ]; then
    if [ -n "$UV" ]; then echo "plan: use uv at $UV"; else echo "plan: download uv $UV_VERSION from $UV_URL"; fi
    exit 0
fi

if [ -z "$UV" ]; then
    if command -v curl >/dev/null 2>&1; then
        FETCH=(curl -fsSL -o)
    elif command -v wget >/dev/null 2>&1; then
        FETCH=(wget -q -O)
    else
        fail 'uv could not be downloaded because neither curl nor wget is installed' 'install curl (or uv) and retry'
    fi
    echo "downloading uv $UV_VERSION (manages its own Python 3.11)..."
    UV_TMP="$(mktemp -d "${TMPDIR:-/tmp}/typebeat-uv.XXXXXX")" || fail 'a temporary folder for the uv download could not be created'
    trap 'rm -rf "$UV_TMP"' EXIT
    "${FETCH[@]}" "$UV_TMP/uv.tar.gz" "$UV_URL" || fail "downloading uv $UV_VERSION failed" "$RETRY_NETWORK" "${FETCH[0]} exit code $?" "$UV_URL"
    UV_SUM="$(sha256_of "$UV_TMP/uv.tar.gz")" || fail 'the uv download could not be checked because neither sha256sum nor shasum is installed' \
        'install uv (https://docs.astral.sh/uv/) and retry'
    [ "$UV_SUM" = "$UV_SHA256" ] || fail "the downloaded uv $UV_VERSION does not match its pinned sha256" "$RETRY_NETWORK" \
        "expected $UV_SHA256" "got $UV_SUM" "$UV_URL"
    mkdir -p "$UV_TMP/unpacked"
    tar -xzf "$UV_TMP/uv.tar.gz" -C "$UV_TMP/unpacked" || fail "unpacking uv $UV_VERSION failed" "$RETRY_NETWORK" "$UV_URL"
    # The tarball holds uv-<target>/uv and uvx today; search rather than assume that layout.
    UV_FOUND="$(find "$UV_TMP/unpacked" -type f -name uv | head -n 1)" || true
    [ -n "$UV_FOUND" ] || fail 'the downloaded uv archive did not contain uv' "$RETRY_NETWORK" "$UV_URL"
    mkdir -p .uv
    if ! mv -f "$UV_FOUND" .uv/uv || ! chmod +x .uv/uv; then
        fail 'uv could not be put in place' "$RETRY_PLAIN" "$PWD/.uv/uv"
    fi
    UV="$PWD/.uv/uv"
    uv_runs "$UV" || fail 'the downloaded uv does not run' "$RETRY_NETWORK" "$UV_URL"
fi
echo "using uv at $UV"

# --update on a completed install: the dependency lines again (uv leaves what is already satisfied
# alone, and torch is kept out of them) and the weights, then out. Nothing below this block runs. Unlike a full
# setup, the update reports the fused-evidence pair failing: installing it is what it is for.
if [ "$UPDATING" -eq 1 ]; then
    # The one time an update touches torch (see -Update in setup.ps1): it sees the card and cannot use it.
    if [ "$DEVICE" = 'cuda' ]; then
        echo 'checking that torch can use the GPU...'
        gpu=0
        "$PY" -W ignore -c "$GPU_CHECK" || gpu=$?
        if [ "$gpu" -ne 0 ] && [ "$gpu" -ne 3 ]; then
            echo "the installed torch cannot use this GPU, installing torch $TORCH_VERSION (~3 GB)..."
            install_torch
            write_sentinel
        fi
    fi
    echo 'updating the aligner dependencies in the existing environment...'
    # shellcheck disable=SC2086
    "$UV" pip install --python "$PY" $LOCKED --excludes "$TORCH_LOCK" $PACKAGES || fail "updating $DEPS failed" "$RETRY_NETWORK" "exit code $?; the tool's own output is above"
    provision_ffmpeg
    if [ "$COMPONENT" = 'aligner' ]; then
        install_fused_evidence || fail 'installing the fused-evidence packages failed' "$RETRY_NETWORK" 'the aligner keeps working on its version 9 path'
    fi
    [ "$DEVICE" = 'cpu' ] && install_runtime
    fetch_model_files
    echo 'lyriclab environment updated'
    exit 0
fi

echo 'creating venv with uv...'
"$UV" venv .venv --python "$PYTHON_VERSION" || fail "creating the Python $PYTHON_VERSION environment failed" "$RETRY_NETWORK" "exit code $?; the tool's own output is above"
echo "installing torch ($DEVICE), this is the big download..."
install_torch
echo 'installing aligner dependencies...'
# shellcheck disable=SC2086
"$UV" pip install --python "$PY" $LOCKED --excludes "$TORCH_LOCK" $PACKAGES || fail "installing $DEPS failed" "$RETRY_NETWORK" "exit code $?; the tool's own output is above"

[ -x "$PY" ] || fail 'the Python environment was not created' "$RETRY_PLAIN" "no $PY after uv venv"

provision_ffmpeg

echo 'verifying the installed packages import...'
"$PY" -c "import $IMPORTS" || fail 'the installed packages do not import' "$RETRY_PLAIN" "exit code $?; the tool's own output is above"

if [ "$COMPONENT" = 'aligner' ]; then
    install_fused_evidence || true
fi
[ "$DEVICE" = 'cpu' ] && install_runtime
fetch_model_files

# LAST act, after every step above checked out: the sentinel the game reads as "installed".
write_sentinel
echo 'lyriclab environment ready'
