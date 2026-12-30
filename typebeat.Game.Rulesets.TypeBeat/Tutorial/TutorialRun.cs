// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Audio.Track;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Textures;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Rulesets.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Skinning;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.Tutorial
{
    /// <summary>
    /// One play of a <see cref="TutorialPractice"/>, by the game or by the player. It is played as any map is, with the counters, but on a
    /// clock of its own with a tick for each syllable in place of a song, and nothing is kept of it.
    /// </summary>
    internal partial class TutorialRun : CompositeDrawable
    {
        /// <summary>
        /// How long before the first word it starts (ms).
        /// </summary>
        private const double lead_in = 2500;

        /// <summary>
        /// How long it goes on after the line is over (ms).
        /// </summary>
        private const double time_after = 1200;

        /// <summary>
        /// How long after the game's typo the player goes on from it (ms).
        /// </summary>
        private const double hand_over_after = 300;

        private readonly TypeBeatRuleset ruleset;

        public readonly TutorialPractice Practice;

        /// <summary>
        /// Whether the game plays the line, rather than the player.
        /// </summary>
        public readonly bool ByTheGame;

        /// <summary>
        /// Whether it stands still.
        /// </summary>
        public bool Held { get; set; }

        /// <summary>
        /// How loud the ticks are. Something is being said while the game plays.
        /// </summary>
        public double TickVolume => ByTheGame ? 0.25 : 1;

        /// <summary>
        /// Whether the line was got right. Null until it is over.
        /// </summary>
        public bool? Passed { get; private set; }

        /// <summary>
        /// Raised once, as the player goes on from the game's typo, where there is one.
        /// </summary>
        public event Action? HandedOver;

        /// <summary>
        /// Raised once, as the line is over, with whether it was got right.
        /// </summary>
        public event Action<bool>? LineOver;

        /// <summary>
        /// Raised once, a moment after the line is over.
        /// </summary>
        public event Action? Ended;

        public TypingEngine Engine => drawableRuleset.Engine;

        /// <summary>
        /// The time in the line, whose first word is sung at 0.
        /// </summary>
        public double CurrentTime => clock.CurrentTime;

        public TutorialFocus Focus
        {
            set
            {
                focus = value;

                if (IsLoaded)
                    counters.Focus = value;
            }
        }

        /// <summary>
        /// Whether to show how well each syllable is timed, where that is what the player has to get right.
        /// </summary>
        public bool ShowsTiming { get; set; }

        private readonly ManualClock clock = new ManualClock { CurrentTime = -lead_in, Rate = 1, IsRunning = true };
        private TutorialGreyable line = null!;
        private TutorialCounters counters = null!;
        private TutorialFocus focus;

        private DependencyContainer dependencies = null!;
        private DrawableTypeBeatRuleset drawableRuleset = null!;
        private Container words = null!;

        // What the game plays of it.
        private Score? played;

        private Sample? tick;
        private double[] tickTimes = null!;
        private int nextTick;

        private double? handOverAt;
        private double? endAt;

        public TutorialRun(TypeBeatRuleset ruleset, TutorialPractice practice, bool byTheGame)
        {
            this.ruleset = ruleset;
            Practice = practice;
            ByTheGame = byTheGame;

            RelativeSizeAxes = Axes.Both;
        }

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent) =>
            dependencies = new DependencyContainer(base.CreateChildDependencies(parent));

        [BackgroundDependencyLoader]
        private void load(AudioManager audio, OsuConfigManager config)
        {
            IReadOnlyList<Mod> mods = Array.Empty<Mod>();

            var working = new PracticeWorkingBeatmap(Practice.CreateBeatmap(ruleset.RulesetInfo), audio);
            var playable = working.GetPlayableBeatmap(ruleset.RulesetInfo, mods);

            var scoreProcessor = ruleset.CreateScoreProcessor();
            scoreProcessor.Mods.Value = mods;
            scoreProcessor.ApplyBeatmap(playable);

            // What a play is given, for the game's own map, mods and song to be left alone.
            var workingBindable = new Bindable<WorkingBeatmap>(working);
            var rulesetBindable = new Bindable<RulesetInfo>(ruleset.RulesetInfo);
            var modsBindable = new Bindable<IReadOnlyList<Mod>>(mods);

            dependencies.CacheAs<IBindable<WorkingBeatmap>>(workingBindable);
            dependencies.CacheAs(workingBindable);
            dependencies.CacheAs<IBindable<RulesetInfo>>(rulesetBindable);
            dependencies.CacheAs(rulesetBindable);
            dependencies.CacheAs<IBindable<IReadOnlyList<Mod>>>(modsBindable);
            dependencies.CacheAs(modsBindable);
            dependencies.CacheAs(playable);
            dependencies.CacheAs(mods);
            dependencies.CacheAs<ScoreProcessor>(scoreProcessor);

            drawableRuleset = new DrawableTypeBeatRuleset(ruleset, playable, mods) { LyricsOnly = true };
            drawableRuleset.NewResult += scoreProcessor.ApplyResult;
            drawableRuleset.RevertResult += scoreProcessor.RevertResult;

            dependencies.CacheAs<DrawableRuleset>(drawableRuleset);

            played = ByTheGame ? Practice.CreateDemo(ruleset, playable) : Practice.CreateStart(ruleset, playable);

            if (played != null && !ByTheGame)
                handOverAt = played.Replay.Frames[^1].Time + hand_over_after;

            tick = audio.Samples.Get(@"UI/metronome-tick");

            // The ticks are what is heard, so they are as far from what is seen as the player set the songs to be.
            double audioOffset = config.Get<double>(OsuSetting.AudioOffset);
            tickTimes = Practice.SyllableTimes.Select(t => t + audioOffset).ToArray();

            Engine.CharJudged += onCharJudged;
            Engine.HoldTailJudged += onHoldTailJudged;
            Engine.Finished += onFinished;

            InternalChildren = new Drawable[]
            {
                scoreProcessor,
                line = new TutorialGreyable(played != null)
                {
                    Children = new Drawable[]
                    {
                        new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Clock = new FramedClock(clock),
                            Child = drawableRuleset,
                        },
                        words = new Container { RelativeSizeAxes = Axes.Both },
                    }
                },
                counters = new TutorialCounters(played != null),
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            counters.Focus = focus;

            // Before the play completes its own load, for it to know from the start who plays.
            if (played != null)
                drawableRuleset.SetReplayScore(played);
        }

        private void playTick()
        {
            if (tick?.GetChannel() is not SampleChannel channel)
                return;

            channel.Volume.Value = TickVolume;
            channel.Play();
        }

        protected override void Update()
        {
            base.Update();

            if (Held)
                return;

            // Ahead of the play, which reads it when it updates.
            clock.CurrentTime += Time.Elapsed;

            for (; nextTick < tickTimes.Length && clock.CurrentTime >= tickTimes[nextTick]; nextTick++)
                playTick();

            if (handOverAt <= clock.CurrentTime)
            {
                handOverAt = null;
                drawableRuleset.SetReplayScore(null!);
                line.BringBack();
                counters.BringBack();
                HandedOver?.Invoke();
            }

            if (endAt <= clock.CurrentTime)
            {
                endAt = null;
                Ended?.Invoke();
            }
        }

        private void onFinished()
        {
            Passed = Practice.PassedBy(Engine);
            endAt = clock.CurrentTime + time_after;

            LineOver?.Invoke(Passed.Value);
        }

        private void onCharJudged(CharJudgement judgement)
        {
            if (!ShowsTiming || Practice.GreatsNeeded == 0)
                return;

            var line = Engine.Lines[judgement.LineIndex];

            if (Engine.GroupingOf(line).Groups.All(s => s.StartCell != judgement.CellIndex))
                return;

            switch (judgement.Type)
            {
                case JudgementType.WrongChar:
                case JudgementType.Abandoned:
                case JudgementType.Miss:
                    return;

                case JudgementType.Great:
                    showWord(judgement.CellIndex, "Great", TypeBeatStyle.SungAccent);
                    return;

                default:
                    showWord(judgement.CellIndex, judgement.Delta < 0 ? "Early" : "Late", judgement.Delta < 0 ? TypeBeatStyle.EarlyTint : TypeBeatStyle.LateTint);
                    return;
            }
        }

        private void onHoldTailJudged(HoldTailJudgement judgement)
        {
            // Never pressed.
            if (judgement.AtSeal)
                return;

            // It can't be let go of too late.
            if (judgement.Type == JudgementType.Great)
                showWord(judgement.CellIndex, "Great", TypeBeatStyle.SungAccent);
            else
                showWord(judgement.CellIndex, "Early", TypeBeatStyle.EarlyTint);
        }

        /// <summary>
        /// Pops a word up over a character.
        /// </summary>
        private void showWord(int character, string text, Color4 colour)
        {
            if (((TypeBeatPlayfield)drawableRuleset.Playfield).Stage.DisplayAt(0) is not LyricLineDisplay line)
                return;

            var place = line.PositionOfCell(character);
            place.X += line.CellWidthAt(character) / 2;

            OsuSpriteText word;

            words.Add(word = new OsuSpriteText
            {
                Origin = Anchor.BottomCentre,
                Position = line.ToSpaceOfOtherDrawable(place, words),
                Font = TypeBeatStyle.Mono(20),
                Colour = colour,
                Text = text,
                ShadowColour = TypeBeatStyle.TextShadow,
                ShadowOffset = TypeBeatStyle.TEXT_SHADOW_OFFSET,
            });

            word.FadeInFromZero(80)
                .MoveToOffset(new Vector2(0, -10), 250, Easing.OutQuint)
                .Delay(450)
                .FadeOut(250)
                .Expire();
        }

        /// <summary>
        /// The line as a map with nothing else: no background, no song.
        /// </summary>
        private class PracticeWorkingBeatmap : WorkingBeatmap
        {
            private readonly IBeatmap beatmap;

            public PracticeWorkingBeatmap(IBeatmap beatmap, AudioManager audio)
                : base(beatmap.BeatmapInfo, audio)
            {
                this.beatmap = beatmap;
            }

            protected override IBeatmap GetBeatmap() => beatmap;

            public override Texture? GetBackground() => null;

            protected override Track? GetBeatmapTrack() => null;

            protected override ISkin? GetSkin() => null;

            public override Stream? GetStream(string storagePath) => null;
        }
    }
}
