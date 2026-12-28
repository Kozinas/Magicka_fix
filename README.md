# Magicka Fix

An unofficial, open-source patch for **Magicka 1.10.4.2** on **64-bit Windows**. It aims to reduce out-of-memory crashes when loading characters, items and levels. It preserves the game's graphics settings.

The supported Steam build is **4143032**. The installer checks the SHA-256 hashes of all three game files it changes. It accepts the original files or an otherwise original installation with the 4 GB flag already enabled.

**This patch is experimental.** In one observed campaign session, the game loaded and saved progress twice without crashing. Repeated level transitions and live co-op still need testing. See [test results](#test-results) and the [project checklist](PLAN.md).

## What the patch does

- **Enables Large Address Aware (LAA)** in `Magicka.exe`. This lets the 32-bit game address up to 4 GiB of virtual memory on 64-bit Windows. Individual allocations can still fail.
- **Loads robes on demand in offline games.** The game preloads the default wizard and loads other avatars from the profile when first requested. The first switch to a new robe may briefly pause the game. Multiplayer keeps the original preload behavior.
- **Reuses XNA effect templates.** Four constructors in `PolygonHead.dll` and `XNAnimation.dll` use XNA 3.1 cloning. Each effect keeps its own parameters. The game still selects the shader variant. Templates are released when the graphics device or effect pool is disposed.

The installer also places `MagickaFix.dll` next to `Magicka.exe`. Keep it there until you restore the original files. The patch leaves saves, graphics settings, DirectX, Steam API files and launch options alone.

This project targets specific loading failures. Graphics device loss and a separate D3DX9 access violation remain unresolved. Compatibility with other patches that edit the same files has not been established.

## Installation

This repository contains source code. The PowerShell script builds the patch on your PC using your local copy of Magicka. It does not download or distribute game binaries.

### 1. Check the requirements

- Windows PowerShell 5.1, .NET Framework 3.5 and 4.8 with their 32-bit C# compilers, and XNA Framework 3.1 as supplied with Magicka.
- **Mono.Cecil 0.11.5** for the build. The script checks the TestPlatform extension in Visual Studio. If you already have the required version there, skip the manual setup below.
- A Direct3D 9 graphics device for the optional graphics tests.

**Without Visual Studio**, open [Mono.Cecil 0.11.5 on NuGet](https://www.nuget.org/packages/Mono.Cecil/0.11.5), choose **Download package**, rename the downloaded `.nupkg` file to `.zip` and extract it. Locate `lib\netstandard2.0\Mono.Cecil.dll`. Keep it outside the game directory. Before running the commands in step 3, set its path in the same PowerShell window, adjusting this example to match your location.

```powershell
$env:MAGICKA_CECIL = 'C:\Libraries\Mono.Cecil.0.11.5\lib\netstandard2.0\Mono.Cecil.dll'
```

You can also pass `-CecilPath` to the script. Only the build and installer use Mono.Cecil.

### 2. Put the project next to the game

1. Close Magicka. In Steam, open the game's **Manage** menu and select **Browse local files**.
2. [Download the source ZIP](https://github.com/Kozinas/Magicka_fix/archive/refs/heads/main.zip) or clone this repository.
3. Extract the project folder and name it **`Magicka_fix`**. Move it into the game directory. Check that there is exactly one folder between the game directory and `Patch.ps1`.

```text
Magicka/
    Magicka.exe
    PolygonHead.dll
    XNAnimation.dll
    Magicka_fix/
        Patch.ps1
        src/
        tests/
```

### 3. Check and install

Open Windows PowerShell in the **`Magicka_fix`** directory. Review the script before running it. The first command builds the tools if necessary and checks the game files.

```powershell
.\Patch.ps1 Status
.\Patch.ps1 Install
.\Patch.ps1 Status
```

If the script reports an unsupported file, stop and check the game version and any other installed mods. After a successful installation, start Magicka normally through Steam.

If Windows marks the downloaded scripts as blocked, review the files and use **Properties > Unblock** on the trusted files where available. Follow any execution policy set by your organization.

## Restore or update

Close Magicka, open Windows PowerShell in the same folder and run the following command.

```powershell
.\Patch.ps1 Restore
```

The installer saves the three original files under `.local\backups\<id>\original`. The active backup ID is in `.local\active.txt`. **Keep the entire `Magicka_fix` folder, including `.local`, until you have restored the game.** Git ignores these files. Cleaning ignored files can destroy your backup. If you had already enabled LAA, restoration returns that exact executable.

- **Before updating this patch**, restore the original files, update the sources, then run `.\Patch.ps1 Build` and `.\Patch.ps1 Install`. Repeating `Install` on an intact installation only verifies the current files.
- **Before a Steam update or file verification**, restore the original game files when possible. Run `.\Patch.ps1 Status` afterward. An update may overwrite some or all patched files. Support for new builds requires a review of the changed code and fresh tests.
- **If Steam has already replaced files**, the installer refuses to overwrite unknown changes. Preserve the backup and use Steam's file verification to recover the official files if needed. Avoid copying an older executable over an updated game.

## Test results

In one local XNA test, a separate process created **560 instances across four game effect classes** with the original and patched libraries. The patch reduced the increase in private memory by about **30%** in this test. Hardware, drivers and workload can affect the results.

| Measurement during effect creation | Original | Patched |
| --- | ---: | ---: |
| Increase in private memory | 162.7 MiB | 114.4 MiB |
| Increase in virtual address space used | 171.8 MiB | 123.9 MiB |
| Elapsed time | 359 ms | 195 ms |

These measurements cover effect creation only. They cannot predict total campaign memory usage or the frequency of crashes.

To reproduce the tests, close the game and run `.\Patch.ps1 Test`. The script rebuilds the tools and uses copies of the game files under `.local`. Test copies can take up disk space. Keep the active backup intact.

The suite checks independent parameters, resource disposal, offline avatar loading, level resets, multiplayer preloading with a simulated profile, both supported executables, rejection of unknown files and rollback after a locked DLL. Expected failures appear during the rejection tests. A successful run ends with `ALL TESTS PASSED`.

## Report a problem

[Open a GitHub issue](https://github.com/Kozinas/Magicka_fix/issues/new) with the game build, Windows version, game mode, level, selected robe and steps to reproduce the crash. Include any error text, whether it happened before installing the patch and whether you had other mods installed.

Windows may record a crash in the Application event log or under `%LOCALAPPDATA%\CrashDumps`. Remove personal information from logs. **Do not post memory dumps, saves or game binaries publicly.**

## License

The [MIT license](LICENSE) covers this project's original code and documentation. Magicka, its assets, XNA and Mono.Cecil belong to their respective owners and are excluded from this repository.
