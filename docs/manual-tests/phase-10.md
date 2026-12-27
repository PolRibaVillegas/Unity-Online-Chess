# Phase 10 manual tests: deployment and distribution

The definition of done for Phase 10: a friend on another network can install the build, register, receive the email code, play a rated game against you and see their Elo update.

Mark each test `[x]` when it behaves as expected.

## Part 1: setup

Start with Unity, the game, the server and the tunnel closed. Use PowerShell windows opened from the Start menu, in the repository folder.

1. First window, the server. Wait for `Now listening on: http://localhost:5260`:
   ```powershell
   dotnet run --project src/Chess.Server --launch-profile public
   ```
2. Second window, the tunnel. Copy the `https://<some-words>.trycloudflare.com` address it prints:
   ```powershell
   cloudflared tunnel --url http://localhost:5260
   ```
3. Third window, the zip. It asks for the address:
   ```powershell
   .\tools\release\New-Release.ps1
   ```
   Expected: no warning, and `Made ...\client\Builds\UnityOnlineChess-<version>.zip`.

Leave the first two windows open until the end, and keep the PC awake. If the tunnel is restarted, its address changes: send the new one, and your friend writes it in `server.txt`.

## Part 2: the zip on your PC

1. Extract the zip into a new folder outside the repository, for example on the desktop, and start the game from there.
2. Log in with your own account. Expected: the login screen shows the version, the email arrives and the main screen shows your Elo.

- [ ] The zip on your PC

## Part 3: with a friend on another network

Send the zip through a private link. Your friend follows its `README.txt` without other help: note anything that was not clear.

1. Your friend extracts the zip and starts the game.
   - [ ] The game starts
2. Your friend enters an email address, then the code and a username.
   - [ ] The email arrives and the account is created, with 1200 Elo
3. Both press "Find match" and play a game to the end.
   - [ ] The moves and the clocks work on both sides
4. Both look at the result and go back to the main screen.
   - [ ] Both see the result and their own Elo change, and the main screen shows the new Elo
5. Your friend closes the game during a second match and opens it again within 60 seconds.
   - [ ] Your friend is back in the same match

## Reset

Press Ctrl+C in the windows of the tunnel and the server. The accounts and games stay in the database.
