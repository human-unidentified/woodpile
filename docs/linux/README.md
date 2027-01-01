# Woodpile on Linux

**The Linux build passed a smoke test on Ubuntu 26.04.1 LTS with Wayland at 166% scaling. Use it at your own risk.**

Woodpile builds for `linux-x64` from the same code as on Windows. Expect problems, and report them as issues.

There are no Linux release archives yet. Get a build from CI, or build it yourself.

```mermaid
flowchart LR
  A[Get a build] --> B[CI artifact from a pull request]
  A --> C[Build on Linux: build-linux.sh]
  A --> D[Build on Windows in WSL: build-linux.cmd]
  B --> E[Install runtime packages]
  C --> E
  D --> E
  E --> F[Run ./Woodpile]
```

## Get a build from CI

Every pull request builds a Linux package in the `linux-package` job.

1. Open the pull request on GitHub and select the **CI** run.
2. Download the `woodpile-linux-x64` artifact at the bottom of the run page.
3. Unzip the artifact.
4. Run `tar -xzf woodpile-linux-x64.tar.gz`.
5. Install the runtime packages (see below), then run `./Woodpile`.

## Build on Linux

Native AOT cannot build for another OS, so the build runs on Linux. Ubuntu 22.04 or later is expected.

1. Install the [.NET 10 SDK](https://learn.microsoft.com/dotnet/core/install/linux).
2. Install the Native AOT tools: `sudo apt-get install -y clang zlib1g-dev`. The Microsoft [Native AOT prerequisites](https://learn.microsoft.com/dotnet/core/deploying/native-aot/?tabs=linux-ubuntu#prerequisites) list `clang`. `zlib1g-dev` is needed if the linker reports a missing `-lz`.
3. In the repository folder, run `./build-linux.sh`.
4. The result is in `output/linux-x64`.

If the script reports `Permission denied`, run `chmod +x build-linux.sh`.

## Build on Windows with WSL

`build-linux.cmd` runs `build-linux.sh` inside WSL. It needs WSL with Ubuntu and the tools from the section above.

1. In an administrator terminal, run `wsl --install -d Ubuntu`. Restart Windows if it asks.
2. Start Ubuntu and do steps 1 and 2 of [Build on Linux](#build-on-linux) inside it.
3. In the repository folder on Windows, run `build-linux.cmd`.
4. The result is in `output\linux-x64`.

The build is faster when the repository is inside the WSL file system (for example `~/src/woodpile`) than on a Windows drive (`/mnt/d/...`).

## Run

The machine needs:

- `git` 2.32 or later;
- a desktop session (X11 or Wayland);
- X11 libraries. On Debian and Ubuntu: `sudo apt install libx11-6 libice6 libsm6 libfontconfig1` (see the [Avalonia docs](https://docs.avaloniaui.net/docs/deployment/debian-ubuntu));
- Wayland libraries. On Debian and Ubuntu: `sudo apt install libwayland-client0 libwayland-cursor0 libwayland-egl1 libxkbcommon0 libegl1 libgbm1 libdrm2`. On Fedora: `sudo dnf install libwayland-client libwayland-cursor libwayland-egl libxkbcommon libglvnd-egl mesa-libEGL mesa-libgbm libdrm`;
- the .NET [runtime dependencies](https://learn.microsoft.com/dotnet/core/install/linux-ubuntu-decision#dependencies), for example `libicu`.

The Wayland packages are shared client and rendering libraries. A working GPU driver is still needed. The Mesa packages are not a fix for every NVIDIA driver problem, and NVIDIA was not verified.

Then run `./Woodpile` from the output folder.

On a Wayland session, Woodpile uses native Wayland when `WAYLAND_DISPLAY` is set and `XDG_SESSION_TYPE` is not `x11`. If Wayland cannot start, Woodpile falls back to X11 while starting. It does not switch back to X11 after an error while running. To force X11, start a new process with `WAYLAND_DISPLAY= ./Woodpile`. If Woodpile is already running, single-instance can pass the request to the running Wayland instance instead.

On Windows 11, WSL can show Linux windows (WSLg). You can run `./Woodpile` inside WSL to see the Linux build without a Linux machine. WSLg 1.0.79 advertises `xdg_wm_base` version 1, while `Avalonia.Wayland` 12.2.2 requires version 3, so Woodpile uses X11 there.

## Files

| | Path |
|---|---|
| Settings | `~/.config/Woodpile` |
| Logs | `~/.local/state/Woodpile/logs` |
| Cache | `~/.cache/Woodpile` |

## Known limits

- Only a smoke test on Ubuntu 26.04.1 LTS with Wayland at 166% scaling has been done. Fedora, KDE, X11 fallback, and other features were not checked there.
- CI runs both test projects on Linux, and they must pass. Some cases are about Windows only (for example Windows paths) and do not run there.
- Opening a terminal and a file manager uses Linux defaults. Set the terminal and editor commands in **Settings → General** if the defaults do not work.
