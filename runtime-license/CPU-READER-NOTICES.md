# CPU temperature reader notices

The optional GCM-90 Windows x64 reader targets .NET Framework 4.8.
The following notices apply to its bundled third-party components.

## BlackSharp and HAWK

BlackSharp.Core is copyright (c) 2025 Florian K. BlackSharp.Hardware,
BlackSharp.Driver and HAWK are copyright (c) 2026 Florian K.
These components are distributed under the
[Mozilla Public License 2.0](CPU-READER-MPL-2.0.txt).

The links below provide the corresponding Source Code Form under the MPL.
To obtain a complete source tree, follow the archive link for the relevant
repository. These revisions match the NuGet packages used by the reader.

| Component | Version | Source |
| --- | --- | --- |
| BlackSharp.Core | 1.3.4 | [Core](https://github.com/Blacktempel/BlackSharp/tree/db4e5217dbf58e6d1974c9e3f691bff4340d07f4/BlackSharp.Core) |
| BlackSharp.Hardware.Abstractions | 1.0.6 | [Abstractions](https://github.com/Blacktempel/BlackSharp.Hardware/tree/4dc9afe7823f7acb01e69c1c28eff96f3a6bfde3/BlackSharp.Hardware.Abstractions) |
| BlackSharp.Hardware.Chipset | 1.0.6 | [Chipset](https://github.com/Blacktempel/BlackSharp.Hardware/tree/4dc9afe7823f7acb01e69c1c28eff96f3a6bfde3/BlackSharp.Hardware.Chipset) |
| BlackSharp.Hardware.CPU | 1.0.6 | [CPU](https://github.com/Blacktempel/BlackSharp.Hardware/tree/4dc9afe7823f7acb01e69c1c28eff96f3a6bfde3/BlackSharp.Hardware.CPU) |
| BlackSharp.Hardware.Localization and language resources | 1.0.6 | [Localization](https://github.com/Blacktempel/BlackSharp.Hardware/tree/4dc9afe7823f7acb01e69c1c28eff96f3a6bfde3/BlackSharp.Hardware.Localization) |
| BlackSharp.Driver | 1.0.1 | [Driver](https://github.com/Blacktempel/BlackSharp.Driver/tree/fbb793f43df4c0de85edb630344b8739ded811a4/BlackSharp.Driver) |
| HAWK.sys | 1.0.1.0 | [Windows driver](https://github.com/Blacktempel/BlackSharp.Driver/tree/fbb793f43df4c0de85edb630344b8739ded811a4/HAWK) |

Source archives are available for
[BlackSharp](https://github.com/Blacktempel/BlackSharp/archive/db4e5217dbf58e6d1974c9e3f691bff4340d07f4.zip),
[BlackSharp.Hardware](https://github.com/Blacktempel/BlackSharp.Hardware/archive/4dc9afe7823f7acb01e69c1c28eff96f3a6bfde3.zip)
and [BlackSharp.Driver including HAWK](https://github.com/Blacktempel/BlackSharp.Driver/archive/fbb793f43df4c0de85edb630344b8739ded811a4.zip).

The [BlackSharp.Driver 1.0.1 package](https://www.nuget.org/packages/BlackSharp.Driver/1.0.1)
contains the signed Windows driver as an embedded resource. The publisher
of the Windows hardware signature is Microsoft Windows Hardware Compatibility
Publisher. See the [upstream 1.0.1 release](https://github.com/Blacktempel/BlackSharp.Driver/releases/tag/1.0.1).
The SHA-256 of the uncompressed HAWK.sys is
`52bbb0da719ca46d84d51b0c387b5fe71f3547f1c2482c408bd8f083142a77d0`.

The upstream driver library also contains Linux resources that the Windows
reader does not use. The [Linux kernel module sources and shared headers](https://github.com/Blacktempel/BlackSharp.Driver/tree/fbb793f43df4c0de85edb630344b8739ded811a4/BlackSharp.Kernel.Linux#license)
are available under MPL-2.0 or GPL-2.0-only where marked. The upstream module
archive preserves both license texts.

## Microsoft support libraries

Copyright (c) .NET Foundation and Contributors. All rights reserved.
These libraries are covered by the [MIT license](DOTNET-MIT-LICENSE.txt).

| Packages | Matching source |
| --- | --- |
| System.Buffers 4.6.1 and System.Numerics.Vectors 4.6.1 | [dotnet/maintenance-packages at 6b84308](https://github.com/dotnet/maintenance-packages/tree/6b84308c9ad012f53240d72c1d716d7e42546483) |
| System.Memory 4.6.3 and System.Runtime.CompilerServices.Unsafe 6.1.2 | [dotnet/maintenance-packages at f62ca00](https://github.com/dotnet/maintenance-packages/tree/f62ca0009b038cab4725a720f386623a969d73ad) |
