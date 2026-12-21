// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Pooling;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.Events;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Carousel;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Localisation;
using typebeat.Game.Screens.Menu;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// One card of song select's hand. The carousel places it (see <see cref="HandGeometry"/>) by its top centre.
    /// </summary>
    public abstract partial class HandCard : PoolableDrawable, ICarouselPanel, IHasContextMenu
    {
        protected const double DURATION = 400;

        /// <summary>
        /// How long turning a card over takes.
        /// </summary>
        public const double FLIP_DURATION = HandGeometry.FLIP_DURATION;

        /// <summary>
        /// The height of the band in the colour of the star rating along the top of a card for one difficulty.
        /// </summary>
        protected internal const float STAR_BAND_HEIGHT = 6;

        /// <summary>
        /// Where the <see cref="HandCardStarRating"/> of such a card starts, and the space between that and the text below it.
        /// </summary>
        protected internal const float STAR_RATING_TOP = 16;

        protected internal const float STAR_RATING_SPACING = 8;

        private readonly Container edge;
        private readonly Drawable back;
        private readonly Drawable activationFlash;

        /// <summary>
        /// The face of the card, masked to its rounded shape.
        /// </summary>
        protected Container Content { get; }

        /// <summary>
        /// Drawn behind the card and not masked by it.
        /// </summary>
        protected Container Underlay { get; }

        /// <summary>
        /// Whether the card has a plain face of its own under <see cref="Content"/>.
        /// </summary>
        protected virtual bool HasFace => true;

        /// <summary>
        /// Whether what the card draws in <see cref="Underlay"/> still shows in the ring, where a mapset's stack does not.
        /// </summary>
        protected virtual bool UnderlayInRing => false;

        [Resolved]
        private BeatmapCarousel? carousel { get; set; }

        protected HandCard()
        {
            Size = new Vector2(HandGeometry.CARD_WIDTH, HandGeometry.CARD_HEIGHT);
            Origin = Anchor.TopCentre;

            // Built here rather than at load, so a card can be put face down on the shuffle's stack before it is loaded.
            InternalChildren = new Drawable[]
            {
                // In the ring, a deeper, softer shadow than the card's own, cast down onto what is behind it: the cards stand out
                // from the background, and only where there are cards.
                ringShadow = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = HandGeometry.CORNER_RADIUS,
                    Alpha = 0,
                    EdgeEffect = new EdgeEffectParameters
                    {
                        Type = EdgeEffectType.Shadow,
                        Colour = Color4.Black.Opacity(0.45f),
                        Radius = 70,
                        Offset = new Vector2(0, 40),
                    },
                    Child = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Alpha = 0,
                        AlwaysPresent = true,
                    },
                },
                Underlay = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                },
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = HandGeometry.CORNER_RADIUS,
                    EdgeEffect = new EdgeEffectParameters
                    {
                        Type = EdgeEffectType.Shadow,
                        Colour = Color4.Black.Opacity(0.5f),
                        Radius = 22,
                        Offset = new Vector2(0, 8),
                    },
                    Children = new[]
                    {
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = Color4Extensions.FromHex(@"1a1f2e"),
                            Alpha = HasFace ? 1 : 0,
                        },
                        Content = new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                        },
                        activationFlash = new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = Color4.White.Opacity(0.4f),
                            Blending = BlendingParameters.Additive,
                            Alpha = 0,
                        },
                        back = new HandCardBack
                        {
                            RelativeSizeAxes = Axes.Both,
                            Alpha = 0,
                        },
                    }
                },
                edge = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = HandGeometry.CORNER_RADIUS,
                    BorderThickness = 2,
                    BorderColour = Color4.White.Opacity(0.1f),
                    Child = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Alpha = 0,
                        AlwaysPresent = true,
                    },
                },
                new HoverSounds(),
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Selected.BindValueChanged(_ => updateState());
            KeyboardSelected.BindValueChanged(_ => updateState());
            updateState();
        }

        #region Pose

        /// <summary>
        /// Whether the card has been placed at least once since it was taken into use.
        /// </summary>
        public bool PoseInitialised { get; private set; }

        /// <summary>
        /// The card's place in the shuffle's stack, or -1 when it takes no part in one.
        /// </summary>
        public int StackIndex { get; set; } = -1;

        /// <summary>
        /// How long into the deal this card leaves the stack.
        /// </summary>
        public double DealDelay { get; set; }

        private bool dealing;

        /// <summary>
        /// How far the card is lifted above the row (for hover and selection), eased towards where it should be.
        /// </summary>
        public float Lift { get; private set; }

        /// <summary>
        /// How far above the height of the row the card sits without any lift (see <see cref="HandGeometry.HeightOffset"/>).
        /// </summary>
        private float heightOffset;

        /// <summary>
        /// Whether the card was last placed in the row by <see cref="PlaceInRow"/>.
        /// </summary>
        private bool inRow;

        /// <summary>
        /// How far the card still lies from its pose in the row, in position and rotation. Decays to zero.
        /// </summary>
        private Vector2 positionOffset;

        private float rotationOffset;

        /// <summary>
        /// How far along the row, in slots, the card still lies from its slot. Decays to zero.
        /// </summary>
        private float slotOffset;

        /// <summary>
        /// How far below its pose in the row the card has sunk.
        /// </summary>
        private float sink;

        /// <summary>
        /// How far the card has gone over from its pose in the row to its pose in the ring (see <see cref="HandGeometry.Ring"/>),
        /// from 0 to 1. Eased, so that changing the setting turns the row into the ring rather than jumping.
        /// </summary>
        private float ringBlend;

        private float shadeBrightness = 1;
        private float shadeOpacity = 1;

        /// <summary>
        /// Darkens and fades the card through its colour, which leaves its alpha to the fades it does when it comes and goes.
        /// </summary>
        private void setShade(float brightness, float opacity)
        {
            if (brightness == shadeBrightness && opacity == shadeOpacity)
                return;

            shadeBrightness = brightness;
            shadeOpacity = opacity;
            Colour = new Color4(brightness, brightness, brightness, opacity);
        }

        private void resetRing()
        {
            ringBlend = 0;
            Scale = Vector2.One;
            setShade(1, 1);
            Underlay.Colour = Color4.White;
            ringShadow.Alpha = 0;
        }

        /// <summary>
        /// How far the card has gone over from the row to the ring, from 0 to 1.
        /// </summary>
        protected float RingBlend => ringBlend;

        private RingShape? lastRingShape;

        private readonly Container ringShadow;

        /// <summary>
        /// Places the card at once.
        /// </summary>
        public void SnapTo(HandPose pose)
        {
            Position = pose.Position;
            Rotation = pose.Rotation;
            PoseInitialised = true;
            inRow = false;
            resetRing();
        }

        /// <summary>
        /// Places the card in the row at <paramref name="slot"/>, exactly, every frame. Only its lift and sink are eased
        /// (towards <paramref name="lift"/> and <paramref name="sinkTarget"/>), and whatever still separates it from that
        /// pose (where it came from) decays to nothing, each closing half the distance every <paramref name="halfTime"/> milliseconds.
        /// With <paramref name="ringShape"/> the row is a ring of that shape (see <see cref="HandGeometry.Ring"/>).
        /// </summary>
        public void PlaceInRow(float slot, float lift, float sinkTarget, double halfTime, double elapsed, Vector2 screenSize, RingShape? ringShape = null)
        {
            bool ring = ringShape != null;

            if (!PoseInitialised)
            {
                // A card coming into view slides in from a little further out along the row.
                Lift = 0;
                sink = 0;
                slotOffset = slot < 0 ? -HandGeometry.SLIDE_IN_SLOTS : HandGeometry.SLIDE_IN_SLOTS;
                positionOffset = Vector2.Zero;
                rotationOffset = 0;
                ringBlend = ring ? 1 : 0;
            }
            else if (!inRow)
            {
                // Coming from somewhere out of the row (the shuffle's stack): it moves from there into the row, and from its
                // full size into its place in the ring.
                ringBlend = 0;
                var from = HandGeometry.Fan(slot + slotOffset, Lift + heightOffset, screenSize);
                positionOffset = Position - new Vector2(0, sink) - from.Position;
                rotationOffset = Rotation - from.Rotation;
            }
            else
            {
                Lift = (float)Interpolation.DampContinuously(Lift, lift, HandGeometry.LIFT_HALF_TIME, elapsed);
                sink = (float)Interpolation.DampContinuously(sink, sinkTarget, halfTime, elapsed);
                slotOffset = (float)Interpolation.DampContinuously(slotOffset, 0, halfTime, elapsed);
                positionOffset = new Vector2(
                    (float)Interpolation.DampContinuously(positionOffset.X, 0, halfTime, elapsed),
                    (float)Interpolation.DampContinuously(positionOffset.Y, 0, halfTime, elapsed));
                rotationOffset = (float)Interpolation.DampContinuously(rotationOffset, 0, halfTime, elapsed);
                ringBlend = (float)Interpolation.DampContinuously(ringBlend, ring ? 1 : 0, HandGeometry.RING_BLEND_HALF_TIME, elapsed);

                if (Math.Abs(ringBlend - (ring ? 1 : 0)) < 0.001f)
                    ringBlend = ring ? 1 : 0;
            }

            var pose = HandGeometry.Fan(slot + slotOffset, Lift + heightOffset, screenSize);

            Vector2 position = pose.Position;
            Vector2 scale = Vector2.One;
            float brightness = 1;
            float opacity = 1;

            if (ringBlend > 0)
            {
                // Easing back out to the row, it goes from the ring it was in.
                if (ringShape != null)
                    lastRingShape = ringShape;

                var ringPose = HandGeometry.Ring(slot + slotOffset, Lift, screenSize, lastRingShape ?? HandGeometry.RingShapeFor(screenSize.X, 1));

                position = Vector2.Lerp(position, ringPose.Position, ringBlend);
                scale = Vector2.Lerp(scale, ringPose.Scale, ringBlend);
                brightness += (ringPose.Brightness - 1) * ringBlend;
                opacity += (ringPose.Opacity - 1) * ringBlend;
            }

            Position = position + positionOffset + new Vector2(0, sink);
            Rotation = pose.Rotation + rotationOffset;
            Scale = scale;
            setShade(brightness, opacity);

            // A card in the ring is a card on its own: what it draws behind itself (a mapset's stack) is gone.
            Underlay.Colour = Color4.White.Opacity(UnderlayInRing ? 1 : 1 - ringBlend);
            ringShadow.Alpha = ringBlend;
            PoseInitialised = true;
            inRow = true;
        }

        /// <summary>
        /// Moves the card towards <paramref name="pose"/>, closing half the distance every <paramref name="halfTime"/> milliseconds.
        /// </summary>
        public void MoveTowards(HandPose pose, double halfTime, double elapsed)
        {
            if (!PoseInitialised)
            {
                SnapTo(pose);
                return;
            }

            X = (float)Interpolation.DampContinuously(X, pose.Position.X, halfTime, elapsed);
            Y = (float)Interpolation.DampContinuously(Y, pose.Position.Y, halfTime, elapsed);
            Rotation = (float)Interpolation.DampContinuously(Rotation, pose.Rotation, halfTime, elapsed);
            inRow = false;

            // Out of the ring, if it was in it: back to its full size and shade.
            Scale = new Vector2(
                (float)Interpolation.DampContinuously(Scale.X, 1, halfTime, elapsed),
                (float)Interpolation.DampContinuously(Scale.Y, 1, halfTime, elapsed));
            setShade(
                (float)Interpolation.DampContinuously(shadeBrightness, 1, halfTime, elapsed),
                (float)Interpolation.DampContinuously(shadeOpacity, 1, halfTime, elapsed));
        }

        /// <summary>
        /// Puts a card that is about to be dealt face down on the stack, fully shown.
        /// </summary>
        public void PrepareDeal(int stackIndex, double delay, HandPose stackPose)
        {
            dealing = true;
            StackIndex = stackIndex;
            DealDelay = delay;
            SnapTo(stackPose);

            ClearTransforms(false, nameof(Alpha));
            Alpha = 1;
            setFaceDown(true, animated: false);
        }

        #endregion

        #region Taking another card's place

        /// <summary>
        /// The picture on the card's face, if it has one.
        /// </summary>
        public virtual PanelSetBackground? Picture => null;

        private bool appearAtOnce;

        /// <summary>
        /// Starts the card off as <paramref name="other"/> is, for when it takes its place in the hand: as far lifted, and with the same
        /// picture if it is to show that one. Where along the row it starts is up to the carousel.
        /// </summary>
        /// <param name="other">The card this one takes the place of.</param>
        /// <param name="atOnce">Whether it is there at once, rather than fading in.</param>
        public virtual void TakePlaceOf(HandCard other, bool atOnce)
        {
            appearAtOnce = atOnce;

            // As if it had been in the row all along, so it does not slide in like a card that comes into view.
            PoseInitialised = true;
            inRow = true;
            // Their own heights differ a little, which the lift makes up for at first.
            Lift = other.Lift + other.heightOffset - heightOffset;
            sink = other.sink;
            slotOffset = 0;
            positionOffset = Vector2.Zero;
            rotationOffset = 0;

            if (other.Picture is PanelSetBackground picture)
                Picture?.ShowSameAs(picture);
        }

        /// <summary>
        /// The item whose place the card moves to while it fades away, or <see langword="null"/> when it just fades where it is.
        /// </summary>
        public CarouselItem? LeavingTo { get; private set; }

        /// <summary>
        /// How far along the row from the middle of <see cref="LeavingTo"/> the card ends up.
        /// </summary>
        public float LeavingOffset { get; private set; }

        /// <summary>
        /// The middle of the card along the carousel's axis while it leaves. It has no item by then to tell how long it is, so this is
        /// also its <see cref="DrawYPosition"/>.
        /// </summary>
        public double LeavingMiddle
        {
            get => DrawYPosition;
            set => DrawYPosition = value;
        }

        /// <summary>
        /// Sends a card that is on its way out to the place of another.
        /// </summary>
        public void Leave(double middle, CarouselItem to, float offset)
        {
            LeavingTo = to;
            LeavingOffset = offset;
            LeavingMiddle = middle;
        }

        /// <summary>
        /// Keeps a card that is on its way out in view for a while before it fades away.
        /// </summary>
        public void StayBeforeLeaving(double stay, double fade)
        {
            ClearTransforms(false, nameof(Alpha));

            Alpha = 1;
            this.Delay(stay).FadeOut(fade);
            Expire();
        }

        // On its way out a card is no longer a part of the hand, and may be in front of one that is.
        public override bool PropagatePositionalInputSubTree => base.PropagatePositionalInputSubTree && item != null;

        #endregion

        #region Face down

        private bool faceDown;

        /// <summary>
        /// Whether the card shows its back.
        /// </summary>
        public bool FaceDown
        {
            get => faceDown;
            set => setFaceDown(value, animated: true);
        }

        private void setFaceDown(bool value, bool animated)
        {
            if (faceDown == value && animated)
                return;

            faceDown = value;

            back.ClearTransforms();
            back.FadeTo(value ? 1 : 0, animated ? FLIP_DURATION : 0);

            updateState();
        }

        #endregion

        protected override void PrepareForUse()
        {
            base.PrepareForUse();

            // A card about to be dealt is face down already (see `PrepareDeal`).
            if (!dealing)
                setFaceDown(false, animated: false);

            if (dealing || appearAtOnce)
            {
                ClearTransforms(false, nameof(Alpha));
                Alpha = 1;
            }
            else
                this.FadeIn(DURATION / 2, Easing.OutQuint);

            updateState();
        }

        protected override void FreeAfterUse()
        {
            base.FreeAfterUse();

            Hide();

            // Important to set this to null to handle reuse scenarios correctly, see `Item` implementation.
            item = null;

            PoseInitialised = false;
            inRow = false;
            Lift = 0;
            sink = 0;
            slotOffset = 0;
            positionOffset = Vector2.Zero;
            rotationOffset = 0;
            resetRing();
            StackIndex = -1;
            DealDelay = 0;
            dealing = false;
            appearAtOnce = false;
            LeavingTo = null;
            LeavingOffset = 0;
        }

        protected override bool OnClick(ClickEvent e)
        {
            // Item may be set to null before actual `FreeAfterUse`, as the carousel lets the drawable fade away.
            if (item != null)
                carousel?.Activate(item);

            return true;
        }

        protected override bool OnHover(HoverEvent e)
        {
            updateState();
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            updateState();
            base.OnHoverLost(e);
        }

        private void updateState()
        {
            if (!IsLoaded)
                return;

            bool shown = !faceDown;

            Color4 edgeColour;

            // The selected card is told apart by its lift alone. The keyboard's place is only marked while it is on another card.
            if (shown && KeyboardSelected.Value && !Selected.Value)
                edgeColour = Color4.White;
            else if (shown && IsHovered)
                edgeColour = Color4.White.Opacity(0.55f);
            else
                edgeColour = Color4.White.Opacity(0.1f);

            edge.BorderColour = edgeColour;
            UpdateUnderlay(shown, edgeColour);
        }

        /// <summary>
        /// Called when the card's look changes, for what a card draws in <see cref="Underlay"/> to follow.
        /// </summary>
        /// <param name="faceUp">Whether the card shows its face.</param>
        /// <param name="edgeColour">The colour of the card's edge.</param>
        protected virtual void UpdateUnderlay(bool faceUp, Color4 edgeColour)
        {
        }

        public abstract MenuItem[]? ContextMenuItems { get; }

        /// <summary>
        /// The menu of a card for one difficulty whose mapset has no card of its own in the hand: what can be done with the difficulty,
        /// then with the mapset.
        /// </summary>
        protected static MenuItem[] CreateDifficultyMenu(BeatmapInfo beatmap, ISongSelect? songSelect, BeatmapManager beatmaps)
        {
            if (songSelect == null)
                return Array.Empty<MenuItem>();

            List<MenuItem> items = new List<MenuItem>(songSelect.GetForwardActions(beatmap));

            if (beatmap.BeatmapSet is BeatmapSetInfo beatmapSet)
            {
                items.Add(new OsuMenuItemSpacer());
                items.Add(IntroBeatdropPool.CreateSetMenuItem(beatmaps, beatmapSet));
                items.Add(new OsuMenuItemSpacer());
                items.AddRange(CreateMapsetManagementItems(beatmapSet, songSelect));
            }

            return items.ToArray();
        }

        /// <summary>
        /// The last items of a mapset's menu.
        /// </summary>
        protected static IEnumerable<MenuItem> CreateMapsetManagementItems(BeatmapSetInfo beatmapSet, ISongSelect? songSelect)
        {
            if (beatmapSet.Beatmaps.Any(b => b.Hidden))
                yield return new OsuMenuItem(SongSelectStrings.RestoreAllHidden, MenuItemType.Standard, () => songSelect?.RestoreAllHidden(beatmapSet));

            yield return new OsuMenuItem(CommonStrings.DeleteWithConfirmation, MenuItemType.Destructive, () => songSelect?.Delete(beatmapSet));
        }

        /// <summary>
        /// A dark wash over the top half of the card, for the text that sits there.
        /// </summary>
        protected internal static Drawable CreateScrim() => new FillFlowContainer
        {
            RelativeSizeAxes = Axes.Both,
            Direction = FillDirection.Vertical,
            Children = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Height = 0.26f,
                    Colour = ColourInfo.GradientVertical(scrim_colour.Opacity(0.86f), scrim_colour.Opacity(0.62f)),
                },
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Height = 0.26f,
                    Colour = ColourInfo.GradientVertical(scrim_colour.Opacity(0.62f), scrim_colour.Opacity(0)),
                },
            }
        };

        private static readonly Color4 scrim_colour = Color4Extensions.FromHex(@"080a12");

        #region ICarouselPanel

        private CarouselItem? item;

        public CarouselItem? Item
        {
            get => item;
            set
            {
                if (ReferenceEquals(item, value))
                    return;

                // Without an item the card is on its way out, at the height it had.
                if (value != null)
                    heightOffset = HandGeometry.HeightOffset(idOf(value.Model));

                // If a new item is set and we already have an item, this is a special case of reuse (see `Carousel.updateDisplayedRange`).
                // To keep things simple, assume that we need to do a full refresh.
                if (item != null && value != null)
                {
                    item = value;
                    PrepareForUse();
                }
                else
                    item = value;
            }
        }

        private static Guid idOf(object model) => model switch
        {
            GroupedBeatmapSet set => set.BeatmapSet.ID,
            GroupedBeatmap beatmap => beatmap.Beatmap.ID,
            _ => Guid.Empty,
        };

        public BindableBool Selected { get; } = new BindableBool();
        public BindableBool Expanded { get; } = new BindableBool();
        public BindableBool KeyboardSelected { get; } = new BindableBool();

        public double DrawYPosition { get; set; }

        public virtual void Activated()
        {
            activationFlash.FadeOutFromOne(1000, Easing.OutQuint);
        }

        #endregion
    }
}
