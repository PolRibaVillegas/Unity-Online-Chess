# Phase 7 manual tests: disconnection and reconnection

The definition of done for Phase 7: each scenario of the roadmap's section 7 is covered by an automated server test with fake time, and by a manual test with real clients, both by killing the process and by unplugging the network.

- Part 1 maps each scenario to its automated tests.
- Part 2 is the setup for two machines.
- Part 3 is the manual tests. Mark each one `[x]` when it behaves as expected, and write down anything that does not.

## Part 1: scenarios and automated tests

The server tests are in `tests/Chess.Server.Tests` and use fake time (`FakeTime`). `Disconnect` is `DisconnectTests`, `Clock` is `ClockTests`, `Online` is `OnlineGameTests` and `Matchmaking` is `MatchmakingClientTests`.

| Section 7 scenario | Automated tests | Manual tests |
|---|---|---|
| One player disconnects; the match goes on, their clock runs | Disconnect: `ThePlayerWhoStays_CanMoveAndTheOfflinePlayersClockRuns`, `ThePlayerWhoStays_CanResign`, `EachDisconnection_HasAFreshTimer` | 1, 2 |
| They return within 60 s; the timer stops | Disconnect: `APlayerWhoReturns_GetsTheMatchBackAndTheOpponentIsTold`, `AReturningPlayer_ReconnectsWhileTheOpponentHasTheOfferPending`; Online: `AClientDroppedInAMatch_ReconnectsAndGetsItBack`, `ARestartedClient_GetsItsMatchBack` | 1, 2 |
| They do not return; the other player wins | Disconnect: `APlayerWhoDoesNotReturn_LosesWhenTheTimerRunsOut`, `ReturningAfterTheTimerRanOut_FindsNoMatch` | 3, 4 |
| ... unless the player who stayed cannot checkmate: a draw | Clock: `Abandoning_IsADrawWhenThePlayerWhoStayedCannotCheckmate` | 5 |
| The chess clock reaches 0 first | Disconnect: `TheOfflinePlayersClockRunningOutFirst_EndsTheGameOnTime`, `ThePresentPlayersClockRunningOut_LosesEvenWithTheOpponentOffline`, `ALateTimer_StillJudgesWhatHappenedFirst`, `AMoveAfterALateTimer_IsNotPlayedAndTheGameEnds` | 6 |
| The second player also disconnects; clocks stop; draw after 30 s | Disconnect: `BothPlayersOffline_IsADrawAfter30Seconds`, `WhileBothAreOffline_TheClocksStop`, `BothOfflineAgain_StartsAFresh30Seconds`, `TheSecondDisconnectionNoticedAfterTheFirstTimerRanOut_IsAnAbandonment`, `TheSecondDisconnectionNoticedAfterAFlagFell_IsATimeout` | 7 |
| One returns during the 30 s; clocks resume; the other's timer continues | Disconnect: `AfterOneReturns_TheOtherTimerContinuesFromWhatWasLeft` | 8 |
| Both disconnect at the same time | Disconnect: `BothPlayersDisconnectingAtTheSameTime_IsADrawAfter30Seconds` | 9 |
| A player reconnects: `match_state` and straight into the Game scene | Disconnect: `APlayerWhoReturns_GetsTheMatchBackAndTheOpponentIsTold`, `AReplacedLogin_HandsTheSeatOverSilently`, `AReplacedLoginWhileOffline_IsAnOrdinaryReturn`, `TheOldConnectionOfAReplacedLogin_CanNoLongerPlay`; Matchmaking: `AfterReconnecting_TheClientAsksForItsMatch_AndTheResumedMatchContinuesIt`, `AResumedMatchWhenIdle_StartsFollowingIt` | 1, 2, 10 |
| A result decided while a player was away | Disconnect: `AMissedResult_IsSentOnceAfterLogin`, `ADrawWhileBothWereOffline_IsSentToBothWhenTheyReturn`, `ATimeoutWhileOffline_IsSentAfterLogin`, `AResignationWhileOffline_IsSentAfterLogin`, `ACheckmateWhileOffline_IsSentAfterLogin`, `AReconnectingClientAskingForItsMatch_GetsTheResultAndThenNoMatch`, `ALoginAfterABrokenConnection_GetsTheRecentResultAgain`; Online: `AResultMissedWhileAway_IsReportedAfterTheNextLogin` | 3, 4, 7, 9 |
| The server restarts during a match | Disconnect: `ServerShutdownWithAPlayerOffline_DropsTheMatchSilently`; Matchmaking: `NoMatchAfterReconnecting_EndsTheMatchAsNoLongerAvailable` | 11 |

## Part 2: setup

**Machines**

- **Laptop:** the server, and the Unity editor as player A.
- **PC:** the Windows build as player B, on the same home network. It is the one that gets unplugged.

**Once, on the laptop**

1. Make a Windows build into `client/Builds/` (File > Build Profiles > Windows > Build).
2. Close Unity. Wait until it is fully closed, then restore the four files a build changes:
   ```powershell
   git restore client/Assets/Settings/UniversalRP.asset client/Assets/UniversalRenderPipelineGlobalSettings.asset client/ProjectSettings/ProjectSettings.asset client/ProjectSettings/UnityConnectSettings.asset
   ```
3. Copy the whole `client/Builds` folder to the PC, for example with a USB stick, to `C:\ChessTest` on the PC.
4. Find the laptop's address. In PowerShell, run `ipconfig` and note the **IPv4 Address** of the network adapter that is connected, for example `192.168.1.189`. It is written `<laptop>` below; type the real address instead, without the `< >`.

**Starting the server (laptop, PowerShell window 1, at the repository root)**

The normal command, which accepts connections from the PC:
```powershell
dotnet run --project src/Chess.Server -- --urls=http://0.0.0.0:5260
```
- The PC can only connect if the laptop's firewall lets it in. The server runs as `Chess.Server.exe`, and by default Windows blocks incoming connections to it. Two settings on the laptop, both your choice:
  1. Set the home network to **Private**: Settings > Network & internet > Wi-Fi (or Ethernet) > the network's properties > Network profile type > Private. On a Public network Windows is stricter, and the rule below does not apply.
  2. Allow the server's port on private networks only. In PowerShell **run as administrator**:
     ```powershell
     New-NetFirewallRule -DisplayName "Chess server (test)" -Direction Inbound -Protocol TCP -LocalPort 5260 -Action Allow -Profile Private
     ```
- To check from the PC, with the server running, in PowerShell: `Test-NetConnection <laptop> -Port 5260`. `TcpTestSucceeded : True` means it can connect. If it is still False, check that both machines are on the same network (not a guest network, which often blocks machines from seeing each other).
- Login codes, also the PC's, are printed in this window.
- To stop the server: Ctrl+C in this window. Some tests use different settings: stop it and start it with the command the test gives.

**Starting the players**

- **Laptop:** open Unity, open the project and press Play. Log in as player A.
- **PC:** start the game so that it connects to the laptop instead of to itself. Double-clicking `client.exe` is not enough: it would look for a server on the PC. Either way below works:
  - **A shortcut (easiest):** in `C:\ChessTest`, right-click `client.exe` > Show more options > Create shortcut. Right-click the new shortcut > Properties. In **Target**, after the closing quote, add a space and `-server <laptop>:5260`, so it ends like `client.exe" -server 192.168.1.189:5260`. Click OK. From now on, double-click the shortcut.
  - **PowerShell:** `cd C:\ChessTest`, then `.\client.exe -server <laptop>:5260`. (`.\` means "the program in this folder".)

  Log in as player B. The game remembers the login, but only for this server address.
- The laptop's address can change, for example after the router restarts. If the PC cannot connect, run `ipconfig` on the laptop again and update the shortcut.

**A match:** click "Find match" on both. Note which player is White: it is written in the line at the top.

**Ways to go offline**

- **Kill (PC):** Task Manager > `client.exe` > End task. The server notices at once.
- **Kill (laptop):** stop Play mode in the editor. This closes the connection properly, which the server also notices at once.
- **Unplug (PC):** turn Wi-Fi off, or pull the network cable. Nothing is closed, so the server only notices after **15 seconds** without messages, and the PC's game notices after 15 seconds too.

**Returning**

- After a kill: start the game again (PC: the same command; laptop: press Play). It logs in by itself.
- After an unplug: turn Wi-Fi back on. The game is already retrying every 2 seconds and gets back on its own.

**Reset between tests:** if a match is still running, resign it on either side. If the clients are confused, stop the server and start it again: that drops every match and every stored result.

## Part 3: manual tests

Times are approximate: "60 s" starts when the server notices the disconnection.

### 1. One player leaves and returns (kill)

1. Start a match. Play a move or two.
2. Kill the PC's game.
3. Expected on the laptop within a few seconds: the box in the bottom-left corner, "Opponent disconnected", with "1:00 left to return" counting down. If it is your turn you can still move; the PC player's clock runs if it is their turn.
4. Start the PC's game again before the countdown ends.
5. Expected on the PC: it opens the Game scene directly, with the same moves and clocks. Expected on the laptop: the box disappears. Play one more move on each side.

- [ ] Kill and return

### 2. One player leaves and returns (unplug)

1. Start a match. Play a move or two.
2. Turn off the PC's Wi-Fi.
3. Expected on the PC within about 15 seconds: the "Reconnecting..." overlay, with "Retry N in 2 s" counting down. The clocks keep running and the board cannot be clicked.
4. Expected on the laptop within about 15 seconds: "Opponent disconnected", "1:00 left to return", counting down.
5. Turn the Wi-Fi back on before the countdown ends.
6. Expected on the PC within a few seconds of the network coming back: the overlay goes away, and the game goes on with the correct position and clocks. Expected on the laptop: the box disappears.

- [ ] Unplug and return

### 3. One player does not return (kill)

1. Start a match. Kill the PC's game.
2. Wait for the laptop's countdown to reach 0.
3. Expected on the laptop: "You win", with "Abandonment: did not return in time".
4. Start the PC's game again.
5. Expected on the PC: the main screen, with "Your last game ended while you were away: <A's color> won (Abandonment: did not return in time)."

- [ ] Kill, no return

### 4. One player does not return (unplug)

1. Start a match. Turn off the PC's Wi-Fi.
2. Wait about 75 seconds: 15 for the server to notice, then 60.
3. Expected on the laptop: "You win", with "Abandonment: did not return in time". The PC still shows "Reconnecting...".
4. Turn the Wi-Fi back on.
5. Expected on the PC: the overlay goes away and the Game scene shows "You lose", with the same reason.

- [ ] Unplug, no return

### 5. Abandonment when the player who stayed cannot checkmate

1. Stop the server and start it from a position where White has a king and a rook and Black only a king:
   ```powershell
   dotnet run --project src/Chess.Server -- --urls=http://0.0.0.0:5260 "--Match:StartFen=k7/8/1K6/8/8/8/8/7R w - - 0 1"
   ```
2. Start a match. Make the **White** player leave, with a kill or an unplug.
3. Expected on Black's side when the countdown ends: "Draw", with "Abandonment, but checkmate was not possible".
4. Start another match and make the **Black** player leave. Expected on White's side: "You win", with "Abandonment: did not return in time".
5. Stop the server and start it again with the normal command.

- [ ] Draw when the player who stayed cannot checkmate

### 6. The chess clock runs out first

1. Stop the server and start it with 40 seconds per player:
   ```powershell
   dotnet run --project src/Chess.Server -- --urls=http://0.0.0.0:5260 "--Match:InitialSeconds=40"
   ```
2. Start a match. The player whose turn it is leaves (at the start, White): a kill, or for an unplug, the PC must be that player.
3. Their clock keeps running: 10 seconds of grace, then 40.
4. Expected on the other side after about 50 seconds, before the 60-second countdown ends: "You win", with "Time ran out".
5. Bring the player back. Expected after a kill: the main screen notice, "Your last game ended while you were away: <winner's color> won (Time ran out)." Expected after an unplug: the Game scene shows "You lose", with "Time ran out".
6. Stop the server and start it again with the normal command.

- [ ] Timeout before the disconnect timer

### 7. The second player also leaves: a draw after 30 seconds

1. Start a match. Turn off the PC's Wi-Fi.
2. Wait until the laptop shows "Opponent disconnected" (about 15 seconds).
3. Stop Play mode in the editor. Both players are now offline: the clocks stop and a 30-second timer starts.
4. Wait at least 30 seconds.
5. Press Play in the editor. Expected: the main screen, with "Your last game ended while you were away: Draw (Both players disconnected)."
6. Turn the PC's Wi-Fi back on. Expected: the overlay goes away and the Game scene shows "Draw", with "Both players disconnected".

- [ ] Both offline, draw

### 8. One returns during the 30 seconds

1. Start a match and play a few moves. Note both clocks.
2. Turn off the PC's Wi-Fi. Wait until the laptop shows the countdown, and let it run for about 20 seconds. Note the time it shows, for example 0:40.
3. Stop Play mode in the editor. Both are offline.
4. Within 30 seconds, press Play again.
5. Expected on the laptop: the Game scene opens directly. The clocks continue from where they were when the second player left, not from 5:00 and not lower by the time spent offline. The box shows the PC player's time to return continuing from about what it showed in step 2 (for example 0:40), not 1:00.
6. Turn the PC's Wi-Fi back on before that countdown ends. Expected: the game goes on for both.

- [ ] One returns during the 30 seconds

### 9. Both leave at the same time

1. Start a match.
2. Within a second or two of each other: kill the PC's game and stop Play mode in the editor.
3. Wait at least 30 seconds.
4. Start both again. Expected on both main screens: "Your last game ended while you were away: Draw (Both players disconnected)."

- [ ] Both at the same time

### 10. A newer login of the same account takes over the match

1. Start a match: laptop editor as A, PC as B.
2. On the laptop, start the build too, in a second PowerShell window at the repository root:
   ```powershell
   .\client\Builds\client.exe
   ```
   If it opens logged in as someone else, log out and log in as **B** (the code is printed in window 1).
3. Expected on the laptop build: it opens the Game scene directly, with B's match. Expected on the PC: the login screen, with "You were logged out because your account logged in somewhere else." Expected in the editor (A): nothing at all, no "Opponent disconnected".
4. Play a move from the laptop build. Expected: the editor sees it.
5. Resign, close the laptop build, and later log the PC in again as B.

- [ ] Newer login takes over

### 11. The server restarts during a match

1. Start a match. Stop the server with Ctrl+C.
2. Expected on both within about 15 seconds: the "Reconnecting..." overlay. "Retry now" starts an attempt at once.
3. Start the server again with the normal command. Matches live only in memory, so this one is gone.
4. Expected on both: the main screen, with "The match is no longer available." Since Phase 9 the text is "The server restarted, so your match was cancelled. Your Elo has not changed."

- [ ] Server restart

## Afterwards

1. Stop the server with Ctrl+C, close the PC's game, stop Play mode and close Unity.
2. If you built again, restore the four files with the command in Part 2 once Unity is fully closed.
3. To remove the firewall rule, in PowerShell run as administrator: `Remove-NetFirewallRule -DisplayName "Chess server (test)"`. The network can stay Private: it is the usual setting for a home network.
