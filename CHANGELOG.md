# Changelog

## 1.1.0

- `detail` in `SubmitScore`, and `Detail` in `LeaderboardEntry`: a short text about the run (the car, the character), shown in parentheses next to the score.
- Achievements can be called every frame: there is never more than one request per achievement on its way, progress reported meanwhile goes out once, as the highest value, and an achievement the platform refused isn't asked about again for a minute.
- With a test token, the player is you instead of a guest, and `GameId` is set: they are read from the token when they are left out. An achievement is newly unlocked once per run, as on a station.
- Every task completes: it could wait forever when a request couldn't be started (plain `http` in a project that doesn't allow it, an address that isn't one), when the game destroyed every object to start over, or for a screenshot in batch mode.
- `UploadTexture` encodes on a worker thread, and a screenshot has a minute to upload.
- `Ok` is `false` for a `SideQuestResult` that no call has filled in yet, and metadata always arrives as valid JSON.
- `FormatScore` rounds halves up in every Unity version, like the website: 1.005 is `1.01`.
- Fixed: the package didn't compile (`AlwaysLinkAssembly` could not be found).

## 1.0.0

- First release: the environment, leaderboards, achievements, screenshots and `GetMe`.
