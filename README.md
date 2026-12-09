# Nerdcraft

[![CI](https://github.com/jt-simon/Nerdcraft/actions/workflows/ci.yml/badge.svg)](https://github.com/jt-simon/Nerdcraft/actions/workflows/ci.yml)

A voxel sandbox game written in C# on .NET 11.

**Status:** early prototype, still in the planning stage. Terrain generates and streams around a fly
camera; not much else exists yet, and everything is likely to change.

## Download

Each [release](https://github.com/jt-simon/Nerdcraft/releases) made by the release workflow has builds for 64-bit Linux
(`.AppImage` or `.tar.gz`) and Windows (`.zip`) that run without installing .NET. The `AppImage-runtime-*-source` files
are source code the AppImage's license requires; you do not need them to play.

Both the Linux and Windows builds need a 64-bit Intel or AMD processor with `x86-64-v2` support (which includes SSE4.2
and POPCNT); .NET 11 does not run on older ones. A processor without `x86-64-v3` support (which includes AVX2) can still
run the game, but it might start more slowly.

The Linux builds still use these from your system:

- glibc 2.38 or newer (for example Ubuntu 24.04, Fedora 39 or Debian 13)
- the C++ runtime (`libstdc++` and `libgcc`)
- ICU (`libicu`)
- X11 libraries (`libX11`, `libXcursor`, `libXi`, `libXinerama` and `libXrandr`), with XWayland on a Wayland desktop
- graphics drivers with OpenGL 3.3

On Linux, the AppImage is a single file: make it executable, then run it.

```bash
chmod +x Nerdcraft-*.AppImage
./Nerdcraft-*.AppImage
```

Running it directly needs FUSE (`libfuse2` is not required). If it reports a FUSE error, run it with
`--appimage-extract-and-run`, or use the `.tar.gz`: extract the whole folder and run `./Nerdcraft`. On Windows, extract
the whole folder and run `Nerdcraft.exe`.

The Windows build is not code signed, so Windows may say **Windows protected your PC** the first time you run it. Choose
**More info**, then **Run anyway**. You can instead unblock the download before extracting it: right-click the zip, choose
**Properties**, tick **Unblock** and select **OK**.

To check a download first, compare its SHA-256 hash with its line in the release's `SHA256SUMS.txt`
(`sha256sum <file>` on Linux, `Get-FileHash <file>` in PowerShell). Releases made while this repository is public also
have a build attestation for each game download. With the [GitHub CLI](https://cli.github.com) you can use it to confirm
that this repository's release workflow built the file:

```bash
gh attestation verify <file> --repo jt-simon/Nerdcraft \
  --signer-workflow jt-simon/Nerdcraft/.github/workflows/release.yml
```

## Run

Requires the [.NET 11 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet run --project src/Nerdcraft.Desktop
```

To build a copy that runs without installing .NET, publish for `linux-x64` or `win-x64`:

```bash
dotnet publish src/Nerdcraft.Desktop -c Release -r linux-x64
dotnet publish src/Nerdcraft.Desktop -c Release -r win-x64
```

The result is a self-contained folder in `src/Nerdcraft.Desktop/bin/Release/net11.0/<platform>/publish/`; copy the whole
folder. It is compiled ReadyToRun for faster startup (not Native AOT).

WASD move, Space jump (swim up, fly up), Shift sneak (swim down, fly down), double-tap W sprint, F toggle flight, N toggle noclip, mouse look, left button break, right button place, 1-9 / wheel hotbar, F3 debug overlay, Esc pause menu (Resume / Settings / Quit, frees the mouse; Esc also leaves Settings), F11 maximize.

The F3 overlay shows the regional surface biome at your horizontal position, with temperature and moisture on a 0 to 1
scale. The world seed determines these values even when you are underground or above water.

The game starts on the world selection screen, where you can play, create, rename and delete worlds. A new world takes a
name and a seed: a number, any text (the same text gives the same world), or nothing for a random one. **Quit** in the pause
menu closes the game.

Your world is saved automatically (every few seconds and on quit) in its own folder under `~/.local/share/Nerdcraft/worlds`
on Linux (`%LOCALAPPDATA%\Nerdcraft\worlds` on Windows). That includes where you are, where you are looking, flight and
noclip, your hotbar with the selected slot, and the time of day, all kept per world. A day and night last 20 minutes
of play.

If the game keeps failing where you left off, start it at spawn with your hotbar intact:
`dotnet run --project src/Nerdcraft.Desktop -- --respawn` (or pass `--respawn` to a published build).

Change settings in the pause menu under **Settings** (tuning values are on its **Advanced** page). Changes apply immediately,
except worker threads, which need a restart, and are saved when you leave the settings menu. **Reset page** returns the
settings on the page you are viewing to their defaults.

They are stored in `~/.config/Nerdcraft/settings.json` on Linux (`%APPDATA%\Nerdcraft\settings.json` on Windows). The game
creates the file on first launch and reads it at startup, so restart after editing it by hand (changing settings in the game
rewrites it). If the game could not use all of your file, including a misspelled setting name (names are case-sensitive), it
reports that in the terminal and copies the file to `settings.json.bak` before first replacing it. The
file only needs the settings you want to change; the rest follow the game's current defaults. For example:

```json
{
  "version": 1,
  "renderDistance": 8,
  "mipmaps": false
}
```

| Setting | Default | Allowed values |
| --- | --- | --- |
| `renderDistance` (chunks) | 12 | 0 to 32 |
| `fovYDegrees` | 70 | above 0, below 180 |
| `viewBobbing` | `true` | `true` or `false` |
| `mouseSensitivity` (degrees per pixel) | 0.1 | above 0, up to 10 |
| `invertMouseY` | `false` | `true` or `false` |
| `vSync` | `true` | `true` or `false` |
| `maxFps` | 60 | 0 to 1000; 0 means no cap |
| `mipmaps` (`false`: sharper distant textures, more shimmer) | `true` | `true` or `false` |
| `workerCount` | CPU count minus 1, from 1 to 4 | 1 to 64 |
| `maxUploadsPerFrame` | 8 | 1 to 256 |
| `maxChunkInstallsPerFrame` | 64 | 1 to 1024 |
| `maxMeshRequestsPerFrame` | 16 | 1 to 256 |
| `autosaveSeconds` | 5 | above 0, up to 3600 |

To remove the frame rate limit entirely, set `maxFps` to 0 and `vSync` to `false` (your graphics driver may still force vsync).
A value the game cannot use falls back to the default and is reported in the terminal.

## License

- Code: GNU Affero General Public License v3.0 or later (AGPL-3.0-or-later). See [LICENSE](LICENSE).
- Artwork (including the default texture pack in `assets/`), documentation and other non-code text: Creative Commons
  Attribution-ShareAlike 4.0 International (CC BY-SA 4.0), (c) Nerdcraft contributors. See
  [LICENSE-CC-BY-SA-4.0.txt](LICENSE-CC-BY-SA-4.0.txt). Code snippets in the documentation are also available under the AGPL.

## More

- [How it's built](docs/architecture.md)
- [Contributing](CONTRIBUTING.md)
- [Rules for contributors and coding agents](AGENTS.md)
