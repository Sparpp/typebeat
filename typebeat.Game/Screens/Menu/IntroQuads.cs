// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Rendering.Vertices;
using osu.Framework.Graphics.Shaders;
using osu.Framework.Graphics.Textures;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// A shape made of flat quads from black to white, each drawn over the ones before it: how the intro draws its keyboard and
    /// the <see cref="IntroLines"/> behind it.
    /// </summary>
    public abstract partial class IntroQuads : Drawable
    {
        /// <summary>
        /// One quad: its corners in this drawable's space, in order around it, and its tone from 0 (black) to 1 (white).
        /// </summary>
        protected readonly record struct FlatQuad(Vector2 A, Vector2 B, Vector2 C, Vector2 D, float Tone);

        /// <summary>
        /// What is drawn, in order. After changing it, invalidate <see cref="Invalidation.DrawNode"/>.
        /// </summary>
        protected readonly List<FlatQuad> Quads = new List<FlatQuad>();

        private IShader shader = null!;
        private Texture texture = null!;

        [BackgroundDependencyLoader]
        private void load(IRenderer renderer, ShaderManager shaders)
        {
            texture = renderer.WhitePixel;
            shader = shaders.Load(VertexShaderDescriptor.TEXTURE_2, FragmentShaderDescriptor.TEXTURE);
        }

        /// <summary>
        /// A white line from <paramref name="from"/> to <paramref name="to"/> as a quad, with square ends so corners meet.
        /// </summary>
        protected void AddLine(Vector2 from, Vector2 to, float width)
        {
            var along = to - from;

            if (along.LengthSquared < 1e-6f)
                return;

            along = along.Normalized() * (width / 2);
            var across = new Vector2(-along.Y, along.X);

            Quads.Add(new FlatQuad(from - along + across, to + along + across, to + along - across, from - along - across, 1));
        }

        protected override DrawNode CreateDrawNode() => new QuadsDrawNode(this);

        private class QuadsDrawNode : DrawNode
        {
            protected new IntroQuads Source => (IntroQuads)base.Source;

            private readonly List<FlatQuad> quads = new List<FlatQuad>();

            private IShader shader = null!;
            private Texture texture = null!;
            private IVertexBatch<TexturedVertex2D>? vertexBatch;

            public QuadsDrawNode(IntroQuads source)
                : base(source)
            {
            }

            public override void ApplyState()
            {
                base.ApplyState();

                shader = Source.shader;
                texture = Source.texture;
                quads.Clear();
                quads.AddRange(Source.Quads);
            }

            protected override void Draw(IRenderer renderer)
            {
                base.Draw(renderer);

                if (quads.Count == 0)
                    return;

                vertexBatch ??= renderer.CreateQuadBatch<TexturedVertex2D>(256, 2);

                shader.Bind();

                foreach (var flat in quads)
                {
                    ColourInfo colour = DrawColourInfo.Colour;
                    colour.ApplyChild(new Color4(flat.Tone, flat.Tone, flat.Tone, 1));

                    // The corners run A, B, C, D around it; a quad's run top left, top right, bottom right, bottom left.
                    var quad = new Quad(
                        Vector2Extensions.Transform(flat.A, DrawInfo.Matrix),
                        Vector2Extensions.Transform(flat.B, DrawInfo.Matrix),
                        Vector2Extensions.Transform(flat.D, DrawInfo.Matrix),
                        Vector2Extensions.Transform(flat.C, DrawInfo.Matrix));

                    renderer.DrawQuad(texture, quad, colour, null, vertexBatch.AddAction);
                }

                shader.Unbind();
            }

            protected override void Dispose(bool isDisposing)
            {
                base.Dispose(isDisposing);
                vertexBatch?.Dispose();
            }
        }
    }
}
