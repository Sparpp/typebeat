// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Extensions.ObjectExtensions;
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
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using RectangleF = osu.Framework.Graphics.Primitives.RectangleF;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The night sky behind the main menu. Its stars go round the lyrics in the middle, and space is bent there.
    /// They go faster the more intense the music is, and an aura flashes around them on its hardest hits.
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
            /// How opaque the auras are on a hit, and the time in which half of that is gone, in milliseconds.
            /// </summary>
            private const float aura_opacity = 0.25f;

            private const double aura_half_time = 130;

            /// <summary>
            /// How far an aura reaches out of its star.
            /// </summary>
            private const float aura_reach = 14;

            [Resolved]
            private IBindable<WorkingBeatmap> beatmap { get; set; } = null!;

            [Resolved]
            private IBeatSyncProvider beatSyncSource { get; set; } = null!;

            // The song that is playing, read once the menu is on screen.
            private WorkingBeatmap? song;
            private Task<SongEnergy?>? reading;

            private double lastSongTime;
            private double speed = 1;
            private double aura;

            private readonly MenuSkyStars stars;
            private readonly List<MenuSkyStars.Move> moves = new List<MenuSkyStars.Move>();

            private IShader shader = null!;
            private Texture texture = null!;
            private Texture auraTexture = null!;

            private double time;

            public Stars(MenuSkyStars stars)
            {
                this.stars = stars;
            }

            [BackgroundDependencyLoader]
            private void load(IRenderer renderer, ShaderManager shaders)
            {
                texture = renderer.WhitePixel;
                auraTexture = createAuraTexture(renderer);
                shader = shaders.Load(VertexShaderDescriptor.TEXTURE_2, FragmentShaderDescriptor.TEXTURE);

                // The first time takes long.
                stars.GetMoves(0, 1, moves);
            }

            /// <summary>
            /// A white disc that fades out to its edge.
            /// </summary>
            private static Texture createAuraTexture(IRenderer renderer)
            {
                const int size = 64;

                var image = new Image<Rgba32>(size, size);

                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float distance = (new Vector2(x + 0.5f, y + 0.5f) * 2 / size - Vector2.One).LengthSquared;
                        float opacity = Math.Max(0, 1 - distance);

                        image[x, y] = new Rgba32(1, 1, 1, opacity * opacity);
                    }
                }

                var texture = renderer.CreateTexture(size, size);
                texture.SetData(new TextureUpload(image));
                return texture;
            }

            protected override void Update()
            {
                base.Update();

                followSong();

                time = (time + Time.Elapsed / 1000 * speed) % MenuSkyStars.LOOP;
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
                bool playing = beatSyncSource.Clock.IsRunning && energy != null;

                speed = Interpolation.DampContinuously(speed, 1 + (playing ? (max_speed - 1) * energy!.IntensityAt(now) : 0), 200, Time.Elapsed);
                aura = Interpolation.DampContinuously(aura, 0, aura_half_time, Time.Elapsed);

                // Further than this it was not played but skipped.
                if (playing && now < lastSongTime + 200 && energy!.Hits.Any(h => h.Time > lastSongTime && h.Time <= now))
                    aura = 1;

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

            protected override void Dispose(bool isDisposing)
            {
                base.Dispose(isDisposing);

                if (auraTexture.IsNotNull())
                    auraTexture.Dispose();
            }

            private class StarsDrawNode : DrawNode
            {
                private static readonly Color4 light = Color4Extensions.FromHex("CED5D6");
                private static readonly Color4 dim = Color4Extensions.FromHex("777C7F");

                protected new Stars Source => (Stars)base.Source;

                private readonly List<MenuSkyStars.Move> moves = new List<MenuSkyStars.Move>();

                private IShader shader = null!;
                private Texture texture = null!;
                private Texture auraTexture = null!;
                private double time;
                private float aura;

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
                    auraTexture = Source.auraTexture;
                    time = Source.time;
                    aura = (float)Source.aura * aura_opacity;
                    moves.Clear();
                    moves.AddRange(Source.moves);
                }

                protected override void Draw(IRenderer renderer)
                {
                    base.Draw(renderer);

                    if (moves.Count == 0)
                        return;

                    vertexBatch ??= renderer.CreateQuadBatch<TexturedVertex2D>(1024, 8);

                    // Less than this can't be seen.
                    if (aura > 1 / 255f)
                        drawAuras(renderer);

                    if (!renderer.BindTexture(texture))
                        return;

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

                /// <summary>
                /// Each is an ellipse along its star, which can be a streak.
                /// </summary>
                private void drawAuras(IRenderer renderer)
                {
                    if (!renderer.BindTexture(auraTexture))
                        return;

                    var area = auraTexture.GetTextureRect();
                    var textureRect = new Vector4(area.Left, area.Top, area.Right, area.Bottom);
                    var matrix = DrawInfo.Matrix;

                    shader.Bind();

                    foreach (var move in moves)
                    {
                        float progress = (float)((time - move.From) / (move.To - move.From));

                        // The outline is every other point.
                        int count = move.Points.Length / 2;
                        var middle = Vector2.Zero;

                        for (int i = 0; i < count; i++)
                            middle += place(i) / count;

                        // Along the way it is the longest.
                        float xx = 0, xy = 0, yy = 0;

                        for (int i = 0; i < count; i++)
                        {
                            var from = place(i) - middle;
                            xx += from.X * from.X;
                            xy += from.X * from.Y;
                            yy += from.Y * from.Y;
                        }

                        float angle = MathF.Atan2(2 * xy, xx - yy) / 2;
                        var along = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                        var across = along.PerpendicularLeft;
                        float length = 0, width = 0;

                        for (int i = 0; i < count; i++)
                        {
                            length = Math.Max(length, Math.Abs(Vector2.Dot(place(i) - middle, along)));
                            width = Math.Max(width, Math.Abs(Vector2.Dot(place(i) - middle, across)));
                        }

                        // More than the star itself, as the disc is hardly visible at its edge.
                        along *= length * 1.3f + aura_reach;
                        across *= width * 1.3f + aura_reach;

                        var colour = colourOf(Color4.White.Opacity(move.Dim ? aura / 2 : aura));

                        add(-along - across, area.TopLeft);
                        add(along - across, area.TopRight);
                        add(along + across, area.BottomRight);
                        add(across - along, area.BottomLeft);

                        Vector2 place(int i)
                        {
                            ref readonly var point = ref move.Points[i * 2];
                            return point.From + (point.To - point.From) * progress;
                        }

                        void add(Vector2 corner, Vector2 texturePosition) => vertexBatch!.Add(new TexturedVertex2D(renderer)
                        {
                            Position = Vector2Extensions.Transform(middle + corner, matrix),
                            Colour = colour,
                            TexturePosition = texturePosition,
                            TextureRect = textureRect,
                        });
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
