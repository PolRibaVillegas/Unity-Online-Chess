# Phase 10 manual tests: deployment and distribution

The definition of done for Phase 10: a friend on another network can install the build, register, receive the email code, play a rated game against you and see their Elo update.

Mark each test `[x]` when it behaves as expected.

## Part 1: setup for parts 3 and 4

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

## Part 2: the look, in Unity

The build for the zip must be made after this part. A normal server is enough: `dotnet run --project src/Chess.Server`.

1. Open the `Boot` scene and press Play. Log out if needed.
   - [ ] The login and main screens show the hive, honey buttons and readable text
2. Press "Play local game".
   - [ ] A darker hive fills the screen behind the board, also after changing the size of the window, and the pieces can be clicked
   - [ ] Every piece shows its image, with no disc or letter, and is sharp
   - [ ] The selected piece, possible moves, captures, the last move and a check are easy to see
   - [ ] The clock that is running is honey and the other one is brown
3. Stop, open the `Game` scene, set **Start Fen** on the `GameScreen` object to `8/P6k/8/8/8/8/p6K/8 w - - 0 1` and press Play. Move the white pawn to a8, then the black one to a1.
   - [ ] Both colors get four hexagons with their own pieces, and Cancel in the middle
   - [ ] Cancel leaves the pawn where it was, and each choice gives the right piece
4. Clear **Start Fen** and do not save the scene.

## Part 3: the zip on your PC

1. Extract the zip into a new folder outside the repository, for example on the desktop, and start the game from there.
2. Log in with your own account. Expected: the login screen shows the version, the email arrives and the main screen shows your Elo.
3. Look at `Unity Online Chess.exe` in the Explorer, and at the taskbar while the game runs. Expected: the icon with the tower.

- [ ] The zip on your PC

## Part 4: with a friend on another network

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
