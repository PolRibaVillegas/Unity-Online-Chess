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

## Heartbeat (to be implemented)

- The client sends `ping` every 5 seconds, and the server answers with `pong`. The client measures latency from this round trip.
- The server drops a connection after 15 seconds without any incoming message.

## Version

`ProtocolInfo.Version` will be sent in the `auth` payload (Phase 4). The server will reject old versions from Phase 9.
