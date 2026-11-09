# RGB command

Sets effect, color, speed, brightness and direction in one shot. The payload
layout and even the effect codes differ between the two protocol families.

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
| Static | 1 | Rotating | 12 |
| Glittering | 4 | Explode | 13 |
| Falling | 5 | Launch | 14 |
| Colourful | 6 | Ripples | 15 |
| Breath | 7 | Flowing | 16 |
| Spectrum (rainbow) | 8 | Pulsating | 17 |
| Outward | 9 | Tilt | 18 |
| Scrolling | 10 | Shuttle | 19 |
| Rolling | 11 | | |

Codes 2 and 3 are unused/unconfirmed.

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

(Static and Breath both map to 5 on Direct — a quirk of the vendor mapping.)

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
