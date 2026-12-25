# One-time environment setup for the vendored lyriclab aligner (see README.md).
# Creates .venv beside this script with the pinned dependency set. The game runs this from the
# "install local auto-aligner" action (settings / first-run setup); it can also be run by hand.
# torch is pinned per device: 2.5.1 for the CPU, 2.7.1 for NVIDIA (the CUDA 12.8 build is the one
# that runs on every card from the GTX 900 series to the RTX 50 series; 2.5.1's CUDA builds stop
# before the RTX 50 series and torch 2.8's CUDA 12.8 build drops the oldest ones). Both load
# Demucs's checkpoint. Python 3.11 pinned for wheel coverage.
#
# Always uv, never the player's own Python. uv (on PATH, else a pinned copy in .uv\, else that
# pinned copy downloaded now: a single static binary, ~15 MB, no admin, no PATH changes) fetches a
# managed CPython 3.11 by itself, so whatever Python the player has installed, or none, is
# irrelevant. Do NOT "fix" a Python-version problem by accepting a range of system Pythons:
# torch 2.5.1 publishes wheels for CPython 3.9 to 3.12 only, so a 3.13/3.14 venv can never
# install it, while the uv-managed 3.11 works on every machine.
#
# Windows PowerShell 5.1 landmine (backlog 349): under $ErrorActionPreference = 'Stop', a native
# command whose stderr is REDIRECTED ('2>$null', '2>&1', piping stderr) turns each stderr line
# into a terminating NativeCommandError. The old 'py -3.11' probe died that way for every player
# with a non-3.11 Python, before it ever reached the uv download. Native commands here run with
# stderr NOT redirected (it passes straight through to the game's log, which is safe even when
# the game captures both streams: uv writes its progress there) and are judged by $LASTEXITCODE;
# if a probe is ever needed again, run it through 'cmd /c "... >nul 2>nul"'.
# tests\test_setup_ps1.ps1 pins this with a fake py that writes to stderr and exits 103.
#
# Setup sentinel (backlog 353): the LAST act of a fully successful run writes
# .venv\.typebeat-setup-ok (the pinned Python and torch versions, the device and a UTC timestamp).
# The game treats the aligner as installed only when that file exists beside the venv's python, so
# a run that died or was killed part way (before 349 a failed torch install could still leave a
# python.exe behind) reads as "needs repair" instead of "installed". Nothing may be added after the
# sentinel write except the final message; tests\test_setup_ps1.ps1 pins the ordering. A .venv
# WITHOUT the sentinel is treated as incomplete and rebuilt from scratch. (The game probes such a
# venv's imports first and writes the sentinel itself when they load, so it only hands this script
# a venv that is actually broken; a by-hand run simply rebuilds.)
#
# The pinned uv is checked twice: a uv on PATH or in .uv\ is used only when it reports $uvVersion
# (otherwise the pinned one is downloaded), and the downloaded zip is unpacked only when its sha256 is $uvSha256 (the
# release's own .sha256 file). Both change with $uvVersion, as do setup.sh's.
#
# -Component aligner (default) | demucs (aligner version 12): which INSTALL this folder becomes.
#          Since version 12 the aligner reads the full mix and no longer needs Demucs, so the two
#          are installed apart, each in a folder of its own (the game keeps one for each): the
#          aligner's packages and its model, or Demucs and its model (htdemucs, 84 MB) for the
#          editor's vocals waveform and an import's isolated vocals. Both build the same Python and
#          torch, and each writes the sentinel below for itself.
# -Device cpu  (default): CPU-only torch wheels (~200 MB download).
# -Device cuda: CUDA 12.8 torch wheels (~3 GB download) - alignment runs on an NVIDIA GPU
#               (align_lyrics.py --device cuda). Requires a reasonably recent NVIDIA driver.
# -PlanOnly: print which uv would be used (or downloaded) and exit without changing anything.
#            Test seam for tests\test_setup_ps1.ps1. It decides by presence alone; a real run
#            also checks that the chosen uv answers --version and falls through to the next
#            candidate when it does not, so a stale uv on PATH or a half-extracted .uv\ copy
#            heals instead of failing every retry the same way.
# -Update: on a COMPLETED install (the sentinel present), bring the existing venv up to this
#          script's dependency set in place (the aligner dependencies, then the fused-evidence
#          pair, then the model files), then exit. The torch line is not re-run and the venv and
#          sentinel are never removed, so it costs a few small downloads at most, plus any model
#          file not yet in place (the 1.2 GB letter model on an install that never aligned). The one
#          exception: with -Device cuda, a torch that sees the card and cannot compute on it (one
#          installed before the pin covered that card) is replaced by the pinned one. This is how the
#          game's Update button gives an existing install the packages a newer aligner adds. A
#          failure exits 1 with the usual sentence but leaves the install as it was: the aligner
#          still runs (version 10 runs its version 9 path without the pair). Without a sentinel,
#          -Update is an ordinary full setup.
#
# Fused evidence (aligner version 10, its English path): phonemizer and espeakng-loader are
# installed by their OWN uv call after the required set, best effort, and are deliberately NOT in
# the import check below, which is what gates the sentinel. The aligner falls back to its version 9
# path when they are missing, so a platform with no espeakng-loader wheel (or a resolver that
# rejects them) still gets a working aligner instead of a failed setup.
#
# ONNX Runtime (aligner version 14, processor installs only): runs the converted timing model, on the
# graphics card through WebGPU where its build has that (here: Windows x64, as uv sees the venv's own
# Python; the plain build on anything else), else on the processor. An update first takes out either
# build already there, as the two cannot share a venv. Installed by its own uv call, best effort like the
# fused-evidence pair and likewise NOT in the import check: without it the aligner runs the published
# model in PyTorch, as version 13 did. When it went in, the model files fetched are the converted ones
# (the component's "aligner-onnx" set) and not the published 2.3 GB weights; weights an older install
# left are deleted as soon as the converted files are in place and checked, and kept when they are not.
# A Demucs install on the processor gets the WebGPU build alone (the first line of the pair), since
# its converted network is only worth running on a graphics card; where the build went in, it also
# fetches that network beside the published model (the "demucs-onnx" set, about 174 MB more).
#
# Model files: the component's checkpoints (the aligner's version 12 model, 2.3 GB; Demucs's
# htdemucs, 84 MB) are fetched by align_lyrics.ensure_model_files into torch hub's checkpoint dir,
# from type!beat's own mirror first and the original hosts second, each checked against its full
# sha256 (the table, URLs and hashes live in align_lyrics.py alone, MODEL_FILES and
# MODEL_COMPONENTS). Best effort like the pair: a failure is one WARNING line, and the first run
# that needs a file fetches it the same way.
#
# Failure output: one plain sentence on stderr that starts "setup failed:", says what failed and
# what the player can do (retry, check the connection, or install later from Settings), then the
# raw detail on a few following lines. The game keeps only the last lines of the output for its
# log, so the sentence comes first and the detail stays short enough not to push it out; the
# failing tool's own output (a uv resolver error, a pip traceback) is already printed above it.
#
# ffmpeg: align_lyrics.py shells out to an `ffmpeg` on PATH for audio decode. Most machines
# don't have one, so the imageio-ffmpeg wheel's bundled static build is copied into the venv's
# Scripts dir as ffmpeg.exe; the game prepends that dir to PATH when it runs the aligner.

param(
    [ValidateSet('cpu', 'cuda')]
    [string]$Device = 'cpu',
    [ValidateSet('aligner', 'demucs')]
    [string]$Component = 'aligner',
    [switch]$PlanOnly,
    [switch]$Update
)

$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1's Invoke-WebRequest progress bar slows downloads by an order of magnitude.
$ProgressPreference = 'SilentlyContinue'
Set-Location $PSScriptRoot

$uvVersion = '0.13.13'
$uvUrl = "https://github.com/astral-sh/uv/releases/download/$uvVersion/uv-x86_64-pc-windows-msvc.zip"
$uvSha256 = 'b656d0fee47bfac6d2656743c74131b248aaadcfa7359fa0b0c05b07d8ed576a'
$pythonVersion = '3.11'
$torchVersion = if ($Device -eq 'cuda') { '2.7.1' } else { '2.5.1' }
$torchIndex = if ($Device -eq 'cuda') { 'https://download.pytorch.org/whl/cu128' } else { 'https://download.pytorch.org/whl/cpu' }
# Exits 0 when torch computes on the card, 3 when it sees no card at all, anything else when it sees one it cannot use.
$gpuCheck = "import sys, torch; sys.exit(3 if not torch.cuda.is_available() else 0 if float((torch.ones(8, device='cuda') * 2).sum()) == 16 else 1)"
$sentinel = '.venv\.typebeat-setup-ok'
# The required packages besides torch for each component, and the aligner's optional fused-evidence
# pair (see the header). The same lists, spelled the same way, are in setup.sh; the game's tests pin
# both. The import check is each component's own modules, never the optional pair.
$alignerPackages = 'soundfile==0.14.0 pyphen==0.19.0 num2words==0.5.14 tqdm==4.70.1 transformers==4.49.0 imageio-ffmpeg==0.8.2' -split ' '
$demucsPackages = 'demucs==4.0.1 soundfile==0.14.0 tqdm==4.70.1 imageio-ffmpeg==0.8.2' -split ' '
$fusedPackages = 'phonemizer==3.6.0 espeakng-loader==0.2.4' -split ' '
$runtimePackages = @("onnxruntime-webgpu==1.27.0; platform_machine == 'AMD64'", "onnxruntime==1.27.0; platform_machine != 'AMD64'")
# uv installs only files whose hash is in the lock files beside this script, down to what the pins above depend on
# and what a source package is built with. They change with the pins: lock\pyproject.toml in the repo says how.
$torchLock = "torch-$Device.lock"
$locked = '--require-hashes', '--require-build-hashes', '--preview-features', 'build-dependency-hashes', '-c', 'packages.lock', '-b', 'packages.lock'
$isDemucs = $Component -eq 'demucs'
$packages = if ($isDemucs) { $demucsPackages } else { $alignerPackages }
$imports = if ($isDemucs) { 'torch, torchaudio, demucs, soundfile' } else { 'torch, torchaudio, soundfile, pyphen, num2words, transformers' }
$label = if ($isDemucs) { 'Demucs' } else { 'the aligner' }
$deps = if ($isDemucs) { 'the Demucs dependencies' } else { 'the aligner dependencies' }
# True while -Update refreshes a completed install, which a failure must leave in place.
$updating = $false
$py = '.venv\Scripts\python.exe'

# What the player can do about a failure. Anything that downloads can fail on the network; the
# rest can only be retried. Either way the game's Settings page offers the install again later.
$retryNetwork = "check your internet connection and retry, or install $label later from Settings"
$retryPlain = "retry, or install $label later from Settings"

# The failure report (see the header): the sentence, then up to five lines of raw detail, on
# stderr. Drops any half-built venv so the next attempt starts clean (the sentinel is inside
# .venv, so it can never outlive a failed run), then exits 1. Under -Update the venv is a
# completed install that still works, so it is kept.
function Stop-Setup([string]$what, [string]$advice = $retryPlain, [string[]]$detail = @()) {
    [Console]::Error.WriteLine("setup failed: $what; $advice.")
    $lines = @($detail | ForEach-Object { "$_" -split "`r?`n" } | Where-Object { $_.Trim() -ne '' })
    foreach ($line in ($lines | Select-Object -First 5)) { [Console]::Error.WriteLine("  detail: $($line.Trim())") }
    if (-not $PlanOnly -and -not $updating -and (Test-Path '.venv')) {
        try { Remove-Item '.venv' -Recurse -Force -ErrorAction Stop } catch { }
    }
    exit 1
}

# Runs a native command (stderr not redirected, see the header) and fails the setup on a
# non-zero exit code.
function Invoke-Native([string]$what, [string]$advice, [scriptblock]$command) {
    & $command
    if ($LASTEXITCODE -ne 0) { Stop-Setup $what $advice "exit code $LASTEXITCODE; the tool's own output is above" }
}

# An update calls this too, or the venv keeps the ffmpeg.exe of an older imageio-ffmpeg. That one still runs, so there it may fail.
function Copy-Ffmpeg {
    Write-Output 'provisioning ffmpeg into the venv...'
    & $py -c "import imageio_ffmpeg, shutil; shutil.copy(imageio_ffmpeg.get_ffmpeg_exe(), r'.venv\Scripts\ffmpeg.exe')"
}

# True when $exe runs and answers --version. Its output (the version line) passes through to the
# log; a file that is not a runnable program throws, which counts as "does not run".
function Test-Uv([string]$exe) {
    try {
        # Captured, then shown with Write-Host, so the function returns only the verdict.
        $version = & $exe --version
        $ok = $LASTEXITCODE -eq 0
        Write-Host "uv at ${exe}: $version (exit code $LASTEXITCODE)"
        return $ok
    } catch {
        # The first line only, without the "At <script>:<line> char:<n>" position PowerShell
        # appends to it: the game keeps just the last few lines of the output for its log.
        $reason = (($_.Exception.Message -split "`r?`n")[0] -replace '\s*At .*:\d+ char:\d+.*$', '').Trim()
        Write-Host "uv at $exe does not run: $reason"
        return $false
    }
}

# True when $exe reports the pinned $uvVersion ("uv 0.13.13", perhaps with a build note after it);
# says so when it does not, for the log. Only asked of a uv that Test-Uv found running.
function Test-UvPinned([string]$exe) {
    try {
        $version = "$(& $exe --version)".Trim()
    } catch {
        return $false
    }
    if ($version -eq "uv $uvVersion" -or $version.StartsWith("uv $uvVersion ")) { return $true }
    Write-Host "uv at $exe is not the pinned $uvVersion ($version)"
    return $false
}

# Torch and what it depends on. "unsafe" is about an index offering its own build of a package that belongs to
# another one: here the hashes decide what goes in, whichever index it comes from.
function Install-Torch {
    Invoke-Native 'installing torch failed' $retryNetwork { & $uvExe pip install --python $py $locked --index $torchIndex --index-strategy unsafe-best-match -r $torchLock }
}

# The sentinel the game reads as "installed".
function Write-Sentinel {
    $stamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    [IO.File]::WriteAllText((Join-Path $PSScriptRoot $sentinel), "python=$pythonVersion`ntorch=$torchVersion`ndevice=$Device`ncomponent=$Component`ncreated=$stamp`n")
}

# The fused-evidence pair. Best effort (see the header): a failure is one WARNING line, and
# $fusedInstalled says whether the packages went in.
$fusedInstalled = $false
function Install-FusedEvidence {
    Write-Output 'installing the fused-evidence packages...'
    & $uvExe pip install --python $py $locked --excludes $torchLock $fusedPackages
    if ($LASTEXITCODE -ne 0) {
        Write-Output "WARNING: the fused-evidence packages could not be installed (exit code $LASTEXITCODE); the aligner runs its version 9 path without them"
        return
    }
    $script:fusedInstalled = $true
}

# ONNX Runtime (see the header). Best effort: a failure is one WARNING line, and $runtimeInstalled says
# whether it went in, which decides the model files fetched next.
$runtimeInstalled = $false
function Install-Runtime {
    if ($updating) {
        Write-Output 'removing the old ONNX Runtime...'
        & $uvExe pip uninstall --python $py onnxruntime onnxruntime-webgpu
    }
    Write-Output 'installing ONNX Runtime...'
    $runtimeList = if ($isDemucs) { @($runtimePackages[0]) } else { $runtimePackages }
    & $uvExe pip install --python $py $locked --excludes $torchLock $runtimeList
    if ($LASTEXITCODE -ne 0) {
        $without = if ($isDemucs) { 'Demucs runs on the processor' } else { 'the aligner runs the published model in PyTorch' }
        Write-Output "WARNING: ONNX Runtime could not be installed (exit code $LASTEXITCODE); $without"
        return
    }
    if ($isDemucs) {
        # Demucs's line has no build for every platform: whether one went in is asked of the venv.
        & $py -c "import importlib.util, sys; sys.exit(0 if importlib.util.find_spec('onnxruntime') else 1)"
        $script:runtimeInstalled = $LASTEXITCODE -eq 0
        return
    }
    $script:runtimeInstalled = $true
}

# What a new install of model file set $modelSet downloads, as the aligner words it ("590 MB"), or nothing when it does
# not say: its switches decide, and asking may open the graphics card, whose messages are shown as they come. The fetch
# is given the answer, so that it does not ask again.
function Get-DownloadSize([string]$modelSet) {
    & $py -c "import align_lyrics; align_lyrics.print_download_size('$modelSet')" | Where-Object { $_ -match '^[0-9.]+ [MG]B$' } | Select-Object -Last 1
}

# The model files through the aligner's own ensure_model_files (see the header), each one hashed in
# full, so a file already in place is kept and a damaged one is replaced. Best effort: one WARNING
# line on failure, after which the first import that needs a file fetches it itself.
function Get-ModelFiles {
    $modelSet = if (-not $runtimeInstalled) { $Component } elseif ($isDemucs) { 'demucs-onnx' } else { 'aligner-onnx' }
    $size = if ($runtimeInstalled) { Get-DownloadSize $modelSet } else { '' }
    if ($isDemucs -and $runtimeInstalled) {
        # 84 MB: the converted network is not fetched here, only the published model, as in the next case
        if ($size -eq '84 MB') { Write-Output 'fetching the model files Demucs needs (84 MB the first time)...' }
        else { Write-Output "fetching the model files Demucs needs (~$(if ($size) { $size } else { '260 MB' }))..." }
    }
    elseif ($isDemucs) { Write-Output 'fetching the model files Demucs needs (84 MB the first time)...' }
    elseif ($runtimeInstalled) { Write-Output "fetching the model files the aligner needs, its converted model (about $(if ($size) { $size } else { '2.3 GB' }) the first time)..." }
    else { Write-Output 'fetching the model files the aligner needs (about 2.3 GB the first time)...' }
    & $py -c "import align_lyrics; align_lyrics.SETUP_SIZE='$size'; align_lyrics.ensure_model_files(component='$modelSet')"
    if ($LASTEXITCODE -ne 0) {
        Write-Output "WARNING: the model files could not all be fetched (exit code $LASTEXITCODE); the first import that needs one fetches it instead"
    }
}

# Any terminating error from here on (a failed download, a locked file, a missing cmdlet) is
# reported as the step it happened in. A trap rather than try/catch so that nothing follows the
# sentinel write but the final message (tests\test_setup_ps1.ps1 pins that ordering).
$step = 'preparing the setup'
$stepAdvice = $retryPlain
trap {
    Stop-Setup "$step failed" $stepAdvice @($_.Exception.Message, ($_.InvocationInfo.PositionMessage -split "`r?`n" | Select-Object -First 1))
}

if (-not $PlanOnly -and (Test-Path $sentinel)) {
    if (-not $Update) {
        Write-Output 'lyriclab environment already present'
        exit 0
    }
    $updating = $true
}

if (-not $PlanOnly -and -not $updating -and (Test-Path '.venv')) {
    Write-Output 'removing an incomplete environment left by an earlier setup...'
    $step = 'removing the incomplete environment left by an earlier setup'
    $stepAdvice = 'close anything that might be using the aligner folder and retry, or install the aligner later from Settings'
    Remove-Item '.venv' -Recurse -Force
}

# Prefer an existing uv; otherwise the pinned local copy; otherwise download that copy. A real
# run only keeps a candidate that actually runs and is the pinned version (see
# -PlanOnly in the header).
$step = 'looking for uv'
$stepAdvice = $retryPlain
$uvExe = $null
$uvCmd = Get-Command uv -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if ($uvCmd -and ($PlanOnly -or ((Test-Uv $uvCmd.Source) -and (Test-UvPinned $uvCmd.Source)))) {
    $uvExe = $uvCmd.Source
} elseif (Test-Path '.uv\uv.exe') {
    $pinned = (Resolve-Path '.uv\uv.exe').Path
    if ($PlanOnly -or ((Test-Uv $pinned) -and (Test-UvPinned $pinned))) {
        $uvExe = $pinned
    } else {
        Write-Output 'the uv copy in .uv is damaged or an older one, downloading the pinned one...'
        Remove-Item '.uv' -Recurse -Force
    }
}

if ($PlanOnly) {
    if ($uvExe) { Write-Output "plan: use uv at $uvExe" } else { Write-Output "plan: download uv $uvVersion from $uvUrl" }
    exit 0
}

if (-not $uvExe) {
    Write-Output "downloading uv $uvVersion (manages its own Python 3.11)..."
    $step = "downloading uv $uvVersion"
    $stepAdvice = $retryNetwork
    # GitHub requires TLS 1.2, which older .NET Framework installs do not enable by default.
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $zip = Join-Path $env:TEMP ("uv-$uvVersion-" + [Guid]::NewGuid().ToString('N') + '.zip')
    try {
        Invoke-WebRequest -UseBasicParsing -Uri $uvUrl -OutFile $zip
    } catch {
        Stop-Setup "downloading uv $uvVersion failed" $retryNetwork @($_.Exception.Message, $uvUrl)
    }
    $step = "checking uv $uvVersion"
    $uvSum = (Get-FileHash -Algorithm SHA256 -Path $zip).Hash.ToLowerInvariant()
    if ($uvSum -ne $uvSha256) {
        Remove-Item $zip -ErrorAction SilentlyContinue
        Stop-Setup "the downloaded uv $uvVersion does not match its pinned sha256" $retryNetwork @("expected $uvSha256", "got $uvSum", $uvUrl)
    }
    $step = "unpacking uv $uvVersion"
    New-Item -ItemType Directory -Force -Path '.uv' | Out-Null
    Expand-Archive -Path $zip -DestinationPath '.uv' -Force
    Remove-Item $zip -ErrorAction SilentlyContinue
    # The zip holds uv.exe at its root today; search rather than assume that layout.
    if (-not (Test-Path '.uv\uv.exe')) {
        $found = Get-ChildItem '.uv' -Recurse -Filter 'uv.exe' | Select-Object -First 1
        if (-not $found) { Stop-Setup 'the downloaded uv archive did not contain uv.exe' $retryNetwork $uvUrl }
        Move-Item $found.FullName '.uv\uv.exe' -Force
    }
    $uvExe = (Resolve-Path '.uv\uv.exe').Path
    if (-not (Test-Uv $uvExe)) { Stop-Setup 'the downloaded uv does not run' $retryNetwork $uvExe }
}
Write-Output "using uv at $uvExe"

# -Update on a completed install: the dependency lines again (uv leaves what is already satisfied
# alone, and torch is kept out of them) and the weights, then out. Nothing below this block runs. Unlike a full
# setup, the update reports the fused-evidence pair failing: installing it is what it is for.
if ($updating) {
    if ($Device -eq 'cuda') {
        Write-Output 'checking that torch can use the GPU...'
        $step = 'checking the GPU'
        & $py -W ignore -c $gpuCheck
        if ($LASTEXITCODE -notin 0, 3) {
            Write-Output "the installed torch cannot use this GPU, installing torch $torchVersion (~3 GB)..."
            $step = 'installing torch'
            $stepAdvice = $retryNetwork
            Install-Torch
            Write-Sentinel
        }
    }
    Write-Output "updating $deps in the existing environment..."
    $step = "updating $deps"
    $stepAdvice = $retryNetwork
    Invoke-Native "updating $deps failed" $retryNetwork { & $uvExe pip install --python $py $locked --excludes $torchLock $packages }
    Copy-Ffmpeg
    if (-not $isDemucs) {
        Install-FusedEvidence
        if (-not $fusedInstalled) { Stop-Setup 'installing the fused-evidence packages failed' $retryNetwork 'the aligner keeps working on its version 9 path' }
    }
    if ($Device -eq 'cpu') { Install-Runtime }
    Get-ModelFiles
    Write-Output 'lyriclab environment updated'
    exit 0
}

Write-Output 'creating venv with uv...'
$step = "creating the Python $pythonVersion environment"
Invoke-Native "creating the Python $pythonVersion environment failed" $retryNetwork { & $uvExe venv .venv --python $pythonVersion }
Write-Output "installing torch ($Device) - this is the big download..."
$step = 'installing torch'
Install-Torch
Write-Output $(if ($isDemucs) { 'installing Demucs...' } else { 'installing aligner dependencies...' })
$step = "installing $deps"
Invoke-Native "installing $deps failed" $retryNetwork { & $uvExe pip install --python $py $locked --excludes $torchLock $packages }

if (-not (Test-Path $py)) { Stop-Setup 'the Python environment was not created' $retryPlain "no $py after uv venv" }

$step = 'provisioning ffmpeg'
Invoke-Native 'provisioning ffmpeg failed' $retryPlain { Copy-Ffmpeg }

Write-Output 'verifying the installed packages import...'
$step = 'verifying the installed packages'
Invoke-Native 'the installed packages do not import' $retryPlain { & $py -c "import $imports" }

if (-not $isDemucs) { Install-FusedEvidence }
if ($Device -eq 'cpu') { Install-Runtime }
Get-ModelFiles

if ($Device -eq 'cuda') {
    Write-Output 'verifying CUDA is usable by torch...'
    & $py -W ignore -c $gpuCheck
    if ($LASTEXITCODE -ne 0) {
        Write-Output 'WARNING: torch cannot use a CUDA device here (driver too old?) - alignment will fall back to CPU'
    }
}

# LAST act, after every step above checked out: the sentinel the game reads as "installed".
$step = 'writing the setup sentinel'
Write-Sentinel
Write-Output 'lyriclab environment ready'
