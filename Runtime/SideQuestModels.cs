// Copyright (c) 2026 SideQuest Bar / Sealman Studio. MIT License.
using System;
using System.Collections.Generic;
using SideQuestSDK.Internal;

namespace SideQuestSDK
{
    /// <summary>A ranking a leaderboard can keep.</summary>
    public enum SideQuestPeriod
    {
        Day,
        Month,
        Year,
        All,
    }

    /// <summary>
    /// What went wrong. <see cref="Code"/> is the API's code (<c>score_refused</c>,
    /// <c>no_player</c>, <c>not_found</c>, …) or one of the SDK's own:
    /// <c>unavailable</c> (no token: not on a station), <c>network</c>,
    /// <c>timeout</c>, <c>bad_response</c> (an answer that isn't the platform's),
    /// <c>no_leaderboard</c>.
    /// </summary>
    public sealed class SideQuestError
    {
        public string Code { get; }
        public string Message { get; }
        /// <summary>The HTTP status, or 0 when no answer came.</summary>
        public int Status { get; }

        public SideQuestError(string code, string message, int status = 0)
        {
            Code = code;
            Message = message;
            Status = status;
        }

        public override string ToString()
        {
            return Code + ": " + Message;
        }
    }

    /// <summary>
    /// The outcome of a call: <see cref="Data"/> when <see cref="Ok"/>,
    /// <see cref="Error"/> otherwise. No call of the SDK throws.
    /// </summary>
    public readonly struct SideQuestResult<T>
    {
        /// <summary>Also false for a result no call has filled in yet.</summary>
        public bool Ok { get; }
        public T Data { get; }
        public SideQuestError Error { get; }

        internal SideQuestResult(T data)
        {
            Ok = true;
            Data = data;
            Error = null;
        }

        internal SideQuestResult(SideQuestError error)
        {
            Ok = false;
            Data = default(T);
            Error = error;
        }

        public override string ToString()
        {
            return Ok ? "Ok" : Error != null ? Error.ToString() : "No answer yet";
        }
    }

    public sealed class SideQuestPlayer
    {
        public string Id { get; internal set; }
        public string Name { get; internal set; }
    }

    public sealed class Leaderboard
    {
        public string Id { get; internal set; }
        public string Name { get; internal set; }
        public string Description { get; internal set; }
        /// <summary>True when the highest score wins; false when the lowest does (a lap time).</summary>
        public bool HighestWins { get; internal set; }
        /// <summary>True when scores are times in milliseconds, shown as <c>1:02.345</c>.</summary>
        public bool IsTime { get; internal set; }
        /// <summary>Fraction digits shown: of the number, or of the seconds of a time.</summary>
        public int Decimals { get; internal set; }
        public string Unit { get; internal set; }
        /// <summary>The rankings this leaderboard keeps, in order.</summary>
        public IReadOnlyList<SideQuestPeriod> Periods { get; internal set; }
        /// <summary>Scores outside MinScore..MaxScore are refused.</summary>
        public double? MinScore { get; internal set; }
        public double? MaxScore { get; internal set; }

        internal static Leaderboard From(Dictionary<string, object> d)
        {
            return new Leaderboard
            {
                Id = d.Text("id"),
                Name = d.Text("name"),
                Description = d.Text("description"),
                HighestWins = d.Text("order", "desc") != "asc",
                IsTime = d.Text("format") == "time",
                Decimals = d.Int("decimals"),
                Unit = d.Text("unit"),
                Periods = Periods_(d.List("periods")),
                MinScore = d.Number("minScore"),
                MaxScore = d.Number("maxScore"),
            };
        }

        internal static List<SideQuestPeriod> Periods_(List<object> names)
        {
            var periods = new List<SideQuestPeriod>();
            if (names == null) return periods;
            foreach (var name in names)
            {
                SideQuestPeriod period;
                if (PeriodNames.TryParse(name as string, out period)) periods.Add(period);
            }
            return periods;
        }
    }

    public sealed class LeaderboardEntry
    {
        public int Rank { get; internal set; }
        public string PlayerId { get; internal set; }
        public string Name { get; internal set; }
        public double Score { get; internal set; }
        public DateTime AchievedAt { get; internal set; }
        /// <summary>The short text shown next to the score; null when the game sent none.</summary>
        public string Detail { get; internal set; }
        /// <summary>What the game sent with the score, as JSON; null when it sent nothing.</summary>
        public string MetadataJson { get; internal set; }
        /// <summary>Whether this is the signed-in player's entry.</summary>
        public bool IsMe { get; internal set; }

        internal static LeaderboardEntry From(Dictionary<string, object> d)
        {
            if (d == null) return null;
            var metadata = d.Raw("metadata");
            return new LeaderboardEntry
            {
                Rank = d.Int("rank"),
                PlayerId = d.Text("playerId"),
                Name = d.Text("name"),
                Score = d.Number("score") ?? 0,
                AchievedAt = Dates.Parse(d.Text("achievedAt")) ?? default(DateTime),
                Detail = d.Text("detail", null),
                MetadataJson = metadata == null ? null : MiniJson.Write(metadata),
                IsMe = d.Flag("me"),
            };
        }
    }

    public sealed class LeaderboardPage
    {
        public Leaderboard Leaderboard { get; internal set; }
        public SideQuestPeriod Period { get; internal set; }
        /// <summary><c>2026-12-17</c>, <c>2026-12</c>, <c>2026</c> or <c>all</c>.</summary>
        public string PeriodKey { get; internal set; }
        /// <summary>How many players are ranked.</summary>
        public int Total { get; internal set; }
        public IReadOnlyList<LeaderboardEntry> Entries { get; internal set; }
        /// <summary>The signed-in player's entry wherever it ranks; null for a guest or without a score.</summary>
        public LeaderboardEntry Me { get; internal set; }

        internal static LeaderboardPage From(Dictionary<string, object> d)
        {
            var entries = new List<LeaderboardEntry>();
            var list = d.List("entries");
            if (list != null)
                foreach (var item in list)
                {
                    var entry = LeaderboardEntry.From(item as Dictionary<string, object>);
                    if (entry != null) entries.Add(entry);
                }
            SideQuestPeriod period;
            PeriodNames.TryParse(d.Text("period"), out period);
            return new LeaderboardPage
            {
                Leaderboard = Leaderboard.From(d.Map("leaderboard")),
                Period = period,
                PeriodKey = d.Text("periodKey"),
                Total = d.Int("total"),
                Entries = entries,
                Me = LeaderboardEntry.From(d.Map("me")),
            };
        }
    }

    public sealed class ScoreResult
    {
        /// <summary>False with a test token or in a preview: checked and ranked, not kept.</summary>
        public bool Stored { get; internal set; }
        public double Score { get; internal set; }
        /// <summary>The rankings where this score is the player's new best.</summary>
        public IReadOnlyList<SideQuestPeriod> Improved { get; internal set; }
        /// <summary>The player's best in each ranking, this score included.</summary>
        public IReadOnlyDictionary<SideQuestPeriod, double> Best { get; internal set; }
        /// <summary>The place of that best in each ranking.</summary>
        public IReadOnlyDictionary<SideQuestPeriod, int> Rank { get; internal set; }

        /// <summary>Whether this score is the player's new best in a ranking.</summary>
        public bool ImprovedIn(SideQuestPeriod period)
        {
            for (var i = 0; i < Improved.Count; i++)
                if (Improved[i] == period) return true;
            return false;
        }

        /// <summary>The player's place in a ranking, or 0 when the leaderboard doesn't keep it.</summary>
        public int RankIn(SideQuestPeriod period)
        {
            int rank;
            return Rank.TryGetValue(period, out rank) ? rank : 0;
        }

        internal static ScoreResult From(Dictionary<string, object> d)
        {
            var best = new Dictionary<SideQuestPeriod, double>();
            var rank = new Dictionary<SideQuestPeriod, int>();
            foreach (var period in PeriodNames.All)
            {
                var name = PeriodNames.Of(period);
                var b = d.Map("best").Number(name);
                if (b.HasValue) best[period] = b.Value;
                var r = d.Map("rank").Number(name);
                if (r.HasValue) rank[period] = (int)r.Value;
            }
            return new ScoreResult
            {
                Stored = d.Flag("stored"),
                Score = d.Number("score") ?? 0,
                Improved = Leaderboard.Periods_(d.List("improved")),
                Best = best,
                Rank = rank,
            };
        }
    }

    public sealed class Achievement
    {
        public string Id { get; internal set; }
        public string Name { get; internal set; }
        public string Description { get; internal set; }
        /// <summary>Secret until unlocked. The game always gets the real name and description.</summary>
        public bool Hidden { get; internal set; }
        /// <summary>The progress that unlocks it, or null when it is unlocked directly.</summary>
        public int? Goal { get; internal set; }
        /// <summary>URL of its 256 × 256 PNG icon, or null.</summary>
        public string IconUrl { get; internal set; }
        public bool Unlocked { get; internal set; }
        public DateTime? UnlockedAt { get; internal set; }
        public int Progress { get; internal set; }

        internal static Achievement From(Dictionary<string, object> d)
        {
            return new Achievement
            {
                Id = d.Text("id"),
                Name = d.Text("name"),
                Description = d.Text("description"),
                Hidden = d.Flag("hidden"),
                Goal = (int?)d.Number("goal"),
                IconUrl = d.Text("icon", null),
                Unlocked = d.Flag("unlocked"),
                UnlockedAt = Dates.Parse(d.Text("unlockedAt", null)),
                Progress = d.Int("progress"),
            };
        }
    }

    public sealed class AchievementResult
    {
        /// <summary>False with a test token or in a preview.</summary>
        public bool Stored { get; internal set; }
        public bool Unlocked { get; internal set; }
        /// <summary>Unlocked by this call (false when it already was).</summary>
        public bool NewlyUnlocked { get; internal set; }
        public DateTime? UnlockedAt { get; internal set; }
        public int Progress { get; internal set; }
        public int? Goal { get; internal set; }

        internal static AchievementResult From(Dictionary<string, object> d)
        {
            return new AchievementResult
            {
                Stored = d.Flag("stored"),
                Unlocked = d.Flag("unlocked"),
                NewlyUnlocked = d.Flag("newlyUnlocked"),
                UnlockedAt = Dates.Parse(d.Text("unlockedAt", null)),
                Progress = d.Int("progress"),
                Goal = (int?)d.Number("goal"),
            };
        }

        internal AchievementResult SeenAgain()
        {
            var copy = (AchievementResult)MemberwiseClone();
            copy.NewlyUnlocked = false;
            return copy;
        }
    }

    public sealed class ScreenshotResult
    {
        /// <summary>False with a test token or in a preview.</summary>
        public bool Stored { get; internal set; }
        public string Id { get; internal set; }
        /// <summary><c>jpg</c>, <c>png</c> or <c>webp</c>.</summary>
        public string Format { get; internal set; }

        internal static ScreenshotResult From(Dictionary<string, object> d)
        {
            return new ScreenshotResult { Stored = d.Flag("stored"), Id = d.Text("id", null), Format = d.Text("format") };
        }
    }

    /// <summary>Who and what the token is for, as the platform sees it.</summary>
    public sealed class SideQuestMe
    {
        public string GameId { get; internal set; }
        public string GameSlug { get; internal set; }
        public string GameTitle { get; internal set; }
        /// <summary>Null for a guest, or once the player signed out.</summary>
        public SideQuestPlayer Player { get; internal set; }
        /// <summary>Why the token no longer acts for its player, when they signed out.</summary>
        public string PlayerSessionEnded { get; internal set; }
        /// <summary>The launch option the game was started with, or 0.</summary>
        public int LaunchOption { get; internal set; }
        /// <summary>Test tokens and previews: nothing is stored.</summary>
        public bool TestMode { get; internal set; }
        public DateTime ExpiresAt { get; internal set; }

        internal static SideQuestMe From(Dictionary<string, object> d)
        {
            var game = d.Map("game");
            var player = d.Map("player");
            return new SideQuestMe
            {
                GameId = game.Text("id"),
                GameSlug = game.Text("slug"),
                GameTitle = game.Text("title"),
                Player = player == null ? null : new SideQuestPlayer { Id = player.Text("id"), Name = player.Text("name") },
                PlayerSessionEnded = d.Text("playerSessionEnded", null),
                LaunchOption = d.Int("launchOption"),
                TestMode = d.Flag("testMode"),
                ExpiresAt = Dates.Parse(d.Text("expiresAt")) ?? default(DateTime),
            };
        }
    }

    /// <summary>What <see cref="SideQuest.Configure"/> sets by hand, in place of the environment.</summary>
    public sealed class SideQuestSettings
    {
        public string ApiUrl;
        public string Token;
        public string PlayerName;
        public string PlayerId;
        public string GameId;
        public int LaunchOption;
        public string LeaderboardId;
    }

    internal static class PeriodNames
    {
        public static readonly SideQuestPeriod[] All =
        {
            SideQuestPeriod.Day, SideQuestPeriod.Month, SideQuestPeriod.Year, SideQuestPeriod.All,
        };

        public static string Of(SideQuestPeriod period)
        {
            switch (period)
            {
                case SideQuestPeriod.Day: return "day";
                case SideQuestPeriod.Month: return "month";
                case SideQuestPeriod.Year: return "year";
                default: return "all";
            }
        }

        public static bool TryParse(string name, out SideQuestPeriod period)
        {
            foreach (var candidate in All)
                if (Of(candidate) == name)
                {
                    period = candidate;
                    return true;
                }
            period = SideQuestPeriod.All;
            return false;
        }
    }

    internal static class Dates
    {
        public static DateTime? Parse(string iso)
        {
            DateTime date;
            if (!string.IsNullOrEmpty(iso) && DateTime.TryParse(
                    iso,
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                    out date))
                return date;
            return null;
        }
    }
}
