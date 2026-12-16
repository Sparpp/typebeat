// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input;
using osu.Framework.Logging;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Configuration.Presets;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Configuration;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.UI;
using osuTK;

namespace typebeat.Game.Screens.Play.Preview
{
    /// <summary>
    /// What gameplay looks like under one gameplay preset (backlog 586), shown without touching the real game: the
    /// ruleset's own looping demo (<see cref="Ruleset.CreateGameplayPreview"/>, for type!beat an autoplayed lyric),
    /// drawn at a fixed virtual size and scaled to whatever room it is given.
    ///
    /// <para>SETTINGS. The preset is a share code, read like any pasted one (<see cref="GameplayShareCode"/>), and its
    /// values are applied the way selecting a preset applies them (<see cref="GameplayPresetBindings.Apply"/>), but to
    /// a game config and a ruleset config of the preview's own, held in memory: nothing is read from or written to the
    /// player's settings, and a setting presets do not cover is at its default. The content sees only those configs
    /// (<see cref="OsuConfigManager"/>, <see cref="IGameplaySettings"/> and an <see cref="IRulesetConfigCache"/>).</para>
    ///
    /// <para>ISOLATION. The content cannot reach the game's beatmap, ruleset or mods bindables, the game itself, the
    /// on-screen display (which would announce the preview's settings as changes), the OS text input, a gameplay
    /// clock or score of a play in progress, or spectating; sample playback is disabled throughout. It takes no input
    /// of any kind: whatever holds the preview handles clicks on it.</para>
    /// </summary>
    public partial class GameplayPreview : CompositeDrawable
    {
        /// <summary>The size the preview is laid out at before it is scaled into its own: 16:9.</summary>
        public static readonly Vector2 VIRTUAL_SIZE = new Vector2(1024, 576);

        private readonly string code;

        private DependencyContainer dependencies = null!;
        private OsuConfigManager? gameConfig;
        private IRulesetConfigManager? rulesetConfig;

        /// <summary>The preview's own game config, holding the preset's values. Null until loaded.</summary>
        public OsuConfigManager? GameConfig => gameConfig;

        /// <summary>The preview's own config for the ruleset it shows, holding the preset's values. Null until loaded, or when the ruleset has none.</summary>
        public IRulesetConfigManager? RulesetConfig => rulesetConfig;

        /// <param name="shareCode">The preset to show, as its share code (<see cref="GameplayPresetManager.Export"/>).</param>
        public GameplayPreview(string shareCode)
        {
            code = shareCode;
            Masking = true;
        }

        public override bool HandlePositionalInput => false;
        public override bool HandleNonPositionalInput => false;
        public override bool PropagatePositionalInputSubTree => false;
        public override bool PropagateNonPositionalInputSubTree => false;

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent) =>
            dependencies = new DependencyContainer(new IsolatingDependencies(base.CreateChildDependencies(parent)));

        [BackgroundDependencyLoader]
        private void load(RulesetStore rulesets)
        {
            var values = GameplayShareCode.TryDecodeValues(code, GameplayPresetSchemas.ALL);

            if (values == null)
                Logger.Log($"Gameplay preview: \"{code}\" is not a share code this build can read, so the preview shows every setting at its default.");

            Ruleset? ruleset = null;
            Drawable? content = null;

            foreach (var info in rulesets.AvailableRulesets)
            {
                var instance = info.CreateInstance();

                if ((content = instance.CreateGameplayPreview()) != null)
                {
                    ruleset = instance;
                    break;
                }
            }

            gameConfig = new InMemoryGameConfig();
            rulesetConfig = ruleset?.CreateConfig(null);

            var sources = new Dictionary<string, INamedSettingSource?>();

            if (ruleset != null)
                sources[ruleset.ShortName] = rulesetConfig;

            // Fresh configs: no lease can hold a setting, so everything is written.
            GameplayPresetBindings.Apply(GameplayPresetBindings.Resolve(GameplayPresetSchemas.LATEST, gameConfig, sources), values ?? new Dictionary<string, object>());

            dependencies.CacheAs<OsuConfigManager>(gameConfig);
            dependencies.CacheAs<IGameplaySettings>(gameConfig);
            dependencies.CacheAs<IRulesetConfigCache>(new PreviewRulesetConfigCache(ruleset?.ShortName, rulesetConfig));
            dependencies.CacheAs<ISamplePlaybackDisabler>(new SilentSamplePlayback());

            InternalChild = new DrawSizePreservingFillContainer
            {
                TargetDrawSize = VIRTUAL_SIZE,
                Strategy = DrawSizePreservationStrategy.Minimum,
                Child = content ?? Empty(),
            };
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            rulesetConfig?.Dispose();
            gameConfig?.Dispose();
        }

        /// <summary>A game config held in memory only: no file is read or written.</summary>
        private sealed class InMemoryGameConfig : OsuConfigManager
        {
            public InMemoryGameConfig()
                : base(null!)
            {
            }

            // The framework's own "no persistent storage", which is also why the storage is never asked for.
            protected override string Filename => null!;
        }

        /// <summary>The preview's ruleset config, for the one ruleset the preview shows.</summary>
        private sealed class PreviewRulesetConfigCache : IRulesetConfigCache
        {
            private readonly string? shortName;
            private readonly IRulesetConfigManager? config;

            public PreviewRulesetConfigCache(string? shortName, IRulesetConfigManager? config)
            {
                this.shortName = shortName;
                this.config = config;
            }

            public IRulesetConfigManager? GetConfigFor(Ruleset ruleset) => ruleset.ShortName == shortName ? config : null;
        }

        private sealed class SilentSamplePlayback : ISamplePlaybackDisabler
        {
            public IBindable<bool> SamplePlaybackDisabled { get; } = new Bindable<bool>(true);
        }

        /// <summary>The game's dependencies, less what a preview must not reach (see the class doc), which resolves as absent.</summary>
        private sealed class IsolatingDependencies : IReadOnlyDependencyContainer
        {
            private static readonly Type[] isolated =
            {
                typeof(OsuGame),
                typeof(OnScreenDisplay),
                typeof(TextInputSource),
                typeof(IGameplayClock),
                typeof(IFrameStableClock),
                typeof(GameplayState),
                typeof(ScoreProcessor),
                typeof(HealthProcessor),
                typeof(SpectatorClient),
                typeof(IBindable<WorkingBeatmap>),
                typeof(Bindable<WorkingBeatmap>),
                typeof(IBindable<RulesetInfo>),
                typeof(Bindable<RulesetInfo>),
                typeof(IBindable<IReadOnlyList<Mod>>),
                typeof(Bindable<IReadOnlyList<Mod>>),
            };

            private readonly IReadOnlyDependencyContainer parent;

            public IsolatingDependencies(IReadOnlyDependencyContainer parent)
            {
                this.parent = parent;
            }

            public object? Get(Type type) => isolated.Contains(type) ? null : parent.Get(type);

            public object? Get(Type type, CacheInfo info) => isolated.Contains(type) ? null : parent.Get(type, info);

            public void Inject<T>(T instance)
                where T : class, IDependencyInjectionCandidate => parent.Inject(instance);
        }
    }
}
