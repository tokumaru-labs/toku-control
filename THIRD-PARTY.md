# Licensing and third-party components

Copyright (c) 2026 Tokumaru Labs.

TOKU CONTROL's original source, documentation and original icon assets are
licensed under **GNU GPL version 3 only**; see [LICENSE](LICENSE). A narrow
[additional permission](LICENSE-NET-EXCEPTION) under GPLv3 section 7 permits
linking and distribution with Microsoft's unmodified .NET / Windows Desktop
runtime. It does not waive the GPL requirements for TOKU CONTROL itself.

The Windows portable download bundles .NET 10.0.13. These runtime components
retain their own licenses and are not relicensed as GPL by this project:

| Component / notice | License file in the portable download |
| --- | --- |
| Microsoft .NET Windows redistributables | `LICENSE.txt` |
| .NET third-party notices | `ThirdPartyNotices.txt` |
| .NET 10.0.13 runtime pack's third-party notices | `runtime-license/NETCORE-THIRD-PARTY-NOTICES.txt` |
| .NET MIT-licensed components | `runtime-license/DOTNET-MIT-LICENSE.txt` |
| Windows Desktop runtime pack's license | `runtime-license/WINDOWS-DESKTOP-LICENSE.txt` |
| WPF's D3DCompiler redistributable | `runtime-license/WINDOWS-SDK-LICENSE.html` |

Microsoft identifies the specific native Windows runtime files governed by
the .NET Library License or Windows SDK License in its
[Windows license information](https://github.com/dotnet/core/blob/main/license-information-windows.md).
Use and redistribution of those bundled components are subject to those
terms. Preserve all notices when redistributing the portable folder.

The source tree keeps the original .NET license and notices under
`runtime-license/`; the build copies them without editing their contents.
The updater uses **Velopack 1.2.161** (MIT) and its native Windows updater/stub.
The matching license is included as `runtime-license/VELOPACK-LICENSE.txt`.
Upstream build-tool vendor notices are preserved as
`runtime-license/VELOPACK-THIRD-PARTY-NOTICES.md`; not every build-tool vendor
binary described there is shipped in this Windows portable package.
Source: https://github.com/velopack/velopack/tree/92d6a1c91716729d449034df5c50307dcce39493

The embedded terminal uses **VirtualTerminal / VirtualTerminal.WPF 1.12.0**
(Apache-2.0), copyright 2026 Rkitav Tim4ik. The unmodified upstream license is
included as `runtime-license/VIRTUALTERMINAL-LICENSE.txt`.
Matching package source: https://github.com/Rikitav/VirtualTerminal/tree/2862b34381b0f042b3252ac50b38e6a2f0e794a0
The ConPTY session adapter and ambient monitor drawings are original project code.

The Sensors panel reads Windows counters and the installed graphics driver.
On supported AMD systems it can call the driver's ADL interface. An existing
local LibreHardwareMonitor endpoint can supply additional readings. GCM-90
ships no LibreHardwareMonitor binaries. The optional CPU temperature reader
includes a separate hardware driver, as described below.

Offline IP lookup uses **MaxMind.Db 5.3.0** (Apache-2.0), copyright MaxMind, Inc.
The upstream license is in `runtime-license/MAXMIND-DB-LICENSE.txt`.
Source: https://github.com/maxmind/MaxMind-DB-Reader-dotnet/tree/7e583101526e0d9511583b37a0696884371fce95
The optional **DB-IP City Lite** database is downloaded separately on request,
under CC BY 4.0. IP Geolocation by [DB-IP](https://db-ip.com/db/download/ip-to-city-lite).
[Database license](https://creativecommons.org/licenses/by/4.0/).
The database is not bundled in application packages; the Globe view displays attribution.

The application uses installed Windows fonts; it does not distribute font files.
The original icon and CRT shader sources are in `Assets/`. User-supplied design
reference images and private development captures are not part of this repository.

The IPolicyConfig declarations were independently written and cross-checked
against the [SoundSwitch interface declarations](https://github.com/Belphemur/SoundSwitch/blob/dev/SoundSwitch.Audio.Manager/Interop/Interface/Policy/IPolicyConfig.cs).
No SoundSwitch implementation, package or binary is included.

Matching application source, shader source and build scripts are available at
the release tag in [tokumaru-labs/toku-control](https://github.com/tokumaru-labs/toku-control).

## Painting used in 宵環曼荼羅

*Twenty-three Deity Nairatma Mandala*, Central Tibet, c. 1375. Cleveland Museum of Art, purchase from the J. H. Wade Fund, accession 1993.4. The museum lists its digital image under CC0. The bundled JPEG is the museum's unmodified web rendition. The app crops the central composition and progressively reveals its color according to earned rest days. The timing and reveal bands are the app's design.

[Collection record](https://www.clevelandart.org/art/1993.4) · [Museum image](https://openaccess-cdn.clevelandart.org/1993.4/1993.4_web.jpg) · [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/)

## Optional CPU temperature reader

The Windows x64 reader bundles BlackSharp libraries and their embedded HAWK
driver (MPL-2.0) along with Microsoft support libraries (MIT). See
[CPU reader notices and matching source](runtime-license/CPU-READER-NOTICES.md),
the [Mozilla Public License](runtime-license/CPU-READER-MPL-2.0.txt) and
the [.NET MIT license](runtime-license/DOTNET-MIT-LICENSE.txt).
