# System commands

## Response level + sleep timer (`0x17`)

These two settings **share one command and one payload register**, so they are
always written together in a single packet. Standard family (AK980 confirmed).

Session: `START` → `CMD(kind=0x17, sub=0x01, arg=0x01)` → `DATA` → `SAVE`.

DATA payload (65-byte buffer offsets):

```
buf[2]  = 0x01
buf[7]  = response level   (1–5)
buf[9]  = sleep timer      (0–3)
buf[63] = 0xAA
buf[64] = 0x55
rest    = 0x00
```

### Response level (input latency / debounce)

| Value | Latency (wired) |
|---|---|
| 1 | 2–3 ms (fastest) |
| 2 | 5–6 ms |
| 3 | 10–12 ms |
| 4 | 13–14 ms |
| 5 | 17–18 ms (slowest) |

### Sleep timer

| Value | Meaning |
|---|---|
| 0 | Never |
| 1 | 1 minute |
| 2 | 5 minutes |
| 3 | 30 minutes |

Because the two settings travel in one packet, you can't change one without
resending the other; read the current pair and rewrite both.

## Time sync (`0x28`)

Writes the host's local time to the keyboard's clock (drives on-screen clocks /
time-based effects). Standard family.

Session: `START` → `CMD(kind=0x28, arg=0x01)` → `DATA`.

DATA payload (65-byte buffer offsets):

```
buf[2]  = 0x01
buf[3]  = 0x5A           fixed marker
buf[4]  = year % 100     (2-digit)
buf[5]  = month          (1–12)
buf[6]  = day            (1–31)
buf[7]  = hour           (0–23)
buf[8]  = minute         (0–59)
buf[9]  = second         (0–59)
buf[63] = 0xAA
buf[64] = 0x55
rest    = 0x00
```

Local time is sent as-is (no timezone field) — the keyboard takes the wall
clock of whatever machine sends it.
