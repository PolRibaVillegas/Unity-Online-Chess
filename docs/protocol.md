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

## Version

`ProtocolInfo.Version` will be sent in the `auth` payload (Phase 4). The server will reject old versions from Phase 9.
