// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osu.Framework.Threading;
using osu.Framework.Utils;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Drawables;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online.Leaderboards;
using typebeat.Game.Resources.Localisation.Web;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Screens.Ranking.Expanded;
using typebeat.Game.Screens.Ranking.Expanded.Statistics;
using typebeat.Game.Screens.Select;
using typebeat.Game.Skinning;
using typebeat.Game.Users.Drawables;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Ranking
{
    /// <summary>
    /// All there is to know about a score: its player's picture in the middle, what they got in a circle around it, and the song above that as a title.
    /// The picture comes out of the score's row in the <see cref="ResultsLeaderboard"/>, and the rest comes out of the picture.
    /// </summary>
    public partial class ScoreDetails : CompositeDrawable
    {
        /// <summary>
        /// The room everything is laid out for, before it is scaled to the screen.
        /// </summary>
        private static readonly Vector2 layout_size = new Vector2(640, 768 - TwoLayerButton.SIZE_EXTENDED.Y);

        private const float picture_size = 160;

        /// <summary>
        /// How far what the player got is from the middle of the picture.
        /// </summary>
        private const float circle_radius = 195;

        /// <summary>
        /// How far the middle of the song is from there.
        /// </summary>
        private const float song_distance = 318;

        /// <summary>
        /// The picture's corners and its size are those in a row, for one to take the place of the other.
        /// </summary>
        private const float row_picture_size = BeatmapLeaderboardScore.HEIGHT;

        private const double pop_duration = 650;

        /// <summary>
        /// How long the details of one score take to make way for those of another.
        /// </summary>
        private const double swap_duration = 100;

        public readonly ScoreInfo Score;

        /// <summary>
        /// Called when the user wants to get back to the leaderboard.
        /// </summary>
        public Action? Dismissed;

        /// <summary>
        /// Called when the picture is in the middle and starts to hold the rest back, for <see cref="MenuSkyStars.Whirl.DURATION"/>.
        /// </summary>
        public Action? BuildingUp;

        /// <summary>
        /// Whether this is shown, and not on its way back.
        /// </summary>
        public bool IsShown { get; private set; }

        /// <summary>
        /// Whether everything has come to where it belongs.
        /// </summary>
        public bool IsAtRest => IsShown && !buildsUpNext && LatestTransformEndTime <= Time.Current;

        /// <summary>
        /// Whether the player's picture has loaded.
        /// </summary>
        public bool HasPicture { get; private set; }

        /// <summary>
        /// How far the picture has got from its row to the middle of the screen, from 0 to 1.
        /// </summary>
        public float PictureProgress => pictureProgress.Value;

        public Vector2 PictureScreenSpaceCentre => ToScreenSpace(picture.Position);

        /// <summary>
        /// Where the picture goes, and everything comes from.
        /// </summary>
        public Vector2 ScreenSpaceMiddle => ToScreenSpace(middle);

        // How far the picture is from its row to the middle, and how far the rest is from the picture to its place.
        private readonly BindableFloat pictureProgress = new BindableFloat();
        private readonly BindableFloat restProgress = new BindableFloat();

        // Whether the build-up is still to come, once the picture is in the middle.
        private bool buildsUpNext;

        private readonly Func<Quad> pictureInRow;

        private readonly List<(Drawable Drawable, float Angle, float Distance)> rest = new List<(Drawable, float, float)>();

        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();

        private Container shade = null!;
        private Container picture = null!;
        private AvatarWithFlag avatar = null!;

        private PoolableSkinnableSample rankSound = null!;
        private ScheduledDelegate? rankSoundPlayback;

        private TruncatingSpriteText title = null!;
        private TruncatingSpriteText artist = null!;
        private TruncatingSpriteText difficultyName = null!;
        private FillFlowContainer difficulty = null!;
        private StarRatingDisplay starRating = null!;

        private float layoutScale => Math.Min(DrawWidth / layout_size.X, DrawHeight / layout_size.Y);

        /// <summary>
        /// The middle of the whole screen, which has buttons under this.
        /// </summary>
        private Vector2 middle => new Vector2(DrawWidth / 2, DrawHeight / 2 + TwoLayerButton.SIZE_EXTENDED.Y / 2 * layoutScale);

        /// <param name="score">The score.</param>
        /// <param name="pictureInRow">Where the player's picture is in the score's row on the screen.</param>
        public ScoreDetails(ScoreInfo score, Func<Quad> pictureInRow)
        {
            Score = score;
            this.pictureInRow = pictureInRow;

            RelativeSizeAxes = Axes.Both;
            Alpha = 0;

            // For the picture to get here before it shows.
            AlwaysPresent = true;
        }

        [BackgroundDependencyLoader]
        private void load(ScoreManager scoreManager, OsuColour colours, RealmAccess realm, BeatmapDifficultyCache difficultyCache)
        {
            var ruleset = Score.Ruleset.CreateInstance();
            var rank = Score.GetDisplayRank();

            AddInternal(rankSound = new PoolableSkinnableSample(new SampleInfo(rankSoundOf(rank))));

            var maxCombo = new StatisticDisplay(BeatmapsetsStrings.ShowScoreboardHeadersCombo, Score.MaxCombo.ToString())
            {
                Maximum = ruleset.GetMaximumAchievableCombo(Score, null),
            };

            // The stars that go by behind the text would make it hard to read.
            AddInternal(shade = new Container
            {
                Origin = Anchor.Centre,
                Size = new Vector2(420, 540),
                Masking = true,
                CornerRadius = 210,
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Shadow,
                    Colour = Color4.Black.Opacity(0.55f),
                    Radius = 130,
                },
            });

            // Clockwise from the top left, as seen from the picture.
            rest.Add((new GlowingSpriteText
            {
                GlowColour = OsuColour.ForRank(rank),
                Spacing = new Vector2(-15, 0),
                Text = DrawableRank.GetRankLetter(rank),
                Font = OsuFont.Numeric.With(size: 76),
                UseFullGlyphHeight = false,
            }, -140, circle_radius));
            rest.Add((createSong(), -90, song_distance));
            rest.Add((new OsuSpriteText
            {
                Current = scoreManager.GetBindableTotalScoreString(Score),
                Font = OsuFont.Torus.With(size: 48, weight: FontWeight.SemiBold),
            }, -90, circle_radius));
            rest.Add((new PerformanceStatistic(Score), -40, circle_radius));
            rest.Add((new StatisticDisplay("Typos", ruleset.GetTypoCount(Score)?.ToString() ?? "-"), 0, circle_radius));

            foreach (var statistic in Score.GetStatisticsForDisplay())
            {
                if (angleOf(statistic.Result) is float angle)
                    rest.Add((new StatisticDisplay(statistic.DisplayName, statistic.Count.ToString()) { HeaderColour = colours.ForHitResult(statistic.Result) }, angle, circle_radius));
            }

            rest.Add((maxCombo, 144, circle_radius));
            rest.Add((new StatisticDisplay(BeatmapsetsStrings.ShowScoreboardHeadersAccuracy, Score.DisplayAccuracy), 180, circle_radius));

            foreach (var (drawable, _, _) in rest)
            {
                drawable.Origin = Anchor.Centre;
                AddInternal(drawable);
            }

            var avatarContainer = new Container
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Scale = new Vector2(1.1f),
            };

            AddInternal(picture = new ClickableContainer
            {
                Origin = Anchor.Centre,
                Size = new Vector2(row_picture_size),
                Masking = true,
                CornerRadius = 10,
                Action = () => Dismissed?.Invoke(),
                Child = avatar = new AvatarWithFlag(avatarContainer, Score.User.CountryCode) { RelativeSizeAxes = Axes.Both },
            });

            // This takes the place of the same picture in the row, so neither the flag nor the player's picture fades in.
            avatar.Badge.Child = new DrawableFlag(Score.User.CountryCode) { RelativeSizeAxes = Axes.Both };

            LoadComponentAsync(new DrawableAvatar(Score.User), loaded =>
            {
                loaded.OnLoadComplete += _ => loaded.FinishTransforms();
                avatarContainer.Add(loaded);

                HasPicture = true;
                AlwaysPresent = false;
            }, cancellation.Token);

            // The beatmap of a score can be one that is only online.
            if (realm.Run(r => r.Find<BeatmapInfo>(Score.BeatmapInfo!.ID)) != null)
                loadDifficulty(difficultyCache, ruleset, maxCombo);
        }

        /// <summary>
        /// Where the count of a hit result is. The better ones are further to the right.
        /// </summary>
        private static float? angleOf(HitResult result)
        {
            switch (result)
            {
                case HitResult.Great:
                    return 36;

                case HitResult.Ok:
                    return 64;

                case HitResult.Meh:
                    return 90;

                case HitResult.Miss:
                    return 116;

                default:
                    return null;
            }
        }

        private Drawable createSong()
        {
            var beatmap = Score.BeatmapInfo!;
            var metadata = beatmap.BeatmapSet?.Metadata ?? beatmap.Metadata;
            string creator = metadata.Author.Username;

            var song = new FillFlowContainer
            {
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Vertical,
                Children = new Drawable[]
                {
                    title = new TruncatingSpriteText
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Text = new RomanisableString(metadata.TitleUnicode, metadata.Title),
                        Font = OsuFont.Torus.With(size: 38, weight: FontWeight.SemiBold),
                    },
                    artist = new TruncatingSpriteText
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Text = new RomanisableString(metadata.ArtistUnicode, metadata.Artist),
                        Font = OsuFont.Torus.With(size: 24, weight: FontWeight.SemiBold),
                    },
                    difficulty = new FillFlowContainer
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(8, 0),
                        Margin = new MarginPadding { Top = 6 },
                        Children = new Drawable[]
                        {
                            starRating = new StarRatingDisplay(new StarDifficulty(beatmap.StarRating, 0))
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                Scale = new Vector2(1.2f),
                            },
                            difficultyName = new TruncatingSpriteText
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                Text = beatmap.DifficultyName,
                                Font = OsuFont.Torus.With(size: 20, weight: FontWeight.SemiBold),
                            },
                            new OsuTextFlowContainer(t => t.Font = OsuFont.Torus.With(size: 20))
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                AutoSizeAxes = Axes.Both,
                            }.With(t =>
                            {
                                if (!string.IsNullOrEmpty(creator))
                                {
                                    t.AddText("mapped by ");
                                    t.AddText(creator, c => c.Font = c.Font.With(weight: FontWeight.SemiBold));
                                }
                            }),
                            new ModDisplay
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                ExpansionMode = ExpansionMode.AlwaysExpanded,
                                Scale = new Vector2(0.6f),
                                Alpha = Score.Mods.Length > 0 ? 1 : 0,
                                Current = { Value = Score.Mods },
                            },
                        },
                    },
                },
            };

            if (Score.Date != default)
            {
                song.Add(new PlayedOnText(Score.Date, true)
                {
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.TopCentre,
                    Margin = new MarginPadding { Top = 6 },
                    Font = OsuFont.Torus.With(size: 16, weight: FontWeight.SemiBold),
                    Colour = StatisticDisplay.HEADER_COLOUR,
                });
            }

            return song;
        }

        /// <summary>
        /// Brings what depends on the mods up to date once it is known.
        /// </summary>
        private void loadDifficulty(BeatmapDifficultyCache difficultyCache, Ruleset ruleset, StatisticDisplay maxCombo) => Task.Run(async () =>
        {
            var loaded = await difficultyCache.GetDifficultyAsync(Score.BeatmapInfo!, Score.Ruleset, Score.Mods, cancellation.Token).ConfigureAwait(false);

            if (loaded == null)
                return;

            Schedule(() =>
            {
                starRating.Current.Value = loaded.Value;
                maxCombo.Maximum = ruleset.GetMaximumAchievableCombo(Score, loaded.Value.DifficultyAttributes);
            });
        }, cancellation.Token);

        /// <summary>
        /// Takes the picture out of its row to the middle of the screen, and the rest out of the picture.
        /// </summary>
        /// <param name="buildUp">Whether the picture gets to the middle first, and holds the rest back for a while there. Otherwise, everything comes out right away.</param>
        /// <param name="fromRow">Whether the picture comes out of its row. Otherwise, it starts in the middle.</param>
        public void Appear(bool buildUp, bool fromRow)
        {
            stopAnimation();

            IsShown = true;
            buildsUpNext = buildUp;

            if (!fromRow)
                pictureProgress.Value = 1;

            if (!buildUp)
            {
                this.FadeIn(fromRow ? 0 : swap_duration, Easing.OutQuint);
                this.TransformBindableTo(pictureProgress, 1, 220, Easing.OutCubic);
                this.TransformBindableTo(restProgress, 1, pop_duration, Easing.OutExpo);
                shade.FadeIn(fromRow ? 300 : 0);
                return;
            }

            // The same picture is under it, unless that had not loaded.
            this.FadeIn(100);

            this.Delay(200).TransformBindableTo(pictureProgress, 1, 350, Easing.InOutCubic);

            // Not in the way of the stars as they fall.
            shade.FadeOut();
        }

        private void startBuildUp()
        {
            const double burst = MenuSkyStars.Whirl.DURATION * 1000;

            buildsUpNext = false;

            this.Delay(burst).TransformBindableTo(restProgress, 1, pop_duration, Easing.OutExpo);
            rankSoundPlayback = Scheduler.AddDelayed(() => rankSound.Play(), burst);

            shade.Delay(burst).FadeIn(300);

            BuildingUp?.Invoke();
        }

        /// <summary>
        /// Takes everything back into the picture, and the picture into its row.
        /// </summary>
        public void Return()
        {
            if (!IsShown)
                return;

            stopAnimation();
            IsShown = false;

            const double duration = 450;

            this.FadeIn().Delay(duration).FadeOut();
            this.TransformBindableTo(restProgress, 0, 200, Easing.InCubic);
            this.TransformBindableTo(pictureProgress, 0, duration, Easing.OutQuint);
            shade.FadeOut(200);
        }

        /// <summary>
        /// Makes way for the details of another score.
        /// </summary>
        public void Vanish()
        {
            stopAnimation();
            IsShown = false;

            // Not before the other ones are there.
            this.FadeOut(swap_duration, Easing.InQuint);
            this.Delay(swap_duration).TransformBindableTo(pictureProgress, 0);
            this.Delay(swap_duration).TransformBindableTo(restProgress, 0);
        }

        private void stopAnimation()
        {
            buildsUpNext = false;
            rankSoundPlayback?.Cancel();
            ClearTransforms();
        }

        private static string rankSoundOf(ScoreRank rank)
        {
            switch (rank)
            {
                case ScoreRank.XH:
                case ScoreRank.X:
                    return @"Results/rank-impact-pass-ss";

                case ScoreRank.SH:
                case ScoreRank.S:
                case ScoreRank.A:
                    return @"Results/rank-impact-pass";

                case ScoreRank.B:
                case ScoreRank.C:
                    return @"Results/rank-impact-fail";

                default:
                    return @"Results/rank-impact-fail-d";
            }
        }

        // Nothing here is in the way of the leaderboard when that is shown.
        public override bool PropagatePositionalInputSubTree => IsShown && base.PropagatePositionalInputSubTree;

        protected override bool OnScroll(ScrollEvent e)
        {
            // The leaderboard gets it too. It would not notice where it has nothing to scroll.
            if (!e.ControlPressed && !e.AltPressed && !e.ShiftPressed && !e.SuperPressed)
                Dismissed?.Invoke();

            return false;
        }

        protected override void Update()
        {
            base.Update();

            if (buildsUpNext && pictureProgress.Value >= 1)
                startBuildUp();

            float scale = layoutScale;

            var inRow = ToLocalSpace(pictureInRow()).AABBFloat;
            float size = Interpolation.ValueAt(pictureProgress.Value, inRow.Width, picture_size * scale, 0f, 1f);

            picture.Position = Vector2.Lerp(inRow.Centre, middle, pictureProgress.Value);
            picture.Scale = new Vector2(size / row_picture_size);

            // It is a label there, and does not need as much of the picture where that is this large.
            avatar.Badge.Scale = new Vector2(1 - 0.4f * pictureProgress.Value);

            // Under all of the text, which goes further up than down.
            shade.Position = middle - new Vector2(0, 60 * scale);
            shade.Scale = new Vector2(scale);

            float progress = restProgress.Value;

            foreach (var (drawable, angle, distance) in rest)
            {
                // Turns the same way as the stars on its way out.
                float current = float.DegreesToRadians(angle - 25 * (1 - progress));

                drawable.Position = picture.Position + new Vector2(MathF.Cos(current), MathF.Sin(current)) * distance * scale * progress;
                drawable.Scale = new Vector2(scale * (0.2f + 0.8f * progress));
                drawable.Alpha = Math.Clamp(progress * 4, 0, 1);
            }

            // What does not fit is cut off, or smaller where there is more than a name.
            float room = (DrawWidth - 40) / scale;

            title.MaxWidth = artist.MaxWidth = room;
            difficultyName.MaxWidth = room / 2;
            difficulty.Scale = new Vector2(difficulty.DrawWidth > 0 ? Math.Min(1, room / difficulty.DrawWidth) : 1);
        }

        protected override void Dispose(bool isDisposing)
        {
            cancellation.Cancel();
            base.Dispose(isDisposing);
        }
    }
}
