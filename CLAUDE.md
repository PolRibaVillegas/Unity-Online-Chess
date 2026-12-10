# Unity Online Chess

Online chess: Unity client, ASP.NET Core server over WebSockets, shared rules library.
One chat per phase. The phase's goal is in the first message; these rules apply to every phase.

## Read first
- `README.md`: status, layout, how to run.
- `docs/UnityOnlineChess_Roadmap.md`: the current phase, confirmed decisions, known limitations.
- `docs/protocol.md`: the message format. Keep it in step with the code.

## How to work with me
- Answer in clear steps, in plain language.
- Before each step, list the decisions I need to make, with your recommendation for each, and wait for my answer before writing code.
- Work in small steps. After each step, tell me what changed, how to test it and what result to expect, then wait.
- Only mark a phase as done in the README after I confirm its definition of done is met.

## Environment
- Windows, PowerShell. .NET SDK 11. Unity 6000.4.1f1.
- Ask before installing anything or adding a NuGet or Unity package. Give the version and verify it.
- If a step needs a database migration, give the command and what to check before committing.

## Testing
- Build and run the tests yourself before saying a step is done. Never report a result you did not see.
- `dotnet test tests/Chess.Server.Tests` (about 20 s).
- `dotnet test tests/Chess.Core.Tests` (about 2 min, run it when `src/Chess.Core` changes).
- Report the totals exactly as printed.
- A running server can lock files and make the build fail: ask me to stop it. Do not kill my processes without asking.
- Say clearly what you could not test, especially anything that needs the Unity editor or a Windows build.
- Manual test instructions must be exact: where to run each command, whether Unity, the builds and the server must be open or closed, when a second PowerShell window is needed, and how to reset between tests.
- Explain which folder or file it is before asking me to delete anything.

## Review
- For large or risky steps (concurrency, protocol changes, persistence, security), have a separate agent review before committing, and tell me what changed. Skip it for small steps, to save usage.

## Git
- Work on a branch named after the phase (for example `phase-7`), created from an up-to-date `main`.
- Never push or commit to `main`.
- Commit and push the phase branch after each step. Check `git status` first and never include files you did not mean to change.
- Never commit secrets, tokens, saved-login files or the local database.
- When a phase ends, give me the pull request title and description. I open and merge it.

## Unity
- I commit Unity-generated files such as `.meta`: tell me which ones and give me a commit message.
- Builds go in `client/Builds/`.
- A build can modify these four files, which are not committed. After Unity is closed, restore only these (never `git restore .`):
  ```powershell
  git restore client/Assets/Settings/UniversalRP.asset client/Assets/UniversalRenderPipelineGlobalSettings.asset client/ProjectSettings/ProjectSettings.asset client/ProjectSettings/UnityConnectSettings.asset
  ```
- After changing `src/Chess.Core` or `src/Chess.Protocol`, run `dotnet build` so Unity gets the new DLLs.

## Code
- Keep testable client logic in `client/Assets/Scripts/Net/Core` (no Unity APIs; `Chess.Server.Tests` compiles it too).
- Client files and shared projects must stay C# 9 compatible.
- The client only sends intentions. The server validates everything and owns clocks, results and Elo.
