# Standard protocol (framed session)

Used by the AK980, AK980 Wireless, AK35I and F75 Max
(`CommunicationFormat.Standard`). Commands run inside a session with explicit
start/save/finish control messages, each acknowledged by the keyboard.

## Session lifecycle

```mermaid
sequenceDiagram
    participant H as Host
    participant K as Keyboard
    H->>K: START [04 18 00 …]
    K-->>H: ACK
    H->>K: CMD [04 kind …]  (one per command)
    K-->>H: ACK
    H->>K: DATA [payload]
    Note over H,K: one or more DATA reports — no ACK
    H->>K: SAVE [04 02 00 …]
    K-->>H: ACK
    H->>K: FINISH [04 F0 00 …]
    Note over H,K: no ACK — only some commands send it
```

All messages are 65-byte reports; offsets below are buffer offsets
(`buf[0]` = report ID `0x00`).

### START — `0x18`

```
buf[1] = 0x04    marker
buf[2] = 0x18    begin communication
rest   = 0x00
```

Must be the first write of a session. The C# API models this with
`StandardProtocol.BeginAsync` + `await using`, so SAVE always runs.

### CMD — `<kind>`

```
buf[1] = 0x04    marker
buf[2] = kind    command byte (0x11 remap, 0x13 rgb, 0x17 system, 0x28 time, 0x72 gif)
buf[3] = sub     command-specific (0 for most)
buf[9] = arg     command-specific (e.g. 0x01 for rgb/system/time, 0x09 for remap)
rest   = 0x00
```

Followed by an ACK read.

### DATA

The actual payload; layout is command-specific (see the per-command docs).
Some commands expect an `AA 55` terminator in the last two bytes, some don't.
DATA reports generally get **no ACK**.

### SAVE — `0x02`

```
buf[1] = 0x04
buf[2] = 0x02
```

Commits the session (followed by an ACK). Without SAVE the keyboard applies
the change temporarily but loses it on power cycle — except GIF upload, where
SAVE is sent but **FINISH must not be** (see [gif-upload.md](gif-upload.md)).

### FINISH — `0xF0`

```
buf[1] = 0x04
buf[2] = 0xF0
```

No ACK is read. Only the key-remap flow sends it; on GIF upload it breaks
animation persistence.

## The ACK gotcha (why reads must use a cleared buffer)

On native stacks an ACK is fetched with `GET_REPORT`, which takes the report
ID from `buf[0]` of the caller's buffer. If a previous payload left `0x04`
there, the host issues `GET_REPORT(4)` instead of `GET_REPORT(0)`:

- HidSharp / the kernel reject it locally — invisible, but wrong.
- **Chrome forwards it over USB**, where the Ajazz firmware stalls its control
  endpoint and stops honouring `SET_REPORT`. Symptom in the browser: effects
  freeze after a handful of commands.

The implementation clears the 65-byte buffer before every ACK read; any new
backend must do the same.

## Transport details per model

| Model | Write | Read (ACK) | Pace |
|---|---|---|---|
| AK980 Pro | `SET_REPORT` (feature) | `GET_REPORT` (feature) | 35 ms after every write |
| AK980 Wireless | `SET_REPORT` (feature) | `GET_REPORT` (feature) | 36 ms after every write |
| AK35I / F75 Max | `SET_REPORT` (feature) | `GET_REPORT` (feature) | none needed |

The AK980 write delay matters: back-to-back feature writes without ~35 ms
spacing get dropped by the firmware.
