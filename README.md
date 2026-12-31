# Magicka Fix

[**Download MagickaFix-Setup.exe v1.0.9 for Windows**](https://github.com/Kozinas/Magicka_fix/releases/download/v1.0.9/MagickaFix-Setup.exe) &nbsp; · &nbsp; [Release notes](https://github.com/Kozinas/Magicka_fix/releases/tag/v1.0.9) &nbsp; · &nbsp; [SHA-256 checksum](https://github.com/Kozinas/Magicka_fix/releases/download/v1.0.9/MagickaFix-Setup.exe.sha256)

An unofficial patch for **Magicka 1.10.4.2** on **64-bit Windows 10 and 11**, Steam build **4143032**. It reduces loading memory use, fixes two GameSparks connection problems and supports borderless windows at desktop resolution.

**Did Steam restore your game files?** Open v1.0.9. If **Game files** shows **Ready to reinstall**, select **Install patch**. Setup keeps your previous backup. You can skip **Restore** and leave the game folder as it is.

**Already patched?** For v1.0.0 through v1.0.8, open v1.0.9 and choose **Update patch** for the [water and renderer fixes](#water-and-renderer-effects-in-v109). Setup keeps your previous backup.

## Install in three steps

1. **Close Magicka.** Download **MagickaFix-Setup.exe** using the link above. You can leave it in Downloads. The source archives on GitHub are for developers.
2. **Double-click the installer.** It searches Steam libraries, including those on other drives. Check the folder shown. If needed, choose **Browse** and select `Magicka.exe`. To find it in Steam, open Magicka's **Manage** menu and choose **Browse local files**.
3. **Choose Install patch**, **Set up and install** or **Update patch**, depending on the detected installation. Complete any Microsoft prompts. When you see **Patched and verified**, select **Play on Steam**. Setup closes when Windows accepts the launch request. If Windows cannot open Steam, select **Try again**. Future launches work normally from Steam.

The installer contains the patch runtime and Mono.Cecil. You do not need a console, PowerShell permissions, Visual Studio, a separate library download or a particular folder name. If you started with the older script instructions, close PowerShell and open the EXE. Leave any existing backups in place.

**The installer is unsigned.** Windows may display a publisher warning. Use the download link above from this repository's GitHub release and follow the security policy on your PC. No game binaries are distributed.

## What the installer handles

| What you see | What to do |
| --- | --- |
| **Compatible** | Choose **Install patch**. Setup backs up the original files, applies the changes and verifies the results. |
| **Setup required** | Choose **Set up and install**. For an existing patch, choose **Set up now**. The installer checks the prerequisites again before continuing. |
| **Update available** | Choose **Update patch**. Your previous backup is kept. |
| **Magicka is running** | Exit the game and select **Check again**. Setup never closes the game. |
| **Windows denied access** | Verify the game folder and the installer source. If allowed, select **Reopen as admin**. |
| **Ready to reinstall** | Choose **Install patch** to reapply the fixes. Choose **Restore** only if you want to remove the remaining patch files. |
| **File verification failed** | Use **Copy details** to identify the affected file. Check the Steam build and other mods. Setup refuses to overwrite unrecognized files. |

### Windows components

The installer runs on .NET Framework 4.8. The game needs .NET Framework 3.5 and XNA Framework 3.1. **If both are installed, the patch works offline.** Steam may still require a connection to start the game.

- For missing .NET 3.5, setup opens Windows Features. On Windows 11 build 28000 or later it downloads the standalone installer from Microsoft.
- For missing XNA 3.1, setup looks for the Microsoft installer supplied with Magicka first. If the local package is absent or unrecognized, setup downloads the verified package from Microsoft.
- Windows may ask for permission, license acceptance, an internet connection or a restart. After a restart, reopen Magicka Fix. If Microsoft setup offers **Repair** for a missing component, use it.
- The installer checks package hashes before it starts a downloaded file. It does not download game files, change execution policies or disable security tools.

## Restore or update

Close Magicka and reopen the installer. Choose **Restore** and confirm to undo the current patch. Setup preserves an already restored, supported executable, including its current Large Address Aware flag. To check for an upgrade, download the latest installer and open it. An existing installation of the current patch will be verified.

**Keep `Magicka_fix\.local` inside the game folder.** It holds the backups and installation record. The installer itself can be moved or downloaded again. Restoring the patch leaves your saves, graphics settings and shared Windows components in place.

After Steam verifies the game, open the latest installer. Setup recognizes the supported Steam executable with or without the 4 GB flag, even if the flag changed during verification. **Install patch** creates a fresh backup using the recovered executable. A later **Restore** returns you to that state.

If you see **File verification failed**, choose **Copy details** to identify the file. A new Steam build, an unrelated modification or a damaged backup still requires investigation. Keep your backup and avoid copying an older executable over a new build.

## Water and renderer effects in v1.0.9

A crash during the first scene transition in chapter 9 (Swamp) occurred while the game created a water shader. Version 1.0.9 changes how the renderer creates water effects throughout the game. It also covers the remaining embedded shaders used for lava, lighting, particles, menus and screen transitions.

The original shader code, resolution and graphics settings stay unchanged. The renderer prepares its shared effects together at startup, which can add some loading time. If neither compatible DirectX library is available, the affected effects use the older XNA provider and allocation failures can still occur.

The [graphics tests](BUILDING.md#water-and-renderer-tests) loaded all eight Swamp models and compared both water surfaces in the second scene. Color and depth output matched the XNA reference. In a separate stress test v1.0.8 failed after 69 or 20 water effects, depending on available address space. The packaged update created all 160 in each run. These are synthetic workloads. The live transition and co-op still need testing.

## Chapter startup and shared effects in v1.0.8

Two crashes occurred while loading characters and starting a cutscene. The first involved an NPC invisibility effect. The second occurred when the game prepared the health bars. This update covers the same loading paths across chapters.

The patch prepares 25 content shaders together with the character model shader. They keep receiving shared camera updates after a graphics device reset. The first load may take slightly longer. Shader code, resolution and graphics quality stay unchanged.

The patch automatically uses the Windows copy of `d3dx9_43.dll` or `d3dx9_42.dll`. If neither is available or the shader group fails validation, the whole group stays on the original XNA path. In that case, these crashes can still occur. Setup does not replace DirectX files.

The [isolated tests](BUILDING.md#shared-shader-tests) reproduced both errors on v1.0.7. The packaged v1.0.8 completed the same workloads. Loading a real save and playing a co-op session still need verification.

## Equipment and model effects in v1.0.7

This update targets a crash during the loading of a saved campaign at the start of Battlefield. The game failed while creating a graphics effect for a character's equipment. The change applies to the same model effect constructors across all levels.

For model effects without a shared pool, the patch uses the system copy of `d3dx9_43.dll` or `d3dx9_42.dll` to create a template that can handle addresses above 2 GiB. The game still chooses the shader and each model has independent parameters. Version 1.0.7 kept all pooled effects on the original XNA path. If neither library is available, XNA handles all effects as before. The installer leaves Windows DLLs alone.

The [equipment tests](BUILDING.md#equipment-and-rendering-tests) passed on the packaged update. A real save load and a co-op session are still needed to confirm the result in play.

## Chapter loading in v1.0.6

Magicka used to create 16 radial blur effects at the start of a chapter. A crash dump showed that Magicka ran out of memory while creating one of these effects. The patch uses the game's existing on-demand constructor and reuses returned effects. A spell that needs blur may take slightly longer on first use.

On chapter shutdown the patch releases the buffers and vertex declarations of idle blur effects. It also clears 15 spell and entity pools before the game collects unused objects. Shared meshes, active rails, graphics settings and shader selection stay unchanged.

The change applies to chapter initialization across the game. The [isolated tests](BUILDING.md#chapter-cache-tests) cannot establish whether a long campaign will complete without a crash. Live single-player and co-op checks are still open.

## Level loading in v1.0.5

The loader used to keep a temporary effect for every section of static level geometry until the level was unloaded. It now copies each section's material into the three render channels and releases that temporary effect before loading the next section.

This applies to **every level using the same geometry reader**, in single-player and co-op. Character models and other readers keep their own loading paths. The patch preserves graphics settings, texture resolution and shader selection.

In an isolated XNA test, the Havindr boss arena loaded under address pressure that caused v1.0.4 to fail. The material data matched v1.0.4 across 59 campaign models. Live rendering and long play sessions still need testing. See [test details and limits](BUILDING.md#static-level-geometry).

## Chapter 3 loading fix

Version 1.0.4 releases stale references to effects and buffers from unloaded models. It keeps resources available while another scene uses them. The 4 GB flag, graphics settings and resolution stay unchanged.

In a separate XNA test, the Highlands ruins and village left 569 tracked objects after six cycles on v1.0.3 and zero on v1.0.4. The packaged update completed 40 load and unload cycles under address pressure. A separate test with all effects still in use could still reproduce the DirectX 9 crash. A long campaign needs [live testing](BUILDING.md#chapter-3-model-cleanup).

## What v1.0.9 includes

- **Uses a borderless window at desktop resolution.** Turn off fullscreen in Magicka and match the game resolution to your display. Smaller windows keep their frame. See [display options](#display-options).
- **Restores the taskbar icon.** The patch reads both icon sizes from the installed `Magicka.exe`. It gives the window a temporary taskbar identity during startup, then returns it to normal grouping. It leaves shortcuts, pinned applications and the system icon cache alone.
- **Prevents runaway retries in `GameSparks.Api.dll`.** On the original SDK, the delay calculation overflows at attempt 21 with the default settings. The patch caps the delay before converting it to a 32-bit integer. It preserves the SDK's random delay and handshake offset.
- **Handles Winsock error 10055 in `GameSparks.dll`.** If a connection attempt fails synchronously with this error in either DNS callback, the patch closes the failed socket and lets the existing SDK callback report the error. Other exceptions still propagate.
- **Closes sockets after a failed stream setup.** If the peer disconnects during setup, GameSparks now releases that attempt's socket before notifying the error handler. The handler can open a replacement connection without the old cleanup closing it. The patch leaves established connections and certificate checks unchanged.
- **Enables Large Address Aware (LAA)** in `Magicka.exe`. This lets the 32-bit game address up to 4 GiB of virtual memory on 64-bit Windows. Individual allocations can still fail.
- **Loads robes on demand in single-player and co-op.** The default wizard loads first. The first request for another robe may cause a brief pause.
- **Keeps content effects and character models in one address-aware pool** to preserve camera updates during chapter loads.
- **Uses address-aware templates for unpooled model effects** when a compatible DirectX 9 library is available.
- **Creates radial blur effects on demand** and releases idle chapter resources before the existing collection step.
- **Reduces peak memory use during level loading** by releasing temporary static geometry effects once their materials are copied.
- **Releases stale XNA references** to levels, character models, effects and mesh buffers after the last owner unloads them.
- **Stops waiting for a disconnected session** when the client is disposed or replaced, or when Magicka exits. The patch also stops menu navigation from looping at the last page.
- **Reuses XNA effect templates.** The renderer and character model constructors use XNA 3.1 cloning. Water, lighting and other global effects share camera values while independent effects keep their own parameters. The game still selects the shader variant. Templates are released when the graphics device or effect pool is disposed.

The installer also places `MagickaFix.dll` next to `Magicka.exe`. Keep it there until you restore the original files. The patch leaves saves, graphics settings, DirectX, Steam API files and launch options alone.

The patch leaves online features enabled. It does not change system TCP settings or guarantee that an unavailable service will connect. Graphics device loss, allocation failures and crashes in other D3DX9 paths remain possible. Compatibility with other patches that edit the same files has not been established.

## Display options

For a black screen with working audio and controls, try windowed mode. If the menu is visible, turn off **Fullscreen** in the game's graphics options, select the desktop resolution and save. Start the game normally through Steam. At each launch the patch uses the saved mode and removes the frame when the windowed back buffer matches the current monitor. It leaves the selected resolution, refresh rate and quality settings alone.

If the menu stays black, the game may still be using its saved fullscreen setting. This build reads `Settings.sav` after processing the `-window` argument. The installer never rewrites that file. A successful windowed launch does not establish the cause of every black screen.

For a regular window at desktop resolution, add `-magicka-framed` to **Steam → Properties → General → Launch Options**. Remove it to enable automatic borderless mode again. Exclusive fullscreen remains available through the game menu. The taskbar fix works independently of the frame setting.

## Compatibility and tests

The patch accepts the original game files or an otherwise original installation with just the 4 GB flag enabled. It verifies all five game files by SHA-256. This patch is experimental. Longer sessions, repeated level changes and live co-op still need testing. See the [project checklist](PLAN.md) and the [build and test guide](BUILDING.md).

The standalone installer was tested on game copies in a second Steam library. Tests simulated the Windows response to **Play on Steam** and checked that the window closes on success and stays open for retry on failure. The **Update patch** tests upgraded each published version from v1.0.0 through v1.0.8 to v1.0.9. They verified the renderer and shared shaders, effect factory, chapter cache, geometry, model cleanup and co-op changes, preserved the previous backup and restored all five original game files with matching checksums. Tests covered a fresh install through the graphical interface, repeated installation, recovery from an interrupted install, a locked file and a modified executable. Missing Windows components were simulated. Testing did not remove or reinstall the system runtimes.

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

## Co-op changes

Two host crashes returned `0x8007000E` while XNA was copying a graphics effect. One occurred during a scene change and the other while loading equipment for a player avatar. Version 1.0.1 targets both loading paths.

| Situation | What changes in v1.0.1 |
| --- | --- |
| Loading a co-op game | The game preloads the default wizard. It loads other robes on first use, including requests by profile ID. The first use of a robe may briefly pause the game. |
| Changing levels | Once the last owner releases a level, the patch removes stale XNA references to that level, its model and disposed graphics resources. Live resources stay available to other owners. |
| Losing the host during loading | A client waiting for a sync message stops waiting when the game disposes or replaces that client, or begins shutting down. An active client still waits for its host. |
| Returning to the lobby or leaving a session | Network menus stop trying to go back once there is no previous page. |

In a separate XNA process, we loaded and unloaded the same Havindr level ten times. These figures cover the test process after garbage collection.

| Measurement after ten cycles | v1.0.0 | v1.0.1 |
| --- | ---: | ---: |
| Entries left in the XNA tracking list | 3,320 | 0 |
| Managed memory | 18.8 MiB | 2.2 MiB |

**Pending [live co-op tests](BUILDING.md#live-co-op-checks)** include repeated scene changes, joining a new lobby after losing the host and exiting a disconnected game. The memory measurements cannot predict how often allocation failures will occur in a campaign. A reported whole-PC freeze remains undiagnosed.

## Report a problem

Choose **Copy details** in the installer, review the text for personal information and [open an issue](https://github.com/Kozinas/Magicka_fix/issues/new). Include your Windows version and the steps that led to the problem.

For a co-op issue, include the following details for each affected player.

- Host or client, patch version or source commit, chapter and location.
- What happened during loading, reconnection or exit, including any error message.
- Whether the other players stayed connected and whether Windows still responded.

**Keep memory dumps, saves and game binaries private.**

## License

The [MIT license](LICENSE) covers this project's code and documentation. The installer includes [Mono.Cecil 0.11.5 and its license](THIRD-PARTY-NOTICES.txt). You can read both licenses in **About and licenses**. Magicka and Microsoft components belong to their respective owners.
