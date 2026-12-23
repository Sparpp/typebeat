// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Resources.Localisation.Web;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Screens.Edit.Timing;
using typebeat.Game.Storyboards;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion
{
    /// <summary>
    /// One thing outside a difficulty's lyric lines that a reviewer's copy has otherwise: the song's metadata, the map's files,
    /// its timing.
    /// </summary>
    /// <param name="Text">What it should be, as a sentence, or for version history what became of it.</param>
    /// <param name="Field">The setting flag's anchor on the field of the setup or timing screen it is set in, or null when no field sets it.</param>
    /// <param name="OfSong">Whether it is the song's, and so the same on every difficulty of a set.</param>
    public sealed record ReviewSettingChange(string Text, APIMapReviewFlag? Field = null, bool OfSong = false)
    {
        /// <summary>
        /// Everything outside the lyric lines that differs, in the order of the screens.
        /// </summary>
        /// <remarks>
        /// Found by comparing the two decoded charts, never their text, so a file written by an older version of the editor
        /// says nothing it does not mean. Left out: the online ids, the creator, the format version and the editor's beat divisor.
        /// </remarks>
        public static IEnumerable<ReviewSettingChange> Between(IBeatmap upload, Storyboard? uploadStoryboard, IBeatmap copy, Storyboard? copyStoryboard, bool history = false)
        {
            string say(string inReview, string inHistory) => history ? inHistory : inReview;

            return ofSong(upload.Metadata, copy.Metadata, say)
                   .Concat(ofDifficulty(upload, uploadStoryboard, copy, copyStoryboard, say))
                   .Concat(timing(upload, copy, say))
                   .Concat(kiai(upload, copy, say));
        }

        private static IEnumerable<ReviewSettingChange> ofSong(BeatmapMetadata a, BeatmapMetadata b, Func<string, string, string> say)
        {
            foreach (var change in named(say, "Artist", EditorSetupStrings.Artist, EditorSetupStrings.RomanisedArtist, (a.ArtistUnicode, a.Artist), (b.ArtistUnicode, b.Artist)))
                yield return change;

            foreach (var change in named(say, "Title", EditorSetupStrings.Title, EditorSetupStrings.RomanisedTitle, (a.TitleUnicode, a.Title), (b.TitleUnicode, b.Title)))
                yield return change;

            if (differs(a.Source, b.Source))
                yield return song(BeatmapsetsStrings.ShowInfoSource, shouldBe(say, "Source", b.Source, "The source should be empty"));

            if (differs(a.Tags, b.Tags))
                yield return song(BeatmapsetsStrings.ShowInfoMapperTags, shouldBe(say, "Tags", b.Tags, "The tags should be empty"));

            if (a.Languages.ToCanonicalList() != b.Languages.ToCanonicalList())
            {
                var languages = b.Languages.Where(l => l != BeatmapLanguage.Unspecified).Select(l => l.ToString()).ToList();

                yield return song(EditorSetupStrings.Language, languages.Count switch
                {
                    0 => say("The language should be unspecified", removed),
                    1 => say($"The language should be {languages[0]}", isNow(languages[0])),
                    _ => say($"The languages should be {ReviewChangeText.And(languages)}", isNow(ReviewChangeText.And(languages))),
                });
            }
        }

        /// <summary>
        /// A name with a romanised form. A file always writes both, the same when there is one spelling, and typing the name
        /// romanised fills in the other, so the romanised form is only said when it is not simply the new name.
        /// </summary>
        private static IEnumerable<ReviewSettingChange> named(Func<string, string, string> say, string what, LocalisableString caption, LocalisableString romanisedCaption,
                                                              (string? Original, string Romanised) a, (string? Original, string Romanised) b)
        {
            string before = string.IsNullOrEmpty(a.Original) ? a.Romanised : a.Original;
            string after = string.IsNullOrEmpty(b.Original) ? b.Romanised : b.Original;
            string lower = what.ToLowerInvariant();

            if (differs(before, after))
                yield return song(caption, shouldBe(say, what, after, $"The {lower} should be empty"));

            if (differs(a.Romanised, b.Romanised) && !(differs(before, after) && !differs(b.Romanised, after)))
                yield return song(romanisedCaption, shouldBe(say, $"Romanised {lower}", b.Romanised, $"The romanised {lower} should be empty"));
        }

        private static IEnumerable<ReviewSettingChange> ofDifficulty(IBeatmap upload, Storyboard? uploadStoryboard, IBeatmap copy, Storyboard? copyStoryboard,
                                                                     Func<string, string, string> say)
        {
            var a = upload.Metadata;
            var b = copy.Metadata;

            if (differs(upload.BeatmapInfo.DifficultyName, copy.BeatmapInfo.DifficultyName))
            {
                yield return new ReviewSettingChange(shouldBe(say, "Difficulty name", copy.BeatmapInfo.DifficultyName, "The difficulty name should be empty"),
                    setup(EditorSetupStrings.MetadataHeader, EditorSetupStrings.DifficultyName));
            }

            if (differs(a.BackgroundFile, b.BackgroundFile))
                yield return resource(GameplaySettingsStrings.BackgroundHeader, shouldBe(say, "Background", b.BackgroundFile, "There should be no background"));

            var videoA = uploadStoryboard?.PrimaryVideo;
            var videoB = copyStoryboard?.PrimaryVideo;

            if (differs(videoA?.Path, videoB?.Path))
                yield return resource(EditorSetupStrings.Video, shouldBe(say, "Video", videoB?.Path, "There should be no video"));

            if (videoA != null && videoB != null && differs(Math.Round(videoA.StartTime), Math.Round(videoB.StartTime)))
                yield return resource(ResourcesSection.VIDEO_OFFSET_CAPTION, say($"The video offset should be {ms(videoB.StartTime)}", isNow(ms(videoB.StartTime))));

            if (differs(a.AudioFile, b.AudioFile))
                yield return resource(EditorSetupStrings.AudioTrack, shouldBe(say, "Audio file", b.AudioFile, "There should be no audio file"));

            if (differs(a.AudioGain * 100, b.AudioGain * 100))
            {
                string gain = string.Create(CultureInfo.InvariantCulture, $"{b.AudioGain * 100:0.#}%");
                yield return resource(ResourcesSection.AUDIO_GAIN_CAPTION, say($"Audio gain should be {gain}", isNow(gain)));
            }

            if (differs(upload.IntroBeatdropTime, copy.IntroBeatdropTime))
            {
                yield return ruleset(TypeBeatSetupSection.INTRO_BEATDROP_CAPTION,
                    copy.IntroBeatdropTime is double drop
                        ? say($"The intro beatdrop should be at {ReviewChangeText.Time(drop)}", isNow(ReviewChangeText.Time(drop)))
                        : say("There should be no intro beatdrop", removed));
            }

            if (differs(a.LyricFont, b.LyricFont))
                yield return ruleset(TypeBeatSetupSection.LYRIC_FONT_CAPTION, shouldBe(say, "Lyric font", b.LyricFont, "The lyric font should be the default"));

            if (differs(a.LyricFontFile, b.LyricFontFile))
                yield return ruleset(TypeBeatSetupSection.BUNDLE_FONT_CAPTION, shouldBe(say, "Lyric font file", b.LyricFontFile, "There should be no lyric font file"));

            string? colourA = FreestyleColourKey.Normalise(upload.FreestyleColour) is Colour4 ca ? FreestyleColourKey.Format(ca) : null;
            string? colourB = FreestyleColourKey.Normalise(copy.FreestyleColour) is Colour4 cb ? FreestyleColourKey.Format(cb) : null;

            if (colourA != colourB)
            {
                yield return ruleset(TypeBeatSetupSection.FREESTYLE_COLOUR_CAPTION,
                    colourB == null ? say("The freestyle colour should be the default", removed) : say($"The freestyle colour should be {colourB}", isNow(colourB)));
            }

            if (a.PreviewTime != b.PreviewTime)
            {
                string at = ReviewChangeText.Time(b.PreviewTime);
                yield return new ReviewSettingChange(b.PreviewTime < 0
                    ? say("There should be no preview point", "preview point removed")
                    : say($"The preview point should be at {at}", $"preview point is now at {at}"));
            }

            if (differs(Math.Round(upload.AudioLeadIn), Math.Round(copy.AudioLeadIn)))
            {
                string leadIn = ms(copy.AudioLeadIn);
                yield return new ReviewSettingChange(say($"Audio lead-in should be {leadIn}", Math.Round(copy.AudioLeadIn) == 0 ? "audio lead-in removed" : $"audio lead-in is now {leadIn}"));
            }
        }

        /// <summary>The timing points, on the field that sets what is different about them: the BPM unless only their offsets, or only their meters, are.</summary>
        private static IEnumerable<ReviewSettingChange> timing(IBeatmap upload, IBeatmap copy, Func<string, string, string> say)
        {
            var a = upload.ControlPointInfo.TimingPoints;
            var b = copy.ControlPointInfo.TimingPoints;

            bool sameBeats = a.Count == b.Count && a.Zip(b).All(p => Math.Abs(p.First.BeatLength - p.Second.BeatLength) < 1e-6 && p.First.OmitFirstBarLine == p.Second.OmitFirstBarLine);
            bool sameTimes = a.Count == b.Count && a.Zip(b).All(p => !differs(p.First.Time, p.Second.Time));
            bool sameMeters = a.Count == b.Count && a.Zip(b).All(p => p.First.TimeSignature.Equals(p.Second.TimeSignature));

            if (sameBeats && sameTimes && sameMeters)
                yield break;

            string caption = !sameBeats || (!sameTimes && !sameMeters) ? TimingScreen.BPM_CAPTION : sameTimes ? TimingScreen.METER_CAPTION : TimingScreen.OFFSET_CAPTION;
            var (key, label) = ReviewSettingFields.Name(MapReviewWire.SCREEN_TIMING, string.Empty, caption);

            string points = string.Join(", ", b.Select(p =>
            {
                string point = string.Create(CultureInfo.InvariantCulture, $"{ReviewChangeText.Time(p.Time)} {Math.Round(p.BPM, 2)} BPM");
                return p.TimeSignature.Numerator == 4 ? point : string.Create(CultureInfo.InvariantCulture, $"{point} {p.TimeSignature.Numerator}/4");
            }));

            yield return new ReviewSettingChange(b.Count == 0 ? say("There should be no timing points", removed) : say($"The timing points should be {points}", isNow(points)),
                ReviewAnchors.CaptureSetting(MapReviewWire.SCREEN_TIMING, key, label));
        }

        private static IEnumerable<ReviewSettingChange> kiai(IBeatmap upload, IBeatmap copy, Func<string, string, string> say)
        {
            var a = kiaiOf(upload);
            var b = kiaiOf(copy);

            if (a.Count == b.Count && a.Zip(b).All(p => !differs(p.First.Start, p.Second.Start) && !differs(p.First.End, p.Second.End)))
                yield break;

            string sections = string.Join(", ", b.Select(k => double.IsPositiveInfinity(k.End)
                ? $"from {ReviewChangeText.Time(k.Start)} to the end"
                : ReviewChangeText.Span(k.Start, k.End)));

            yield return new ReviewSettingChange(b.Count == 0 ? say("There should be no kiai", "kiai removed") : say($"Kiai should be {sections}", $"kiai is now {sections}"));
        }

        /// <summary>The map's kiai sections, read off its effect points however they were written.</summary>
        private static List<(double Start, double End)> kiaiOf(IBeatmap beatmap)
        {
            var sections = new List<(double Start, double End)>();
            double? from = null;

            foreach (var point in beatmap.ControlPointInfo.EffectPoints)
            {
                if (point.KiaiMode && from == null)
                    from = point.Time;
                else if (!point.KiaiMode && from is double start)
                {
                    sections.Add((start, point.Time));
                    from = null;
                }
            }

            if (from is double open)
                sections.Add((open, double.PositiveInfinity));

            return sections;
        }

        private static ReviewSettingChange song(LocalisableString caption, string text) => new ReviewSettingChange(text, setup(EditorSetupStrings.MetadataHeader, caption), true);

        private static ReviewSettingChange resource(LocalisableString caption, string text) => new ReviewSettingChange(text, setup(EditorSetupStrings.ResourcesHeader, caption));

        private static ReviewSettingChange ruleset(string caption, string text) => new ReviewSettingChange(text, setup(TypeBeatSetupSection.TITLE, caption));

        private static APIMapReviewFlag setup(LocalisableString section, LocalisableString caption)
        {
            var (key, label) = ReviewSettingFields.Name(MapReviewWire.SCREEN_SETUP, section.ToString(), caption.ToString());
            return ReviewAnchors.CaptureSetting(MapReviewWire.SCREEN_SETUP, key, label);
        }

        private const string removed = "removed";

        private static string isNow(string value) => $"is now {ReviewChangeText.Quote(value)}";

        private static string shouldBe(Func<string, string, string> say, string what, string? value, string none)
            => string.IsNullOrEmpty(value) ? say(none, removed) : say($"{what} should be {ReviewChangeText.Quote(value)}", isNow(value));

        private static string ms(double milliseconds) => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(milliseconds):0} ms");

        private static bool differs(string? a, string? b) => !string.Equals(a ?? string.Empty, b ?? string.Empty, StringComparison.Ordinal);

        private static bool differs(double a, double b) => Math.Abs(a - b) > ReviewChangeConverter.TOLERANCE_MS;

        private static bool differs(double? a, double? b) => a is double from && b is double to ? differs(from, to) : a != b;
    }
}
