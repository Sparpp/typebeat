// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Localisation;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterfaceV2;

namespace typebeat.Game.Overlays.Settings.Sections
{
    public partial class ResultsExperimentalSettings : SettingsSubsection
    {
        protected override LocalisableString Header => "Results";

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            Add(new SettingsItemV2(new FormCheckBox { Caption = "Completion animation", Current = config.GetBindable<bool>(OsuSetting.ShowCompletionAnimation) }));
            Add(new SettingsItemV2(new FormCheckBox { Caption = "Completion voice announcement", Current = config.GetBindable<bool>(OsuSetting.CompletionVoice) }));
            Add(new SettingsItemV2(new FormCheckBox { Caption = "Completion sound effects", Current = config.GetBindable<bool>(OsuSetting.CompletionSfx) }));
            Add(new SettingsItemV2(new FormSliderBar<double>
            {
                Caption = "Completion animation duration",
                Current = config.GetBindable<double>(OsuSetting.CompletionDuration),
                KeyboardStep = 0.1f,
                LabelFormat = v => $"{v:0.0}s",
            }));
            Add(new SettingsItemV2(new FormCheckBox
            {
                Caption = "Cycle passing ranks",
                HintText = "Show each grade from D to your final rank.",
                Current = config.GetBindable<bool>(OsuSetting.CyclePassingRanks),
            })
            {
                Keywords = new[] { "cycle", "passing", "ranks", "wheel", "animation" }
            });

            Add(new SettingsItemV2(new FormCheckBox
            {
                Caption = "Show Perfect as Justice",
                HintText = "Display Perfect judgements as golden-orange Justice judgements in gameplay and results. Timing and points stay the same.",
                Current = config.GetBindable<bool>(OsuSetting.ShowJusticeJudgement),
            })
            {
                Keywords = new[] { "PF", "perfect", "justice", "judgement", "gold" }
            });

            Add(new SettingsItemV2(new FormCheckBox
            {
                Caption = "Show OK as Good",
                HintText = "Rename OK judgements in gameplay and results. Timing, points and colour stay the same.",
                Current = config.GetBindable<bool>(OsuSetting.ShowGoodJudgement),
            })
            {
                Keywords = new[] { "ok", "good", "judgement" }
            });

            Add(new SettingsItemV2(new FormCheckBox
            {
                Caption = "Show Meh as Bad",
                HintText = "Rename Meh judgements in gameplay and results. Timing, points and colour stay the same.",
                Current = config.GetBindable<bool>(OsuSetting.ShowBadJudgement),
            })
            {
                Keywords = new[] { "meh", "bad", "judgement" }
            });

            Add(new SettingsItemV2(new FormCheckBox
            {
                Caption = "SSS takeover",
                HintText = "On a 100% play without Perfect Judgements, let SSS replace the SS badge and its entire wheel segment.",
                Current = config.GetBindable<bool>(OsuSetting.SSSTakeover),
            })
            {
                Keywords = new[] { "rank", "badge", "wheel", "SSS", "takeover" }
            });
        }
    }
}
