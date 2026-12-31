# Protocol documentation

Everything in these docs was reverse-engineered from USB HID captures of real
Ajazz keyboards (and cross-checked against the vendor's own layout file,
[`rgb-keyboard-ak980.xml`](rgb-keyboard-ak980.xml)) — except
[sino-protocol.md](sino-protocol.md), reversed from the SinoWealth vendor
binary (`OemDrv.exe`) that AULA ships with the F65–F108 line, and
[mouse-protocol.md](mouse-protocol.md), the ControlHub protocol behind the
Attack Shark mice. Nothing here is official vendor documentation.

> ⚠️ All commands have been **confirmed on real hardware only for the AK980
> Pro — wired (USB cable) and over its 2.4 GHz dongle — and for the AULA F99
> over its 2.4 GHz dongle** (RGB, remap, macros; see
> [sino-protocol.md](sino-protocol.md) for the per-field caveats). Other
> models are implemented from captures but unproven —
> see [keyboards.md](keyboards.md).

## Which protocol?

```mermaid
flowchart TD
    A{"connection"}
    A -- "2.4 G dongle (AK980)" --> E["system-commands.md · 2.4 G section<br/>radio category frames"]
    A -- "USB cable" --> B{"keyboard's CommunicationFormat?"}
    B -- "Standard<br/>(AK980, AK35I, F75 Max)" --> C["standard-protocol.md<br/>framed session: START → CMD → DATA → SAVE"]
    B -- "Direct<br/>(AK820)" --> D["direct-protocol.md<br/>one self-contained write"]
    B -- "SinoWealth<br/>(AULA F99 …)" --> G["sino-protocol.md<br/>block protocol, no session"]
    C --> F["per-command payloads:<br/>rgb.md · key-remap.md · macros.md · system-commands.md · gif-upload.md"]
    D --> F
```

| Document | Contents |
|---|---|
| [standard-protocol.md](standard-protocol.md) | The framed session protocol (START → CMD → DATA → SAVE → FINISH) used by most models |
| [direct-protocol.md](direct-protocol.md) | The unframed single-write protocol (AK820) |
| [sino-protocol.md](sino-protocol.md) | The SinoWealth "010C" block protocol (AULA F99 family): wired 520-byte feature packets, radio `0x13` frames, config/palette/matrix/macro block layouts |
| [rgb.md](rgb.md) | RGB effect command: payload layout + effect code tables |
| [key-remap.md](key-remap.md) | Key remap table upload (cmd `0x11`) and slot math |
| [macros.md](macros.md) | On-board macro table: image layout, wired `04 19`/`04 15`, radio `09 1C` chunks, `[06 slot mode count]` triggers |
| [gif-upload.md](gif-upload.md) | Screen GIF upload: RGB565 frames, header, chunking, aux collection |
| [system-commands.md](system-commands.md) | Response level, sleep timer (`0x17`), time sync (`0x28`), battery, and the 2.4 G radio category protocol |
| [keyboards.md](keyboards.md) | Model matrix, device matching, adding a new model |
| [devices.md](devices.md) | User-facing supported-device matrix: identities, feature support, verification status |
| [mouse-protocol.md](mouse-protocol.md) | ControlHub protocol (Attack Shark mice): DPI, report rate, LED, battery |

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

These conventions describe the **Ajazz** families. The SinoWealth family
(AULA F99) shares none of them — different report sizes, no session, its own
command numbering — and is documented standalone in
[sino-protocol.md](sino-protocol.md).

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

### Three protocol families

- **Standard** — a session with framing (`0x18` start, `0x02` save, `0xF0`
  finish) around the actual command. Used by wired AK980, AK35I, F75 Max.
- **Direct** — one self-contained 65-byte write, no framing. Confirmed for RGB
  on the AK820; other Direct commands are not yet captured (they throw
  `NotImplementedException` in the code rather than guess).
- **Radio categories** — the AK980's 2.4 G mode: short checksummed
  category/sub frames answered with an echo, no session framing at all
  (the dongle answers the wired `04`-protocol locally). Documented in
  [system-commands.md](system-commands.md).

The wired families are picked by `CommunicationFormat`; the radio family is
activated by the connection (`AjazzKeyboard.UseCategoryProtocol`).

### Byte order & encoding

- Multi-byte integers (e.g. GIF chunk count) are **little-endian**.
- Screen pixels are **RGB565 little-endian** (see [gif-upload.md](gif-upload.md)).
- Payloads often end with an `AA 55` terminator at `buf[63]`/`buf[64]`.
