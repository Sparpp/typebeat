#!/usr/bin/env bash
# Regression test for setup.sh's uv resolution (backlog 349). Run by hand:
#
#   bash tests/test_setup_sh.sh
#
# Exit code 0 when every case passes. Nothing is downloaded: setup.sh runs from scratch copies,
# with --plan-only or, for the setup-sentinel cases (backlog 353), in full against a fake uv. A fake python3 / python3.13 / python3.11 on PATH exits 103 with a stderr line, so a
# setup.sh that still consulted the system Python would show it; fake uname binaries pick the
# platform so every per-arch tarball is checked on any host (Git Bash included).
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/fakebin" "$work/lab"
cp "$here/../setup.sh" "$work/lab/setup.sh"

for name in python3 python3.13 python3.11 python; do
    printf '#!/bin/sh\necho "No suitable Python runtime found" >&2\nexit 103\n' > "$work/fakebin/$name"
    chmod +x "$work/fakebin/$name"
done

base_path="$work/fakebin:$(dirname "$(command -v tar)"):$(dirname "$(command -v dirname)")"
failures=0

check() { # name, condition-result, output
    if [ "$2" -eq 0 ]; then echo "PASS  $1"; else echo "FAIL  $1"; printf '%s\n' "$3" | sed 's/^/      /'; failures=$((failures + 1)); fi
}

plan() { # os, arch -> runs setup.sh --plan-only with that fake uname
    printf '#!/bin/sh\ncase "$1" in -s) echo %s ;; -m) echo %s ;; esac\n' "$1" "$2" > "$work/fakebin/uname"
    chmod +x "$work/fakebin/uname"
    PATH="$base_path" bash "$work/lab/setup.sh" --plan-only 2>&1
}

version="$(sed -n "s/^UV_VERSION='\(.*\)'$/\1/p" "$here/../setup.sh")"
ps1_version="$(sed -n "s/^\$uvVersion = '\(.*\)'.*$/\1/p" "$here/../setup.ps1")"
[ -n "$version" ] && [ "$version" = "$ps1_version" ]
check "setup.sh pins the same uv as setup.ps1 ($version vs $ps1_version)" $? ""

while read -r os arch triple; do
    out="$(plan "$os" "$arch")"; rc=$?
    [ $rc -eq 0 ] && printf '%s' "$out" | grep -q "plan: download uv $version from https://github.com/astral-sh/uv/releases/download/$version/uv-$triple.tar.gz" \
        && ! printf '%s' "$out" | grep -q 'No suitable Python'
    check "no uv on $os/$arch -> downloads uv-$triple" $? "$out"
done <<'EOF'
Linux x86_64 x86_64-unknown-linux-musl
Linux aarch64 aarch64-unknown-linux-musl
Darwin x86_64 x86_64-apple-darwin
Darwin arm64 aarch64-apple-darwin
EOF

out="$(plan FreeBSD amd64)"; rc=$?
[ $rc -ne 0 ] && printf '%s' "$out" | grep -q '^setup failed: no uv build for FreeBSD'
check "unsupported OS -> one plain 'setup failed' line" $? "$out"

mkdir -p "$work/lab/.uv"; printf '#!/bin/sh\n' > "$work/lab/.uv/uv"; chmod +x "$work/lab/.uv/uv"
out="$(plan Linux x86_64)"
printf '%s' "$out" | grep -q "plan: use uv at .*/.uv/uv"
check "pinned .uv/uv present -> uses it" $? "$out"

mkdir -p "$work/uvbin"; printf '#!/bin/sh\n' > "$work/uvbin/uv"; chmod +x "$work/uvbin/uv"
out="$(PATH="$work/uvbin:$base_path" bash "$work/lab/setup.sh" --plan-only 2>&1)"
printf '%s' "$out" | grep -q "plan: use uv at $work/uvbin/uv"
check "uv on PATH -> uses it" $? "$out"

bad="$(grep -nE '^[^#]*\bpython3?(\.[0-9]+)?[[:space:]]+-m[[:space:]]+venv' "$here/../setup.sh")"
[ -z "$bad" ]
check "setup.sh never builds a venv from the system python" $? "$bad"

# ---- Setup sentinel (backlog 353): full runs against a FAKE uv, nothing downloaded. ----
# 'uv venv' writes .venv/bin/python as a script exiting 0 (every python -c step "succeeds") or,
# with FAKE_PY_BROKEN, exiting 1 (the first python step fails, as a venv without torch does).
# 'uv pip' succeeds unless FAKE_UV_FAIL_TORCH is set and the call installs torch, FAKE_UV_FAIL_DEPS
# is set and it installs a component's dependencies (soundfile), or FAKE_UV_FAIL_FUSED is set and it
# installs the fused-evidence pair (phonemizer). Every call is logged to uv-calls.txt in the lab.
# The venv python answers setup's question for the download size with FAKE_PY_SIZE, after a message on the error
# output, says what size the model files fetch is given, and fails that fetch alone under FAKE_PY_NO_WEIGHTS. '--version' answers
# FAKE_UV_VERSION, the pinned version unless a case says otherwise.
export FAKE_UV_VERSION="$version"
mkdir -p "$work/fakeuv"
cat > "$work/fakeuv/uv" <<'FAKE'
#!/bin/sh
echo "$*" >> uv-calls.txt
case "$1" in
    --version) echo "uv $FAKE_UV_VERSION" ;;
    venv)
        mkdir -p .venv/bin
        if [ -n "${FAKE_PY_BROKEN:-}" ]; then printf '#!/bin/sh\nexit 1\n'; else printf '#!/bin/sh\ncase "$*" in *ensure_model_files*) given="${2##*SETUP_SIZE=}"; echo "the fetch is given ${given%%%%;*}"; [ -z "${FAKE_PY_NO_WEIGHTS:-}" ] || exit 1 ;; *print_download_size*) [ -z "${FAKE_PY_SIZE:-}" ] || { echo "a word of the graphics runtime" >&2; echo "$FAKE_PY_SIZE"; } ;; esac\nexit 0\n'; fi > .venv/bin/python
        chmod +x .venv/bin/python ;;
    pip)
        if [ -n "${FAKE_UV_FAIL_DEPS:-}" ]; then case "$*" in *soundfile*) exit 1 ;; esac; fi
        if [ -n "${FAKE_UV_FAIL_FUSED:-}" ]; then case "$*" in *phonemizer*) exit 1 ;; esac; fi
        if [ -n "${FAKE_UV_FAIL_RUNTIME:-}" ]; then case "$*" in *onnxruntime*) exit 1 ;; esac; fi
        if [ -n "${FAKE_UV_FAIL_TORCH:-}" ]; then case "$*" in *' -r torch-'*) exit 1 ;; esac; fi ;;
esac
exit 0
FAKE
chmod +x "$work/fakeuv/uv"

new_lab() { mkdir -p "$work/$1"; cp "$here/../setup.sh" "$work/$1/setup.sh"; }
run_lab() { PATH="$work/fakeuv:$base_path" bash "$work/$1/setup.sh" 2>&1; }

new_lab run-ok
out="$(run_lab run-ok)"; rc=$?
content="$(cat "$work/run-ok/.venv/.typebeat-setup-ok" 2>/dev/null)"
[ $rc -eq 0 ] && printf '%s' "$out" | grep -q 'lyriclab environment ready' \
    && printf '%s\n' "$content" | grep -qx 'python=3.11' && printf '%s\n' "$content" | grep -qx 'torch=2.5.1' \
    && printf '%s\n' "$content" | grep -qx 'device=cpu' \
    && printf '%s\n' "$content" | grep -qE '^created=[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z$'
check "sentinel: a successful setup writes it" $? "$out
sentinel: $content"

# The full run installs the fused-evidence pair (aligner version 10) by its own call after the aligner
# dependencies, never with torch, and fetches the model files before the sentinel.
calls="$(cat "$work/run-ok/uv-calls.txt" 2>/dev/null)"
pips="$(printf '%s\n' "$calls" | grep '^pip install' | grep -v -- ' -r torch-')"
[ "$(printf '%s\n' "$pips" | grep -c .)" -eq 3 ] \
    && printf '%s\n' "$pips" | sed -n 1p | grep -qE ' soundfile==0\.14\.0 pyphen==0\.19\.0 num2words==0\.5\.14 tqdm==4\.70\.1 transformers==4\.49\.0 imageio-ffmpeg==0\.8\.2$' \
    && ! printf '%s\n' "$pips" | grep -q demucs \
    && printf '%s\n' "$pips" | sed -n 2p | grep -qE ' phonemizer==3\.6\.0 espeakng-loader==0\.2\.4$' \
    && printf '%s' "$out" | grep -q 'fetching the model files'
check "fused: a full setup installs the pair by its own call after the aligner dependencies" $? "$calls
$out"
locked='--require-hashes --require-build-hashes --preview-features build-dependency-hashes -c packages.lock -b packages.lock'
[ "$(printf '%s\n' "$calls" | grep -c '^pip install')" -eq 4 ] && [ "$(printf '%s\n' "$calls" | grep -cE "^pip install --python \S+ $locked ")" -eq 4 ]
check "hashes: every install, torch's too, takes only what the lock files hold" $? "$calls"
[ "$(printf '%s\n' "$pips" | grep -cF -- ' --excludes torch-cpu.lock ')" -eq 3 ]
check "hashes: every install but torch's leaves torch alone" $? "$calls"
# Then ONNX Runtime (version 14, a processor install), and the converted model's files.
printf '%s\n' "$pips" | sed -n 3p | grep -qE "onnxruntime-webgpu==1\.27\.0; \(sys_platform == 'darwin'.*onnxruntime==1\.27\.0; \(sys_platform != 'darwin'" \
    && ! printf '%s\n' "$calls" | grep -q '^pip uninstall' \
    && printf '%s' "$out" | grep -q 'fetching the model files the aligner needs, its converted model'
check "runtime: a processor setup installs ONNX Runtime last and fetches the converted model" $? "$calls
$out"

rm -f "$work/run-ok/uv-calls.txt"
out="$(run_lab run-ok)"; rc=$?
[ $rc -eq 0 ] && printf '%s' "$out" | grep -q 'already present' && ! printf '%s' "$out" | grep -q 'creating venv' \
    && [ ! -e "$work/run-ok/uv-calls.txt" ]
check "sentinel: present -> already present, nothing rebuilt" $? "$out"

# --update on that completed install (the game's Update button): both dependency calls again and the
# model files, in the venv as it stands. No venv is created, torch is not reinstalled, and the venv (a
# canary in it) and the sentinel are untouched.
update_lab() { PATH="$work/fakeuv:$base_path" bash "$work/$1/setup.sh" --update 2>&1; }
before="$(cat "$work/run-ok/.venv/.typebeat-setup-ok")"
echo 'the existing environment' > "$work/run-ok/.venv/canary.txt"
out="$(update_lab run-ok)"; rc=$?
calls="$(cat "$work/run-ok/uv-calls.txt" 2>/dev/null)"
pips="$(printf '%s\n' "$calls" | grep '^pip install')"
[ $rc -eq 0 ] && printf '%s' "$out" | grep -q 'lyriclab environment updated' \
    && printf '%s' "$out" | grep -q 'fetching the model files' && printf '%s' "$out" | grep -q 'provisioning ffmpeg' \
    && ! printf '%s' "$out" | grep -qE 'creating venv|already present' \
    && [ "$(printf '%s\n' "$pips" | grep -c .)" -eq 3 ] && printf '%s\n' "$pips" | sed -n 1p | grep -qE 'imageio-ffmpeg==0\.8\.2$' \
    && printf '%s\n' "$pips" | sed -n 2p | grep -qE ' phonemizer==3\.6\.0 espeakng-loader==0\.2\.4$' \
    && printf '%s\n' "$pips" | sed -n 3p | grep -qE "onnxruntime-webgpu==1\.27\.0; .*onnxruntime==1\.27\.0; " && printf '%s' "$out" | grep -q 'its converted model' \
    && [ "$(printf '%s\n' "$calls" | grep -cE '^pip uninstall --python \S+ onnxruntime onnxruntime-webgpu$')" -eq 1 ] \
    && ! printf '%s' "$pips" | grep -q -- ' -r torch-' && ! printf '%s\n' "$calls" | grep -q '^venv' \
    && [ -f "$work/run-ok/.venv/canary.txt" ] && [ "$(cat "$work/run-ok/.venv/.typebeat-setup-ok")" = "$before" ]
check "update: --update installs both dependency calls in place, nothing rebuilt" $? "$calls
$out"

# The size in the line about the model files is what the aligner says a new install downloads, version 15's where it
# says nothing or anything but a size; what it prints beside it is shown, and the fetch is given the answer.
line='fetching the model files the aligner needs, its converted model (about'
sizes=''
while IFS='|' read -r says want given; do
    out="$(FAKE_PY_SIZE="$says" update_lab run-ok)"; rc=$?
    printf '%s\n' "$out" | grep -qxF "the fetch is given '$given'" || sizes="$sizes [$says: the fetch is not given '$given']"
    [ $rc -eq 0 ] && printf '%s\n' "$out" | grep -qxF "$line $want the first time)..." || sizes="$sizes [$says]"
    [ -z "$says" ] || printf '%s\n' "$out" | grep -qx 'a word of the graphics runtime' || sizes="$sizes [$says: its message is not shown]"
done <<'EOF3'
|2.3 GB|
2.3 GB|2.3 GB|2.3 GB
590 MB|590 MB|590 MB
1.2 GB|1.2 GB|1.2 GB
Traceback|2.3 GB|
EOF3
[ -z "$sizes" ]
check "sizes: the aligner's converted model, as the aligner says it" $? "wrong for$sizes
$out"

# Model files that cannot be fetched are one WARNING line, never a failure.
out="$(FAKE_PY_NO_WEIGHTS=1 update_lab run-ok)"; rc=$?
[ $rc -eq 0 ] && printf '%s' "$out" | grep -q '^WARNING: the model files could not all be fetched' \
    && printf '%s' "$out" | grep -q 'lyriclab environment updated'
check "update: model files that cannot be fetched only warn" $? "$out"

# ONNX Runtime that cannot be installed is a WARNING in an update too: the update succeeds on the
# published model and fetches its files.
out="$(FAKE_UV_FAIL_RUNTIME=1 update_lab run-ok)"; rc=$?
[ $rc -eq 0 ] && printf '%s' "$out" | grep -q 'lyriclab environment updated' \
    && printf '%s' "$out" | grep -q '^WARNING: ONNX Runtime could not be installed' \
    && ! printf '%s' "$out" | grep -q 'its converted model' && printf '%s' "$out" | grep -q 'fetching the model files the aligner needs'
check "runtime: an update without ONNX Runtime still succeeds, on the published model" $? "$out"

# A failed update keeps the completed install, whichever call failed: exit 1 with the usual
# sentence, the venv and its sentinel left as they were (the aligner keeps working).
while read -r var says; do
    out="$(env "$var=1" PATH="$work/fakeuv:$base_path" bash "$work/run-ok/setup.sh" --update 2>&1)"; rc=$?
    [ $rc -eq 1 ] && printf '%s' "$out" | grep -q "^setup failed: $says" \
        && [ -f "$work/run-ok/.venv/canary.txt" ] && [ "$(cat "$work/run-ok/.venv/.typebeat-setup-ok")" = "$before" ]
    check "update: a failed --update ($var) keeps the venv and its sentinel" $? "$out"
done <<'EOF2'
FAKE_UV_FAIL_DEPS updating the aligner dependencies failed
FAKE_UV_FAIL_FUSED installing the fused-evidence packages failed
EOF2

# cuda: the torch build that covers the RTX 50 series, and an update that replaces torch only when it
# cannot compute on the card (a python that fails the check stands in for that).
new_lab run-cuda
cuda_lab() { PATH="$work/fakeuv:$base_path" bash "$work/run-cuda/setup.sh" cuda "$@" 2>&1; }
cuda_sentinel="$work/run-cuda/.venv/.typebeat-setup-ok"
torch_line='--index https://download.pytorch.org/whl/cu128 --index-strategy unsafe-best-match -r torch-cuda.lock'
out="$(cuda_lab)"; rc=$?
[ $rc -eq 0 ] && [ "$(grep -cF -- "$torch_line" "$work/run-cuda/uv-calls.txt")" -eq 1 ] \
    && grep -qx 'torch=2.7.1' "$cuda_sentinel" && grep -qx 'device=cuda' "$cuda_sentinel"
check "cuda: a full setup installs torch 2.7.1 with CUDA 12.8" $? "$out"
! grep -q onnxruntime "$work/run-cuda/uv-calls.txt" && ! printf '%s' "$out" | grep -q 'its converted model' \
    && printf '%s' "$out" | grep -q 'fetching the model files the aligner needs'
check "runtime: a GPU setup installs no ONNX Runtime and fetches the published model" $? "$out"

sed 's/torch=2.7.1/torch=2.5.1/' "$cuda_sentinel" > "$work/old-sentinel"; cp "$work/old-sentinel" "$cuda_sentinel"
rm -f "$work/run-cuda/uv-calls.txt"
out="$(cuda_lab --update)"; rc=$?
[ $rc -eq 0 ] && ! grep -q -- ' -r torch-' "$work/run-cuda/uv-calls.txt" && cmp -s "$work/old-sentinel" "$cuda_sentinel"
check "cuda: --update leaves a torch that works on the card alone" $? "$out"

printf '#!/bin/sh\ncase "$*" in *cuda*) exit 1 ;; esac\nexit 0\n' > "$work/run-cuda/.venv/bin/python"
rm -f "$work/run-cuda/uv-calls.txt"
out="$(cuda_lab --update)"; rc=$?
[ $rc -eq 0 ] && [ "$(grep -cF -- "$torch_line" "$work/run-cuda/uv-calls.txt")" -eq 1 ] && grep -qx 'torch=2.7.1' "$cuda_sentinel"
check "cuda: --update replaces a torch that cannot use the card" $? "$out"

out="$(FAKE_UV_FAIL_TORCH=1 cuda_lab --update)"; rc=$?
[ $rc -eq 1 ] && printf '%s' "$out" | grep -q '^setup failed: installing torch failed' && [ -f "$cuda_sentinel" ]
check "cuda: an update whose torch download fails keeps the install" $? "$out"

# The pair is optional in a full setup: when it cannot be installed (no espeakng-loader wheel for the
# platform) the setup still completes, says so in one WARNING line, and still fetches the model
# files (none of them needs the pair to download).
new_lab run-no-fused
out="$(FAKE_UV_FAIL_FUSED=1 run_lab run-no-fused)"; rc=$?
[ $rc -eq 0 ] && printf '%s' "$out" | grep -q 'lyriclab environment ready' && [ -f "$work/run-no-fused/.venv/.typebeat-setup-ok" ] \
    && printf '%s' "$out" | grep -q '^WARNING: the fused-evidence packages could not be installed' \
    && printf '%s' "$out" | grep -q 'fetching the model files'
check "fused: a full setup without the pair still completes" $? "$out"

# ONNX Runtime is optional the same way (no wheel for the platform): the setup completes, says so,
# and fetches the published model instead of the converted one.
new_lab run-no-runtime
out="$(FAKE_UV_FAIL_RUNTIME=1 run_lab run-no-runtime)"; rc=$?
[ $rc -eq 0 ] && printf '%s' "$out" | grep -q 'lyriclab environment ready' && [ -f "$work/run-no-runtime/.venv/.typebeat-setup-ok" ] \
    && printf '%s' "$out" | grep -q '^WARNING: ONNX Runtime could not be installed' \
    && ! printf '%s' "$out" | grep -q 'its converted model' && printf '%s' "$out" | grep -q 'fetching the model files the aligner needs'
check "runtime: a full setup without ONNX Runtime still completes, on the published model" $? "$out"

# --update with no completed install is an ordinary full setup.
# The Demucs component (aligner version 12): one package line, Demucs's, with none of the aligner's
# and no fused pair; its own model files; and the component in its sentinel.
new_lab run-demucs
out="$(PATH="$work/fakeuv:$base_path" bash "$work/run-demucs/setup.sh" --component=demucs 2>&1)"; rc=$?
calls="$(cat "$work/run-demucs/uv-calls.txt" 2>/dev/null)"
pips="$(printf '%s\n' "$calls" | grep '^pip install' | grep -v -- ' -r torch-')"
[ $rc -eq 0 ] && printf '%s' "$out" | grep -q 'lyriclab environment ready' \
    && [ "$(printf '%s\n' "$pips" | grep -c .)" -eq 2 ] \
    && printf '%s\n' "$pips" | grep -qE ' demucs==4\.0\.1 soundfile==0\.14\.0 tqdm==4\.70\.1 imageio-ffmpeg==0\.8\.2$' \
    && ! printf '%s\n' "$calls" | grep -qE 'pyphen|transformers|phonemizer' \
    && printf '%s' "$out" | grep -q 'fetching the model files Demucs needs' \
    && grep -qx 'component=demucs' "$work/run-demucs/.venv/.typebeat-setup-ok"
check "demucs: --component=demucs installs Demucs alone, none of the aligner's packages" $? "$calls
$out"
printf '%s\n' "$pips" | sed -n 2p | grep -qE " onnxruntime-webgpu==1\.27\.0; \(sys_platform == 'darwin' and platform_machine == 'arm64'\) or \(sys_platform == 'linux' and platform_machine == 'x86_64'\)$" \
    && printf '%s' "$out" | grep -qF 'fetching the model files Demucs needs (~260 MB)'
check "demucs: a processor install adds the WebGPU build alone and fetches the converted network" $? "$calls
$out"
sizes=''
while IFS='|' read -r says want; do
    out="$(FAKE_PY_SIZE="$says" PATH="$work/fakeuv:$base_path" bash "$work/run-demucs/setup.sh" --component=demucs --update 2>&1)"; rc=$?
    [ $rc -eq 0 ] && printf '%s\n' "$out" | grep -qxF "fetching the model files Demucs needs ($want)..." || sizes="$sizes [$says]"
done <<'EOF4'
|~260 MB
260 MB|~260 MB
84 MB|84 MB the first time
EOF4
[ -z "$sizes" ]
check "sizes: Demucs's models, as the aligner says it" $? "wrong for$sizes
$out"
new_lab run-demucs-cuda
out="$(PATH="$work/fakeuv:$base_path" bash "$work/run-demucs-cuda/setup.sh" cuda --component=demucs 2>&1)"; rc=$?
[ $rc -eq 0 ] && ! grep -q onnxruntime "$work/run-demucs-cuda/uv-calls.txt" && ! printf '%s' "$out" | grep -qF '~260 MB' \
    && printf '%s' "$out" | grep -q 'fetching the model files Demucs needs'
check "demucs: an NVIDIA install gets no ONNX Runtime and no converted network" $? "$out"

out="$(FAKE_UV_FAIL_DEPS=1 PATH="$work/fakeuv:$base_path" bash "$work/run-demucs/setup.sh" --component=demucs --update 2>&1)"; rc=$?
[ $rc -eq 1 ] && printf '%s' "$out" | grep -q '^setup failed: updating the Demucs dependencies failed; check your internet connection and retry, or install Demucs later from Settings' \
    && [ -f "$work/run-demucs/.venv/.typebeat-setup-ok" ]
check "demucs: a failed --update names Demucs and keeps the install" $? "$out"

new_lab run-update-fresh
out="$(update_lab run-update-fresh)"; rc=$?
[ $rc -eq 0 ] && printf '%s' "$out" | grep -q 'creating venv' && printf '%s' "$out" | grep -q 'lyriclab environment ready' \
    && [ -f "$work/run-update-fresh/.venv/.typebeat-setup-ok" ]
check "update: --update without a sentinel runs the full setup" $? "$out"

new_lab run-stale
mkdir -p "$work/run-stale/.venv/bin"
printf '#!/bin/sh\nexit 0\n' > "$work/run-stale/.venv/bin/python"; chmod +x "$work/run-stale/.venv/bin/python"
echo 'from the broken install' > "$work/run-stale/.venv/canary.txt"
out="$(run_lab run-stale)"; rc=$?
[ $rc -eq 0 ] && printf '%s' "$out" | grep -q 'removing an incomplete environment' \
    && [ ! -e "$work/run-stale/.venv/canary.txt" ] && [ -f "$work/run-stale/.venv/.typebeat-setup-ok" ]
check "sentinel: a sentinel-less venv is removed and rebuilt" $? "$out"

new_lab run-torch-fails
out="$(FAKE_UV_FAIL_TORCH=1 run_lab run-torch-fails)"; rc=$?
[ $rc -eq 1 ] && printf '%s' "$out" | grep -q '^setup failed: installing torch failed' && [ ! -e "$work/run-torch-fails/.venv" ]
check "sentinel: absent, and the venv removed, when torch fails to install" $? "$out"

new_lab run-python-broken
out="$(FAKE_PY_BROKEN=1 run_lab run-python-broken)"; rc=$?
[ $rc -eq 1 ] && printf '%s' "$out" | grep -q '^setup failed:' && [ ! -e "$work/run-python-broken/.venv" ]
check "sentinel: absent, and the venv removed, when the venv python fails" $? "$out"

# ---- The pinned uv (G2-018): a uv on PATH at another version is passed over for the pinned copy,
# and a downloaded archive whose sha256 is not the pinned one is never unpacked. ----
new_lab run-uv-other-version
mkdir -p "$work/olduv" "$work/run-uv-other-version/.uv"
printf '#!/bin/sh\necho "uv 0.4.0"\n' > "$work/olduv/uv"; chmod +x "$work/olduv/uv"
cp "$work/fakeuv/uv" "$work/run-uv-other-version/.uv/uv"
printf '#!/bin/sh\ncase "$1" in -s) echo Linux ;; -m) echo x86_64 ;; esac\n' > "$work/fakebin/uname"; chmod +x "$work/fakebin/uname"
out="$(PATH="$work/olduv:$base_path" bash "$work/run-uv-other-version/setup.sh" 2>&1)"; rc=$?
[ $rc -eq 0 ] && printf '%s' "$out" | grep -q "uv at $work/olduv/uv is not the pinned $version (uv 0.4.0)" \
    && printf '%s' "$out" | grep -q "^using uv at $work/run-uv-other-version/.uv/uv$" \
    && printf '%s' "$out" | grep -q 'lyriclab environment ready'
check "uv: a uv on PATH at another version is passed over for the pinned copy" $? "$out"

# So is an older copy in .uv: it is dropped and the pinned one downloaded (a curl that fails ends the run there).
new_lab run-uv-old-copy
mkdir -p "$work/run-uv-old-copy/.uv"; cp "$work/olduv/uv" "$work/run-uv-old-copy/.uv/uv"
printf '#!/bin/sh\nexit 22\n' > "$work/fakebin/curl"; chmod +x "$work/fakebin/curl"
out="$(PATH="$base_path" bash "$work/run-uv-old-copy/setup.sh" 2>&1)"; rc=$?; rm "$work/fakebin/curl"
[ $rc -eq 1 ] && printf '%s' "$out" | grep -q "^setup failed: downloading uv $version failed" && [ ! -e "$work/run-uv-old-copy/.uv" ]
check "uv: an older copy in .uv is replaced by the pinned one" $? "$out"

# A fake curl "downloads" an archive that is not uv's; nothing is unpacked and no .uv/uv appears.
new_lab run-uv-bad-sum
mkdir -p "$work/fakecurl"
printf '#!/bin/sh\necho "not the uv archive" > "$3"\n' > "$work/fakecurl/curl"; chmod +x "$work/fakecurl/curl"
out="$(PATH="$work/fakecurl:$base_path" bash "$work/run-uv-bad-sum/setup.sh" 2>&1)"; rc=$?
[ $rc -eq 1 ] && printf '%s' "$out" | grep -q "^setup failed: the downloaded uv $version does not match its pinned sha256" \
    && printf '%s' "$out" | grep -q "detail: expected $(sed -n 's/^ *x86_64-unknown-linux-musl) *echo .\([0-9a-f]\{64\}\).*$/\1/p' "$here/../setup.sh")" \
    && [ ! -e "$work/run-uv-bad-sum/.uv" ]
check "uv: a download whose sha256 is not the pinned one fails before unpacking" $? "$out"

# Every archive either script can download has a pinned sha256 (64 hex digits).
missing=''
for triple in x86_64-unknown-linux-musl aarch64-unknown-linux-musl x86_64-apple-darwin aarch64-apple-darwin; do
    grep -qE "^ *$triple\) *echo '[0-9a-f]{64}' ;;$" "$here/../setup.sh" || missing="$missing setup.sh:$triple"
done
grep -qE "^[\$]uvSha256 = '[0-9a-f]{64}'\$" "$here/../setup.ps1" || missing="$missing setup.ps1"
[ -z "$missing" ]
check "uv: every downloadable archive has a pinned sha256" $? "missing:$missing"

# Both scripts say the same about the model files and ask for the size the same way: setup.ps1's code is setup.sh's
# once its own spelling of the call and of the variables is taken for the other's.
about_files() {
    grep -vE '^[[:space:]]*#' "$1" | tr -d "\"\$()'" | sed 's/Get-DownloadSize/download_size/; s/modelSet/model_set/; s/if size { size } else { \([0-9.]* [MG]B\) }/{size:-\1}/' \
        | grep -oE 'fetching the model files .*\.\.\.|download_size model_set|align_lyrics\.(print_download_size|SETUP_SIZE=size|ensure_model_filescomponent=model_set)' | sort -u
}
[ "$(about_files "$here/../setup.sh")" = "$(about_files "$here/../setup.ps1")" ] && [ "$(about_files "$here/../setup.sh" | grep -c .)" -eq 8 ]
check "sizes: setup.ps1 says and asks what setup.sh does" $? "$(about_files "$here/../setup.sh")
---
$(about_files "$here/../setup.ps1")"

# The failure cleanup removes the sentinel with the venv, so the runs above cannot see WHERE it is
# written; the ordering protects against a run KILLED part way (the game kills the process on
# cancel, and no cleanup runs). Pinned statically: inside .venv, after the last uv/python command,
# with only the final message after it.
code="$(grep -vE '^[[:space:]]*(#|$)' "$here/../setup.sh")"
write="$(printf '%s\n' "$code" | grep -nE '^[[:space:]]*write_sentinel$' | tail -n 1 | cut -d: -f1)"
last_native="$(printf '%s\n' "$code" | grep -nE '^[[:space:]]*("\$(UV|PY)"|(install_torch|install_fused_evidence|fetch_model_files)( |$))' | tail -n 1 | cut -d: -f1)"
after="$(printf '%s\n' "$code" | sed -n "$((${write:-0} + 1)),\$p")"
printf '%s\n' "$code" | grep -q "^SENTINEL='\.venv/" && [ -n "$write" ] && [ -n "$last_native" ] \
    && [ "$write" -gt "$last_native" ] && [ "$after" = "echo 'lyriclab environment ready'" ]
check "sentinel: inside .venv, written after the last native command, then only the final message" $? "write=$write last_native=$last_native after:
$after"

if [ $failures -ne 0 ]; then echo "$failures case(s) failed"; exit 1; fi
echo 'all setup.sh cases passed'
