// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets;

namespace typebeat.Game.Screens.Select
{
    public partial class BeatmapTitleWedge
    {
        /// <summary>
        /// Shown beside the status when the selected map can be played with the Polyglot mod.
        /// </summary>
        public partial class PolyglotPill : CircularContainer
        {
            private const string polyglot_acronym = "PG";

            private const double fade_duration = 400;

            [Resolved]
            private IBindable<WorkingBeatmap> working { get; set; } = null!;

            [Resolved]
            private IBindable<RulesetInfo> ruleset { get; set; } = null!;

            private OsuSpriteText text = null!;

            private CancellationTokenSource? cancellationSource;

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                AutoSizeAxes = Axes.Both;
                Masking = true;
                Alpha = 0;
                // What is scheduled does not run while hidden otherwise, so it could never be shown.
                AlwaysPresent = true;

                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4Extensions.FromHex(@"66e0ff"),
                    },
                    text = new OsuSpriteText
                    {
                        Font = OsuFont.GetFont(size: OsuFont.Style.Caption1.Size, weight: FontWeight.Bold),
                        Padding = new MarginPadding { Horizontal = 6, Vertical = 1 },
                        Colour = colourProvider.Background3,
                    },
                };
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                working.BindValueChanged(_ => updateState());
                ruleset.BindValueChanged(_ => updateState(), true);
            }

            private void updateState()
            {
                cancellationSource?.Cancel();
                cancellationSource = new CancellationTokenSource();

                var token = cancellationSource.Token;
                var beatmap = working.Value;
                var polyglot = ruleset.Value.CreateInstance().CreateModFromAcronym(polyglot_acronym);

                if (polyglot == null)
                {
                    this.FadeOut(fade_duration, Easing.OutQuint);
                    return;
                }

                text.Text = ((LocalisableString)polyglot.Name).ToUpper();

                Task.Run(() =>
                {
                    // This can take time, as the map has to be read.
                    bool available = polyglot.IsAvailableFor(beatmap);

                    Schedule(() =>
                    {
                        if (!token.IsCancellationRequested)
                            this.FadeTo(available ? 1 : 0, fade_duration, Easing.OutQuint);
                    });
                }, token);
            }

            protected override void Dispose(bool isDisposing)
            {
                cancellationSource?.Cancel();
                base.Dispose(isDisposing);
            }
        }
    }
}
