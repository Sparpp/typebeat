// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class RankedPlayStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.RankedPlay";

        /// <summary>
        /// "{0} WPM"
        /// </summary>
        public static LocalisableString Wpm(int wpm) => new TranslatableString(getKey(@"wpm"), @"{0} WPM", wpm);

        /// <summary>
        /// "Target WPM"
        /// </summary>
        public static LocalisableString TargetWpm => new TranslatableString(getKey(@"target_wpm"), @"Target WPM");

        /// <summary>
        /// "Length"
        /// </summary>
        public static LocalisableString Length => new TranslatableString(getKey(@"length"), @"Length");

        /// <summary>
        /// "Refining star difficulty range..."
        /// </summary>
        public static LocalisableString RefiningStarRange => new TranslatableString(getKey(@"refining_star_range"), @"Refining star difficulty range...");

        /// <summary>
        /// "Difficulty range is calculated to suit the two players."
        /// </summary>
        public static LocalisableString StarRangeExplanation => new TranslatableString(getKey(@"star_range_explanation"), @"Difficulty range is calculated to suit the two players.");

        /// <summary>
        /// "Star rating has been decided!"
        /// </summary>
        public static LocalisableString StarRangeDecided => new TranslatableString(getKey(@"star_range_decided"), @"Star rating has been decided!");

        /// <summary>
        /// "Discard Phase"
        /// </summary>
        public static LocalisableString DiscardPhase => new TranslatableString(getKey(@"discard_phase"), @"Discard Phase");

        /// <summary>
        /// "Replace cards from your hand"
        /// </summary>
        public static LocalisableString DiscardCaption => new TranslatableString(getKey(@"discard_caption"), @"Replace cards from your hand");

        /// <summary>
        /// "These are your cards for this match!"
        /// </summary>
        public static LocalisableString DiscardExplanation1 => new TranslatableString(getKey(@"discard_explanation_1"), @"These are your cards for this match!");

        /// <summary>
        /// "When it&#39;s your turn, you can play a card to go head-to-head against your opponent!"
        /// </summary>
        public static LocalisableString DiscardExplanation2 => new TranslatableString(getKey(@"discard_explanation_2"), @"When it's your turn, you can play a card to go head-to-head against your opponent!");

        /// <summary>
        /// "Replace cards ({0})"
        /// </summary>
        public static LocalisableString ReplaceCards(int count) => new TranslatableString(getKey(@"replace_cards"), @"Replace cards ({0})", count);

        /// <summary>
        /// "Keep cards"
        /// </summary>
        public static LocalisableString KeepCards => new TranslatableString(getKey(@"keep_cards"), @"Keep cards");

        /// <summary>
        /// "Pick Phase"
        /// </summary>
        public static LocalisableString PickPhase => new TranslatableString(getKey(@"pick_phase"), @"Pick Phase");

        /// <summary>
        /// "It&#39;s your turn to play a card!"
        /// </summary>
        public static LocalisableString YourTurn => new TranslatableString(getKey(@"your_turn"), @"It's your turn to play a card!");

        /// <summary>
        /// "It&#39;s your turn to pick a song!"
        /// </summary>
        public static LocalisableString YourTurnToPickASong => new TranslatableString(getKey(@"your_turn_to_pick_a_song"), @"It's your turn to pick a song!");

        /// <summary>
        /// "Choose a song"
        /// </summary>
        public static LocalisableString ChooseASong => new TranslatableString(getKey(@"choose_a_song"), @"Choose a song");

        /// <summary>
        /// "This map isn&#39;t on the website, or your copy was changed, so your opponent can&#39;t download it."
        /// </summary>
        public static LocalisableString MapNotOnline => new TranslatableString(getKey(@"map_not_online"), @"This map isn't on the website, or your copy was changed, so your opponent can't download it.");

        /// <summary>
        /// "This song was already played in this match."
        /// </summary>
        public static LocalisableString SongAlreadyPlayed => new TranslatableString(getKey(@"song_already_played"), @"This song was already played in this match.");

        /// <summary>
        /// "Waiting for your opponent..."
        /// </summary>
        public static LocalisableString WaitingForOpponent => new TranslatableString(getKey(@"waiting_for_opponent"), @"Waiting for your opponent...");

        /// <summary>
        /// "{0}&#39;s pick"
        /// </summary>
        public static LocalisableString UsersPick(string username) => new TranslatableString(getKey(@"users_pick"), @"{0}'s pick", username);

        /// <summary>
        /// "Play"
        /// </summary>
        public static LocalisableString PlayCard => new TranslatableString(getKey(@"play_card"), @"Play");

        /// <summary>
        /// "Gameplay"
        /// </summary>
        public static LocalisableString Gameplay => new TranslatableString(getKey(@"gameplay"), @"Gameplay");

        /// <summary>
        /// "Gameplay is in progress..."
        /// </summary>
        public static LocalisableString GameplayInProgress => new TranslatableString(getKey(@"gameplay_in_progress"), @"Gameplay is in progress...");

        /// <summary>
        /// "Last Stand!"
        /// </summary>
        public static LocalisableString LastStand => new TranslatableString(getKey(@"last_stand"), @"Last Stand!");

        /// <summary>
        /// "{0}x damage"
        /// </summary>
        public static LocalisableString DamageMultiplier(string multiplier) => new TranslatableString(getKey(@"damage_multiplier"), @"{0}x damage", multiplier);

        /// <summary>
        /// "Missing Beatmap"
        /// </summary>
        public static LocalisableString MissingBeatmap => new TranslatableString(getKey(@"missing_beatmap"), @"Missing Beatmap");

        /// <summary>
        /// "Downloading... ({0})"
        /// </summary>
        public static LocalisableString DownloadingBeatmap(LocalisableString progress) => new TranslatableString(getKey(@"downloading_beatmap"), @"Downloading... ({0})", progress);

        /// <summary>
        /// "Importing..."
        /// </summary>
        public static LocalisableString ImportingBeatmap => new TranslatableString(getKey(@"importing_beatmap"), @"Importing...");

        /// <summary>
        /// "Away"
        /// </summary>
        public static LocalisableString Away => new TranslatableString(getKey(@"away"), @"Away");

        /// <summary>
        /// "{0} and {1}"
        /// </summary>
        public static LocalisableString Teammates(string first, string second) => new TranslatableString(getKey(@"teammates"), @"{0} and {1}", first, second);

        /// <summary>
        /// "Results"
        /// </summary>
        public static LocalisableString Results => new TranslatableString(getKey(@"results"), @"Results");

        /// <summary>
        /// "Round {0}"
        /// </summary>
        public static LocalisableString Round(int round) => new TranslatableString(getKey(@"round"), @"Round {0}", round);

        /// <summary>
        /// "Damage"
        /// </summary>
        public static LocalisableString Damage => new TranslatableString(getKey(@"damage"), @"Damage");

        /// <summary>
        /// "multiplier"
        /// </summary>
        public static LocalisableString Multiplier => new TranslatableString(getKey(@"multiplier"), @"multiplier");

        /// <summary>
        /// "bonus"
        /// </summary>
        public static LocalisableString Bonus => new TranslatableString(getKey(@"bonus"), @"bonus");

        /// <summary>
        /// "VICTORY"
        /// </summary>
        public static LocalisableString Victory => new TranslatableString(getKey(@"victory"), @"VICTORY");

        /// <summary>
        /// "DEFEAT"
        /// </summary>
        public static LocalisableString Defeat => new TranslatableString(getKey(@"defeat"), @"DEFEAT");

        /// <summary>
        /// "DRAW"
        /// </summary>
        public static LocalisableString Draw => new TranslatableString(getKey(@"draw"), @"DRAW");

        /// <summary>
        /// "Play again"
        /// </summary>
        public static LocalisableString PlayAgain => new TranslatableString(getKey(@"play_again"), @"Play again");

        /// <summary>
        /// "Waiting for the host..."
        /// </summary>
        public static LocalisableString WaitingForHost => new TranslatableString(getKey(@"waiting_for_host"), @"Waiting for the host...");

        /// <summary>
        /// "Quit"
        /// </summary>
        public static LocalisableString Quit => new TranslatableString(getKey(@"quit"), @"Quit");

        /// <summary>
        /// "Forfeit"
        /// </summary>
        public static LocalisableString Forfeit => new TranslatableString(getKey(@"forfeit"), @"Forfeit");

        /// <summary>
        /// "won"
        /// </summary>
        public static LocalisableString Won => new TranslatableString(getKey(@"won"), @"won");

        /// <summary>
        /// "lost"
        /// </summary>
        public static LocalisableString Lost => new TranslatableString(getKey(@"lost"), @"lost");

        /// <summary>
        /// "Forfeit this Versus match?"
        /// </summary>
        public static LocalisableString ForfeitConfirmation => new TranslatableString(getKey(@"forfeit_confirmation"), @"Forfeit this Versus match?");

        /// <summary>
        /// "Difficulty range is calculated to suit all four players."
        /// </summary>
        public static LocalisableString StarRangeExplanationTeams => new TranslatableString(getKey(@"star_range_explanation_teams"), @"Difficulty range is calculated to suit all four players.");

        /// <summary>
        /// "When it&#39;s your team&#39;s turn, you two choose a card to play against the other team!"
        /// </summary>
        public static LocalisableString DiscardExplanation2Teams => new TranslatableString(getKey(@"discard_explanation_2_teams"), @"When it's your team's turn, you two choose a card to play against the other team!");

        /// <summary>
        /// "You share these cards with {0}. Those either of you marks are replaced once you have both confirmed."
        /// </summary>
        public static LocalisableString DiscardHint(string teammate) => new TranslatableString(getKey(@"discard_hint"), @"You share these cards with {0}. Those either of you marks are replaced once you have both confirmed.", teammate);

        /// <summary>
        /// "Vote for a card with {0}. If you both choose the same one it is played, otherwise one of the two at random."
        /// </summary>
        public static LocalisableString VoteHint(string teammate) => new TranslatableString(getKey(@"vote_hint"), @"Vote for a card with {0}. If you both choose the same one it is played, otherwise one of the two at random.", teammate);

        /// <summary>
        /// "{0} is away, so you decide alone."
        /// </summary>
        public static LocalisableString TeammateAway(string teammate) => new TranslatableString(getKey(@"teammate_away"), @"{0} is away, so you decide alone.", teammate);

        /// <summary>
        /// "{0} has confirmed"
        /// </summary>
        public static LocalisableString TeammateConfirmed(string teammate) => new TranslatableString(getKey(@"teammate_confirmed"), @"{0} has confirmed", teammate);

        /// <summary>
        /// "{0} has voted"
        /// </summary>
        public static LocalisableString TeammateVoted(string teammate) => new TranslatableString(getKey(@"teammate_voted"), @"{0} has voted", teammate);

        /// <summary>
        /// "Waiting for {0}..."
        /// </summary>
        public static LocalisableString WaitingForTeammate(string teammate) => new TranslatableString(getKey(@"waiting_for_teammate"), @"Waiting for {0}...", teammate);

        /// <summary>
        /// "Waiting for the other team..."
        /// </summary>
        public static LocalisableString WaitingForOtherTeam => new TranslatableString(getKey(@"waiting_for_other_team"), @"Waiting for the other team...");

        /// <summary>
        /// "It&#39;s your team&#39;s turn!"
        /// </summary>
        public static LocalisableString YourTeamsTurn => new TranslatableString(getKey(@"your_teams_turn"), @"It's your team's turn!");

        /// <summary>
        /// "Vote"
        /// </summary>
        public static LocalisableString Vote => new TranslatableString(getKey(@"vote"), @"Vote");

        /// <summary>
        /// "Leave match"
        /// </summary>
        public static LocalisableString LeaveMatch => new TranslatableString(getKey(@"leave_match"), @"Leave match");

        /// <summary>
        /// "Leave this match? {0} plays on, and you can join again while it runs."
        /// </summary>
        public static LocalisableString LeaveConfirmation(string teammate) => new TranslatableString(getKey(@"leave_confirmation"), @"Leave this match? {0} plays on, and you can join again while it runs.", teammate);

        /// <summary>
        /// "Forfeit ({0} of 2 agreed)"
        /// </summary>
        public static LocalisableString ForfeitTogether(int agreed) => new TranslatableString(getKey(@"forfeit_together"), @"Forfeit ({0} of 2 agreed)", agreed);

        /// <summary>
        /// "Ask {0} to forfeit? The match ends once you both agree."
        /// </summary>
        public static LocalisableString ForfeitTogetherConfirmation(string teammate) => new TranslatableString(getKey(@"forfeit_together_confirmation"), @"Ask {0} to forfeit? The match ends once you both agree.", teammate);

        /// <summary>
        /// "{0} wants to forfeit. Agree and end the match?"
        /// </summary>
        public static LocalisableString ForfeitAgreeConfirmation(string teammate) => new TranslatableString(getKey(@"forfeit_agree_confirmation"), @"{0} wants to forfeit. Agree and end the match?", teammate);

        /// <summary>
        /// "{0} wants to forfeit (1 of 2 agreed)"
        /// </summary>
        public static LocalisableString TeammateWantsToForfeit(string teammate) => new TranslatableString(getKey(@"teammate_wants_to_forfeit"), @"{0} wants to forfeit (1 of 2 agreed)", teammate);

        /// <summary>
        /// "You want to forfeit (1 of 2 agreed)"
        /// </summary>
        public static LocalisableString YouWantToForfeit => new TranslatableString(getKey(@"you_want_to_forfeit"), @"You want to forfeit (1 of 2 agreed)");

        /// <summary>
        /// "{0} and {1}&#39;s pick"
        /// </summary>
        public static LocalisableString TeamsPick(string username, string teammate) => new TranslatableString(getKey(@"teams_pick"), @"{0} and {1}'s pick", username, teammate);

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
