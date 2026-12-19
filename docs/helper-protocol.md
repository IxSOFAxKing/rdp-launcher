# Host helper protocol (v1)

The host helper (`RdpLauncherHost.exe`) runs on the computer you connect **to**. It listens on
TCP port **47800** (changeable) on Private networks only. The Windows and Android clients use
the same protocol.

## Authentication

Client and helper share a random 32-byte **pairing key** (Base64). The key never crosses the
network. Every request carries three headers:

| Header | Value |
|---|---|
| `X-RdpLauncher-Time` | Unix time in seconds (must be within 120 s of the helper's clock) |
| `X-RdpLauncher-Nonce` | 16–64 random characters, never reused (helper rejects repeats) |
| `X-RdpLauncher-Signature` | Base64 HMAC-SHA256(key, canonical string) |

Canonical string (fields joined with `\n`):

```
METHOD            e.g. POST (upper case)
PATH              e.g. /v1/leave-unlocked
TIME              same as the header
NONCE             same as the header
BODY_SHA256       lower-case hex SHA-256 of the request body (empty body = hash of nothing)
```

A bad or missing signature gets `401`.

## Endpoints

### `GET /v1/status`

```json
{ "version": "0.1.0", "machine": "LAPTOP",
  "sessions": [ { "id": 2, "user": "adam", "domain": "LAPTOP", "station": "RDP-Tcp#3", "state": "Active", "isRemote": true } ] }
```

### `POST /v1/leave-unlocked`

Body (optional user picks the session when there are several):

```json
{ "user": "adam" }
```

The helper picks the active Remote Desktop session (or, if the RDP window was already closed,
the disconnected one), replies `202` with `{ "ok": true, "sessionId": 2, "message": "…" }`,
then runs `tscon <id> /dest:console`. That ends the RDP connection and shows the same session,
signed in, on the computer's own screen. `409` means no matching session.

All replies are JSON. Errors look like `{ "ok": false, "message": "…" }`.
