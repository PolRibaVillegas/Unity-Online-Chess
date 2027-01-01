# Unity Online Chess: Project Roadmap

Learning project. Goal: a solid, server-authoritative online chess game for Windows, built so the architecture can later be reused for a custom chess-like strategy game with different pieces.

**Change of plan: art.** Art was out of scope at first, so that the work went into the architecture, the rules and the network code. Phases 2 to 9 used colored squares and discs with letters. In Phase 10, with everything working and friends about to play, that decision was changed:

- Friends judge the game by what they see, and they test more a game that they enjoy.
- Placeholder pieces were hard to read for anyone who did not make the game.
- It is a portfolio project too, and the look shows it as a finished product.

It was cheap to do last: the client already kept its drawing apart from the rules, so neither the server nor the protocol changed. Your own game can follow the same order: placeholders first, art when the game works.

---

## 1. Confirmed decisions

| Area | Decision |
|---|---|
| Platform | Windows standalone (PC) only |
| Engine | Unity 2D project (Unity 6000.4.1f1, Mono scripting backend) |
| Server | Custom C# server, ASP.NET Core, authoritative |
| Transport | Raw WebSockets with JSON messages for the game. HTTP endpoints for login. |
| Rules | One shared C# library (`Chess.Core`) used by both Unity and the server |
| Database | SQLite (EF Core) for now. Can move to Postgres later. |
| Login | Passwordless: username + email, 6-digit code sent by email, valid 4 minutes |
| Session | Session token stored locally, valid about 30 days |
| Elo | Standard formula, K = 32, starting rating 1200 |
| Matchmaking | First-come queue, pair the first two players (no Elo range yet) |
| Time control | 5 minutes per player, no increment. Each player gets a 10-second grace period on their first move only (see section 6) |
| Color | Random assignment by the server |
| Draws | Stalemate, threefold repetition, 50-move rule, insufficient material, draw offer, agreement |
| Resignation | Supported |
| Timeout | Loss, except when the opponent has insufficient material, which is a draw |
| Disconnection | See section 7 |
| Hosting | localhost, then a tunnel from the developer's PC. No VPS in this project (Phase 10) |

---

## 2. Architecture overview

```
┌────────────────────┐        WebSocket (JSON)        ┌───────────────────────────┐
│   Unity client     │  <───────────────────────────> │   Chess.Server (ASP.NET)  │
│  - Scenes / UI     │        HTTP (login only)       │  - Auth + sessions        │
│  - Board rendering │                                │  - Matchmaking queue      │
│  - Local move      │                                │  - Match rooms + clocks   │
│    validation      │                                │  - Elo + persistence      │
└─────────┬──────────┘                                └─────────────┬─────────────┘
          │ references                                              │ references
          └───────────────────────►  Chess.Core  ◄─────────────────┘
                              (rules, board, moves, FEN)
                        Chess.Protocol (message definitions)
```

**Principle:** the client only sends *intentions* (move, resign, offer draw). The server validates everything, owns the clocks, decides results and computes Elo. The client renders what the server says.

**Solution layout**

```
UnityOnlineChess/
├─ src/
│  ├─ Chess.Core/        (class library, netstandard2.1, C# 9, no Unity or ASP.NET deps)
│  ├─ Chess.Protocol/    (class library, same targets, message DTOs shared by both sides)
│  └─ Chess.Server/      (ASP.NET Core)
├─ tests/
│  ├─ Chess.Core.Tests/
│  └─ Chess.Server.Tests/
├─ tools/
│  └─ Chess.Bots/        (bots for the stress test)
├─ client/               (Unity project)
│  └─ Assets/Plugins/    (receives Chess.Core.dll and Chess.Protocol.dll, post-build copy)
└─ docs/                 (this roadmap, protocol notes)
```

Notes:
- Core and Protocol target `netstandard2.1` with `LangVersion 9` so Unity can consume them.
- The built DLLs (with `.pdb`) are copied to `client/Assets/Plugins/` by a post-build step, so there is a single source of truth.
- JSON library: Newtonsoft.Json on both sides (Unity package `com.unity.nuget.newtonsoft-json`).
- Networking in Unity: `System.Net.WebSockets.ClientWebSocket` plus a main-thread dispatcher queue, because Unity APIs can only be called from the main thread.

---

## 3. Phased route

Each phase has a goal, tasks and a **definition of done** (DoD) to verify before moving on. Do not start a phase until the previous DoD is met.

### Phase 0: Setup and tooling
**Goal:** empty but working skeleton for all three projects.

- Create the Git repository (`.gitignore` for Unity and .NET).
- Install .NET SDK 11 and an IDE Visual Studio.
- Create the solution, `Chess.Core`, `Chess.Protocol`, `Chess.Server`, and the test projects.
- Create the Unity 2D project in `client/` (Windows build target, Mono backend).
- Add the post-build copy of the DLLs into `Assets/Plugins/`.
- Add a trivial class in `Chess.Core` and call it from a Unity script to prove the DLL flow works.

**DoD:** `dotnet build` is green, the Unity project opens without errors and logs a message coming from `Chess.Core`.

### Phase 1: Chess.Core (rules library)
**Goal:** a complete, tested chess engine with no UI and no networking.

- Types: `Piece`, `PieceType`, `PlayerColor` (not `Color`, to avoid a clash with `UnityEngine.Color`), `Square`, `Move`, `Board`, `GameState`.
- Board representation: start simple (8×8 array or mailbox). Optimize later only if needed.
- Pseudo-legal move generation per piece, then legality filtering (king not left in check).
- Special rules: castling (all conditions), en passant, promotion (default queen, selectable piece).
- Game status: check, checkmate, stalemate.
- Draw rules: threefold repetition (position hashing), 50-move rule, insufficient material.
- FEN import and export, and a move history with SAN or a simple notation.
- Public API sketch: `GameState.LegalMoves()`, `GameState.TryApply(Move)`, `GameState.Status`, `GameState.ToFen()`.
- **Design for the future:** piece movement defined through a rule or strategy object per piece type rather than hard-coded `switch` statements spread around. This is what will let you swap in custom pieces later.

**Testing (critical):**
- Perft tests against known node counts. Start position: depth 1 = 20, depth 2 = 400, depth 3 = 8,902, depth 4 = 197,281. Also use the well-known "Kiwipete" position and others from the Chess Programming Wiki perft suite.
- Unit tests for each special rule and each draw rule, including tricky cases (en passant discovering a check, castling through or out of check, promotion with capture).

**DoD:** all perft positions match, all rule tests pass.

### Phase 2: Unity offline prototype (hot-seat)
**Goal:** play a full local game in Unity using only `Chess.Core`, to validate the rules visually.

- Scenes: `Boot`, `Login` (stub), `Main` (stub), `Game`.
- Scene flow manager (a persistent object that loads scenes and holds shared state).
- Board view: generated at runtime from colored squares (`SpriteRenderer`). Coordinates and orientation (flip for black).
- Piece view: placeholder sprites (colored shapes or letters).
- Input: click-to-select then click-to-move, highlight of legal moves, last-move highlight, check highlight, promotion picker.
- UI (uGUI + TextMeshPro): move list, status text, local clock display (no authority yet).
- Architecture rule: **`BoardView` never contains rules.** It asks `Chess.Core` and displays the result.

**DoD:** two humans can play a legal full game on one PC, including castling, en passant, promotion and every end state.

### Phase 3: Server skeleton and protocol
**Goal:** server and client can exchange messages reliably.

- ASP.NET Core project with a `/ws` endpoint, structured logging and configuration files.
- Message envelope: `{ "type": "...", "id": "...", "payload": { ... } }`, defined in `Chess.Protocol`.
- Connection manager: track connections, send and receive loops, heartbeat (ping and pong with timeout) to detect dead connections.
- Unity `NetworkClient`: connect, reconnect-with-backoff skeleton, send queue, main-thread dispatcher, typed message handlers.
- A simple "echo" and "ping latency" test message.

**DoD:** Unity connects to the local server, exchanges messages, and the server detects a client that disappears within the heartbeat timeout.

### Phase 4: Accounts and login
**Goal:** users can register and log in with the email code flow.

**Server**
- Tables: `Users (Id, Username, Email, Elo, CreatedAt)`, `LoginRequests`, `Sessions`.
- `POST /auth/request { email }`: creates a login request with a random 6-digit code and emails it. The reply is the same whether or not the email has an account. A new code replaces the earlier one. Only a **keyed hash** of the code is stored. Expires after 4 minutes.
- `POST /auth/verify { email, code, username? }`: max 5 attempts per request, single use, returns a session token. For a new email, the reply to a correct code without a username is `username_required`, and the same code is sent again with one. A new user is created only after a successful verification.
- Session token: 32 random bytes, stored **hashed**, valid 30 days from login (use does not extend it), revocable. `POST /auth/logout` ends that session only; a new login keeps the others.
- Rate limiting per email and per IP on code requests, and per IP on code checks.
- `IEmailSender` interface. Development implementation: `ConsoleEmailSender` prints the code in the server console. Later: a real provider (Resend, Brevo, etc.). The email text includes the time and requesting IP.
- Username rules: 3–16 characters, letters, digits and underscore, case-insensitive unique.
- WebSocket authentication: the first message after connecting is `auth { token }`. The token is not placed in the URL. One active connection per account (a new connection replaces the old one).

**Client**
- `Login` scene: email field, "send code" button, username field (shown to new users after the code), code entry with a visible countdown (4:00), error messages.
- Store the session token in `Application.persistentDataPath`. Automatic login on startup if the token is valid.

**DoD:** register a new account, log out, log in again with a code, restart the game and get logged in automatically, and expired or wrong codes are rejected properly.

### Phase 5: Main scene and matchmaking
**Goal:** a logged-in player sees their data and can search for a game.

- `Main` scene shows username and Elo (fetched from the server after authentication).
- "Search game" and "Cancel search" buttons, with a searching state and timer.
- Server `MatchmakingQueue`: FIFO list. A background loop (or event on enqueue) pairs the first two players.
- Rules: a user can only be in the queue once, and not while in a game. Remove the user from the queue on disconnect or cancel.
- On pairing: create a `Match`, assign colors randomly (server RNG), notify both players with `match_found { matchId, color, opponentName, opponentElo, timeControl }`.
- Client transitions to the `Game` scene.

**DoD:** two clients search, get paired, receive opposite colors, and cancelling or disconnecting while queued leaves no ghost entries.

### Phase 6: Authoritative match
**Goal:** play a full online game decided by the server.

**Server (`Match` class)**
- Holds a `GameState` from `Chess.Core`, both player slots, and the clocks.
- Message `move { from, to, promotion? }`: the server checks that the sender is a player in this match, that it is their turn, and that the move is legal. Then it applies the move and broadcasts `move_applied` (with server-side clock values) to both players. Illegal moves get `move_rejected` and the client resynchronizes.
- Clocks: server-authoritative, 5:00 each, no increment, plus the 10-second first-move grace period per player (section 6). Implementation uses monotonic timestamps (`Stopwatch`), not per-tick decrementing. A timer or scheduler fires at the active player's flag time. Clients display a local countdown and **correct it** with every server message.
- Game end detection through `Chess.Core`, plus timeout (with the insufficient-material exception), resignation (`resign`), and draw offers.
- Draw offers: `draw_offer`, `draw_accept`, `draw_decline`. One pending offer at a time, canceled automatically when the offerer's opponent makes a move. Limit offers (for example, one per player per 5 moves) to prevent spam.
- Repetition and 50-move draws are applied automatically by the server (simplest, and always consistent).
- `game_over { result, reason }` message.
- Full state message `match_state` (FEN, move list, clocks, status) used for sync and reconnection.

**Client**
- `Game` scene is now driven by server messages. Optimistic local validation using `Chess.Core` (instant feedback), but the server decides: on `move_rejected` the board is restored from `match_state`.
- UI: both clocks, a visible 10-second grace indicator for each player's first move (section 6), player names and Elo, resign button (with confirmation), draw offer button, incoming draw offer popup, end-of-game panel with result and reason.

**DoD:** two clients play complete games ending in checkmate, stalemate, each automatic draw type, timeout, resignation and accepted draw. A hacked or malformed move message cannot corrupt the match.

**Known limitations after Phase 6**
- A disconnect, including one caused by a message that closes the connection, drops the match with no result, even in a lost position (unless the time had already run out). Phase 7 changed this.
- No Elo changes, and no game is saved (Phase 8).
- Matches have no message rate limit. A client that floods the server can grow its logs and slow the lock that all matches share. Phase 9 added a limit.
- If client and server ever disagree, the final board can miss the last move when the game ends during a resync. If the first game state cannot be read at all, the screen stays on "Starting the game..." until the server ends the game.
- A draw offer cannot be withdrawn.
- If `match_found` has an unknown color (a server bug or mismatched versions), the client resigns, so the opponent wins.
- On very wide screens the draw offer box can overlap the status text area.

### Phase 7: Disconnection and reconnection
**Goal:** implement the agreed rules exactly. See section 7 for the state machine.

- Detect disconnect (socket closed or heartbeat timeout).
- Per-player disconnect timer (60 s) and a both-disconnected timer (30 s).
- Reconnection: after authenticating, the server checks whether the user has an active match and sends `match_found` (with `resumed`) and `match_state`. The client goes straight to the `Game` scene.
- Notify the opponent with `opponent_disconnected { msLeft }` and `opponent_reconnected`.
- UI: an "Opponent disconnected, 0:xx left to return" box.

**DoD:** each scenario in section 7 is covered by an automated server test (with fake time) and a manual test with real clients (kill the process, unplug the network). The checklist is in [`docs/manual-tests/phase-7.md`](manual-tests/phase-7.md).

**As built** (details in `docs/protocol.md`, "Disconnection" and "Client behavior")
- A match belongs to the two accounts. A newer login of the same account takes over the seat at once, and the opponent is told nothing.
- A result decided while a player was away is sent after their next login (`game_over` with `missed`). A result that may not have arrived is sent once more within 2 minutes.
- `match_ended` no longer exists (protocol version 3).
- During a match the client retries about every 2 seconds, with no limit. It keeps the board while reconnecting, and the player can leave to the menu (the match goes on on the server).
- The client can be pointed at another machine with `client.exe -server host[:port]`, for testing (Phase 10 replaces it with a configuration file).

**Known limitations after Phase 7**
- Matches and missed results live only in the server's memory. A server restart drops matches with no result (clients see "The match is no longer available") and loses the missed results (Phase 9). Phase 9 tells the players that the server restarted; missed results are still lost.
- The server keeps one missed result per account; a newer one replaces the older.
- A pulled cable is noticed after up to 15 seconds, by both the server and the client, so the 60 seconds start late and the player who stays waits longer.
- During a match the client retries every 2 seconds for as long as the match lasts on its side, also if the server is down for a long time.
- While both players are offline the server stops the clocks and the disconnect timer, but each client keeps counting them down on screen until the server's `match_state` corrects them when it returns.
- The missed-result notice on the main screen names the winning color ("White won"), not "you won", because `game_over` does not say which color the player had. Phase 8 changed this.
- "Back to menu" while reconnecting only leaves the match on this client. The match goes on, and the player loses it if they do not return in time.
- No Elo changes, and no game is saved (Phase 8).
- Matches have no message rate limit. A client that floods the server can grow its logs and slow the lock that all matches share. Phase 9 added a limit.
- If client and server ever disagree, the final board can miss the last move when the game ends during a resync. If the first game state cannot be read at all, the screen stays on "Starting the game..." until the server ends the game.
- A draw offer cannot be withdrawn.
- If `match_found` has an unknown color (a server bug or mismatched versions), the client resigns, so the opponent wins.
- On very wide screens the draw offer box can overlap the status text area.

### Phase 8: Elo and persistence
**Goal:** results change ratings and everything is saved.

- `EloService`: expected score `E = 1 / (1 + 10^((Rb - Ra) / 400))`, new rating `R' = R + 32 × (S - E)`, where S = 1 / 0.5 / 0. Ratings are rounded to integers. Both updates use the **pre-game** ratings of both players. The update happens in one DB transaction together with saving the match.
- Tables: `Matches (Id, WhiteId, BlackId, Result, Reason, PgnOrMoves, StartedAt, EndedAt, WhiteEloBefore, BlackEloBefore, WhiteEloAfter, BlackEloAfter)`.
- `game_over` message includes the Elo before and after for both players (the client works out the change), and the color the receiver played.
- Client: end-of-game panel shows the Elo change, then "Back to menu" returns to `Main` with the updated Elo.
- Guarantee a match finalizes **exactly once** (idempotent finalization), even if several end conditions happen at nearly the same time.

**DoD:** after games, ratings are correct (verified by unit tests with hand-computed examples), saved, and visible after restarting both server and client. The checklist is in [`docs/manual-tests/phase-8.md`](manual-tests/phase-8.md).

**As built** (details in `docs/protocol.md`, "Rating")
- Every match that ends with a result is saved and rated before the players are told. The key of `Matches` is the match id, so a match cannot be saved twice.
- `Moves` holds the moves in coordinate notation (`e2e4 e7e5 e7e8q`), and `StartFen` the starting position when it is not the normal one.
- If the save fails, the result still counts, but no rating changes and the client says that the game was not rated.
- Matches dropped by a server stop are not saved and not rated.
- Protocol version 4: `game_over` has `color` and `elo`.

**Known limitations after Phase 8**
- A match is saved while all matches share one lock. That normally takes a few milliseconds. If another program holds the database's write lock, each save gives up after about 2 seconds and the match stays unrated. Meanwhile every other match waits, and that wait counts against the clock of the player to move (and against a disconnect timer). Since Phase 9 the start of a match writes to the database too, with the same wait.
- A match that could not be saved is not tried again.
- Saved matches cannot be seen in the game yet. Phase 12 added My games.
- The other limitations after Phase 7 still apply.

### Phase 9: Hardening and testing
**Goal:** confidence before real users.

- Server integration tests using in-process test clients (play full games, disconnect scenarios, concurrency).
- A simple **bot client** (random legal moves) to stress-test many simultaneous matches.
- Input validation on every message (size limits, schema, authentication state). Never trust the client.
- Handle server restart (error or maintenance): active matches are marked as abandoned with no Elo change (decided). Players get a clear message on reconnect.
- Logging with match IDs, a clear error screen on the client (server unreachable, version mismatch).
- Protocol version number checked on connect, so old clients get a clear "please update" message.
- Cleanup of expired login requests and sessions (background job).

**DoD:** 50+ simultaneous bot matches run without errors or leaks, and malformed messages never crash the server. The checklist is in [`docs/manual-tests/phase-9.md`](manual-tests/phase-9.md).

**As built** (details in `docs/protocol.md`, "Server restart", "Limits" and "Version")
- Protocol version 5. The server accepts only its own version, and the client says which side is out of date.
- Each connection can send 40 messages at once and then 10 per second, and the server accepts 1000 connections. An unexpected error closes only the connections it affects.
- `OpenMatches` has a row for each match being played. A row that is still there when the server starts is a match that was cut off: it is not rated, and `match_abandoned` tells each player once.
- Old login codes, sessions and cut-off matches are deleted when the server starts and every hour.
- Every log line about a match has its id, also the lines about its players' connections.
- The lock that all matches share reports how long it is waited for and held, as .NET metrics.

**Stress test** (`tools/Chess.Bots`, server and bots on the same PC, debug build, 10 minutes each, both passed)

| | 50+ matches at once | 200+ matches at once |
|---|---|---|
| Matches saved | 564 | 2046 |
| 99% of moves confirmed within | 16 ms | 26 ms |
| Slowest move | 63 ms | 144 ms |
| 99% of the waits for the shared lock | 4.6 ms | 10.5 ms |
| Longest wait for the shared lock | 66 ms | 124 ms |

- One lock for all matches is enough at this size.
- An earlier 200-match run had one move of 236,256 that took 1.3 s. The lock was not the cause (its longest wait was 0.2 s), and it did not happen again. The bots now print details about every move over 200 ms.

**Known limitations after Phase 9**
- A server restart cancels the matches being played; they are not resumed.
- If the connection breaks just as `match_abandoned` is sent, that player sees "The match is no longer available." instead.
- The results that players missed while away are still lost in a restart. The rating is saved.
- There is no limit on connections per IP address yet. Phase 10 added one.
- The cause of the 1.3 s move above is not known for certain. A later run had moves of 0.3 s, all at the same moment, while more than 1000 tasks waited in the program that runs both the bots and the server. That may be the cause, and not the server alone.
- The other limitations after Phase 8 still apply.

### Phase 10: Deployment and distribution
**Goal:** friends can play.

1. **Localhost** for development (already used).
2. **Tunnel** (a Cloudflare Quick Tunnel; Tailscale if it does not work) exposing the server from your PC for friend test sessions. The client server address goes in a config file, and the client uses `wss://` and `https://`.
3. **VPS: not in this project** (decided 2026-12-25, to keep the cost at zero). The planned custom game would need one: Docker image, SQLite file on a persistent volume with backups, Caddy for HTTPS.
4. Real emails, sent from a separate free Gmail account (secrets through environment variables, never in Git). Kept simple: the custom game is meant to use Steam accounts instead.
5. A limit on connections per IP address, using the real address behind the tunnel or proxy. Until then, one computer can fill all 1000 places, and a player who loses the connection meanwhile cannot return to their match in time.
   Also a short pause between the matches of one account: accounts that start and resign matches without stopping stay within the message limit, but each match writes to the database while all matches share one lock.
6. Windows build of the client (a zip or simple installer) with a server address config. Version it.

**DoD:** a friend on another network can install the build, register, receive the email code, play a rated game against you and see their Elo update.

**Steps**
1. Server protection: real player address behind the tunnel, 20 connections per address (IPv6 by /64 block), 10 seconds between the starts of two matches of one account. Built.
2. Client: server address in `server.txt` (then `localhost`; `-server` wins), `https` and `wss`, company "Themed", product "Unity Online Chess", version 0.10.0. Built.
3. Email sender: Gmail through .NET's own mail client, chosen with `--Email:Sender=Gmail`, credentials in environment variables, at most 100 codes in 24 hours. Built; a real email arrived on 26 December 2026.
4. Tunnel test with a build: Cloudflare Quick Tunnel, and a `public` launch profile (outside development, real emails). A script logged in and played a rated match through a real tunnel, and the server saw the real address, not a forged one. Then tested by hand with a build through the tunnel on 27 December 2026.
5. Release: `tools/release/New-Release.ps1` makes the zip, and `docs/manual-tests/phase-10.md` is the checklist. Built; the final test with a friend on another network passed on 27 December 2026, so the definition of done is met.

6. Look, added before the test with a friend (27 December 2026): flat piece images drawn by `tools/art/Draw-Pieces.ps1`, a honey palette, a hive behind the menus and the board, hexagons to choose a promotion, and an icon. The disc with a letter stays only for piece types without an image. Built and checked in Unity and in a build.
7. Suggestions from the friend who tested it (version 0.10.1): an "Exit game" button on the menus, and a bar for each player with the pieces and points they are ahead by. Client only. Built and checked in Unity.
8. Finishing touches: the Oxanium font (SIL Open Font License) and buttons shaped like long hexagons, and a honey outline instead of a plain box for the draw offer and the "opponent disconnected" message. Built and checked in Unity and in a build.

**Known limitations**
- The headers of the login emails show the name of the server's PC and its public IP address to whoever receives a code. Acceptable among friends. A public server should send email from a VPS or through an email service.
- The tunnel's address changes every time it starts, so players must edit `server.txt` and log in again.
- One address can use up the 100 daily login codes in about 5 hours. Restarting the server clears the count.
- The build is not signed, so Windows can warn before it starts.

### Phase 11: Board and analysis
**Goal:** a better board, and tools to review and try moves. Everything must be reusable in the custom game.

Client only: the server, the protocol and the database do not change, so version 0.10.1 still works with the server. This phase is version 0.11.0.

Replay, trying other lines, the analysis board and, in Phase 12, watching a match all need the same thing: a list of moves to step through and branch from. It is built once, in `Net/Core` without Unity APIs, so it can be tested.

**Steps**
1. **Drag and drop**, with the clicks kept as they are, and pieces that slide when they move. A dragged piece does not slide again when it is dropped.
2. **The shared move list:** go to the start, back, forward and to the end, go to any move, and one side line that starts at any move. Returning to the game shows its original moves again. With tests.
3. **Replay after a match:** "View board" gets buttons, the arrow keys and moves that can be clicked.
4. **Other lines:** while replaying, play a different move to start a side line. Only one exists at a time: starting another replaces it. Full trees of variations are left out on purpose, because they need a much more complex move list.
5. **Analysis board:** opened from a small board with all the pieces in an unused part of the main menu. Both sides are moved freely, without clocks. It cannot be opened during a search or a match.
6. **Sounds:** move, capture, check, end of the game and low time, with a way to turn them off.

**Modularity rules**
- The move list, the replay and the analysis board get the `Variant` (board size, pieces and start position) and ask `GameState` about every rule.
- A new piece type should need only its rules, its images and its points (`MaterialBalance`).

**DoD:** after an online match, a player can step through it in both directions, try a different line and return to the original moves; the analysis board plays any legal game from the start; pieces can be moved by dragging and by clicking. A test runs the move list with a variant that is not standard chess. Met on 29 December 2026.

**As built**
- **Moving pieces:** a dragged piece stays inside the board, and a slide takes 0.125 seconds. Leaving the window cancels an unfinished move.
- **The move list** is `MoveLine`, in `Net/Core`. The replay and the analysis board share their buttons and keys (`MoveExplorer`).
- **Settings,** in the main menu: the general, effects and music volumes, each set with a rook on a file of 8 cells. They are saved on the PC, for all accounts.
- **Sounds** are found by the name of their file, and every combination of a move can have its own, also for one piece only. The README lists the names. They are the author's own recordings.
- **Playing offline,** added at the end: the start and login screens open the main menu without the server, for the local game and the analysis board. With a saved login, the connection is still tried in the background.
- `MoveRecord` in `Chess.Core` got the square of the captured piece, to tell an en passant apart. The rules did not change.

**Known limitations after Phase 11**
- There is no music yet, so its volume changes nothing.
- The sounds for the end of a game, a promotion and castling are not recorded yet. The first is silent, and the other two moves use the sounds of a normal move or capture.
- The sounds are simple first versions.
- An old version of the game is covered by the "update the game" message when a saved login reaches the server, also during an offline game.

### Phase 12: Community
**Goal:** players can see each other's rating and matches.

Server and client. New messages need a new protocol version, so players need a new zip.

**Steps**
1. **Leaderboard:** the 10 players with the highest Elo and your own place. Only players with at least one finished match are in it.
2. **My games:** a list of your finished matches, opened in the replay of Phase 11. Their moves are saved since Phase 8.
3. **Live matches in the main menu:** the 5 with the highest average Elo, refreshed every few seconds. If there are fewer, the rest of the space stays empty. With none, it says "No matches are being played right now".
4. **Watching a match:** open to any logged-in player who is not searching or playing. The players see an icon with the number of viewers, but not their names.

Step 4 changes the code that runs live matches, so it gets a separate review before it is committed.

**Decided on the way**
- **Leaderboard:** on the left of the main menu, always visible. Players with the same Elo share a place. It is loaded when the menu opens and when the connection returns.
- **Times:** each match is saved with the time left after every move and at the end, and the replay shows them. Matches saved before have none, and their replay shows no clocks: made-up times could not be told from real ones.
- **My games:** a board in the main menu, next to the analysis board, with the final position of your last game, or the start position if there is none. It opens the list of your last 50 matches. The replay starts at the first position.
- **Your last game is kept on the PC,** to show and replay it offline. The server's data replaces it after connecting, and logging out deletes it.
- **Live matches** go above the two boards. Each row has the players, their Elo and the move number, but no clocks: the list is refreshed every 5 seconds, so they would always be wrong. Without a connection the rows are hidden, because the matches may be over.
- **Watching:** a viewer sees the board, names, Elo, clocks, moves and disconnections, but not draw offers. At the end, they see the result and both Elo changes. A match has at most 50 viewers, and their number is told at most once per second. You cannot watch while searching or playing.
- **The viewer's screen:** opened by clicking a live match, from White's side. The viewer can go back through the moves while the match goes on, and "Back to live" returns to the newest one. Other moves can be tried only after the end. After a lost connection, it goes on watching by itself. An eye with the number of viewers is under the buttons, for the players too, and is hidden while nobody watches.

**Rules**
- Emails are never sent to other players: only usernames and Elo.
- A viewer can only watch. The server refuses moves, resignations and draw offers from them.
- A slow or disconnected viewer must not delay the match or its clocks.

**Accepted limitation:** a viewer could tell a player what to play. That is fine among friends; a public game would need to show the match with a delay.

**DoD:** two players play while a third watches live from the main menu; the players see the number of viewers change; the result updates the leaderboard, and the match can be replayed from My games. Met on 1 January 2027, on one PC. The checklist is in [`docs/manual-tests/phase-12.md`](manual-tests/phase-12.md).

**As built** (details in `docs/protocol.md`)
- Version 0.12.0, with protocol version 6. Older versions of the game are told to update.
- The database got four columns in `Matches` for the times. They are empty for older matches.
- A message to a viewer is only queued, like the ones to players. A viewer whose queue is full is disconnected, so the match never waits for them.
- The logic of watching is `WatchedGame`, in `Net/Core`, and uses the same move list as the replay.

**Stress test** (`tools/Chess.Bots`, server, bots and viewers on the same PC, debug build, 10 minutes, passed)

| | 50+ matches at once, 100 viewers |
|---|---|
| Matches saved | 502 |
| Matches opened by viewers, and watched to the end | 1499, 939 |
| Times a viewer lost the connection | 380 |
| 99% of moves confirmed within | 24 ms |
| Slowest move | 90 ms |
| 99% of the waits for the shared lock | 5.0 ms |
| Longest wait for the shared lock | 70 ms |

- Every result and every move that the viewers saw was the same as in the saved match.
- In Phase 9, without viewers, 99% of the moves were confirmed within 16 ms. How much of the difference comes from the viewers was not measured. It is far below the limit of 100 ms.
- The first run failed because of the test itself. It did not expect a viewer to find their place taken in a full match, and it took the positions that viewers keep in memory for a leak. It now checks the memory after everybody has left: it was 9 MB before the bots and 23 MB after them, and it was about the same after 227 matches as after 502.

**Known limitations after Phase 12**
- Watching was not tested through the tunnel or with friends yet, because Cloudflare did not publish the addresses of new tunnels on 29 December 2026.
- On 4:3 screens, the My games board covers a small part of the buttons in the center.
- A long notice in the main menu can touch the fifth live match.
- A viewer who loses the connection to a full match (50 viewers) can find their place taken, and then cannot return to it.
- The list of My games stops at the last 50 matches. Older ones stay in the database.
- A restart of the server ends the watching too, because the match is abandoned.

### Later ideas (not planned)
- Rematch button.
- Smarter matchmaking (Elo range widening over time), proper rating deviation.
- Chat, which needs moderation.
- Cheat and abuse controls (bans).
- **Port to your own game:** replace `Chess.Core` rules with your custom pieces. Server and client architecture stays. See section 8.

---

## 4. Protocol (first draft)

**Client → Server:** `auth`, `ping`, `queue_join`, `queue_leave`, `move`, `resign`, `draw_offer`, `draw_accept`, `draw_decline`, `request_state`

**Server → Client:** `auth_ok`, `auth_failed`, `pong`, `queue_status`, `match_found`, `match_abandoned`, `match_state`, `move_applied`, `move_rejected`, `clock_sync`, `draw_offered`, `draw_declined`, `opponent_disconnected`, `opponent_reconnected`, `game_over`, `error`

Every message is versioned through a protocol version number sent on connect. Full payload definitions will be written in `Chess.Protocol` in Phase 3 and documented in `docs/`.

---

## 5. Server data model (first draft)

- **Users:** Id, Username (unique, case-insensitive), UsernameNormalized (lowercase copy with the unique index), Email (unique, normalized), Elo, CreatedAt
- **LoginRequests:** Id, Email, CodeHash, CreatedAt, ExpiresAt, Attempts, Consumed
- **Sessions:** Id, UserId, TokenHash, CreatedAt, ExpiresAt, Revoked
- **Matches:** see Phase 8
- **OpenMatches:** Id, WhiteId, BlackId, StartedAt, WhiteTold, BlackTold (Phase 9)

---

## 6. Clock details

- Starts when the match starts. White's clock runs first.
- **First-move grace period:** each player gets 10 extra seconds on their own first move only. Their clock does not go down during those 10 seconds, so it never exceeds the 5:00 maximum (remaining = 5:00 minus any time beyond the first 10 s). Once they move, the clock behaves normally. White's grace starts when the match starts, black's when white has moved. The grace is a fixed rule applied by the server, never by the client.
- **Grace feedback (visible to both players):** while a player's grace is active, their clock stays frozen at 5:00 and a separate grace indicator counts down from 10 to 0 next to it (for example a "+0:10" badge or a thin shrinking bar, in a distinct color). When it reaches 0, the badge disappears and the main clock starts going down. Once that player has moved, the indicator is gone for the rest of the game. The opponent sees the same indicator on the other player's clock, so both know who is in grace.
- **How it is synchronized:** clock messages (`match_state`, `move_applied`, `clock_sync`) carry, per player, the remaining main time plus `graceMsLeft` (0 when there is no grace). The client counts the grace down locally and corrects it with every server message, like the main clocks. After a reconnect, `match_state` restores the indicator at the correct value. (Phase 6: no periodic `clock_sync` is sent; see `docs/protocol.md`.)
- Time is measured on the server only. The server sends authoritative remaining times with every move, and the client interpolates locally between messages.
- Network latency is not compensated at first (simple). It can be added later by deducting an estimated latency from the mover's time.
- Flag fall: when the active player's time reaches 0, the server ends the game. Loss, unless the opponent has insufficient material, which is a draw.

---

## 7. Disconnection rules (state machine)

Per player: `Connected` or `Disconnected`.

| Situation | Behavior |
|---|---|
| One player disconnects | Their chess clock keeps running if it is their turn. A **60-second disconnect timer** starts. If they do not return within it, the other player **wins**, unless that player has insufficient material, which is a draw (the same rule as a timeout). If they return, the timer stops. |
| Chess clock reaches 0 first | Normal timeout rule applies. |
| Second player also disconnects (the first is still offline) | **Both chess clocks stop.** A **30-second both-offline timer** starts. If neither returns, the match is a **draw**. |
| One player returns during the both-offline timer | Clocks resume. The still-offline player's 60-second timer **continues from its remaining time** (it does not restart). |
| Both players disconnect at the same time | Same as the second-player case: 30-second timer, then a draw. |
| Player reconnects | After authentication, the server sends `match_state` and the client enters the `Game` scene directly. |

Implementation tip: model each timer with a deadline and a "paused remaining time" value, driven by an injectable clock so every case can be unit-tested without real waiting.

---

## 8. Preparing for the future custom game

Keep these separations from day one:

- Piece movement rules live in `Chess.Core` behind a small abstraction, so new pieces can be added without touching networking, UI or the server.
- The server knows `GameState` only through an interface (apply move, legal moves, status, serialize), not through chess-specific details.
- Board size and starting layout are data, not constants.
- Protocol messages use generic terms (squares, moves, pieces by id) rather than assuming chess types.

---

## 9. Review decisions (all confirmed)

1. Draws by the both-disconnected rule are rated: Elo is updated like a normal draw.
2. Repetition and 50-move draws apply **automatically**.
3. Clock starts immediately with white to move, with a 10-second grace period on each player's first move only, shown to both players with a visible countdown indicator (section 6).
4. One active connection per account: a new login replaces the older one.
5. A server restart (error or maintenance) abandons active matches without Elo changes.
6. Unity version: 6000.4.1f1.
