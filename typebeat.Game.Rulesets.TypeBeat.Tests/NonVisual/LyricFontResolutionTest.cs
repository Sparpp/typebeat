// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.Rendering.Dummy;
using osu.Framework.IO.Stores;
using SixLabors.Fonts;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The map-font arm of backlog 291: the resolution order for the one family string the lyric
    /// stack renders in (<see cref="LyricFontResolution"/>), the register-from-stream path a
    /// bundled font file goes through (a corrupt or missing file falls back, never failing the
    /// play), and the editor's bundling rule (OS-bundled families default the toggle OFF,
    /// everything else ON).
    /// </summary>
    [TestFixture]
    public class LyricFontResolutionTest
    {
        private const string map_family = "Map Family";
        private const string player_family = "Player Family";

        // ---- resolution order ----

        [Test]
        public void EnabledMapFontBeatsPlayerSetting()
        {
            // When map fonts are enabled, a usable map file wins over a personal font choice.
            bool fileAsked = false;

            string? resolved = LyricFontResolution.Resolve(player_family, true, map_family,
                _ => true,
                () => { fileAsked = true; return "MapFont-abc"; });

            Assert.Multiple(() =>
            {
                Assert.That(resolved, Is.EqualTo("MapFont-abc"));
                Assert.That(fileAsked, Is.True, "the map font is checked before the player's choice");
            });
        }

        [Test]
        public void UseMapFontsOffIgnoresTheMapEntirely()
        {
            bool fileAsked = false;

            string? resolved = LyricFontResolution.Resolve(player_family, false, map_family,
                _ => true,
                () => { fileAsked = true; return "MapFont-abc"; });

            Assert.Multiple(() =>
            {
                Assert.That(resolved, Is.EqualTo(player_family), "with the setting off, the player's font is used");
                Assert.That(fileAsked, Is.False);
            });
        }

        [Test]
        public void AFailedFileFallsToTheFamilyName()
        {
            var asked = new List<string>();

            string? resolved = LyricFontResolution.Resolve(null, true, map_family,
                f => { asked.Add(f); return true; },
                () => null);

            Assert.Multiple(() =>
            {
                Assert.That(resolved, Is.EqualTo(map_family));
                Assert.That(asked, Is.EqualTo(new[] { map_family }));
            });
        }

        [Test]
        public void AMissingFamilyFallsThroughToTheBuiltIn()
        {
            string? resolved = LyricFontResolution.Resolve(TypeBeatRulesetConfigManager.LYRIC_FONT_DEFAULT, true, map_family,
                _ => false,
                () => null);

            Assert.That(resolved, Is.Null, "an unresolvable map font never fails the play, it falls back");
        }

        [Test]
        public void AFailedMapFontFallsThroughToThePlayerFont()
        {
            // An unusable map font yields to the player's own choice.
            string? resolved = LyricFontResolution.Resolve(player_family, true, map_family,
                f => f == player_family,
                () => null);

            Assert.That(resolved, Is.EqualTo(player_family));
        }

        [Test]
        public void AMapWithNoFontResolvesToTheBuiltIn()
        {
            string? resolved = LyricFontResolution.Resolve(TypeBeatRulesetConfigManager.LYRIC_FONT_DEFAULT, true, string.Empty,
                _ => true, null);

            Assert.That(resolved, Is.Null);
        }

        [Test]
        public void ConfiguredResolutionUsesMapSettingAndSkipsMapRegistrationWhenDisabled()
        {
            var config = (TypeBeatRulesetConfigManager)new TypeBeatRuleset().CreateConfig(null);
            var manager = new LyricFontManager(null, null);
            int registerCalls = 0;

            string? resolved = LyricFontResolution.ResolveConfigured(config, manager, map_family, () =>
            {
                registerCalls++;
                return "MapFont-configured";
            });

            Assert.Multiple(() =>
            {
                Assert.That(resolved, Is.EqualTo("MapFont-configured"));
                Assert.That(registerCalls, Is.EqualTo(1), "the map file is the first choice when map fonts are enabled");
            });

            config.GetBindable<bool>(TypeBeatRulesetSetting.UseMapFonts).Value = false;
            resolved = LyricFontResolution.ResolveConfigured(config, manager, map_family, () =>
            {
                registerCalls++;
                return "MapFont-configured";
            });

            Assert.Multiple(() =>
            {
                Assert.That(resolved, Is.Null, "with the player font left at its built-in default, a disabled map font resolves to built-in");
                Assert.That(registerCalls, Is.EqualTo(1), "a disabled map font does not open its bundled file");
            });
        }

        [Test]
        public void EditorFontCacheTracksTypingFontAndToggleIndependentlyOfGameplayMapFonts()
        {
            using var config = (TypeBeatRulesetConfigManager)new TypeBeatRuleset().CreateConfig(null);
            using var fonts = new FontStore(new DummyRenderer(), null, 100);
            var manager = new LyricFontManager(fonts, null);
            var cache = new EditorLyricFontResolutionCache();
            config.SetValue(TypeBeatRulesetSetting.LyricFont, LyricFontManager.OPEN_DYSLEXIC);
            Assert.That(config.Get<bool>(TypeBeatRulesetSetting.UseTypingFontInEditor), Is.True);
            Assert.That(cache.ResolveForEditor(config, manager), Is.EqualTo(LyricFontManager.OPEN_DYSLEXIC));

            config.SetValue(TypeBeatRulesetSetting.UseTypingFontInEditor, false);
            Assert.That(cache.ResolveForEditor(config, manager), Is.Null);
            config.SetValue(TypeBeatRulesetSetting.UseMapFonts, false);
            Assert.That(cache.ResolveForEditor(config, manager), Is.Null);
            config.SetValue(TypeBeatRulesetSetting.UseTypingFontInEditor, true);
            Assert.That(cache.ResolveForEditor(config, manager), Is.EqualTo(LyricFontManager.OPEN_DYSLEXIC));
            config.SetValue(TypeBeatRulesetSetting.UseMapFonts, true);
            Assert.That(cache.ResolveForEditor(config, manager), Is.EqualTo(LyricFontManager.OPEN_DYSLEXIC));

            config.SetValue(TypeBeatRulesetSetting.LyricFont, TypeBeatRulesetConfigManager.LYRIC_FONT_DEFAULT);
            Assert.That(cache.ResolveForEditor(config, manager), Is.Null);
            config.SetValue(TypeBeatRulesetSetting.LyricFont, "typebeat-unavailable-editor-font");
            Assert.That(cache.ResolveForEditor(config, manager), Is.Null, "an unavailable typing font falls back to the built-in editor font");
        }

        // ---- the fallback faces (originals in a script the game's own fonts lack) ----

        [Test]
        public void ACharacterDrawnBeforeItsFallbackFontWasFoundIsDrawnAfterwards()
        {
            const char letter = '\u10D0'; // Georgian

            using var fonts = new FontStore(new DummyRenderer(), null, 100);
            var text = new SurrogatePlaceholderGlyphStore(fonts);

            // A title in song select, for one, which the font store remembers as a character nothing can draw.
            Assert.That(text.Get(string.Empty, letter), Is.Null);

            if (new LyricFontManager(fonts, null).EnsureCoverage(new[] { letter }).Count > 0)
                Assert.Ignore("no installed font has the letter.");

            Assert.That(text.Get(string.Empty, letter)?.Character, Is.EqualTo(letter));
        }

        // ---- the register-from-stream path (the bundled file) ----

        [Test]
        public void ACorruptBundledFileFallsBackWithoutThrowing()
        {
            var manager = new LyricFontManager(new FontStore(new DummyRenderer(), null, 100), null);

            bool ok = true;
            Assert.DoesNotThrow(() => ok = manager.EnsureRegisteredFromStream("MapFont-corrupt", () => new MemoryStream(new byte[] { 0x00, 0x01, 0x02, 0x03 })));
            Assert.That(ok, Is.False, "a corrupt font file reports unusable so the caller falls back");
        }

        [Test]
        public void AMissingBundledFileFallsBackWithoutThrowing()
        {
            var manager = new LyricFontManager(new FontStore(new DummyRenderer(), null, 100), null);

            bool ok = true;
            Assert.DoesNotThrow(() => ok = manager.EnsureRegisteredFromStream("MapFont-missing", () => null));
            Assert.That(ok, Is.False);
        }

        [Test]
        public void AnOversizedBundledFileFallsBackUnparsed()
        {
            var manager = new LyricFontManager(new FontStore(new DummyRenderer(), null, 100), null);

            // A valid face padded past the cap, so only the size check can refuse it.
            byte[] padded = new byte[LyricFontManager.MAX_BUNDLED_FONT_BYTES + 1];

            using (var font = openEmbeddedFont())
            using (var copy = new MemoryStream(padded))
                font!.CopyTo(copy);

            bool ok = true;
            Assert.DoesNotThrow(() => ok = manager.EnsureRegisteredFromStream("MapFont-oversized", () => new MemoryStream(padded)));
            Assert.That(ok, Is.False, "a font file over the size cap reports unusable so the caller falls back");
        }

        /// <summary>SixLabors.Fonts follows a glyph made of itself until the stack is full, which ends the game. It follows CFF subroutines so too.</summary>
        [Test]
        public void AFontThatCouldEndTheGameFallsBack()
        {
            var manager = new LyricFontManager(new FontStore(new DummyRenderer(), null, 100), null);

            Assert.Multiple(() =>
            {
                Assert.That(manager.EnsureRegisteredFromStream("MapFont-self", () => File.OpenRead(fixture("glyph-of-itself.ttf"))), Is.False);
                Assert.That(manager.EnsureRegisteredFromStream("MapFont-cff", openEmbeddedFont), Is.False);
            });
        }

        /// <summary>The font's own substitution lookup names itself, with the same end. Drawing single glyphs needs none.</summary>
        [Test]
        public void AFontIsDrawnWithoutItsLookupsAndWithoutHugeGlyphs()
        {
            byte[] font = File.ReadAllBytes(fixture("lookup-of-itself.ttf"));

            Assert.That(MapFontSafety.MakeSafe(font), Is.True);
            Assert.That(font.AsSpan().IndexOf("GSUB"u8), Is.EqualTo(-1));
            Assert.That(widthOfA(font), Is.InRange(10, 200));

            // the same outline in an em of 16 units instead of 1000
            BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(tableOffset(font, "head"u8) + 18), 16);
            Assert.That(widthOfA(font), Is.EqualTo(1));
        }

        /// <summary>One map bundles the regular file of a family, another its bold or a newer one. Each is drawn with its own.</summary>
        [Test]
        public void TwoFilesOfOneFamilyAreKeptApart()
        {
            var fonts = new FontStore(new DummyRenderer(), null, 100);
            var manager = new LyricFontManager(fonts, null);

            byte[] first = File.ReadAllBytes(fixture("lookup-of-itself.ttf"));
            byte[] second = [.. first];

            // the same outlines at half the size
            BinaryPrimitives.WriteUInt16BigEndian(second.AsSpan(tableOffset(second, "head"u8) + 18), 2000);

            Assert.That(manager.EnsureRegisteredFromStream("MapFont-first", () => new MemoryStream(first)), Is.True);
            Assert.That(manager.EnsureRegisteredFromStream("MapFont-second", () => new MemoryStream(second)), Is.True);
            Assert.That(fonts.Get("MapFont-second", 'a')!.XAdvance, Is.EqualTo(fonts.Get("MapFont-first", 'a')!.XAdvance / 2).Within(0.1));
        }

        /// <summary>The library makes room for as many groups of characters as a font says it has: one of 776 bytes could say 12 GB.</summary>
        [TestCase(12, 1_000_000_000, false)]
        [TestCase(14, 1_000_000_000, false)]
        [TestCase(14, 0, true)]
        public void AFontDoesNotChooseHowMuchIsRead(int format, int groups, bool usable)
        {
            byte[] font = File.ReadAllBytes(fixture("lookup-of-itself.ttf"));
            int cmap = tableOffset(font, "cmap"u8), end = font.Length;

            // the last of its encodings leads to a new one behind the file
            Array.Resize(ref font, end + 16);
            BinaryPrimitives.WriteInt32BigEndian(font.AsSpan(cmap + 4 + BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(cmap + 2)) * 8 - 4), end - cmap);
            BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(end), (ushort)format);
            BinaryPrimitives.WriteInt32BigEndian(font.AsSpan(end + (format == 12 ? 12 : 6)), groups);
            byte[] before = [.. font];

            Assert.That(MapFontSafety.MakeSafe(font), Is.EqualTo(usable));

            if (usable)
            {
                Assert.DoesNotThrow(() => new FontCollection().Add(new MemoryStream(font), CultureInfo.InvariantCulture));

                // Writing where a font points let it change what was already checked. Only the list of tables may change.
                Assert.That(font[(12 + 16 * font[5])..], Is.EqualTo(before[(12 + 16 * font[5])..]));
            }
        }

        /// <summary>A few hundred bytes describe 65,535 points, and the library keeps them for every glyph that uses them.</summary>
        [TestCase(12, true)]
        [TestCase(40, false)]
        public void GlyphsThatShareAnOutlineEachCount(int glyphs, bool usable)
        {
            byte[] font = File.ReadAllBytes(fixture("lookup-of-itself.ttf"));
            int glyf = tableOffset(font, "glyf"u8), end = font.Length;

            foreach (int outline in new[] { 0, 24 })
                font.AsSpan(glyf + outline + 10, 2).Fill(0xFF);

            // a list of places behind the file, which leads to the two outlines in turn
            Array.Resize(ref font, end + (glyphs + 1) * 2);
            for (int i = 0; i <= glyphs; i++)
                font[end + i * 2 + 1] = (byte)(i % 2 * 12);

            BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(tableOffset(font, "maxp"u8) + 4), (ushort)glyphs);
            BinaryPrimitives.WriteInt32BigEndian(font.AsSpan(font.AsSpan().IndexOf("loca"u8) + 8), end);

            Assert.That(MapFontSafety.MakeSafe(font), Is.EqualTo(usable));
        }

        private static int widthOfA(byte[] font)
        {
            using var texture = new RuntimeFontGlyphStore(new FontCollection().Add(new MemoryStream(font), CultureInfo.InvariantCulture), "font").Get("font/a");
            return texture.Width;
        }

        private static int tableOffset(byte[] font, ReadOnlySpan<byte> tag) => (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(font.AsSpan().IndexOf(tag) + 8));

        private static string fixture(string name) => Path.Combine(AppContext.BaseDirectory, "NonVisual", "fixtures", "fonts", name);

        [Test]
        public void RegistrationIsCachedPerKey()
        {
            var manager = new LyricFontManager(new FontStore(new DummyRenderer(), null, 100), null);
            int opened = 0;

            Func<Stream?> counting = () =>
            {
                opened++;
                return File.OpenRead(fixture("lookup-of-itself.ttf"));
            };

            Assert.Multiple(() =>
            {
                Assert.That(manager.EnsureRegisteredFromStream("MapFont-cached", counting), Is.True);
                Assert.That(manager.EnsureRegisteredFromStream("MapFont-cached", counting), Is.True);
                Assert.That(opened, Is.EqualTo(1), "the same file must not be re-parsed per play");
            });
        }

        // ---- the editor's bundling rule ----

        [Test]
        public void OsBundledFamiliesDefaultTheToggleOff()
        {
            // The fonts everybody has are exactly the ones whose licences forbid redistribution.
            foreach (string family in new[] { "Arial", "Segoe UI", "Helvetica Neue", "Times New Roman", "Ubuntu", "DejaVu Sans" })
            {
                Assert.That(OsBundledFontFamilies.Contains(family), Is.True, family);
                Assert.That(TypeBeatSetupSection.BundleDefaultFor(family), Is.False, family);
            }
        }

        [Test]
        public void TheTableMatchesCaseInsensitively()
        {
            Assert.Multiple(() =>
            {
                Assert.That(OsBundledFontFamilies.Contains("arial"), Is.True);
                Assert.That(OsBundledFontFamilies.Contains("SEGOE UI"), Is.True);
                Assert.That(OsBundledFontFamilies.Contains(" Arial "), Is.True, "trimmed before matching");
            });
        }

        [Test]
        public void NovelFamiliesDefaultTheToggleOn()
        {
            // The fonts nobody has (Google Fonts, itch pixel fonts) are usually OFL or freeware,
            // and bundling is the only way players see them at all.
            foreach (string family in new[] { "Minecraftia", "Comic Neue", "JetBrains Mono", "Some Bespoke Font" })
            {
                Assert.That(OsBundledFontFamilies.Contains(family), Is.False, family);
                Assert.That(TypeBeatSetupSection.BundleDefaultFor(family), Is.True, family);
            }
        }

        private static Stream? openEmbeddedFont()
        {
            // The bundled OpenDyslexic face doubles as a known-good font binary.
            var asm = typeof(LyricFontManager).Assembly;
            string name = asm.GetManifestResourceNames().First(n => n.EndsWith("OpenDyslexic-Regular.otf", StringComparison.OrdinalIgnoreCase));
            return asm.GetManifestResourceStream(name);
        }
    }
}
