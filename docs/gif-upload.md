# GIF upload to the status screen

Wired connection only — the 2.4 G radio's 33-byte frames can't carry LCD
images (the vendor app doesn't offer it there either).

Keyboards with a small display (AK980: **240×135**, up to **140 frames**;
AK820: 320×240) can play an animation stored on the device. There is no image
format on the wire — the host decodes the GIF and streams **raw RGB565
bitmaps**, frame after frame, into the display's framebuffer.

## Pixel format

**RGB565, little-endian**, 2 bytes per pixel:

```
value = ((R >> 3) << 11) | ((G >> 2) << 5) | (B >> 3)
byte0 = value & 0xFF
byte1 = value >> 8
```

One frame = `width × height × 2` bytes (240×135 → 64 800 bytes), no per-frame
header or separator. Frames are concatenated back-to-back.

## Image preparation (host side)

For each frame:

1. Resize to fit the screen preserving aspect (Lanczos3), centered.
2. Pad the surrounding area (and the rounded corners) with black.
3. Composite onto black (RGB565 has no alpha) and convert RGBA → RGB565
   little-endian.

Frame count is capped at the screen's `MaxGifFrames`.

The source can be any format ImageSharp decodes — GIF, PNG, JPEG, BMP, TIFF,
WebP. A still image is simply a one-frame payload with a nominal delay, which
the keyboard holds.

## Payload layout

The whole upload is one contiguous byte stream:

```
[ 256-byte header ][ frame 0 ][ frame 1 ] … [ 0xFF padding to chunk boundary ]
```

### Header (256 bytes)

```
byte 0        frame count (1–255)
bytes 1..N    per-frame delay, in units of 2 ms (min 1, max 255)
rest          0xFF
```

So a 3-frame animation uses bytes 0–3 and pads 4–255 with `0xFF`. The whole
stream is padded with `0xFF` up to a multiple of the chunk size.

## Transport

Two collections are involved on the AK980:

- **Main collection** (usage page `FF13`) — control messages, via feature
  reports like the rest of the Standard protocol.
- **Aux collection** (usage page `FF68`) — the bulk pixel data, via raw
  interrupt OUT writes. `OpenAuxStreamAsync` finds and opens it.

Chunk size is **4096 bytes**. Sequence:

```mermaid
sequenceDiagram
    participant H as Host
    participant M as Main collection<br/>(FF13, feature reports)
    participant A as Aux collection<br/>(FF68, interrupt OUT)
    H->>M: START
    M-->>H: ACK
    H->>M: IMAGE_CFG [04 72 03 … chunkCount]
    M-->>H: ACK
    loop for each 4096-byte chunk
        H->>A: DATA chunk (raw write)
        A-->>H: read (drain acknowledgement)
    end
    H->>M: SAVE
    M-->>H: ACK
    Note over H,M: NO FINISH — sending 04 F0 here<br/>breaks animation persistence
```

`IMAGE_CFG` carries the total chunk count little-endian at `buf[9]` (low) and
`buf[10]` (high).

The per-chunk read drains the device's acknowledgement; its content isn't
inspected.

## Do NOT send FINISH

After SAVE the session ends **without** the `0xF0` FINISH message. Sending
`04 F0` here breaks animation persistence on the device — the upload appears to
work but the GIF is gone after power cycle. This is the one place the Standard
lifecycle is deliberately truncated.
