# SideQuest SDK for Unity

Leaderboards, achievements, screenshots and the signed-in player for games on [SideQuest](https://side-quest.bar) game stations.

- **One static class**, `SideQuest`. Nothing to add to a scene, no dependencies, no reflection (safe with IL2CPP and code stripping).
- **Never throws.** Every call returns a task that always completes with a `SideQuestResult`. `await` it, wait for it in a coroutine, or ignore it.
- **Runs anywhere.** In the Editor or on your own PC there is no token: every call answers `unavailable` at once, without a request.
- **Sends as little as it can.** Call it every frame if that is simplest: an achievement that is already unlocked, or progress that didn't grow, is answered from memory, and there is never more than one request per achievement on its way. Requests are retried when the network blinks.
- **Screenshots without a hitch**: the frame is encoded on a worker thread.

Unity 2021.3 or later, Mono or IL2CPP. The API behind it is described in the developer guide on the SideQuest Stations website (**Developer → Guide → Leaderboards, achievements and the game API**).

## Install

In **Window → Package Manager**, click **+ → Install package from git URL…** (called *Add package from git URL…* in older versions) and enter:

```
https://github.com/SideQuestBar/gs-sdk-unity.git
```

To stay on one version, add its tag: `https://github.com/SideQuestBar/gs-sdk-unity.git#v1.1.0`. Or add the line to `Packages/manifest.json` yourself:

```json
"bar.side-quest.gs-sdk": "https://github.com/SideQuestBar/gs-sdk-unity.git#v1.1.0"
```

Without git: download the repository as a ZIP, unpack it into your project's `Packages` folder as `Packages/bar.side-quest.gs-sdk`.

## Quick start

```csharp
using SideQuestSDK;
using UnityEngine;

public class RunEnd : MonoBehaviour
{
    const string FirstWin = "9d2f8a44-1c0b-4f0e-8a67-3f1d2c4b5e66";
    const string Collector = "5f0c5b0e-6f3a-4a52-9d53-0b9e5f1b7a11";

    void Start()
    {
        if (SideQuest.HasPlayer) Debug.Log($"Welcome, {SideQuest.PlayerName}!");
    }

    public async void OnRunFinished(int score)
    {
        // The leaderboard of the launch option the player picked.
        var result = await SideQuest.SubmitScore(score);
        if (result.Ok && result.Data.ImprovedIn(SideQuestPeriod.Day))
            Debug.Log($"New best today! #{result.Data.RankIn(SideQuestPeriod.Day)}");
    }

    public void OnRaceWon()
    {
        // Whenever the condition is met. Sent once, then answered from memory.
        SideQuest.UnlockAchievement(FirstWin);
    }

    public void OnCoinCollected(int coins)
    {
        SideQuest.SetAchievementProgress(Collector, coins);
    }
}
```

In a coroutine:

```csharp
IEnumerator SubmitScore(int score)
{
    var call = SideQuest.SubmitScore(score);
    yield return call.AsCoroutine();
    if (call.Result.Ok) ShowRank(call.Result.Data.RankIn(SideQuestPeriod.All));
}
```

Call the SDK from the main thread. `await` resumes on the main thread too. A call you don't `await` is sent all the same. Only one that is still on its way when the game quits is lost, so `await` the last one before `Application.Quit()`.

## What the station tells your game

Read once from the `SIDEQUEST_*` environment variables the launcher sets (a Windows build started through Proton gets them as well):

| Property                  |                                                                   |
| ------------------------- | ----------------------------------------------------------------- |
| `SideQuest.Available`     | `true` when there is a token. `false` in the Editor without one.  |
| `SideQuest.HasPlayer`     | `true` when a player is signed in, `false` for a guest.           |
| `SideQuest.PlayerName`    | Their name, or `""`.                                              |
| `SideQuest.PlayerId`      | Their id, or `""`.                                                |
| `SideQuest.GameId`        | Your game's id.                                                   |
| `SideQuest.LaunchOption`  | The launch option the player picked: `1`, `2`, … (`0` if none).   |
| `SideQuest.LeaderboardId` | The leaderboard that launch option shows, or `""`.                |

The player and the game's id are also in the token, so they are there when it is the only thing that is set.

A guest still gets a token: leaderboards and achievements can be read, but scores and unlocks answer `no_player`.

## Results and errors

```csharp
var result = await SideQuest.SubmitScore(900);
if (result.Ok)
{
    Debug.Log(result.Data.RankIn(SideQuestPeriod.Month));
}
else
{
    Debug.Log(result.Error.Code);     // "score_refused", "no_player", "network", …
    Debug.Log(result.Error.Status);   // the HTTP status, 0 when no answer came
    Debug.Log(result.Error.Message);
}
```

| `Error.Code`                                                       |                                                                |
| ------------------------------------------------------------------ | -------------------------------------------------------------- |
| `unavailable`                                                      | No token: the game wasn't started by a station.                |
| `network`, `timeout`                                               | No answer, after the retries.                                  |
| `bad_response`                                                     | An answer that isn't the platform's: a proxy, a login page.    |
| `no_leaderboard`                                                   | No id given, and the launch option has no leaderboard.         |
| `no_player`                                                        | A guest: nobody is signed in on the station.                   |
| `player_session_ended`                                             | The player signed out while the game was running.              |
| `score_refused`                                                    | Outside the leaderboard's accepted range, or not a number.     |
| `not_found`                                                        | No leaderboard or achievement with that id in your game.       |
| `period_not_enabled`, `bad_period_key`, `no_goal`, `bad_request`   | The request doesn't fit the leaderboard or achievement.        |
| `not_an_image`, `too_large`, `rate_limited`                        | Screenshots: not PNG/JPEG/WebP, over 16 MiB, over 10 a minute. |
| `storage_full`                                                     | Screenshots: no room for it on the platform right now.         |
| `token_missing`, `token_invalid`, `token_expired`, `token_revoked` | The token isn't accepted.                                      |
| `http_502` and the like                                            | An error without a code of its own, by its HTTP status.        |

None of them should stop the game: log it and play on. To log them all in one place:

```csharp
SideQuest.RequestFailed += error => Debug.LogWarning($"SideQuest: {error}");
```

## API

### `SubmitScore(double score, string metadataJson = null, string leaderboardId = null, string detail = null)`

Submits a score for the signed-in player. Only their best per ranking is kept, so send every score. `metadataJson` is any JSON up to 1 KiB that you want back with the score (`JsonUtility.ToJson(run)`); `leaderboardId` defaults to `SideQuest.LeaderboardId`; `detail` is a short text about the run (the car, the character) that players see in parentheses next to the score, cut to 64 characters. A time is sent in **milliseconds**.

`ScoreResult`: `Stored`, `Score`, `Improved` (the rankings where this is the player's new best), `Best` and `Rank` (their best and its place, per `SideQuestPeriod`), with the shortcuts `ImprovedIn(period)` and `RankIn(period)`.

### `GetLeaderboard(SideQuestPeriod? period = null, int limit = 10, int offset = 0, string leaderboardId = null, string key = null)`

One page of a leaderboard: `Leaderboard`, `Period`, `PeriodKey`, `Total`, `Entries` and `Me`, the player's own entry wherever it ranks (or `null`). An entry has `Rank`, `PlayerId`, `Name`, `Score`, `AchievedAt`, `Detail`, `MetadataJson` and `IsMe`. `key` asks for an earlier day, month or year (`2026-12-16`, `2026-11`, `2025`).

```csharp
var page = await SideQuest.GetLeaderboard(SideQuestPeriod.All, limit: 5);
if (page.Ok)
    foreach (var entry in page.Data.Entries)
        Debug.Log($"#{entry.Rank} {entry.Name} {SideQuest.FormatScore(entry.Score, page.Data.Leaderboard)}");
```

`FormatScore(score, leaderboard)` formats a score the way SideQuest shows it: `12,345 pts`, `1:02.345`.

### `GetLeaderboards()`

Every leaderboard of your game.

### `UnlockAchievement(string achievementId, bool notify = true)`

Unlocks an achievement. `AchievementResult`: `Stored`, `Unlocked`, `NewlyUnlocked`, `UnlockedAt`, `Progress`, `Goal`; `NewlyUnlocked` is `true` for one call only, however often you make it. The station shows "Achievement unlocked" over the game; pass `notify: false` if your game shows its own.

An achievement the platform refused (`not_found`, `no_player`…) isn't asked about again for a minute: until then, the call answers with the same error.

### `SetAchievementProgress(string achievementId, int progress, bool notify = true)`

For achievements with a goal: the **total so far**, not the increase. Reaching the goal unlocks it.

### `GetAchievements()`

Every achievement of your game with the player's `Unlocked`, `UnlockedAt` and `Progress`, and its `IconUrl`.

### `TakeScreenshot(int quality = 90)`

Saves what is on screen to the player's gallery, like a screenshot taken with the controller's Share button: a victory screen, a photo mode, the final standings. At most 10 a minute per player.

### `UploadTexture(Texture2D texture, int quality = 90)` and `UploadScreenshot(byte[] image, string contentType = null)`

The same for a readable, uncompressed texture of your own, or for an already encoded PNG, JPEG or WebP (up to 16 MiB). A texture in `RGB24` or `RGBA32` is encoded on a worker thread, the others on the main one.

### `GetMe()`

What the platform knows about the token: the game, the player, `TestMode`, `ExpiresAt`. Handy to check your setup.

### Events and settings

| Member                                                        |                                                                                       |
| ------------------------------------------------------------- | ------------------------------------------------------------------------------------- |
| `event Action<string, AchievementResult> AchievementUnlocked` | A call of your game just unlocked an achievement.                                     |
| `event Action<SideQuestError> RequestFailed`                  | A call failed, for any reason but `unavailable`.                                      |
| `int TimeoutSeconds` (10), `int Retries` (2)                  | How long an attempt may take (a screenshot has a minute), and how often to try again. |
| `Configure(SideQuestSettings settings)`                       | Sets by hand what the environment provides.                                           |

## Test in the Editor

On your listing's **Leaderboards** or **Achievements** tab, **Create a test token**. It acts as you and works like a station's, except that nothing it sends is stored: answers come back with `Stored == false`, and an achievement can be unlocked again the next time the game starts.

The Editor only sees the environment variables it was started with, so the simplest is to pass the token in code while you test:

```csharp
#if UNITY_EDITOR
SideQuest.Configure(new SideQuestSettings
{
    ApiUrl = "https://gs.side-quest.bar/api/game/v1",
    Token = "eyJhbGciOi…",
    LeaderboardId = "b3177276-dd67-406d-aa14-94e7e814ed2a",
});
#endif
```

`LeaderboardId` is, on a station, the leaderboard of the launch option, the one `SubmitScore` uses when you don't name another. Copy its id from the Leaderboards tab. Don't commit a token.

The **Demo** sample (Package Manager → SideQuest SDK → Samples) has a component with fields for the token that makes every call and logs the answers.

For a build, set the variables in the shell you start it from:

```bash
export SIDEQUEST_API_URL=https://gs.side-quest.bar/api/game/v1
export SIDEQUEST_TOKEN=eyJhbGciOi…
export SIDEQUEST_LEADERBOARD=b3177276-dd67-406d-aa14-94e7e814ed2a
./MyGame.x86_64
```

## Notes

- **WebGL**: stations run Linux and Windows builds, not web ones. On a page of your own the SDK works all the same, with screenshots encoded on the main thread; a page can't read environment variables, so pass the token to `SideQuest.Configure` yourself.
- **Enter Play Mode without domain reload**: supported; the SDK resets itself, including its events, each time Play mode starts.

## Develop

```bash
Tests~/run.sh                                         # the SDK against a mock of the API (needs python3 and the .NET SDK)
Tests~/compile.sh ~/Unity/Hub/Editor/6000.6.12f1      # the package against an installed editor
```

Neither needs a Unity licence: the tests run on a small stand-in for the engine (`Tests~/Engine.cs`).

## License

MIT
