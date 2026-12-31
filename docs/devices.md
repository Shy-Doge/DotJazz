# Supported devices

The full matrix behind [the README](../README.md): every model implemented,
its wire identity, and what has actually been confirmed on real hardware.
How the registry matches and adds models: [keyboards.md](keyboards.md).

> ⚠️ **Verification status:** implementations exist for every model below.
> Confirmed on real hardware: the **AK980 Pro — wired (USB cable) *and* over
> its 2.4 GHz dongle** — and the **AULA F99 — over its 2.4 GHz dongle**
> (RGB, key remaps and macros confirmed working on a community board).
> The rest are built from USB captures and vendor layout files — treat them
> as likely-working, not proven.

## Keyboards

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
| AULA F99 | USB cable | `258A:010C` | `FF00` | SinoWealth | ✅ | ✅ | ✅ | — | — | — | ❌ (assumed — see note) |
| AULA F99 | 2.4 GHz dongle | `3554:FA09` | `FF02` | SinoWealth | ✅ | ✅ | ✅ | — | — | ✅ | ✅ |

The AULA F99 is **not** an Ajazz board — it's the SinoWealth "010C" family
(the vendor ships `OemDrv.exe` for it), a completely different block
protocol: no session, whole config/palette/matrix/macro blocks over 520-byte
wired feature reports or checksummed 20-byte radio frames
([sino-protocol.md](sino-protocol.md)). Several AULA models share
its USB ids, so it verifies its model over the wire before writing. The
hardware confirmation came in over the **dongle**; the wired sibling runs
the same family implementation through a different transport and is
expected to work, but hasn't been individually confirmed.

Adding a model = one small class declaring VID/PID, usage page and a feature
bitmask — see [keyboards.md](keyboards.md).

## Mice

Same CLI, same hot-reloaded `config.toml` — mice live in `[mice.<id>]` tables.
Mice speak the **ControlHub** protocol (the Attack Shark vendor hub / web app
protocol, reverse-engineered in [mouse-protocol.md](mouse-protocol.md)).

| Model | Connection | VID:PID | Protocol | Battery | DPI | Report rate | Light | Verified |
|---|---|---|---|---|---|---|---|---|
| Attack Shark R11 Ultra | 2.4 GHz / wired | `3554:FB44` (also FB43/F517/F50D/F510/F5F6/F515/F50E/F516) | ControlHub | ✅ | ✅ stages + colors | ✅ 125–8000 Hz | ✅ | ✅ |

The R11 Ultra class covers every ControlHub mouse with the vendor's cid 124
profile (PAW3395 sensor, up to 42000 DPI); the cid read during the handshake
identifies the actual variant and is logged if it differs.

Wireless note: when the mouse sleeps (idle), only the dongle answers — DotJazz
logs "mouse is sleeping" and applies your config on the next poll once you
move it.
