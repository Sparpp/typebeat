// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.IO;
using System.Linq;
using System.Text;
using typebeat.Game.Beatmaps;
using typebeat.Game.IO;
using typebeat.Game.Rulesets;
using Decoder = typebeat.Game.Beatmaps.Formats.Decoder;

namespace typebeat.Game.Screens.Edit
{
    /// <summary>
    /// Undo/redo handler for rulesets that persist beatmaps in a native on-disk text format
    /// (<see cref="Ruleset.CanEncodeToNativeFormat"/>) rather than the legacy <c>.osu</c> format.
    /// Each state is a full serialisation of the beatmap; restoring decodes that text and replaces
    /// the editor's hit objects wholesale. This avoids the legacy line-diff patcher, which only
    /// understands the <c>[HitObjects]</c> section and would silently ignore custom sections.
    /// Appropriate because such maps are small (tens of objects), so a full re-decode is cheap.
    /// </summary>
    public partial class RulesetBeatmapChangeHandler : EditorChangeHandler
    {
        private readonly EditorBeatmap editorBeatmap;
        private readonly Ruleset ruleset;

        public RulesetBeatmapChangeHandler(EditorBeatmap editorBeatmap, Ruleset ruleset)
        {
            this.editorBeatmap = editorBeatmap;
            this.ruleset = ruleset;

            editorBeatmap.TransactionBegan += BeginChange;
            editorBeatmap.TransactionEnded += EndChange;
            editorBeatmap.SaveStateTriggered += SaveState;
        }

        protected override void WriteCurrentStateToStream(MemoryStream stream) => WriteState(ruleset, editorBeatmap, stream);

        protected override void ApplyStateChange(byte[] previousState, byte[] newState) => ApplyState(editorBeatmap, newState);

        /// <summary>
        /// Writes the editor's map as one undo state: the ruleset's native encoding of it.
        /// </summary>
        public static void WriteState(Ruleset ruleset, EditorBeatmap editorBeatmap, Stream stream)
        {
            using (var sw = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                ruleset.EncodeToNativeFormat(editorBeatmap, editorBeatmap.Storyboard, sw);
        }

        /// <summary>
        /// Puts an undo state (<see cref="WriteState"/>) onto the editor's map. Inside one change of the map, so outside an
        /// undo or redo it is itself one undoable change (how a review gives back the edits it held).
        /// </summary>
        /// <param name="editorBeatmap">The editor's map.</param>
        /// <param name="state">The state, as <see cref="WriteState"/> wrote it.</param>
        /// <param name="withEditorSettings">Whether the editor's own setting that the file stores, the grid's beat divisor, comes
        /// back too. An undo leaves it alone, since changing the grid is not a change of the map (backlog 507), and undoing a
        /// lyric edit should not move it; edits a review held take it back, so the map comes back exactly as it was held.</param>
        /// <param name="chartOnly">Whether the song metadata, lyric font, difficulty name, review edits and bookmarks stay as they are, since the
        /// server refuses a set whose difficulties disagree on the song.</param>
        public static void ApplyState(EditorBeatmap editorBeatmap, byte[] state, bool withEditorSettings = false, bool chartOnly = false)
        {
            var decoded = readBeatmap(editorBeatmap, state);

            editorBeatmap.BeginChange();

            // Keep the shared control-point collection alive for clock and timeline subscribers.
            editorBeatmap.ControlPointInfo.Clear();
            foreach (var point in EditorBeatmap.ConvertControlPoints(decoded.ControlPointInfo).AllControlPoints)
                editorBeatmap.ControlPointInfo.Add(point.Time, point);

            editorBeatmap.Clear();
            editorBeatmap.AddRange(decoded.HitObjects.ToArray());

            // The native encoder captures every beatmap-level field the mapper edits as text (metadata, difficulty name,
            // lyric font, preview time, audio lead-in) into every state, so a state must put all of them back. Otherwise an
            // edit to one is silently unreverted by undo (and HasUnsavedChanges goes stale), and edits a review held come back
            // only in part: an edit to the tags alone came back as nothing at all, reading as no unsaved change.
            //
            // Left as the editor has them are the fields saved the moment they change, of which an older state can only hold
            // an outdated value:
            // - the RESOURCE files (audio, background, video and its offset). The setup screen's resource flow copies a
            //   new file into the set, DELETES the file the old name pointed at, and saves at once. Restoring an older
            //   state's name would point the map at a file that no longer exists, breaking its audio (or background) as
            //   collateral damage of undoing some unrelated lyric edit;
            // - the audio gain, which is saved to every difficulty as the slider is released, and heard at once;
            // - the online ids, which only an upload gives.
            // The lyric font FILE is not among them: bundling or dropping one saves and reloads the editor, which starts a
            // new undo history, so no state of this editor names a font file that has since gone.
            var target = decoded.BeatmapInfo.Metadata;

            if (!chartOnly)
            {
                var current = editorBeatmap.Metadata;

                current.Artist = target.Artist;
                current.ArtistUnicode = target.ArtistUnicode;
                current.Title = target.Title;
                current.TitleUnicode = target.TitleUnicode;
                current.Author.Username = target.Author.Username;
                current.Source = target.Source;
                current.Tags = target.Tags;
                current.Languages = target.Languages;
                current.LyricFont = target.LyricFont;
                current.LyricFontFile = target.LyricFontFile;

                editorBeatmap.BeatmapInfo.DifficultyName = decoded.BeatmapInfo.DifficultyName;
                editorBeatmap.ReviewEdits = decoded.ReviewEdits;

                if (!editorBeatmap.Bookmarks.SequenceEqual(decoded.Bookmarks))
                    editorBeatmap.Bookmarks.ReplaceRange(0, editorBeatmap.Bookmarks.Count, decoded.Bookmarks);
            }

            editorBeatmap.PreviewTime.Value = target.PreviewTime;
            editorBeatmap.AudioLeadIn = decoded.AudioLeadIn;
            editorBeatmap.IntroBeatdrop.Value = decoded.IntroBeatdropTime;
            editorBeatmap.FreestyleColour.Value = decoded.FreestyleColour;

            if (withEditorSettings)
                editorBeatmap.SetBeatDivisor(decoded.BeatmapInfo.BeatDivisor);

            editorBeatmap.EndChange();
        }

        /// <summary>Whether the editor's map already has the chart of <paramref name="state"/>.</summary>
        public static bool HasChart(Ruleset ruleset, EditorBeatmap editorBeatmap, byte[] state)
        {
            // on a copy, as on the map itself it could add an undo state (when only the grid was changed since the last one).
            var copy = new EditorBeatmap(Snapshot(ruleset, editorBeatmap));
            byte[] before = encode();

            ApplyState(copy, state, chartOnly: true);
            return encode().SequenceEqual(before);

            byte[] encode()
            {
                using (var stream = new MemoryStream())
                {
                    WriteState(ruleset, copy, stream);
                    return stream.ToArray();
                }
            }
        }

        /// <summary>
        /// A copy of the editor's map as it stands, unsaved edits included, decoded from its native encoding as a saved map is
        /// read: not yet converted, and sharing nothing with the editor.
        /// </summary>
        public static IBeatmap Snapshot(Ruleset ruleset, EditorBeatmap editorBeatmap)
        {
            using (var stream = new MemoryStream())
            {
                WriteState(ruleset, editorBeatmap, stream);
                return readBeatmap(editorBeatmap, stream.ToArray());
            }
        }

        private static IBeatmap readBeatmap(EditorBeatmap editorBeatmap, byte[] state)
        {
            using (var stream = new MemoryStream(state))
            using (var reader = new LineBufferedReader(stream, true))
            {
                // The native decoder produces the ruleset's own hit objects directly (no conversion
                // needed); EditorBeatmap.AddRange re-applies defaults, rebuilding nested objects.
                var decoded = Decoder.GetDecoder<Beatmap>(reader).Decode(reader);
                decoded.BeatmapInfo.Ruleset = editorBeatmap.BeatmapInfo.Ruleset;
                return decoded;
            }
        }
    }
}
