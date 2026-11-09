# Third-party notices

DotJazz source is MIT-licensed (see [LICENSE](LICENSE)). It builds on the
following third-party work:

## NuGet packages

| Package | License | Used by |
|---|---|---|
| [HidSharp](http://www.hidsharp.com/) | Apache-2.0 | DotJazz.HidSharp |
| [SixLabors.ImageSharp](https://sixlabors.com/) | Apache-2.0 | DotJazz.Core (GIF decoding) |
| [Tomlyn](https://github.com/xoofx/tomlyn) | BSD-2-Clause | DotJazz.Core (config parsing) |
| Microsoft.Extensions.Logging | MIT | DotJazz.Core, CLI |
| Microsoft.AspNetCore.Components.WebAssembly | MIT | DotJazz.Blazor |
| Microsoft.JSInterop | MIT | DotJazz.WebHid |

Each package ships its own license text; full copies are available in the
NuGet packages themselves or in the .NET SDK's `THIRD-PARTY-NOTICES.txt`.

## Vendored vendor file

[`docs/rgb-keyboard-ak980.xml`](docs/rgb-keyboard-ak980.xml) is **not** our
work — it is a key-layout file distributed with Ajazz's own configuration
software, © Ajazz. It is included unmodified for interoperability reference
only (it documents the physical key matrix our remap tables were transcribed
from) and is **not** covered by the MIT license above. Contact us if it should
be removed.

## Trademarks

"Ajazz" / "AJAZZ" are trademarks of their respective owner. This project is
unofficial and not affiliated with, endorsed by, or sponsored by Ajazz.
