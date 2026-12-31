# System commands

Response level, sleep timer, time sync, and battery below are **wired
(Standard family)**; the 2.4 G dongle uses its own frame set for the same
settings, documented at the bottom of this file.

## Response level + sleep timer (`0x17`)

These two settings **share one command and one payload register**, so they are
always written together in a single packet. Standard family (AK980 confirmed).

Session: `START` → `CMD(kind=0x17, sub=0x01, arg=0x01)` → `DATA` → `SAVE`.

DATA payload (65-byte buffer offsets):

```
buf[2]  = 0x01
buf[3]  = 1 → disable Alt+Tab   ┐
buf[4]  = 1 → disable Alt+F4    │ vendor System-page checkboxes
buf[5]  = 1 → disable Win key   ┘
buf[6]  = fn switch (0 momentary, 1 toggle)
buf[7]  = response level   (1–5)
buf[9]  = sleep timer      (0–3)
buf[63] = 0xAA
buf[64] = 0x55
rest    = 0x00
```

Bytes 3..6 come from the vendor binary (Ghidra `FUN_00414020`: three
`GetCheck` results + the `fn_switch` config value land there right before
the level/sleep pair). Note the vendor's own DB key names are swapped
relative to the wire: its builder writes the DB `sleep_time` value into
the byte the captures prove is the **response level** slot, and vice
versa. The captures rule; the bytes above describe what the firmware
does, not what the vendor's SQLite calls it.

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

## Battery level (power command `0x20`, sub `0x01`) — AK980 Pro wireless

Reversed with Ghidra from the vendor Windows app (`DeviceDriver.exe`
FUN_004358c0 + the generic transaction helper FUN_0044f5f0). Unlike effect
writes this is a standalone request/reply — no `0x18` session, no `SAVE`.

Request (65-byte buffer, same framing as all keyboard traffic):

```
buf[1]  = 0x20          (power category)
buf[2]  = 0x01          (battery sub-command)
buf[32] = checksum      (plain byte sum of the whole request)
rest    = 0x00
```

The vendor's transaction helper then waits for a reply whose first three
bytes echo `request[1..3]` (20 retries, 10 ms apart) and copies it back:

```
reply[0] = 0x20
reply[1] = 0x01
reply[2] = 0x00
reply[3] = battery percent 1..100   (0 = no data; vendor clamps >100 to 100)
```

Semantics the vendor app applies, mirrored in `Ak980Wireless.ReadBatteryAsync`:

* Only polled in 2.4 G mode — wired the board charges and the byte is
  meaningless (vendor gates on the connection mode, FUN_004358c0 prologue).
* Polled once on connect and then at most every 15 s (GetTickCount gate).
* UI shows `min(percent, 100)`; a missing/zero reply keeps the previous icon.

Note: the byte-sum checksum at `buf[32]` is added by the vendor helper to
**every** request, not just this one; the firmware has never required it in
our captures, but it is included for fidelity.

## 2.4 G "category" protocol — AK980 Pro wireless

On the radio the AK980 speaks a **different command family** than on the
cable: the `04 18` StandardProtocol session (START/SAVE/FINISH) is answered
by the dongle itself and never reaches the keyboard. All settings travel as
short "category" frames — every one built by the vendor app through a
single transaction helper (FUN_0044f5f0):

* frame = `[00 reportID] [category] [sub] [payload…]`, zero-filled;
  a plain byte sum of the request is stamped at `buf[32]`, and only the
  first 33 bytes go on the wire (the checksum is the last byte).
* the helper writes **once**, then reads 33-byte reports until the
  firmware echoes `reply[0..2] == request[1..3]` (20 × 10 ms). The next
  command is never sent before this echo; unsynchronized bursts reset the
  board to factory. Writes are additionally paced by the delay from the
  vendor's config.xml (35–36 ms).
* frames `05 01`, `05 10`, `07 10` and `0C 10` carry the magic
  `AA 55` at bytes 18/19; `0F`, `03 04` and `20 01` do not.
* traffic flows on the dongle's **33-byte** vendor interface (MI_03).
  The 64-byte second FF60 node is dongle-local: it answers every write
  with a canned `0f 01 01 11`. `Ak980Wireless.OpenAuxStreamAsync` picks
  the right node by probing the OUT payload limit.

Known frame set (`CategoryCommand`):

```
05 10  RGB apply: 4=effect code (1..19, 20=LED off), 5..7=color,
       12=colorful, 13=brightness, 14=speed (0=slowest), 15=direction
07 10  system:    6=disable Alt+Tab, 7=disable Alt+F4, 8=disable Win,
       9=fn switch, 10=sleep time, 12=key response time
       (6..9 = the vendor's System-page checkboxes + fn behaviour,
       Ghidra FUN_00414290 — same builder we already copy.
       FIELD REPORT, AK980 Pro over 2.4 G: 7 (Alt+F4) and 8 (Win) take
       effect; 6 (Alt+Tab) and 9 (fn switch) did nothing on the user's
       board. The bytes are byte-for-byte the vendor's, and 7/8 landing
       right rules out an off-by-one, so this is firmware scope on the
       receiver, not a mapping error. Left wired exactly as the vendor
       does; do not "fix" the offsets.)
0C 10  time sync: 7=year-2000, 8=month, 9=day, 10=h, 11=m, 12=s, 14=weekday
03 04  per-key assignment: 3=light_index, 4=record type — 02 key
       (5=modifier bits, 6=target HID code; restore default = assign the
       key its own code; modifier targets: bit in byte 5, byte 6 = 0) or
       06 macro (5=slot, 6=mode, 7=count — see macros.md);
       the Fn tab uses 0d 04
09 1C  macro table upload: 28-byte chunks of the flash image
       (3=index, 2=1C or final-chunk byte count) — see macros.md
0F     global save/commit (vendor sends it only from its apply-all
       dispatch — per-action sends reset the board)
20 01  battery (see above)
```

Chunked senders also observed for other pages: `10 1C ×21` per-key color
table, `14 1C` GIF pages — with `10/12/14 10` terminators and `Sleep(2)`
between chunks.
