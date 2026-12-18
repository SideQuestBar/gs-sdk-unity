using System.Collections;
using SideQuestSDK;
using UnityEngine;

/// <summary>
/// Add it to any GameObject and press Play. With a test token (see the
/// README) it shows real answers; without one, that nothing breaks.
/// </summary>
public class SideQuestDemo : MonoBehaviour
{
    [Header("Only to try a test token in the Editor")]
    public string apiUrl;
    public string token;
    public string playerName;

    async void Start()
    {
        if (!string.IsNullOrEmpty(token))
            SideQuest.Configure(new SideQuestSettings { ApiUrl = apiUrl, Token = token, PlayerName = playerName });

        SideQuest.RequestFailed += error => Debug.LogWarning("SideQuest: " + error);
        SideQuest.AchievementUnlocked += (id, _) => Debug.Log("Unlocked " + id);

        Debug.Log(SideQuest.Available
            ? "On a station as " + (SideQuest.HasPlayer ? SideQuest.PlayerName : "a guest")
            : "Not on a station: calls answer \"unavailable\".");

        var me = await SideQuest.GetMe();
        if (me.Ok) Debug.Log("Game: " + me.Data.GameTitle + (me.Data.TestMode ? " (test mode)" : ""));

        var boards = await SideQuest.GetLeaderboards();
        if (boards.Ok && boards.Data.Count > 0)
        {
            var board = boards.Data[0];
            var score = await SideQuest.SubmitScore(1200, "{\"demo\":true}", board.Id);
            if (score.Ok) Debug.Log("Score sent. Rank all time: #" + score.Data.RankIn(SideQuestPeriod.All) + ", stored: " + score.Data.Stored);

            var page = await SideQuest.GetLeaderboard(limit: 5, leaderboardId: board.Id);
            if (page.Ok)
                foreach (var entry in page.Data.Entries)
                    Debug.Log("#" + entry.Rank + " " + entry.Name + " " + SideQuest.FormatScore(entry.Score, board));
        }

        var achievements = await SideQuest.GetAchievements();
        if (achievements.Ok)
            foreach (var a in achievements.Data)
                Debug.Log((a.Unlocked ? "[x] " : "[ ] ") + a.Name + (a.Goal.HasValue ? " (" + a.Progress + "/" + a.Goal + ")" : ""));

        StartCoroutine(Screenshot());
    }

    // The same calls work from coroutines.
    IEnumerator Screenshot()
    {
        var call = SideQuest.TakeScreenshot();
        yield return call.AsCoroutine();
        if (call.Result.Ok) Debug.Log("Screenshot saved (stored: " + call.Result.Data.Stored + ").");
    }
}
