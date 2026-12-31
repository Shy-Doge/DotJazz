# Keyboards & the registry

> ⚠️ **Verification status:** every model below is implemented from USB
> captures; confirmed on real hardware are the **AK980 Pro — wired (USB
> cable) and over its 2.4 GHz dongle** — and the **AULA F99 over its
> 2.4 GHz dongle** (RGB, remap, macros, confirmed by a community user).
> The F99 protocol itself was reversed from the vendor binary
> (`OemDrv.exe`) and cross-checked against third-party captures; its
> **wired** transport runs the same family implementation through 520-byte
> feature reports and is expected to work, but hasn't been individually
> confirmed — see [sino-protocol.md](sino-protocol.md).

## The AK980 Pro: one keyboard, three connections

The AK980 Pro has a physical switch selecting how it talks to the host. Each
position enumerates as a different HID device, so each needs its own registry
entry:

```mermaid
flowchart LR
    KB["AK980 Pro"] --- SW{"mode switch"}
    SW -- "USB cable" --> U["0C45:8009 · UP FF13 + aux FF68<br/>✅ confirmed"]
    SW -- "2.4 GHz dongle" --> D["0C45:FEFE · UP FF60<br/>✅ confirmed — radio category protocol"]
    SW -- "Bluetooth" --> B["not implemented"]
```

The dongle model (`Ak980Wireless` in code) is therefore **the same keyboard**,
not a separate product — but the transport differs in kind, not just
address: settings travel as short checksummed **category frames** on the
dongle's 33-byte vendor pipe instead of the wired `04`-protocol session
(which the dongle answers locally and never forwards). See the "2.4 G
category protocol" section of
[system-commands.md](system-commands.md). GIF upload is not possible over
the radio (33-byte frames — the vendor app can't do it either); everything
else works, including the battery readout and the macro table (identical
flash image, `09 1C` chunked — see [macros.md](macros.md)).

## Model matrix

| Model | Connection | VID | PID | Usage page | Aux page | Format | Screen | Write delay | Verified |
|---|---|---|---|---|---|---|---|---|---|
| AK980 Pro | USB cable | `0x0C45` | `0x8009` | `0xFF13` | `0xFF68` | Standard | 240×135 ×140 | 35 ms | ✅ |
| AK980 Pro | 2.4 GHz dongle | `0x0C45` | `0xFEFE` | `0xFF60` | `0xFF60` | Radio categories | 240×135 (clock only) | 36 ms | ✅ |
| AK820 | USB | `0x320F` | `0x505B` | `0xFF1C` | — | Direct | 320×240 | — | ❌ |
| AK35I | USB | `0x0C45` | `0x8009` | `0xFF13` | — | Standard | — | — | ❌ |
| F75 Max | USB | `0x0C45` | `0x800A` | `0xFF13` | — | Standard | — | — | ❌ |
| AULA F99 | USB cable | `0x258A` | `0x010C` | `0xFF00` | — | SinoWealth | — | 20 ms | ❌ (assumed) |
| AULA F99 | 2.4 GHz dongle | `0x3554` | `0xFA09` | `0xFF02` | — | SinoWealth | — | 15 ms | ✅ |

### Feature support

| Model | RGB | Time sync | GIF | Response level | Sleep | Remap | Macros | Battery |
|---|---|---|---|---|---|---|---|---|
| AK980 Pro (USB) | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | — |
| AK980 Pro (dongle) | ✅ | ✅ | ❌* | ✅ | ✅ | ✅ | ✅ | ✅ |
| AK820 | ✅ | ✅ | ✅ | — | — | — | — | — |
| AK35I | ✅ | ✅ | — | — | — | — | — | — |
| F75 Max | ✅ | ✅ | — | — | — | — | — | — |
| AULA F99 (USB) | ✅ | — | — | — | ✅ | ✅ | ✅ | — |
| AULA F99 (dongle) | ✅ | — | — | — | ✅ | ✅ | ✅ | ✅ |

\* GIF upload needs the wired connection: the radio's 33-byte category
frames can't carry LCD images at usable rates (the vendor app doesn't
offer it over 2.4 G either). The studio hides the button automatically
where the connection lacks the feature flag.

### System-page features

The newer per-model system controls, gated by their own feature flags:

| Model | Fn behaviour | OS-shortcut guards | Debounce | System mode | Win lock | Factory reset |
|---|---|---|---|---|---|---|
| AK980 Pro (USB + dongle) | ✅ | ✅ Win / Alt+Tab / Alt+F4 | — | — | — | — |
| AULA F99 (USB + dongle) | — | — | ✅ | ✅‡ | ✅‡ | ✅‡ |

‡ Wired exactly as the vendor binary does (config bytes `0x1B`, `0x0F`,
`0x38/0x39`) but each field individually still awaits its hardware
confirmation — the *"binary-derived only"* notes in
[sino-protocol.md](sino-protocol.md).

> **AK35I and AK980 Pro share VID:PID `0C45:8009`.** They are told apart by the
> product-name substring in the registry (`"AK35"` vs `"AK980"`), so the name
> match matters — don't strip it.

> **The whole AULA F-line shares two ids, and the name is no help:** wired
> `258A:010C` covers F65–F108 (and LEOBOG/Redragon rebrands), the dongle
> `3554:FA09` the whole wireless line. `AulaF99`/`AulaF99Wireless` therefore
> set `ProductNameMatch = ""` (name gate off) and instead read the **wire
> model id** before their first write — the 6-byte answer to the model
> command (wired `0x82` arg 1, radio `0x05`), which is `03 00 00 00 00 A4`
> for the F99. A different answer logs a loud warning; the block layouts
> are family-common, so writes still land sensibly on sibling models.

## How matching works

`KeyboardRegistry` holds `KeyboardDescriptor`s (VID, PID, usage page, factory,
optional product-name substring). `AutoRegister()` uses reflection to find every
concrete `AjazzKeyboard` subclass, instantiates each against a null stream to
read its identity, and registers it — so **adding a model needs no manual
registration**.

`TryOpenAsync(device, enumerator)` walks the descriptors, matches VID/PID (and
product name when set), opens the HID stream, constructs the keyboard, and
opens the aux stream if the model declares one.

## Adding a new model

1. Create a class extending `AjazzKeyboard` in `DotJazz.Core/src/Keyboards/`.
2. Declare identity (`VendorId`, `ProductId`, `UsagePage`, `Name`, …),
   `CommunicationFormat`, and the `Features` bitmask.
3. Set `Screen` if it has a display; set `WriteDelay` if the firmware needs
   pacing; override `WriteAsync`/`ReadAsync` only if the transport differs
   (all current models use feature reports).
4. Implement any command whose wire format differs from the family default —
   or leave it and the shared command layer throws `NotSupportedException`
   rather than sending garbage.
5. `AutoRegister()` picks it up automatically.

## Feature flags

`KeyboardFeatures` (in `DotJazz.Core/src/Enums/`): `Rgb`, `TimeSync`,
`GifUpload`, `ResponseLevel`, `SleepTimer`, `KeyRemap`, `Battery`, `Macros`,
and the system-page flags `Debounce`, `FnSwitch`, `SystemToggles`,
`SystemMode`, `WinLock`, `FactoryReset`. The command layer
checks the flag first and throws `NotSupportedException` for anything the model
doesn't advertise — the UI uses the same flags to hide unavailable controls.
