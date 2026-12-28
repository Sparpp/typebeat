// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Compare;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Tests.Visual;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// An IDLE editor's lyric strip, line list and line boundaries band allocate nothing per update frame (backlog 377, the band added by 379),
    /// the strip's backing vocal lane included (backlog 445).
    /// Both re-sorted every line and rebuilt every row's strings (the pipe form, the caption, the
    /// time and index labels) on every frame, about 130 KiB a frame on a real map, which is a gen 0
    /// collection every couple of seconds while the mapper is only looking at the screen.
    ///
    /// <para>The three components are updated directly, N times on the update thread with nothing
    /// changing in between, and the thread's allocation over those updates is the measurement. That
    /// isolates them from the rest of the editor, whose own per-frame allocation is not this
    /// item's.</para>
    /// </summary>
    public partial class EditorIdleAllocationTest : EditorTestScene
    {
        private const int line_count = 40;
        private const int frames = 100;

        /// <summary>
        /// The allowance per idle frame, for ALL THREE components together. The fixed code measures 0;
        /// the allowance is there only so a framework detail (a lazily grown list, a pooled buffer)
        /// cannot make the pin flaky. The code this replaced allocated about 93 KiB a frame on this
        /// 40 line map (the strip 52 KiB of it, the list 43 KiB), so the pin fails by more than two
        /// orders of magnitude if either component goes back to rebuilding per frame.
        /// </summary>
        private const long max_bytes_per_frame = 256;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Idle";

            // A language with originals, so the line list takes its caption path and the original
            // view toggle is live, exactly as for a romanised map.
            beatmap.BeatmapInfo.Metadata.Language = BeatmapLanguage.Japanese;

            for (int i = 0; i < line_count; i++)
            {
                double start = 1000 + i * 3000;
                var units = new List<TimedUnit>();

                // Three words; the middle one subdivided so the row's pipe form is built by a join
                // rather than returned as the raw text.
                units.Add(new TimedUnit { Text = "sora", StartTime = start, EndTime = start + 800, Original = "空" });
                units.Add(new TimedUnit { Text = "kokoro", StartTime = start + 900, EndTime = start + 1800, SyllableBoundaries = new[] { start + 1200, start + 1500 } });
                units.Add(new TimedUnit { Text = "yume", StartTime = start + 1900, EndTime = start + 2700 });

                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = start,
                    LineIndex = i,
                    Granularity = TimingGranularity.Word,
                    Line = new LyricLine
                    {
                        RawText = "sora kokoro yume",
                        StartTime = start,
                        EndTime = start + 3000,
                        SingEndTime = start + 2700,
                        Units = units,
                        Original = $"空 心 夢 {i}",
                        // Backing vocals (backlog 445), one placed and one on its default place, so the
                        // backing lane's blocks, anchors and dotted lines are on the idle path too.
                        BackingVocals = new[] { new BackingVocal("ah", start + 200, start + 600), new BackingVocal("oh", start + 1200, start + 1600, 0.3) },
                    },
                });
            }

            // Uploaded, so a review of it can be shown (see TestIdleFramesWithAReviewShownDoNotAllocate).
            ReviewTestSetup.Stamp(beatmap.BeatmapInfo);

            return beatmap;
        }

        private ReviewTestSetup server = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        public override void SetUpSteps()
        {
            AddStep("serve reviews", () =>
            {
                var api = (DummyAPIAccess)API;
                api.SetState(APIState.Online);
                api.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" };

                server = new ReviewTestSetup { List = reviewedList() };
                server.Install(api);
                ReviewTestSetup.ClearReviewFiles(storage);
            });

            base.SetUpSteps();
        }

        /// <summary>
        /// A review flagging every line: a word on each (the whole word, its end or its first subdivision in turn), a run
        /// of two lines from every other one, each with a "should be at" time, plus a whole-set, a whole-difficulty and a
        /// detached flag for the banner's strip.
        /// </summary>
        private static APIMapReviewList reviewedList()
        {
            var list = ReviewTestSetup.ReviewerList();
            var flags = new List<APIMapReviewFlag>();
            long id = 30000;

            for (int i = 0; i < line_count; i++)
            {
                double start = 1000 + i * 3000;

                var word = new APIMapReviewFlag
                {
                    Scope = MapReviewWire.SCOPE_WORD, LineIndex = i, UnitIndex = 1, Part = MapReviewWire.PART_WHOLE,
                    LineText = "sora kokoro yume", WordText = "kokoro", AnchorMs = start + 900, WordStartMs = start + 900, WordEndMs = start + 1800,
                };

                // Pins on an edge and on a subdivision as well as on whole words.
                switch (i % 3)
                {
                    case 1:
                        word.Part = MapReviewWire.PART_END;
                        word.AnchorMs = start + 1800;
                        break;

                    case 2:
                        word.Part = MapReviewWire.PART_BOUNDARY;
                        word.BoundaryIndex = 0;
                        word.AnchorMs = start + 1200;
                        break;
                }

                word.TargetMs = word.AnchorMs + 100;
                flags.Add(flagged(id++, word));

                if (i % 2 == 0 && i + 1 < line_count)
                {
                    flags.Add(flagged(id++, new APIMapReviewFlag
                    {
                        Scope = MapReviewWire.SCOPE_LINES, LineIndex = i, LineCount = 2, LineText = "sora kokoro yume", AnchorMs = start, TargetMs = start - 50,
                    }));
                }
            }

            flags.Add(flagged(id++, new APIMapReviewFlag { Scope = MapReviewWire.SCOPE_SET }));
            flags.Add(flagged(id++, new APIMapReviewFlag { Scope = MapReviewWire.SCOPE_DIFFICULTY }));
            flags.Add(flagged(id++, new APIMapReviewFlag
            {
                Scope = MapReviewWire.SCOPE_SETTING, SettingScreen = MapReviewWire.SCREEN_SETUP, SettingKey = "setup/Resources/Background", SettingLabel = "Resources: Background",
            }));
            // On a field the setup screen no longer has, so it waits at the screen's corner.
            flags.Add(flagged(id++, new APIMapReviewFlag
            {
                Scope = MapReviewWire.SCOPE_SETTING, SettingScreen = MapReviewWire.SCREEN_SETUP, SettingKey = "setup/Resources/Gone", SettingLabel = "Resources: Gone",
            }));
            flags.Add(flagged(id, new APIMapReviewFlag
            {
                Scope = MapReviewWire.SCOPE_WORD, LineIndex = 0, UnitIndex = 7, Part = MapReviewWire.PART_WHOLE,
                LineText = "a line that is gone", WordText = "gone", AnchorMs = 500000, WordStartMs = 500000, WordEndMs = 500400,
            }));

            list.Reviews[0].Flags = flags;
            return list;

            static APIMapReviewFlag flagged(long id, APIMapReviewFlag flag)
            {
                flag.Id = id;
                flag.Kind = MapReviewWire.KIND_LATE;
                flag.Severity = id % 2 == 0 ? MapReviewWire.SEVERITY_MUST_FIX : MapReviewWire.SEVERITY_SUGGESTION;
                flag.Status = MapReviewWire.STATUS_OPEN;
                flag.Batch = 1;
                flag.BeatmapId = MapReviewWire.NamesNoDifficulty(flag.Scope) ? null : ReviewTestSetup.BEATMAP_ID;
                return flag;
            }
        }

        /// <summary>
        /// The same idle check with a review shown that flags every line: the line list's markers, the review banner, the
        /// strip's pins and ghost lines (every line's, with a flag's popover open) and the flag index behind them allocate
        /// nothing while nothing changes.
        /// </summary>
        [Test]
        public void TestIdleFramesWithAReviewShownDoNotAllocate()
        {
            LyricTimeline strip = null!;
            LineListPanel list = null!;
            ReviewBanner banner = null!;
            LyricReviewState review = null!;

            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
            AddUntilStep("list, banner and review loaded", () =>
            {
                var compose = Editor.ChildrenOfType<LyricComposeScreen>().SingleOrDefault();
                strip = Editor.ChildrenOfType<LyricTimeline>().SingleOrDefault()!;
                list = Editor.ChildrenOfType<LineListPanel>().SingleOrDefault()!;
                banner = compose?.ReviewBanner!;
                review = compose?.ChildrenOfType<LyricReviewState>().SingleOrDefault()!;
                return compose?.IsLoaded == true && strip?.IsLoaded == true && list?.IsLoaded == true && review != null
                       && list.ChildrenOfType<LineListPanel.LineRow>().Count() == line_count;
            });
            AddStep("stop the clock among the flagged lines", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(10000);
            });
            AddStep("show the review", () => ReviewSession.Select(501));

            // Zoomed all the way out, so the strip shows every line's pins and ghosts: a few bytes per pin then adds up
            // to far more than the allowance, where a handful of pins would hide under it.
            AddStep("zoom the strip all the way out", () =>
            {
                InputManager.MoveMouseTo(strip.ToScreenSpace(new Vector2(strip.DrawWidth * 0.95f, strip.DrawHeight * 0.97f)));
                InputManager.ScrollVerticalBy(-30);
            });
            AddWaitStep("settle", 10);

            // Non-vacuity: every row carries its markers and the banner its strip.
            AddAssert("every row is flagged", () => list.ChildrenOfType<LineListPanel.LineRow>().All(r => r.FlagMarkers.Shown >= 2));
            // The set, the difficulty and the detached word; the setting flag belongs to its own screen.
            AddAssert("the banner shows the unplaced flags", () => banner.IsPresent && banner.Strip.Shown == 3);
            AddAssert("the strip shows dozens of pins", () => strip.ReviewPinCount, () => Is.GreaterThanOrEqualTo(line_count));
            AddAssert("and of ghosts", () => strip.ReviewGhostCount, () => Is.GreaterThanOrEqualTo(line_count / 2));

            // An open popover is moved along with its pin every frame, so that is on the measured path too.
            AddStep("open a pin's flag", () =>
            {
                long key = ReviewSession.VisibleFlags.Select(f => f.Key).First(k => strip.ReviewPinFor(k) != null);
                strip.ReviewPopoverAnchor.Open(ReviewFlagTarget.ForFlag(key), strip.ReviewPinFor(key)!);
            });
            AddUntilStep("open", () => strip.ReviewPopoverAnchor.IsOpen);

            AddAssert("idle frames allocate nothing", () =>
            {
                review.UpdateSubTree();
                strip.UpdateSubTree();
                list.UpdateSubTree();
                banner.UpdateSubTree();

                long before = GC.GetAllocatedBytesForCurrentThread();

                for (int i = 0; i < frames; i++)
                {
                    review.UpdateSubTree();
                    strip.UpdateSubTree();
                    list.UpdateSubTree();
                    banner.UpdateSubTree();
                }

                long perFrame = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
                TestContext.Progress.WriteLine($"idle allocation with a review shown: {perFrame} bytes per frame");
                return perFrame <= max_bytes_per_frame;
            });
        }

        /// <summary>
        /// The review layer over the setup screen with a review shown: its flags on their fields and at the screen's corner,
        /// the fans on the screen tabs and an open flag's popover follow the screen every frame and allocate nothing while
        /// nothing changes.
        /// </summary>
        [Test]
        public void TestIdleSetupScreenWithFlagsShownDoesNotAllocate()
        {
            ReviewSettingsLayer layer = null!;

            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
            AddStep("stop the clock", () => EditorClock.Stop());
            AddStep("show the review", () => ReviewSession.Select(501));
            AddStep("show the setup screen", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("its flags show", () =>
            {
                layer = Editor.ChildrenOfType<ReviewSettingsLayer>().Single();
                return Editor.ReadyForUse && layer.IconsOn("setup/Resources/Background").Count == 1 && layer.IconsOn("setup/Resources/Gone").Count == 1;
            });
            AddAssert("and on the setup tab", () => layer.ShownOnTab(EditorScreenMode.SongSetup), () => Is.EqualTo(2));

            AddStep("open the background's flag", () =>
            {
                var icon = layer.IconsOn("setup/Resources/Background").Single();
                layer.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(icon.Key), icon);
            });
            AddUntilStep("open", () => layer.PopoverAnchor.IsOpen);
            AddWaitStep("settle", 10);

            AddAssert("idle frames allocate nothing", () =>
            {
                layer.UpdateSubTree();

                long before = GC.GetAllocatedBytesForCurrentThread();

                for (int i = 0; i < frames; i++)
                    layer.UpdateSubTree();

                long perFrame = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
                TestContext.Progress.WriteLine($"idle allocation on the setup screen with a review shown: {perFrame} bytes per frame");
                return perFrame <= max_bytes_per_frame;
            });
        }

        [Test]
        public void TestIdleFramesDoNotAllocate()
        {
            LyricTimeline strip = null!;
            LineListPanel list = null!;
            LineBoundariesBand band = null!;

            AddUntilStep("strip, list and band loaded", () =>
            {
                strip = Editor.ChildrenOfType<LyricTimeline>().SingleOrDefault()!;
                list = Editor.ChildrenOfType<LineListPanel>().SingleOrDefault()!;
                band = Editor.ChildrenOfType<LineBoundariesBand>().SingleOrDefault()!;
                return strip?.IsLoaded == true && band?.IsLoaded == true && list?.IsLoaded == true && list.ChildrenOfType<LineListPanel.LineRow>().Count() == line_count;
            });
            AddStep("stop the clock", () => EditorClock.Stop());
            AddWaitStep("settle", 10);

            // Non-vacuity: the strip really built its bands (it bails before the sort until the
            // waveform timeline is loaded), and the rows really carry the caption path.
            AddAssert("strip built", () => strip.DrawnBandEndTime(EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().First()) != null);
            // Three words per line: one shade, one line mark and three word ticks each.
            AddAssert("band built", () => band.DrawnElementCount == line_count * 5);
            AddAssert("rows show originals", () => list.ChildrenOfType<LineListPanel.LineRow>().All(r => r.OriginalCaptionText.Length > 0));
            AddAssert("rows draw rest marks", () => list.ChildrenOfType<LineListPanel.LineRow>().All(r => r.VisibleRestMarkers.Any()));

            foreach (bool originalView in new[] { false, true })
            {
                AddStep($"original view {originalView}", () => editState().ShowOriginalLyrics.Value = originalView);
                AddWaitStep("settle", 5);
                AddAssert($"idle frames allocate nothing (original view {originalView})", () =>
                {
                    // One unmeasured pass, so a change the step above made is not counted.
                    strip.UpdateSubTree();
                    list.UpdateSubTree();
                    band.UpdateSubTree();

                    long[] perFrame = new Drawable[] { strip, list, band }.Select(surface =>
                    {
                        long before = GC.GetAllocatedBytesForCurrentThread();

                        for (int i = 0; i < frames; i++)
                            surface.UpdateSubTree();

                        return (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
                    }).ToArray();

                    TestContext.Progress.WriteLine($"idle allocation, original view {originalView}: strip {perFrame[0]}, list {perFrame[1]}, band {perFrame[2]} bytes per frame");
                    return perFrame.Sum() <= max_bytes_per_frame;
                });
            }
        }

        /// <summary>Two compared difficulties, in the strip's rows, the line list and the bar, allocate nothing while neither changes.</summary>
        [Test]
        public void TestIdleFramesOfAComparisonDoNotAllocate()
        {
            LyricTimeline strip = null!;
            Drawable[] surfaces = Array.Empty<Drawable>();

            AddUntilStep("compose loaded", () => Editor.ChildrenOfType<LyricComposeScreen>().SingleOrDefault()?.IsLoaded == true);
            AddStep("stop the clock among the lines", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(10000);
            });
            // Every difficulty of a test map is the map itself.
            AddStep("compare", () => Editor.Comparison.Other.Value = new BeatmapInfo { Ruleset = new TypeBeatRuleset().RulesetInfo, DifficultyName = "Other" });
            AddUntilStep("both are shown", () =>
            {
                strip = Editor.ChildrenOfType<LyricTimeline>().Single();
                surfaces = new Drawable[]
                {
                    Editor.ChildrenOfType<LyricCompareState>().Single(), Editor.ChildrenOfType<CompareBar>().Single(), strip, Editor.ChildrenOfType<LineListPanel>().Single(),
                };

                return strip.ComparedWords(false).Count > 5 && strip.ComparedWords(true).Count > 5 && Editor.ChildrenOfType<CompareLineList.DrawableLine>().Count() > 5;
            });
            AddWaitStep("settle", 10);

            AddAssert("idle frames allocate nothing", () =>
            {
                foreach (var surface in surfaces)
                    surface.UpdateSubTree();

                long[] perFrame = surfaces.Select(surface =>
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();

                    for (int i = 0; i < frames; i++)
                        surface.UpdateSubTree();

                    return (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
                }).ToArray();

                TestContext.Progress.WriteLine($"idle allocation while comparing: state {perFrame[0]}, bar {perFrame[1]}, strip {perFrame[2]}, list {perFrame[3]} bytes per frame");
                return perFrame.Sum() <= max_bytes_per_frame;
            });
        }

        /// <summary>The word boxes of the active line, which has an original, allocate nothing while it stays as it is.</summary>
        [Test]
        public void TestIdleWordBoxesDoNotAllocate()
        {
            WordScriptEditor script = null!;

            AddUntilStep("word boxes loaded", () => (script = Editor.ChildrenOfType<WordScriptEditor>().SingleOrDefault()!)?.IsLoaded == true);
            AddStep("stop the clock", () => EditorClock.Stop());
            AddStep("select a line", () => editState().SelectLine(EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Last()));
            AddUntilStep("its words shown", () => script.WordColumnCount == 3);
            AddWaitStep("settle", 10);

            AddAssert("idle frames allocate nothing", () =>
            {
                script.UpdateSubTree();

                long before = GC.GetAllocatedBytesForCurrentThread();

                for (int i = 0; i < frames; i++)
                    script.UpdateSubTree();

                long perFrame = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
                TestContext.Progress.WriteLine($"idle allocation of the word boxes: {perFrame} bytes per frame");
                return perFrame <= max_bytes_per_frame;
            });
        }

        private LyricEditState editState() => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState;
    }
}
