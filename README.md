# DotJazz

![DotJazz Studio — AK980 Pro connected, RGB Effects panel open with the colour swatch bar](assets/screenshot.png)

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

## Supported devices

Confirmed on real hardware: the **AK980 Pro** — USB cable *and* 2.4 GHz
dongle — and the **AULA F99** over its 2.4 GHz dongle (RGB, key remaps,
macros all confirmed on a community board). Also implemented, from USB
captures and vendor layout files: the **AK820**, **AK35I** and **F75 Max**,
the F99's wired sibling, and Attack Shark mice (R11 Ultra class,
confirmed).

The AK980 Pro is one keyboard with three connections — cable, 2.4 GHz
dongle, Bluetooth — and the dongle even speaks a different protocol family
(short checksummed category frames the dongle answers locally). The AULA F99
is not an Ajazz board at all: it's the SinoWealth block protocol (whole
config/palette/matrix/macro blocks, model verified over the wire before any
write).

Full model matrix — VID:PID, usage pages, per-feature support — lives in
**[docs/devices.md](docs/devices.md)**.

## Mice

**Attack Shark** mice speak the **ControlHub** protocol — the language of their
vendor hub / web app, reverse-engineered in
[docs/mouse-protocol.md](docs/mouse-protocol.md): DPI stages + per-stage colors,
125–8000 Hz report rate, LED mode, battery readout. Same CLI, same
hot-reloaded `config.toml` — mice live in `[mice.<id>]` tables. The
**R11 Ultra** class (ControlHub cid 124, PAW3395, up to 42000 DPI) is
confirmed on real hardware; a sleeping mouse answers only through the dongle,
and DotJazz applies its config on the next poll once you move it.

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
- [RGB](docs/rgb.md) — effect code tables, payload layout, the rainbow
  ("colourful") flag per family, F99 self-define per-key colours, speed inversion
- [Key remap](docs/key-remap.md) — the 0x11 table upload and slot math
- [Macros](docs/macros.md) — the on-board macro table: image layout, wired
  `04 19`/`04 15` flow, radio `09 1C` chunks, keymap trigger records
- [GIF upload](docs/gif-upload.md) — RGB565 frames over the aux collection
- [System commands](docs/system-commands.md) — response level, sleep timer, time sync,
  battery, and the **2.4 G "category" protocol** (the dongle's whole frame set)
- [Keyboards & registry](docs/keyboards.md) — model matrix, matching, adding models
- [Supported devices](docs/devices.md) — the full user-facing device matrix
  with verification status
- [`rgb-keyboard-ak980.xml`](docs/rgb-keyboard-ak980.xml) — vendor layout file the
  key-index mapping was transcribed from

## License

MIT — see [LICENSE](LICENSE). Third-party dependencies and the vendored
vendor layout file are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Disclaimer

This is unofficial, reverse-engineered tooling, confirmed on an AK980 Pro
(wired and 2.4 GHz dongle) and an AULA F99 (2.4 GHz dongle) — other models
are implemented from captures but unproven.
Sending undocumented HID reports to any device always carries some risk.
Use at your own risk; and don't blame the keyboard if a firmware update
changes everything.
