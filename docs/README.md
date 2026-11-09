# Protocol documentation

Everything in these docs was reverse-engineered from USB HID captures of real
Ajazz keyboards (and cross-checked against the vendor's own layout file,
[`rgb-keyboard-ak980.xml`](rgb-keyboard-ak980.xml)). Nothing here is official
vendor documentation.

> ⚠️ All commands have been **confirmed on real hardware only for the AK980 Pro
> wired (USB cable)**. Other models/connection modes are implemented from
> captures but unproven — see [keyboards.md](keyboards.md).

## Which protocol?

```mermaid
flowchart TD
    A{"keyboard's CommunicationFormat?"}
    A -- "Standard<br/>(AK980, AK35I, F75 Max)" --> B["standard-protocol.md<br/>framed session: START → CMD → DATA → SAVE"]
    A -- "Direct<br/>(AK820)" --> C["direct-protocol.md<br/>one self-contained write"]
    B --> D["per-command payloads:<br/>rgb.md · key-remap.md · system-commands.md · gif-upload.md"]
    C --> D
```

| Document | Contents |
|---|---|
| [standard-protocol.md](standard-protocol.md) | The framed session protocol (START → CMD → DATA → SAVE → FINISH) used by most models |
| [direct-protocol.md](direct-protocol.md) | The unframed single-write protocol (AK820) |
| [rgb.md](rgb.md) | RGB effect command: payload layout + effect code tables |
| [key-remap.md](key-remap.md) | Key remap table upload (cmd `0x11`) and slot math |
| [gif-upload.md](gif-upload.md) | Screen GIF upload: RGB565 frames, header, chunking, aux collection |
| [system-commands.md](system-commands.md) | Response level, sleep timer (`0x17`), time sync (`0x28`) |
| [keyboards.md](keyboards.md) | Model matrix, device matching, adding a new model |

## Conventions used in all docs

### Report shape

All commands are **65-byte HID feature reports**:

```
byte 0    report ID (always 0x00 on the wire; the C# buffers keep it explicit)
bytes 1-64 payload (64 bytes)
```

Byte tables below use **buffer offsets**, i.e. `buf[1]` is the first payload
byte. Some captures/tools index the 64-byte payload instead — watch the
off-by-one when comparing.

### The `0x04` marker

The second byte of nearly every host→keyboard payload is `0x04`. It appears to
be a fixed message-class marker; no keyboard tested here accepts commands
without it.

### Acknowledgements

After most control messages the keyboard answers with a report read
(`GET_REPORT` on native stacks, interrupt IN elsewhere). The content is not
inspected — the round-trip itself is the handshake, and skipping it makes the
firmware drop subsequent writes. See the ACK gotcha in
[standard-protocol.md](standard-protocol.md).

### Two protocol families

- **Standard** — a session with framing (`0x18` start, `0x02` save, `0xF0`
  finish) around the actual command. Used by AK980, AK980 Wireless, AK35I,
  F75 Max.
- **Direct** — one self-contained 65-byte write, no framing. Confirmed for RGB
  on the AK820; other Direct commands are not yet captured (they throw
  `NotImplementedException` in the code rather than guess).

Which family a model uses is its `CommunicationFormat`.

### Byte order & encoding

- Multi-byte integers (e.g. GIF chunk count) are **little-endian**.
- Screen pixels are **RGB565 little-endian** (see [gif-upload.md](gif-upload.md)).
- Payloads often end with an `AA 55` terminator at `buf[63]`/`buf[64]`.
