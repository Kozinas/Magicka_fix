# Magicka Fix

An unofficial, open-source patch for **Magicka 1.10.4.2** on **64-bit Windows**. It reduces memory pressure during loading, fixes runaway GameSparks connection retries and supports borderless play at desktop resolution. The installer leaves saved graphics settings unchanged.

The supported Steam build is **4143032**. The installer checks the SHA-256 hashes of all five game files it changes. It accepts the original files or an otherwise original installation with the 4 GB flag already enabled. It can also upgrade the earlier memory, retry and socket cleanup patches.

**This patch is experimental.** The retry fix passed a live session beyond the previous crash window. The socket cleanup fix passed local disconnect tests using the game's SDK. Longer sessions, repeated level transitions and live co-op still need testing. See [test results](#test-results) and the [project checklist](PLAN.md).

## What the patch does

- **Uses a borderless window at desktop resolution.** Turn off fullscreen in Magicka and match the game resolution to your display. Smaller windows keep their frame. See [display options](#display-options).
- **Restores the taskbar icon.** The patch reads both icon sizes from the installed `Magicka.exe`. It gives the window a temporary taskbar identity during startup, then returns it to normal grouping. It leaves shortcuts, pinned applications and the system icon cache alone.
- **Prevents runaway retries in `GameSparks.Api.dll`.** On the original SDK, the delay calculation overflows at attempt 21 with the default settings. The patch caps the delay before converting it to a 32-bit integer. It preserves the SDK's random delay and handshake offset.
- **Handles Winsock error 10055 in `GameSparks.dll`.** If a connection attempt fails synchronously with this error in either DNS callback, the patch closes the failed socket and lets the existing SDK callback report the error. Other exceptions still propagate.
- **Closes sockets after a failed stream setup.** If the peer disconnects during setup, GameSparks now releases that attempt's socket before notifying the error handler. The handler can open a replacement connection without the old cleanup closing it. The patch leaves established connections and certificate checks unchanged.
- **Enables Large Address Aware (LAA)** in `Magicka.exe`. This lets the 32-bit game address up to 4 GiB of virtual memory on 64-bit Windows. Individual allocations can still fail.
- **Loads robes on demand in offline games.** The game preloads the default wizard and loads other avatars from the profile when first requested. The first switch to a new robe may briefly pause the game. Multiplayer keeps the original preload behavior.
- **Reuses XNA effect templates.** Four constructors in `PolygonHead.dll` and `XNAnimation.dll` use XNA 3.1 cloning. Each effect keeps its own parameters. The game still selects the shader variant. Templates are released when the graphics device or effect pool is disposed.

The installer also places `MagickaFix.dll` next to `Magicka.exe`. Keep it there until you restore the original files. The patch leaves saves, graphics settings, DirectX, Steam API files and launch options alone.

The patch leaves online features enabled. It does not change system TCP settings or guarantee that an unavailable service will connect. Graphics device loss and a separate D3DX9 access violation remain unresolved. Compatibility with other patches that edit the same files has not been established.

## Display options

For a black screen with working audio and controls, try windowed mode. If the menu is visible, turn off **Fullscreen** in the game's graphics options, select the desktop resolution and save. Start the game normally through Steam. At each launch the patch uses the saved mode and removes the frame when the windowed back buffer matches the current monitor. It leaves the selected resolution, refresh rate and quality settings alone.

If the menu stays black, the game may still be using its saved fullscreen setting. This build reads `Settings.sav` after processing the `-window` argument. The installer never rewrites that file. A successful windowed launch does not establish the cause of every black screen.

For a regular window at desktop resolution, add `-magicka-framed` to **Steam → Properties → General → Launch Options**. Remove it to enable automatic borderless mode again. Exclusive fullscreen remains available through the game menu. The taskbar fix works independently of the frame setting.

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
    GameSparks.Api.dll
    GameSparks.dll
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

### Upgrade from an earlier patch

Close the game. Update the project files in the existing `Magicka_fix` directory, preserving `.local`. Run `.\Patch.ps1 Install` followed by `.\Patch.ps1 Status`. The installer verifies the existing backup and both SDK files before restoring the originals and applying the new patch. It keeps the old backup. Look for `Socket cleanup active` and `Window and icon fixes installed` in the status message.

### Restore the original files

Close Magicka, open Windows PowerShell in the same folder and run the following command.

```powershell
.\Patch.ps1 Restore
```

The installer saves all five original files under `.local\backups\<id>\original`. The active backup ID is in `.local\active.txt`. **Keep the entire `Magicka_fix` folder, including `.local`, until you have restored the game.** Git ignores these files. Cleaning ignored files can destroy your backup. Restore removes the patch and returns the exact pre-patch executable, including a previously enabled LAA flag. Any settings you saved in the game remain in effect.

- **For subsequent updates**, restore the original files, update the sources, then run `.\Patch.ps1 Build` and `.\Patch.ps1 Install`. Repeating `Install` on an intact combined installation only verifies the current files.
- **Before a Steam update or file verification**, restore the original game files when possible. Run `.\Patch.ps1 Status` afterward. An update may overwrite some or all patched files. Support for new builds requires a review of the changed code and fresh tests.
- **If Steam has already replaced files**, the installer refuses to overwrite unknown changes. Preserve the backup and use Steam's file verification to recover the official files if needed. Avoid copying an older executable over an updated game.

## Test results

### GameSparks

Before the network fix, four crash dumps showed Winsock error 10055 in the same GameSparks callback after roughly 20 to 22 minutes. In one live session, the number of local TCP ports held by the game rose from 22 to 1,265 in 64 seconds. Most were in `CLOSE_WAIT`.

An offline test on the original SDK reproduced the timer exception at attempt 21. The patched SDK passed 10,000 consecutive timer calculations. The tests also simulated a synchronous 10055 and verified one error callback, socket cleanup and propagation of an unrelated error. No external server was contacted during these tests.

With the retry fix alone, one live session lasted over 36 minutes without a crash. The rapid spike did not recur, but the number of sockets in `CLOSE_WAIT` rose from 51 at minute 23 to 68 at minute 33.

### Socket cleanup

To reproduce the slower leak, a local peer on `127.0.0.1` closed its sending side as soon as TCP connected. In the same 12-attempt test, the previous version left **12 sockets** in `CLOSE_WAIT` and the updated version left **zero**. Both reported all 12 errors. A separate regression test repeated the failure 65 times and verified that a replacement connection installed by the error callback could still send data. These tests cover setup failures only.

### Graphics

In one local XNA test, a separate process created **560 instances across four game effect classes** with the original and patched libraries. The patch reduced the increase in private memory by about **30%** in this test. Hardware, drivers and workload can affect the results.

| Measurement during effect creation | Original | Patched |
| --- | ---: | ---: |
| Increase in private memory | 162.7 MiB | 114.4 MiB |
| Increase in virtual address space used | 171.8 MiB | 123.9 MiB |
| Elapsed time | 359 ms | 195 ms |

These measurements cover effect creation only. They cannot predict total campaign memory usage or the frequency of crashes.

### Window and taskbar

In a live Steam session on a 1920×1080 display, the framed window had a 1920×1067 client area. The borderless window covered the full 1920×1080 display across three launches. Windows initially showed a generic taskbar icon even though the window supplied both sizes of the game icon. The patch clears a temporary AppUserModelID three seconds after the window appears. In the final Steam test, the taskbar button then showed the Magicka logo without manual intervention. The icon may look generic briefly during startup.

The XNA tests switch between desktop and smaller resolutions twice, check the back buffer and client size, and repeat with `-magicka-framed`. They also check that both icons contain visible pixels and that the window timer clears the temporary taskbar identity. The automated tests use a separate window and leave the actual desktop mode unchanged.

### Run the tests

Close the game and run `.\Patch.ps1 Test`. The script rebuilds the tools and uses copies of the game files under `.local`. The socket test opens a temporary listener on the local loopback interface only. No external service is needed. Test copies can take up disk space. Keep the active backup intact.

The suite checks independent parameters, resource disposal, offline avatar loading, level resets, multiplayer preloading with a simulated profile, both supported executables, rejection of unknown files and rollback after a locked DLL. Expected failures appear during the rejection tests. A successful run ends with `ALL TESTS PASSED`.

## Report a problem

[Open a GitHub issue](https://github.com/Kozinas/Magicka_fix/issues/new) with the game build, Windows version, game mode, level, selected robe and steps to reproduce the crash. Include any error text, whether it happened before installing the patch and whether you had other mods installed.

Windows may record a crash in the Application event log or under `%LOCALAPPDATA%\CrashDumps`. Remove personal information from logs. **Do not post memory dumps, saves or game binaries publicly.**

## License

The [MIT license](LICENSE) covers this project's original code and documentation. Magicka, its assets, XNA and Mono.Cecil belong to their respective owners and are excluded from this repository.
