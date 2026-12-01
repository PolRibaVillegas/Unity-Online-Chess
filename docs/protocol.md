# Protocol

Messages are JSON text. The definitions live in `src/Chess.Protocol`, and client and server both encode and decode them with `ProtocolCodec`.

## Envelope

```json
{ "type": "echo", "id": "7", "payload": { "text": "hello" } }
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
| `echo` | Client to server | `text` (string, required) |
| `echo_reply` | Server to client | `text`, unchanged |
| `error` | Server to client | `code` and `message` (strings, required) |
| `auth` | Client to server | `token` (string) and `protocolVersion` (integer), both required |
| `auth_ok` | Server to client | `username` (string) and `elo` (integer) |
| `auth_failed` | Server to client | `reason`: `invalid_token` |
| `queue_join` | Client to server | none |
| `queue_leave` | Client to server | none |
| `queue_status` | Server to client | `searching` (boolean, required) |

Error codes: `invalid_message`, `unknown_type`, `invalid_payload`, `not_authenticated`, `already_authenticated`.

## Matchmaking

Both queue messages need an authenticated connection, and both are answered with `queue_status`, which copies the request's `id`.

- `queue_join` puts the player at the end of the queue, which is first come, first served. `searching` is `true`. A player who is already queued keeps their place and gets the same reply.
- `queue_leave` takes the player out of the queue. `searching` is `false`, also for a player who was not queued.
- A player is queued once, through one connection. A new connection always starts outside the queue.
- The server removes a player from the queue, with no message, as soon as their connection starts closing (disconnect, replaced login, logout, shutdown) or ends for any other reason, such as 15 seconds without a message. The client must join again after reconnecting.
- A connection that is silent but not yet dropped can stay queued for up to 15 seconds.
- Pairing and `match_found` come in the next step.

## Connection

The endpoint is `/ws` (`ws://localhost:5260/ws` in development). Each message is one WebSocket **text** message in UTF-8. A message that cannot be understood gets an `error` reply, and the connection stays open.

The server closes the connection in these cases:

| Close code | Cause |
|---|---|
| 1001 | The server is shutting down |
| 1003 | Binary message |
| 1007 | Text that is not valid UTF-8 |
| 1009 | Message larger than 8 KB |
| 1011 | The server could not check the login. This is temporary |
| 4001 | A newer connection logged in to the same account |
| 4002 | The token is unknown, expired or logged out; sent after `auth_failed` |
| 4003 | The session of this connection was logged out |
| 4004 | No successful `auth` in time |

A connection dropped for being silent, or for not reading its messages, gets no close code.

## Authentication

A client opens the WebSocket only when it has a session token from the HTTP login. Its first message is `auth`, with the token.

- Until `auth` succeeds, the server accepts only `auth` and `ping`. Other known or unknown types get the `not_authenticated` error. A message that cannot be read still gets `invalid_message`.
- A connection that has not authenticated within 10 seconds is closed, even if it sends `ping`.
- A second `auth` on an authenticated connection gets `already_authenticated`.
- An account has one connection. A newer one closes the older one with 4001. The older session stays valid.
- Logout closes the connection that uses that session. Other sessions of the account are not affected.
- Expiry is checked only on `auth`. A session that expires while connected stays connected until the next connection.
- `protocolVersion` is logged when it differs from the server's, and is not rejected yet.

## Heartbeat

- The client sends `ping` every 5 seconds, and the server answers with `pong`. The client measures latency from this round trip.
- The server drops a connection after 15 seconds without a complete incoming message. Any message counts, not only `ping`.

These limits, and the 10 seconds to authenticate, are in the `WebSocket` section of `src/Chess.Server/appsettings.json`.

## Client behavior

- On every connection, including reconnections, the client sends `auth` first. It counts as connected, and sends other requests, only after `auth_ok`.
- It does not reconnect after `auth_failed` or the close codes 4001, 4002 and 4003. After other closes, including 1011 and 4004, it reconnects with the same token.
- The client also drops a connection after 15 seconds without any message from the server.
- It reconnects after about 1, 2, 4, 8, 16 and then every 30 seconds, each varied by up to 20% (never above 30). The waits start over after a connection with an accepted login.
- After 10 retries in a row it gives up and stays disconnected until asked to reconnect. The count also starts over after a connection with an accepted login.
- Messages are not kept while disconnected, because an old request could be wrong after reconnecting.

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

Only the newest code of an email works. It lasts 4 minutes, can be used once, and stops working after the fifth wrong guess. A session lasts 30 days from login. Restarting the server cancels pending codes (they then count as wrong) but keeps sessions.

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
| `unauthorized` | 401 | Logout without a token |
| `rate_limited` | 429 | `retryAfterSeconds` and the `Retry-After` header say how long to wait |

Rate limits: one code per email per minute and 5 per hour, 20 code requests per IP address per hour, and 30 calls to `/auth/verify` per IP address per 10 minutes. Refused calls are not counted. The counts are kept in memory.

## Version

The client sends `ProtocolInfo.Version` in the `auth` payload. The server will reject old versions from Phase 9.
