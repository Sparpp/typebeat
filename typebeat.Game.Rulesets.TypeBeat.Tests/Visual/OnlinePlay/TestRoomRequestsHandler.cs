// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Newtonsoft.Json;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Chat;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Tests.Beatmaps;
using typebeat.Game.Utils;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual.OnlinePlay
{
    /// <summary>
    /// Represents a handler which pretends to be a server, handling room retrieval and manipulation requests
    /// and returning a roughly expected state, without the need for a server to be running.
    /// </summary>
    public class TestRoomRequestsHandler
    {
        public IReadOnlyList<Room> ServerSideRooms => serverSideRooms;
        private readonly List<Room> serverSideRooms = new List<Room>();

        private int currentRoomId = 1;

        // Far from the room ids, so a request that swaps a room id for an item id cannot name the right path by accident.
        private int currentPlaylistItemId = 1001;
        private int currentScoreId = 1;

        // Far from the room and item ids, so a request naming the wrong one cannot reach the right channel by accident.
        private int currentChannelId = 90_001;
        private long currentMessageId = 1;

        /// <summary>
        /// The chat requests this handler served, in order, as the server serves a room channel's: each one's kind
        /// (<c>join</c>, <c>leave</c>, <c>messages</c>, <c>read</c> or <c>post</c>) and the channel it named, as "join 90001".
        /// </summary>
        public IReadOnlyList<string> ChatRequests => chatRequests;

        private readonly List<string> chatRequests = new List<string>();

        /// <summary>
        /// The messages the local user posted, as the server stored them.
        /// </summary>
        public IReadOnlyList<Message> PostedMessages => postedMessages;

        private readonly List<Message> postedMessages = new List<Message>();

        /// <summary>
        /// Scores stored for the item being played, as the server keeps a room's submitted scores (local submissions and
        /// <see cref="AddItemScore"/>). The results screen's show and index requests are served from these, so it shows every
        /// player's score on the item rather than canned ones. Tests here play one item at a time, so one list serves.
        /// </summary>
        public IReadOnlyList<MultiplayerScore> ItemScores => itemScores;

        private readonly List<MultiplayerScore> itemScores = new List<MultiplayerScore>();
        private MultiplayerScore? lastSubmittedScore;

        /// <summary>
        /// How many room score tokens have been handed out (one per room play that is allowed to submit).
        /// </summary>
        public int RoomScoreTokensIssued { get; private set; }

        /// <summary>
        /// Stores a player's score for the item being played, as if that player's client had submitted it.
        /// </summary>
        /// <param name="user">The player.</param>
        /// <param name="totalScore">Their total score.</param>
        /// <param name="accuracy">Their accuracy.</param>
        /// <param name="asLocalSubmission">Whether this stands for the local player's own submission, which the results screen shows its neighbours around.</param>
        public MultiplayerScore AddItemScore(APIUser user, long totalScore, double accuracy = 0.95, bool asLocalSubmission = false)
        {
            var score = new MultiplayerScore
            {
                ID = currentScoreId++,
                Accuracy = accuracy,
                EndedAt = DateTimeOffset.Now,
                Passed = true,
                Rank = ScoreRank.A,
                MaxCombo = 10,
                TotalScore = totalScore,
                User = user,
                Statistics = new Dictionary<HitResult, int>()
            };

            itemScores.Add(score);

            if (asLocalSubmission)
                lastSubmittedScore = score;

            return score;
        }

        /// <summary>
        /// Handles an API request, while also updating the local state to match how the server would eventually respond.
        /// </summary>
        /// <param name="request">The API request to handle.</param>
        /// <param name="localUser">The local user to store in responses where required.</param>
        /// <param name="beatmapManager">The beatmap manager to attempt to retrieve beatmaps from, prior to returning dummy beatmaps.</param>
        /// <returns>Whether the request was successfully handled.</returns>
        public bool HandleRequest(APIRequest request, APIUser localUser, BeatmapManager beatmapManager)
        {
            switch (request)
            {
                case JoinChannelRequest or LeaveChannelRequest or GetMessagesRequest or MarkChannelAsReadRequest:
                    chatRequests.Add(describeChatRequest(request));

                    if (request is GetMessagesRequest getMessagesRequest)
                        getMessagesRequest.TriggerSuccess(new List<Message>());
                    else
                        request.TriggerSuccess();

                    return true;

                case PostMessageRequest postMessageRequest:
                {
                    chatRequests.Add(describeChatRequest(request));

                    var stored = new Message(currentMessageId++)
                    {
                        ChannelId = postMessageRequest.Message.ChannelId,
                        Content = postMessageRequest.Message.Content,
                        IsAction = postMessageRequest.Message.IsAction,
                        Sender = localUser,
                        Timestamp = DateTimeOffset.Now,
                        Uuid = postMessageRequest.Message.Uuid,
                    };

                    postedMessages.Add(stored);
                    postMessageRequest.TriggerSuccess(stored);
                    return true;
                }

                // The rest of chat is stubbed by the server: no channels to list, no updates, no silences.
                case GetUpdatesRequest getUpdatesRequest:
                    getUpdatesRequest.TriggerSuccess(new GetUpdatesResponse { Presence = new List<Channel>(), Messages = new List<Message>() });
                    return true;

                case ListChannelsRequest listChannelsRequest:
                    listChannelsRequest.TriggerSuccess(new List<Channel>());
                    return true;

                case ChatAckRequest chatAckRequest:
                    chatAckRequest.TriggerSuccess(new ChatAckResponse());
                    return true;

                case CreateRoomRequest createRoomRequest:
                    var apiRoom = cloneRoom(createRoomRequest.Room);

                    // Passwords are explicitly not copied between rooms.
                    apiRoom.Password = createRoomRequest.Room.Password;

                    AddServerSideRoom(apiRoom, localUser);

                    var responseRoom = new APICreatedRoom();
                    responseRoom.CopyFrom(createResponseRoom(apiRoom, false));

                    createRoomRequest.TriggerSuccess(responseRoom);
                    return true;

                case JoinRoomRequest joinRoomRequest:
                {
                    var room = ServerSideRooms.Single(r => r.RoomID == joinRoomRequest.Room.RoomID);

                    if (joinRoomRequest.Password != room.Password)
                    {
                        joinRoomRequest.TriggerFailure(new InvalidOperationException("Invalid password."));
                        return true;
                    }

                    joinRoomRequest.TriggerSuccess(createResponseRoom(room, true));
                    return true;
                }

                case GetRoomLeaderboardRequest roomLeaderboardRequest:
                    roomLeaderboardRequest.TriggerSuccess(new APILeaderboard
                    {
                        Leaderboard = new List<APIUserScoreAggregate>
                        {
                            new APIUserScoreAggregate
                            {
                                TotalScore = 1000000,
                                TotalAttempts = 5,
                                CompletedBeatmaps = 2,
                                User = new APIUser { Username = "best user" }
                            },
                            new APIUserScoreAggregate
                            {
                                TotalScore = 50,
                                TotalAttempts = 1,
                                CompletedBeatmaps = 1,
                                User = new APIUser { Username = "worst user" }
                            }
                        }
                    });
                    return true;

                case IndexPlaylistScoresRequest storedScoresRequest when itemScores.Count > 0:
                    storedScoresRequest.TriggerSuccess(new IndexedMultiplayerScores
                    {
                        Scores = rankedItemScores().ToList(),
                        UserScore = lastSubmittedScore,
                    });
                    return true;

                case ShowPlaylistScoreRequest showScoreRequest when lastSubmittedScore != null:
                {
                    var ranked = rankedItemScores().ToList();
                    int index = ranked.IndexOf(lastSubmittedScore);

                    showScoreRequest.TriggerSuccess(new MultiplayerScore
                    {
                        ID = lastSubmittedScore.ID,
                        Accuracy = lastSubmittedScore.Accuracy,
                        Position = lastSubmittedScore.Position,
                        EndedAt = lastSubmittedScore.EndedAt,
                        Passed = lastSubmittedScore.Passed,
                        Rank = lastSubmittedScore.Rank,
                        MaxCombo = lastSubmittedScore.MaxCombo,
                        TotalScore = lastSubmittedScore.TotalScore,
                        User = lastSubmittedScore.User,
                        Statistics = lastSubmittedScore.Statistics,
                        ScoresAround = new MultiplayerScoresAround
                        {
                            Higher = new MultiplayerScores { Scores = ranked.Take(index).Reverse().ToList() },
                            Lower = new MultiplayerScores { Scores = ranked.Skip(index + 1).ToList() },
                        }
                    });
                    return true;
                }

                case IndexPlaylistScoresRequest roomLeaderboardRequest:
                    roomLeaderboardRequest.TriggerSuccess(new IndexedMultiplayerScores
                    {
                        Scores =
                        {
                            new MultiplayerScore
                            {
                                ID = currentScoreId++,
                                Accuracy = 1,
                                Position = 1,
                                EndedAt = DateTimeOffset.Now,
                                Passed = true,
                                Rank = ScoreRank.S,
                                MaxCombo = 1000,
                                TotalScore = 1000000,
                                User = new APIUser { Username = "best user" },
                                Mods = [new APIMod { Acronym = @"DT" }],
                                Statistics = new Dictionary<HitResult, int>()
                            },
                            new MultiplayerScore
                            {
                                ID = currentScoreId++,
                                Accuracy = 0.7,
                                Position = 2,
                                EndedAt = DateTimeOffset.Now,
                                Passed = true,
                                Rank = ScoreRank.B,
                                MaxCombo = 100,
                                TotalScore = 200000,
                                User = new APIUser { Username = "worst user" },
                                Mods = [new APIMod { Acronym = @"TD" }],
                                Statistics = new Dictionary<HitResult, int>()
                            },
                        },
                        UserScore = new MultiplayerScore
                        {
                            ID = currentScoreId++,
                            Accuracy = 0.91,
                            Position = 4,
                            EndedAt = DateTimeOffset.Now,
                            Passed = true,
                            Rank = ScoreRank.A,
                            MaxCombo = 100,
                            TotalScore = 800000,
                            User = localUser,
                            Statistics = new Dictionary<HitResult, int>()
                        },
                    });
                    return true;

                case PartRoomRequest partRoomRequest:
                    partRoomRequest.TriggerSuccess();
                    return true;

                case GetRoomsRequest getRoomsRequest:
                    var roomsWithoutParticipants = new List<Room>();

                    foreach (var r in ServerSideRooms)
                        roomsWithoutParticipants.Add(createResponseRoom(r, false));

                    getRoomsRequest.TriggerSuccess(roomsWithoutParticipants);
                    return true;

                case GetRoomRequest getRoomRequest:
                    getRoomRequest.TriggerSuccess(createResponseRoom(ServerSideRooms.Single(r => r.RoomID == getRoomRequest.RoomId), true));
                    return true;

                case CreateRoomScoreRequest createRoomScoreRequest:
                    RoomScoreTokensIssued++;
                    createRoomScoreRequest.TriggerSuccess(new APIScoreToken { ID = 1 });
                    return true;

                case SubmitRoomScoreRequest submitRoomScoreRequest:
                {
                    // Stored with what the client played, so the results screen shows the local play next to the others.
                    var submitted = new MultiplayerScore
                    {
                        ID = currentScoreId++,
                        Accuracy = submitRoomScoreRequest.Score.Accuracy,
                        EndedAt = DateTimeOffset.Now,
                        Passed = submitRoomScoreRequest.Score.Passed,
                        Rank = submitRoomScoreRequest.Score.Rank,
                        MaxCombo = submitRoomScoreRequest.Score.MaxCombo,
                        TotalScore = submitRoomScoreRequest.Score.TotalScore,
                        User = localUser,
                        Statistics = new Dictionary<HitResult, int>()
                    };

                    itemScores.Add(submitted);
                    lastSubmittedScore = submitted;

                    submitRoomScoreRequest.TriggerSuccess(submitted);
                    return true;
                }

                case GetBeatmapRequest getBeatmapRequest:
                {
                    getBeatmapRequest.TriggerSuccess(createResponseBeatmaps(getBeatmapRequest.OnlineID).Single());
                    return true;
                }

                case GetBeatmapsRequest getBeatmapsRequest:
                {
                    getBeatmapsRequest.TriggerSuccess(new GetBeatmapsResponse { Beatmaps = createResponseBeatmaps(getBeatmapsRequest.BeatmapIds.ToArray()) });
                    return true;
                }

                case GetBeatmapSetRequest getBeatmapSetRequest:
                {
                    var baseBeatmap = getBeatmapSetRequest.Type == BeatmapSetLookupType.BeatmapId
                        ? beatmapManager.QueryBeatmap(b => b.OnlineID == getBeatmapSetRequest.ID)
                        : beatmapManager.QueryBeatmapSet(s => s.OnlineID == getBeatmapSetRequest.ID)?.PerformRead(s => s.Beatmaps.First().Detach());

                    if (baseBeatmap == null)
                    {
                        baseBeatmap = new TestBeatmap(new RulesetInfo { OnlineID = 0 }).BeatmapInfo;
                        baseBeatmap.OnlineID = getBeatmapSetRequest.ID;
                        baseBeatmap.BeatmapSet!.OnlineID = getBeatmapSetRequest.ID;
                    }

                    getBeatmapSetRequest.TriggerSuccess(OsuTestScene.CreateAPIBeatmapSet(baseBeatmap));
                    return true;
                }

                case GetUsersRequest getUsersRequest:
                {
                    getUsersRequest.TriggerSuccess(new GetUsersResponse
                    {
                        Users = getUsersRequest.UserIds.Select(id => id == TestUserLookupCache.UNRESOLVED_USER_ID
                                                   ? null
                                                   : new APIUser
                                                   {
                                                       Id = id,
                                                       Username = $"User {id}",
                                                   })
                                               .Where(u => u != null).ToList(),
                    });
                    return true;
                }
            }

            IEnumerable<MultiplayerScore> rankedItemScores()
            {
                var ranked = itemScores.OrderByDescending(score => score.TotalScore).ToList();

                for (int i = 0; i < ranked.Count; i++)
                    ranked[i].Position = i + 1;

                return ranked;
            }

            List<APIBeatmap> createResponseBeatmaps(params int[] beatmapIds)
            {
                var result = new List<APIBeatmap>();

                foreach (int id in beatmapIds)
                {
                    var baseBeatmap = beatmapManager.QueryBeatmap(b => b.OnlineID == id);

                    if (baseBeatmap == null)
                    {
                        baseBeatmap = new TestBeatmap(new RulesetInfo { OnlineID = 0 }).BeatmapInfo;
                        baseBeatmap.OnlineID = id;
                        baseBeatmap.BeatmapSet!.OnlineID = id;
                    }

                    result.Add(OsuTestScene.CreateAPIBeatmap(baseBeatmap));
                }

                return result;
            }

            return false;
        }

        /// <summary>
        /// Adds a room to a local "server-side" list that's returned when a <see cref="GetRoomsRequest"/> is fired.
        /// </summary>
        /// <param name="room">The room.</param>
        /// <param name="host">The room host.</param>
        public void AddServerSideRoom(Room room, APIUser host)
        {
            room.RoomID = currentRoomId++;
            room.Host = host;

            // A room's chat channel is created with it.
            if (room.ChannelId == 0)
                room.ChannelId = currentChannelId++;

            for (int i = 0; i < room.Playlist.Count; i++)
            {
                room.Playlist[i].ID = currentPlaylistItemId++;
                room.Playlist[i].OwnerID = room.Host.OnlineID;
            }

            serverSideRooms.Add(room);
        }

        private static string describeChatRequest(APIRequest request)
        {
            switch (request)
            {
                case JoinChannelRequest:
                    return $"join {channelOf(request).Id}";

                case LeaveChannelRequest:
                    return $"leave {channelOf(request).Id}";

                case GetMessagesRequest getMessages:
                    return $"messages {getMessages.Channel.Id}";

                case MarkChannelAsReadRequest markAsRead:
                    return $"read {markAsRead.Channel.Id}";

                case PostMessageRequest post:
                    return $"post {post.Message.ChannelId}";

                default:
                    throw new ArgumentException($"{request} is not a chat request", nameof(request));
            }

            // The join and leave requests keep their channel to themselves.
            static Channel channelOf(APIRequest request)
                => (Channel)request.GetType().GetField("channel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(request)!;
        }

        private Room createResponseRoom(Room room, bool withParticipants)
        {
            var responseRoom = cloneRoom(room);

            // Password is hidden from the response, and is only propagated via HasPassword.
            responseRoom.Password = responseRoom.HasPassword ? Guid.NewGuid().ToString() : null;

            if (!withParticipants)
                responseRoom.RecentParticipants = [];

            return responseRoom;
        }

        private Room cloneRoom(Room source)
        {
            var result = JsonConvert.DeserializeObject<Room>(JsonConvert.SerializeObject(source));
            Debug.Assert(result != null);

            // When serialising, only beatmap IDs are sent to the server.
            // When deserialising, full beatmaps and IDs are expected to arrive.

            PlaylistItem? finalCurrentItem = result.CurrentPlaylistItem?.With(id: source.CurrentPlaylistItem!.ID, beatmap: new Optional<IBeatmapInfo>(source.CurrentPlaylistItem.Beatmap));
            PlaylistItem[] finalPlaylist = result.Playlist.Select((pi, i) => pi.With(id: source.Playlist[i].ID, beatmap: new Optional<IBeatmapInfo>(source.Playlist[i].Beatmap))).ToArray();

            // When setting the properties, we do a clear-then-add, otherwise equality comparers (that only compare by ID) pass early and members don't get replaced.
            result.CurrentPlaylistItem = null;
            result.CurrentPlaylistItem = finalCurrentItem;
            result.Playlist = [];
            result.Playlist = finalPlaylist;

            return result;
        }
    }
}
