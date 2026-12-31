// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Extensions;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Framework.Text;

namespace typebeat.Game.Graphics
{
    public static class OsuIcon
    {
        public const string FONT_NAME = @"Icons";

        public static IconUsage Logo => get(OsuIconMapping.Logo);
        public static IconUsage LeftCircle => get(OsuIconMapping.LeftCircle);

        public static IconUsage Audio => get(OsuIconMapping.Audio);
        public static IconUsage Beatmap => get(OsuIconMapping.Beatmap);
        public static IconUsage Chat => get(OsuIconMapping.Chat);
        public static IconUsage Clock => get(OsuIconMapping.Clock);
        public static IconUsage CrossCircle => get(OsuIconMapping.CrossCircle);
        public static IconUsage Discord => get(OsuIconMapping.Discord);
        public static IconUsage GameplayC => get(OsuIconMapping.GameplayC);
        public static IconUsage Global => get(OsuIconMapping.Global);
        public static IconUsage GraduationCap => get(OsuIconMapping.GraduationCap);
        public static IconUsage Graphics => get(OsuIconMapping.Graphics);
        public static IconUsage Home => get(OsuIconMapping.Home);
        public static IconUsage Import => get(OsuIconMapping.Import);
        public static IconUsage Input => get(OsuIconMapping.Input);
        public static IconUsage Maintenance => get(OsuIconMapping.Maintenance);
        public static IconUsage Music => get(OsuIconMapping.Music);
        public static IconUsage Notification => get(OsuIconMapping.Notification);
        public static IconUsage Online => get(OsuIconMapping.Online);
        public static IconUsage Play => get(OsuIconMapping.Play);
        public static IconUsage PlaySquare => get(OsuIconMapping.PlaySquare);
        public static IconUsage Player => get(OsuIconMapping.Player);
        public static IconUsage PrevCircle => get(OsuIconMapping.PrevCircle);
        public static IconUsage Settings => get(OsuIconMapping.Settings);
        public static IconUsage SkinB => get(OsuIconMapping.SkinB);
        public static IconUsage UserInterface => get(OsuIconMapping.UserInterface);
        public static IconUsage EditorSelect => get(OsuIconMapping.EditorSelect);

        // mod icons

        /*
         can be regenerated semi-automatically using osu-web's mod database via

         $ jq -r '.[].Mods[].Name' mods.json | sort | uniq | \
           sed 's/ //g' | \
           awk '{print "public static IconUsage Mod" $0 " => get(OsuIconMapping.Mod" $0 ");"}' | pbcopy
         */

        public static IconUsage ModAdaptiveSpeed => get(OsuIconMapping.ModAdaptiveSpeed);
        public static IconUsage ModAutopilot => get(OsuIconMapping.ModAutopilot);
        public static IconUsage ModAutoplay => get(OsuIconMapping.ModAutoplay);
        public static IconUsage ModClassic => get(OsuIconMapping.ModClassic);
        public static IconUsage ModDaycore => get(OsuIconMapping.ModDaycore);
        public static IconUsage ModDoubleTime => get(OsuIconMapping.ModDoubleTime);
        public static IconUsage ModDyslexia => get(OsuIconMapping.ModDyslexia);
        public static IconUsage ModEasy => get(OsuIconMapping.ModEasy);
        public static IconUsage ModFlashlight => get(OsuIconMapping.ModFlashlight);
        public static IconUsage ModFletcher => get(OsuIconMapping.ModFletcher);
        public static IconUsage ModGatekeeper => get(OsuIconMapping.ModGatekeeper);
        public static IconUsage ModHalfTime => get(OsuIconMapping.ModHalfTime);
        public static IconUsage ModHardRock => get(OsuIconMapping.ModHardRock);
        public static IconUsage ModLiterate => get(OsuIconMapping.ModLiterate);
        public static IconUsage ModMuted => get(OsuIconMapping.ModMuted);
        public static IconUsage ModNightcore => get(OsuIconMapping.ModNightcore);
        public static IconUsage ModNoFail => get(OsuIconMapping.ModNoFail);
        public static IconUsage ModPolyglot => get(OsuIconMapping.ModPolyglot);
        public static IconUsage ModRecite => get(OsuIconMapping.ModRecite);
        public static IconUsage ModRelax => get(OsuIconMapping.ModRelax);
        public static IconUsage ModShorthand => get(OsuIconMapping.ModShorthand);
        public static IconUsage ModSpaceless => get(OsuIconMapping.ModSpaceless);
        public static IconUsage ModSuddenDeath => get(OsuIconMapping.ModSuddenDeath);
        public static IconUsage ModWindDown => get(OsuIconMapping.ModWindDown);
        public static IconUsage ModWindUp => get(OsuIconMapping.ModWindUp);

        private static IconUsage get(OsuIconMapping glyph) => new IconUsage((char)glyph, FONT_NAME);

        private enum OsuIconMapping
        {
            [Description(@"Logo")]
            Logo,

            [Description(@"LeftCircle")]
            LeftCircle,

            [Description(@"audio")]
            Audio,

            [Description(@"beatmap")]
            Beatmap,

            [Description(@"chat")]
            Chat,

            [Description(@"clock")]
            Clock,

            [Description(@"cross-circle")]
            CrossCircle,

            [Description(@"discord")]
            Discord,

            [Description(@"gameplay-c")]
            GameplayC,

            [Description(@"global")]
            Global,

            [Description(@"graduation-cap")]
            GraduationCap,

            [Description(@"graphics")]
            Graphics,

            [Description(@"home")]
            Home,

            [Description(@"import")]
            Import,

            [Description(@"input")]
            Input,

            [Description(@"maintenance")]
            Maintenance,

            [Description(@"music")]
            Music,

            [Description(@"notification")]
            Notification,

            [Description(@"online")]
            Online,

            [Description(@"play")]
            Play,

            [Description(@"play-square")]
            PlaySquare,

            [Description(@"player")]
            Player,

            [Description(@"prev-circle")]
            PrevCircle,

            [Description(@"settings")]
            Settings,

            [Description(@"skin-b")]
            SkinB,

            [Description(@"user-interface")]
            UserInterface,

            [Description(@"Editor/select")]
            EditorSelect = 1000,

            // mod icons

            /*
             rest can be regenerated semi-automatically using osu-web's mod database via
             $ jq -r '.[].Mods[].Name' mods.json | sort | uniq | \
               awk '{kebab = $0; gsub(" ", "-", kebab); pascal = $0; gsub(" ", "", pascal); print "[Description(@\"Mods/mod-" tolower(kebab) "\")]\nMod" pascal ",\n" }' | pbcopy
             */

            [Description(@"Mods/mod-adaptive-speed")]
            ModAdaptiveSpeed,

            [Description(@"Mods/mod-autopilot")]
            ModAutopilot,

            [Description(@"Mods/mod-autoplay")]
            ModAutoplay,

            [Description(@"Mods/mod-classic")]
            ModClassic,

            [Description(@"Mods/mod-daycore")]
            ModDaycore,

            [Description(@"Mods/mod-double-time")]
            ModDoubleTime,

            [Description(@"Mods/mod-dyslexia")]
            ModDyslexia,

            [Description(@"Mods/mod-easy")]
            ModEasy,

            [Description(@"Mods/mod-flashlight")]
            ModFlashlight,

            [Description(@"Mods/mod-fletcher")]
            ModFletcher,

            [Description(@"Mods/mod-gatekeeper")]
            ModGatekeeper,

            [Description(@"Mods/mod-half-time")]
            ModHalfTime,

            [Description(@"Mods/mod-hard-rock")]
            ModHardRock,

            [Description(@"Mods/mod-literate")]
            ModLiterate,

            [Description(@"Mods/mod-muted")]
            ModMuted,

            [Description(@"Mods/mod-nightcore")]
            ModNightcore,

            [Description(@"Mods/mod-no-fail")]
            ModNoFail,

            [Description(@"Mods/mod-polyglot")]
            ModPolyglot,

            [Description(@"Mods/mod-recite")]
            ModRecite,

            [Description(@"Mods/mod-relax")]
            ModRelax,

            [Description(@"Mods/mod-shorthand")]
            ModShorthand,

            [Description(@"Mods/mod-spaceless")]
            ModSpaceless,

            [Description(@"Mods/mod-sudden-death")]
            ModSuddenDeath,

            [Description(@"Mods/mod-wind-down")]
            ModWindDown,

            [Description(@"Mods/mod-wind-up")]
            ModWindUp,
        }

        public class OsuIconStore : ITextureStore, ITexturedGlyphLookupStore
        {
            private readonly TextureStore textures;

            public OsuIconStore(TextureStore textures)
            {
                this.textures = textures;
            }

            public ITexturedCharacterGlyph? Get(string? fontName, char character)
            {
                if (fontName == FONT_NAME)
                    return new Glyph(textures.Get($@"{fontName}/{((OsuIconMapping)character).GetDescription()}"));

                return null;
            }

            public Task<ITexturedCharacterGlyph?> GetAsync(string fontName, char character) => Task.Run(() => Get(fontName, character));

            public Texture? Get(string name, WrapMode wrapModeS, WrapMode wrapModeT) => null;

            public Texture Get(string name) => throw new NotImplementedException();

            public Task<Texture> GetAsync(string name, CancellationToken cancellationToken = default) => throw new NotImplementedException();

            public Stream GetStream(string name) => throw new NotImplementedException();

            public IEnumerable<string> GetAvailableResources() => throw new NotImplementedException();

            public Task<Texture?> GetAsync(string name, WrapMode wrapModeS, WrapMode wrapModeT, CancellationToken cancellationToken = default) => throw new NotImplementedException();

            public class Glyph : ITexturedCharacterGlyph
            {
                public float XOffset => 0;
                public float YOffset => 0;
                public float XAdvance => 0;
                public float Baseline => 0;
                public char Character => '\0';

                public float GetKerning<T>(T lastGlyph) where T : ICharacterGlyph => throw new NotImplementedException();

                public Texture Texture { get; }
                public float Width => Texture.Width;
                public float Height => Texture.Height;

                public Glyph(Texture texture)
                {
                    Texture = texture;
                }
            }

            public void Dispose()
            {
                textures.Dispose();
            }
        }
    }
}
