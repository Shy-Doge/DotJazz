# Keyboards & the registry

> ⚠️ **Verification status:** every model below is implemented from USB
> captures, but only the **AK980 Pro wired (USB cable)** has been confirmed on
> real hardware. Everything else is expected to work — unproven.

## The AK980 Pro: one keyboard, three connections

The AK980 Pro has a physical switch selecting how it talks to the host. Each
position enumerates as a different HID device, so each needs its own registry
entry:

```mermaid
flowchart LR
    KB["AK980 Pro"] --- SW{"mode switch"}
    SW -- "USB cable" --> U["0C45:8009 · UP FF13 + aux FF68<br/>✅ confirmed"]
    SW -- "2.4 GHz dongle" --> D["0C45:FEFE · UP FF60<br/>⚠️ implemented, unconfirmed"]
    SW -- "Bluetooth" --> B["not implemented"]
```

The dongle model (`Ak980Wireless` in code) is therefore **the same keyboard**,
not a separate product — only the transport differs. GIF upload is implemented
but commented out there pending hardware verification.

## Model matrix

| Model | Connection | VID | PID | Usage page | Aux page | Format | Screen | Write delay | Verified |
|---|---|---|---|---|---|---|---|---|---|
| AK980 Pro | USB cable | `0x0C45` | `0x8009` | `0xFF13` | `0xFF68` | Standard | 240×135 ×140 | 35 ms | ✅ |
| AK980 Pro | 2.4 GHz dongle | `0x0C45` | `0xFEFE` | `0xFF60` | `0xFF60` | Standard | 240×135 ×140 | 36 ms | ❌ |
| AK820 | USB | `0x320F` | `0x505B` | `0xFF1C` | — | Direct | 320×240 | — | ❌ |
| AK35I | USB | `0x0C45` | `0x8009` | `0xFF13` | — | Standard | — | — | ❌ |
| F75 Max | USB | `0x0C45` | `0x800A` | `0xFF13` | — | Standard | — | — | ❌ |

### Feature support

| Model | RGB | Time sync | GIF | Response level | Sleep | Remap |
|---|---|---|---|---|---|---|
| AK980 Pro (USB) | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| AK980 Pro (dongle) | ✅ | ✅ | 🚧* | ✅ | — | — |
| AK820 | ✅ | ✅ | ✅ | — | — | — |
| AK35I | ✅ | ✅ | — | — | — | — |
| F75 Max | ✅ | ✅ | — | — | — | — |

\* GIF code exists but is commented out on the dongle connection — not yet
verified on hardware.

> **AK35I and AK980 Pro share VID:PID `0C45:8009`.** They are told apart by the
> product-name substring in the registry (`"AK35"` vs `"AK980"`), so the name
> match matters — don't strip it.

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
`GifUpload`, `ResponseLevel`, `SleepTimer`, `KeyRemap`. The command layer
checks the flag first and throws `NotSupportedException` for anything the model
doesn't advertise — the UI uses the same flags to hide unavailable controls.
