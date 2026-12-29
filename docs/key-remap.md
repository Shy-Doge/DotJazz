# Key remap command (`0x11`)

Remaps any key to output a different HID keycode. Wired Standard family
(AK980 confirmed); over the 2.4 G dongle remapping uses per-key `03 04`
assignment frames instead — see the "2.4 G category protocol" section of
[system-commands.md](system-commands.md).

The same table also carries **macro triggers**: a slot can hold
`[06 slot mode count]` instead of a keycode record — see
[macros.md](macros.md).

## Key indices

Every physical key has a **`key_index` from 1 to 123**, defined by the vendor
layout file [`rgb-keyboard-ak980.xml`](rgb-keyboard-ak980.xml) (transcribed
into `KeyboardLayout.cs`). The remapped output is a standard **HID usage code**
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
