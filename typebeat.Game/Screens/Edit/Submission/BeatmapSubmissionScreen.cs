// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Development;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Threading;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Drawables.Cards;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.IO.Archives;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens.Edit.History;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Screens.Select;
using osuTK;

namespace typebeat.Game.Screens.Edit.Submission
{
    public partial class BeatmapSubmissionScreen : OsuScreen
    {
        private BeatmapSubmissionOverlay overlay = null!;

        public override bool DisallowExternalBeatmapRulesetChanges => true;

        protected override bool InitialBackButtonVisibility => false;

        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Aquamarine);

        [Resolved]
        private RealmAccess realmAccess { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private OsuConfigManager configManager { get; set; } = null!;

        [Resolved]
        private OsuGame? game { get; set; }

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Cached]
        private BeatmapSubmissionSettings settings { get; }

        private readonly EditorReviewSession? reviewSession;

        private Container submissionProgress = null!;
        private SubmissionStageProgress exportStep = null!;
        private SubmissionStageProgress createSetStep = null!;
        private SubmissionStageProgress uploadStep = null!;
        private SubmissionStageProgress updateStep = null!;
        private FillFlowContainer notes = null!;
        private RoundedButton getLatestButton = null!;
        private Container successContainer = null!;
        private Container flashLayer = null!;

        private uint? beatmapSetId;
        private MemoryStream? beatmapPackageStream;
        private SubmissionBeatmapExporter? submissionExporter;
        private IReadOnlySet<string> filesInUse = new HashSet<string>();

        /// <summary>The files of the version online that this copy lacks and the submit leaves there (<see cref="SubmissionBeatmapExporter.MissingLocally"/>).</summary>
        private readonly HashSet<(string Filename, string Sha256)> filesKeptOnline = new HashSet<(string Filename, string Sha256)>();

        /// <summary>
        /// The online version the local copy came from, 0 if unknown. Read once, when a submit begins.
        /// </summary>
        private int baseVersionNo;

        /// <summary>
        /// The files that were online when the first request was answered.
        /// </summary>
        private HashSet<(string Filename, string Sha256)> filesBefore = [];

        /// <summary>
        /// Whether the submit already restarted itself once (<see cref="refusedAsBehind"/>).
        /// </summary>
        private bool begunAgain;

        /// <summary>
        /// The online IDs of the set's difficulties, as the first request was answered.
        /// </summary>
        private int[] onlineIds = [];

        /// <summary>
        /// The files online once what a collaborator sends is there. Null in the owner's submit, which sends a whole package.
        /// </summary>
        private HashSet<(string Filename, string Sha256)>? filesOfCollaborator;

        /// <summary>
        /// The online IDs of the difficulties given to others, in a collaborator's submit.
        /// </summary>
        private IReadOnlySet<int> given = new HashSet<int>();

        private ProgressNotification? exportProgressNotification;
        private ProgressNotification? updateProgressNotification;

        /// <summary>
        /// Builds a fresh request for one package-upload attempt. An <see cref="APIRequest"/> is single-use,
        /// so a retry has to construct a new one from the same in-memory inputs rather than requeue the old one.
        /// </summary>
        private Func<APIUploadRequest>? uploadRequestFactory;

        /// <summary>
        /// The request of the attempt currently in flight, used to gate completion handlers on request identity:
        /// <see cref="APIRequest.Cancel"/> runs the same failure path a real failure does, so a stale or
        /// cancelled attempt's handlers must not be allowed to touch the current one.
        /// </summary>
        private APIUploadRequest? activeUploadRequest;

        /// <summary>
        /// Assembles the same payload the single-request upload sends, for the chunked fallback to send in
        /// pieces. Only run once the direct upload has failed, because most submissions never need it.
        /// </summary>
        private ChunkedPackageUpload.DeferredPayload? deferredSessionPayload;

        /// <summary>
        /// The payload <see cref="deferredSessionPayload"/> built, kept so a resumed session sends the very
        /// same bytes (session creation is idempotent on their SHA-256).
        /// </summary>
        private ChunkedPackageUpload.UploadPayload? uploadSessionPayload;

        /// <summary>
        /// The chunked upload session in flight, if the direct upload has already been fallen back from.
        /// Identity-gated for the same reason <see cref="activeUploadRequest"/> is.
        /// </summary>
        private ChunkedPackageUpload? chunkedUpload;

        /// <summary>
        /// The failure that ended the last chunked upload session, if one has been tried.
        /// </summary>
        /// <remarks>
        /// Kept because the direct ladder resumes after a chunked session fails, so the failure the user
        /// eventually sees comes from a DIRECT attempt while the diagnosis lives in this one: the chunked
        /// flow is the arm that knows how far the upload actually got.
        /// </remarks>
        private Exception? lastChunkedFailure;

        /// <summary>
        /// Chunked upload sessions restarted since the upload last got further, capped by
        /// <see cref="UploadRetryPolicy.MAX_CHUNKED_RESUMES"/>.
        /// </summary>
        private int chunkedResumes;

        /// <summary>
        /// The most chunks the server has confirmed over all the sessions of this submission. A session that could not
        /// be reattached knows nothing of the chunks its predecessors got in.
        /// </summary>
        private int mostHeldChunks;

        /// <summary>
        /// The confirmed chunk count last written into the upload step's note, or -1 for none written
        /// for the session in flight. Kept so a 905 chunk upload does not rebuild that text once per
        /// confirmation, which with a window of concurrent chunks is a dozen a second.
        /// </summary>
        private int notedChunks = -1;

        private int uploadAttempt;
        private ScheduledDelegate? uploadRetryDelegate;
        private bool exiting;

        private Live<BeatmapSetInfo>? importedSet;

        private Sample completedSample = null!;

        /// <param name="reviewSession">The editor's, which can know whose map it is before the submit does.</param>
        public BeatmapSubmissionScreen(EditorReviewSession? reviewSession = null)
        {
            this.reviewSession = reviewSession;
            settings = new BeatmapSubmissionSettings { OwnerId = (int)(reviewSession?.List?.OwnerId ?? 0) };
        }

        [BackgroundDependencyLoader]
        private void load(AudioManager audio)
        {
            AddRangeInternal(new Drawable[]
            {
                overlay = new BeatmapSubmissionOverlay(),
                submissionProgress = new Container
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    AutoSizeDuration = 400,
                    AutoSizeEasing = Easing.OutQuint,
                    Alpha = 0,
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Width = 0.6f,
                    Masking = true,
                    CornerRadius = 10,
                    Children = new Drawable[]
                    {
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = colourProvider.Background5,
                        },
                        new FillFlowContainer
                        {
                            RelativeSizeAxes = Axes.X,
                            AutoSizeAxes = Axes.Y,
                            Direction = FillDirection.Vertical,
                            Padding = new MarginPadding(20),
                            Spacing = new Vector2(5),
                            Children = new Drawable[]
                            {
                                createSetStep = new SubmissionStageProgress
                                {
                                    StageDescription = BeatmapSubmissionStrings.Preparing,
                                    StageIndex = 0,
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                },
                                exportStep = new SubmissionStageProgress
                                {
                                    StageDescription = BeatmapSubmissionStrings.Exporting,
                                    StageIndex = 1,
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                },
                                uploadStep = new SubmissionStageProgress
                                {
                                    StageDescription = BeatmapSubmissionStrings.Uploading,
                                    StageIndex = 2,
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                },
                                updateStep = new SubmissionStageProgress
                                {
                                    StageDescription = BeatmapSubmissionStrings.Finishing,
                                    StageIndex = 3,
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                },
                                notes = new FillFlowContainer
                                {
                                    RelativeSizeAxes = Axes.X,
                                    AutoSizeAxes = Axes.Y,
                                    Direction = FillDirection.Vertical,
                                    Spacing = new Vector2(5),
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                },
                                getLatestButton = new RoundedButton
                                {
                                    Text = VersionHistoryStrings.GetLatest,
                                    Width = 200,
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                    Alpha = 0,
                                    Action = getLatest,
                                },
                                successContainer = new Container
                                {
                                    Padding = new MarginPadding(20),
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                    AutoSizeAxes = Axes.Both,
                                    CornerRadius = BeatmapCard.CORNER_RADIUS,
                                    Child = flashLayer = new Container
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Masking = true,
                                        CornerRadius = BeatmapCard.CORNER_RADIUS,
                                        Depth = float.MinValue,
                                        Alpha = 0,
                                        Child = new Box
                                        {
                                            RelativeSizeAxes = Axes.Both,
                                        }
                                    }
                                },
                            }
                        }
                    }
                }
            });

            overlay.State.BindValueChanged(_ =>
            {
                if (overlay.State.Value == Visibility.Hidden)
                {
                    if (!overlay.Completed)
                    {
                        allowExit();
                        this.Exit();
                    }
                    else
                    {
                        submissionProgress.FadeIn(200, Easing.OutQuint);
                        createBeatmapSet();
                    }
                }
            });

            completedSample = audio.Samples.Get(@"UI/bss-complete");

            if (Beatmap.Value.BeatmapSetInfo.OnlineID > 0)
            {
                var req = new GetBeatmapSetRequest(Beatmap.Value.BeatmapSetInfo.OnlineID);
                api.Queue(req);
                settings.LatestOnlineStateRequest = req;
            }

            // the song of somebody else's map is not the player's to choose.
            if (settings.IsOfAnother(api.LocalUser.Value.OnlineID))
                return;

            // Asked for already here so that the songs are usually there by the time the settings step shows.
            var set = Beatmap.Value.BeatmapSetInfo;
            settings.RequestSongOffer(api, FindSongsRequest.ForMap(set.OnlineID > 0 ? set.OnlineID : null, set.Metadata,
                SubmissionLyrics.Read(set, storage.GetStorageForDirectory(@"files"))));
        }

        private void createBeatmapSet()
        {
            bool beatmapHasOnlineId = Beatmap.Value.BeatmapSetInfo.OnlineID > 0;

            baseVersionNo = realmAccess.Run(r =>
            {
                // the update thread's realm can still be from before a write elsewhere.
                r.Refresh();
                return r.Find<BeatmapSetInfo>(Beatmap.Value.BeatmapSetInfo.ID)?.OnlineVersionNo;
            }) ?? 0;

            PutBeatmapSetRequest createRequest;

            if (beatmapHasOnlineId)
            {
                var keep = Beatmap.Value.BeatmapSetInfo.Beatmaps.Where(b => b.OnlineID > 0).Select(b => (uint)b.OnlineID);
                int create = Beatmap.Value.BeatmapSetInfo.Beatmaps.Count(b => b.OnlineID <= 0);

                // only the owner can add or remove a difficulty.
                if (settings.IsOfAnother(api.LocalUser.Value.OnlineID))
                {
                    keep = keep.Union(settings.LatestOnlineStateRequest?.Response?.Beatmaps.Select(b => (uint)b.OnlineID) ?? []);
                    create = 0;
                }

                createRequest = PutBeatmapSetRequest.UpdateExisting((uint)Beatmap.Value.BeatmapSetInfo.OnlineID, keep, (uint)create, settings);
                log($"Updating existing beatmap set (id:{createRequest.BeatmapSetID} beatmapsToKeep:[{string.Join(",", createRequest.BeatmapsToKeep)}] beatmapsToCreate:{createRequest.BeatmapsToCreate})");
            }
            else
            {
                createRequest = PutBeatmapSetRequest.CreateNew((uint)Beatmap.Value.BeatmapSetInfo.Beatmaps.Count, settings);
                log($"Creating new beatmap set (beatmapsToCreate:{createRequest.BeatmapsToCreate})");
            }

            createRequest.BaseVersionNo = baseVersionNo;

            createRequest.Success += async response =>
            {
                createSetStep.SetCompleted();
                beatmapSetId = response.BeatmapSetId;
                filesBefore = response.Files.Select(f => (f.Filename, f.SHA2Hash.ToLowerInvariant())).ToHashSet();
                onlineIds = response.BeatmapIds.Select(id => (int)id).ToArray();

                // at this point the set has an assigned online ID.
                // it's important to proactively store it to the realm database,
                // so that in the event in further failures in the process, the online ID is not lost.
                // losing it can incur creation of redundant new sets server-side, or even cause online ID confusion.
                if (!beatmapHasOnlineId)
                {
                    await realmAccess.WriteAsync(r =>
                    {
                        var refetchedSet = r.Find<BeatmapSetInfo>(Beatmap.Value.BeatmapSetInfo.ID);
                        refetchedSet!.OnlineID = (int)beatmapSetId.Value;
                    }).ConfigureAwait(true);
                }

                if (response.YourBeatmapIds != null)
                    await createCollaboratorPackage(response, response.YourBeatmapIds.Select(id => (int)id).ToHashSet()).ConfigureAwait(true);
                else
                    await createBeatmapPackage(response).ConfigureAwait(true);
            };
            createRequest.Failure += ex =>
            {
                log($"Beatmap set creation/update failed: {ex}");

                if (isBehind(ex))
                {
                    _ = refusedAsBehind(createSetStep);
                    return;
                }

                createSetStep.SetFailed(ex.Message);
                allowExit();
            };

            createSetStep.SetInProgress();
            api.Queue(createRequest);
        }

        private async Task createBeatmapPackage(PutBeatmapSetResponse response)
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);

            exportStep.SetInProgress();

            try
            {
                beatmapPackageStream = new MemoryStream();
                exportProgressNotification = new ProgressNotification();

                submissionExporter = new SubmissionBeatmapExporter(storage, response, api.State.Value == APIState.Online ? api.LocalUser.Value.Username : null);

                var liveSet = Beatmap.Value.BeatmapSetInfo.ToLive(realmAccess);

                await submissionExporter
                      .ExportToStreamAsync(liveSet, beatmapPackageStream, exportProgressNotification)
                      .ConfigureAwait(true);

                filesInUse = liveSet.PerformRead(submissionExporter.FilesInUse);
            }
            catch (Exception ex)
            {
                exportStep.SetFailed(ex.Message);
                exportProgressNotification = null;
                log($"Export failed: {ex}");
                allowExit();
                return;
            }

            exportStep.SetCompleted();
            exportProgressNotification = null;

            await Task.Delay(200).ConfigureAwait(true);

            if (response.Files.Count > 0)
                await patchBeatmapSet(response.Files).ConfigureAwait(true);
            else
                await replaceBeatmapSet().ConfigureAwait(true);
        }

        /// <summary>
        /// Sends the difficulties in <paramref name="own"/> and nothing else, as the server takes no more from anyone but the map's owner.
        /// </summary>
        private async Task createCollaboratorPackage(PutBeatmapSetResponse response, IReadOnlySet<int> own)
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);

            exportStep.SetInProgress();
            notes.Clear();

            CollaboratorPackage package;

            try
            {
                var localSet = Beatmap.Value.BeatmapSetInfo;
                var details = settings.LatestOnlineStateRequest?.Response;

                // the server only gets this far with a copy of its latest version.
                var latest = new APIBeatmapSetVersion
                {
                    VersionNo = baseVersionNo,
                    Files = response.Files.Select(f => new APIMapReviewCopyFile { Filename = f.Filename, Sha256 = f.SHA2Hash }).ToList(),
                };

                given = own.Union(details?.Beatmaps.Where(b => b.BeatmapOwners.Length > 0).Select(b => b.OnlineID) ?? reviewSession?.Given ?? new HashSet<int>()).ToHashSet();

                package = await realmAccess.Run(r => CollaboratorPackage.BuildAsync(r.Find<BeatmapSetInfo>(localSet.ID)!, latest, own, given,
                    new VersionFiles(api, realmAccess, storage, response.BeatmapSetId), Beatmap.Value.BeatmapInfo.Ruleset.CreateInstance(), CancellationToken.None, details)).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                exportStep.SetFailed(ex.Message);
                log($"Preparing the collaborator's files failed: {ex}");
                allowExit();
                return;
            }

            exportStep.SetCompleted();

            foreach (string line in package.NotSent)
                addNote(line);

            if (package.Changed.Count == 0 && package.Deleted.Count == 0)
            {
                log("None of the collaborator's difficulties changed");
                addNote(BeatmapSubmissionStrings.NothingToSend);
                allowExit();
                return;
            }

            filesOfCollaborator = filesBefore.Where(f => !package.Deleted.Contains(f.Filename) && !package.Changed.ContainsKey(f.Filename))
                                             .Concat(package.Changed.Select(f => (f.Key, new MemoryStream(f.Value).ComputeSHA2Hash()))).ToHashSet();

            await Task.Delay(200).ConfigureAwait(true);

            // a replace would need every file of the map.
            if (package.Changed.Keys.FirstOrDefault(f => !fitsInPatch(f)) is string unsendable)
            {
                uploadStep.SetFailed(BeatmapSubmissionStrings.FileNameNotSendable(unsendable));
                allowExit();
                return;
            }

            uploadPatch(package.Changed, package.Deleted);
        }

        private void addNote(LocalisableString text) => notes.Add(new OsuTextFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            TextAnchor = Anchor.TopCentre,
            Text = text,
        });

        private async Task patchBeatmapSet(ICollection<BeatmapSetFile> onlineFiles)
        {
            Debug.Assert(beatmapSetId != null);
            Debug.Assert(beatmapPackageStream != null);
            log("Determining list of files to patch...");
            filesKeptOnline.Clear();

            var onlineFilesByFilename = onlineFiles.ToDictionary(f => f.Filename, f => f.SHA2Hash);

            // disposing the `ArchiveReader` makes the underlying stream no longer readable which we don't want.
            // make a local copy to defend against it.
            using var archiveReader = new ZipArchiveReader(new MemoryStream(beatmapPackageStream.ToArray()));
            var filesToUpdate = new HashSet<string>();

            foreach (string filename in archiveReader.Filenames)
            {
                string localHash = archiveReader.GetStream(filename).ComputeSHA2Hash();

                if (!onlineFilesByFilename.Remove(filename, out string? onlineHash))
                {
                    log($@"new file: {filename}");
                    filesToUpdate.Add(filename);
                    continue;
                }

                if (!localHash.Equals(onlineHash, StringComparison.OrdinalIgnoreCase))
                {
                    log($@"changed file: {filename} (localHash:{localHash} onlineHash:{onlineHash})");
                    filesToUpdate.Add(filename);
                }
            }

            foreach (string file in SubmissionBeatmapExporter.MissingLocally(onlineFilesByFilename.Keys, archiveReader.Filenames, filesToUpdate, filesInUse))
            {
                log($@"kept online, missing from the local copy: {file}");
                onlineFilesByFilename.Remove(file, out string? hash);
                filesKeptOnline.Add((file, hash!.ToLowerInvariant()));
            }

            if (filesToUpdate.Count == 0 && onlineFilesByFilename.Count == 0)
            {
                // Nothing changed since the last upload (the export is byte-stable), so sending an
                // empty PATCH would be pointless. Skip straight to the success/local-update path.
                log("No changed or deleted files; skipping patch upload");
                uploadCompleted();
                return;
            }

            if (!filesToUpdate.All(fitsInPatch))
            {
                log("A changed file has a name that a patch cannot carry");
                await replaceBeatmapSet().ConfigureAwait(true);
                return;
            }

            var changedFiles = new Dictionary<string, byte[]>();

            foreach (string file in filesToUpdate)
                changedFiles.Add(file, await archiveReader.GetStream(file).ReadAllBytesToArrayAsync().ConfigureAwait(true));

            uploadPatch(changedFiles, onlineFilesByFilename.Keys.ToArray());
        }

        // .NET refuses these in the header that names a changed file. Deleted names are form values, which take any.
        private static bool fitsInPatch(string filename) => filename.IndexOfAny(['"', '\r', '\n', '\0']) < 0;

        private void uploadPatch(IReadOnlyDictionary<string, byte[]> changedFiles, IReadOnlyList<string> filesDeleted)
        {
            Debug.Assert(beatmapSetId != null);

            if (refuseOversizedUpload(changedFiles.Values.Sum(f => (long)f.Length)))
                return;

            uint setId = beatmapSetId.Value;

            foreach (string file in filesDeleted)
                log($@"deleted file: {file}");

            beginPackageUpload(() =>
            {
                var patchRequest = new PatchBeatmapPackageRequest(setId) { BaseVersionNo = baseVersionNo };

                foreach ((string filename, byte[] contents) in changedFiles)
                    patchRequest.FilesChanged.Add(filename, contents);

                foreach (string file in filesDeleted)
                    patchRequest.FilesDeleted.Add(file);

                return patchRequest;
            }, new ChunkedPackageUpload.DeferredPayload(() => ChunkedPackageUpload.BuildPatchPayloadAsync(changedFiles, filesDeleted)));
        }

        private Task replaceBeatmapSet()
        {
            log("Performing full package upload...");

            Debug.Assert(beatmapSetId != null);
            Debug.Assert(beatmapPackageStream != null);

            // the package becomes the whole version.
            filesKeptOnline.Clear();

            uint setId = beatmapSetId.Value;
            // snapshotted once so a retry does not depend on the package stream still being around.
            byte[] package = beatmapPackageStream.ToArray();

            if (refuseOversizedUpload(package.Length))
                return Task.CompletedTask;

            beginPackageUpload(() => new ReplaceBeatmapPackageRequest(setId, package) { BaseVersionNo = baseVersionNo }, new ChunkedPackageUpload.DeferredPayload(() => ChunkedPackageUpload.BuildFullPayloadAsync(package)));
            return Task.CompletedTask;
        }

        /// <summary>
        /// Ends the upload stage before it starts when <paramref name="bytes"/> is over the server's limit,
        /// which it would refuse anyway, and only after the direct retry had died sending it all.
        /// </summary>
        private bool refuseOversizedUpload(long bytes)
        {
            if (UploadSizeLimit.TooLargeMessage(bytes) is not string message)
                return false;

            log($"Upload refused before sending: {bytes} bytes is over the {UploadSizeLimit.MAX_BYTES} byte limit");
            uploadStep.SetFailed(message);
            allowExit();
            return true;
        }

        /// <summary>
        /// Starts the upload stage, retrying on transport failure per <see cref="UploadRetryPolicy"/>.
        /// </summary>
        /// <param name="requestFactory">
        /// Builds the request for one attempt. Called once per attempt, because an <see cref="APIRequest"/>
        /// is single-use, and must build from inputs already held in memory rather than recompute them.
        /// </param>
        /// <param name="sessionPayload">
        /// The same body as a standalone payload, for the chunked fallback to send in pieces if the first
        /// direct attempt dies in transport. See <see cref="ChunkedPackageUpload"/>. Only built then.
        /// </param>
        private void beginPackageUpload(Func<APIUploadRequest> requestFactory, ChunkedPackageUpload.DeferredPayload sessionPayload)
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);

            uploadRequestFactory = requestFactory;
            deferredSessionPayload = sessionPayload;
            uploadSessionPayload = null;
            lastChunkedFailure = null;
            chunkedResumes = 0;
            mostHeldChunks = 0;
            uploadAttempt = 0;
            queueUploadAttempt();
        }

        private void queueUploadAttempt()
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);
            Debug.Assert(uploadRequestFactory != null);

            uploadAttempt++;

            var request = uploadRequestFactory();
            activeUploadRequest = request;

            request.Success += () =>
            {
                if (!ReferenceEquals(activeUploadRequest, request))
                    return;

                uploadCompleted();
            };
            request.Failure += ex => uploadAttemptFailed(request, ex);
            request.Progressed += (current, total) =>
            {
                if (!ReferenceEquals(activeUploadRequest, request))
                    return;

                uploadStep.SetInProgress(total > 0 ? (float)current / total : null);
            };

            log($"Uploading package (attempt {uploadAttempt}/{UploadRetryPolicy.MAX_ATTEMPTS})...");

            // Not through the queue while online: it sends one request at a time, so everything else the game asks for would
            // wait until the whole package is up. Without a connection the queue holds the upload back until there is one, and
            // fails it when nobody is signed in.
            if (api.State.Value == APIState.Online)
                _ = api.PerformAsync(request);
            else
                api.Queue(request);

            uploadStep.SetInProgress();
        }

        private void uploadAttemptFailed(APIUploadRequest request, Exception exception)
        {
            // a stale attempt's failure, or the cancellation of one, must not disturb the attempt in flight.
            if (!ReferenceEquals(activeUploadRequest, request))
                return;

            activeUploadRequest = null;

            log($"Upload attempt {uploadAttempt}/{UploadRetryPolicy.MAX_ATTEMPTS} failed: {exception}");

            if (isBehind(exception))
            {
                _ = refusedAsBehind(uploadStep);
                return;
            }

            // the first transport failure switches to a chunked upload session rather than repeating the
            // same single request, because the failure this is most often is a per-connection byte
            // ceiling that no amount of repeating gets past. Repeating stays the fallback's fallback.
            // A gateway 5xx takes the same turn (backlog 203's entry-path arm): a submission that
            // BEGINS inside a deploy window would otherwise die on this first attempt without ever
            // reaching the chunked machinery, whose slow gateway ladder is what rides a restart out.
            if (!exiting
                && uploadAttempt == 1
                && deferredSessionPayload != null
                && UploadRetryPolicy.SwitchesToChunked(exception))
            {
                _ = buildSessionPayloadThenBeginChunkedUpload();
                return;
            }

            if (exiting || !UploadRetryPolicy.ShouldRetryAfter(uploadAttempt, exception))
            {
                uploadStep.SetFailed(uploadFailureMessage(exception));
                allowExit();
                return;
            }

            int nextAttempt = uploadAttempt + 1;
            double delay = UploadRetryPolicy.DelayBeforeAttempt(nextAttempt);

            uploadStep.SetRetrying($"upload failed, retrying (attempt {nextAttempt}/{UploadRetryPolicy.MAX_ATTEMPTS})");
            log($"Retrying upload in {delay / 1000:0.#}s");

            uploadRetryDelegate?.Cancel();
            uploadRetryDelegate = Scheduler.AddDelayed(() =>
            {
                if (exiting)
                    return;

                queueUploadAttempt();
            }, delay);
        }

        /// <summary>
        /// Assembles the chunked payload off the update thread, the first time the chunked fallback is
        /// needed, then starts the session.
        /// </summary>
        /// <remarks>
        /// A payload that cannot be built, or a session that fails to start, is handled as a chunked session
        /// that failed with nothing held, so the direct ladder carries on if it has attempts left and the
        /// screen can always be left.
        /// </remarks>
        private async Task buildSessionPayloadThenBeginChunkedUpload()
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);
            Debug.Assert(deferredSessionPayload != null);

            var deferred = deferredSessionPayload;

            uploadStep.SetRetrying("upload failed, switching to chunked upload");

            try
            {
                uploadSessionPayload = await deferred.GetAsync().ConfigureAwait(true);

                // the screen may have been left, or the upload finished another way, while this was building.
                if (exiting || !ReferenceEquals(deferredSessionPayload, deferred))
                    return;

                beginChunkedUpload();
            }
            catch (Exception ex)
            {
                log($"Starting the chunked upload failed: {ex}");

                // never tried again: the inputs have not changed, so neither would the outcome.
                deferredSessionPayload = null;
                chunkedUpload?.Cancel();
                chunkedUpload = null;
                chunkedUploadFailed(ex, 0, 0);
            }
        }

        /// <summary>
        /// Switches the upload stage over to a chunked upload session after the direct upload failed in
        /// transport, and is also what a resume runs. If the session flow fails in turn with nothing held
        /// server-side (an old server 404s the create route), the direct retry ladder resumes where it
        /// left off, so behaviour degrades to what it was before this existed.
        /// </summary>
        private void beginChunkedUpload()
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);
            Debug.Assert(beatmapSetId != null);
            Debug.Assert(uploadSessionPayload != null);

            uploadRetryDelegate?.Cancel();

            if (chunkedResumes == 0)
            {
                log("Upload failed in transport; switching to a chunked upload session");
                uploadStep.SetRetrying("upload failed, switching to chunked upload");
            }
            else
            {
                // creation is idempotent on the payload's SHA-256, so this reattaches to the same session
                // and re-sends only what the server is missing rather than starting the upload over.
                log($"Reattaching to the chunked upload session (resume {chunkedResumes}/{UploadRetryPolicy.MAX_CHUNKED_RESUMES})");
                uploadStep.SetRetrying($"upload interrupted, resuming chunked upload ({chunkedResumes}/{UploadRetryPolicy.MAX_CHUNKED_RESUMES})");
            }

            notedChunks = -1;

            ChunkedPackageUpload upload = null!;

            upload = new ChunkedPackageUpload(beatmapSetId.Value, uploadSessionPayload, api, (action, delay) =>
            {
                uploadRetryDelegate?.Cancel();
                uploadRetryDelegate = Scheduler.AddDelayed(action, delay);
            })
            {
                BaseVersionNo = baseVersionNo,
                OnProgress = (done, total) =>
                {
                    if (!ReferenceEquals(chunkedUpload, upload))
                        return;

                    uploadStep.SetInProgress(total > 0 ? (float)done / total : null);

                    // the bar alone cannot say how big the upload is or that it is still moving, and a
                    // chunked upload of a real package is hundreds of requests over minutes. `done` is
                    // server-confirmed chunks, not chunks sent, so the count cannot run ahead of what a
                    // resume would keep.
                    if (!ChunkUploadWindow.ShouldReportProgress(notedChunks, done, total))
                        return;

                    notedChunks = done;
                    uploadStep.SetProgressNote($"uploading chunk {done}/{total}");
                },
                OnSucceeded = () =>
                {
                    if (!ReferenceEquals(chunkedUpload, upload))
                        return;

                    chunkedUpload = null;
                    uploadCompleted();
                },
                OnFailed = exception =>
                {
                    if (!ReferenceEquals(chunkedUpload, upload))
                        return;

                    chunkedUpload = null;

                    // snapshotted here, because the flow is the only thing that knows how much of the
                    // payload actually landed and it is being dropped on this line.
                    chunkedUploadFailed(exception, upload.HeldChunks, upload.TotalChunkCount);
                },
            };

            chunkedUpload = upload;
            upload.Start();
        }

        /// <summary>
        /// Builds the message the upload step ends on.
        /// </summary>
        /// <remarks>
        /// A chunked session that has already failed is the more informative of the two arms, because it
        /// is the one that got as far as talking to the server about individual chunks, so its message
        /// leads and the direct attempt's is appended. Without this the user is shown only the direct
        /// failure, which describes a request that was abandoned in favour of the session path minutes
        /// earlier and says nothing about why the session path gave up.
        /// </remarks>
        private string uploadFailureMessage(Exception directFailure)
        {
            if (lastChunkedFailure != null)
                return $"{lastChunkedFailure.Message} (direct upload also failed: {directFailure.Message})";

            return uploadAttempt > 1
                ? $"{directFailure.Message} (upload failed after {uploadAttempt} attempts)"
                : directFailure.Message;
        }

        /// <summary>
        /// Decides what follows a chunked upload session that ended in failure.
        /// </summary>
        /// <remarks>
        /// The decision itself is <see cref="UploadRetryPolicy.ActionAfterChunkedFailure"/>, which is pure
        /// and pinned; this only carries it out. The one thing worth restating here is why the direct
        /// ladder is no longer the universal answer: a session holding chunks that hands back to the
        /// direct upload throws away every chunk that landed and re-sends the single large request that
        /// the whole chunked protocol exists because this user cannot send. During a deploy that turned a
        /// twenty second outage into a permanently failed submission.
        /// </remarks>
        private void chunkedUploadFailed(Exception exception, int heldChunks, int totalChunks)
        {
            log($"Chunked upload failed with {heldChunks}/{totalChunks} chunks held: {exception}");

            lastChunkedFailure = exception;

            if (heldChunks > mostHeldChunks)
            {
                // the upload got further since the last interruption, so this one has all its resumes again.
                mostHeldChunks = heldChunks;
                chunkedResumes = 0;
            }

            if (isBehind(exception))
            {
                _ = refusedAsBehind(uploadStep);
                return;
            }

            if (exiting)
            {
                uploadStep.SetFailed(exception.Message);
                allowExit();
                return;
            }

            switch (UploadRetryPolicy.ActionAfterChunkedFailure(chunkedResumes, mostHeldChunks > 0, uploadAttempt, exception))
            {
                case UploadRetryPolicy.ChunkedFailureAction.ResumeChunked:
                {
                    chunkedResumes++;

                    double resumeDelay = UploadRetryPolicy.DelayBeforeChunkedResume(chunkedResumes);

                    log($"Resuming the chunked upload in {resumeDelay / 1000:0.#}s (resume {chunkedResumes}/{UploadRetryPolicy.MAX_CHUNKED_RESUMES})");
                    uploadStep.SetRetrying($"upload interrupted, resuming chunked upload ({chunkedResumes}/{UploadRetryPolicy.MAX_CHUNKED_RESUMES})");

                    uploadRetryDelegate?.Cancel();
                    uploadRetryDelegate = Scheduler.AddDelayed(() =>
                    {
                        if (exiting)
                            return;

                        beginChunkedUpload();
                    }, resumeDelay);
                    return;
                }

                case UploadRetryPolicy.ChunkedFailureAction.FallBackToDirect:
                {
                    // nothing landed, so this is the old-server case: end up exactly where the submission
                    // would have without the session routes existing at all.
                    int nextAttempt = uploadAttempt + 1;
                    double delay = UploadRetryPolicy.DelayBeforeAttempt(nextAttempt);

                    uploadStep.SetRetrying($"upload failed, retrying (attempt {nextAttempt}/{UploadRetryPolicy.MAX_ATTEMPTS})");
                    log($"Retrying direct upload in {delay / 1000:0.#}s");

                    uploadRetryDelegate?.Cancel();
                    uploadRetryDelegate = Scheduler.AddDelayed(() =>
                    {
                        if (exiting)
                            return;

                        queueUploadAttempt();
                    }, delay);
                    return;
                }

                default:
                    uploadStep.SetFailed(exception.Message);
                    allowExit();
                    return;
            }
        }

        /// <summary>
        /// Whether the server refused a submit because it does not come from the latest version online, which it only does on a map others work on.
        /// </summary>
        private static bool isBehind(Exception exception) => InlineChartsReviewCopyFetcher.StatusOf(exception) == HttpStatusCode.PreconditionFailed;

        /// <summary>
        /// Decides what follows a submit that was refused at <paramref name="step"/> as being behind. It is never sent again as it was.
        /// </summary>
        /// <remarks>
        /// An earlier attempt can have landed with its answer lost: then it counts. A copy that is the latest without knowing gets the number
        /// and is sent again. Otherwise the player has to get the latest first.
        /// </remarks>
        private async Task refusedAsBehind(SubmissionStageProgress step)
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);

            long setId = beatmapSetId ?? (long)Beatmap.Value.BeatmapSetInfo.OnlineID;

            APIBeatmapSetVersion[] versions = [];
            bool uploaded = false;
            bool isLatest = false;

            try
            {
                versions = await new VersionFiles(api, realmAccess, storage, setId).ListAsync(CancellationToken.None).ConfigureAwait(true);

                if (step == uploadStep)
                {
                    var sent = await Task.Run(readPackage).ConfigureAwait(true);
                    // an older version with the same files is not from this submit.
                    uploaded = versions.TakeWhile(v => !hasFiles(v, filesBefore)).Any(v => hasFiles(v, sent));
                }

                if (!uploaded && !begunAgain && versions.Length > 0)
                    isLatest = await storeNumberIfLatest(versions[0], setId).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                log($"Comparing the local copy with the latest version failed: {ex}");
            }

            if (exiting)
                return;

            if (uploaded)
            {
                uploadCompleted();
                return;
            }

            if (isLatest)
            {
                log("The local copy is the latest version, submitting it again");
                begunAgain = true;
                exportStep.SetNotStarted();
                uploadStep.SetNotStarted();
                createBeatmapSet();
                return;
            }

            var uploader = versions.FirstOrDefault()?.Uploader;

            step.SetFailed(uploader == null || uploader.OnlineID == api.LocalUser.Value.OnlineID
                ? BeatmapSubmissionStrings.BehindLatestVersion
                : BeatmapSubmissionStrings.BehindVersionBy(uploader.Username));
            getLatestButton.Show();
            allowExit();
        }

        /// <summary>
        /// If the local copy is the <paramref name="latest"/> version with all its IDs, stores its number and returns true.
        /// </summary>
        private async Task<bool> storeNumberIfLatest(APIBeatmapSetVersion latest, long setId)
        {
            var localSet = Beatmap.Value.BeatmapSetInfo;

            // one that lost its ID would go up as a new difficulty, in place of the one online.
            if (localSet.Beatmaps.Any(b => b.OnlineID <= 0))
                return false;

            // which difficulties are given to others only matters for a merge.
            var merge = await realmAccess.Run(r => LatestMerge.PlanAsync(r.Find<BeatmapSetInfo>(localSet.ID)!, new VersionFiles(api, realmAccess, storage, setId), [latest],
                new HashSet<int>(), Beatmap.Value.BeatmapInfo.Ruleset.CreateInstance(), CancellationToken.None)).ConfigureAwait(true);

            if (!merge.SameAsLatest)
                return false;

            return await realmAccess.WriteAsync(r =>
            {
                var managed = r.Find<BeatmapSetInfo>(localSet.ID)!;
                managed.RecordOnlineVersionNo(latest.VersionNo, merge.OnlineIds);
                return managed.OnlineVersionNo != null;
            }).ConfigureAwait(true);
        }

        /// <summary>
        /// The files of the version this submit makes. Hashes the whole package, so not for the update thread.
        /// </summary>
        private HashSet<(string Filename, string Sha256)> readPackage()
        {
            if (filesOfCollaborator != null)
                return filesOfCollaborator;

            Debug.Assert(beatmapPackageStream != null);

            // a copy, which can also be made when the import has closed the stream.
            using var archiveReader = new ZipArchiveReader(new MemoryStream(beatmapPackageStream.ToArray()));
            return archiveReader.Filenames.Select(f => (f, archiveReader.GetStream(f).ComputeSHA2Hash())).Concat(filesKeptOnline).ToHashSet();
        }

        private static bool hasFiles(APIBeatmapSetVersion version, HashSet<(string Filename, string Sha256)> files)
            => files.SetEquals(version.Files.Select(f => (f.Filename, f.Sha256.ToLowerInvariant())));

        private void getLatest()
        {
            var editor = this.GetParentScreen() as Editor;

            this.Exit();
            editor?.GetLatest();
        }

        private void uploadCompleted()
        {
            activeUploadRequest = null;
            uploadRequestFactory = null;
            deferredSessionPayload = null;
            uploadSessionPayload = null;
            chunkedUpload = null;
            lastChunkedFailure = null;
            chunkedResumes = 0;
            mostHeldChunks = 0;
            uploadRetryDelegate?.Cancel();

            uploadStep.SetCompleted();
            updateLocalBeatmap().ConfigureAwait(true);
        }

        private async Task updateLocalBeatmap()
        {
            log(@"Updating local beatmap set...");

            Debug.Assert(beatmapSetId != null);

            updateStep.SetInProgress();
            await Task.Delay(200).ConfigureAwait(true);

            try
            {
                if (filesOfCollaborator != null)
                    await mergeSentVersion(beatmapSetId.Value, filesOfCollaborator).ConfigureAwait(true);
                else
                {
                    Debug.Assert(beatmapPackageStream != null);

                    importedSet = await beatmaps.ImportAsUpdate(
                        updateProgressNotification = new ProgressNotification(),
                        new ImportTask(beatmapPackageStream, $"{beatmapSetId}.typb"),
                        Beatmap.Value.BeatmapSetInfo).ConfigureAwait(true);
                }
            }
            catch (Exception ex)
            {
                log($@"Local update failed: {ex}");
                storeAssignedOnlineIds();
                updateStep.SetFailed(ex.Message);
                allowExit();
                return;
            }

            if (importedSet != null && filesOfCollaborator == null)
                _ = Task.Run(() => storeSentVersion(importedSet, beatmapSetId.Value));

            // a collaborator's copy that stays as it was has its own note.
            if (importedSet == null && filesOfCollaborator == null)
            {
                log(@"Local update failed: the package was not imported");
                storeAssignedOnlineIds();
                updateStep.SetFailed(string.Empty);
            }
            else
                updateStep.SetCompleted();

            showBeatmapCard();
            allowExit();

            if (configManager.Get<bool>(OsuSetting.EditorSubmissionLoadInBrowserAfterSubmission))
            {
                await Task.Delay(1000).ConfigureAwait(true);
                game?.OpenUrlExternally($"{api.Endpoints.WebsiteUrl}/beatmapsets/{beatmapSetId}");
            }
        }

        /// <summary>
        /// The new difficulties keep the IDs they were uploaded with although the local update failed. What stopped that (a full
        /// disk) can stop this too: the screen has to get to its end all the same, as only that lets the player leave it.
        /// </summary>
        private void storeAssignedOnlineIds()
        {
            try
            {
                submissionExporter?.StoreAssignedOnlineIds(realmAccess);
            }
            catch (Exception ex)
            {
                log($@"Storing the online IDs failed: {ex}");
            }
        }

        /// <summary>
        /// Brings a collaborator's copy to the version they uploaded. If that needs an answer or fails, the copy stays and "Get the latest" does it later.
        /// </summary>
        private async Task mergeSentVersion(long setId, HashSet<(string Filename, string Sha256)> sent)
        {
            var localSet = Beatmap.Value.BeatmapSetInfo;
            var ruleset = Beatmap.Value.BeatmapInfo.Ruleset.CreateInstance();
            bool keptIds = false;

            try
            {
                (importedSet, keptIds) = await Task.Run(async () =>
                {
                    var files = new VersionFiles(api, realmAccess, storage, setId);
                    var all = await files.ListAsync(CancellationToken.None).ConfigureAwait(false);
                    // without what others uploaded since, which is theirs to get with the next version.
                    var versions = all.SkipWhile(v => !hasFiles(v, sent)).ToArray();

                    // an older version with the same files is not from this submit.
                    if (!(versions.FirstOrDefault()?.VersionNo > baseVersionNo))
                        throw new InvalidDataException(@"The uploaded version is not listed.");

                    (string Name, string Hash)[]? stored = null;

                    var merge = await realmAccess.Run(r =>
                    {
                        var managed = r.Find<BeatmapSetInfo>(localSet.ID)!;
                        stored = GetLatestScreen.FilesOf(managed);

                        var withoutVideos = versions.Select(v => new APIBeatmapSetVersion
                        {
                            VersionNo = v.VersionNo,
                            CreatedAt = v.CreatedAt,
                            Uploader = v.Uploader,
                            Files = v.Files.Where(f => !isLeftOut(f.Filename, f.Sha256)).ToList(),
                        }).ToArray();

                        return LatestMerge.PlanAsync(managed, files, withoutVideos, given, ruleset, CancellationToken.None);
                    }).ConfigureAwait(false);

                    if (merge.Questions.Count > 0)
                        throw new InvalidDataException(@"The player has to choose between two changes.");

                    var content = await merge.BuildAsync(new HashSet<LatestQuestion>(), CancellationToken.None).ConfigureAwait(false);
                    bool isLatest = versions[0] == all[0] && content.Select(f => (f.Name, new MemoryStream(f.Content).ComputeSHA2Hash())).ToHashSet()
                                                                    .SetEquals(sent.Where(f => !isLeftOut(f.Filename, f.Sha256)));

                    return await VersionPackage.ImportAsync(beatmaps, localSet, content, isLatest, merge.VersionNo, CancellationToken.None, () =>
                    {
                        if (stored == null || realmAccess.Run(r => GetLatestScreen.FilesOf(r.Find<BeatmapSetInfo>(localSet.ID)))?.SequenceEqual(stored) != true)
                            throw new InvalidDataException(@"The local copy changed in the meantime.");
                    }).ConfigureAwait(false);

                    // a video the copy was downloaded without stays away: it can be large, and nothing here shows or stops its download.
                    bool isLeftOut(string name, string sha256) => SetFileManifest.IsVideo(name) && stored?.Any(f => string.Equals(f.Hash, sha256, StringComparison.OrdinalIgnoreCase)) != true;
                }).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                log($"The copy was not brought to the submitted version: {ex}");
                getLatestButton.Show();
            }

            if (!keptIds)
                addNote(BeatmapSubmissionStrings.GetLatestLater);
        }

        /// <summary>
        /// Stores the submitted version's number where the lookup on import could not tell it.
        /// </summary>
        private async Task storeSentVersion(Live<BeatmapSetInfo> submitted, long setId)
        {
            try
            {
                // the lookup has just found this very upload.
                if (submitted.PerformRead(s => s.OnlineVersionNo > baseVersionNo
                                               && s.Beatmaps.All(b => b.MD5Hash == b.OnlineMD5Hash)
                                               && !s.Files.Any(f => SetFileManifest.IsVideo(f.Filename))))
                    return;

                var versions = await new VersionFiles(api, realmAccess, storage, setId).ListAsync(CancellationToken.None).ConfigureAwait(false);

                if (versions.Length == 0)
                    return;

                var sent = readPackage();

                if (versions.FirstOrDefault(v => hasFiles(v, sent)) is APIBeatmapSetVersion version)
                    submitted.PerformWrite(s => s.RecordOnlineVersionNo(version.VersionNo, onlineIds));
            }
            catch (Exception ex)
            {
                log($"Storing the version of the submitted copy failed: {ex}");
            }
        }

        private void showBeatmapCard()
        {
            Debug.Assert(beatmapSetId != null);

            var getBeatmapSetRequest = new GetBeatmapSetRequest((int)beatmapSetId.Value);
            getBeatmapSetRequest.Success += beatmapSet =>
            {
                LoadComponentAsync(new BeatmapCardExtra(beatmapSet, false), loaded =>
                {
                    successContainer.Add(loaded);
                    flashLayer.FadeOutFromOne(2000, Easing.OutQuint);
                });

                completedSample.Play();
            };

            api.Queue(getBeatmapSetRequest);
        }

        private void allowExit()
        {
            BackButtonVisibility.Value = true;
        }

        protected override void Update()
        {
            base.Update();

            if (exportProgressNotification != null && exportProgressNotification.Ongoing)
                exportStep.SetInProgress(exportProgressNotification.Progress);

            if (updateProgressNotification != null && updateProgressNotification.Ongoing)
                updateStep.SetInProgress(updateProgressNotification.Progress);
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            // We probably want a method of cancelling in the future…
            if (!BackButtonVisibility.Value)
                return true;

            // past this point the screen is on its way out, so a pending upload retry must not fire.
            exiting = true;
            uploadRetryDelegate?.Cancel();
            chunkedUpload?.Cancel();
            chunkedUpload = null;

            if (importedSet != null)
            {
                game?.PerformFromScreen(s =>
                {
                    if (s is OsuScreen osuScreen)
                    {
                        Debug.Assert(importedSet != null);
                        var targetBeatmap = importedSet.Value.Beatmaps.FirstOrDefault(b => b.DifficultyName == Beatmap.Value.BeatmapInfo.DifficultyName)
                                            ?? importedSet.Value.Beatmaps.First();
                        osuScreen.Beatmap.Value = beatmaps.GetWorkingBeatmap(targetBeatmap);
                    }

                    s.Push(new EditorLoader());
                }, SongSelectChoice.SCREEN_TYPES);

                return false;
            }

            return base.OnExiting(e);
        }

        public override void OnEntering(ScreenTransitionEvent e)
        {
            base.OnEntering(e);

            overlay.Show();
        }

        private static void log(string message)
            => Logger.Log($@"[{nameof(BeatmapSubmissionScreen)}] {message}", LoggingTarget.Database);

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            exiting = true;
            uploadRetryDelegate?.Cancel();
            chunkedUpload?.Cancel();
            chunkedUpload = null;

            beatmapPackageStream?.Dispose();
        }
    }
}
