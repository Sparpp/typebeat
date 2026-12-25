// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.IO.Stores;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// A read-only text label that renders FREESTYLE markers the way gameplay does: shimmering
    /// through <see cref="FreestyleGlyphs"/> in <see cref="FreestyleColour"/> (the map's own pick, backlog
    /// 384, or <see cref="TypeBeatStyle.FreestyleChar"/>), with the rest of the string in the label's
    /// own colour. Used by the editor so a mapper sees exactly
    /// what they authored ("this slot is free") without launching a test play.
    ///
    /// <para>The text is split into runs: each maximal non-marker run is one sprite, each marker is
    /// its own sprite (so it can carry the freestyle colour and be re-lettered independently). Its
    /// glyphs come from <see cref="FreestylePool"/>, all of one advance in the label's font, which is
    /// what keeps the substitution from moving anything.</para>
    ///
    /// <para>Takes stored text, not box text: it draws an escaped mark as its escape, whose '&amp;' would otherwise read as a marker.</para>
    /// </summary>
    public partial class FreestyleTextFlow : FillFlowContainer
    {
        private readonly float fontSize;
        private readonly Color4 textColour;

        /// <summary>Marker sprites paired with their index in <see cref="Text"/> (the index
        /// decorrelates neighbouring markers' shimmer).</summary>
        private readonly List<(int Index, OsuSpriteText Sprite)> markers = new List<(int, OsuSpriteText)>();

        private readonly FreestylePool pool = new FreestylePool();

        [Resolved(CanBeNull = true)]
        private FontStore? fontStore { get; set; }

        private string text = string.Empty;
        private string? fontFamily;
        private Color4 freestyleColour = TypeBeatStyle.FreestyleChar;

        /// <summary>
        /// The colour the markers wear, <see cref="TypeBeatStyle.FreestyleChar"/> until set. Setting it
        /// recolours the markers already shown, so the editor can follow the map's pick live.
        /// </summary>
        public Color4 FreestyleColour
        {
            get => freestyleColour;
            set
            {
                if (freestyleColour == value)
                    return;

                freestyleColour = value;

                foreach ((_, var glyphSprite) in markers)
                    glyphSprite.Colour = value;
            }
        }
        private int shimmerTick = int.MinValue;

        public FreestyleTextFlow(float fontSize, Color4 textColour)
        {
            this.fontSize = fontSize;
            this.textColour = textColour;

            AutoSizeAxes = Axes.Both;
            Direction = FillDirection.Horizontal;
        }

        /// <summary>Optional lyric family used for the preview; null preserves the fixed-width UI font.</summary>
        public string? FontFamily
        {
            get => fontFamily;
            set
            {
                if (string.Equals(fontFamily, value, System.StringComparison.Ordinal))
                    return;

                fontFamily = value;
                rebuild();
            }
        }

        public string Text
        {
            get => text;
            set
            {
                string incoming = value ?? string.Empty;

                if (incoming == text)
                    return;

                text = incoming;
                rebuild();
            }
        }

        private void rebuild()
        {
            Clear();
            markers.Clear();

            int runStart = 0;

            for (int i = 0; i <= text.Length; i++)
            {
                bool marker = i < text.Length && Typeability.IsFreestyle(text[i]);

                if (i < text.Length && !marker)
                    continue;

                if (i > runStart)
                    Add(sprite(LyricEscapes.Escape(text.Substring(runStart, i - runStart)), textColour));

                if (marker)
                {
                    var glyph = sprite(FreestyleGlyphs.Glyph(pool.For(fontStore, fontFamily), shimmerTick, i).ToString(), freestyleColour);
                    markers.Add((i, glyph));
                    Add(glyph);
                }

                runStart = i + 1;
            }
        }

        private OsuSpriteText sprite(string content, Color4 colour) => new OsuSpriteText
        {
            Anchor = Anchor.CentreLeft,
            Origin = Anchor.CentreLeft,
            Font = string.IsNullOrEmpty(fontFamily) ? TypeBeatStyle.Mono(fontSize) : TypeBeatStyle.Lyric(fontSize, fontFamily),
            Colour = colour,
            Text = content,
        };

        protected override void Update()
        {
            base.Update();

            if (markers.Count == 0)
                return;

            int tick = FreestyleGlyphs.TickFor(Time.Current);

            if (tick == shimmerTick)
                return;

            shimmerTick = tick;

            foreach ((int index, var glyphSprite) in markers)
                glyphSprite.Text = FreestyleGlyphs.Glyph(pool.For(fontStore, fontFamily), tick, index).ToString();
        }
    }
}
