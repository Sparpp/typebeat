// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// How a reviewer's own copy compares with the upload (backlog 557, D.1): the same, unsaved changes only, changed, or
    /// outdated (by the listing's upload history, or by a base record on a server without one), with the version an outdated
    /// copy is of and where saved edits started from; and which base records a listing writes.
    /// </summary>
    [TestFixture]
    public class ReviewLocalCopyClassifierTest
    {
        private const int round = 4;

        private const long normal_id = 7101;
        private const long hard_id = 7102;

        private const string normal_md5 = "0123456789abcdef0123456789abcdef";
        private const string hard_md5 = "fedcba9876543210fedcba9876543210";
        private const string edited_md5 = "11111111111111111111111111111111";
        private const string old_md5 = "22222222222222222222222222222222";

        private const string normal_sha = "aaaa";
        private const string hard_sha = "bbbb";
        private const string old_sha = "cccc";

        [Test]
        public void EverythingTheUploadIsTheSame()
            => Assert.That(classify(own()), Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Same)));

        [Test]
        public void UnsavedEditsOnTheUploadAreUnsavedChanges()
            => Assert.That(classify(own(), unsaved: true), Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.UnsavedChanges)));

        [Test]
        public void ASavedEditIsChanged()
        {
            Assert.Multiple(() =>
            {
                Assert.That(classify(own(normalMd5: edited_md5)), Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Changed, Base: ReviewChangesBase.Unknown)),
                    "never seen unedited");

                // Seen as this upload before it was edited.
                Assert.That(classify(own(normalMd5: edited_md5), bases: baseOf(normal_md5, round)),
                    Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Changed, Base: ReviewChangesBase.Current)));

                // A record of the current version whose file is not the upload's: nothing to go by.
                Assert.That(classify(own(normalMd5: edited_md5), bases: baseOf(old_md5, round)),
                    Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Changed, Base: ReviewChangesBase.Unknown)));
            });
        }

        [Test]
        public void EditsMadeOnAnOlderUploadSaySo()
            => Assert.That(classify(own(normalMd5: edited_md5), bases: baseOf(old_md5, 2)),
                Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Changed, Base: ReviewChangesBase.Older, BaseVersion: 2)));

        [Test]
        public void AnEarlierUploadIsOutdatedByTheHistory()
        {
            // Its file was carried by version 2 and by a stem cut (version 3, above that round): it is the newest that counts.
            var history = new[] { (round, normal_sha), (round, hard_sha), (3, old_sha), (2, old_sha) };

            Assert.That(classify(own(normalMd5: old_md5, normalSha: old_sha), history: history),
                Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Outdated, 3)));
        }

        [Test]
        public void TheChecksumComesBeforeTheHistory()
        {
            // The file is the upload's, though the history also lists it under older versions (kept from one to the next).
            var history = new[] { (round, normal_sha), (round, hard_sha), (2, normal_sha) };

            Assert.That(classify(own(), history: history), Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Same)));
        }

        [Test]
        public void TheHistoryIsMatchedInAnyCase()
            => Assert.That(classify(own(normalMd5: old_md5, normalSha: "CCCC"), history: new[] { (2, old_sha) }),
                Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Outdated, 2)));

        [Test]
        public void ABaseRecordFindsAnEarlierUploadWithoutHistory()
        {
            Assert.Multiple(() =>
            {
                Assert.That(classify(own(normalMd5: old_md5), bases: baseOf(old_md5, 2)), Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Outdated, 2)));

                // Recorded at the current version, the file cannot be an earlier upload.
                Assert.That(classify(own(normalMd5: old_md5), bases: baseOf(old_md5, round)).State, Is.EqualTo(ReviewLocalCopy.Changed));
            });
        }

        [Test]
        public void AMissingDifficultyIsOutdated()
            => Assert.That(classify(new List<BeatmapInfo> { beatmap(normal_id, "Normal", normal_md5, normal_sha) }),
                Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Outdated)));

        [Test]
        public void ADifficultyThatLostItsIdIsFoundByName()
        {
            Assert.Multiple(() =>
            {
                // Edited, it is found by its name.
                Assert.That(classify(new List<BeatmapInfo> { beatmap(normal_id, "Normal", normal_md5, normal_sha), beatmap(-1, "Hard", edited_md5, hard_sha) }).State,
                    Is.EqualTo(ReviewLocalCopy.Changed));

                // The upload byte for byte, but no flag can name it without its id: the review happens on the review copy, as it
                // does for a difficulty that is missing.
                Assert.That(classify(new List<BeatmapInfo> { beatmap(normal_id, "Normal", normal_md5, normal_sha), beatmap(-1, "Hard", hard_md5, hard_sha) }),
                    Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Outdated)));
            });
        }

        [Test]
        public void ANameIsNotTakenFromAnotherListedDifficulty()
        {
            // Hard's name on the normal difficulty's file: it is the normal difficulty, and Hard is missing.
            var mine = new List<BeatmapInfo> { beatmap(normal_id, "Hard", normal_md5, normal_sha) };

            Assert.That(classify(mine), Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Outdated)));
        }

        [Test]
        public void ChangedComesBeforeOutdatedAndPointsAtItsVersion()
            => Assert.That(classify(own(normalMd5: edited_md5, hardMd5: old_md5, hardSha: old_sha), history: new[] { (2, old_sha) }),
                Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Changed, Base: ReviewChangesBase.Older, BaseVersion: 2)));

        [Test]
        public void OutdatedComesBeforeUnsavedChanges()
            => Assert.That(classify(own(hardMd5: old_md5, hardSha: old_sha), unsaved: true, history: new[] { (2, old_sha) }),
                Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Outdated, 2)));

        [Test]
        public void AnOutdatedCopyIsAsOldAsItsOldestDifficulty()
        {
            // Normal was kept from version 2 to 3; Hard was replaced in 3, and the reviewer still has its version 2.
            var history = new[] { (round, normal_sha), (round, hard_sha), (3, old_sha), (2, old_sha), (2, "dddd") };

            Assert.That(classify(own(normalMd5: old_md5, normalSha: old_sha, hardMd5: "33333333333333333333333333333333", hardSha: "dddd"), history: history),
                Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Outdated, 2)));
        }

        [Test]
        public void BasesAreRecordedForTheUploadAndForEarlierUploadsOnly()
        {
            var listing = createListing(new[] { (2, old_sha) });
            var records = new Dictionary<long, ReviewBaseRecord>
            {
                [hard_id] = new ReviewBaseRecord(old_md5, old_sha, 2),
            };

            // Normal is the upload; Hard is an earlier upload by the history.
            Assert.That(ReviewLocalCopyClassifier.UpdateBases(listing, own(hardMd5: old_md5, hardSha: old_sha.ToUpperInvariant()), ReviewLocalCopyClassifier.HistoryOf(listing), records),
                Is.True);
            Assert.That(records, Is.EquivalentTo(new Dictionary<long, ReviewBaseRecord>
            {
                [normal_id] = new ReviewBaseRecord(normal_md5, normal_sha, round),
                [hard_id] = new ReviewBaseRecord(old_md5, old_sha, 2),
            }));

            // Edited since: each keeps the record of where it started.
            Assert.That(ReviewLocalCopyClassifier.UpdateBases(listing, own(normalMd5: edited_md5, hardMd5: edited_md5), ReviewLocalCopyClassifier.HistoryOf(listing), records),
                Is.False);
            Assert.That(records[normal_id], Is.EqualTo(new ReviewBaseRecord(normal_md5, normal_sha, round)));
        }

        private static ReviewLocalCopyResult classify(IList<BeatmapInfo> mine, bool unsaved = false, (int Version, string Sha)[]? history = null,
                                                      Dictionary<long, ReviewBaseRecord>? bases = null)
        {
            var listing = createListing(history);
            return ReviewLocalCopyClassifier.Classify(listing, mine, unsaved, ReviewLocalCopyClassifier.HistoryOf(listing), bases);
        }

        private static APIMapReviewList createListing((int Version, string Sha)[]? history)
        {
            var listing = new APIMapReviewList
            {
                SetId = 7001,
                OwnerId = 55,
                Reviewable = true,
                VersionNo = round,
                Beatmaps =
                {
                    new APIMapReviewBeatmap { Id = normal_id, Version = "Normal", Checksum = normal_md5 },
                    new APIMapReviewBeatmap { Id = hard_id, Version = "Hard", Checksum = hard_md5 },
                },
            };

            if (history != null)
            {
                listing.OsuHistory = new List<APIMapReviewOsuVersion>();

                foreach (var (version, sha) in history)
                    listing.OsuHistory.Add(new APIMapReviewOsuVersion { VersionNo = version, Sha256 = sha });
            }

            return listing;
        }

        private static List<BeatmapInfo> own(string normalMd5 = normal_md5, string normalSha = normal_sha, string hardMd5 = hard_md5, string hardSha = hard_sha)
            => new List<BeatmapInfo>
            {
                beatmap(normal_id, "Normal", normalMd5, normalSha),
                beatmap(hard_id, "Hard", hardMd5, hardSha),
            };

        private static BeatmapInfo beatmap(long id, string name, string md5, string sha) => new BeatmapInfo
        {
            OnlineID = (int)id,
            DifficultyName = name,
            MD5Hash = md5,
            Hash = sha,
        };

        private static Dictionary<long, ReviewBaseRecord> baseOf(string md5, int version) => new Dictionary<long, ReviewBaseRecord>
        {
            [normal_id] = new ReviewBaseRecord(md5, string.Empty, version),
        };
    }
}
