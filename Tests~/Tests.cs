// The SDK against mock_server.py. Run with run.sh.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using SideQuestSDK;
using SideQuestSDK.Internal;
using UnityEngine;
using UnityEngine.Networking;

static class Tests
{
    const string Board = "b3177276-dd67-406d-aa14-94e7e814ed2a";
    const string Goal = "5f0c5b0e-6f3a-4a52-9d53-0b9e5f1b7a11";
    const string Plain = "9d2f8a44-1c0b-4f0e-8a67-3f1d2c4b5e66";

    static readonly string s_Url = Environment.GetEnvironmentVariable("MOCK_API_URL");
    static readonly HttpClient s_Http = new HttpClient();
    static int s_Checked, s_Failed;

    static int Main()
    {
        if (string.IsNullOrEmpty(s_Url)) throw new Exception("MOCK_API_URL is not set: run Tests~/run.sh");
        Player.Run(async () =>
        {
            await Environment_();
            await EveryCall();
            await Failures();
            await EveryFrame();
            await Refusals();
            await OddAnswers();
            await Screenshots();
            await CutOff();
            await PlayModeWithoutReload();
            Json();
            Formats();
            await Demo();
        });
        Console.WriteLine(s_Checked + " checks, " + s_Failed + " failed");
        return s_Failed == 0 ? 0 : 1;
    }

    static async Task Environment_()
    {
        Check("unavailable without a token", !SideQuest.Available && !SideQuest.HasPlayer);
        Check("nothing is sent", (await SideQuest.SubmitScore(10)).Code() == "unavailable");
        Check("no screenshot either", (await SideQuest.TakeScreenshot()).Code() == "unavailable");
        Check("nothing to allocate every frame", SideQuest.UnlockAchievement(Plain) == SideQuest.UnlockAchievement(Goal));

        Set("SIDEQUEST_API_URL", s_Url + "/");
        Set("SIDEQUEST_TOKEN", "test-token");
        Set("SIDEQUEST_USERNAME", "Zoë 🎮");
        Set("SIDEQUEST_PLAYER_ID", "p1");
        Set("SIDEQUEST_GAME_ID", "racer");
        Set("SIDEQUEST_LAUNCH_OPTION", "2");
        Set("SIDEQUEST_LEADERBOARD", Board);
        StartPlayMode();
        Check("available", SideQuest.Available && SideQuest.HasPlayer);
        Check("environment", SideQuest.ApiUrl == s_Url && SideQuest.PlayerName == "Zoë 🎮" && SideQuest.PlayerId == "p1"
            && SideQuest.GameId == "racer" && SideQuest.LaunchOption == 2 && SideQuest.LeaderboardId == Board);

        // A test token comes with fewer variables, but says who it is for.
        SideQuest.Configure(new SideQuestSettings { ApiUrl = s_Url, Token = Token("{\"sub\":\"p7\",\"name\":\"Zoë 🎮\",\"game\":\"racer\"}") });
        Check("player of the token", SideQuest.HasPlayer && SideQuest.PlayerId == "p7" && SideQuest.PlayerName == "Zoë 🎮" && SideQuest.GameId == "racer");
        SideQuest.Configure(new SideQuestSettings { ApiUrl = s_Url, Token = Token("{\"sub\":\"p7\",\"name\":\"Zoë\"}"), PlayerId = "p1", PlayerName = "Reese" });
        Check("the station's variables win", SideQuest.PlayerId == "p1" && SideQuest.PlayerName == "Reese");
        foreach (var token in new[] { Token("{}"), Token("[]"), "a.%%.c", "a.b", "..", "a..c" })
        {
            SideQuest.Configure(new SideQuestSettings { ApiUrl = s_Url, Token = token });
            Check("a guest with " + token, SideQuest.Available && !SideQuest.HasPlayer);
        }
    }

    static async Task EveryCall()
    {
        await Start();
        var me = await SideQuest.GetMe();
        Check("me", me.Ok && me.Data.GameSlug == "racer" && !me.Data.TestMode && me.Data.Player.Name == "Reese" && me.Data.ExpiresAt.Year == 2027);

        var score = await SideQuest.SubmitScore(1200, "{\"carColour\":\"red\",\"laps\":[1,2.5]}", detail: "Skyline \"GT\"");
        Check("score", score.Ok && score.Data.Stored && score.Data.RankIn(SideQuestPeriod.Day) == 1 && score.Data.RankIn(SideQuestPeriod.Year) == 0);
        Check("improved", score.Ok && score.Data.ImprovedIn(SideQuestPeriod.All) && score.Data.Best[SideQuestPeriod.All] == 1200);

        var page = await SideQuest.GetLeaderboard(SideQuestPeriod.All, limit: 5, offset: 0, key: "all");
        Check("leaderboard", page.Ok && page.Data.PeriodKey == "all" && page.Data.Me.Score == 1200 && page.Data.Leaderboard.MaxScore == 1000000);
        Check("entry", page.Ok && page.Data.Entries[0].IsMe && page.Data.Entries[0].PlayerId == "p1" && page.Data.Entries[0].Rank == 1);
        Check("detail", page.Ok && page.Data.Me.Detail == "Skyline \"GT\"");
        Check("metadata", page.Ok && page.Data.Me.MetadataJson == "{\"carColour\":\"red\",\"laps\":[1,2.5]}");
        Check("asks for what was asked", (await Mock()).Last() == "GET /leaderboards/" + Board + "?limit=5&period=all&key=all");

        var boards = await SideQuest.GetLeaderboards();
        Check("leaderboards", boards.Ok && boards.Data[0].Id == Board && boards.Data[0].HighestWins && boards.Data[0].Periods.Count == 2);

        var unlocked = new List<string>();
        SideQuest.AchievementUnlocked += (id, _) => unlocked.Add(id);
        SideQuest.AchievementUnlocked += (id, _) => throw new Exception("a handler of the game");
        var first = await SideQuest.UnlockAchievement(Plain);
        Check("unlock", first.Ok && first.Data.NewlyUnlocked && first.Data.Unlocked && first.Data.UnlockedAt != null);
        Check("a handler that throws breaks nothing", Debug.Logged.Contains("exception: a handler of the game"));
        var again = await SideQuest.UnlockAchievement(Plain);
        Check("unlock again, from memory", again.Ok && again.Data.Unlocked && !again.Data.NewlyUnlocked);
        var some = await SideQuest.SetAchievementProgress(Goal, 37);
        Check("progress", some.Ok && some.Data.Progress == 37 && some.Data.Goal == 100 && !some.Data.Unlocked);
        var goal = await SideQuest.SetAchievementProgress(Goal, 100);
        Check("goal", goal.Ok && goal.Data.NewlyUnlocked);
        Check("unlocked event", unlocked.SequenceEqual(new[] { Plain, Goal }));

        var achievements = await SideQuest.GetAchievements();
        Check("achievements", achievements.Ok && achievements.Data.Count == 2 && achievements.Data.All(a => a.Unlocked));
    }

    static async Task Failures()
    {
        await Start();
        var failed = new List<string>();
        SideQuest.RequestFailed += error => failed.Add(error.Code);
        SideQuest.RequestFailed += error => throw new Exception("a logger of the game");
        var refused = await SideQuest.SubmitScore(5000000);
        Check("refused", !refused.Ok && refused.Code() == "score_refused" && refused.Error.Status == 400 && refused.Data == null);
        Check("period", (await SideQuest.GetLeaderboard(SideQuestPeriod.Year)).Code() == "period_not_enabled");
        await Mock();
        Check("nan", (await SideQuest.SubmitScore(double.NaN)).Code() == "score_refused");
        Check("metadata that isn't JSON", (await SideQuest.SubmitScore(1, "{car:1}")).Code() == "score_refused");
        Check("negative progress", (await SideQuest.SetAchievementProgress(Goal, -1)).Code() == "bad_request");
        Check("none of it is sent", (await Mock()).Count == 0);
        // The reader forgives what the platform's would not.
        Check("metadata is sent as proper JSON", (await SideQuest.SubmitScore(1400, "{\"laps\":+03.,\"car\":\"a\tb\"}")).Ok
            && (await SideQuest.GetLeaderboard()).Data.Me.MetadataJson == "{\"laps\":3,\"car\":\"a\\tb\"}");
        Check("failed event", failed.SequenceEqual(new[] { "score_refused", "period_not_enabled", "score_refused", "score_refused", "bad_request" }));

        SideQuest.Configure(new SideQuestSettings { ApiUrl = s_Url, Token = "test-token" });
        Check("no leaderboard", (await SideQuest.SubmitScore(1)).Code() == "no_leaderboard");
        SideQuest.Configure(new SideQuestSettings { ApiUrl = s_Url, Token = "wrong", LeaderboardId = Board });
        Check("wrong token", (await SideQuest.SubmitScore(1)).Code() == "token_invalid");

        await Start();
        await Mock("{\"fail_next\":2}");
        Check("two retries", (await SideQuest.SubmitScore(1300)).Ok && (await Mock()).Count == 3);

        SideQuest.Retries = 0;
        SideQuest.TimeoutSeconds = 1;
        await Mock("{\"delay\":1.5}");
        Check("timeout", (await SideQuest.GetMe()).Code() == "timeout");
        await Mock();
        SideQuest.Configure(new SideQuestSettings { ApiUrl = "http://127.0.0.1:9/api/game/v1", Token = "test-token" });
        Check("no network", (await SideQuest.GetMe()).Code() == "network");

        // None of these can even be sent. They answer all the same, at once.
        SideQuest.Retries = 2;
        foreach (var url in new[] { "gs.side-quest.bar", "http://", "https://[" })
        {
            SideQuest.Configure(new SideQuestSettings { ApiUrl = url, Token = "test-token" });
            Check("address " + url, SideQuest.GetMe().IsCompleted && (await SideQuest.GetMe()).Code() == "network");
        }
        SideQuest.Configure(new SideQuestSettings { ApiUrl = s_Url, Token = "test\ntoken" });
        Check("a token with a line break", (await SideQuest.UnlockAchievement(Plain)).Code() == "network");
        Check("and again", (await SideQuest.UnlockAchievement(Plain)).Code() == "network");
        await Start();
        UnityWebRequest.AllowHttp = false;
        var insecure = await SideQuest.GetMe();
        Check("plain http not allowed", insecure.Code() == "network" && insecure.Error.Message == "Insecure connection not allowed");
        UnityWebRequest.AllowHttp = true;

        Debug.Logged.Clear();
        Check("another thread", (await Task.Run(() => SideQuest.UnlockAchievement(Plain))).Code() == "unavailable" && Debug.Logged.Count == 1);
        Check("then the right one", (await SideQuest.UnlockAchievement(Plain)).Ok);
        Check("a result nothing filled in", !default(SideQuestResult<ScoreResult>).Ok && default(SideQuestResult<ScoreResult>).ToString() == "No answer yet");
        Check("every request is disposed of", UnityWebRequest.Open == 0);
    }

    // Calls made every frame, or many at once, are not a request each.
    static async Task EveryFrame()
    {
        await Start();
        var newly = new List<string>();
        SideQuest.AchievementUnlocked += (id, _) => newly.Add(id);
        await Mock("{\"delay\":0.1}");
        var calls = new List<Task<SideQuestResult<AchievementResult>>>();
        for (var i = 0; i < 30; i++)
        {
            calls.Add(SideQuest.UnlockAchievement(Plain));
            await Task.Delay(4);
        }
        var unlocks = await Task.WhenAll(calls);
        Check("one unlock request", (await Mock()).SequenceEqual(new[] { "POST /achievements/" + Plain + "/unlock" }));
        Check("each call is answered", unlocks.All(r => r.Ok && r.Data.Unlocked));
        Check("one new unlock", unlocks.Count(r => r.Data.NewlyUnlocked) == 1);
        Check("then nothing to allocate", SideQuest.UnlockAchievement(Plain) == SideQuest.UnlockAchievement(Plain));

        await Start();
        await Mock("{\"delay\":0.05}");
        var steps = await Task.WhenAll(new[] { 1, 2, 60, 3, 100, 40 }.Select(value => SideQuest.SetAchievementProgress(Goal, value)));
        Check("the highest progress goes out", (await Mock()).Count == 2);
        Check("and answers the others", steps.Select(r => r.Data.Progress).SequenceEqual(new[] { 1, 100, 100, 100, 100, 100 }));
        Check("one new unlock among them", steps.Count(r => r.Data.NewlyUnlocked) == 1);

        await Start();
        await Mock("{\"delay\":0.05}");
        var mixed = await Task.WhenAll(SideQuest.SetAchievementProgress(Goal, 5), SideQuest.UnlockAchievement(Goal), SideQuest.SetAchievementProgress(Goal, 7));
        Check("an unlock is more than any progress", (await Mock()).Last() == "POST /achievements/" + Goal + "/unlock" && mixed.Last().Data.Unlocked);
        Check("signalled once", newly.SequenceEqual(new[] { Plain }));
        SideQuest.Configure(new SideQuestSettings { ApiUrl = s_Url, Token = "test-token" });
        Check("another player starts anew", (await SideQuest.UnlockAchievement(Goal)).Ok && (await Mock()).Count == 1);

        await Start();
        SideQuest.Retries = 0;
        await Mock("{\"delay\":0.05,\"fail_next\":1}");
        var failures = 0;
        SideQuest.RequestFailed += _ => failures++;
        var shared = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => SideQuest.UnlockAchievement(Plain)));
        Check("a failure is shared", shared.All(r => !r.Ok && r.Code() == "http_503") && (await Mock()).Count == 1 && failures == 1);
        Check("and may pass", (await SideQuest.UnlockAchievement(Plain)).Ok);

        // A test token behaves like a station's, but stores nothing.
        await Start();
        await Mock("{\"stored\":false}");
        var first = await SideQuest.UnlockAchievement(Plain);
        Check("test token", first.Ok && !first.Data.Stored && first.Data.NewlyUnlocked);
        var again = await SideQuest.UnlockAchievement(Plain);
        Check("test token, again", again.Ok && again.Data.Unlocked && !again.Data.NewlyUnlocked && (await Mock("{\"stored\":true}")).Count == 1);
    }

    static async Task Refusals()
    {
        await Start();
        var failures = 0;
        SideQuest.RequestFailed += _ => failures++;
        for (var i = 0; i < 3; i++) Check("refused " + i, (await SideQuest.UnlockAchievement("nope")).Code() == "not_found");
        Check("not asked again", (await Mock()).Count == 1 && failures == 1);
        Check("nor to allocate", SideQuest.UnlockAchievement("nope") == SideQuest.UnlockAchievement("nope"));
        Check("no goal", (await SideQuest.SetAchievementProgress(Plain, 3)).Code() == "no_goal");
        Check("an unlock is another matter", (await SideQuest.UnlockAchievement(Plain)).Ok);
        Check("no id", (await SideQuest.UnlockAchievement(null)).Code() == "not_found");
        await Mock();
        Check("the largest number is progress", (await SideQuest.SetAchievementProgress(Goal, int.MaxValue)).Ok && (await Mock()).Single().EndsWith("/progress"));

        await Start();
        SideQuest.RefusedSeconds = 0.05;
        await SideQuest.UnlockAchievement("nope");
        await Task.Delay(80);
        await SideQuest.UnlockAchievement("nope");
        Check("asked again later", (await Mock()).Count == 2);
        SideQuest.RefusedSeconds = 60;
    }

    // What a proxy or a login page answers.
    static async Task OddAnswers()
    {
        await Start();
        foreach (var body in new[] { "", "null", "[]", "<html>Sign in to the wifi</html>", "{\"leaderboards\":", "\"\\u12\"" })
        {
            await Mock("{\"answer_with\":[200," + Quote(body) + "]}");
            Check("odd answer " + body, (await SideQuest.GetLeaderboards()).Code() == "bad_response");
            Check("odd unlock " + body, (await SideQuest.UnlockAchievement(Plain)).Code() == "bad_response");
        }
        await Mock("{\"answer_with\":[200,\"{}\"]}");
        Check("nothing in it", (await SideQuest.GetLeaderboard()).Ok && (await SideQuest.GetAchievements()).Data.Count == 0 && (await SideQuest.GetMe()).Ok);
        await Mock("{\"answer_with\":[200,\"{\\\"leaderboards\\\":[null,3],\\\"entries\\\":[null,{}],\\\"improved\\\":[\\\"week\\\",1]}\"]}");
        Check("nor what was expected", (await SideQuest.GetLeaderboards()).Ok && (await SideQuest.GetLeaderboard()).Data.Entries.Count == 1 && (await SideQuest.SubmitScore(1)).Data.Improved.Count == 0);

        await Start();
        await Mock("{\"answer_with\":[404,\"404 page not found\"]}");
        Check("a proxy's 404", (await SideQuest.UnlockAchievement(Plain)).Code() == "http_404");
        await Mock();
        Check("is not the platform's", (await SideQuest.UnlockAchievement(Plain)).Ok);
    }

    static async Task Screenshots()
    {
        await Start();
        var shot = await SideQuest.TakeScreenshot(quality: 400);
        Check("screenshot", shot.Ok && shot.Data.Stored && shot.Data.Format == "jpg");
        Check("encoded on a worker", ImageConversion.Last == "R8G8B8_SRGB 64x36 q100 s worker");

        var texture = new Texture2D(8, 4, TextureFormat.RGBA32, false);
        Array.Fill(texture.Bytes, (byte)'a');
        var upload = SideQuest.UploadTexture(texture);
        Array.Fill(texture.Bytes, (byte)'b');
        Check("texture", (await upload).Ok && ImageConversion.Last == "R8G8B8A8_SRGB 8x4 q90 a worker");
        Check("other formats too", (await SideQuest.UploadTexture(new Texture2D(8, 4, TextureFormat.ARGB32, false), 0)).Ok && ImageConversion.Last.Contains("q1 ") && ImageConversion.Last.EndsWith("main"));
        Check("bytes", (await SideQuest.UploadScreenshot(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 0, 0, 0, 0, 0 })).Data.Format == "png");
        Check("not a picture", (await SideQuest.UploadScreenshot(Encoding.UTF8.GetBytes("hello, world"))).Code() == "not_an_image");

        await Mock();
        Check("no texture", (await SideQuest.UploadTexture(null)).Code() == "not_an_image");
        Check("not readable", (await SideQuest.UploadTexture(new Texture2D(8, 4, TextureFormat.RGB24, false) { isReadable = false })).Code() == "not_an_image");
        Check("compressed", (await SideQuest.UploadTexture(new Texture2D(8, 4, TextureFormat.DXT1, false))).Code() == "not_an_image");
        Check("no bytes", (await SideQuest.UploadScreenshot(new byte[0])).Code() == "not_an_image");
        Application.isBatchMode = true;
        Check("batch mode", (await SideQuest.TakeScreenshot()).Code() == "not_an_image");
        Application.isBatchMode = false;
        Check("none of it is sent", (await Mock()).Count == 0);

        await Mock("{\"fail_next\":1}");
        Check("never sent twice", (await SideQuest.TakeScreenshot()).Code() == "http_503" && (await Mock()).Count == 1);
        SideQuest.TimeoutSeconds = 1;
        await Mock("{\"delay\":1.3}");
        Check("a minute to upload", (await SideQuest.TakeScreenshot()).Ok);
        await Mock();
    }

    // The game destroys, or switches off, every object to start over.
    static async Task CutOff()
    {
        await Start();
        await Mock("{\"delay\":0.2}");
        var failures = 0;
        SideQuest.RequestFailed += _ => failures++;
        var calls = new Task[] { SideQuest.SubmitScore(5), SideQuest.UnlockAchievement(Plain), SideQuest.TakeScreenshot() };
        await Task.Delay(30);
        UnityEngine.Object.Destroy(GameObject.All.Last());
        Check("answered at once", calls.All(call => call.IsCompleted) && failures == 3);
        Check("with an error", ((Task<SideQuestResult<ScoreResult>>)calls[0]).Result.Code() == "network");
        await Mock();
        Check("and the next call works", (await SideQuest.UnlockAchievement(Plain)).Ok);
        var off = SideQuest.GetMe();
        GameObject.All.Last().SetActive(false);
        Check("switched off", (await off).Code() == "network" && (await SideQuest.GetMe()).Ok);

        var quitting = SideQuest.GetMe();
        Player.Quit();
        await Task.Delay(50);
        Check("nothing resumes while the game quits", !quitting.IsCompleted);
    }

    // With domain reload turned off, what a session left must not reach the next.
    static async Task PlayModeWithoutReload()
    {
        await Start();
        var heard = 0;
        SideQuest.AchievementUnlocked += (_, __) => heard++;
        SideQuest.Retries = 7;
        await SideQuest.UnlockAchievement(Plain);
        StartPlayMode();
        await Mock();
        Check("asks again", (await SideQuest.UnlockAchievement(Plain)).Ok && (await Mock()).Count == 1);
        Check("starts anew", heard == 1 && SideQuest.Retries == 2 && SideQuest.PlayerName == "Zoë 🎮");
        Application.isPlaying = false;
        Player.Quit();
        Check("outside Play mode", (await SideQuest.GetMe()).Code() == "unavailable");
        Application.isPlaying = true;
    }

    static void Json()
    {
        foreach (var json in new[] { "{}", "[]", "null", "true", "-1.5E+3", "\"\\u00e9\\n\\/\"", " { \"a\" : [ 1 , { } ] } " })
            Check("reads " + json, MiniJson.TryParse(json, out _));
        foreach (var json in new[] { null, "", "{", "[1,]", "{\"a\"}", "tru", "1 2", "\"\\u12\"", "\"", "nan", new string('[', 100000) })
            Check("refuses " + (json ?? "null").Substring(0, Math.Min(9, (json ?? "null").Length)), !MiniJson.TryParse(json, out _));
        // Forgiven in what the game passes on, written properly.
        MiniJson.TryParse("{\"a\":+01.,\"b\":\"x\ty\"}", out var value);
        Check("writes what it read", MiniJson.Write(value) == "{\"a\":1,\"b\":\"x\\ty\"}");
    }

    static void Formats()
    {
        Check("number", Format(1234567.891, false, 1, " pts ") == "1,234,567.9 pts" && Format(-1500, false, 0) == "-1,500");
        Check("rounding", Format(2.5, false, 0) == "3" && Format(0.5, false, 0) == "1" && Format(1.005, false, 2) == "1.01" && Format(9.996, false, 2) == "10.00");
        Check("a very large number", Format(4503599627370497, false, 0) == "4,503,599,627,370,497" && Format(1e300, false, 0).Length == 401);
        Check("time", Format(62345, true, 3) == "1:02.345" && Format(59999.9, true, 1) == "0:59.9" && Format(3723400, true, 1) == "1:02:03.4" && Format(0, true, 0) == "0:00");
    }

    static async Task Demo()
    {
        await Start();
        Debug.Logged.Clear();
        new GameObject("Demo").AddComponent<SideQuestDemo>().Message("Start");
        for (var i = 0; i < 400 && !Debug.Logged.Any(line => line.Contains("Screenshot saved")); i++) await Task.Delay(5);
        Check("demo", Debug.Logged.First() == "log: On a station as Reese" && Debug.Logged.Last() == "log: Screenshot saved (stored: True)."
            && Debug.Logged.Contains("log: #1 Reese 1,200 pts") && Debug.Logged.All(line => line.StartsWith("log: ")));
        var call = SideQuest.GetMe();
        var steps = 0;
        for (IEnumerator wait = call.AsCoroutine(); wait.MoveNext(); steps++) await Task.Delay(5);
        Check("in a coroutine", steps > 0 && call.Result.Ok);
    }

    // --- Helpers -----------------------------------------------------------

    /// <summary>A new session of the game, on a station as Reese, with a fresh mock.</summary>
    static async Task Start()
    {
        StartPlayMode();
        SideQuest.Configure(new SideQuestSettings { ApiUrl = s_Url, Token = "test-token", PlayerName = "Reese", PlayerId = "p1", LeaderboardId = Board });
        await Mock();
    }

    static void StartPlayMode()
    {
        typeof(SideQuest).GetMethod("ResetStatics", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null, null);
    }

    /// <summary>Resets the mock server, tells it what to do next, and gives the requests it got until now.</summary>
    static async Task<List<string>> Mock(string state = "{}")
    {
        var response = await s_Http.PostAsync(s_Url + "/mock", new StringContent(state));
        MiniJson.TryParse(await response.Content.ReadAsStringAsync(), out var answer);
        return ((Dictionary<string, object>)answer).List("requests").Cast<string>().ToList();
    }

    static string Format(double score, bool time, int decimals, string unit = "")
    {
        return SideQuest.FormatScore(score, new Leaderboard { IsTime = time, Decimals = decimals, Unit = unit });
    }

    static string Token(string claims)
    {
        return "e30." + Convert.ToBase64String(Encoding.UTF8.GetBytes(claims)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".c2ln";
    }

    static string Quote(string text)
    {
        var builder = new StringBuilder();
        MiniJson.WriteString(builder, text);
        return builder.ToString();
    }

    static string Code<T>(this SideQuestResult<T> result) { return result.Ok ? "ok" : result.Error.Code; }

    static void Set(string name, string value) { Environment.SetEnvironmentVariable(name, value); }

    static void Check(string what, bool passed)
    {
        s_Checked++;
        if (passed) return;
        s_Failed++;
        Console.WriteLine("FAILED: " + what);
    }
}
