# Direct protocol (unframed)

Used by the AK820 (`CommunicationFormat.Direct`), and probably by the other
non-LCD-generation boards. There is **no session**: each command is one
self-contained 65-byte write. No START, no CMD header, no SAVE, no ACKs.

> "Direct" describes the framing only. The AK820 still physically writes with
> `SET_REPORT` like everyone else — it's the message structure that differs.

## RGB — the one confirmed command

A single write:

```
buf[0]  = 0x04    marker (note: offset 0 here, unlike Standard where buf[0] is report ID)
buf[1]  = 0x2A    fixed
buf[2]  = 0x3D    fixed
buf[3]  = 0x06    fixed
buf[4]  = 0x1D    fixed
buf[9]  = effect code      (Direct table — see rgb.md)
buf[10] = brightness       (0–5, raw)
buf[11] = speed            (0–5, NOT inverted, unlike Standard)
buf[12] = direction        (0 = left→right, 1 = right→left)
buf[13] = 0x01             rainbow flag (instead of RGB, when rainbow)
buf[14] = R                color (when not rainbow)
buf[15] = G
buf[16] = B
rest    = 0x00
```

Note the payload offsets are shifted +1 relative to the Standard DATA payload
because the five-byte `[04 2A 3D 06 1D]` header occupies the front.

## Everything else

Response level, sleep timer, time sync and key remap have **not been captured**
for the Direct family. The code deliberately throws `NotImplementedException`
instead of guessing — if you have pcap captures of an AK820 (or similar) doing
these, contributions are welcome.
