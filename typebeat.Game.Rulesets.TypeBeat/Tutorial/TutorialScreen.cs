// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Threading;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Overlays;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Backgrounds;
using typebeat.Game.Screens.Menu;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tutorial
{
    /// <summary>
    /// Teaches how to play. For each thing it says what it is while the game plays a line that has it, then the player plays the line,
    /// over and over until they get it right. A click goes on and a right click goes back. Nothing of it is saved.
    /// </summary>
    public partial class TutorialScreen : OsuScreen, IKeyBindingHandler<GlobalAction>
    {
        /// <summary>
        /// How long something has to have been on the screen before the player can move on from it (ms), so that a press for what was
        /// before it doesn't take it away.
        /// </summary>
        private const double least_time = 400;

        private const double run_fade_duration = 300;

        public override string Title => "Tutorial";

        public override bool HideOverlaysOnEnter => true;

        public override bool HideMenuCursorOnNonMouseInput => true;

        public override bool? AllowGlobalTrackControl => false;

        protected override OverlayActivation InitialOverlayActivationMode => OverlayActivation.Disabled;

        protected override BackgroundScreen CreateBackground() => new BackgroundScreenBlack();

        [Resolved]
        private MusicController music { get; set; } = null!;

        private readonly TypeBeatRuleset ruleset;
        private readonly IReadOnlyList<TutorialSection> sections = TutorialScript.Sections;

        private int section;

        // As many as the section has while the player plays.
        private int caption = -1;

        // The furthest section they have got to. What is before it they have got right.
        private int furthestSection;

        // What is being said. Null while the player plays.
        private TutorialCaption? said;
        private double saidFor;

        // Whether the mods are to be opened as soon as song select is there.
        private bool modsDue;

        // Whether it has been said by now that timing is judged.
        private bool timingExplained;

        private Container runs = null!;
        private TutorialCaptionDisplay captions = null!;
        private TutorialVoice voice = null!;
        private Container songSelectPlace = null!;

        private TutorialRun? run;
        private TutorialSongSelect? songSelect;

        private readonly IBindable<bool> isActive = new Bindable<bool>(true);
        private IDisposable? duckedMusic;
        private ScheduledDelegate? musicStop;

        public TutorialScreen(TypeBeatRuleset ruleset)
        {
            this.ruleset = ruleset;
        }

        [BackgroundDependencyLoader]
        private void load(GameHost host)
        {
            isActive.BindTo(host.IsActive);

            InternalChildren = new Drawable[]
            {
                new MenuSky { Alpha = 0.25f },
                songSelectPlace = new Container { RelativeSizeAxes = Axes.Both },
                new OnScreenKeyboardAvoidingContainer
                {
                    Children = new Drawable[]
                    {
                        runs = new Container { RelativeSizeAxes = Axes.Both },
                        captions = new TutorialCaptionDisplay(),
                    }
                },
                voice = new TutorialVoice(),
            };
        }

        public override void OnEntering(ScreenTransitionEvent e)
        {
            base.OnEntering(e);

            this.FadeInFromZero(500, Easing.OutQuint);

            duckedMusic = music.Duck(new DuckParameters
            {
                DuckVolumeTo = 0,
                DuckDuration = 500,
                RestoreDuration = 500,
            });

            // Nothing is said over it.
            musicStop = Scheduler.AddDelayed(() =>
            {
                music.Stop();
                moveOn();
            }, 500);
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            this.FadeOut(300, Easing.OutQuint);
            stopRun();
            voice.Silence();

            // The menu goes on with it.
            musicStop?.Cancel();
            duckedMusic?.Dispose();

            return base.OnExiting(e);
        }

        protected override void Update()
        {
            base.Update();

            // Nobody is looking.
            bool held = !isActive.Value;

            if (run != null)
                run.Held = held;

            voice.Held = held;

            if (modsDue)
                openMods();

            if (held || said == null)
                return;

            saidFor += Time.Elapsed;

            if (saidFor < said.TimeShown(voice.LengthOf(said)))
                return;

            if (said.Focus == TutorialFocus.Mods)
                songSelect?.ShowHint();
            else if (said.Focus != TutorialFocus.AllMods)
                moveOn();
        }

        /// <summary>
        /// Goes on to the next thing to say, or for the player to do once everything about it is said.
        /// </summary>
        private void moveOn()
        {
            var current = sections[section];

            if (++caption < current.Captions.Count)
                say(current.Captions[caption]);
            else if (current.Practice is TutorialPractice practice)
                letPlayerPlay(practice, false);
            else
            {
                said = null;

                if (this.IsCurrentScreen())
                    this.Exit();
            }
        }

        /// <summary>
        /// Goes back to what was before this, the opposite of <see cref="moveOn"/>.
        /// </summary>
        private void moveBack()
        {
            if (caption > 0)
                say(sections[section].Captions[--caption]);
            else if (section > 0)
            {
                var previous = sections[--section];

                caption = previous.Captions.Count;
                letPlayerPlay(previous.Practice!, false);
            }
        }

        private void moveToNextSection()
        {
            section++;
            furthestSection = Math.Max(furthestSection, section);
            caption = -1;

            moveOn();
        }

        private void say(TutorialCaption next)
        {
            said = next;
            saidFor = 0;

            timingExplained |= next.Focus == TutorialFocus.Accuracy;

            if (next.Focus is not (TutorialFocus.Mods or TutorialFocus.AllMods))
                hideSongSelect();

            if (next.Focus == TutorialFocus.AllMods)
            {
                showSongSelect();
                modsDue = true;
                voice.Silence();
                openMods();
            }
            else
            {
                modsDue = false;
                captions.Say(next);
                voice.Say(next);
            }

            // The game asks before it opens a website.
            OverlayActivationMode.Value = next.Link == null ? OverlayActivation.Disabled : OverlayActivation.UserTriggered;

            if (next.Focus == TutorialFocus.Mods)
            {
                stopRun();
                showSongSelect();
                songSelect?.HideMods();
            }
            else if (next.Alone || next.Focus == TutorialFocus.AllMods)
                stopRun();
            else if (run?.ByTheGame != true)
                letGamePlay(sections[section].Practice!);

            if (run != null)
            {
                run.Focus = next.Focus;
                run.ShowsTiming = timingExplained;
            }
        }

        private void openMods()
        {
            if (songSelect?.CanShowMods != true)
            {
                captions.Clear();
                return;
            }

            modsDue = false;
            captions.Say(said!, songSelect.ShowMods());
            voice.Say(said!);
        }

        private void showSongSelect()
        {
            if (songSelect != null)
                return;

            // Only the button for the mods stands out here. Escape still leaves.
            BackButtonVisibility.Value = false;

            LoadComponentAsync(songSelect = new TutorialSongSelect(Beatmap, Ruleset.Value)
            {
                ModsClicked = moveOn,
            }, loaded =>
            {
                // Something else is on by now.
                if (songSelect != loaded)
                {
                    loaded.Dispose();
                    return;
                }

                songSelectPlace.Add(loaded);
                loaded.FadeInFromZero(run_fade_duration);
            });
        }

        private void hideSongSelect()
        {
            modsDue = false;

            if (songSelect == null)
                return;

            if (songSelect.Parent != null)
                songSelect.FadeOut(run_fade_duration).Expire();

            songSelect = null;
            BackButtonVisibility.Value = true;
        }

        private void letGamePlay(TutorialPractice practice)
        {
            var game = new TutorialRun(ruleset, practice, true);
            game.Ended += () => letGamePlay(practice);

            startRun(game);
            game.Focus = said?.Focus ?? TutorialFocus.None;
            game.ShowsTiming = timingExplained;
        }

        private void letPlayerPlay(TutorialPractice practice, bool again)
        {
            said = null;
            voice.Silence();
            hideSongSelect();

            if (again)
                captions.Prompt(TutorialScript.TRY_AGAIN);
            else if (practice.Typo == null)
                captions.Prompt(TutorialScript.YOUR_TURN);
            else
                captions.Clear();

            var player = new TutorialRun(ruleset, practice, false) { ShowsTiming = true };

            player.HandedOver += () => captions.Prompt(TutorialScript.YOUR_TURN);

            player.LineOver += passed =>
            {
                if (passed)
                    captions.Tick();
            };

            player.Ended += () =>
            {
                if (player.Passed == true)
                    moveToNextSection();
                else
                    letPlayerPlay(practice, true);
            };

            startRun(player);
        }

        private void startRun(TutorialRun next)
        {
            stopRun();
            run = next;

            LoadComponentAsync(next, loaded =>
            {
                // Something else is on by now.
                if (run != loaded)
                {
                    loaded.Dispose();
                    return;
                }

                runs.Add(loaded);
                loaded.FadeInFromZero(run_fade_duration);
            });
        }

        private void stopRun()
        {
            if (run == null)
                return;

            run.Held = true;

            if (run.Parent != null)
                run.FadeOut(run_fade_duration).Expire();

            run = null;
        }

        private bool skipCaption()
        {
            if (said == null)
                return false;

            if (saidFor < least_time)
                return true;

            if (said.Focus == TutorialFocus.Mods)
                songSelect?.ShowHint();
            else
                moveOn();

            return true;
        }

        protected override bool OnClick(ClickEvent e)
        {
            // They have got it right before, and went back.
            if (said == null && section < furthestSection)
            {
                moveToNextSection();
                return true;
            }

            return skipCaption();
        }

        public override bool OnBackButton()
        {
            // As it closes them everywhere else.
            if (said?.Focus == TutorialFocus.AllMods)
                return skipCaption();

            return base.OnBackButton();
        }

        protected override bool OnMouseDown(MouseDownEvent e)
        {
            if (e.Button != MouseButton.Right)
                return base.OnMouseDown(e);

            moveBack();
            return true;
        }

        public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (e.Repeat || e.Action != GlobalAction.Select)
                return false;

            return skipCaption();
        }

        public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
        }
    }
}
