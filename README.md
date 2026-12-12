# StarterNG

Launcher for the MaSzyna train simulator, written in C# with Avalonia.

## Building a native (NativeAOT) build

The project publishes as a self-contained NativeAOT binary — no .NET runtime is
needed on the target machine. The commands below are the same ones CI runs, see
[`.github/workflows/dotnet.yml`](.github/workflows/dotnet.yml).

Requirements:

- .NET SDK 10
- Linux: a native toolchain and zlib headers — `sudo apt install clang zlib1g-dev`
  (Debian/Ubuntu) or `sudo dnf install clang zlib-devel` (Fedora)
- Windows: the Visual Studio C++ build tools (Desktop development with C++)
- macOS (Apple Silicon): the Xcode command line tools — `xcode-select --install`

Restore for the target runtime first, then publish:

```sh
dotnet restore StarterNG/StarterNG.csproj -r linux-x64

dotnet publish StarterNG/StarterNG.csproj \
    -c Release -r linux-x64 --self-contained true --no-restore \
    -p:PublishAot=true -p:PublishTrimmed=true \
    -o publish/linux-x64
```

For a Windows build swap both `linux-x64` occurrences for `win-x64` (and the
line continuations for PowerShell backticks). NativeAOT does not cross-compile,
so the Windows package has to be built on Windows, the Linux one on Linux and
the macOS one on a Mac — that is why CI uses a `windows-2022`, an
`ubuntu-22.04` and a `macos-15` runner.

The output directory is the whole distributable: the `Starter` executable, the
Skia/HarfBuzz native libraries and `startercfg/` with the translations and the
default key bindings. The `.dbg` (or `.pdb`) file next to it is debug symbols and
can be dropped from a release. Trim/AOT analysis warnings during the publish are
expected and do not fail the build.

CI builds all three runtimes on every push and pull request to `main` and `staging`,
and on manual dispatch. Pushes additionally replace a rolling pre-release with
the packaged artifacts — tagged `latest` for `main` and `staging` for `staging`.

### macOS

Publish for `osx-arm64` as above, then make `Starter.app` of the output:

```sh
tools/macos_app.sh publish/osx-arm64 publish/app 1.6.0
```

It holds the program, its native libraries and `startercfg/`, signed ad hoc.
Put it into the game folder next to the simulator's `MaSzyna.app`: started
from the Finder, it takes the folder it is in for the game folder (also when
macOS runs a downloaded copy from elsewhere), and it starts
`MaSzyna.app/Contents/MacOS/eu07` there. The settings go to
`~/Library/Application Support/MaSzyna/eu07.ini`, which the simulator reads
first. If the publish fails in `strip`, the GNU one of Homebrew's binutils is
ahead of Apple's on the `PATH`; put `/usr/bin` first.

## Development build

```sh
dotnet build StarterNG/StarterNG.csproj
```

## Translations

The texts are in `StarterNG/startercfg/lang/<code>.xml`; `en.xml` is the reference.
The tests require every language to have every key of `en.xml` except the optional
ones (ending in `Desc`, starting with `Cmd.`), which fall back to English. After a
change to `en.xml`, or before merging a translation made from an older one:

```sh
python tools/sync_lang.py --check   # lists what is missing or no longer used
python tools/sync_lang.py           # adds missing keys in English, removes the unused ones
```

Added keys are marked `<!-- untranslated -->` for the translator.
