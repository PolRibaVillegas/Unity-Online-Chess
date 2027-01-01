# Phase 12 manual tests: community

The definition of done for Phase 12: two players play while a third watches live from the main menu; the players see the number of viewers change; the result updates the leaderboard, and the match can be replayed from My games.

- Part 1 maps each requirement to its automated tests.
- Part 2 is the setup, all on one PC.
- Part 3 is the definition of done.
- Part 4 lists the tests that were done after each earlier step.
- Part 5 is optional: the same with friends, through the tunnel.

Mark each test `[x]` when it behaves as expected.

## Part 1: requirements and automated tests

The tests are in `tests/Chess.Server.Tests`.

| Requirement | Automated tests | Manual tests |
|---|---|---|
| The leaderboard has the 10 best players and your own place | `LeaderboardTests` | 3, 4 |
| Your finished matches can be replayed, with their clocks | `MyGamesTests` | 3, 4 |
| The last match can be replayed without a connection | `LastGameTests` | 4 |
| The best live matches are in the menu | `LiveMatchesTests` | 3 |
| A match can be watched to its result, also after losing the connection | `WatchTests`, `WatchedGameTests` | 3 |
| A viewer can only watch, and knows nothing of draw offers | `WatchTests`: `AViewer_CanOnlyWatch`, `DrawOffers_StayBetweenThePlayers` | |
| A slow viewer does not delay the match | `WatchTests`: `ViewersWhoAreStuck_AreDroppedByAMove_AndEverybodyElseGetsIt`, `AViewerWhoDoesNotRead_IsDisconnected_AndThePlayersGoOn` | |
| The number of viewers is right, and told at most once a second | `WatchTests`: `TheNumberOfViewers_IsToldToEverybody_AtMostOnceASecond`, `OneViewerForAnother_WithinASecond_LeavesNobodyWithAWrongNumber` | 3 |
| Emails are never sent to other players | `NoEmailIsSent` in `LeaderboardTests`, `LiveMatchesTests` and `MyGamesTests` | |
| Many matches and viewers at once, without errors or leaks | `StressTests` (5 matches and 20 viewers for 8 seconds) | Stress test, with its results in the roadmap |

## Part 2: setup

Start with Unity, the game and the server closed. It needs a Windows build of this phase in `client/Builds/UnityOnlineChess`. Use PowerShell windows in the repository folder.

1. First window, the server. Leave it open: the login codes are printed there.
   ```powershell
   dotnet run --project src/Chess.Server
   ```
2. Second window, the first player. Log in as account **A**.
   ```powershell
   & "client/Builds/UnityOnlineChess/Unity Online Chess.exe" -server localhost:5260 -screen-fullscreen 0 -screen-width 960 -screen-height 540
   ```
3. Same window, the second player. Log in as account **B**. All builds share one saved login, but a login for another address is not used, so this one does not log in as A.
   ```powershell
   & "client/Builds/UnityOnlineChess/Unity Online Chess.exe" -server 127.0.0.1:5260 -screen-fullscreen 0 -screen-width 960 -screen-height 540
   ```
4. In Unity, open the `Boot` scene, press Play and log in as account **C**.

**Reset between tests:** resign any match that is still running.

## Part 3: the definition of done

1. Press "Find match" in A and B.
   - [x] The match appears in C's list within about 5 seconds (2027-01-01)
2. Click it in C.
   - [x] The board opens, and all three show the eye with 1 (2027-01-01)
3. Play some moves.
   - [x] C sees them, with their sounds, and the clocks run (2027-01-01)
4. Step back in C, then play a move in A or B.
   - [x] C stays on the earlier position, and "Back to live" shows the new move (2027-01-01)
5. Close B with Alt+F4, and open it again with the same command within 60 seconds.
   - [x] C sees a countdown, which disappears when B returns (2027-01-01)
6. Stop the server with Ctrl+C in its window, and start it again.
   - [x] C reconnects and says that the match ended meanwhile; the players are told that it was cancelled (2027-01-01)
7. Start a new match, watch it in C, and resign in A.
   - [x] C sees the winner, the reason and both Elo changes, and can try other moves (2027-01-01)
8. Go back to the menu in all three.
   - [x] The leaderboard has the new Elo, and A and B can replay the match in My games (2027-01-01)

## Part 4: tests after each step

Checked on 29 December 2026.

- [x] **Leaderboard:** it is on the left of the menu and does not touch the buttons or the texts. The hive is visible through the rows, the names are easy to read and your own row stands out
- [x] **Times:** after a match with a reconnection, "View board" shows the same times to both players, from 5:00
- [x] **My games:** the list scrolls, a match starts at its first position, another move can be tried, and "Back to my games" opens the list again. An older match has no clocks. It cannot be opened during a search
- [x] **Last game:** the board in the menu shows your last final position. Without the server, "Play offline" shows it as "My last game" and replays it. After logging out it is gone

## Part 5: with friends, optional

This was not done in this phase: on 29 December 2026 Cloudflare did not publish the addresses of new tunnels. A match through a tunnel passed in Phase 10.

1. Do part 1 of [`phase-10.md`](phase-10.md) with a new build. If nobody can reach the address, leave the tunnel open for 15 minutes: starting it again gives another address and begins the wait again.
2. Send the zip to two friends, and ask them to log in. Let them play against each other, and watch the match.
   - [ ] You see every move, and they see the eye with 1
3. Play against one of them while the other one watches.
   - [ ] You see the eye with 1, and the viewer sees the result and both Elo changes

## Reset

Press Ctrl+C in the windows of the tunnel and the server. The accounts and games stay in the database.
