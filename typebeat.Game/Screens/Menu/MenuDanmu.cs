// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Logging;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Screens.Play.Danmu;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The danmu of the difficulty the main menu's lyrics are typed from (<see cref="MenuLyrics.Source"/>, the set's highest),
    /// flying between the logo and the lyrics on the song's own time. Fetched again for each song.
    /// </summary>
    public partial class MenuDanmu : CompositeDrawable
    {
        /// <summary>How far below the middle of the logo the band begins, clear of its letters (at full size).</summary>
        public const float LOGO_CLEARANCE = 35;

        /// <summary>How far above the middle of the screen the band ends, where the ellipse the stars go round begins (at full size).</summary>
        public const float LYRICS_CLEARANCE = 79;

        private readonly MenuLyrics lyrics;

        public DanmuLayer Layer { get; }

        [Resolved]
        private IBeatSyncProvider beatSyncSource { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private LyricFontManager? fonts { get; set; }

        private readonly Bindable<bool> showDanmu = new Bindable<bool>(true);

        /// <summary>The difficulty whose danmu were last asked for.</summary>
        public WorkingBeatmap? FetchedFor { get; private set; }

        private GetBeatmapDanmuRequest? request;

        public MenuDanmu(MenuLyrics lyrics)
        {
            this.lyrics = lyrics;

            RelativeSizeAxes = Axes.Both;
            InternalChild = Layer = new DanmuLayer();
        }

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            config.BindWith(OsuSetting.ShowDanmu, showDanmu);
            Layer.TimeSource = () => beatSyncSource.Clock.CurrentTime;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            showDanmu.BindValueChanged(show => Layer.Alpha = show.NewValue ? 1 : 0, true);
        }

        /// <summary>Places the band, in this drawable's space.</summary>
        public void SetBand(float top, float bottom)
        {
            Layer.BandTop = top;
            Layer.BandBottom = bottom;
        }

        protected override void Update()
        {
            base.Update();

            if (lyrics.Source is WorkingBeatmap source && !ReferenceEquals(source, FetchedFor))
                fetch(source);
        }

        private void fetch(WorkingBeatmap source)
        {
            FetchedFor = source;
            request?.Cancel();
            request = null;
            Layer.SetDanmu(Array.Empty<(double, string)>());

            int beatmapId = source.BeatmapInfo.OnlineID;

            if (beatmapId <= 0 || !api.IsLoggedIn || api.LocalUser.Value.OnlineID <= 1)
                return;

            var req = request = new GetBeatmapDanmuRequest(beatmapId);

            req.Success += list => Schedule(() =>
            {
                if (req != request)
                    return;

                var danmu = list.Danmu.Select(d => ((double)d.Time, d.Text)).ToList();

                // The glyphs are looked for off the update thread, as for the lyrics.
                Task.Run(() => fonts?.EnsureCoverage(danmu.SelectMany(d => d.Text))).ContinueWith(_ => Schedule(() =>
                {
                    if (req == request)
                        Layer.SetDanmu(danmu);
                }));
            });
            req.Failure += e =>
            {
                if (e is not OperationCanceledException)
                    Logger.Log($"Could not fetch the danmu of beatmap {beatmapId}: {e.Message}");
            };

            api.Queue(req);
        }

        protected override void Dispose(bool isDisposing)
        {
            request?.Cancel();
            base.Dispose(isDisposing);
        }
    }
}
