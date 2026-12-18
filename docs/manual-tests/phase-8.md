# Phase 8 manual tests: Elo and persistence

The definition of done for Phase 8: after games, ratings are correct (verified by unit tests with hand-computed examples), saved, and visible after restarting both server and client.

- Part 1 maps each requirement to its automated tests.
- Part 2 is the setup.
- Part 3 is the manual tests. Mark each one `[x]` when it behaves as expected.

## Part 1: requirements and automated tests

The tests are in `tests/Chess.Server.Tests`. `Elo` is `EloServiceTests`, `Recorder` is `MatchRecorderTests`, `Rated` is `RatedMatchTests` (real sockets and a real database file), `Client` is `MatchmakingClientTests`, and `Texts` is `OnlineGameTextsTests` and `MatchmakingTextsTests`.

| Requirement | Automated tests | Manual tests |
|---|---|---|
| Ratings are correct, from hand-computed examples | Elo: `TheNewRatings_MatchHandComputedExamples`, `BothPlayers_AreComputedFromThePreGameRatings` | 1 |
| The match and both ratings are saved together, or not at all | Recorder: `AWin_SavesTheMatchAndBothRatings`, `AMissingPlayer_SavesNothing`, `AnUnknownResult_SavesNothing` | 1 |
| A match is rated exactly once | Rated: `SeveralEndingsAtOnce_AreRatedOnce`; Recorder: `TheSameMatch_IsSavedOnlyOnce` | |
| Wins, draws, timeouts and disconnections are rated | Rated: `Checkmate_IsRatedSavedAndToldToBoth`, `ADraw_IsRated`, `ATimeout_IsRated`, `BothOffline_IsRatedAsADraw` | 1, 3 |
| The client shows the new Elo without a new login | Client: `ARatedGame_ReportsThePlayersNewElo`; Texts: `TheElo_IsThePlayersOwn` | 1, 2 |
| The next match starts from the new ratings | Rated: `TheNextMatch_StartsFromTheNewRatings` | 3 |
| A result missed while away says who won and the Elo | Rated: `AMissedResult_CarriesTheEloAndTheColor`; Texts: `MissedResult_IsSeenFromThePlayer` | 3 |
| Everything is still there after a restart | Recorder: `Restart_KeepsTheMatchAndTheRatings` | 4 |
| A match that cannot be saved still ends, unrated | Rated: `ALockedDatabase_DelaysTheResultOnlyShortly_AndNothingIsRated`; Texts: `AnUnratedGame_SaysSo` | Automated only: it needs a locked database |
| A server shutdown leaves the match unrated | Rated: `ServerShutdown_LeavesTheMatchUnrated` | |

## Part 2: setup

Everything runs on one PC.

1. With the server stopped and `client.exe` closed, open Unity and make a Windows build into `client/Builds/` (File > Build Profiles > Windows > Build).
2. Start the server in PowerShell at the repository root, and leave that window open:
   ```powershell
   dotnet run --project src/Chess.Server
   ```
   Near the top it says `Database ready. Migrations applied now: ...`. It names `AddMatches` the first time, and says `none` after that.
3. In Unity, open the `Boot` scene, press Play and log in as player **A**.
4. Run `client/Builds/client.exe` and log in as player **B**.

Login codes are printed in the server's window. Write down both Elo values. The exact change depends on the ratings: between two equal players the winner gets 16 and the loser loses 16, and the lower-rated player gains more by winning.

**Reset between tests:** nothing. If a match is still running, resign it. Deleting the `src/Chess.Server/App_Data` folder with the server stopped removes every account, rating and match, so do it only to start again from zero.

## Part 3: manual tests

### 1. The Elo after a game

1. Press "Find match" on both and play or resign a game.
2. Expected on both: the end panel shows the result, the reason and your own Elo with the change, such as `Elo 1216 (+16)` for the winner and `Elo 1184 (-16)` for the loser.
3. Press "View board". Expected: the same line is beside the board and does not overlap anything.
4. Expected in the server's window: `Match ... saved. White ...: 1200 -> 1216. Black ...: 1200 -> 1184.` The numbers after the colors are account ids. The text is at the right end of a long line.

- [x] The Elo after a game (2026-12-18)

### 2. The main screen

1. Press "Back to menu" on both.
2. Expected: each main screen shows the new Elo, without a new login.

- [x] The main screen (2026-12-18)

### 3. A result missed while away

1. Start another match. Expected: the line at the top has the new ratings of both players.
2. Close B's `client.exe` with Alt+F4 and wait about 60 seconds.
3. Expected for A: they win by abandonment, with their Elo and the change.
4. Open `client.exe` again. Expected on B's main screen: the new Elo, and a message such as `Your last game ended while you were away: you lost (Abandonment: did not return in time). Elo 1183 (-16).`

- [x] A result missed while away (2026-12-18)

### 4. After restarting the server and the clients

1. Write down both Elo values. Close `client.exe`, stop Play mode, and stop the server with Ctrl+C.
2. Start the server again, then both clients.
3. Expected: both main screens show the same Elo as before.

- [x] After restarting the server and the clients (2026-12-18)

## Afterwards

Stop the server with Ctrl+C and close Unity completely. Then restore the four files a build can change:

```powershell
git restore client/Assets/Settings/UniversalRP.asset client/Assets/UniversalRenderPipelineGlobalSettings.asset client/ProjectSettings/ProjectSettings.asset client/ProjectSettings/UnityConnectSettings.asset
```
