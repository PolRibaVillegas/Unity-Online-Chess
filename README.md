# Unity Online Chess

A server-authoritative online chess game for Windows, built with Unity and a custom ASP.NET Core server.

Players log in, see their username and Elo on a main screen, and search for a game. When two players are searching, the server creates a match with 5 minutes per player and assigns colors at random. When the game ends, the server updates both Elo ratings and the players return to the main screen.

This is a learning project. The architecture is meant to be reusable later for a custom chess-like game with different pieces. Art is out of scope (colored squares and placeholder pieces).

The full plan, with decisions, protocol draft and per-phase definitions of done, is in [`docs/UnityOnlineChess_Roadmap.md`](docs/UnityOnlineChess_Roadmap.md).

## Status

| Phase | Description | Status |
|---|---|---|
| 0 | Setup and tooling | Done |
| 1 | `Chess.Core` rules library | Next |
| 2 | Unity offline prototype (hot-seat) | Pending |
| 3 | Server skeleton and protocol | Pending |
| 4 | Accounts and login | Pending |
| 5 | Main scene and matchmaking | Pending |
| 6 | Authoritative match | Pending |
| 7 | Disconnection and reconnection | Pending |
| 8 | Elo and persistence | Pending |
| 9 | Hardening and testing | Pending |
| 10 | Deployment and distribution | Pending |

## Tech stack

- **Client:** Unity 6000.4.1f1 (2D), Mono scripting backend, .NET Standard 2.1 API level, Windows standalone.
- **Server:** ASP.NET Core on .NET 11, WebSockets with JSON messages, HTTP endpoints for login.
- **Shared code:** `Chess.Core` (rules) and `Chess.Protocol` (message definitions), both `netstandard2.1` with C# 9 so Unity can load them.
- **Tests:** xUnit.
- **Database (planned):** SQLite through EF Core.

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
├─ client/               Unity project
│  └─ Assets/
│     ├─ Plugins/        Receives Chess.Core.dll and Chess.Protocol.dll (generated, not committed)
│     └─ Scripts/
├─ build/
│  └─ CopyToUnity.targets   Post-build step that copies the DLLs into the Unity project
├─ docs/                 Roadmap and, later, protocol notes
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

### Open the client

1. In Unity Hub, add the `client/` folder and open it with Unity 6000.4.1f1.
2. Check **Edit > Project Settings > Player > Windows tab > Other Settings > Configuration**: Scripting Backend is **Mono** and Api Compatibility Level is **.NET Standard 2.1**.

### Check that everything is connected (Phase 0 smoke test)

1. Create an empty GameObject in a scene and add the `CoreSmokeTest` component.
2. Press Play. The Console shows:
   - `Hello from Chess.Core`
   - `Chess.Protocol version: 1`

`CoreSmokeTest` and the placeholder classes `CoreInfo` and `ProtocolInfo` only exist to prove this flow. They are replaced in later phases.

### Tests

```powershell
dotnet test
```

The two test projects still contain the default template test. Real tests start in Phase 1.

## Contributing notes

- Work phase by phase. A phase starts only after the previous definition of done is met.
- The client only sends intentions (move, resign, offer draw). The server validates everything and owns the clocks, results and Elo.
- `BoardView` in Unity never contains chess rules. It asks `Chess.Core` and displays the result.
