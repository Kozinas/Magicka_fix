# Developer guide

Players can use the [published Windows installer](README.md#install-in-three-steps). This guide covers building and testing the source on `main`, including the [co-op changes](README.md#co-op-changes). Record the commit from `git rev-parse --short HEAD` with each test result. A local build can still display the previous release number.

## Build a single Windows executable

Use 64-bit Windows, Windows PowerShell 5.1, .NET Framework 3.5 and 4.8 with their 32-bit C# compilers, and the game's XNA 3.1 runtime. Review the scripts and follow your organization's execution policy. The graphical installer has no PowerShell dependency.

From the repository root, run the build script.

```powershell
.\Build-Setup.ps1
```

The script fetches Mono.Cecil 0.11.5 from NuGet into `.local\packages` on first use. It checks the package and net40 DLL hashes and builds the CLR 2 game runtime separately from the CLR 4 Windows installer. The installer embeds the runtime, Mono.Cecil and both license texts as resources. It has no direct XNA dependency. The output folder is `.local\release`. Only `MagickaFix-Setup.exe` is needed at runtime. Its companion `.sha256` file verifies the specific build.

## Test on game copies

Place the checkout in the game's `Magicka_fix` folder for these tests. Use Steam build 4143032 and close the game. Both suites create isolated copies under `.local`. Keep the original backups intact. The Direct3D tests require a desktop session with a working graphics device.

```powershell
.\tests\Test-Setup.ps1
.\Patch.ps1 Test -CecilPath .\.local\packages\Mono.Cecil.dll
```

The GUI suite references the packaged EXE in an isolated Downloads directory. It uses a second library path containing spaces and checks the install button, resource list, XNA prompts, integrity checks, rollback, repeat installation and unsupported builds. It simulates missing components without modifying Windows. The runtime tests include a loopback-only TCP listener and intentional failure cases. The final line of the runtime suite must read `ALL TESTS PASSED`.

For the legacy developer CLI, use `.\Patch.ps1 Status`, `.\Patch.ps1 Install` and `.\Patch.ps1 Restore`. Build first as described above. The CLI accepts an explicit `-CecilPath` or the `MAGICKA_CECIL` environment variable. Its status and backup checks use the same installer logic as the GUI.

### Steam verification recovery

The GUI suite starts with an executable that already has the 4 GB flag, installs the patch, then copies supported Steam files over the patched game while leaving the runtime and backup in place. The suite checks that closing setup changes nothing, the existing **Install patch** button repairs the installation, and **Restore** returns the stock executable. It checks the old backup separately. Other cases cover a missing or locked runtime, a partial restore and unknown changes to the executable or DLLs.

Pass the [v1.0.2 installer](https://github.com/Kozinas/Magicka_fix/releases/download/v1.0.2/MagickaFix-Setup.exe) to verify that a complete v1.0.2 installation needs no changes.

```powershell
.\tests\Test-Setup.ps1 -PreviousSetup .\.local\previous\v1.0.2\MagickaFix-Setup.exe
```

### Automated co-op checks

The runtime suite runs the following tests on patched copies without joining a Steam lobby.

| Test | What it checks | Limits |
| --- | --- | --- |
| [Avatars.cs](tests/Avatars.cs) | Default robe preload, lookup by name and ID, cache reset and unknown IDs in offline, host and client states | Uses a synthetic profile and content manager. |
| [Scenes.cs](tests/Scenes.cs) | Two owners share a real level. Its effects survive the first unload and the previous level becomes collectible after the last owner releases it. | Alternates two Havindr levels over four cycles. The ten-cycle measurements in the README came from a separate comparison. |
| [ClientSync.cs](tests/ClientSync.cs) | The real empty-queue wait stays active until client replacement, disposal or shutdown is signalled. The x86 runtime compiles the modified menu and exit methods. | Simulates session changes and flags. It does not run the full Steam disconnect or menu flow. |

To test the upgrade, pass a copy of the [published v1.0.0 installer](https://github.com/Kozinas/Magicka_fix/releases/download/v1.0.0/MagickaFix-Setup.exe). The test checks its SHA-256, installs the old version on a disposable copy, clicks **Update patch** in the new version and checks the co-op hooks, previous backup and restoration hashes. Repeat with the [v1.0.1 installer](https://github.com/Kozinas/Magicka_fix/releases/download/v1.0.1/MagickaFix-Setup.exe) to verify that the current patch stays intact. Each run also tests a clean installation.

The GUI suite injects a substitute for the Windows shell call. It checks the exact Steam URI, automatic window closure, and retry after a failed request. It does not start Magicka or Steam.

```powershell
.\tests\Test-Setup.ps1 -PreviousSetup .\.local\previous\v1.0.0\MagickaFix-Setup.exe
.\tests\Test-Setup.ps1 -PreviousSetup .\.local\previous\v1.0.1\MagickaFix-Setup.exe
```

### Live co-op checks

Record each player's role, game build, patch commit and the chapter being tested. Use a stable test PC for each player. Stop if Windows becomes unresponsive.

1. Host a campaign, join with a second player and change scenes several times. Record which player reaches the next scene and whether loading completes.
2. Join a session in progress, select a different robe and revive a player. Verify the robe and equipment on both screens.
3. Have the host leave during a transition. Check that the client can leave the old session, join a newly created lobby and return to the menu. Repeat with the client exiting the game instead of reconnecting.
4. Confirm the client still waits for a connected host on a slow load. Record any difference between an orderly departure and an unexpected disconnect.

Track the results in [PLAN.md](PLAN.md#client-recovery-after-losing-the-host). An orderly exit alone cannot verify recovery from a host crash.

## Publish an audited build

A source push to `main` alone leaves the downloadable installer unchanged. The [release workflow](.github/workflows/release.yml) publishes a reviewed package when the release manifest or workflow changes on `main`, or when manually dispatched.

1. Update the version in the setup sources, build, test and review the local executable. Verify the SHA-256 file matches those exact bytes.
2. Commit the sources and documentation on a clean branch. Keep the runtime, game files and backup folders out of the source commit.
3. Create a new version tag using the command below, substituting the version of the tested build. The script adds the installer and checksum to a separate packaging commit using a temporary index. The branch stays source-only.
4. Inspect the tag diff. It must add exactly the EXE and its checksum. Push the branch and the reviewed tag.
5. Update the download links in the README and record the published tag and local checksum in `.github/release.json`. Commit these changes and push to main. The release workflow verifies the tagged binary against the reviewed checksum before publishing the same bytes without rebuilding them.

```powershell
.\New-ReleaseTag.ps1 -Tag v1.0.0
git diff --stat HEAD v1.0.0
git push origin main
git push origin refs/tags/v1.0.0
```

Download the published asset and verify its hash against the tested local copy. Never overwrite an existing release tag.
