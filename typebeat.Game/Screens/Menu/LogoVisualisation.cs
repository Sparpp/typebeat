// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Rendering.Vertices;
using osu.Framework.Graphics.Shaders;
using osu.Framework.Graphics.Textures;
using typebeat.Game.Beatmaps;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// A visualiser that reacts to music coming from beatmaps.
    /// </summary>
    public partial class LogoVisualisation : Drawable
    {
        /// <summary>
        /// The number of bars to jump each update iteration.
        /// </summary>
        private const int index_change = 5;

        /// <summary>
        /// The maximum length of each bar in the visualiser.
        /// </summary>
        private const float bar_length = 600;

        /// <summary>
        /// How much of <see cref="bar_length"/> a full-scale amplitude reaches.
        /// </summary>
        private const float amplitude_scale = 0.5f;

        /// <summary>
        /// The number of bars in one rotation of the visualiser.
        /// </summary>
        protected const int BARS_PER_VISUALISER = 200;

        /// <summary>
        /// How many times we should stretch around the circumference (overlapping overselves).
        /// </summary>
        protected const float VISUALISER_ROUNDS = 5;

        /// <summary>
        /// How much should each bar go down each millisecond (based on a full bar).
        /// </summary>
        private const float decay_per_millisecond = 0.0024f;

        /// <summary>
        /// Number of milliseconds between each amplitude update.
        /// </summary>
        private const float time_between_updates = 50;

        /// <summary>
        /// The minimum amplitude to show a bar.
        /// </summary>
        private const float amplitude_dead_zone = 1f / bar_length;

        private int indexOffset;

        /// <summary>
        /// The relative movement of bars based on input amplification. Defaults to 1.
        /// </summary>
        public float Magnitude { get; set; } = 1;

        private readonly float[] frequencyAmplitudes = new float[256];

        private IShader shader = null!;
        private Texture texture = null!;

        public LogoVisualisation()
        {
            Blending = BlendingParameters.Additive;
        }

        private readonly List<IHasAmplitudes> amplitudeSources = new List<IHasAmplitudes>();

        public void AddAmplitudeSource(IHasAmplitudes amplitudeSource)
        {
            amplitudeSources.Add(amplitudeSource);
        }

        [BackgroundDependencyLoader]
        private void load(IRenderer renderer, ShaderManager shaders)
        {
            texture = renderer.WhitePixel;
            shader = shaders.Load(VertexShaderDescriptor.TEXTURE_2, FragmentShaderDescriptor.TEXTURE);
        }

        private readonly float[] temporalAmplitudes = new float[ChannelAmplitudes.AMPLITUDES_SIZE];

        [Resolved]
        private IBeatSyncProvider beatSyncProvider { get; set; } = null!;

        private void updateAmplitudes()
        {
            for (int i = 0; i < temporalAmplitudes.Length; i++)
                temporalAmplitudes[i] = 0;

            addAmplitudesFromSource(beatSyncProvider);

            foreach (var source in amplitudeSources)
                addAmplitudesFromSource(source);

            for (int i = 0; i < BARS_PER_VISUALISER; i++)
            {
                float targetAmplitude = temporalAmplitudes[(i + indexOffset) % BARS_PER_VISUALISER] * amplitude_scale;

                if (targetAmplitude > frequencyAmplitudes[i])
                    frequencyAmplitudes[i] = targetAmplitude;
            }

            indexOffset = (indexOffset + index_change) % BARS_PER_VISUALISER;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            var delayed = Scheduler.AddDelayed(updateAmplitudes, time_between_updates, true);
            delayed.PerformRepeatCatchUpExecutions = false;
        }

        protected override void Update()
        {
            base.Update();

            float decayFactor = (float)Time.Elapsed * decay_per_millisecond;

            for (int i = 0; i < BARS_PER_VISUALISER; i++)
            {
                //3% of extra bar length to make it a little faster when bar is almost at it's minimum
                frequencyAmplitudes[i] -= decayFactor * (frequencyAmplitudes[i] + 0.03f);
                if (frequencyAmplitudes[i] < 0)
                    frequencyAmplitudes[i] = 0;
            }

            Invalidate(Invalidation.DrawNode);
        }

        protected override DrawNode CreateDrawNode() => new VisualisationDrawNode(this);

        private void addAmplitudesFromSource(IHasAmplitudes source)
        {
            ArgumentNullException.ThrowIfNull(source);

            var amplitudes = source.CurrentAmplitudes.FrequencyAmplitudes.Span;

            for (int i = 0; i < amplitudes.Length; i++)
            {
                if (i < temporalAmplitudes.Length)
                    temporalAmplitudes[i] += amplitudes[i];
            }
        }

        protected class VisualisationDrawNode : DrawNode
        {
            protected new LogoVisualisation Source => (LogoVisualisation)base.Source;

            private IShader shader = null!;
            private Texture texture = null!;

            protected Vector2 Size { get; private set; }

            private readonly float[] audioData = new float[256];

            private IVertexBatch<TexturedVertex2D>? vertexBatch;

            public VisualisationDrawNode(LogoVisualisation source)
                : base(source)
            {
            }

            public override void ApplyState()
            {
                base.ApplyState();

                shader = Source.shader;
                texture = Source.texture;
                Size = Source.DrawSize;

                Source.frequencyAmplitudes.AsSpan().CopyTo(audioData);
            }

            protected override void Draw(IRenderer renderer)
            {
                base.Draw(renderer);

                vertexBatch ??= renderer.CreateQuadBatch<TexturedVertex2D>(100, 20);

                shader.Bind();

                Vector2 inflation = DrawInfo.MatrixInverse.ExtractScale().Xy;

                ColourInfo colourInfo = DrawColourInfo.Colour;
                colourInfo.ApplyChild(Color4.White.Opacity(BarOpacity));

                for (int j = 0; j < VISUALISER_ROUNDS; j++)
                {
                    for (int i = 0; i < BarsPerRound; i++)
                    {
                        float amplitude = audioData[i % BARS_PER_VISUALISER];

                        if (amplitude < amplitude_dead_zone)
                            continue;

                        var bar = GetBar(i, j, amplitude, out var barSize);

                        renderer.DrawQuad(
                            texture,
                            new Quad(
                                Vector2Extensions.Transform(bar.TopLeft, DrawInfo.Matrix),
                                Vector2Extensions.Transform(bar.TopRight, DrawInfo.Matrix),
                                Vector2Extensions.Transform(bar.BottomLeft, DrawInfo.Matrix),
                                Vector2Extensions.Transform(bar.BottomRight, DrawInfo.Matrix)
                            ),
                            colourInfo,
                            null,
                            vertexBatch.AddAction,
                            // barSize by itself will make it smooth more in the X axis than in the Y axis, this reverts that.
                            Vector2.Divide(inflation, barSize.Yx));
                    }
                }

                shader.Unbind();
            }

            /// <summary>
            /// The number of bars drawn for one rotation. Past <see cref="BARS_PER_VISUALISER"/> they start over.
            /// </summary>
            protected virtual int BarsPerRound => BARS_PER_VISUALISER;

            /// <summary>
            /// The opacity of a bar. The rounds are drawn over each other and add up, so it is brighter where more of them reach.
            /// </summary>
            protected virtual float BarOpacity => 0.2f;

            /// <summary>
            /// Where a bar is, in the space of the visualiser. The left side of the quad is where it starts and the right side its end.
            /// </summary>
            /// <param name="index">Which one of its round it is.</param>
            /// <param name="round">The round it is in.</param>
            /// <param name="amplitude">How loud it is.</param>
            /// <param name="barSize">The width and length of the bar.</param>
            protected virtual Quad GetBar(int index, int round, float amplitude, out Vector2 barSize)
            {
                // Assuming the logo is a circle, we don't need a second dimension.
                float size = Size.X;

                float rotation = float.DegreesToRadians(index / (float)BARS_PER_VISUALISER * 360 + round * 360 / VISUALISER_ROUNDS);
                float rotationCos = MathF.Cos(rotation);
                float rotationSin = MathF.Sin(rotation);
                // taking the cos and sin to the 0..1 range
                var barPosition = new Vector2(rotationCos / 2 + 0.5f, rotationSin / 2 + 0.5f) * size;

                barSize = new Vector2(size * MathF.Sqrt(2 * (1 - MathF.Cos(float.DegreesToRadians(360f / BARS_PER_VISUALISER)))) / 2f, bar_length * amplitude);
                // The distance between the position and the sides of the bar.
                var bottomOffset = new Vector2(-rotationSin * barSize.X / 2, rotationCos * barSize.X / 2);
                // The distance between the bottom side of the bar and the top side.
                var amplitudeOffset = new Vector2(rotationCos * barSize.Y, rotationSin * barSize.Y);

                return new Quad(
                    barPosition - bottomOffset,
                    barPosition - bottomOffset + amplitudeOffset,
                    barPosition + bottomOffset,
                    barPosition + bottomOffset + amplitudeOffset
                );
            }

            protected override void Dispose(bool isDisposing)
            {
                base.Dispose(isDisposing);

                vertexBatch?.Dispose();
            }
        }
    }
}
