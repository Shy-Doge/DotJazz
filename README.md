# DotJazz

**▶ Try it in your browser: [DotJazz Studio](https://shy-doge.github.io/DotJazz/)**
— the web configurator, no install (Chrome or Edge only; needs WebHID).

Reverse-engineered **Ajazz keyboard protocols in C#** — RGB effects, key remapping,
on-board macros, response level / sleep timer, time sync, battery readout, and GIF
upload to the small status screens some models carry — plus **Attack Shark mouse
support** (the ControlHub protocol behind their vendor hub: DPI, report rate,
battery, LED). No official SDK, no vendor software: every byte here was derived
from USB traffic captures, vendor web apps and binaries (incl. Ghidra passes over
the AK980 driver), and cross-checked against real hardware.

The repo ships three things:

| Component | What it is |
|---|---|
| **`DotJazz.Core`** | The actual project: protocol implementation, keyboard models, GIF→RGB565 conversion, TOML config. Backend-agnostic — it talks to HID through small interfaces. |
| **`DotJazz` (CLI)** | Console app on the native HidSharp backend. Applies `config.toml` (with hot reload) and uploads GIFs (`DotJazz gif anim.gif`). |
| **`DotJazz.Blazor`** | A browser studio (Blazor WASM + WebHID). Its reason to exist is to prove `DotJazz.Core` is genuinely backend-agnostic: **the same Core code runs unmodified in the browser**, driving the keyboard through `navigator.hid` instead of HidSharp. |

```mermaid
flowchart LR
    HS["DotJazz.HidSharp<br/>(native USB backend)"] --> CORE["DotJazz.Core<br/>protocols · keyboard models<br/>GIF → RGB565 · TOML config"]
    WH["DotJazz.WebHid<br/>(browser WebHID backend)"] --> CORE
    CORE --> CLI["DotJazz CLI<br/>config.toml + hot reload"]
    CORE --> BLZ["DotJazz.Blazor<br/>browser studio (WASM)"]
```

## Supported keyboards

> ⚠️ **Verification status:** implementations exist for every model below and
> they should all work, but everything has **only been confirmed on real
> hardware for the AK980 Pro — wired (USB cable) and over the 2.4 GHz
> dongle**. The others are built from USB captures and the vendor layout
> file — treat them as likely-working, not proven.

The AK980 Pro is **one keyboard with three ways to talk to the PC** — a
physical switch selects **USB cable**, **2.4 GHz dongle**, or **Bluetooth**.
They enumerate as different devices — and on the dongle the keyboard even
speaks a **different protocol family** (short checksummed "category" frames
instead of the wired `04`-protocol session, which the dongle answers
locally) — hence separate entries below. Both the cable and the dongle are
confirmed; over radio GIF upload is impossible (33-byte frames), everything
else works, including battery.

| Model | Connection | VID:PID | Usage page | Protocol | RGB | Remap | Macros | Resp. level | GIF screen | Battery | Verified |
|---|---|---|---|---|---|---|---|---|---|---|---|
| AK980 Pro | USB cable | `0C45:8009` | `FF13` (+ aux `FF68`) | Standard | ✅ | ✅ | ✅ | ✅ | 240×135, 140 frames | — | ✅ |
| AK980 Pro | 2.4 GHz dongle | `0C45:FEFE` | `FF60` | Radio categories | ✅ | ✅ | ✅ | ✅ | — (no, over radio) | ✅ | ✅ |
| AK980 Pro | Bluetooth | — | — | — | — | — | — | — | — | — | ❌ (not implemented) |
| AK820 | USB | `320F:505B` | `FF1C` | Direct | ✅ | — | — | — | 320×240 | — | ❌ |
| AK35I | USB | `0C45:8009` | `FF13` | Standard | ✅ | — | — | — | — | — | ❌ |
| F75 Max | USB | `0C45:800A` | `FF13` | Standard | ✅ | — | — | — | — | — | ❌ |
| AULA F99 | USB cable | `258A:010C` | `FF00` | SinoWealth | ✅ | ✅ | ✅ | — | — | — | ❌ |
| AULA F99 | 2.4 GHz dongle | `3554:FA09` | `FF02` | SinoWealth | ✅ | ✅ | ✅ | — | — | ✅ | ❌ |

The AULA F99 is **not** an Ajazz board — it's the SinoWealth "010C" family
(the vendor ships `OemDrv.exe` for it), a completely different block
protocol: no session, whole config/palette/matrix/macro blocks over 520-byte
wired feature reports or checksummed 20-byte radio frames
([docs/sino-protocol.md](docs/sino-protocol.md)). Several AULA models share
its USB ids, so it verifies its model over the wire before writing.

Adding a model = one small class declaring VID/PID, usage page and a feature
bitmask — see [docs/keyboards.md](docs/keyboards.md).

## Supported mice

Same CLI, same hot-reloaded `config.toml` — mice live in `[mice.<id>]` tables.
Mice speak the **ControlHub** protocol (the Attack Shark vendor hub / web app
protocol, reverse-engineered in [docs/mouse-protocol.md](docs/mouse-protocol.md)).

| Model | Connection | VID:PID | Protocol | Battery | DPI | Report rate | Light | Verified |
|---|---|---|---|---|---|---|---|---|
| Attack Shark R11 Ultra | 2.4 GHz / wired | `3554:FB44` (also FB43/F517/F50D/F510/F5F6/F515/F50E/F516) | ControlHub | ✅ | ✅ stages + colors | ✅ 125–8000 Hz | ✅ | ✅ |

The R11 Ultra class covers every ControlHub mouse with the vendor's cid 124
profile (PAW3395 sensor, up to 42000 DPI); the cid read during the handshake
identifies the actual variant and is logged if it differs.

Wireless note: when the mouse sleeps (idle), only the dongle answers — DotJazz
logs "mouse is sleeping" and applies your config on the next poll once you
move it.

## Quick start — CLI

```bash
cd DotJazz
dotnet build -c Release
cp config.example.toml config.toml   # edit to taste
dotnet run --project DotJazz -c Release
```

The app applies your `[keyboards.<id>]` settings and then hot-reloads
`config.toml` on change — no restart needed. To push an animation to a
keyboard with a screen:

```bash
dotnet run --project DotJazz -c Release -- gif /path/to/animation.gif
```

**Linux:** HID access needs `rw` on `/dev/hidrawN`. Either run as root or add
a udev rule that grants the active desktop session access:

```
# /etc/udev/rules.d/70-dotjazz.rules
SUBSYSTEM=="hidraw", ATTRS{idVendor}=="320f", TAG+="uaccess"
SUBSYSTEM=="hidraw", ATTRS{idVendor}=="0c45", TAG+="uaccess"
SUBSYSTEM=="hidraw", ATTRS{idVendor}=="258a", TAG+="uaccess"   # AULA F99 wired
SUBSYSTEM=="hidraw", ATTRS{idVendor}=="3554", TAG+="uaccess"   # AULA dongle / Attack Shark mice
```

The file must sort **before** `73-seat-late.rules` (where seat handling
consumes the `uaccess` tag) — that's why it's `70-`, not `99-`. `uaccess`
grants the logged-in session via a logind ACL; a headless service without a
seat should keep running as root (or add a `MODE="0666"` variant).

```bash
sudo udevadm control --reload-rules && sudo udevadm trigger
```

## Quick start — browser studio

Chrome or Edge only (WebHID is not implemented in Firefox/Safari).

```bash
cd DotJazz
dotnet run --project DotJazz.Blazor
# open http://localhost:5000, click "Connect Device", pick your keyboard
```

Everything runs client-side — GIF decoding included. Nothing ever leaves the
browser except HID reports.

## Protocol documentation

The reverse-engineered wire format lives in [`docs/`](docs/README.md):

- [Conventions & overview](docs/README.md)
- [Standard protocol (framing)](docs/standard-protocol.md) — BEGIN/CMD/DATA/SAVE/FINISH + ACK
- [Direct protocol](docs/direct-protocol.md) — unframed writes (AK820)
- [SinoWealth protocol](docs/sino-protocol.md) — the AULA F99 family: 520-byte
  wired feature blocks, 20-byte radio frames, config/palette/matrix/macros
- [RGB](docs/rgb.md) — effect code tables, payload layout, speed inversion
- [Key remap](docs/key-remap.md) — the 0x11 table upload and slot math
- [Macros](docs/macros.md) — the on-board macro table: image layout, wired
  `04 19`/`04 15` flow, radio `09 1C` chunks, keymap trigger records
- [GIF upload](docs/gif-upload.md) — RGB565 frames over the aux collection
- [System commands](docs/system-commands.md) — response level, sleep timer, time sync,
  battery, and the **2.4 G "category" protocol** (the dongle's whole frame set)
- [Keyboards & registry](docs/keyboards.md) — model matrix, matching, adding models
- [`rgb-keyboard-ak980.xml`](docs/rgb-keyboard-ak980.xml) — vendor layout file the
  key-index mapping was transcribed from

## License

MIT — see [LICENSE](LICENSE). Third-party dependencies and the vendored
vendor layout file are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Disclaimer

This is unofficial, reverse-engineered tooling, confirmed on an AK980 Pro
(wired and 2.4 GHz dongle) only — other models are implemented from
captures but unproven.
Sending undocumented HID reports to any device always carries some risk.
Use at your own risk; and don't blame the keyboard if a firmware update
changes everything.
