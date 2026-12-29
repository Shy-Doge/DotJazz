# Keyboards & the registry

> ⚠️ **Verification status:** every model below is implemented from USB
> captures, but only the **AK980 Pro — wired (USB cable) and over its
> 2.4 GHz dongle** — has been confirmed on real hardware. Everything else is
> expected to work — unproven.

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

### Feature support

| Model | RGB | Time sync | GIF | Response level | Sleep | Remap | Macros | Battery |
|---|---|---|---|---|---|---|---|---|
| AK980 Pro (USB) | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | — |
| AK980 Pro (dongle) | ✅ | ✅ | ❌* | ✅ | ✅ | ✅ | ✅ | ✅ |
| AK820 | ✅ | ✅ | ✅ | — | — | — | — | — |
| AK35I | ✅ | ✅ | — | — | — | — | — | — |
| F75 Max | ✅ | ✅ | — | — | — | — | — | — |

\* GIF upload needs the wired connection: the radio's 33-byte category
frames can't carry LCD images at usable rates (the vendor app doesn't
offer it over 2.4 G either). The studio hides the button automatically
where the connection lacks the feature flag.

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
