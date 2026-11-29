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

Error codes: `invalid_message`, `unknown_type`, `invalid_payload`.

## Connection

The endpoint is `/ws` (`ws://localhost:5260/ws` in development). Each message is one WebSocket **text** message in UTF-8. A message that cannot be understood gets an `error` reply, and the connection stays open.

The server closes the connection in these cases:

| Close code | Cause |
|---|---|
| 1001 | The server is shutting down |
| 1003 | Binary message |
| 1007 | Text that is not valid UTF-8 |
| 1009 | Message larger than 8 KB |

A connection dropped for being silent, or for not reading its messages, gets no close code.

## Heartbeat

- The client sends `ping` every 5 seconds, and the server answers with `pong`. The client measures latency from this round trip.
- The server drops a connection after 15 seconds without a complete incoming message. Any message counts, not only `ping`.

These limits are in the `WebSocket` section of `src/Chess.Server/appsettings.json`.

## Client behavior

- The client also drops a connection after 15 seconds without any message from the server.
- It reconnects after about 1, 2, 4, 8, 16 and then every 30 seconds, each varied by up to 20% (never above 30). The waits start over after a connection that received something.
- After 10 retries in a row it gives up and stays disconnected until asked to reconnect. The count also starts over after a connection that received something.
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

`ProtocolInfo.Version` will be sent in the `auth` payload (Phase 4). The server will reject old versions from Phase 9.
