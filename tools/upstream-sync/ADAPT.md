# sync/adapt: our decisions on top of the upstream sync

`sync/vendor` merges upstream osu! while keeping type!beat as it is. This
branch sits on top of it and holds the changes we choose to make because of
upstream: adopting an upstream feature type!beat had hidden, undoing an older
type!beat choice, showing something new, or keeping our other branches
building. One commit per decision.

When `sync/vendor` moves on, rebase this branch onto it.

- **`FormColourPalette` keeps no-argument constructors** for `ColourButton`
  and `ColourPickerPopover` (2026-10-05). Upstream (step 50) made a suggestions
  list required. type!beat's own swatches (freestyle colour, timing tint) don't
  offer suggestions; with the overloads, `FormColourSwatch` goes back to
  main's version and `feature/timing-tint` builds unchanged on top.
- **Avatars, profile covers and team flags use the online asset cache**
  (settles the step 82 open decision in RESOLUTIONS.md, 2026-10-05). The
  type!beat server gives each of these a new URL when it changes, so a cached
  file never hides a newer one. type!beat has no teams yet; flags assume
  future ones get new URLs too. Upstream switched the cache itself off in
  step 96, so for now this only downloads; when upstream turns it back on,
  these get it with no further change.
- **The editor's playback keys are listed in key binding settings**
  (2026-10-05). Upstream made them rebindable in step 95 (#38666): toggle
  pause, play from start, seek back/forward, seek to start/end. They work in
  type!beat's editor, so its trimmed Editor list shows them. The two
  timing-point seeks stay hidden, like the other control-point actions.
- **Skin is its own settings section again, like upstream** (2026-10-05).
  Upstream always had it separate; type!beat folded it into User Interface in
  faf82d3a ("Tidy up the settings overlay", 2026-08-10). This undoes that one
  part: Skin sits after General in the sidebar and in first-run setup.
- **No "take and upload screenshot" key** (2026-10-05). Upstream (step 158,
  ppy/osu#36133) added Shift+F12, which uploads a screenshot to
  `/api/v2/screenshots`. The type!beat server has no screenshot uploads, so
  it could only fail. Its default binding is left out, which also keeps it
  out of the key binding settings; F12 still saves a screenshot locally.
- **No TIFF decoding, and the ImageSharp advisories recorded as reviewed**
  (2026-10-17). Since the move to .NET 10 (step 103) NuGet's audit also
  checks indirect packages, and reports five advisories for the
  SixLabors.ImageSharp 3.1.11 that osu-framework pins (40 build warnings,
  over main's CI limit of 26). No 3.x release fixes them; the only fixed
  version is 4.1.2, a major version osu-framework does not use. TIFF
  decoding is switched off at startup (`ImageDecodingGuard`), which closes
  the BigTIFF endless loop a crafted beatmap image could cause. The five are
  suppressed in Directory.Build.props, each with its reason; the colour
  profile one stays open. Drop the suppressions once osu-framework moves to
  a fixed ImageSharp.
- **The Android app** (2026-12-21), osu.Android as of the last
  merged commit plus #39029 (CoreCLR on Android). docs/phones.md says how it
  works. What differs from upstream, and stays that way in a sync:
  - The app is `sh.typebeat.game`, with type!beat's icons. osu!'s are left out
    by build_vendor.py.
  - Plays are typed on the phone's own keyboard, so a play follows how the
    phone is held where upstream asks each ruleset for an orientation
    (`MobileUtils`), and none of upstream's touch settings are in: they are for
    tapping circles.
  - `OsuGame.AllowEditing` hides the editor and importing on phones.
  - `MobileUpdateNotifier` asks the website for new versions, not GitHub.
  - The test projects for phones are not in.
  - `HighPerformanceSessionManager` moved from typebeat.Desktop to typebeat.Game,
    where upstream has it, because the Android app uses it too.
- **Gameplay catches up after falling behind the song** (2026-12-21). Upstream's
  guard against wrong times from BASS also stopped gameplay for good once it
  was more than 500 ms late, which a slow phone manages
  (`ReferenceClockGuard`, upstream's open ppy/osu#34733).
- **Global chat and direct messages** (2026-12-29). The chat overlay and the
  message notifier are loaded again, as upstream's `OsuGame` does, with the
  public channels `#typebeat` and `#lobby`. What differs from upstream:
  - The toolbar's chat button sits between Social and Clock; F8 opens chat.
  - A direct message is started from the profile's envelope button, the chat
    username menu, the player panel menu, or a click on a "came online"
    notification. The menus offer Block and Unblock, which act at once
    (upstream asks first in `ConfirmBlockActionDialog`, which is not in).
  - The mention, direct message and friends-only settings are back under new
    names (`NotifyOnChatMention`, `NotifyOnDirectMessage`,
    `DirectMessagesFromFollowedOnly`); the friends-only one is synced with
    the server through `PUT me/options`, as upstream's was.
  - A mention plays the default notification sound, not one of its own.
  - `/np` posts `is typing`, `is mapping` or `is listening to`, with no
    ruleset name. `/watch` is in, without a `/help` line.
  - Channel links open the channel in the chat overlay, room links join the
    room, and spectate links open the solo spectator screen.
  - Usernames in chat take upstream's neutral colour (ppy/osu#39153), as the
    server sends no profile hue.
