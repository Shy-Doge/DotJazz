# Attack Shark mouse protocol (ControlHub)

Reverse-engineered from the vendor's WebHID app (`https://controlhub.top/AttackShark/`,
app bundle v1.2.0) plus its `cfg.json`/`sensor.json` device databases. Cross-checked
against the Windows app (`ATTACK  SHARK MOUSE HUB.exe` + `HIDUsb.dll`, both analyzed
in Ghidra; exports of `HIDUsb.dll` mirror the same command set) and the device's HID
report descriptor. **Verified against hardware** (Attack Shark R11 Ultra, cid 124 /
mid 3, firmware v3.01 + dongle v2.02, wired via 2.4 GHz 8K dongle): identify, online
check, battery, versions, profile, full 256-byte config read, DPI color write
(confirmed on the LED and by flash re-read) all behave exactly as described below.

Target device: Attack Shark mouse, VID `0x3554` (`Compx`), PIDs:

| Mode | PIDs |
|---|---|
| wireless/dongle | `0xFB43`, `0xFB44`, `0xF517`, `0xF50D`, `0xF510` |
| wired | `0xF5F6`, `0xF515`, `0xF50E`, `0xF516` |

The mouse exposes 3 HID collections. The control interface is the one on usage page
`0xFF02`, which has **input and output report ID 8, 16 bytes of data each** (the WebHID
code selects the collection by exactly this property). On Linux (wired, `3554:FB44`)
that is `hidraw6`; `hidraw5` is the standard mouse collection, `hidraw7` a boot-keyboard
collection (LEDs etc.).

## Packet format

All communication uses report ID `8`. Commands are 16 bytes (the driver pads to the
report size with zeros; the trailing zeros are irrelevant):

```
b0   command (see below)
b1   0
b2-3 argument, big-endian u16 (flash offset for Read/WriteFlashData)
b4   payload length (mouse). On keyboards the type flag 0x80 is OR-ed in here.
b5.. payload (or flash data)
b15  checksum
```

Checksum (verified consistent for every request type in the JS):

```
csum = (85 - 8 - sum(b0..b14)) & 0xFF     // 85 = 0x55, 8 = report id
```

i.e. `report_id + sum(b0..b15) == 85`.

Replies arrive as input reports with the same ID 8 (and as unsolicited
`StatusChanged` notifications). Byte 1 of a reply is the status (0 = OK; the driver
treats 1 as ack-no-data). Bytes 0.. of the reply echo the request header, payload
starts at b5. The JS retries each request up to 5 times comparing echo bytes.

## Commands (`Ve`)

| Code | Name | Request payload | Reply |
|---|---|---|---|
| 1 | `EncryptionData` | 8 random bytes | b9=cid, b10=mid, b11=connection type |
| 2 | `PCDriverStatus` | 1 byte | — |
| 3 | `DeviceOnLine` | — | b5=online (0/1), b6..8=24-bit mouse address (MSB first: addr[2]=b6, addr[1]=b7, addr[0]=b8) |
| 4 | `BatteryLevel` | — | b5=level%, b6=charging (1=yes), b7..8=voltage mV BE; alt form: b9=1 ⇒ level=b10 |
| 5 | `DongleEnterPair` | b5..7: 0,0,cid | starts pairing; then poll `GetPairState` |
| 6 | `GetPairState` | — | b5=status (1=pairing,2=fail,3=ok), b6=seconds left |
| 7 | `WriteFlashData` | b2..3=BE offset, b4=len, b5..=data (≤10 B) | writes config flash (see layout) |
| 8 | `ReadFlashData` | b2..3=BE offset, b4=chunk len (≤10) | b2..3=offset echo, b4&0xF=len, b5..=data |
| 9 | `ClearSetting` | b4=0 | factory reset; device re-enumerates |
| 10 | `StatusChanged` | unsolicited | b5/b6=change bitmasks (full table below), b13/b14=magnetic switch travel |
| 14 | `GetCurrentConfig` | — | b5 = current profile index (missing ⇒ device has no profiles) |
| 15 | `SetCurrentConfig` | b5=profile index | — |
| 18 | `ReadVersionID` | — | b5.major, b6.minor (minor displayed in hex: `v{b5}.{b6:02x}`) |
| 20/21 | `Set/Get4KDongleRGB` | b5=mode, b6..8 c1, b9..11 c2, b12..14 c3 | same echo |
| 22/23 | `Set/GetLongRangeMode` | b5=0/1 | b5 |
| 24/25 | `Set/GetDongleRGBBarMode` | b5=mode, b6..8 color, b9 speed, b10 bright, b11 time | same echo |
| 29 | `GetDongleVersion` | — | b5/b6 as `ReadVersionID` |
| 44/45 | `Set/GetDongle3RGBMode` | 3 mode bytes at b5..7 | same echo |
| 47 | `GetChargingBaseVersion` | — | version |
| 91 | (firmware) device-state ack `0x5B` | OTA only | |
| 176–183 | music-light commands | | not needed for v1 |

Connection type (`EncryptionData` reply b11): 0=wireless 1K, 1=wireless 4K,
2=wired 1K (max 1000Hz), 3=wired 8K, 4=wireless 2K, 5=wireless/8K, 6=charging base.

## Connection init sequence

1. open the control collection
2. `EncryptionData` with 8 random bytes → learn `cid`/`mid`/`type`. `cid` selects the
   device profile from the vendor DB (`cfg.json`); our mouse: **cid 124**
   (`sensor=3950/PAW3395`, MCU NRF52833, 5 keys, `maxDpi=42000`, `debounce` max 15).
3. `DeviceOnLine` (wireless: mouse must be online through the dongle)
4. `ReadFlashData` 0..256 in 10-byte chunks → config image
5. `ReadVersionID`, `BatteryLevel`, `GetCurrentConfig`, `GetLongRangeMode`
6. shortcut (offset 256, 32 B/key) and macro (offset 768, 384 B/key) regions on demand

## Config flash layout (first 256 bytes + regions)

Stored as small fields; 2-byte fields are `[value, 85 - value]`, 4-byte fields carry a
4th checksum byte `nt(data)` — reading validates `(sum(field) & 0xFF) == 85`.

| Offset | Size | Meaning |
|---|---|---|
| 0 | 2 | Report rate — encoded: `n = 1000/hz` for hz≤1000 (`1,2,4,8` = 1000/500/250/125), `n = hz/1000*16` above (2K=32, 4K=64, 8K=128); decode inverse |
| 2 | 2 | DPI stage count |
| 4 | 2 | Active DPI stage index |
| 6 | 2 | Wheel debounce (bounce) time ms |
| 8 | 2 | Key operation flags: 1=left long-press DPI?, 2=right…, 4=key type, 128=combo switch DPI |
| 10 | 2 | LOD (lift-off distance) |
| 12 + 4e | 4 | **DPI stage e**: `[x_raw, y_raw, (xhi<<2)\|(yhi<<6)\|exX\|(exY<<4), csum]` — see DPI encoding |
| 44 + 4e | 4 | DPI stage e indicator color: `[r, g, b, csum]` |
| 76,78,80,82 | 2 | DPI LED: effect mode, brightness, speed, state |
| 96 + 4k | 4 | **Key k function**: `[type, param_hi, param_lo, csum]` — but for type 10 (DPI lock) the param is LE and range-table encoded (`dpi/50 - 1`, vendor `ns()`); key function `type` enum below. Button indices: 0=LMB, 1=RMB, 2=MMB, 3=back, 4=forward (from cfg.json `keys[]`) |
| 160 | 2 | Mouse light mode (0=off…) |
| 161 | 3 | Light color RGB |
| 164,165 | 2 | Light speed, brightness (0..9) |
| 167 | 2 | Light state |
| 169 | 2 | Button debounce ms |
| 171 | 2 | Motion sync |
| 173 | 2 | Sleep time |
| 175 | 2 | Angle snap |
| 177 | 2 | Ripple control |
| 179 | 2 | Moving-off light |
| 181 | 2 | Performance state |
| 183 | 2 | Performance value |
| 185 | 2 | Sensor mode |
| 189 | 2 | Angle tune (signed −128..127) |
| 191 | 2 | Angle tune state |
| 200 | 5 | **Profile** (Configuration N): `[profile, motorIndex, ?, ?, csum]` — 5-byte checksum; mirrors `GetCurrentConfig`/`SetCurrentConfig`. Every profile owns a full config image |
| 225 | 2 | Sensor FPS 20K mode |
| 227 | 2 | Wheel debounce |
| 229 | 2 | Debounce release time |
| 233–249 | 2 | magnetic-switch trigger params (not on this model) |
| 256 + 32k | 32 | Shortcut for key k: `[count, then per key: [mod<<4? type, code_lo, code_hi]]` (3 B/entry, count/2 entries…) |
| 768 + 384k | 384 | Macro for button k: `[nameLen ≤30, name UTF8 ×30, count ≤70, then 5 B/step: [flags, key_lo, key_hi, delay_hi, delay_lo], csum]`. flags: `bit7..6==2`⇒release else press; low nibble = key type (below). value little-endian, **delay big-endian**. csum = `85 - (sum(count..last step) & 0xFF)` |

### Macro step key types (low nibble of the flags byte)

0 = modifier (value = HID mod bit LCtrl 1 / LShift 2 / LAlt 4 / LWin 8 / RCtrl 16 / RAlt 64 / RWin 128)
· 1 = key (value = HID usage) · 4 = mouse button (1 L / 2 R / 4 M / 8 back / 16 fwd) · 7 = app menu.
Loop mode does **not** live in the slot — it is the low byte of the button's KeyFunction
param (`(button << 8) | loop`): 253 = until pressed again, 254 = until released,
255 = until any key, else a fixed repeat count 1..250. Implemented in `MouseMacro.cs`.

Regions beyond 256 are read/written through the same `Read/WriteFlashData` commands.

## Key function types (`fs`)

0 disable · 1 mouse button (value = HID button bitmask `0x0100/0x0200/0x0400/0x0800/0x1000`)
· 2 DPI switch (`0x0100`=cycle, `0x0200`=DPI+, `0x0300`=DPI−) · 3 wheel tilt (`0x0100` left, `0x0200` right)
· 4 fire key · 5 shortcut (see 256) · 6 macro index (see 768)
· 7 report-rate switch · 8 light switch · 9 profile switch · 10 DPI lock (DPI 100..1200, see above)
· 11 wheel up/down · 12 turn-around assist

Media/browser/launcher keys in the vendor picker are type 5 (shortcut) with consumer-page
HID codes (`0x00CD` play/pause …) — the shortcut record at offset 256 holds the combo.

## DPI encoding (PAW3395, cid 124; from `sensor.json`)

`range = [{min:50, max:30000, step:50, DPIex:0}, {min:30100, max:60000, step:100, DPIex:17}]`

Encode (dpi → field): if 30100 ≤ dpi: `val = dpi/100 - 1`, `ex = 17`; else
`val = dpi/50 - 1`, `ex = 0`. `val` is 10-bit: `[val&0xFF, …, ((val>>8)&3)<<2 …]` with
ex bit in bit0 (X) / bit4 (Y) of byte 2.
Decode: `dpi = (val + 1) * 50`, and if the `ex` bit0 is set also `*2`.
Verified round-trip: 42000 → val 419 (0x1A3) → bytes `[0xA3, …, 0xD5, csum]` → 42000.
Other sensors differ (each has its own range table in `sensor.json`; 3955/XM uses a
6-byte-per-stage block at offset 6912 instead).

## Vendor software on this machine (reference)

- Windows app: `~/.var/app/com.usebottles.bottles/data/bottles/bottles/Aerochat/drive_c/Program Files (x86)/ATTACK  SHARK MOUSE HUB/`
  (Qt5 GUI + `HIDUsb.dll` SDK, 251 exports; Ghidra project at `/tmp/opencode/ghidra_as`)
- Its `usersetting/Config.ini` shows the same cid/mid/PIDs (base64-obfuscated strings).
- `driver_sensor.h` (shipped next to the EXE) is the firmware-side sensor header with
  per-sensor DPI register tables (3335/3395/3950/…) — useful reference for raw encodings.
- Firmware upgrade files: `bin/Dongle-3554-FB44-124-*.bin` (dongle FW for our exact
  vid/pid/cid — OTA protocol uses cmds 176/177 + 64-byte packets, not needed for v1).

## Hardware-verified behavior notes

- **Wireless sleep:** when the mouse has been idle it powers down while the
  dongle stays on the bus. `DeviceOnLine` then replies `online=0` and every
  command that needs the mouse itself (battery, version, flash) goes
  unanswered — only dongle-local ones (`EncryptionData` handshake,
  `GetDongleVersion`) still reply. Moving the mouse wakes it. DotJazz logs
  "mouse is sleeping" and applies config on the next poll once it answers.
- Writes are confirmed by re-reading the flash image (the device persists
  records immediately; no save/commit command needed).
- Unused DPI stage slots (beyond the declared stage count at offset 2) hold
  stale-but-checksummed data — cap stage decoding at the declared count.

## Open questions / TODO

- [x] Verify the protocol against the physical mouse (read + write, R11 Ultra).
- [x] `StatusChanged` change-bit meanings — decoded from the vendor `oninputreport`
      handler: **b5**: 1=active DPI (re-read `CurrentDPI`), 2=report rate,
      4=profile (re-read via `GetCurrentConfig`), 8=DPI effect, 32=body light,
      64=battery; **b6**: 1=LOD, 2=debounce, 4=motion sync, 8=flywheel,
      16=FPS20K. Each bit just re-reads the named flash field.
- [ ] `EncryptionData` nonce semantics (session key for dongle? benign for reads?)
- [ ] Firmware upgrade protocol (cmds `0xB0`/`0xB1`, state `0x5B`/`0x5A`) — later.
- [x] Macro semantics — done: per-button slots, key tables and loop modes reversed
    and implemented (`MouseMacro.cs`, editor in the studio Macros panel). Shortcut
    (offset 256) full consumer-code table still pending its own editor.
- [ ] WebHID studio support: Chrome exposes one `HIDDevice` per interface with
    several vendor collections; the `usagePage` heuristic in `webhid.js` picks
    the first vendor page, which happens to match (`FF05`) — but report-ID-based
    collection selection would be more honest. Also add `3554` to the studio's
    device filter.
