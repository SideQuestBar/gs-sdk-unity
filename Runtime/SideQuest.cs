// Copyright (c) 2026 SideQuest Bar / Sealman Studio. MIT License.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using SideQuestSDK.Internal;
using UnityEngine;
using UnityEngine.Networking;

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

        /// <summary>Seconds before a request is given up.</summary>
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
        // What the platform already has, so that repeating an unlock costs nothing.
        static readonly Dictionary<string, AchievementResult> s_Achieved = new Dictionary<string, AchievementResult>();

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
        /// one it was started with.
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
            s_Achieved.Clear();
        }

        /// <summary>Who and what the token is for: a quick check that everything is set up.</summary>
        public static Task<SideQuestResult<SideQuestMe>> GetMe()
        {
            return Send("GET", "/me", null, null, Retries, SideQuestMe.From);
        }

        /// <summary>Every leaderboard of the game.</summary>
        public static Task<SideQuestResult<IReadOnlyList<Leaderboard>>> GetLeaderboards()
        {
            return Send<IReadOnlyList<Leaderboard>>("GET", "/leaderboards", null, null, Retries, d =>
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
            return Send("GET", path.ToString(), null, null, Retries, LeaderboardPage.From);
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
                object ignored;
                if (!MiniJson.TryParse(metadataJson, out ignored))
                    return Local<ScoreResult>("score_refused", "metadata must be JSON.");
                body.Append(",\"metadata\":").Append(metadataJson);
            }
            if (!string.IsNullOrEmpty(detail))
            {
                body.Append(",\"detail\":");
                MiniJson.WriteString(body, detail);
            }
            body.Append('}');
            return Send("POST", "/leaderboards/" + Uri.EscapeDataString(id) + "/scores",
                Encoding.UTF8.GetBytes(body.ToString()), "application/json", Retries, ScoreResult.From);
        }

        /// <summary>The game's achievements with the player's progress, secret ones included.</summary>
        public static Task<SideQuestResult<IReadOnlyList<Achievement>>> GetAchievements()
        {
            return Send<IReadOnlyList<Achievement>>("GET", "/achievements", null, null, Retries, d =>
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
        /// condition is met: once the platform has it, repeating the call
        /// answers from memory without a request.
        /// </summary>
        /// <param name="notify">False when the game shows its own "unlocked" message and the station's isn't wanted as well.</param>
        public static Task<SideQuestResult<AchievementResult>> UnlockAchievement(string achievementId, bool notify = true)
        {
            AchievementResult known;
            if (s_Achieved.TryGetValue(achievementId ?? "", out known) && known.Unlocked)
                return Task.FromResult(new SideQuestResult<AchievementResult>(known.SeenAgain()));
            return SendAchievement(achievementId, "unlock", notify ? "{}" : "{\"notify\":false}");
        }

        /// <summary>
        /// Reports progress towards an achievement with a goal: the total so
        /// far, not the increase. Reaching the goal unlocks it. A value that
        /// isn't higher than the last one sent is answered from memory without
        /// a request.
        /// </summary>
        public static Task<SideQuestResult<AchievementResult>> SetAchievementProgress(string achievementId, int progress, bool notify = true)
        {
            if (progress < 0) return Local<AchievementResult>("bad_request", "progress must be 0 or more.");
            AchievementResult known;
            if (s_Achieved.TryGetValue(achievementId ?? "", out known) && (known.Unlocked || progress <= known.Progress))
                return Task.FromResult(new SideQuestResult<AchievementResult>(known.SeenAgain()));
            var body = "{\"progress\":" + progress.ToString(CultureInfo.InvariantCulture) + (notify ? "}" : ",\"notify\":false}");
            return SendAchievement(achievementId, "progress", body);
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
            var completion = new TaskCompletionSource<SideQuestResult<ScreenshotResult>>();
            if (!Run(Capture(Mathf.Clamp(quality, 1, 100), completion), completion))
                return Unavailable<ScreenshotResult>();
            return completion.Task;
        }

        /// <summary>Saves a readable, uncompressed texture to the player's gallery, as JPEG.</summary>
        public static Task<SideQuestResult<ScreenshotResult>> UploadTexture(Texture2D texture, int quality = 90)
        {
            if (!Available) return Unavailable<ScreenshotResult>();
            byte[] bytes = null;
            try
            {
                if (texture != null) bytes = texture.EncodeToJPG(Mathf.Clamp(quality, 1, 100));
            }
            catch (Exception)
            {
                bytes = null;
            }
            if (bytes == null || bytes.Length == 0)
                return Local<ScreenshotResult>("not_an_image", "The texture could not be encoded: it must be readable and uncompressed.");
            return UploadScreenshot(bytes, "image/jpeg");
        }

        /// <summary>Saves an encoded PNG, JPEG or WebP (up to 16 MiB) to the player's gallery.</summary>
        public static Task<SideQuestResult<ScreenshotResult>> UploadScreenshot(byte[] image, string contentType = null)
        {
            if (image == null || image.Length == 0)
                return Local<ScreenshotResult>("not_an_image", "The image is empty.");
            // Never retried: a second attempt could save the picture twice.
            return Send("POST", "/screenshots", image, contentType ?? SniffContentType(image), 0, ScreenshotResult.From);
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
            var text = score.ToString("N" + decimals, CultureInfo.InvariantCulture);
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
            s_Achieved.Clear();
            RequestFailed = null;
            AchievementUnlocked = null;
            TimeoutSeconds = 10;
            Retries = 2;
        }

        static Task<SideQuestResult<T>> Unavailable<T>()
        {
            return Task.FromResult(new SideQuestResult<T>(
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

        static Task<SideQuestResult<AchievementResult>> SendAchievement(string id, string action, string body)
        {
            var task = Send("POST", "/achievements/" + Uri.EscapeDataString(id ?? "") + "/" + action,
                Encoding.UTF8.GetBytes(body), "application/json", Retries, AchievementResult.From, result =>
                {
                    // A test token stores nothing, so there is nothing to remember.
                    if (result.Stored) s_Achieved[id] = result;
                    var handler = AchievementUnlocked;
                    if (!result.NewlyUnlocked || handler == null) return;
                    try
                    {
                        handler(id, result);
                    }
                    catch (Exception e)
                    {
                        Debug.LogException(e);
                    }
                });
            return task;
        }

        static Task<SideQuestResult<T>> Send<T>(
            string method, string path, byte[] body, string contentType, int retries,
            Func<Dictionary<string, object>, T> parse, Action<T> onSuccess = null)
        {
            if (!Available) return Unavailable<T>();
            var completion = new TaskCompletionSource<SideQuestResult<T>>();
            if (!Run(Request(method, path, body, contentType, Mathf.Max(0, retries), parse, onSuccess, completion), completion))
                return Unavailable<T>();
            return completion.Task;
        }

        static bool Run<T>(IEnumerator routine, TaskCompletionSource<SideQuestResult<T>> completion)
        {
            try
            {
                var runner = Runner.Get();
                if (runner == null) return false;
                runner.StartCoroutine(routine);
                return true;
            }
            catch (Exception e)
            {
                // Called from another thread, or outside Play mode.
                Debug.LogWarning("SideQuest: " + e.Message);
                return false;
            }
        }

        static IEnumerator Request<T>(
            string method, string path, byte[] body, string contentType, int retries,
            Func<Dictionary<string, object>, T> parse, Action<T> onSuccess,
            TaskCompletionSource<SideQuestResult<T>> completion)
        {
            for (var attempt = 0; ; attempt++)
            {
                SideQuestError error;
                var data = default(T);
                using (var request = new UnityWebRequest(s_ApiUrl + path, method))
                {
                    if (body != null)
                        request.uploadHandler = new UploadHandlerRaw(body) { contentType = contentType };
                    request.downloadHandler = new DownloadHandlerBuffer();
                    request.SetRequestHeader("Authorization", "Bearer " + s_Token);
                    request.SetRequestHeader("Accept", "application/json");
                    request.timeout = Mathf.Max(1, TimeoutSeconds);
                    yield return request.SendWebRequest();
                    error = Read(request, parse, out data);
                }

                var transient = error != null && (error.Code == "network" || error.Code == "timeout" || error.Status >= 500);
                if (transient && attempt < retries)
                {
                    yield return new WaitForSecondsRealtime(0.4f * Mathf.Pow(3, attempt));
                    continue;
                }
                if (error == null && onSuccess != null) onSuccess(data);
                completion.TrySetResult(error == null ? new SideQuestResult<T>(data) : Failed<T>(error));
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
                    ? new SideQuestError("timeout", "No answer within " + TimeoutSeconds + " s.")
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

        static IEnumerator Capture(int quality, TaskCompletionSource<SideQuestResult<ScreenshotResult>> completion)
        {
            yield return new WaitForEndOfFrame();
            byte[] raw = null;
            byte[] jpeg = null;
            var width = Screen.width;
            var height = Screen.height;
            var format = UnityEngine.Experimental.Rendering.GraphicsFormat.None;
            Texture2D frame = null;
            try
            {
                // Read straight from the screen: what the player sees, in any colour space.
                frame = new Texture2D(width, height, TextureFormat.RGB24, false);
                frame.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                format = frame.graphicsFormat;
                raw = frame.GetRawTextureData();
            }
            catch (Exception)
            {
                raw = null;
            }
            finally
            {
                if (frame != null) UnityEngine.Object.Destroy(frame);
            }

            if (raw != null)
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                // No threads in a browser.
                jpeg = Encode(raw, format, width, height, quality);
#else
                var encoding = Task.Run(() => Encode(raw, format, width, height, quality));
                while (!encoding.IsCompleted) yield return null;
                jpeg = encoding.Status == TaskStatus.RanToCompletion ? encoding.Result : null;
#endif
            }

            if (jpeg == null || jpeg.Length == 0)
            {
                completion.TrySetResult(Failed<ScreenshotResult>(
                    new SideQuestError("not_an_image", "The screen could not be captured.")));
                yield break;
            }
            var upload = UploadScreenshot(jpeg, "image/jpeg");
            while (!upload.IsCompleted) yield return null;
            completion.TrySetResult(upload.Result);
        }

        static byte[] Encode(byte[] raw, UnityEngine.Experimental.Rendering.GraphicsFormat format, int width, int height, int quality)
        {
            try
            {
                return ImageConversion.EncodeArrayToJPG(raw, format, (uint)width, (uint)height, 0, quality);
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
