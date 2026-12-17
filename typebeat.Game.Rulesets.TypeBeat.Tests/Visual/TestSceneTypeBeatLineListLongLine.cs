// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A line row whose text is longer than its box. At rest the row shows the line from its START
    /// (the end clipped), and a box that changes width re-fits its scroll to the new width, focused
    /// or not: no empty space on the right while the start is clipped, and a focused caret at the
    /// end stays in view when the box narrows.
    /// </summary>
    public partial class TestSceneTypeBeatLineListLongLine : EditorTestScene
    {
        private const string pipe_form = "tem jor|na|da do Baldasso na Serie BBB hehehehe";

        // The row's rest text: the pipes removed, the backing vocals after it in brackets.
        private const string rest_form = "tem jornada do Baldasso na Serie BBB hehehehe (There's a Baldasso broadcast in Série B)";

        // How far the framework insets the text from the box's edges (OsuTextBox.LeftRightPadding).
        private const float text_padding = 10;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Long line";

            string[] words = rest_form[..rest_form.IndexOf(" (", StringComparison.Ordinal)].Split(' ');
            var units = new List<TimedUnit>();

            for (int i = 0; i < words.Length; i++)
                units.Add(new TimedUnit { Text = words[i], StartTime = 1000 + i * 500, EndTime = 1400 + i * 500 });

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 1000,
                LineIndex = 0,
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = string.Join(' ', words),
                    StartTime = 1000,
                    EndTime = 9000,
                    SingEndTime = 8800,
                    Units = units,
                    BackingVocals = new[]
                    {
                        new BackingVocal("There's", 5500, 5700),
                        new BackingVocal("a", 5700, 5800),
                        new BackingVocal("Baldasso", 5800, 6300),
                        new BackingVocal("broadcast", 6300, 6800),
                        new BackingVocal("in", 6800, 6900),
                        new BackingVocal("Série", 6900, 7300),
                        new BackingVocal("B", 7300, 7600),
                    },
                },
            });

            return beatmap;
        }

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("markers setting on", () => ((TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!)
                                                .GetBindable<bool>(TypeBeatRulesetSetting.ShowSyllableMarkers).Value = true);
            AddUntilStep("row loaded", () => row()?.IsLoaded == true);
            AddStep("author jor|na|da", () => TypeBeatEditorOperations.SetLineText(EditorBeatmap, line(), pipe_form));
            AddUntilStep("row at rest", () => row().TextBox.Text == rest_form);

            float fullWidth = 0;
            AddStep("narrow panel", () =>
            {
                fullWidth = box().DrawWidth;
                panel().Width = 0.6f;
            });
            AddUntilStep("box narrowed", () => box().DrawWidth < fullWidth - 60);
            AddStep("note narrow width", () => narrowWidth = box().DrawWidth);
            AddAssert("line longer than the full box", () => row().TextFlowDrawable.DrawWidth > fullWidth + 60);
        }

        [Test]
        public void TestRestViewShowsTheStart()
        {
            AddUntilStep("first character in view", () => Math.Abs(firstLeft() - text_padding) < 0.5f);
            AddAssert("end clipped", () => lastRight() > box().DrawWidth);
            AddAssert("marks on their gaps", marksSitInGaps);

            AddStep("widen panel", () => panel().Width = 1);
            AddUntilStep("box widened", () => box().DrawWidth > wideEnough());
            AddUntilStep("still from the start", () => Math.Abs(firstLeft() - text_padding) < 0.5f);
            AddAssert("end still clipped", () => lastRight() > box().DrawWidth);
            AddAssert("marks on their gaps", marksSitInGaps);
        }

        [Test]
        public void TestFocusedBoxRefitsToItsWidth()
        {
            AddStep("click into the box", () =>
            {
                InputManager.MoveMouseTo(box());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("box focused", () => box().HasFocus);
            AddStep("caret to the end", () => InputManager.Key(Key.End));
            AddUntilStep("end in view", () => Math.Abs(lastRight() - (box().DrawWidth - text_padding)) < 0.5f);

            AddStep("widen panel", () => panel().Width = 1);
            AddUntilStep("box widened", () => box().DrawWidth > wideEnough());
            AddUntilStep("no gap on the right", () => Math.Abs(lastRight() - (box().DrawWidth - text_padding)) < 0.5f);
            AddAssert("start still clipped", () => firstLeft() < 0);

            AddStep("narrow panel", () => panel().Width = 0.6f);
            AddUntilStep("caret end back in view", () => Math.Abs(lastRight() - (box().DrawWidth - text_padding)) < 0.5f);

            AddStep("blur", () => InputManager.Key(Key.Enter));
            AddUntilStep("back at rest", () => !box().HasFocus && box().Text == rest_form);
            AddUntilStep("rest view from the start", () => Math.Abs(firstLeft() - text_padding) < 0.5f);
            AddAssert("marks on their gaps", marksSitInGaps);
        }

        // The narrow box's width, and a widened box's least width: wider by a clear margin, so a
        // stale offset would leave a visible gap.
        private float narrowWidth;

        private float wideEnough() => narrowWidth + 60;

        /// <summary>The first character's left edge, in the box's own space.</summary>
        private float firstLeft() => box().ToLocalSpace(row().CharacterDrawable(0).ScreenSpaceDrawQuad.TopLeft).X;

        /// <summary>The last character's right edge, in the box's own space.</summary>
        private float lastRight() => box().ToLocalSpace(row().CharacterDrawable(row().TextBox.Text.Length - 1).ScreenSpaceDrawQuad.TopRight).X;

        /// <summary>Each visible mark's apex (its top-centre) is on the left edge of its gap's character, in screen space.</summary>
        private bool marksSitInGaps()
        {
            int[] gaps = LineListPanel.RestGapsOf(TypeBeatEditorOperations.PipeDisplayText(line().Line));
            var marks = row().VisibleRestMarkers.ToArray();

            if (gaps.Length == 0 || marks.Length != gaps.Length)
                return false;

            for (int k = 0; k < gaps.Length; k++)
            {
                var q = marks[k].ScreenSpaceDrawQuad;
                float apexX = (q.TopLeft.X + q.TopRight.X) / 2;
                float gapX = row().CharacterDrawable(gaps[k]).ScreenSpaceDrawQuad.TopLeft.X;

                if (Math.Abs(apexX - gapX) > 0.5f)
                    return false;
            }

            return true;
        }

        private OsuTextBox box() => row().TextBox;

        private TypeBeatHitObject line() => EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Single();

        private LineListPanel panel() => Editor.ChildrenOfType<LineListPanel>().Single();

        private LineListPanel.LineRow row() => Editor.ChildrenOfType<LineListPanel.LineRow>().SingleOrDefault()!;
    }
}
