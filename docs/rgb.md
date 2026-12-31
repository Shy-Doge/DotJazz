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
buf[9]  = 1 → "RGB colour" (colourful — see below); 0 = the fixed RGB above
buf[10] = brightness       (0–5, raw)
buf[11] = 5 - speed        (INVERTED — see below)
buf[12] = direction        (0 = left→right, 1 = right→left)
buf[15] = 0xAA             marker pair (mid-payload, not the tail)
buf[16] = 0x55
rest    = 0x00
```

### RGB colour (the vendor's rainbow)

The vendor's own RGB page builder (Ghidra `FUN_0042b0a0`, fed from its
`t_light_data` table) writes the row's `colorful` column into `buf[9]`. Set,
the effect cycles hue across the board instead of holding one colour — this
is the vendor app's **Rolling + RGB colour** = left-to-right rainbow. The
studio's Rainbow swatch sets `Color.Rainbow`, which lands here (and on each
family's equivalent: Direct `buf[13]=0x01`, the radio apply frame byte 12,
SinoWealth palette slot 7). The RGB triple still rides at `buf[2..4]` (the
vendor sends the row's `color_value`, a COLORREF — the factory rows confirm
byte order R,G,B) but the board ignores it while the flag is set.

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

The vendor's own table (`text.xml`, extracted from `AULA F99 driver.exe`)
names these codes differently from the Ajazz list — the studio labels
effects per-protocol, so an F99 shows "Rainbow" (3), "Respire" (2),
"Fixed on" (1), "Raindrops" (5) etc. while an AK980 keeps its vendor's
words ("Spectrum" 8, "Breath" 7…). Same codes, the buyer's vocabulary.

| Effect | Code | Effect | Code |
|---|---|---|---|
| LED Off | 0 | Retro snake | 10 |
| Static | 1 | Neon stream | 11 |
| Breath | 2 | Reaction | 12 |
| Spectrum | 3 | Wave | 13 |
| Flash away | 4 | Windmill | 15 |
| Rain | 5 | Waterfall | 16 |
| Ripples | 7 | Blossoming | 17 |
| Stars | 8 | Self-define | 21 |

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

### Self-define (per-key colours, F99)

Effect 21 (`0x15`) shows a 384-byte block of per-key colours instead of
running an effect: three 126-byte planes (red at `0x000`, green at `0x07E`,
blue at `0x0FC`) indexed by the key's matrix number — the same numbering as
the key matrix, per model (the F99's is transcribed from KB.ini into
`DotJazz.Blazor/Models/AulaF99Layout.cs`). Showing needs config `0x0A = 0x15`
AND `0x09 = 1`; brightness for the block is its own byte, `0x75` (0–4).
The block writes `02`/reads `42` over the radio (`06`/`86` wired), group 0,
trailer `5A A5` at `0x17E` — real boards answer reads several packets short,
the tail and trailer simply missing (like the matrix). The studio paints
directly on the keyboard preview: click a key, it gets the picker colour.

## Color

`#rrggbb` → R, G, B bytes at the family's color offsets, or the rainbow flag
(each family has one: Standard `buf[9]`, Direct `buf[13]`, radio apply byte
12, SinoWealth palette slot 7). White (`#ffffff`) is the default.
