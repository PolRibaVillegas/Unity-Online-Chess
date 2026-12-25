# Phase 9 manual tests: hardening

The definition of done for Phase 9: 50+ simultaneous bot matches run without errors or leaks, and malformed messages never crash the server.

- Part 1 maps each requirement to its automated tests.
- Part 2 is the setup.
- Part 3 is the final pass: a few games on the finished code.
- Part 4 lists the tests that were done after each step.

Mark each test `[x]` when it behaves as expected.

## Part 1: requirements and automated tests

The tests are in `tests/Chess.Server.Tests`.

| Requirement | Automated tests | Manual tests |
|---|---|---|
| 50+ matches at once, without errors or leaks | `StressTests` (5 matches for 8 seconds) | Stress test |
| Malformed messages never crash the server | `MalformedInputTests`: `BrokenMessagesInAMatch_NeverBreakTheServer`, `BrokenLogins_AndRandomBytes_NeverBreakTheServer`, `BrokenHttpRequests_GetAClientError_AndLoginStillWorks` | |
| One client cannot flood the server | `ConnectionLimitTests`: `Flood_ClosesTheConnection_AndTheClientCanComeBack`, `ConnectionsOverTheLimit_AreRefusedUntilOneLeaves`, `EmptyFragmentsWithoutEnd_CloseTheConnection`, `RejectedMessages_AreLoggedAFewTimesAndThenCounted` | Flood |
| An error in the server closes only the affected connections | `ConnectionLimitTests`: `ServerFailure_ClosesThatConnection_AndTheMatchGoesOn`, `FailedPairing_ClosesBothPlayers_AndLaterOnesArePaired` | |
| Another protocol version is refused, and the client says which side is old | `SocketAuthTests`: `OtherProtocolVersion_IsRefusedWithTheServersVersion`; `ClientConnectionTests`: `RefusedVersion_EndsWithoutRetrying_AlsoDuringAMatch`; `ConnectionTextsTests`: `WrongVersion_SaysWhichSideIsOld` | Version and unreachable server |
| A server restart cancels the open matches, with no Elo change, and both players are told once | `ServerRestartTests`: `AfterARestart_EachPlayerIsToldOnce_AndNothingIsRated`, `BothClients_ReconnectAndCanPlayANewMatch`, `AMatchThatCannotBeRemembered_IsPlayedAndRatedAllTheSame` | 3, Server restart |
| Old login data is deleted, and nothing in use | `DatabaseCleanupTests`: `TheHourlyRun_DeletesOnlyOldCodesAndUnusableSessions`, `CutOffMatches_AreForgottenAfter30Days_AndPlayedOnesAreKept`, `ALockedDatabase_IsLogged_AndTheNextRunCleans` | Cleanup and log |
| The log names the match | `MatchLogTests`: `LinesAboutAPlayerInAMatch_NameTheMatch`, `AfterTheMatch_LinesAboutThePlayerDoNotNameItAnyMore` | Cleanup and log |

## Part 2: setup

Everything runs on one PC. Start with Unity, `client.exe` and the server closed.

1. Use a Windows build in `client/Builds/` made after step 3 of this phase (24 December 2026). An older one also connects, but does not know the message about the server restart.
2. Open one PowerShell window at the repository root, start the server and leave the window open:
   ```powershell
   dotnet run --project src/Chess.Server
   ```
   Expected: `Database ready. Migrations applied now: none`.
3. In Unity, open the `Boot` scene, press Play and log in as player **A**.
4. Run `client/Builds/client.exe` and log in as player **B**. Login codes are printed in the server's window.

**Reset between tests:** nothing. If a match is still running, resign it.

## Part 3: final pass

### 1. A rated game

1. Press "Find match" on both, play a few moves and resign with one.
2. Expected on both: the result, the reason and the own Elo with its change. Back on the main screen, the Elo is the new one.

- [x] A rated game (2026-12-25)

### 2. Losing the connection

1. Start another match and play two moves.
2. Close B's `client.exe` with Alt+F4. Expected for A: a box that counts down from about 60 seconds.
3. Open `client.exe` again before it ends. Expected: B is back in the same match, and A's box disappears.
4. Play one move with each player. Leave this match open for the next test.

- [x] Losing the connection (2026-12-25)

### 3. The server restarts during a match

1. With the match open, note both Elos (at the top of the game) and press Ctrl+C in the server's window. Expected on both within about 15 seconds: "Reconnecting...".
2. Start the server again with the same command.
3. Expected on both: the main screen with "The server restarted, so your match was cancelled. Your Elo has not changed.", and the same Elo as before.
4. Press "Find match" on both. Expected: a new match starts. Resign it.

- [x] The server restarts during a match (2026-12-25)

### 4. Logging out

1. Log out with B on the main screen. Expected: the login screen.
2. Close `client.exe` and open it again. Expected: it asks for the login, because the saved one was deleted.
3. Log in again. Expected: the main screen with the same Elo. A stays connected all the time.

- [x] Logging out (2026-12-25)

### Afterwards

Close `client.exe` and Unity, and stop the server with Ctrl+C. If you made a new build, restore the four files that a build can change:

```powershell
git restore client/Assets/Settings/UniversalRP.asset client/Assets/UniversalRenderPipelineGlobalSettings.asset client/ProjectSettings/ProjectSettings.asset client/ProjectSettings/UnityConnectSettings.asset
```

## Part 4: tests done after each step

These do not need to be repeated for the final pass.

- [x] **Version and unreachable server** (2026-12-21). A client with another protocol version shows a full screen saying which side is out of date, with a Quit button, and keeps its saved login. With the server stopped, the client says that it cannot reach it, and the local game still works.
- [x] **Flood** (2026-12-21). A script sent 60 messages at once. The server closed that connection (`TooManyMessages` in its log), and the game that was open stayed connected.
- [x] **Server restart** (2026-12-24). After a planned stop and after a crash, both players were told that the match was cancelled, also the one who had closed the game, and only once. The Elo did not change.
- [x] **Cleanup and log** (2026-12-24). The first start deleted the old login codes and sessions, saved logins still worked, and searching the log for a match id showed the whole match.
- [x] **Stress test** (2026-12-25). It ended with `PASS`. With Unity, the game and the server closed:
  ```powershell
  dotnet run --project tools/Chess.Bots -- --matches 50 --minutes 10
  ```
