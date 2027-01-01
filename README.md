# Unity Online Chess

A server-authoritative online chess game for Windows, built with Unity and a custom ASP.NET Core server.

Players log in, see their username and Elo on a main screen, and search for a game. When two players are searching, the server creates a match with 5 minutes per player and assigns colors at random. When the game ends, the server updates both Elo ratings and the players return to the main screen.

This is a learning project. The architecture is meant to be reusable later for a custom chess-like game with different pieces.

The plan was to leave art out and spend all the effort on the server, the rules and the network code. That changed in the last phase: once the game worked and friends were about to play it, a clear and consistent look made it more inviting, easier to read during a match and better to show as a finished project. The visuals came last on purpose, so they never held back the rest. They are described in [Look](#look).

The full plan, with decisions, protocol draft and per-phase definitions of done, is in [`docs/UnityOnlineChess_Roadmap.md`](docs/UnityOnlineChess_Roadmap.md).

## Status

| Phase | Description | Status |
|---|---|---|
| 0 | Setup and tooling | Done |
| 1 | `Chess.Core` rules library | Done |
| 2 | Unity offline prototype (hot-seat) | Done |
| 3 | Server skeleton and protocol | Done |
| 4 | Accounts and login | Done |
| 5 | Main scene and matchmaking | Done |
| 6 | Authoritative match | Done |
| 7 | Disconnection and reconnection | Done |
| 8 | Elo and persistence | Done |
| 9 | Hardening and testing | Done |
| 10 | Deployment and distribution | Done |
| 11 | Board and analysis: drag and drop, replay, analysis board, sounds | Done |
| 12 | Community: leaderboard, saved games, watching live matches | Done |

## Tech stack

- **Client:** Unity 6000.4.1f1 (2D), Mono scripting backend, .NET Standard 2.1 API level, Windows standalone.
- **Server:** ASP.NET Core on .NET 11, WebSockets with JSON messages, HTTP endpoints for login.
- **Shared code:** `Chess.Core` (rules) and `Chess.Protocol` (message definitions), both `netstandard2.1` with C# 9 so Unity can load them.
- **Tests:** xUnit.
- **Database:** SQLite through EF Core.

## Repository layout

```
.
├─ src/
│  ├─ Chess.Core/        Chess rules library (netstandard2.1)
│  ├─ Chess.Protocol/    Message definitions shared by client and server (netstandard2.1)
│  └─ Chess.Server/      ASP.NET Core server (net11.0)
├─ tests/
│  ├─ Chess.Core.Tests/
│  └─ Chess.Server.Tests/
├─ tools/
│  └─ Chess.Bots/        Bots that play many matches at once, to stress-test the server
├─ client/               Unity project
│  └─ Assets/
│     ├─ Plugins/        Receives Chess.Core.dll and Chess.Protocol.dll (generated, not committed)
│     └─ Scripts/
├─ build/
│  └─ CopyToUnity.targets   Post-build step that copies the DLLs into the Unity project
├─ docs/                 Roadmap and protocol notes
└─ UnityOnlineChess.sln
```

### How the Unity client gets the shared code

Unity only compiles scripts that are inside `client/Assets`, while the rules and protocol code live in `src/` so the server can use them too. After every build, `build/CopyToUnity.targets` copies `Chess.Core.dll`, `Chess.Protocol.dll` and their `.pdb` debug files into `client/Assets/Plugins/`. The server references the projects directly. Both sides run the same rules code.

The DLLs and PDBs in `Plugins/` are build output and are ignored by Git. The `.meta` files next to them are committed.

## Getting started

### Prerequisites

- Windows
- [.NET SDK 11](https://dotnet.microsoft.com/download) (`dotnet --version` should print 11.x)
- Unity Hub with Unity **6000.4.1f1** and the *Windows Build Support (Mono)* module
- Git, and Visual Studio or Rider

### Build

From the repository root:

```powershell
dotnet build
```

**Run this before opening the Unity project for the first time**, and again after any change in `src/Chess.Core` or `src/Chess.Protocol`. Without it, Unity cannot find the `Chess.Core` and `Chess.Protocol` assemblies and the scripts will not compile.

### Run the server

```powershell
dotnet run --project src/Chess.Server
```

It listens on `http://localhost:5260`, with the WebSocket endpoint at `/ws`. Stop it with Ctrl+C. To see every received message in the log, add `-- --Logging:LogLevel:Chess.Server=Debug`. Every line about a match has its id, also the ones about its players' connections, so searching the log for the id shows the whole match.

### Database

The server keeps its data in SQLite, by default in `src/Chess.Server/App_Data/chess.db`, which Git ignores. The `Database:Path` setting changes the location; a relative path starts at the server's content root, which is the project folder under `dotnet run`. The server logs the full path when it starts, and creates or updates the schema by applying the EF Core migrations.

When it starts, and then every hour, the server deletes old login codes, sessions that no longer work, and cut-off matches older than 30 days.

To reset the database, stop the server and delete the `App_Data` folder.

After changing an entity or `ChessDbContext`, add a migration, review it and commit it:

```powershell
dotnet tool restore
dotnet ef migrations add <Name> --project src/Chess.Server --output-dir Data/Migrations
```

If the server is killed while applying a migration, the next start can wait forever for a lock that was left behind. With the server stopped, delete the database (in development), or delete the `__EFMigrationsLock` table with a SQLite tool to keep the data.

### Login

The login endpoints are described in [`docs/protocol.md`](docs/protocol.md). In development no email is sent: the server prints it, with the code, in its console. Outside development it refuses to start like this, because anyone who sees the log could use the codes. Lifetimes and rate limits are in the `Auth` section of `appsettings.json`. Restarting the server clears the rate limits.

### Real emails

`dotnet run --project src/Chess.Server -- --Email:Sender=Gmail` emails the codes through a Gmail account. Use an account made only for the game. It needs 2-Step Verification and an app password (`https://myaccount.google.com/apppasswords`).

Store both values once as environment variables of your Windows user: press the Windows key, search for "environment variables", open **Edit environment variables for your account** and add these with **New...** in the upper list:

| Name | Value |
|---|---|
| `Email__Address` | the Gmail address |
| `Email__Password` | the 16-letter app password, with or without spaces |

Only windows opened afterwards see them, so start the server from a new PowerShell window. They are never written to a file of the repository. The password can be cancelled at any time on the same Google page.

If an email cannot be sent, the player is told and the server log says why. "Authentication Required" means that Gmail did not accept the address or the app password. The server sends at most 100 codes in 24 hours (`Auth:MaxCodeRequestsPerDay`); restarting it clears the count.

The hidden headers of each email ("Show original" in Gmail) show the name of the server's PC and its public IP address. Only let people you trust use a server that runs at home.

### Open the client

1. In Unity Hub, add the `client/` folder and open it with Unity 6000.4.1f1.
2. Check **Edit > Project Settings > Player > Windows tab > Other Settings > Configuration**: Scripting Backend is **Mono** and Api Compatibility Level is **.NET Standard 2.1**.

### First-time Unity setup

1. Import the TextMeshPro resources: **Window > TextMeshPro > Import TMP Essential Resources**.
2. Create the scenes: **Chess > Create Phase 2 Scenes**. It also adds them to the build settings.
3. Open the `Boot` scene and press Play.

To start from a specific position while testing, set **Start Fen** on the `GameScreen` object in the `Game` scene. Clear it before committing the scene.

The game starts on the login screen. **Play offline** opens the main menu without the server, for a local game, the analysis board and, with a saved login, your last match. To play online, the server must be running. Enter an email address and then the code that the server prints in its console; a new address also asks for a username. The game connects after the login, and the bottom of the Main screen shows the connection state and latency, with a button to reconnect. The local game and the analysis board are reached from the Main screen, also without a connection. The login is saved, so the next start logs in by itself until the session ends, 30 days after the login. **Log out** removes the saved login and tells the server once; if the server cannot be reached, the session stays valid there until it expires. If another login to the account replaces this one, the game returns to the login screen but keeps its saved login, so restarting it takes the account back.

The saved login is an unencrypted file in `%USERPROFILE%\AppData\LocalLow\Themed\Unity Online Chess\`: `saved-login-editor.json` for the Unity editor and `saved-login.json` for builds, which all share it. Anyone who has the file can use the login, so never share or commit it. Delete it, with the game closed, to start without a saved login. Automatic login happens only when the game starts from the `Boot` scene.

The player's last finished match is kept in the same folder, in `last-game-editor.json` or `last-game.json`, so that the main menu can show and replay it without a connection. It belongs to the saved login, and logging out deletes it.

To play an online match, log in as two different users (for example, one in the editor and one in a build) and press **Find match** on both. The server decides every move, the clocks and the result. For quick tests, the server can start matches from a chosen position or with less time: see [`docs/protocol.md`](docs/protocol.md).

If a connection is lost during a match, the game keeps the board and reconnects by itself: the player has 60 seconds to return, and a restarted game goes straight back into its match. If the server itself restarts, the match is cancelled with no Elo change, and both players are told when they next connect. The rules are in [`docs/protocol.md`](docs/protocol.md), "Disconnection" and "Server restart".

To make a Windows build, choose `client/Builds/` as the output folder, which Git ignores. A build can modify files under `client/Assets` and `client/ProjectSettings`, so check the differences before committing them.

To play from another machine on the same network, start the server with `dotnet run --project src/Chess.Server -- --urls=http://0.0.0.0:5260`, and give the build the address `<server's IPv4 address>:5260`, as described below. The Phase 7 checklist, [`docs/manual-tests/phase-7.md`](docs/manual-tests/phase-7.md), has the full steps.

### Play over the internet

A free Cloudflare Quick Tunnel gives the server on your PC a temporary public `https` address. It needs `cloudflared` (`winget install --id Cloudflare.cloudflared --exact`) and the two email variables from "Real emails". Use two PowerShell windows, opened from the Start menu, and leave both open while people play.

1. In the repository folder, start the server. The `public` profile sends real emails and runs outside development, so visitors never see internal error details:

   ```powershell
   dotnet run --project src/Chess.Server --launch-profile public
   ```

2. In the second window, start the tunnel:

   ```powershell
   cloudflared tunnel --url http://localhost:5260
   ```

3. Copy the address it prints, `https://<some-words>.trycloudflare.com`. In a third window, make the zip for the players; it asks for the address:

   ```powershell
   .\tools\release\New-Release.ps1
   ```

   It takes the build in `client/Builds/UnityOnlineChess`, adds a `server.txt` with the address and the instructions in `tools/release/README.txt`, and writes `client/Builds/UnityOnlineChess-<version>.zip`. Players who already have the game only change their `server.txt` (next section).

The address changes every time the tunnel starts, so players then need the new one and must log in again. Restarting only the server keeps it. Anyone who has the address can reach the server, and Cloudflare does not guarantee that the tunnel stays up. Ctrl+C in the tunnel's window closes it. The full test is in [`docs/manual-tests/phase-10.md`](docs/manual-tests/phase-10.md).

### Server address of the client

A build looks for the server in this order:

1. The command line: `& ".\Unity Online Chess.exe" -server <address>` in PowerShell, from the build's folder.
2. The file `server.txt` in the same folder as the `.exe`. A build does not create it. It holds only the address, on one line.
3. `localhost:5260`.

The Unity editor ignores the file. An address is written in one of two ways:

- `https://chess.example.com`, with a port if it is not 443: encrypted (`https` and `wss`), for a server behind a tunnel or proxy.
- `192.168.1.20:5260` or `192.168.1.20`: not encrypted, for this PC and the local network. The default port is 5260.

If the address is not valid, the login screen says so and nobody can log in until it is corrected and the game restarted. A saved login is kept per server address.

The version shown in the corner of the login and main screens is **Edit > Project Settings > Player > Version**.

### Look

- **Colors:** all in `client/Assets/Scripts/UI/Theme.cs`. The scene cameras hold their own copy of the background color.
- **Piece images:** `client/Assets/Resources/Sprites/Pieces/`, one PNG per piece and color, named `white-<id>.png` or `black-<id>.png` with the `PieceType` id (`white-pawn.png`). To change one, replace the file and keep its name; any square size works. `PieceImageImport` sets Unity's import settings.
- **A piece without an image** is shown as a disc with its letter, so a new piece type can be played before it is drawn. All the standard pieces have one, which `PieceImageTests` checks.
- **Drawing script:** the images were made for this project, with no outside art. This draws all 12 again and overwrites them:

  ```powershell
  .\tools\art\Draw-Pieces.ps1
  ```

- **Icon:** `client/Assets/Icon/GameIcon.png`, drawn by `tools/art/Draw-Icon.ps1` and chosen in **Edit > Project Settings > Player > Default Icon**. The choice is saved in `ProjectSettings.asset`, so commit it before a build.
- **Viewers icon:** `client/Assets/Resources/Sprites/Icons/eye.png`, drawn in white by `tools/art/Draw-Eye.ps1`. `ViewerCount` gives it its color.
- **Player bars:** above and below the board (`PlayerBar`), with the pieces each player has more of and the lead in points. `MaterialBalance` compares what is on the board, so a promoted pawn counts as its new piece. A new piece type needs its points there.
- **Font:** Oxanium, by the Oxanium Project Authors, under the SIL Open Font License. It is in `client/Assets/Resources/Fonts/` with its license, which also goes in the zip for the players. `GameFont` chooses it for every text.
- **Buttons:** long hexagons, all made by `UiFactory.CreateButton`.
- **Hive:** drawn by code (`HiveBackground`): behind the menus, and darker behind the board. The promotion cells (`PromotionPicker`) are too.

### Sounds

All sounds are in `client/Assets/Resources/Sounds/`, as `.wav`, `.ogg` or `.mp3`, and are found by the name of the file. To change one, delete the old file and add the new one with the same name. A sound without a file is silent.

[docs/sounds.md](docs/sounds.md) says where they come from. This repository is public, so only add files that can be shared on their own.

| Folder | Sounds |
|---|---|
| `Pieces/Default/` | the moves of every piece, see below |
| `Pieces/<id>/` | optional: the sounds of one piece, with its `PieceType` id (`knight`) |
| `Game/` | `match-found`, `game-end`, `low-time` |
| `Menu/` | `button-press`, `button-hover`, `search-start` |

- **Moves:** the name is an action (`move`, `capture`, `castle`, `long-castle` or `en-passant`), then `-promotion` and then `-check` or `-checkmate`, if they apply: `capture-promotion-check`.
- **Missing combinations** are built from their parts, played together: `capture` and `check`. So `move`, `capture`, `check` and `checkmate` are enough for every move. `long-castle` falls back to `castle`, `castle` to `move`, and `en-passant` to `capture`.
- **A piece with its own sound** for one of the parts uses it instead of a default sound for the whole combination.
- **Several versions:** with `move-1`, `move-2` and so on, one is chosen at random each time.
- **Code:** `MoveSounds` chooses the sounds and `GameSounds` plays them. The volumes are in **Settings**, in the main menu.

### Tests

```powershell
dotnet test
```

`Chess.Core.Tests` contains the perft suite and the rule tests. The perft cases walk several million positions each at the greatest depths, so they take most of the run time. For a faster run while working on other things:

```powershell
dotnet test --filter "FullyQualifiedName!~PerftTests"
```

`Chess.Server.Tests` contains the protocol tests (encoding and decoding messages), the connection tests, which start the server on a free local port, and tests of the client networking code in `client/Assets/Scripts/Net/Core/`, which does not use Unity APIs. It also runs a few bot matches for some seconds. The message format is described in [`docs/protocol.md`](docs/protocol.md).

### Stress test

```powershell
dotnet run --project tools/Chess.Bots -- --matches 50 --viewers 100 --minutes 10
```

Bots play random moves in many matches at once. They sometimes resign, offer a draw, or leave and come back. Others only watch: they choose matches from the live list, change to another one, and sometimes lose the connection. The program starts a server of its own on a free port, with a temporary database that it deletes at the end, so it does not touch your accounts. Close Unity and other heavy programs first, because it also measures speed.

It prints a line now and then, and `PASS` or `FAIL` with the reasons at the end. It passes if the server logged no errors, no bot got an unexpected message, every match was saved once with the right Elo, both players were told each result, the viewers saw the same moves and result as were saved, nothing was left behind (matches, viewers, connections, queued players, open matches), the memory was given back after everybody left, memory stopped growing (only judged with `--viewers 0` and 10 minutes or more, because viewers keep the positions of long matches), 99% of the moves were confirmed within 100 ms and none took over a second. About 15 ms of each move is the bots' own waiting between checks for new messages.

The server reports how long the lock that all matches share is waited for and held, as the .NET metrics `chess.matchmaker.lock.wait` and `chess.matchmaker.lock.hold` of the meter `Chess.Server`.

## Chess.Core

The rules library has no Unity, networking or ASP.NET dependencies. `GameState` is the entry point.

```csharp
var game = GameState.NewGame();                    // or GameState.FromFen(fen)

var targets = game.LegalMovesFrom(Square.Parse("e2"));
bool applied = game.TryApply(new Move(Square.Parse("e2"), Square.Parse("e4")));

GameStatus status = game.Status;                   // Ongoing, Checkmate, Stalemate or a draw
PlayerColor? winner = game.Winner;
string fen = game.ToFen();
string lastMove = game.History[game.History.Count - 1].San;
```

| Member | Use |
|---|---|
| `LegalMoves()`, `LegalMovesFrom(square)` | Legal moves; empty once the game is over |
| `TryApply(move)` | Applies a legal move; returns `false` and changes nothing otherwise |
| `IsPromotion(from, to)` | Tells the UI to show the promotion picker |
| `IsCheck`, `CheckedSquare` | Check highlight |
| `Status`, `IsOver`, `Winner` | Results decided by the rules |
| `History` | Applied moves with SAN, captured piece and resulting FEN |
| `CanPossiblyCheckmate(color)` | Timeout rule: a flag fall is a draw if the opponent cannot mate |

### Rule behavior

- A promotion without a chosen piece becomes a queen.
- Threefold repetition and the 50-move rule end the game automatically. A checkmate on the same move takes priority.
- For repetition, an en passant square only counts when the capture is actually legal.
- A game loaded from FEN has no earlier positions, so repetition counting starts there.
- Insufficient material is judged from the pieces on the board. Blocked positions where mate is also impossible (for example, locked pawn chains) are not detected.
- Resignation, timeout and draw agreement are not part of `GameState`. The server's match handles them (Phase 6).

### Adding pieces or variants

- A piece is a `PieceType`: an id, a letter and a list of `IMovementRule` objects (`LeaperRule`, `SliderRule`, `PawnRule`, `CastlingRule`, or your own).
- A `Variant` holds the board size, starting FEN, pieces, promotion choices, castling definitions, draw limits and `IMaterialRule`.
- Each rule returns `MoveCandidate` objects that describe the move's effects (capture square, second piece moved, en passant target), so applying a move has no per-piece special cases.
- Limits: rectangular boards up to 26 files, up to 32 castling definitions, and a movement model of one moving piece, at most one capture and at most one companion piece. Rules that need more (drops, multiple captures, extra per-piece state) require engine changes. `StandardMaterialRule` only suits standard pieces, so a custom variant should provide its own.

## Contributing notes

- Work phase by phase. A phase starts only after the previous definition of done is met.
- The client only sends intentions (move, resign, offer draw). The server validates everything and owns the clocks, results and Elo.
- `BoardView` in Unity never contains chess rules. It asks `Chess.Core` and displays the result.

- Developed with help from Claude (Anthropic).