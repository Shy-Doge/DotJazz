# SinoWealth "010C" protocol (AULA F99 and family)

Not the Ajazz protocol family: this is the **Sino Wealth MCU** driver stack
(`OemDrv.exe`, BYK916 reference board) that AULA ships for the F65–F108 line
— and other vendors use for LEOBOG, Kreo, Portronics and some Redragon
boards. Everything below was reversed from the vendor binary with Ghidra
(`CDev3632::AccessData` = radio transport, `CDevG5KB::AccessData` = wired,
per-command wrappers `0x82`–`0x8A`), and cross-checked against the vendor's
own `KB.ini`/`Cfg.ini` from the installer plus public captures of the same
driver (marcoslor's Ghidra-based protocol docs and the merged OpenRGB
Sinowealth controller agree byte for byte).

> ⚠️ **Verification status:** the wire mechanics and every command/block
> layout were confirmed from the binary and third-party captures on real
> F87/F99-Pro hardware. **The 2.4 G dongle transport is now confirmed from
> DotJazz on real F99 hardware** (RGB effects and colours, key remaps,
> macros). The wired feature-report transport runs the same block layer and
> is expected to work but has no separate confirmation yet; the fields the
> body below marks *"binary-derived only"* (system mode `0x1B`, win lock
> `0x0F`, factory-reset marker `0x38/0x39`, per-key brightness `0x75`)
> still await their individual hardware checks.

## Devices

| Connection | VID:PID | Usage page | Transport |
|---|---|---|---|
| USB cable | `258A:010C` | `0xFF00` (+ standard keyboard collections) | 520-byte **feature** reports, ID `0x06` |
| 2.4 GHz dongle | `3554:FA09` | `0xFF02` | 20-byte reports, ID `0x13` |
| Bluetooth | `3554:FA07` | `0xFF02` | same frames as the dongle (not implemented) |

Several different keyboards share each USB id. The family distinguishes
them by the 6-byte answer to the model command (the `Psd` key in the
driver's `KB.ini`) — the F99 answers `03 00 00 00 00 A4`. `AulaF99` and
`AulaF99Wireless` read it before their first write and log a loud warning
when the device answers something else.

## Wired framing (`SinoWiredProtocol`)

520-byte feature report, one header + up to **512 data bytes** per packet.
There is **no session and no checksum** — each block is stored by the
firmware as it arrives:

```
byte 0    report ID 0x06          (Fw 0x18 branch; the other fw gen uses 0x09)
byte 1    command
byte 2    argument (matrix layer / colour group; 1 for model, 2 for battery)
byte 3    0
byte 4    total packets in this block
byte 5    packet index
byte 6-7  this packet's payload length, LE
byte 8+   payload
```

* **Write:** chunk, send each packet with `SET_REPORT`. Pacing ≈20 ms per
  transfer; a failed write is retried up to 3× with 70 ms gaps (hammering
  the endpoint during flash writes drops the device off USB).
* **Read:** send the header packet with the read command (bit 7 set), then
  `GET_REPORT` the buffer back; the reply re-echoes bytes 1..2 and carries
  the data from byte 8.

### Wired commands (from the binary's per-command wrappers)

| Block | Write | Read | Argument |
|---|---|---|---|
| Model (the `Psd`) | — | `0x82` | 1 |
| Key matrix, 512 B/layer | `0x03` | `0x83` | layer 0–3 |
| Config, 128 B | `0x04` | `0x84` | — |
| Macros, ≤ 4096 B | `0x05` | `0x85` | — |
| Per-key colours, 384 B | `0x06` | `0x86` | colour group |
| Realtime LEDs (126 × RGB from byte 8) | `0x08` | — | 1 |
| Palette, 512 B | `0x0A` | `0x8A` | — |
| Battery/power | — | `0x87` | 2 |

## Radio framing (`SinoRadioProtocol`)

20-byte report `0x13`, echoed packet by packet:

```
byte 0    report ID 0x13
byte 1    command
byte 2    packet count — in an ECHO, bit 7 set = "corrupt, resend"
byte 3    packet index
byte 4    argument << 4 | data length (≤ 14)
byte 5-18 payload (14 bytes)
byte 19   checksum: sum of bytes 0..18 mod 256
```

* **Write:** 15 ms pacing, then wait for the echo of that exact packet
  (command + index + argument nibble match). Bit 7 on → resend; timeout →
  resend; ≤ 5 resends total. The realtime stream `0x88` is never echoed.
* **Read:** send one empty-body request frame, then collect the answer
  frames by **index** — the dongle sometimes repeats a packet (appending
  in arrival order is the OEM driver's own config-corruption bug), and the
  answer can be **shorter** than the block (the firmware drops the unused
  tail and the `5A A5` trailer over the radio).
* A sleeping keyboard answers nothing at all (not even echoes); the dongle
  is mute while the cable is plugged. Command `0x07` is the presence probe.

| Block | Write | Read | Argument |
|---|---|---|---|
| Key matrix | `0x01` | `0x41` | layer 0–3 |
| Per-key colours | `0x02` | `0x42` | colour group |
| Macros | `0x03` | `0x43` | **512-byte block number** |
| Config | `0x04` | `0x44` | — |
| Model (the `Psd`) | — | `0x05` | — |
| Presence | `0x07` | — | — |
| Palette | `0x09` | `0x49` | — |
| Battery | — | `0x4A` | — (percent in byte 0; the OEM reads this for the onboard profile — this family answers with the battery) |
| Realtime | `0x88` | — | 1 = frame, 2 = solid colour |

Keyboard-originated `0A` notification frames: data `02 01/02 00`
online/asleep, `05 pp xx` battery, `07 cc` config-saved.

## Blocks (identical on both connections)

Implemented in `SinoWealthCommand`.

**Config (128 B)** — read, modify, write back whole; trailer `5A A5` at
`0x7E`. Fields we own: `0x09` self-define flag, `0x0A` effect id (0 = off,
`0x15` = self-define), `0x18` sleep (30-second units, 0 = never),
`0x03` debounce (0–4 → 1–5 ms), the System-page fields
`0x0F` Win lock, `0x1B` host system (0 Windows, 1 Android, 2 Mac, 3 iOS)
— both **binary-derived only, never confirmed on hardware** — and
per-effect `0x3A+2(n−1)` = brightness 0–4 (bit 7 reverses effects 11/15/16)
and `0x3B+2(n−1)` = speed 0–4 (high nibble, **4 = fastest**) | palette slot
(0–6, or 7 = "colourful" random hue). Factory reset = write `FF FF` over
`0x38/0x39` (again binary-derived: that is where the OEM app's reset
button ends up; one real board additionally carried `80 FF` there).
Everything else is written back untouched.

**Palette (512 B)** — seven RGB colours per effect: effect *n*, slot *s* at
`21n + 3s`. Trailer `5A A5` at `0x1FA`. We write the user's colour into the
configured effect's slot 0 and select slot 0; `rainbow` selects slot 7
instead.

**Per-key colours (384 B)** — shown when effect `0x15` and config `0x09 = 1`.
Three planes of 126 bytes indexed by the same matrix number as the key
matrix: red `0x000`, green `0x07E`, blue `0x0FC`; the rest zero, trailer
`5A A5` at `0x17E`. Reads come back short (27 of 28 packets — the unused
end and trailer are simply left out, like the matrix's 36 of 37); writes
re-seal. The studio's Self-define paints this block straight from the
keyboard preview. Its brightness is its own config byte, `0x75 + colour
group` (0–4), which `ApplyRgb` sets alongside the effect.

**Matrix (512 B/layer)** — 4-byte records indexed by the matrix/light
number (the `KB.ini [KEY]` last column; on the F99 the `Esc` is 0, `Tab` 2,
`A` 9, …). Trailer `5A A5` at `0x1FE`. The remap layer we write uses:

```
00 mods 00 key      key output (HID usage)
03 mode count id    macro: mode 1 × count, 2 while held, 4 until key;
                    id = macro directory index
```

All-zero **disables** a key (unlike the Ajazz table, where it means
"default") — restoring a key means writing its identity record
`00 00 00 own-code`, so the shared `SendKeyRemapAsync` needs the
cleared-keys list with each key's own HID code; keys not mentioned in the
table keep whatever the board returned.

**Macros (≤ 4096 B)** — directory of `u16LE (address, size)` pairs (entry
0's address doubles as the directory length → self-describing), then per
macro: name-length byte, UTF-16LE name (≤ 30 chars — this family really
stores names), then 4-byte events
`release<<7 | type<<4 | delay>>16, delay_hi, delay_lo, code` with types
1 key / 2 mouse button (bit 0 L, 1 R, 2 M) and the delay counted **after**
the event. 32 slots max (the driver refuses beyond buffer id 0x20). Wired
writes the image in one block; the radio streams 512-byte blocks with the
block number as argument.

## Effects (F99 set)

Hardware ids from the vendor table (`KB.ini LedOpt*`, names from its
`text.xml`). `KB.ini LedMask=0x22120` hides 6/9/14/18 — the firmware has no
code for 6/9/14 and 18 lands in self-define mode. `RgbConfig`'s shared
names map like this (`GetEffectCode(…, SinoWealth)`):

| Code | Vendor name | Effect enum |
|---|---|---|
| 0 | OFF | `LedOff` |
| 1 | Fixed_on | `Static` |
| 2 | Respire | `Breath` |
| 3 | Rainbow | `Spectrum` |
| 4 | Flash_away | `FlashAway` |
| 5 | Raindrops | `Rain` |
| 7 | Ripples_shining | `Ripples` |
| 8 | Stars_twinkle | `Stars` |
| 10 | Retro_snake | `RetroSnake` |
| 11 | Neon_stream | `NeonStream` |
| 12 | Reaction | `Reaction` |
| 13 | Sine_wave | `Wave` |
| 15 | Rotating windmill | `Windmill` |
| 16 | Colorful waterfall | `Waterfall` |
| 17 | Blossoming | `Blossoming` |
| 21 | Self-define | per-key colours: config `0x09 = 1` + the 384-byte block (see below) |

Brightness: the family has five steps (0–4 = 0…100 %); the repo's sixth
("full") collapses onto the top. Speed is inverted relative to the repo
enum (wire 4 = fastest, so `Speed.Fastest` → 4).
