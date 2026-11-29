# Third-party notices

Nerdcraft's code is licensed under AGPL-3.0-or-later (see [LICENSE](LICENSE)). Its artwork, documentation and other non-code text are licensed under CC BY-SA 4.0 (see [LICENSE-CC-BY-SA-4.0.txt](LICENSE-CC-BY-SA-4.0.txt)). It includes or uses the following third-party code, which keeps its own license. The released downloads also contain the
compiled packages and runtimes listed here. The license texts are in [licenses](licenses).

## FastNoiseLite

- Source: https://github.com/Auburn/FastNoiseLite, release v1.1.1 (commit `7ccfbc16eb1c932568f177d63a9ba51d89bbe516`)
- Location: `src/Nerdcraft.Domain/World/Generation/ThirdParty/FastNoiseLite.cs`
- Local changes: made `internal` and placed in a namespace (listed in the file header)
- License: MIT

```text
MIT License

Copyright(c) 2020 Jordan Peck (jordan.me2@gmail.com)
Copyright(c) 2020 Contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## .NET runtime

- Source: [.NET](https://github.com/dotnet/dotnet) (MIT, .NET Foundation and contributors), including MsQuic on Windows
- Location: the released downloads, which are self-contained; not copied into this repository
- Use: runs the game
- License: each download has the runtime's own `LICENSE.TXT` and `THIRD-PARTY-NOTICES.TXT`, matching the version it contains, in `licenses/dotnet/`

## raylib and Raylib-cs

- Source: [raylib](https://github.com/raysan5/raylib) 6.0 (zlib, Ramon Santamaria) and [Raylib-cs](https://github.com/raylib-cs/raylib-cs) 8.1.0 (zlib, raylib-cs)
- Location: the Raylib-cs NuGet package, which brings the native raylib library, used by `src/Nerdcraft.Rendering.Raylib`; not copied into this repository
- Use: window, input and rendering
- License: [raylib](licenses/raylib.txt), [Raylib-cs](licenses/raylib-cs.txt), [GLFW](licenses/glfw.txt) and the [other libraries built into raylib](licenses/raylib-bundled.txt)

## Microsoft.Data.Sqlite, SQLitePCLRaw and SQLite

- Source: [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite) (MIT, .NET Foundation and contributors), which brings in [SQLitePCLRaw](https://github.com/ericsink/SQLitePCL.raw) (Apache-2.0, Copyright SourceGear, LLC) and the native [SQLite](https://www.sqlite.org/) library (public domain)
- Location: NuGet packages used by `src/Nerdcraft.Persistence.Sqlite`; not copied into this repository
- Use: stores the saved world
- License: Microsoft.Data.Sqlite has the same MIT license as the .NET runtime (`licenses/dotnet/LICENSE.TXT` in a download); SQLitePCLRaw, [Apache-2.0](licenses/apache-2.0.txt)

## ZstdSharp.Port

- Source: [ZstdSharp.Port](https://github.com/oleg-st/ZstdSharp) (MIT, Oleg Stepanischev), a C# port of [Zstandard](https://github.com/facebook/zstd) (BSD-3-Clause, Meta)
- Location: NuGet package used by `src/Nerdcraft.Persistence.Sqlite`; not copied into this repository
- Use: compresses saved chunks
- License: [ZstdSharp](licenses/zstdsharp.txt) and [Zstandard](licenses/zstd.txt)

## AppImage runtime

- Source: [type2-runtime](https://github.com/AppImage/type2-runtime/tree/20251108), release 20251108 (MIT)
- Location: the executable part of the released Linux AppImage; not copied into this repository
- Use: mounts the AppImage and starts the game
- License: [type2-runtime](licenses/type2-runtime.txt). It statically links these libraries, those without a version here as packaged by Alpine Linux 3.21:
  - musl libc (MIT): [license](licenses/musl.txt)
  - libfuse 3.15.0, modified (LGPL-2.1): [which files](licenses/libfuse.txt), [license](licenses/libfuse-lgpl-2.1.txt)
  - squashfuse 0.5.2 (BSD-2-Clause): [license](licenses/squashfuse.txt)
  - Zstandard (BSD-3-Clause): [license](licenses/zstd.txt)
  - zlib (zlib): [license](licenses/zlib.txt)
  - mimalloc (MIT): [license](licenses/mimalloc.txt)
- libfuse source: every release with an AppImage also has libfuse's source (`AppImage-runtime-libfuse-3.15.0-source.tar.xz`) and the runtime's source (`AppImage-runtime-20251108-source.tar.gz`), which holds the change to libfuse (`patches/libfuse`) and the scripts that build and relink the runtime (`scripts`)
