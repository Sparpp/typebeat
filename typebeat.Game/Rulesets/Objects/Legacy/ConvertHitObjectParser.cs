// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Beatmaps.Formats;
using typebeat.Game.Beatmaps.Legacy;
using typebeat.Game.Utils;
using osuTK;

namespace typebeat.Game.Rulesets.Objects.Legacy
{
    public class ConvertHitObjectParser : HitObjectParser
    {
        private readonly double offset;
        private readonly int formatVersion;

        internal ConvertHitObjectParser(double offset, int formatVersion)
        {
            this.offset = offset;
            this.formatVersion = formatVersion;
        }

        public override HitObject Parse(string text)
        {
            string[] split = text.Split(',');
            float x = Math.Clamp(Parsing.ParseFloat(split[0], Parsing.MAX_COORDINATE_VALUE), 0, 512);
            float y = Math.Clamp(Parsing.ParseFloat(split[1], Parsing.MAX_COORDINATE_VALUE), 0, 512);
            Vector2 pos = formatVersion >= LegacyBeatmapEncoder.FIRST_LAZER_VERSION ? new Vector2(x, y) : new Vector2((int)x, (int)y);
            double startTime = Parsing.ParseDouble(split[2]) + offset;

            return new HitObject { StartTime = startTime };
        }

        public class LegacyHitSampleInfo : HitSampleInfo, IEquatable<LegacyHitSampleInfo>
        {
            public int CustomSampleBank => Suffix != null ? int.Parse(Suffix) : UseBeatmapSamples ? 1 : 0;
            public readonly bool IsLayered;
            public bool BankSpecified;

            public LegacyHitSampleInfo(string name, string? bank = null, int volume = 0, bool editorAutoBank = false, int customSampleBank = 0, bool isLayered = false)
                : base(name, bank ?? SampleControlPoint.DEFAULT_BANK, customSampleBank >= 2 ? customSampleBank.ToString() : null, volume, editorAutoBank, customSampleBank >= 1)
            {
                BankSpecified = !string.IsNullOrEmpty(bank);
                IsLayered = isLayered;
            }

            public sealed override HitSampleInfo With(Optional<string> newName = default, Optional<string> newBank = default, Optional<string?> newSuffix = default, Optional<int> newVolume = default,
                                                      Optional<bool> newEditorAutoBank = default, Optional<bool> newUseBeatmapSamples = default)
            {
                string? suffix = newSuffix.GetOr(Suffix);
                bool useBeatmapSamples = newUseBeatmapSamples.GetOr(UseBeatmapSamples);
                int newCustomSampleBank = 0;
                if (suffix != null)
                    _ = int.TryParse(suffix, out newCustomSampleBank);
                if (newCustomSampleBank == 0 && useBeatmapSamples)
                    newCustomSampleBank = 1;

                return With(newName, newBank, newVolume, newEditorAutoBank, newCustomSampleBank);
            }

            public virtual LegacyHitSampleInfo With(Optional<string> newName = default, Optional<string> newBank = default, Optional<int> newVolume = default,
                                                    Optional<bool> newEditorAutoBank = default, Optional<int> newCustomSampleBank = default, Optional<bool> newIsLayered = default)
                => new LegacyHitSampleInfo(newName.GetOr(Name), newBank.GetOr(Bank), newVolume.GetOr(Volume), newEditorAutoBank.GetOr(EditorAutoBank), newCustomSampleBank.GetOr(CustomSampleBank),
                    newIsLayered.GetOr(IsLayered));

            public bool Equals(LegacyHitSampleInfo? other)
                => base.Equals(other) && CustomSampleBank == other.CustomSampleBank && IsLayered == other.IsLayered;

            public override bool Equals(object? obj) => obj is LegacyHitSampleInfo other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), CustomSampleBank, IsLayered);
        }

        public class FileHitSampleInfo : LegacyHitSampleInfo, IEquatable<FileHitSampleInfo>
        {
            public readonly string Filename;

            public FileHitSampleInfo(string filename, int volume)
                : base(HIT_NORMAL, SampleControlPoint.DEFAULT_BANK, customSampleBank: 1, volume: volume)
            {
                Filename = filename;
            }

            public override IEnumerable<string> LookupNames => new[] { Filename, Path.ChangeExtension(Filename, null) }.Concat(base.LookupNames);

            public sealed override LegacyHitSampleInfo With(Optional<string> newName = default, Optional<string> newBank = default, Optional<int> newVolume = default,
                                                            Optional<bool> newEditorAutoBank = default, Optional<int> newCustomSampleBank = default, Optional<bool> newIsLayered = default)
                => new FileHitSampleInfo(Filename, newVolume.GetOr(Volume));

            public bool Equals(FileHitSampleInfo? other) => base.Equals(other) && Filename == other.Filename;
            public override bool Equals(object? obj) => obj is FileHitSampleInfo other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Filename);
        }
    }
}
