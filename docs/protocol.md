# Protocol

Messages are JSON text. The definitions live in `src/Chess.Protocol`, and client and server both encode and decode them with `ProtocolCodec`.

## Envelope

```json
{ "type": "request_state", "id": "7", "payload": { "matchId": "3f2b..." } }
```

| Field | Rules |
|---|---|
| `type` | Required, non-empty string |
| `id` | Optional string. The client sets a unique one on each request, and the reply (including `error`) copies it. Messages the server sends on its own have none, and neither does an error about a message that could not be read |
| `payload` | Object. It is sent as `{}` when there is no data; a missing or `null` payload is accepted as empty |

## Messages

| Type | Direction | Payload |
|---|---|---|
| `ping` | Client to server | none |
| `pong` | Server to client | none |
| `error` | Server to client | `code` and `message` (strings, required), and `serverVersion` (integer) with `version_mismatch` |
| `auth` | Client to server | `token` (string) and `protocolVersion` (integer), both required |
| `auth_ok` | Server to client | `username` (string) and `elo` (integer) |
| `auth_failed` | Server to client | `reason`: `invalid_token` |
| `queue_join` | Client to server | none |
| `queue_leave` | Client to server | none |
| `queue_status` | Server to client | `searching` (boolean, required) |
| `match_found` | Server to client | `matchId`, `color` (`white` or `black`), `opponentName`, `opponentElo` and `timeControl` (`initialSeconds`, `incrementSeconds`, `firstMoveGraceSeconds`), all required, and `resumed` (boolean) |
| `match_abandoned` | Server to client | `matchId`, required, see [Server restart](#server-restart) |
| `opponent_disconnected` | Server to client | `matchId` and `msLeft` (integer), see [Disconnection](#disconnection) |
| `opponent_reconnected` | Server to client | `matchId` |
| `move` | Client to server | `matchId`, `from` and `to` (required), `promotion` (optional) |
| `request_state` | Client to server | `matchId`, required |
| `resign`, `draw_offer`, `draw_accept`, `draw_decline` | Client to server | `matchId`, required |
| `draw_offered` | Server to client | `matchId` and `by`: `white` or `black` |
| `draw_declined` | Server to client | `matchId` |
| `match_state` | Server to client | `matchId`, `startFen`, `moves`, `fen`, `status` (`ongoing`) and `clocks`, all required, plus `drawOfferBy` while an offer is pending and `disconnectMsLeft` while a player is offline |
| `move_applied` | Server to client | `matchId`, `ply`, `from`, `to`, `promotion` (only for a promotion), `fen` and `clocks` |
| `move_rejected` | Server to client | `matchId` and `reason`: `illegal_move` or `not_your_turn` |
| `game_over` | Server to client | `matchId`, `color` (the color the receiver played: `white` or `black`), `result`, `reason` and `clocks`, all required, see [Game](#game), plus `elo` when the match was rated, see [Rating](#rating), and `missed`: true for a result sent after a login, left out otherwise |
| `leaderboard_request` | Client to server | none |
| `leaderboard` | Server to client | `entries` (list, required) and `you`, see [Leaderboard](#leaderboard) |
| `live_matches_request` | Client to server | none |
| `live_matches` | Server to client | `matches` (list, required), see [Live matches](#live-matches) |
| `watch` | Client to server | `matchId` (string, required), see [Watching a match](#watching-a-match) |
| `unwatch` | Client to server | none |
| `watch_state` | Server to client | `white`, `black`, `initialSeconds`, `state`, `viewers` (all required) |
| `watch_move` | Server to client | the same as `move_applied` |
| `watch_status` | Server to client | `matchId`, `clocks` (required) and `disconnectMsLeft` |
| `watch_over` | Server to client | `matchId`, `result`, `reason`, `clocks` (required) and `elo` |
| `viewers` | Server to client | `matchId`, `count` (both required) |
| `my_games_request` | Client to server | none |
| `my_games` | Server to client | `games` (list, required), see [My games](#my-games) |
| `saved_match_request` | Client to server | `matchId` (string, required) |
| `saved_match` | Server to client | `summary`, `startFen`, `moves` (required) and `times`, see [My games](#my-games) |

Error codes: `invalid_message`, `unknown_type`, `invalid_payload`, `not_authenticated`, `already_authenticated`, `version_mismatch`, `already_in_match`, `already_searching`, `no_match`, `too_many_viewers`, `draw_offer_not_allowed`, `no_draw_offer`, `unavailable`.

## Matchmaking

Both queue messages need an authenticated connection, and both are answered with `queue_status`, which copies the request's `id`. The one exception is `queue_join` from a player in a match, described below.

- `queue_join` puts the player at the end of the queue, which is first come, first served. `searching` is `true`. A player who is already queued keeps their place and gets the same reply.
- At least 10 seconds pass between the starts of two matches of one account (`Matchmaking:TimeBetweenMatches` in `appsettings.json`). A player who joins sooner is `searching` like any other and keeps their place, but is not paired until then. Players behind them can be paired first.
- `queue_leave` takes the player out of the queue. `searching` is `false`, also for a player who was not queued.
- A player is queued once, through one connection. A new connection always starts outside the queue.
- The server removes a player from the queue, with no message, as soon as their connection starts closing (disconnect, replaced login, logout, shutdown) or ends for any other reason, such as 15 seconds without a message. The client must join again after reconnecting.
- A connection that is silent but not yet dropped can stay queued for up to 15 seconds.

### Pairing and the match

A match is only held in the server's memory while it is played; the database only remembers that it is open, see [Server restart](#server-restart). When it ends with a result it is rated and saved, see [Rating](#rating).

- When a second player joins, the server takes the two oldest players in the queue who may play already and creates a match. It does the same when a waiting player's 10 seconds end. The joiner's `queue_status` reply is sent first, then both players get `match_found`. It has no `id` and it ends the search: the client does not need to send `queue_leave`.
- The server picks the colors at random. `matchId` is a random 32-character string. `opponentName` is the name the opponent had when they logged in, and `opponentElo` their Elo when the match started. `timeControl` is 300 seconds with no increment and 10 seconds of first-move grace. The clocks start at this moment. After `match_found`, both players get `match_state`, with no `id`.
- A player in a match cannot join the queue, also while they are offline and after they return: `queue_join` gets an `error` with `already_in_match`. `queue_leave` still gets `queue_status` with `searching` false, and the match goes on. A `queue_status` with `searching` false that arrives after `match_found` does not end the match.
- No message leaves a match. To give up, a player sends `resign` (see [Game](#game)). Losing the connection does not end the match: see [Disconnection](#disconnection).
- `match_found` has `resumed` false at pairing, and true when it gives back a match in progress.
- A player whose connection broke but is not yet dropped can still be paired. Their opponent then gets `opponent_disconnected` within about 15 seconds.
- `match_ended`, sent before protocol version 3, no longer exists.

### Disconnection

A match belongs to the two accounts, not to their connections.

- When a player's connection starts closing (closed, broken, silent for 15 seconds, a message that closes it, logout), that player is offline. A **disconnect timer** of 60 seconds starts, and the opponent gets `opponent_disconnected` with `msLeft` 60000, in whole milliseconds. The client counts it down itself.
- The 60 seconds start when the server notices the disconnection. For a cable that is pulled, that is up to 15 seconds later (see [Heartbeat](#heartbeat)).
- The match goes on meanwhile: the clocks run as usual, and the player who stayed can move, resign and offer a draw. An offer stays pending for the offline player.
- If the offline player logs in again before the timer runs out, the timer stops. Right after their `auth_ok`, before the reply to any later message, they get `match_found` with `resumed` true and `match_state`, then `opponent_disconnected` if the opponent is offline. The opponent gets `opponent_reconnected`. Each new disconnection starts a new timer of 60 seconds.
- If the timer runs out, the opponent wins and gets `game_over` with `abandonment`. As with a timeout, if the opponent cannot possibly checkmate, it is a draw with `abandonment_insufficient_material`. If a clock had run out before that, the game ends on time instead. When the server notices late, it judges what happened first.
- If a player's own send fails, the opponent can get `opponent_disconnected` just before the `move_applied` of that player's last move.
- `match_state` has `disconnectMsLeft` while a player is offline: `white` and `black`, each present only for an offline player, with the time they have left to return. A returning player's own timer is not in the `match_state` they get.
- **Both players offline** (the second one leaves while the first is still away, or both leave at once): both clocks stop, with any grace, and so do both disconnect timers. A **30-second** timer starts; if neither player returns, the game is a draw with `both_disconnected`. Nothing else can end the game meanwhile.
- When one of them returns, the 30-second timer is cancelled, the clocks run again from where they stopped, and the other player's disconnect timer goes on from what it had left. The returning player gets `opponent_disconnected` with that time. Each time both are offline again, a new 30 seconds starts.
- The clocks stop when the server notices the second disconnection, which for a pulled cable can be up to 15 seconds late. Until then the clock of the side to move keeps running.
- No player sees the clocks stopped for long: they run again as soon as the returning player has been sent the match.
- **A newer login of the same account** (code 4001 for the older connection) takes over the seat at once. The new connection gets `match_found` with `resumed` true and `match_state` after its `auth_ok`. The opponent is told nothing, and no timer starts. Anything the older connection sends after that is ignored.
- While the server is stopping, nobody is told about disconnections, and the matches are dropped: they are not saved and no Elo changes. The players are told after the restart, see [Server restart](#server-restart).
- **A result the player missed:** a player who is not sent the `game_over` of their game gets it after their next login, with `missed` true. This covers a game that ended while they were offline, including a `both_disconnected` draw, which both players get this way. It also covers a game that ended between a new login and its `match_found`, and a send that the server dropped. The missed `game_over` comes right after `auth_ok`, before the reply to any later message.
  - It is sent once. The server keeps at most one per account, a newer one replacing the older, with no time limit, and loses them when it restarts.
  - A client that sends `request_state` for its old match right after `auth_ok` gets the missed `game_over` first, then the `no_match` error.
  - A `game_over` can also be queued to a connection that is already broken without the server knowing (up to 15 seconds). So the server keeps each player's last sent result for **2 minutes**. Within that time it sends it once more, with `missed` true, after a login that either replaces the connection it went to, or follows that connection ending without a proper close (heartbeat timeout or broken connection). A connection the client closed properly does not count. The client ignores a `game_over` for a match it has already finished.

### Server restart

A match does not survive a stop of the server, planned or not. It is abandoned: it has no result and no Elo changes.

- After the restart, each player of an abandoned match gets `match_abandoned`, with no `id`, once, right after the `auth_ok` of their next login. It can be days later: the server forgets the match 30 days after its start. If the connection breaks just as the message is sent, it is lost and not sent again, and the client only gets `no_match`.
- A client that sends `request_state` for the match right after `auth_ok` gets `match_abandoned` first, then the `no_match` error.
- The player is free: they can send `queue_join` at once.
- The server adds a row to the `OpenMatches` table when a match starts, and removes it in the transaction that saves the result. Rows that are there when the server starts are the abandoned matches, and each is removed once both players have been told, or 30 days after the match started.
- If the row cannot be added, the match is played as usual, but a restart could not explain its end: the client only gets `no_match`. If the server cannot save that a player was told, they are told again after another restart.
- If a finished match could not be saved, its row is removed when the next match starts. If the server restarts before that, its players also get `match_abandoned`. No Elo changed in that case either, and a client ignores the message if that result was the last one it showed.

## Game

The server holds the position and decides every move. Squares are lowercase names such as `e2`. A piece is named by its id: `queen`, `rook`, `bishop` or `knight`. Send squares and ids exactly in this form.

- `move` is accepted from the player whose turn it is. Both players get `move_applied`; only the mover's copies the `id`. `ply` is the number of moves applied in this match, so the first is 1. `fen` is the position after the move.
- A promotion without `promotion` becomes a queen. A `promotion` on any other move, or one the piece cannot become, makes the move illegal.
- A refused move gets `move_rejected`, which copies the `id`, then `match_state` with no `id`. The opponent gets nothing, and the match is unchanged.
- A `move` without readable `matchId`, `from` and `to`, or with an unreadable `promotion` (such as an object or a list), gets an `error` with `invalid_payload`. A number or boolean where a string belongs is read as text, so it usually ends in `move_rejected`.
- A `move`, `request_state`, `resign` or draw message for a match the sender is not in, including a finished one, gets an `error` with `no_match`.
- `request_state` is answered with `match_state`, which copies the `id`.
- `match_state` holds the starting position (`startFen`), every move since (`moves`, each with `from`, `to`, `msLeft` and, for a promotion, `promotion`), and the current position (`fen`). A client replays the moves from `startFen`, so that it also knows the repetition history. `msLeft` is the main time that the player who moved had left after the move, in whole milliseconds. The client uses it to show the clocks of each move in the replay.

When a move ends the game, both players get `move_applied` and then `game_over`, which has no `id`. When the time runs out, they get `game_over` alone. The match is removed at once, and both players can join the queue again. A player who is not connected gets the `game_over` after their next login (see [Disconnection](#disconnection)).

| `result` | `reason` |
|---|---|
| `white` or `black` (the winner) | `checkmate` |
| `draw` | `stalemate`, `threefold_repetition`, `fifty_moves` or `insufficient_material` |
| `white` or `black` (the winner) | `timeout` |
| `draw` | `timeout_insufficient_material` |
| `white` or `black` (the winner) | `resignation` |
| `draw` | `draw_agreement` |
| `white` or `black` (the winner) | `abandonment`: the opponent stayed offline for 60 seconds |
| `draw` | `abandonment_insufficient_material`: the same, but the player who stayed cannot possibly checkmate |
| `draw` | `both_disconnected`: both players were offline for 30 seconds |

The repetition and 50-move draws are applied by the server; no player has to claim them.

### Rating

When a match ends with a result, the server rates and saves it, and only then sends `game_over`. Every result in the table above is rated. The new ratings follow the standard Elo formula with K = 32, from both players' ratings before the game, rounded to whole numbers.

```json
"elo": { "white": { "before": 1200, "after": 1216 }, "black": { "before": 1200, "after": 1184 } }
```

- Both players get the same `elo`. A client finds its own side with `color`, also for a `missed` result, which has no `match_found` before it.
- `elo` is left out if the match could not be saved, for example because the database was locked. The result stands, but no rating has changed.
- The `elo` in `auth_ok` can be older than a `missed` result that follows it. The `after` value is then the current one.

### Resignation and draw offers

These messages are accepted from either player, on either turn.

- `resign` loses the game, even if the opponent could not checkmate. Both players get `game_over`.
- `draw_offer` offers a draw. Both players get `draw_offered`; only the sender's copies the `id`. One offer is pending at a time.
- `draw_accept` accepts the opponent's offer: both get `game_over`. A `draw_offer` while the opponent's offer is pending does the same.
- `draw_decline` refuses it: both get `draw_declined`; only the sender's copies the `id`.
- A move by the player who received an offer cancels it, with no message beyond `move_applied`. A move by the player who offered keeps it pending.
- After an offer, a player must make 5 more moves of their own before offering again. Until then, and while their own offer is pending, `draw_offer` gets `draw_offer_not_allowed`.
- `draw_accept` or `draw_decline` without an offer from the opponent gets `no_draw_offer`.
- If the time has already run out, the game ends on time instead: both get `game_over`, and the sender then gets `no_match`.
- A message without a readable `matchId` gets `invalid_payload`, and one for a match the sender is not in gets `no_match`.

`game_over` never copies a request `id`, also when it answers `resign` or an accepted draw.

### Clocks

Only the server measures time. `clocks` holds `white` and `black`, each with `msLeft` (main time) and `graceMsLeft`, in whole milliseconds at the moment the message was made. While the game goes on, the clock of the side to move in the position is running; the other one is stopped. Network delay is not compensated.

- The clock of the side to move in the starting position (White, in a normal game) starts at pairing, and the other player's clock starts with each move.
- Each player has 10 seconds of grace on their first move. It is used up before the main time, and what is left of it is lost with that move. `graceMsLeft` is 10000 for a player whose first turn has not started, and 0 after their first move.
- A player loses on `timeout` when their time reaches 0. If the opponent cannot possibly checkmate, it is a draw with `timeout_insufficient_material`.
- A move that arrives after the time has run out is not applied. There is no `move_rejected`: both players get `game_over`.
- A `request_state`, `resign` or draw message for that match that finds the time run out ends the game first: both get `game_over`, and the sender then gets an `error` with `no_match`. A `queue_join` also ends it first, and then queues the sender.
- A connection that closes after the time has run out does not count as a disconnection: the opponent gets `game_over`, not `opponent_disconnected`.
- There is no periodic clock message. A client counts down between messages and can send `request_state`.

### Test time

In Development only, `Match:InitialSeconds` (1 to 3600) replaces the 5 minutes. The grace stays at 10 seconds.

```powershell
dotnet run --project src/Chess.Server -- "--Match:InitialSeconds=10"
```

### Test start position

In the Development environment only, the setting `Match:StartFen` makes every match start from that position:

```powershell
dotnet run --project src/Chess.Server -- "--Match:StartFen=k7/8/1K6/8/8/8/8/7R w - - 0 1"
```

The server does not start if the position is invalid or already finished. Without the setting, matches start from the normal position.

## Leaderboard

`leaderboard_request` needs an authenticated connection, and is answered with `leaderboard`, which copies the `id`:

```json
{ "entries": [ { "place": 1, "username": "Anna", "elo": 1216 } ], "you": { "place": 12, "username": "Zoe", "elo": 1184 } }
```

- `entries` has the 10 players with the highest Elo, best first. Only players with at least one finished match are in it, so it can be empty.
- Players with the same Elo share a place and are listed alphabetically: 1, 2, 2, 4. The list stops at 10 also when the last place is shared.
- `you` is the player who asked, also when they are in `entries`. It is left out if they have not finished a match.
- Only usernames and Elo are sent, never emails.
- If the server cannot read the database, the reply is an `error` with `unavailable`. The connection stays open.
- The server does not send changes. The client asks each time the main menu opens or the connection returns there.

## Live matches

`live_matches_request` needs an authenticated connection, and is answered with `live_matches`, which copies the `id`:

```json
{ "matches": [ { "matchId": "...", "whiteName": "Anna", "whiteElo": 1250, "blackName": "Bob", "blackElo": 1190, "moveNumber": 14 } ] }
```

- `matches` has the 5 matches in progress with the highest average Elo, best first. Of those with the same average, the newest goes first. It can be empty.
- A match is in the list until it ends, also while a player is disconnected.
- The Elo is from the start of the match. `moveNumber` is the move being played: 1 until Black has moved, then 2.
- Only usernames and Elo are sent, never emails.
- The server does not send changes. The client asks every 5 seconds while the main menu is open. The server makes the list at most once per second and gives everybody the same one, so it can be up to a second old, or a little more while a match is being saved.

## Watching a match

Any authenticated connection that is not searching or playing can watch a match. `watch` is answered with `watch_state`, which copies the `id`:

```json
{ "white": { "name": "Anna", "elo": 1250 }, "black": { "name": "Bob", "elo": 1190 }, "initialSeconds": 300, "state": { "matchId": "..." }, "viewers": 3 }
```

- `state` has all the fields of `match_state`, except `drawOfferBy`: a draw offer stays between the players, and viewers are told nothing about it.
- The Elo is from the start of the match. Only usernames and Elo are sent, never emails.
- After that, the viewer gets these messages, with no `id`:
  - `watch_move` for every move, with the same payload as `move_applied`.
  - `watch_status` when a player disconnects or returns. `disconnectMsLeft` is as in `match_state`, and is missing when both are connected. While both are offline, both timers and the clocks are paused.
  - `watch_over` when the match ends. `elo` has the changes of both players, as in `game_over`, and is missing if the match could not be rated. The viewer is then no longer watching.
- `viewers` has the number of viewers. The players and the viewers get it when the number changes, at most once per second. After `match_found`, the number is 0 until the player is told another: one who returns to a match that has viewers gets it after `match_state`. Nobody is told who is watching.
- A viewer can only watch: a `move`, `request_state`, `resign` or draw message gets an `error` with `no_match`, like from anybody who is not in the match.
- `unwatch` ends the watching. It has no reply, and does nothing for a client that is not watching. `queue_join` ends it too, and so does the end of the connection. After reconnecting, the client must send `watch` again.
- A connection watches one match at a time: another `watch` ends the earlier one. `watch` for the same match sends its state again.
- `watch` can get an `error` with:
  - `already_in_match`: the player is in a match, also if it is the one they ask for.
  - `already_searching`: the connection is in the queue.
  - `no_match`: the match does not exist or has ended.
  - `too_many_viewers`: the match has 50 viewers already.
  A connection that was watching another match still watches it after such an error.
- Messages to viewers are only queued. A viewer who reads too slowly is disconnected when their queue is full, and the match never waits for them.

## My games

Both requests need an authenticated connection, and the replies copy the `id`. `my_games_request` is answered with `my_games`:

```json
{ "games": [ { "matchId": "...", "color": "white", "opponentName": "Anna", "opponentElo": 1210, "result": "white", "reason": "checkmate", "elo": { "before": 1200, "after": 1216 }, "endedAt": 1798459200000 } ] }
```

- `games` has the player's last 50 finished matches, newest first, without their moves. It can be empty.
- `color` and `elo` are those of the player who asked. `opponentElo` is from before the match.
- `result` and `reason` are the same as in `game_over`. `endedAt` is in Unix milliseconds.

`saved_match_request` is answered with `saved_match`:

```json
{ "summary": { "matchId": "..." }, "startFen": "...", "moves": [ { "from": "e2", "to": "e4", "msLeft": 298000 } ], "times": { "initialSeconds": 300, "whiteMsLeft": 290000, "blackMsLeft": 0 } }
```

- `summary` has all the fields of an entry of `games`. `moves` has every move, as in `match_state`.
- `times` has the clocks at the start and at the end. Matches saved before the times existed have no `times`, and their moves have no `msLeft`.
- A player only gets matches they played in. Any other `matchId`, also of a match still being played, gets the same `error` with `no_match`, so nobody learns that the match exists.
- Of the opponent, only the username and Elo are sent.
- If the server cannot read the database or the saved match, the reply is an `error` with `unavailable`. The connection stays open.

## Connection

The endpoint is `/ws` (`ws://localhost:5260/ws` in development). Each message is one WebSocket **text** message in UTF-8. A message that cannot be understood gets an `error` reply, and the connection stays open.

The server closes the connection in these cases:

| Close code | Cause |
|---|---|
| 1001 | The server is shutting down |
| 1003 | Binary message |
| 1007 | Text that is not valid UTF-8 |
| 1009 | Message larger than 8 KB |
| 1011 | The server failed: it could not check the login, or could not handle a message. This is temporary |
| 4001 | A newer connection logged in to the same account |
| 4002 | The token is unknown, expired or logged out; sent after `auth_failed` |
| 4003 | The session of this connection was logged out |
| 4004 | No successful `auth` in time |
| 4005 | The client uses another protocol version; sent after the `version_mismatch` error |
| 4006 | Too many messages, see [Limits](#limits) |

A connection dropped for being silent, or for not reading its messages, gets no close code.

### Limits

- A client can send 40 messages at once, and then 10 per second on average. Every complete message counts, also `ping`, `auth` and unreadable ones. One more closes the connection with 4006, and that message is not handled. The client may connect again; in a match this is a normal disconnection.
- A message can arrive in at most 64 fragments. More close the connection with 4006 too.
- The allowance belongs to the connection, so a new connection starts with a full one.
- The server accepts 1000 open connections, logged in or not. Above that, `/ws` answers with HTTP 503.
- The server accepts 20 open connections from one address, logged in or not. Above that, `/ws` answers with HTTP 429. An IPv6 address counts together with its whole /64 block, because one home usually has one.
- The first 5 rejected messages of a connection are logged one by one, and the rest only at the Debug level. When the connection ends, one line gives the total.

The values are in the `WebSocket` section of `appsettings.json`.

The address is the one of the direct connection. If that is a proxy or tunnel on the server's own machine, it is the last one in the `X-Forwarded-For` header, which the proxy adds itself. The header is ignored from any other machine. The login limits use the same address.

## Authentication

A client opens the WebSocket only when it has a session token from the HTTP login. Its first message is `auth`, with the token.

- Until `auth` succeeds, the server accepts only `auth` and `ping`. Other known or unknown types get the `not_authenticated` error. A message that cannot be read still gets `invalid_message`.
- A connection that has not authenticated within 10 seconds is closed, even if it sends `ping`.
- A second `auth` on an authenticated connection gets `already_authenticated`.
- An account has one connection. A newer one closes the older one with 4001, and takes over its match (see [Disconnection](#disconnection)). The older session stays valid.
- Logout closes the connection that uses that session. Other sessions of the account are not affected.
- Expiry is checked only on `auth`. A session that expires while connected stays connected until the next connection.
- `protocolVersion` must be exactly the server's: see [Version](#version). It is checked before the token.

## Heartbeat

- The client sends `ping` every 5 seconds, and the server answers with `pong`. The client measures latency from this round trip.
- The server drops a connection after 15 seconds without a complete incoming message. Any message counts, not only `ping`.

These limits, and the 10 seconds to authenticate, are in the `WebSocket` section of `src/Chess.Server/appsettings.json`.

## Client behavior

- On every connection, including reconnections, the client sends `auth` first. It counts as connected, and sends other requests, only after `auth_ok`.
- It does not reconnect after `auth_failed` or a `version_mismatch` error, or the close codes 4001, 4002, 4003 and 4005. After other closes, including 1011, 4004 and 4006, it reconnects with the same token.
- The client also drops a connection after 15 seconds without any message from the server.
- It reconnects after about 1, 2, 4, 8, 16 and then every 30 seconds, each varied by up to 20% (never above 30). The waits start over after a connection with an accepted login.
- After 10 retries in a row it gives up and stays disconnected until asked to reconnect. The count also starts over after a connection with an accepted login.
- **During a match** (`ServerConnection.KeepReconnecting`, which the owner sets while `MatchmakingClient.WantsToKeepReconnecting`), it retries about every 2 seconds, varied by up to 20%, with no limit, so the player can return before their 60 seconds run out. The refusals above still end it for good.
- Messages are not kept while disconnected, because an old request could be wrong after reconnecting.
- Matchmaking (`MatchmakingClient`): one request is in flight at a time, and the client is `Searching` only after `queue_status` confirms it. Cancelling waits for the reply too. A `match_found` always wins, even over a cancel that is still in flight, and a later `queue_status` with `searching` false is ignored during a match. An `error` reply to a request frees it. A `match_found` with an unknown color is answered with `resign`. Losing the connection ends a search, and after reconnecting the player searches again.
- **A lost connection during a match** does not end it. The client stays in the match (`IsReconnecting`), keeps the board, the moves and the clocks, which go on counting down, and sends nothing. A move that was not confirmed is taken back. After `auth_ok` it sends `request_state` for the match:
  - `match_found` with `resumed` true for that match, then `match_state`: the game goes on.
  - `game_over` (with `missed` true) for that match: the game shows its result.
  - `match_abandoned`: the match ends with the cause "server restarted". The `no_match` that follows is ignored.
  - `no_match` with neither of them before it: the match ends with the cause "no longer available".
  - A connection that ends for good (replaced login, logout, refused login, a deliberate disconnect, or running out of retries when the faster retries are off) ends the match with the cause "connection lost".
- A `match_found` with `resumed` true while idle (for example after the game was restarted) starts following that match like a new pairing. One for another match than the current one replaces it.
- A `game_over` with `missed` true for a match the client was not following is reported once, for the main screen. A `game_over` for the match it has just finished is ignored.
- A `match_abandoned` for a match the client was not following (for example because the game was closed) is reported the same way, for the main screen. One for the match it has just finished is ignored, and so is one for another match than the current one.
- The client takes its new Elo from every `game_over` that has `elo`, so the main screen is right without a new login. Without `elo`, it says that the game was not rated.
- While reconnecting during a match, the player can leave it (`MatchmakingClient.LeaveMatch`). The server is told nothing, and the match goes on there. If the connection comes back while the server still has it, its resumed `match_found` opens it again; if it ended meanwhile, its `game_over` arrives as a missed result.
- "Reconnect" or "Retry now" (`NetworkClient.Reconnect`) starts a new connection with the same token without passing through "disconnected", so a match is kept.
- After a saved login is accepted, the game opens the main screen at the end of that frame, unless a resumed `match_found` in the same batch of messages has opened the game.
- `OnlineGame.OpponentReturnSecondsLeft` comes from `opponent_disconnected` and from the opponent's entry in `match_state.disconnectMsLeft`, is counted down by the client, and is cleared by `opponent_reconnected`, a `match_state` without it, and `game_over`.

The client's timings are in `ConnectionSettings`.

## Login (HTTP)

Login uses HTTP (`http://localhost:5260` in development). The body definitions and error codes are in `src/Chess.Protocol/Auth`. Client and server encode them with `ProtocolCodec.EncodeBody` and `TryDecodeBody`. Requests need `Content-Type: application/json` and at most 4 KB of UTF-8.

| Request (`POST`) | Body | Success |
|---|---|---|
| `/auth/request` | `email` | 200 `{ "expiresInSeconds": 240 }` |
| `/auth/verify` | `email`, `code`, and `username` only when asked | 200 `token`, `expiresAt` (Unix milliseconds), `username`, `elo` |
| `/auth/logout` | none; header `Authorization: Bearer <token>` | 204, also for an unknown or ended session |

The flow:

1. The client requests a code. The reply does not say whether the email has an account.
2. It sends the code. An existing player gets a session.
3. A new player gets `username_required`, and sends the same code again with a `username`. If that name is invalid or taken, the code stays usable until it expires.

Only the newest code of an email works. It lasts 4 minutes, can be used once, and stops working after the fifth wrong guess. A session lasts 30 days from login. Restarting the server cancels pending codes (they then count as wrong) but keeps sessions. Codes and sessions are deleted from the database one day after they expire, and sessions that were logged out at the next hourly cleanup.

A failure has a body such as `{ "error": "invalid_code", "attemptsLeft": 3 }`:

| `error` | Status | Meaning |
|---|---|---|
| `invalid_request` | 400 | Not the expected JSON, or the code is not 6 digits |
| `invalid_email` | 400 | Not an accepted address (only ASCII ones are) |
| `no_active_code` | 400 | No code was requested, or it was already used |
| `code_expired` | 400 | The code is older than 4 minutes |
| `invalid_code` | 400 | Wrong code; `attemptsLeft` says how many tries remain |
| `too_many_attempts` | 400 | Five wrong guesses; request a new code |
| `username_required` | 409 | Right code, new account |
| `invalid_username` | 400 | Must be 3–16 characters: `A-Z`, `a-z`, `0-9`, `_` |
| `username_taken` | 409 | Capitals do not make a name different |
| `email_failed` | 503 | The code could not be emailed. An earlier code no longer works; `retryAfterSeconds` says when to ask for another |
| `unauthorized` | 401 | Logout without a token |
| `rate_limited` | 429 | `retryAfterSeconds` and the `Retry-After` header say how long to wait |

Rate limits: one code per email per minute and 5 per hour, 20 code requests per IP address per hour, 100 codes in 24 hours for the whole server, and 30 calls to `/auth/verify` per IP address per 10 minutes. IPv6 addresses count by /64 block (see [Limits](#limits)). Refused calls are not counted. The counts are kept in memory.

## Version

The client sends `ProtocolInfo.Version` (now 6) in the `auth` payload, and the server accepts only its own version. Any other, older or newer, gets an `error` with `version_mismatch` and `serverVersion`, and the connection is closed with 4005:

```json
{ "type": "error", "id": "a1", "payload": { "code": "version_mismatch", "message": "The server uses protocol version 6.", "serverVersion": 6 } }
```

- The token is not looked at, so the session stays valid, and the account's open connection and match are not affected.
- The client compares `serverVersion` with its own version to tell which side is the old one. It shows a message over the whole screen, does not retry, and keeps the saved login. With only the close code, it takes itself to be the old one.
- The HTTP login has no version check. A client with another version can log in, and is refused when it opens the WebSocket.
- Clients before version 5 do not know the code 4005. They retry until they run out of attempts.

Version 4 added `color` and `elo` to `game_over`. Version 5 added this check and removed `echo` and `echo_reply`. Version 6 added the leaderboard, the live matches, watching a match, My games and `msLeft` in the moves of `match_state`.
