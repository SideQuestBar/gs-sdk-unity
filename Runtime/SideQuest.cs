// Copyright (c) 2026 SideQuest Bar / Sealman Studio. MIT License.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using SideQuestSDK.Internal;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace SideQuestSDK
{
    /// <summary>
    /// Leaderboards, achievements, screenshots and the signed-in player on
    /// SideQuest game stations.
    /// <para>
    /// Every call returns a task that never fails: await it for a
    /// <see cref="SideQuestResult{T}"/>, or don't when the answer doesn't
    /// matter. From a coroutine, <c>yield return task.AsCoroutine()</c>.
    /// </para>
    /// <para>
    /// Away from a station there is no token: <see cref="Available"/> is false
    /// and every call answers <c>unavailable</c> at once, without a request.
    /// </para>
    /// Call it from the main thread, in Play mode or in a build.
    /// </summary>
    public static class SideQuest
    {
        public const string Version = "1.1.0";

        /// <summary>Seconds before an attempt is given up. A screenshot has a minute.</summary>
        public static int TimeoutSeconds = 10;
        /// <summary>Extra attempts after a network error, a timeout or a 5xx answer.</summary>
        public static int Retries = 2;

        /// <summary>A call failed, for any reason but <c>unavailable</c>: a place to log.</summary>
        public static event Action<SideQuestError> RequestFailed;
        /// <summary>An achievement was unlocked by a call of this game, just now.</summary>
        public static event Action<string, AchievementResult> AchievementUnlocked;

        static bool s_Loaded;
        static string s_ApiUrl = "";
        static string s_Token = "";
        static string s_PlayerName = "";
        static string s_PlayerId = "";
        static string s_GameId = "";
        static int s_LaunchOption;
        static string s_LeaderboardId = "";
        static readonly Dictionary<string, AchievementState> s_Achievements = new Dictionary<string, AchievementState>();

        // How long an achievement the platform refused isn't asked about again. Shorter in the tests.
        internal static double RefusedSeconds = 60;
        // A picture takes longer to send than the rest.
        const int UploadTimeoutSeconds = 60;
        // Reported like progress: more than any other.
        const long Unlock = long.MaxValue;

        /// <summary>Whether the game has a token: false away from a station.</summary>
        public static bool Available { get { Load(); return s_ApiUrl.Length > 0 && s_Token.Length > 0; } }
        /// <summary>Whether a player is signed in on the station (false for a guest).</summary>
        public static bool HasPlayer { get { Load(); return s_PlayerId.Length > 0; } }
        /// <summary>The signed-in player's name, or empty for a guest.</summary>
        public static string PlayerName { get { Load(); return s_PlayerName; } }
        /// <summary>The signed-in player's id, or empty for a guest.</summary>
        public static string PlayerId { get { Load(); return s_PlayerId; } }
        /// <summary>The game's id (its package folder name).</summary>
        public static string GameId { get { Load(); return s_GameId; } }
        /// <summary>The launch option the player picked (1, 2, …), or 0.</summary>
        public static int LaunchOption { get { Load(); return s_LaunchOption; } }
        /// <summary>The id of the leaderboard that launch option shows, or empty.</summary>
        public static string LeaderboardId { get { Load(); return s_LeaderboardId; } }
        /// <summary><c>SIDEQUEST_API_URL</c> without a trailing slash, or empty.</summary>
        public static string ApiUrl { get { Load(); return s_ApiUrl; } }

        /// <summary>
        /// Sets by hand what the station's environment variables normally
        /// provide: to try a test token in the Editor, whose environment is the
        /// one it was started with. The player and the game's id come from the
        /// token when they are left out.
        /// </summary>
        public static void Configure(SideQuestSettings settings)
        {
            s_Loaded = true;
            s_ApiUrl = (settings.ApiUrl ?? "").TrimEnd('/');
            s_Token = settings.Token ?? "";
            s_PlayerName = settings.PlayerName ?? "";
            s_PlayerId = settings.PlayerId ?? "";
            s_GameId = settings.GameId ?? "";
            s_LaunchOption = settings.LaunchOption;
            s_LeaderboardId = settings.LeaderboardId ?? "";
            ReadToken();
            s_Achievements.Clear();
        }

        /// <summary>Who and what the token is for: a quick check that everything is set up.</summary>
        public static Task<SideQuestResult<SideQuestMe>> GetMe()
        {
            return Send("GET", "/me", null, SideQuestMe.From);
        }

        /// <summary>Every leaderboard of the game.</summary>
        public static Task<SideQuestResult<IReadOnlyList<Leaderboard>>> GetLeaderboards()
        {
            return Send<IReadOnlyList<Leaderboard>>("GET", "/leaderboards", null, d =>
            {
                var boards = new List<Leaderboard>();
                var list = d.List("leaderboards");
                if (list != null)
                    foreach (var item in list) boards.Add(Leaderboard.From(item as Dictionary<string, object>));
                return boards;
            });
        }

        /// <summary>One page of a leaderboard, with the player's own entry.</summary>
        /// <param name="period">Default: the leaderboard's first ranking.</param>
        /// <param name="limit">1 to 100.</param>
        /// <param name="leaderboardId">Default: the launch option's leaderboard (<see cref="LeaderboardId"/>).</param>
        /// <param name="key">An earlier day, month or year: <c>2026-12-16</c>, <c>2026-11</c>, <c>2025</c>.</param>
        public static Task<SideQuestResult<LeaderboardPage>> GetLeaderboard(
            SideQuestPeriod? period = null, int limit = 10, int offset = 0, string leaderboardId = null, string key = null)
        {
            var id = string.IsNullOrEmpty(leaderboardId) ? LeaderboardId : leaderboardId;
            if (string.IsNullOrEmpty(id)) return NoLeaderboard<LeaderboardPage>();
            var path = new StringBuilder("/leaderboards/").Append(Uri.EscapeDataString(id));
            path.Append("?limit=").Append(limit.ToString(CultureInfo.InvariantCulture));
            if (period.HasValue) path.Append("&period=").Append(PeriodNames.Of(period.Value));
            if (!string.IsNullOrEmpty(key)) path.Append("&key=").Append(Uri.EscapeDataString(key));
            if (offset > 0) path.Append("&offset=").Append(offset.ToString(CultureInfo.InvariantCulture));
            return Send("GET", path.ToString(), null, LeaderboardPage.From);
        }

        /// <summary>
        /// Submits a score for the signed-in player. Only their best per ranking
        /// is kept, so send every score: the answer says where it improved.
        /// A time is sent in milliseconds.
        /// </summary>
        /// <param name="metadataJson">Any JSON up to 1 KiB, kept with the player's best: <c>JsonUtility.ToJson(run)</c>.</param>
        /// <param name="leaderboardId">Default: the launch option's leaderboard (<see cref="LeaderboardId"/>).</param>
        /// <param name="detail">A short text about the run (the car, the character), shown in parentheses next to the score. Cut to 64 characters.</param>
        public static Task<SideQuestResult<ScoreResult>> SubmitScore(double score, string metadataJson = null, string leaderboardId = null, string detail = null)
        {
            var id = string.IsNullOrEmpty(leaderboardId) ? LeaderboardId : leaderboardId;
            if (string.IsNullOrEmpty(id)) return NoLeaderboard<ScoreResult>();
            if (double.IsNaN(score) || double.IsInfinity(score))
                return Local<ScoreResult>("score_refused", "The score must be a finite number.");
            var body = new StringBuilder("{\"score\":").Append(MiniJson.Number(score));
            if (!string.IsNullOrEmpty(metadataJson))
            {
                object metadata;
                if (!MiniJson.TryParse(metadataJson, out metadata))
                    return Local<ScoreResult>("score_refused", "metadata must be JSON.");
                // Written anew: the reader is more forgiving than the platform's.
                body.Append(",\"metadata\":").Append(MiniJson.Write(metadata));
            }
            if (!string.IsNullOrEmpty(detail))
            {
                body.Append(",\"detail\":");
                MiniJson.WriteString(body, detail);
            }
            body.Append('}');
            return Send("POST", "/leaderboards/" + Uri.EscapeDataString(id) + "/scores", body.ToString(), ScoreResult.From);
        }

        /// <summary>The game's achievements with the player's progress, secret ones included.</summary>
        public static Task<SideQuestResult<IReadOnlyList<Achievement>>> GetAchievements()
        {
            return Send<IReadOnlyList<Achievement>>("GET", "/achievements", null, d =>
            {
                var achievements = new List<Achievement>();
                var list = d.List("achievements");
                if (list != null)
                    foreach (var item in list) achievements.Add(Achievement.From(item as Dictionary<string, object>));
                return achievements;
            });
        }

        /// <summary>
        /// Unlocks an achievement for the signed-in player. Call it whenever the
        /// condition is met, every frame if that is simplest: it is sent once,
        /// then answered from memory.
        /// </summary>
        /// <param name="notify">False when the game shows its own "unlocked" message and the station's isn't wanted as well.</param>
        public static Task<SideQuestResult<AchievementResult>> UnlockAchievement(string achievementId, bool notify = true)
        {
            return Report(achievementId ?? "", Unlock, notify);
        }

        /// <summary>
        /// Reports progress towards an achievement with a goal: the total so
        /// far, not the increase. Reaching the goal unlocks it. Call it as often
        /// as you like: a value that isn't higher than the last one is answered
        /// from memory.
        /// </summary>
        public static Task<SideQuestResult<AchievementResult>> SetAchievementProgress(string achievementId, int progress, bool notify = true)
        {
            if (progress < 0) return Local<AchievementResult>("bad_request", "progress must be 0 or more.");
            return Report(achievementId ?? "", progress, notify);
        }

        /// <summary>
        /// Saves what is on screen to the signed-in player's gallery, like a
        /// screenshot taken with the controller's Share button. At most 10 a
        /// minute per player.
        /// <para>
        /// The frame is read once it is drawn and encoded on a worker thread, so
        /// the game doesn't hitch.
        /// </para>
        /// </summary>
        /// <param name="quality">JPEG quality, 1 to 100.</param>
        public static Task<SideQuestResult<ScreenshotResult>> TakeScreenshot(int quality = 90)
        {
            if (!Available) return Unavailable<ScreenshotResult>();
            // The end of a frame, which the capture waits for, never comes there.
            if (Application.isBatchMode) return Local<ScreenshotResult>("not_an_image", "Nothing is drawn in batch mode.");
            return Run<ScreenshotResult>(done => Capture(Mathf.Clamp(quality, 1, 100), done));
        }

        /// <summary>
        /// Saves a readable, uncompressed texture to the player's gallery, as
        /// JPEG. One in RGB24 or RGBA32 is encoded on a worker thread.
        /// </summary>
        /// <param name="quality">JPEG quality, 1 to 100.</param>
        public static Task<SideQuestResult<ScreenshotResult>> UploadTexture(Texture2D texture, int quality = 90)
        {
            if (!Available) return Unavailable<ScreenshotResult>();
            quality = Mathf.Clamp(quality, 1, 100);
            byte[] jpeg = null;
            try
            {
                if (texture != null)
                {
                    if (texture.format == TextureFormat.RGB24 || texture.format == TextureFormat.RGBA32)
                    {
                        var pixels = texture.GetPixelData<byte>(0).ToArray();
                        var format = texture.graphicsFormat;
                        int width = texture.width, height = texture.height;
                        return Run<ScreenshotResult>(done => EncodeAndUpload(pixels, format, width, height, quality, done));
                    }
                    jpeg = texture.EncodeToJPG(quality);
                }
            }
            catch (Exception)
            {
                jpeg = null; // not readable
            }
            if (jpeg == null || jpeg.Length == 0)
                return Local<ScreenshotResult>("not_an_image", "The texture could not be encoded: it must be readable and uncompressed.");
            return UploadScreenshot(jpeg, "image/jpeg");
        }

        /// <summary>Saves an encoded PNG, JPEG or WebP (up to 16 MiB) to the player's gallery.</summary>
        public static Task<SideQuestResult<ScreenshotResult>> UploadScreenshot(byte[] image, string contentType = null)
        {
            if (image == null || image.Length == 0)
                return Local<ScreenshotResult>("not_an_image", "The image is empty.");
            if (!Available) return Unavailable<ScreenshotResult>();
            return Run<ScreenshotResult>(done => Upload(image, contentType ?? SniffContentType(image), done));
        }

        /// <summary>
        /// A score as SideQuest shows it: <c>12,345 pts</c> for a number,
        /// <c>1:02.345</c> for a time.
        /// </summary>
        public static string FormatScore(double score, Leaderboard leaderboard)
        {
            var decimals = Mathf.Clamp(leaderboard.Decimals, 0, 3);
            if (leaderboard.IsTime)
            {
                var sign = score < 0 ? "-" : "";
                var ms = Math.Abs(score);
                // Truncated, like a stopwatch: 59.9996 s never shows as 1:00.000.
                var units = (long)Math.Floor(ms / Math.Pow(10, 3 - decimals));
                var fraction = decimals > 0
                    ? "." + (units % (long)Math.Pow(10, decimals)).ToString(CultureInfo.InvariantCulture).PadLeft(decimals, '0')
                    : "";
                var total = (long)Math.Floor(ms / 1000);
                var h = total / 3600;
                var m = total % 3600 / 60;
                var ss = (total % 60).ToString("00", CultureInfo.InvariantCulture);
                return h > 0
                    ? sign + h + ":" + m.ToString("00", CultureInfo.InvariantCulture) + ":" + ss + fraction
                    : sign + m + ":" + ss + fraction;
            }
            // Halves go up, like on the website, by the digits a score is written
            // with: the double nearest to 1.005 is a hair less.
            decimal exact;
            var text = decimal.TryParse(score.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out exact)
                ? Math.Round(exact, decimals, MidpointRounding.AwayFromZero).ToString("N" + decimals, CultureInfo.InvariantCulture)
                : score.ToString("N" + decimals, CultureInfo.InvariantCulture);
            var unit = (leaderboard.Unit ?? "").Trim();
            return unit.Length > 0 ? text + " " + unit : text;
        }

        // --- Internals ---------------------------------------------------------

        static void Load()
        {
            if (s_Loaded) return;
            s_Loaded = true;
            s_ApiUrl = Env("SIDEQUEST_API_URL").TrimEnd('/');
            s_Token = Env("SIDEQUEST_TOKEN");
            s_PlayerName = Env("SIDEQUEST_USERNAME");
            s_PlayerId = Env("SIDEQUEST_PLAYER_ID");
            s_GameId = Env("SIDEQUEST_GAME_ID");
            int.TryParse(Env("SIDEQUEST_LAUNCH_OPTION"), NumberStyles.Integer, CultureInfo.InvariantCulture, out s_LaunchOption);
            s_LeaderboardId = Env("SIDEQUEST_LEADERBOARD");
            ReadToken();
        }

        // Who the token says it is for, to fill in the variables that aren't set:
        // a test token comes without the player's id. Whether it is valid is for
        // the platform to say.
        static void ReadToken()
        {
            var parts = s_Token.Split('.');
            if (parts.Length != 3) return;
            object json;
            try
            {
                var payload = parts[1].Replace('-', '+').Replace('_', '/');
                payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
                MiniJson.TryParse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)), out json);
            }
            catch (FormatException)
            {
                return;
            }
            var claims = json as Dictionary<string, object>;
            if (s_PlayerName.Length == 0) s_PlayerName = claims.Text("name");
            if (s_PlayerId.Length == 0) s_PlayerId = claims.Text("sub");
            if (s_GameId.Length == 0) s_GameId = claims.Text("game");
        }

        static string Env(string name)
        {
            try
            {
                return Environment.GetEnvironmentVariable(name) ?? "";
            }
            catch (Exception)
            {
                return ""; // platforms without an environment
            }
        }

        // With domain reload turned off, statics outlive Play mode.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_Loaded = false;
            s_Achievements.Clear();
            RequestFailed = null;
            AchievementUnlocked = null;
            TimeoutSeconds = 10;
            Retries = 2;
        }

        static Task<SideQuestResult<T>> Unavailable<T>()
        {
            return NotOnAStation<T>.Answer;
        }

        // Always the same one, for the calls a game makes every frame.
        static class NotOnAStation<T>
        {
            public static readonly Task<SideQuestResult<T>> Answer = Task.FromResult(new SideQuestResult<T>(
                new SideQuestError("unavailable", "No SideQuest token: the game was not started by a station.")));
        }

        static Task<SideQuestResult<T>> Local<T>(string code, string message)
        {
            if (!Available) return Unavailable<T>();
            return Task.FromResult(Failed<T>(new SideQuestError(code, message)));
        }

        static Task<SideQuestResult<T>> NoLeaderboard<T>()
        {
            return Local<T>("no_leaderboard", "No leaderboard id given, and this launch option has none (SIDEQUEST_LEADERBOARD).");
        }

        static SideQuestResult<T> Failed<T>(SideQuestError error)
        {
            var handler = RequestFailed;
            if (handler != null)
            {
                try
                {
                    handler(error);
                }
                catch (Exception e)
                {
                    Debug.LogException(e); // a logger must not break the game
                }
            }
            return new SideQuestResult<T>(error);
        }

        // What is known about an achievement, so that calls made every frame don't
        // become a request every frame.
        sealed class AchievementState
        {
            // The platform's last answer, for calls that ask for no more.
            public AchievementResult Known;
            public Task<SideQuestResult<AchievementResult>> KnownAnswer;
            // What it last refused.
            public Refusal UnlockRefusal;
            public Refusal ProgressRefusal;
            // The request on its way.
            public PendingReport Sending;
        }

        sealed class Refusal
        {
            public Task<SideQuestResult<AchievementResult>> Answer;
            public Stopwatch Age;
        }

        sealed class PendingReport
        {
            public long Progress;
            public Task<SideQuestResult<AchievementResult>> Answer;
            // The same answer for the other calls it covers, for whom nothing is newly unlocked.
            public Task<SideQuestResult<AchievementResult>> SharedAnswer;
            // The most that calls made since then asked for.
            public long Highest;
        }

        // There is never more than one request per achievement on its way. Calls
        // that ask for no more than it does share its answer; the others wait for
        // it, and then go out as one, with the highest progress.
        static Task<SideQuestResult<AchievementResult>> Report(string id, long progress, bool notify)
        {
            if (!Available) return Unavailable<AchievementResult>();
            AchievementState state;
            if (!s_Achievements.TryGetValue(id, out state)) s_Achievements[id] = state = new AchievementState();
            if (state.Known != null && (state.Known.Unlocked || progress <= state.Known.Progress)) return state.KnownAnswer;
            var refusal = progress == Unlock ? state.UnlockRefusal : state.ProgressRefusal;
            if (refusal != null && refusal.Age.Elapsed.TotalSeconds < RefusedSeconds) return refusal.Answer;

            var current = state.Sending;
            if (current == null) return SendReport(state, id, progress, notify);
            if (progress <= current.Progress)
                return current.SharedAnswer ?? (current.SharedAnswer = SeenAgain(current.Answer));
            current.Highest = Math.Max(current.Highest, progress);
            return ReportNext(current, id, notify);
        }

        static async Task<SideQuestResult<AchievementResult>> SeenAgain(Task<SideQuestResult<AchievementResult>> answer)
        {
            var result = await answer;
            return result.Ok ? new SideQuestResult<AchievementResult>(result.Data.SeenAgain()) : result;
        }

        static async Task<SideQuestResult<AchievementResult>> ReportNext(PendingReport current, string id, bool notify)
        {
            await current.Answer;
            return await Report(id, current.Highest, notify);
        }

        static Task<SideQuestResult<AchievementResult>> SendReport(AchievementState state, string id, long progress, bool notify)
        {
            var unlock = progress == Unlock;
            var body = new StringBuilder("{");
            if (!unlock) body.Append("\"progress\":").Append(progress.ToString(CultureInfo.InvariantCulture));
            if (!notify) body.Append(unlock ? "" : ",").Append("\"notify\":false");
            body.Append('}');

            var report = new PendingReport { Progress = progress };
            state.Sending = report;
            report.Answer = Send("POST", "/achievements/" + Uri.EscapeDataString(id) + (unlock ? "/unlock" : "/progress"),
                body.ToString(), AchievementResult.From, result =>
                {
                    state.Sending = null;
                    if (result.Ok)
                    {
                        state.Known = result.Data.SeenAgain();
                        state.KnownAnswer = Task.FromResult(new SideQuestResult<AchievementResult>(state.Known));
                        if (result.Data.NewlyUnlocked) RaiseUnlocked(id, result.Data);
                    }
                    else if (result.Error.Status >= 400 && result.Error.Status < 500 && !result.Error.Code.StartsWith("http_", StringComparison.Ordinal))
                    {
                        // The API's own refusal, not a proxy's: asking again would change nothing.
                        var refusal = new Refusal { Answer = Task.FromResult(result), Age = Stopwatch.StartNew() };
                        if (unlock) state.UnlockRefusal = refusal;
                        else state.ProgressRefusal = refusal;
                    }
                });
            if (report.Answer.IsCompleted) state.Sending = null; // it couldn't even be sent
            return report.Answer;
        }

        static void RaiseUnlocked(string id, AchievementResult result)
        {
            var handler = AchievementUnlocked;
            if (handler == null) return;
            try
            {
                handler(id, result);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        static Task<SideQuestResult<T>> Send<T>(
            string method, string path, string json,
            Func<Dictionary<string, object>, T> parse, Action<SideQuestResult<T>> onAnswer = null)
        {
            if (!Available) return Unavailable<T>();
            var body = json == null ? null : Encoding.UTF8.GetBytes(json);
            return Run(done => Request(method, path, body, "application/json", Mathf.Max(0, Retries), TimeoutSeconds, parse, done), onAnswer);
        }

        // Starts a coroutine that ends by calling `done` with the answer, and
        // answers for it when it can't: a task never stays without one.
        static Task<SideQuestResult<T>> Run<T>(Func<Action<SideQuestResult<T>>, IEnumerator> routine, Action<SideQuestResult<T>> onAnswer = null)
        {
            var completion = new TaskCompletionSource<SideQuestResult<T>>();
            Runner runner = null;
            try
            {
                runner = Runner.Get();
                if (runner == null) return Unavailable<T>(); // not in Play mode
                Action<SideQuestResult<T>> done = result =>
                {
                    runner.Pending.Remove(completion);
                    if (onAnswer != null) onAnswer(result);
                    completion.TrySetResult(result);
                };
                runner.Pending[completion] = () => done(Failed<T>(
                    new SideQuestError("network", "The call was cut off: the game destroyed the SDK's object.")));
                runner.StartCoroutine(routine(done));
                return completion.Task;
            }
            catch (Exception e)
            {
                if (!ReferenceEquals(runner, null)) runner.Pending.Remove(completion);
                Debug.LogWarning("SideQuest: " + e.Message); // called from another thread
                return Unavailable<T>();
            }
        }

        static IEnumerator Request<T>(
            string method, string path, byte[] body, string contentType, int retries, int timeoutSeconds,
            Func<Dictionary<string, object>, T> parse, Action<SideQuestResult<T>> done)
        {
            var url = s_ApiUrl + path;
            var authorization = "Bearer " + s_Token;
            for (var attempt = 0; ; attempt++)
            {
                SideQuestError error = null;
                var data = default(T);
                UnityWebRequest request = null;
                UnityWebRequestAsyncOperation sending = null;
                try
                {
                    request = new UnityWebRequest(url, method);
                    if (body != null)
                        request.uploadHandler = new UploadHandlerRaw(body) { contentType = contentType };
                    request.downloadHandler = new DownloadHandlerBuffer();
                    request.SetRequestHeader("Authorization", authorization);
                    request.SetRequestHeader("Accept", "application/json");
                    request.timeout = Mathf.Max(1, timeoutSeconds);
                    sending = request.SendWebRequest();
                }
                catch (Exception e)
                {
                    // An address that isn't one, or plain http in a project that doesn't allow it.
                    error = new SideQuestError("network", e.Message);
                }
                if (sending != null)
                {
                    yield return sending;
                    error = Read(request, parse, out data);
                }
                if (request != null) request.Dispose();

                var transient = sending != null && error != null
                    && (error.Code == "network" || error.Code == "timeout" || error.Status >= 500);
                if (transient && attempt < retries)
                {
                    yield return new WaitForSecondsRealtime(0.4f * Mathf.Pow(3, attempt));
                    continue;
                }
                done(error == null ? new SideQuestResult<T>(data) : Failed<T>(error));
                yield break;
            }
        }

        static SideQuestError Read<T>(UnityWebRequest request, Func<Dictionary<string, object>, T> parse, out T data)
        {
            data = default(T);
            var status = (int)request.responseCode;
            if (request.result == UnityWebRequest.Result.ConnectionError || status == 0)
            {
                var reason = request.error ?? "The request failed.";
                return reason.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0
                    ? new SideQuestError("timeout", "No answer within " + request.timeout + " s.")
                    : new SideQuestError("network", reason);
            }
            object json;
            MiniJson.TryParse(request.downloadHandler != null ? request.downloadHandler.text : null, out json);
            var map = json as Dictionary<string, object>;
            if (status >= 200 && status < 300)
            {
                if (map == null) return new SideQuestError("bad_response", "The answer was not what the SDK expects.", status);
                try
                {
                    data = parse(map);
                    return null;
                }
                catch (Exception)
                {
                    return new SideQuestError("bad_response", "The answer was not what the SDK expects.", status);
                }
            }
            var code = map.Map("data").Text("code", null) ?? "http_" + status;
            var message = map.Text("statusMessage", null) ?? map.Text("message", null) ?? "HTTP " + status;
            return new SideQuestError(code, message, status);
        }

        static IEnumerator Capture(int quality, Action<SideQuestResult<ScreenshotResult>> done)
        {
            yield return new WaitForEndOfFrame();
            byte[] pixels = null;
            var width = Screen.width;
            var height = Screen.height;
            var format = GraphicsFormat.None;
            Texture2D frame = null;
            try
            {
                // Read straight from the screen: what the player sees, in any colour space.
                frame = new Texture2D(width, height, TextureFormat.RGB24, false);
                frame.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                format = frame.graphicsFormat;
                pixels = frame.GetRawTextureData();
            }
            catch (Exception)
            {
                pixels = null;
            }
            finally
            {
                if (frame != null) UnityEngine.Object.Destroy(frame);
            }
            yield return EncodeAndUpload(pixels, format, width, height, quality, done);
        }

        static IEnumerator EncodeAndUpload(
            byte[] pixels, GraphicsFormat format, int width, int height, int quality, Action<SideQuestResult<ScreenshotResult>> done)
        {
            byte[] jpeg = null;
            if (pixels != null)
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                // No threads in a browser.
                jpeg = Encode(pixels, format, width, height, quality);
#else
                var encoding = Task.Run(() => Encode(pixels, format, width, height, quality));
                while (!encoding.IsCompleted) yield return null;
                jpeg = encoding.Status == TaskStatus.RanToCompletion ? encoding.Result : null;
#endif
            }

            if (jpeg == null || jpeg.Length == 0)
            {
                done(Failed<ScreenshotResult>(new SideQuestError("not_an_image", "The picture could not be captured or encoded.")));
                yield break;
            }
            yield return Upload(jpeg, "image/jpeg", done);
        }

        static IEnumerator Upload(byte[] image, string contentType, Action<SideQuestResult<ScreenshotResult>> done)
        {
            // Never retried: a second attempt could save the picture twice.
            return Request("POST", "/screenshots", image, contentType, 0,
                Mathf.Max(TimeoutSeconds, UploadTimeoutSeconds), ScreenshotResult.From, done);
        }

        static byte[] Encode(byte[] pixels, GraphicsFormat format, int width, int height, int quality)
        {
            try
            {
                return ImageConversion.EncodeArrayToJPG(pixels, format, (uint)width, (uint)height, 0, quality);
            }
            catch (Exception)
            {
                return null;
            }
        }

        static string SniffContentType(byte[] b)
        {
            if (b.Length >= 12)
            {
                if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
                if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
                if (b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 && b[8] == 0x57 && b[9] == 0x45) return "image/webp";
            }
            return "application/octet-stream";
        }
    }

    public static class SideQuestTaskExtensions
    {
        /// <summary>
        /// Waits for a call in a coroutine:
        /// <code>
        /// var call = SideQuest.SubmitScore(score);
        /// yield return call.AsCoroutine();
        /// if (call.Result.Ok) …
        /// </code>
        /// </summary>
        public static IEnumerator AsCoroutine<T>(this Task<SideQuestResult<T>> task)
        {
            while (!task.IsCompleted) yield return null;
        }
    }
}
