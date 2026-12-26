# The phone and tablet app

`typebeat.Android` is osu!'s own Android project, adapted (see `tools/upstream-sync/ADAPT.md` for what differs and why). It holds only what a phone needs; the game itself is the same code as on a computer.

## Building

It is in `typebeat.sln` but not in `typebeat.Desktop.slnf`, so the desktop game builds without any of this.

It needs the .NET Android workload, a JDK (17 or 21) and Google's Android SDK (platform 36). `dotnet workload install android` gets the first. The app is made for 64-bit ARM phones only.

```
dotnet build typebeat.Android/typebeat.Android.csproj
```

A build without a key of your own is signed with a debug key, which is fine for your own phone. Players' builds come from `.github/workflows/build-android.yml`, which explains the key they need.

## Typing on the phone's keyboard

The play is typed on the keyboard the phone itself draws. It behaves unlike a real one, so `TypeBeatPlayfield.KeyHandler.OnScreenKeys.cs` goes by the text it commits rather than by its key events:

- What arrives is text, sometimes several characters at once, and never a key being let go. So a held note plays out by itself once its letter is typed, as on the website's phone player.
- Word suggestions are asked not to appear (`AndroidOnScreenKeyboard`). Keyboards may ignore that.
- The game keeps clear of the part of the screen the keyboard covers (`IOnScreenKeyboard`, `OnScreenKeyboardAvoidingContainer`). Closing the keyboard pauses, and a tap opens it again.

Plays from the app carry the Mobile mod (`MB`), which the game adds by itself (`Ruleset.GetMobileMod()`), and count as any other play does.

## What else is different

- A play follows however the phone is held when it starts, and stays that way to its end. The menus follow the way a phone is held too, unless its rotation lock is on; a tablet turns freely (`MobileUtils`).
- There is no editor on a phone, as opposed to a tablet: no edit or import buttons.
- The lyric aligner and Demucs are for Windows, Linux and macOS only.
- Japanese Polyglot plays need a dictionary the packages only copy next to a computer's game. The app carries it itself (`JapaneseDictionary`); its package version in both projects must be the ruleset project's.

## Updates

The app doesn't update itself. It reads `releases.android.json` from the website every half hour and says when there is a newer version, with a link to the download page (`MobileUpdateNotifier`). It has the shape of the desktop feeds:

```json
{"Assets":[{"PackageId":"typebeat","Version":"2026.1222.0","Type":"Full","FileName":"typebeat-android.apk"}]}
```
