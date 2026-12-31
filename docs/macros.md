# Macros (`0x19`/`0x15` wired, `09 1C` radio)

> This document covers the **Ajazz** macro table. The AULA F99 family
> (SinoWealth) stores its macros differently — a directory block with UTF-16
> names, up to 4096 B, driven through `0x05`/`0x03` — see the Macros section
> of [sino-protocol.md](sino-protocol.md).

The AK980 keeps a table of playable macros **in its own flash**. Both
connections store the **identical image** and differ only in how it is
framed. The image and the radio chunking were reversed from the vendor's
Windows app (`DeviceDriver.exe`, `FUN_0042dc10`); both transports have
been confirmed on the AK980 Pro (fw 0x0106) — cable and 2.4 G dongle.

There is **no read-back** — the keyboard never reports its macro table, so
the studio shadows what it wrote (like the remap table) and every save
re-streams the **whole** image. Macro **names are not on the wire**: the
vendor keeps them in its own config database; the studio keeps them in the
browser and in `dotjazz.macros` export files.

## The image

```
byte 0     directory — 100 × u32: LE16 record offset + 2 zero bytes
           FFFFFFFF marks a slot without steps below the last used one;
           zeros follow the last used slot (the reader stops there, so
           trailing empties are not stored)
byte 400   one block per used slot, packed back to back:
             [event count LE16][6 × 00]
             then per step a pair of 4-byte events:
               [00 00 code kind]        the action
               [delay_lo delay_hi 00 50] the pause AFTER it (LE16 ms)
           padding: zeros up to whole blocks — ALWAYS at least one block
           of slack after the data (one when the data ends exactly on a
           boundary, else the partial block plus one); the image's last
           two bytes are the `AA 55` trailer — the firmware reads to it
           and stops
```

`kind` bytes:

| byte | meaning | `code` |
|---|---|---|
| `B0` | key press | HID usage (modifiers as `E0`–`E7`) |
| `30` | key release | HID usage |
| `90` | mouse press | bit: `01` L / `02` R / `04` M |
| `10` | mouse release | bit: `01` L / `02` R / `04` M |

Limits enforced by the firmware/vendor app:

- pauses are clamped **up to ≥ 10 ms** (the vendor's sender does this
  before the bytes ever leave the PC);
- **Fn (`0xAF`) cannot be replayed** into a step;
- memory: the vendor refuses more than **(steps + slots) × 8 ≤ `0xA8C`**
  bytes; behind the radio its image buffer holds **`0xE00` bytes** total.

## Triggering: a keymap record

A macro fires from a **keymap slot** — the very same table and frames
[key remapping](key-remap.md) uses, with a different record type:

```
[02 mods code 00]        output this key          (remap)
[06 slot mode count]     play macro `slot`        (this doc)
```

`mode` (record byte 2):

| mode | behaviour | `count` |
|---|---|---|
| `0` | play once per press | 0 |
| `1` | play `count` times (1–255) per press | the count |
| `2` | toggle — press starts the loop, press again stops | 0 |
| `3` | play while the key is held | 0 |

So binding a key to a macro **replaces** its keycode remap (one record per
key), and clearing it works exactly like clearing a remap — the radio
re-assigns the key to its own HID code, the cable rewrites the table.

## Wired: `04 19` / `04 15`

The macro write is the one flow that does **not** open a `04 18` session
(and does not end with `04 F0`) — the vendor's own sequence:

```
1. [04 19 …]                    MACRO_BEGIN — erases the stored macros
   + ACK
2. [04 15 … byte9/10 = pages]   announce page count (image / 64)
   + ACK
3. sleep 30 ms
4. DATA × pages                  raw 64-byte image pages, no per-packet ACK
5. sleep 30 ms
6. [04 02 …]                    SAVE + ACK
```

Because step 1 erases first, a failed upload leaves the board **without
macros** — the studio re-sends everything on the next save or connect.

## Radio: `09 1C` chunks

The same image sliced into **28-byte chunks**, each one category frame
through the usual transaction discipline (write once, wait for the
`[09 1C <idx>]` echo, paced writes):

```
buf[1] = 09
buf[2] = 1C for a full chunk; on the FINAL chunk the number of real data
       bytes it holds (0 when the data ended exactly on a boundary — the
       padded block carrying the AA 55 trailer rides along regardless)
buf[3] = chunk index (0-based)
buf[4..31] = 28 image bytes
buf[32] = checksum (the stream layer's plain byte sum)
```

No begin/end frame — chunk 0 is the begin, the trailer is the end. The
bindings travel separately as `03 04` assignment frames whose record
bytes 4–7 are the `[06 slot mode count]` above.

## Sizes the studio exposes

The directory has 100 slots; the studio offers **M1–M10** (matching the
Fn+digit convention of Ajazz boards). A slot saved empty deletes its
macro and frees any key bound to it.
