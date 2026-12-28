# The patched osu-framework

The game does not restore `ppy.osu.Framework` from nuget.org. It restores it from `packages/` here:
the upstream osu-framework release the game is on, with the patches in `patches/` applied, packed as
`ppy.osu.Framework` at a version ppy never publishes. Everything else about the framework (its
dependencies, the native libraries, the Android package) is still the stock upstream release.

| File | What it is |
|------|------------|
| `patches/*.patch` | The patches, applied with `git apply` in file name order. |
| `patches/LICENSE` | Their licence (MIT, Copyright (c) 2026 shavitush). |
| `rebuild.sh` | Fetches the release from GitHub, applies the patches and packs the package. |
| `packages/ppy.osu.Framework.<version>.nupkg` | The package the game restores. Committed. |
| `framework-package.json` | What that package was built from: release tag and commit, patch hashes, package hash. Written by `rebuild.sh`, never by hand. |

`Directory.Build.props` adds `packages/` as a restore source for every project in this repo. It is a
per-project property rather than a `nuget.config` entry so that it also applies when another repo
restores one of our projects (the web repo's wire tests restore `typebeat.Game.csproj` from a submodule,
with the web repo's own `nuget.config`). A project of another repo that references one of ours must add
the folder to its own sources as well, conditioned on the folder existing: NuGet resolves a project's
whole package graph from that project's sources, and without the folder it silently takes the next
stock `ppy.osu.Framework` from nuget.org instead of failing.

## The patches

All four are from [lazer-but-fast](https://github.com/shavitush/lazer-but-fast) and are unmodified.

| Patch | What it does | Switched on |
|-------|--------------|-------------|
| `0005-pause-bass-device-polling` | Adds `AudioManager.PauseDevicePolling`, which skips the once-a-second audio device scan. | While the local user is playing (`OsuGame`, on `UserPlayingState`). |
| `0006-throttle-bass-amplitude` | Adds `BassAmplitudeProcessor.ThrottleUpdates`, which limits a track's level and FFT reads to 60 a second (from one per audio thread frame, 1000 a second). | At startup (`OsuGame`). |
| `0009-singlethread-post-swap-sleep` | Adds `ThreadRunner.UsePostSwapSingleThreadThrottle`: in SingleThread mode, the frame limiter sleeps after the frame is drawn instead of between collecting input and updating. | At startup (`OsuGame`). Only SingleThread mode, the default on a phone, reads it. |
| `0022-async-buffer-native-memory` | Rewrites `AsyncBufferStream` (the buffer under every track): native memory instead of a managed array the size of the file, a loaded-block counter, and waits that are signalled instead of 1 ms sleeps. | Always. |

The three switches are off in the framework itself and have no setting.

## Versions

The version is the release with its last part raised by one, then `-typebeat.N`: release `2026.1203.0`
gives `2026.1203.1-typebeat.1`, `2026.1203.1-typebeat.2` and so on. The suffix keeps it apart from
anything ppy publishes, and it sorts above the release, so `ppy.osu.Framework.Android` (which depends on
`ppy.osu.Framework` at that release or later) takes it.

**Every rebuild is a new version.** NuGet caches a package by id and version, so a machine that once
restored `2026.1203.1-typebeat.1` keeps those bytes forever, whatever is committed later under that
name. `rebuild.sh` always takes the next `N`, and refuses to write a version that is already there.

## Rebuilding

From the repo root, in bash (Git Bash on Windows works):

```sh
build/framework/rebuild.sh              # after adding, removing or changing a patch
build/framework/rebuild.sh 2026.1222.0  # moving to another osu-framework release
```

It writes the new package (and removes the old one), `framework-package.json`, the `ppy.osu.Framework`
version in `typebeat.Game/typebeat.Game.csproj` and the `ppy.osu.Framework.Android` version in
`typebeat.Android.props`. Commit all of them together.

To move to another release:

1. Check every patch still applies (`rebuild.sh` stops at the first one that does not). Rebase a patch
   that does not by hand against the new release.
2. Run `rebuild.sh <tag>`, then build and run the tests: `FrameworkPackageTest` checks that the patches,
   the package, its record and the project references agree, and that the tests ran on the committed
   package's `osu.Framework.dll`.
3. The web repo's browser build (`src/Typebeat.Play`) compiles the game against osu-framework source of
   its own; it pins that release in `src/Typebeat.Play/upstream.json` and needs the same patches.

`FRAMEWORK_REPO` points the script at another clone (a local one works), and `DOTNET` at another `dotnet`.

## Working on the framework itself

`UseLocalFramework.sh` and `UseLocalFramework.ps1` swap the package for a sibling `../osu-framework`
checkout. The game uses the switches the patches add, so apply the patches to that checkout first
(`git apply <this folder>/patches/*.patch`), or it will not compile.
