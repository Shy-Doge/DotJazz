# Key remap command (`0x11`)

Remaps any key to output a different HID keycode. Wired Standard family
(AK980 confirmed); over the 2.4 G dongle remapping uses per-key `03 04`
assignment frames instead — see the "2.4 G category protocol" section of
[system-commands.md](system-commands.md). SinoWealth boards (AULA F99
family) don't use this command at all — they remap through 4-byte records
in the matrix block, see [sino-protocol.md](sino-protocol.md).

The same table also carries **macro triggers**: a slot can hold
`[06 slot mode count]` instead of a keycode record — see
[macros.md](macros.md).

## Key indices

Every physical key has a **`key_index`**, and the numbering is **per model
family** — never interchange them:

| Deck | Source | Range | Example |
|---|---|---|---|
| AK980 family (`KeyboardLayout.cs`) | vendor layout file [`rgb-keyboard-ak980.xml`](rgb-keyboard-ak980.xml) | 1–123 | `I` = 45, `J` = 62 |
| AULA F99 (`AulaF99Layout.cs`) | the family's `KB.ini` matrix/light numbering | 0–112 | `Esc` = 0, `J` = 45 |

The studio renders the deck of the connected board, and resolving a key's
**own HID code** (which the radio reassignment needs to *clear* a remap)
goes through the same active deck — on the F99 index 45 means `J`, while
on the AK980 it means `I`.

The remapped output is always a standard **HID usage code**
(e.g. `0x04` = A, `0x17` = T).

## Session

```mermaid
sequenceDiagram
    participant H as Host
    participant K as Keyboard
    H->>K: START
    K-->>H: ACK
    H->>K: CMD [04 11 … buf9=09]
    K-->>H: ACK
    Note over H,K: buf[9]=0x09 — fixed starting absolute batch index
    H->>K: DATA ×8 (64-byte packets, no 04 marker)
    H->>K: TERMINATOR (zeros + AA 55 tail)
    H->>K: SAVE
    K-->>H: ACK
    H->>K: FINISH
```

## Table structure

The keyboard holds a **shadow table of 128 slots** (key indices 1–123 + 4
padding slots), 4 bytes each:

```
slot = [ 0x02, 0x00, HID_keycode, 0x00 ]
```

An all-zero slot means "no remap — use firmware default".

The table is uploaded as 8 packets × 16 slots × 4 bytes = 64 bytes per packet:

```
packet (batch_pos) = (key_index - 1) / 16
entry              = key_index % 16
byte offset        = entry * 4        (within the 64-byte packet)
```

Each DATA report is the report ID (`0x00`) followed by the raw 64-byte packet —
no `0x04` prefix, unlike control messages.

The terminator is a 64-byte all-zero packet with `AA 55` in its final two
bytes, then `SAVE` + `FINISH`.

## The firmware echoes the whole table

Every write replaces the **entire** remap table — the firmware does not merge.
To change one key you must resend all remaps. `KeyRemapTable` in the code
maintains the shadow copy for exactly this reason; the browser UI persists it
to localStorage and re-pushes on connect (the keyboard forgets on power cycle).
