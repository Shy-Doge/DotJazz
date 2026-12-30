# RGB command

Sets effect, color, speed, brightness and direction in one shot. The payload
layout and even the effect codes differ between the protocol families; the
2.4 G radio's `05 10` apply frame is documented in
[system-commands.md](system-commands.md).

## Standard family (AK980, AK980 Wireless, AK35I, F75 Max)

Session: `START` → `CMD(kind=0x13, arg=0x01)` → `DATA` → `SAVE`.

DATA payload (65-byte buffer offsets):

```
buf[1]  = effect code      (Standard table below)
buf[2]  = R
buf[3]  = G
buf[4]  = B
buf[10] = brightness       (0–5, raw)
buf[11] = 5 - speed        (INVERTED — see below)
buf[12] = direction        (0 = left→right, 1 = right→left)
buf[15] = 0xAA             marker pair (mid-payload, not the tail)
buf[16] = 0x55
rest    = 0x00
```

Rainbow is **not** supported on the Standard family — the code throws
`NotSupportedException`. (On the AK980 the equivalent look is the `Spectrum`
effect.)

### Standard effect codes

| Effect | Code | Effect | Code |
|---|---|---|---|
| Static | 1 | Rolling | 11 |
| SingleOn | 2 | Rotating | 12 |
| SingleOff | 3 | Explode | 13 |
| Glittering | 4 | Launch | 14 |
| Falling | 5 | Ripples | 15 |
| Colourful | 6 | Flowing | 16 |
| Breath | 7 | Pulsating | 17 |
| Spectrum | 8 | Tilt | 18 |
| Outward | 9 | Shuttle | 19 |
| Scrolling | 10 | LED Off | 20 |

This table is the vendor's own effect list, which is ordered by wire code — so the
two columns are simply codes 1–10 and 11–20. `SingleOn` keeps the board dark and
lights one key on press, fading out; `SingleOff` is its inverse. `LED Off` is a
mode, not brightness 0.

## Direct family (AK820)

Single unframed write — see [direct-protocol.md](direct-protocol.md) for the
header. Effect/brightness/speed/direction/color live at different offsets and
speed is **not** inverted. Rainbow **is** supported (`buf[13] = 0x01`).

### Direct effect codes

| Effect | Code | Effect | Code |
|---|---|---|---|
| Corrugated | 1 | Roll | 12 |
| Cloud | 2 | Wave | 13 |
| Serpentine | 3 | Cartoon | 14 |
| Spectrum | 4 | Rain | 15 |
| Static / Breath | 5 | Scan | 16 |
| Reaction | 7 | Surmount | 17 |
| Ripples | 8 | Speed | 18 |
| Traverse | 9 | | |
| Stars | 10 | | |
| Flowers | 11 | | |

(Static and Breath both map to 5 on Direct — a quirk of the vendor mapping.
Code 6 is unused/unconfirmed: no vendor effect list has been found for this family.)

## SinoWealth family (AULA F99)

Different in kind — there is no RGB *command* at all: the setting lives in
the 128-byte config block and the 512-byte palette block, which are read,
patched and written back whole ([sino-protocol.md](sino-protocol.md)).
Per-effect brightness/speed live in their own two bytes (`0x3A/0x3B + 2·(id−1)`)
and the color is a palette entry, not a payload byte.

### SinoWealth effect codes (F99 set)

| Effect | Code | Effect | Code |
|---|---|---|---|
| LED Off | 0 | Retro snake | 10 |
| Static | 1 | Neon stream | 11 |
| Breath | 2 | Reaction | 12 |
| Spectrum | 3 | Wave | 13 |
| Flash away | 4 | Windmill | 15 |
| Rain | 5 | Waterfall | 16 |
| Ripples | 7 | Blossoming | 17 |
| Stars | 8 | | |

(Brightness on this family is **0…4**, the repo's `Full` collapses onto 4;
speed is 0…4 with **4 = fastest**, i.e. inverted like Standard but on five
steps. `Spectrum` doesn't write a colour — it selects the palette's
"colourful" slot 7; any other colour goes into the effect's palette slot 0.)

## Speed inversion (the classic trap)

`Speed` is defined fastest→slowest as `0…5`. On the **Standard** wire the byte
is written as `5 - speed`; on **Direct** it's written raw. So "fastest" is
wire-byte `5` on Standard but `0` on Direct. The UI slider is flipped so
right = fast regardless of family.

## Brightness

`0…5` = Lowest, Low, Medium, High, Highest, Full. `Full` (5) is the hardware's
100% step; `Highest` (4) tops out around 80%. Written raw on both families.

## Color

`#rrggbb` → R, G, B bytes at the family's color offsets, or the rainbow flag
(Direct only). White (`#ffffff`) is the default.
