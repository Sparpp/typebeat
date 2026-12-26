// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using osu.Framework.IO.Network;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The map review wire types: a server listing reads back through the game's own classes with nothing lost
    /// (including a flag kind this build does not know and fields it has never heard of), a listing from a server without
    /// the .osu history reads as having none, the review copy reads back with its charts' exact bytes, and a submission
    /// sends exactly the contracted flag fields and none of the client's or the server's own bookkeeping.
    /// </summary>
    [TestFixture]
    public class MapReviewWireTest
    {
        private const string api_root = "https://api.example.invalid";

        private const string list_json = @"{
  ""set_id"": 41,
  ""owner_id"": 7,
  ""reviewable"": true,
  ""can_moderate"": true,
  ""version_no"": 3,
  ""some_future_field"": { ""nested"": [1, 2] },
  ""beatmaps"": [
    { ""id"": 501, ""version"": ""Hard"", ""checksum"": ""0123456789abcdef0123456789abcdef"", ""collaborators"": [12], ""extra"": 1 }
  ],
  ""osu_history"": [
    { ""version_no"": 4, ""sha256"": ""aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"", ""filename"": ""future.osu"" },
    { ""version_no"": 3, ""sha256"": ""aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"" },
    { ""version_no"": 2, ""sha256"": ""bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"" }
  ],
  ""reviews"": [
    {
      ""id"": 900,
      ""version_no"": 3,
      ""current"": true,
      ""user_id"": 12,
      ""user"": { ""id"": 12, ""username"": ""reviewer"", ""avatar_url"": ""https://example.invalid/a.png"" },
      ""created_at"": ""2026-12-01T10:00:00Z"",
      ""updated_at"": ""2026-12-02T11:30:00Z"",
      ""hidden"": true,
      ""rating"": 5,
      ""flags"": [
        {
          ""id"": 7001,
          ""beatmap_id"": 501,
          ""kind"": ""smudge"",
          ""severity"": ""must_fix"",
          ""scope"": ""word"",
          ""line_index"": 4,
          ""line_count"": 2,
          ""unit_index"": 3,
          ""part"": ""boundary"",
          ""boundary_index"": 1,
          ""line_text"": ""I wanna dance"",
          ""word_text"": ""wanna"",
          ""anchor_ms"": 19720.5,
          ""word_start_ms"": 19500,
          ""word_end_ms"": 19900.25,
          ""target_ms"": 19650,
          ""target_count"": 2,
          ""target_split"": ""wa|nna"",
          ""text"": ""want to"",
          ""setting_screen"": ""setup"",
          ""setting_key"": ""setup/Resources/Background"",
          ""setting_label"": ""Resources: Background"",
          ""status"": ""wont_fix"",
          ""resolution_note"": ""intended"",
          ""resolved_at"": ""2026-12-03T09:15:00Z"",
          ""batch"": 2,
          ""created_at"": ""2026-12-01T10:00:00Z"",
          ""outdated"": true,
          ""colour_hint"": ""teal""
        }
      ]
    }
  ]
}";

        [Test]
        public void ListReadsBackWithEveryFieldPopulated()
        {
            var list = JsonConvert.DeserializeObject<APIMapReviewList>(list_json)!;

            assertEveryWireFieldSet(list);
            Assert.That(list.Beatmaps, Has.Count.EqualTo(1));
            assertEveryWireFieldSet(list.Beatmaps[0]);
            Assert.That(list.OsuHistory, Has.Count.EqualTo(3));
            list.OsuHistory!.ForEach(v => assertEveryWireFieldSet(v));
            Assert.That(list.OsuHistory.Select(v => v.VersionNo), Is.EqualTo(new[] { 4, 3, 2 }), "newest first, as sent");
            Assert.That(list.OsuHistory[2].Sha256, Is.EqualTo(new string('b', 64)));
            Assert.That(list.Reviews, Has.Count.EqualTo(1));

            var review = list.Reviews[0];
            assertEveryWireFieldSet(review);
            Assert.That(review.User!.Id, Is.EqualTo(12));
            Assert.That(review.User.Username, Is.EqualTo("reviewer"));
            Assert.That(review.User.AvatarUrl, Is.EqualTo("https://example.invalid/a.png"));
            Assert.That(review.Flags, Has.Count.EqualTo(1));

            var flag = review.Flags[0];
            // the server never sends the draft-only members; every other one must have arrived.
            assertEveryWireFieldSet(flag, "local_id", "beatmap_md5", "picked_part", "picked_boundary_index", "picked_anchor_ms", "converted");

            Assert.That(flag.Kind, Is.EqualTo("smudge"), "an unknown kind survives as its string");
            Assert.That(flag.IsDraft, Is.False);
            Assert.That(flag.Key, Is.EqualTo(7001));
            Assert.That(flag.WordEndMs, Is.EqualTo(19900.25));
            Assert.That(flag.SettingKey, Is.EqualTo("setup/Resources/Background"));
            Assert.That(flag.ResolvedAt, Is.EqualTo(new DateTimeOffset(2026, 12, 3, 9, 15, 0, TimeSpan.Zero)));
        }

        [Test]
        public void ReviewWithoutUserObjectKeepsItsAuthorId()
        {
            var review = JsonConvert.DeserializeObject<APIMapReview>(@"{ ""id"": 1, ""user_id"": 12, ""user"": null, ""flags"": [] }")!;

            Assert.That(review.User, Is.Null);
            Assert.That(review.UserId, Is.EqualTo(12));
        }

        [Test]
        public void ListFromAServerWithoutTheHistoryReadsWithNoHistory()
        {
            // an older server: no osu_history at all, and a field this build has never heard of.
            var older = JsonConvert.DeserializeObject<APIMapReviewList>(
                @"{ ""set_id"": 41, ""owner_id"": 7, ""reviewable"": true, ""version_no"": 3, ""beatmaps"": [], ""reviews"": [], ""later"": { ""x"": 1 } }")!;

            // a current server on a set with no stored files: present, and empty.
            var empty = JsonConvert.DeserializeObject<APIMapReviewList>(@"{ ""set_id"": 41, ""version_no"": 0, ""osu_history"": [] }")!;

            Assert.Multiple(() =>
            {
                Assert.That(older.OsuHistory, Is.Null, "absent means an older server");
                Assert.That(older.SetId, Is.EqualTo(41));
                Assert.That(older.VersionNo, Is.EqualTo(3));
                Assert.That(older.Reviewable, Is.True);
                Assert.That(empty.OsuHistory, Is.Not.Null.And.Empty);
            });
        }

        [Test]
        public void CopyReadsBackWithEveryFieldPopulated()
        {
            byte[] chart = { 0x74, 0x79, 0x70, 0x65, 0x21, 0x62, 0x65, 0x61, 0x74, 0x00, 0xff, 0x0d, 0x0a };

            string json = @"{
  ""version_no"": 3,
  ""files"": [
    { ""filename"": ""audio.mp3"", ""sha256"": """ + new string('c', 64) + @""", ""size"": 4200000, ""kind"": ""audio"" },
    { ""filename"": ""sb/hard.osu"", ""sha256"": """ + new string('d', 64) + @""", ""size"": 13 }
  ],
  ""charts"": [
    { ""sha256"": """ + new string('d', 64) + @""", ""content"": """ + Convert.ToBase64String(chart) + @""", ""md5"": ""x"" }
  ],
  ""expires"": 60
}";

            var copy = JsonConvert.DeserializeObject<APIMapReviewCopy>(json)!;

            assertEveryWireFieldSet(copy);
            Assert.That(copy.Files, Has.Count.EqualTo(2));
            copy.Files.ForEach(f => assertEveryWireFieldSet(f));
            Assert.That(copy.Charts, Has.Count.EqualTo(1));
            assertEveryWireFieldSet(copy.Charts[0]);

            Assert.Multiple(() =>
            {
                Assert.That(copy.VersionNo, Is.EqualTo(3));
                Assert.That(copy.Files[0].Filename, Is.EqualTo("audio.mp3"));
                Assert.That(copy.Files[0].Size, Is.EqualTo(4200000));
                Assert.That(copy.Files[1].Filename, Is.EqualTo("sb/hard.osu"));
                Assert.That(copy.Charts[0].Sha256, Is.EqualTo(copy.Files[1].Sha256));
                Assert.That(copy.Charts[0].Content, Is.EqualTo(chart), "base64 on the wire, the exact bytes in hand");
            });
        }

        [Test]
        public void TheFileRequestDownloadsToATemporaryFileOnItsRoute()
        {
            var api = new DummyAPIAccess();
            api.Endpoints.APIUrl = api_root;

            string sha = new string('e', 64);
            var request = new DownloadMapReviewFileRequest(41, sha);
            request.AttachAPI(api);

            var web = createWebRequest(request);
            string? temporary = typeof(APIDownloadRequest).GetField(@"filename", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(request) as string;

            try
            {
                Assert.Multiple(() =>
                {
                    Assert.That(web, Is.InstanceOf<FileWebRequest>());
                    Assert.That(web.Url, Is.EqualTo($"{api_root}/api/v2/beatmapsets/41/reviews/copy/files/{sha}"));
                    Assert.That(web.Method, Is.EqualTo(HttpMethod.Get));
                    Assert.That(temporary, Is.Not.Null);
                    Assert.That(System.IO.File.Exists(temporary), Is.True, "the body is written to a temporary file");
                    Assert.That(request.AllowsAnonymous, Is.False, "the copy routes are signed in only");
                    Assert.That(new GetMapReviewCopyRequest(41).AllowsAnonymous, Is.False);
                });
            }
            finally
            {
                if (temporary != null)
                    System.IO.File.Delete(temporary);
            }
        }

        [Test]
        public void DeletedReadsBack()
        {
            Assert.That(JsonConvert.DeserializeObject<APIMapReviewDeleted>(@"{ ""deleted"": true }")!.Deleted, Is.True);
        }

        [Test]
        public void SubmittedFlagCarriesExactlyTheContractedFields()
        {
            // a flag holding every member, bookkeeping included, so anything leaking into the body would show.
            var flag = JsonConvert.DeserializeObject<APIMapReviewList>(list_json)!.Reviews[0].Flags[0];
            flag.LocalId = -3;
            flag.Converted = true;
            flag.BeatmapMd5 = "0123456789abcdef0123456789abcdef";

            var setFlag = new APIMapReviewFlag
            {
                LocalId = -4,
                Kind = MapReviewWire.KIND_OTHER,
                Severity = MapReviewWire.SEVERITY_SUGGESTION,
                Scope = MapReviewWire.SCOPE_SET,
                Text = "title is misspelled",
            };

            var settingFlag = new APIMapReviewFlag
            {
                LocalId = -5,
                Kind = MapReviewWire.KIND_OTHER,
                Severity = MapReviewWire.SEVERITY_MUST_FIX,
                Scope = MapReviewWire.SCOPE_SETTING,
                SettingScreen = MapReviewWire.SCREEN_TIMING,
                SettingKey = "timing/Offset",
                SettingLabel = "Offset",
            };

            var request = new SubmitMapReviewRequest(41, 3, new[] { flag, setFlag, settingFlag });
            var body = JObject.Parse(request.Body);

            Assert.That(names(body), Is.EquivalentTo(new[] { "version_no", "flags" }));
            Assert.That(body["version_no"]!.Value<int>(), Is.EqualTo(3));

            string[] expected =
            {
                "beatmap_id", "kind", "severity", "scope", "line_index", "line_count", "unit_index", "part",
                "boundary_index", "line_text", "word_text", "anchor_ms", "word_start_ms", "word_end_ms", "target_ms",
                "target_count", "target_split", "text", "beatmap_md5", "setting_screen", "setting_key", "setting_label",
            };

            var sent = body["flags"]!.Children<JObject>().ToList();
            Assert.That(sent, Has.Count.EqualTo(3));

            // a flag with every field set sends every contracted field and nothing else.
            Assert.That(names(sent[0]), Is.EquivalentTo(expected));

            // the fields a scope does not use are absent, not null.
            Assert.That(names(sent[1]), Is.EquivalentTo(new[] { "kind", "severity", "scope", "text" }));
            Assert.That(names(sent[2]), Is.EquivalentTo(new[] { "kind", "severity", "scope", "setting_screen", "setting_key", "setting_label" }));

            foreach (var item in sent)
            {
                foreach (string bookkeeping in new[] { "local_id", "picked_part", "picked_boundary_index", "picked_anchor_ms", "converted", "id", "status", "batch" })
                    Assert.That(names(item), Does.Not.Contain(bookkeeping));
            }

            // the values are the flag's own, not defaults.
            Assert.That(sent[0]["beatmap_id"]!.Value<long>(), Is.EqualTo(501));
            Assert.That(sent[0]["target_split"]!.Value<string>(), Is.EqualTo("wa|nna"));
            Assert.That(sent[0]["beatmap_md5"]!.Value<string>(), Is.EqualTo(flag.BeatmapMd5));
            Assert.That(sent[1]["text"]!.Value<string>(), Is.EqualTo("title is misspelled"));
            Assert.That(sent[2]["setting_screen"]!.Value<string>(), Is.EqualTo("timing"));
            Assert.That(sent[2]["setting_key"]!.Value<string>(), Is.EqualTo("timing/Offset"));
            Assert.That(sent[2]["setting_label"]!.Value<string>(), Is.EqualTo("Offset"));
        }

        [Test]
        public void EachRequestGoesToItsRouteWithItsMethod()
        {
            var api = new DummyAPIAccess();
            api.Endpoints.APIUrl = api_root;

            var cases = new (APIRequest Request, HttpMethod Method, string Path)[]
            {
                (new GetMapReviewsRequest(41), HttpMethod.Get, "beatmapsets/41/reviews"),
                (new SubmitMapReviewRequest(41, 3, new[] { new APIMapReviewFlag { Scope = MapReviewWire.SCOPE_SET } }), HttpMethod.Post, "beatmapsets/41/reviews"),
                (new WithdrawMapReviewFlagRequest(41, 7001), HttpMethod.Delete, "beatmapsets/41/reviews/flags/7001"),
                (new ResolveMapReviewFlagRequest(41, 7001, MapReviewWire.STATUS_FIXED, null), HttpMethod.Post, "beatmapsets/41/reviews/flags/7001/resolve"),
                (new HideMapReviewRequest(41, 900, true), HttpMethod.Post, "beatmapsets/41/reviews/900/hide"),
                (new DeleteMapReviewRequest(41, 900), HttpMethod.Delete, "beatmapsets/41/reviews/900"),
                (new GetMapReviewCopyRequest(41), HttpMethod.Get, "beatmapsets/41/reviews/copy"),
                (new EditMapReviewFlagRequest(41, 7001, new APIMapReviewFlag()), HttpMethod.Patch, "beatmapsets/41/reviews/flags/7001"),
                (new GetMapReviewActivityRequest(null), HttpMethod.Get, "me/map-review-activity"),
            };

            Assert.Multiple(() =>
            {
                foreach (var (request, method, path) in cases)
                {
                    request.AttachAPI(api);
                    var web = createWebRequest(request);

                    Assert.That(web.Url, Is.EqualTo($"{api_root}/api/v2/{path}"), request.GetType().Name);
                    Assert.That(web.Method, Is.EqualTo(method), request.GetType().Name);
                }
            });
        }

        [Test]
        public void ResolveSendsTheNoteOnlyWhenThereIsOne()
        {
            var wontFix = JObject.Parse(new ResolveMapReviewFlagRequest(41, 7001, MapReviewWire.STATUS_WONT_FIX, "intended").Body);
            Assert.That(names(wontFix), Is.EquivalentTo(new[] { "status", "note" }));
            Assert.That(wontFix["status"]!.Value<string>(), Is.EqualTo("wont_fix"));
            Assert.That(wontFix["note"]!.Value<string>(), Is.EqualTo("intended"));

            var fixedBody = JObject.Parse(new ResolveMapReviewFlagRequest(41, 7001, MapReviewWire.STATUS_FIXED, null).Body);
            Assert.That(names(fixedBody), Is.EquivalentTo(new[] { "status" }));
            Assert.That(fixedBody["status"]!.Value<string>(), Is.EqualTo("fixed"));
        }

        [Test]
        public void HideSendsTheWantedState()
        {
            foreach (bool hidden in new[] { true, false })
            {
                var body = JObject.Parse(new HideMapReviewRequest(41, 900, hidden).Body);

                Assert.That(names(body), Is.EquivalentTo(new[] { "hidden" }));
                Assert.That(body["hidden"]!.Value<bool>(), Is.EqualTo(hidden));
            }
        }

        [Test]
        public void SubmissionBodyIsFixedWhenTheRequestIsMade()
        {
            var flag = new APIMapReviewFlag { Kind = MapReviewWire.KIND_OTHER, Scope = MapReviewWire.SCOPE_DIFFICULTY, Text = "before" };
            var request = new SubmitMapReviewRequest(41, 3, new[] { flag });

            flag.Text = "after";

            Assert.That(JObject.Parse(request.Body)["flags"]![0]!["text"]!.Value<string>(), Is.EqualTo("before"));
        }

        private static IEnumerable<string> names(JObject obj) => obj.Properties().Select(p => p.Name);

        /// <summary>
        /// <c>CreateWebRequest</c> is protected all the way up the hierarchy, so reading the built request needs
        /// reflection (the same seam <c>ApiHostFailoverTest</c> uses). Invoking the base method still dispatches
        /// virtually, so this observes exactly what <c>Perform</c> would build.
        /// </summary>
        private static WebRequest createWebRequest(APIRequest request)
        {
            var method = typeof(APIRequest).GetMethod(@"CreateWebRequest", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "APIRequest.CreateWebRequest has been renamed; this pin needs updating.");
            return (WebRequest)method!.Invoke(request, Array.Empty<object>())!;
        }

        /// <summary>
        /// Every <see cref="JsonPropertyAttribute"/> member of <paramref name="value"/> holds something other than
        /// its type's default, which proves its wire name matched a field of the body.
        /// </summary>
        private static void assertEveryWireFieldSet(object value, params string[] except)
        {
            foreach (var property in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                string? name = property.GetCustomAttribute<JsonPropertyAttribute>()?.PropertyName;
                if (name == null || except.Contains(name))
                    continue;

                object? actual = property.GetValue(value);
                Type type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                object? empty = type.IsValueType && Nullable.GetUnderlyingType(property.PropertyType) == null ? Activator.CreateInstance(type) : null;

                Assert.That(actual, Is.Not.Null, $"{value.GetType().Name}.{name}");
                Assert.That(actual, Is.Not.EqualTo(empty), $"{value.GetType().Name}.{name}");

                if (actual is string text)
                    Assert.That(text, Is.Not.Empty, $"{value.GetType().Name}.{name}");
            }
        }
    }
}
