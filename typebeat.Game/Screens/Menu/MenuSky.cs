// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Rendering.Vertices;
using osu.Framework.Graphics.Shaders;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Framework.Logging;
using osu.Framework.Utils;
using osuTK;
using osuTK.Graphics;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The night sky behind the main menu. Its stars go round the lyrics in the middle, and space is bent there.
    /// They go faster the more intense the music is.
    /// </summary>
    public partial class MenuSky : CompositeDrawable
    {
        /// <summary>
        /// The size of the picture. It is made for a menu that is 1080 tall in the same lengths, and has some more above and below.
        /// </summary>
        private static readonly Vector2 picture_size = new Vector2(1920, 1280);

        /// <summary>
        /// The scale of the picture that makes it fit what is in front of it, as screens are 768 tall.
        /// </summary>
        private const float menu_scale = 768f / 1080;

        /// <summary>
        /// The place in the picture that goes in the middle of the screen: what the stars go round.
        /// </summary>
        private static readonly Vector2 middle = new Vector2(968, 637);

        private Container content = null!;
        private Stars stars = null!;

        [BackgroundDependencyLoader]
        private void load(OsuGameBase game, LargeTextureStore textures)
        {
            RelativeSizeAxes = Axes.Both;

            using var reader = new StreamReader(game.Resources.GetStream(@"Menu/sky-stars.txt"));

            InternalChild = content = new Container
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Custom,
                OriginPosition = middle,
                Size = picture_size,
                Children = new Drawable[]
                {
                    new Sprite
                    {
                        RelativeSizeAxes = Axes.Both,
                        Texture = textures.Get(@"Menu/sky-clouds"),
                    },
                    stars = new Stars(new MenuSkyStars(reader)) { Position = middle },
                }
            };
        }

        /// <summary>
        /// Puts some of the stars in a <see cref="MenuSkyStars.Whirl"/>.
        /// </summary>
        /// <param name="screenSpacePlace">What they fall into.</param>
        /// <param name="share">How many of those that can be seen do, from 0 for none to 1 for all. The closest ones do first.</param>
        public void Whirl(Vector2 screenSpacePlace, float share) => stars.Whirl(screenSpacePlace, share, DrawSize / 2 / content.Scale.X);

        /// <summary>
        /// Lets go of the stars that have not fallen yet, and they go back the way they came.
        /// </summary>
        public void StopWhirl() => stars.StopWhirl();

        protected override void Update()
        {
            base.Update();

            // As large as the rest of the menu, or larger where the picture would not reach the edges of the screen.
            var reach = Vector2.ComponentMin(middle, picture_size - middle);

            content.Scale = new Vector2(Math.Max(menu_scale, Math.Max(DrawWidth / 2 / reach.X, DrawHeight / 2 / reach.Y)));
        }

        private partial class Stars : Drawable
        {
            /// <summary>
            /// How many times as fast the stars are where a song is the most intense.
            /// </summary>
            private const double max_speed = 3;

            [Resolved]
            private IBindable<WorkingBeatmap> beatmap { get; set; } = null!;

            [Resolved]
            private IBeatSyncProvider beatSyncSource { get; set; } = null!;

            // The song that is playing, read once the menu is on screen.
            private WorkingBeatmap? song;
            private Task<SongEnergy?>? reading;

            private double speed = 1;

            private readonly MenuSkyStars stars;
            private readonly List<MenuSkyStars.Move> moves = new List<MenuSkyStars.Move>();

            private IShader shader = null!;
            private Texture texture = null!;

            private double time;

            // When it began, and when it was stopped if it was.
            private (double Start, double? Stop, Vector2 ScreenSpacePlace)? whirl;

            // How far the stars that are caught in it are behind the others on their ways.
            private double lag, lagAtStop;

            public Stars(MenuSkyStars stars)
            {
                this.stars = stars;
            }

            public void Whirl(Vector2 screenSpacePlace, float share, Vector2 view)
            {
                stars.Catch(time, share, view);
                whirl = (Time.Current, null, screenSpacePlace);
            }

            public void StopWhirl()
            {
                if (whirl is { Stop: null } running && Time.Current - running.Start < MenuSkyStars.Whirl.DURATION * 1000)
                {
                    whirl = running with { Stop = Time.Current };
                    lagAtStop = lag;
                }
            }

            [BackgroundDependencyLoader]
            private void load(IRenderer renderer, ShaderManager shaders)
            {
                texture = renderer.WhitePixel;
                shader = shaders.Load(VertexShaderDescriptor.TEXTURE_2, FragmentShaderDescriptor.TEXTURE);

                // The first time takes long.
                stars.GetMoves(0, 1, moves);
            }

            protected override void Update()
            {
                base.Update();

                followSong();

                time += Time.Elapsed / 1000 * speed;
                stars.GetMoves(time, 1 / Math.Max(0.1f, DrawInfo.Matrix.ExtractScale().X), moves, currentWhirl());
                Invalidate(Invalidation.DrawNode);
            }

            private MenuSkyStars.Whirl? currentWhirl()
            {
                if (whirl is not var (start, stop, screenSpacePlace))
                    return null;

                double passed = Math.Min(MenuSkyStars.Whirl.DURATION, ((stop ?? Time.Current) - start) / 1000);
                bool over = passed >= MenuSkyStars.Whirl.DURATION;

                if (stop != null)
                {
                    // From full speed ahead at that time back to the beginning, where it comes to rest.
                    double duration = Math.Max(0.5, passed);
                    double progress = Math.Min(1, (Time.Current - stop.Value) / 1000 / duration);
                    double left = 1 - progress;

                    passed = Math.Min(MenuSkyStars.Whirl.DURATION, left * left * (passed * (1 + 2 * progress) + duration * progress));
                    lag = lagAtStop * left * left * (1 + 2 * progress);
                    over = progress >= 1;
                }
                else
                {
                    // They soon stay where they are on their ways, so that none comes or goes where it takes them.
                    lag += Time.Elapsed / 1000 * speed * Math.Min(1, passed / 0.1);
                }

                var current = new MenuSkyStars.Whirl((float)passed, ToLocalSpace(screenSpacePlace), lag);

                // Its end is never left out, however long a frame takes, for all of the stars to have fallen.
                if (over)
                {
                    whirl = null;
                    lag = 0;
                }

                return current;
            }

            private void followSong()
            {
                if (song != beatmap.Value)
                {
                    song = beatmap.Value;
                    reading = null;
                }

                if (reading == null && song.TrackLoaded && song.Track.Length > 0)
                    reading = read(song);

                var energy = reading?.IsCompletedSuccessfully == true ? reading.GetResultSafely() : null;
                double intensity = beatSyncSource.Clock.IsRunning ? energy?.IntensityAt(beatSyncSource.Clock.CurrentTime) ?? 0 : 0;

                speed = Interpolation.DampContinuously(speed, 1 + (max_speed - 1) * intensity, 200, Time.Elapsed);
            }

            private static async Task<SongEnergy?> read(WorkingBeatmap song)
            {
                try
                {
                    double length = song.Track.Length;
                    var waveform = song.Waveform;

                    return waveform == null ? null : new SongEnergy(await waveform.GetPointsAsync().ConfigureAwait(false), length);
                }
                catch (Exception e)
                {
                    Logger.Log($@"The main menu could not read its song: {e.Message}");
                    return null;
                }
            }

            // The stars are all around it, so it is never off the screen.
            protected override bool ComputeIsMaskedAway(RectangleF maskingBounds) => false;

            protected override DrawNode CreateDrawNode() => new StarsDrawNode(this);

            private class StarsDrawNode : DrawNode
            {
                private static readonly Color4 light = Color4Extensions.FromHex("CED5D6");
                private static readonly Color4 dim = Color4Extensions.FromHex("777C7F");

                protected new Stars Source => (Stars)base.Source;

                private readonly List<MenuSkyStars.Move> moves = new List<MenuSkyStars.Move>();

                private IShader shader = null!;
                private Texture texture = null!;
                private double time;

                // Of the star that is being drawn.
                private TexturedVertex2D[] vertices = Array.Empty<TexturedVertex2D>();
                private IVertexBatch<TexturedVertex2D>? vertexBatch;

                public StarsDrawNode(Stars source)
                    : base(source)
                {
                }

                public override void ApplyState()
                {
                    base.ApplyState();

                    shader = Source.shader;
                    texture = Source.texture;
                    time = Source.time % MenuSkyStars.LOOP;
                    moves.Clear();
                    moves.AddRange(Source.moves);
                }

                protected override void Draw(IRenderer renderer)
                {
                    base.Draw(renderer);

                    if (moves.Count == 0 || !renderer.BindTexture(texture))
                        return;

                    vertexBatch ??= renderer.CreateQuadBatch<TexturedVertex2D>(1024, 8);

                    var area = texture.GetTextureRect();
                    var textureRect = new Vector4(area.Left, area.Top, area.Right, area.Bottom);
                    var matrix = DrawInfo.Matrix;
                    Color4 lightColour = colourOf(light), dimColour = colourOf(dim);

                    shader.Bind();

                    foreach (var move in moves)
                    {
                        var points = move.Points;
                        float progress = (float)((time - move.From) / (move.To - move.From));

                        if (vertices.Length < points.Length)
                            vertices = new TexturedVertex2D[points.Length];

                        for (int i = 0; i < points.Length; i++)
                        {
                            ref readonly var point = ref points[i];

                            var colour = move.Dim ? dimColour : lightColour;
                            colour.A *= point.OpacityFrom + (point.OpacityTo - point.OpacityFrom) * progress;

                            vertices[i] = new TexturedVertex2D(renderer)
                            {
                                Position = Vector2Extensions.Transform(point.From + (point.To - point.From) * progress, matrix),
                                Colour = colour,
                                TexturePosition = area.Centre,
                                TextureRect = textureRect,
                            };
                        }

                        foreach (int point in move.Quads)
                            vertexBatch.Add(vertices[point]);
                    }

                    shader.Unbind();
                }

                private Color4 colourOf(Color4 colour)
                {
                    var result = DrawColourInfo.Colour;
                    result.ApplyChild(colour);
                    return result.TopLeft.SRGB;
                }

                protected override void Dispose(bool isDisposing)
                {
                    base.Dispose(isDisposing);
                    vertexBatch?.Dispose();
                }
            }
        }
    }
}
