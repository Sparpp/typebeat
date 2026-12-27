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
    /// They go faster the more intense the music is, and jump ahead on its hardest hits.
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
                    new Stars(new MenuSkyStars(reader)) { Position = middle },
                }
            };
        }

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

            /// <summary>
            /// How many seconds a hit takes the stars ahead, for the weakest and the strongest ones.
            /// </summary>
            private const double min_jump = 1, max_jump = 2;

            /// <summary>
            /// The time in which half of a jump is done, in milliseconds.
            /// </summary>
            private const double jump_half_time = 80;

            [Resolved]
            private IBindable<WorkingBeatmap> beatmap { get; set; } = null!;

            [Resolved]
            private IBeatSyncProvider beatSyncSource { get; set; } = null!;

            // The song that is playing, read once the menu is on screen.
            private WorkingBeatmap? song;
            private Task<SongEnergy?>? reading;

            private double lastSongTime;
            private double speed = 1;
            private double jump;

            private readonly MenuSkyStars stars;
            private readonly List<MenuSkyStars.Move> moves = new List<MenuSkyStars.Move>();

            private IShader shader = null!;
            private Texture texture = null!;

            private double time;

            public Stars(MenuSkyStars stars)
            {
                this.stars = stars;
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

                double jumpLeft = Interpolation.DampContinuously(jump, 0, jump_half_time, Time.Elapsed);

                time = (time + Time.Elapsed / 1000 * speed + jump - jumpLeft) % MenuSkyStars.LOOP;
                jump = jumpLeft;

                stars.GetMoves(time, 1 / Math.Max(0.1f, DrawInfo.Matrix.ExtractScale().X), moves);
                Invalidate(Invalidation.DrawNode);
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
                double now = beatSyncSource.Clock.CurrentTime;
                bool playing = beatSyncSource.Clock.IsRunning;

                speed = Interpolation.DampContinuously(speed, 1 + (max_speed - 1) * (playing ? energy?.IntensityAt(now) ?? 0 : 0), 200, Time.Elapsed);

                // Further than this it was not played but skipped.
                if (playing && energy != null && now > lastSongTime && now < lastSongTime + 200)
                {
                    foreach (var hit in energy.Hits)
                    {
                        if (hit.Time > lastSongTime && hit.Time <= now)
                            jump += Math.Min(max_jump, min_jump * hit.Strength);
                    }
                }

                lastSongTime = now;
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
                    time = Source.time;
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
