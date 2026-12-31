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

The suite accepts the published installers from v1.0.0 through v1.0.8 for [upgrade tests](#automated-co-op-checks).

### Water and renderer tests

In v1.0.8 the Swamp loader reached the XNA bytecode constructor through Level.ChangeScene, GameScene.LoadLevel, LevelModel, Liquid.Read and RenderDeferredLiquidEffect. XNA raised 0x8007000E in CreateEffectFromCode. The dump matched the final visual effect ID, effect type and 64-byte transform of sw_s2. The loader creates independent water effects while the renderer also uses a separate shared water effect.

[Rewrite.cs](src/Rewrite.cs) redirects the remaining 12 direct renderer bytecode constructors. This includes the post-processing base used by transitions and the GUI constructor that initializes its transform before the XNA call. The installer checks all 15 PolygonHead template calls and the pool registration in RenderManager.Initialize. XNAnimation retains its separate template hook.

[RendererEffects.cs](src/RendererEffects.cs) prepares 24 embedded renderer variants and the character shader for the global pool before the game creates its first lighting source. The native pool and all of its effects belong to the same D3DX library. The XNA pool retains its managed identity. Failed group validation releases staged resources and keeps the group on XNA. Transitions and other calls with a null pool use independent copies without joining a global pool. Templates are released on pool or device disposal. The content camera group remains separate.

[EffectRendering.cs](tests/EffectRendering.cs) calls the real renderer initialization method, compares parameter names, technique names and camera matrices for 23 effect types with an XNA reference pool, and checks device reset, partial group fallback and isolation. [Scenes.cs](tests/Scenes.cs) loads the eight Swamp models, including eleven water surfaces. It draws the two surfaces in sw_s2 to a 64 by 64 target using the game materials, geometry and draw method. Both the Default and Depth techniques matched the XNA reference pixel for pixel with the global and independent water effects. Two additional local builds simulated loss of D3DX9_43 and loss of both newer libraries. Both passed the graphics and scene tests without changing Windows.

A separate x86 Large Address Aware test process reserved uncommitted ranges below 2 GiB. Each test used a fresh device and kept all copies alive through the loop. Existing heap space remained available.

| Budget for new low address reservations | Water on v1.0.8 | Water on packaged v1.0.9 | Mixed effects on packaged v1.0.9 |
| --- | --- | --- | --- |
| Unrestricted | 160 of 160 | 160 of 160 | 464 of 464 |
| 4 MiB | 69, then 0x8007000E | 160 of 160 | 464 of 464 |
| 0 MiB | 20, then 0x8007000E | 160 of 160 | 464 of 464 |

The mixed test repeated 29 construction paths 16 times, including lighting, lava, particles, UI and transitions. These budgets measure sensitivity to address availability. The game dump lacks a full address map. The tests do not recreate a full game session or establish that every graphics allocation will succeed.

For live testing, load the first Swamp checkpoint, transition into the second scene and check the water, reflections, freezing and camera. Repeat after switching windows and with a second player. Check lava, shadows, lighting and menus in other chapters.

### Shared shader tests

[ContentEffects.cs](src/ContentEffects.cs) prepares one pool per graphics device for 25 content assets and the local XNAnimation character shader. The catalog includes the renderer's camera source, mist and the 23 direct Effect subclasses. [Rewrite.cs](src/Rewrite.cs) checks every shader load against that catalog and redirects the local camera source on device reset. The global lighting pool uses the original provider through v1.0.8. Version 1.0.9 handles that pool separately.

The factory creates the new native pool and its effects in the same D3DX module. It preserves the XNA pool identity for managed lookups. A temporary content manager reads the original bytecode and releases the temporary XNA objects. A missing asset or a mismatched catalog during group preparation discards the partial group. The original loader then handles requests for the device. Missing game assets can still cause normal game loading errors.

[EffectRendering.cs](tests/EffectRendering.cs) checks two NPCs, health bars, the camera and a skinned character. It changes View, Projection and ViewProjection independently, verifies local Bloat values, resets the device, recreates the camera and unloads the content manager. An incomplete catalog on a second device exercises group fallback. Separate test builds simulated missing D3DX9_43 and missing both newer DLLs without changing Windows.

A separate x86 harness restricted new virtual address reservations below 2 GiB to a 4 MiB budget. This is a synthetic test. Existing heap capacity remained available. The real dumps do not contain a complete address map.

| Workload | v1.0.7 | Packaged v1.0.8 |
| --- | --- | --- |
| NPC invisibility | 81 copies, then 0x8007000E in Effect | 768 copies plus four UI effects |
| Health bars | 49 copies, then 0x80131509 in EffectParameter | 192 copies |

Both error codes and the affected XNA methods matched the two game dumps. The production update also completed both tests with no additional low range left for new reservations. These counts do not predict a live memory limit.

For live testing, enter chapter 7 from the previous chapter and again from the menu. Check the cutscene, health bars, invisible characters, camera movement and shadows. Repeat with a second player and check for visual changes after switching windows.

### Equipment and rendering tests

[EffectFactory.cs](src/EffectFactory.cs) uses the [D3DXFX_LARGEADDRESSAWARE flag](https://learn.microsoft.com/en-us/windows/win32/direct3d9/d3dxfx) on templates that have no effect pool. The flag on Magicka.exe alone did not protect the old effect constructor in the equipment test. The factory uses the x86 Windows system directory, preferring D3DX9_43 and then D3DX9_42. No native library ships in the installer. The Steam DirectX installer includes the August 2009 x86 package for D3DX9_42.

The native interface uses the device pointer from XNA 3.1 and transfers each new effect to XNA's own GetManagedObject method for resource tracking. XNA stores the bytecode and options for recreation. Missing compatible libraries or incompatible binding metadata leave XNA in charge of creation. In v1.0.7 a shared EffectPool always stayed with the original provider. This change does not cover every effect loaded from a content file.

[EffectRendering.cs](tests/EffectRendering.cs) loads 17 Battlefield equipment models with eight independent content managers. It checks all 136 effects, resets the device, unloads one owner and then checks the remaining owners. It also draws a test shader, reads back colors before and after reset, checks independent clone lifetimes and verifies which module owns each native effect. The test covers the installed providers and simulates the missing-provider path without removing Windows components.

A separate x86 test loaded the Battlefield scene model and character assets before retaining eight sets of equipment. It reserved uncommitted virtual ranges inside the test process. The budget describes the address range left for new reservations below 2 GiB. Existing heap capacity remained available. The game dump does not establish a corresponding budget.

| Budget | Order | v1.0.6 | Packaged v1.0.7 |
| --- | --- | --- | --- |
| 128 MiB | Forward | 136 of 136 | 136 of 136 |
| 4 MiB | Forward | 60 of 136 | 136 of 136 |
| 4 MiB | Reverse | 62 of 136 | 136 of 136 |

The control failed with an access violation inside the XNA effect copy constructor. The campaign dump showed an allocation failure at the same call site. This comparison supports the mitigation without establishing the exact cause of the live failure. For live verification, load chapter 5 from the menu, check equipment textures and lighting, then change scenes. Repeat with another player if possible.

### Chapter cache tests

The chapter loader used to preload 16 RadialBlur instances. In a v1.0.5 fixture the pool still held 16 entries after shutdown. The sampled effect had been disposed, but its vertex buffer, index buffer and vertex declaration remained live. The v1.0.6 patch removes this startup allocation, retains the original empty-pool creation path and disposes the buffers of returned effects during shutdown. The game still initializes its gameplay pools at the original sizes.

[ChapterCaches.cs](tests/ChapterCaches.cs) inspects the installed call site and uses the original shader on an XNA 3.1 device. It checks eight cycles of first use, independent parameters, reuse, an outstanding effect, late return and repeated cleanup. It invokes the idle-pool cleanup on 15 real static collection fields populated with test entries. It checks that an older state cannot clear the newer state's pools and that the active rail list is untouched.

A separate run with the packaged files created 32 simultaneous blur effects in each of 40 cycles. All instances preserved independent parameters, and all sampled graphics resources were disposed after return and shutdown. The test does not simulate a complete campaign, a real multiplayer session or a Steam launch.

For live verification, complete the Havindr boss battle and enter the next chapter without restarting. Cast a push spell several times and check the first use and subsequent blur effects. Repeat with a second player if available and report any pause, missing effect or crash.

### Static level geometry

The Havindr boss transition failed in the XNA effect copy constructor while the static geometry reader was loading the level. The engine originally read every root before constructing the render data for all three channels. The v1.0.5 reader fills all three entries for one root at a time. It disposes only the inline RenderDeferredEffect after the render entries have copied their materials. The drawing code uses the renderer's own effect. Other effect types and the geometry buffers keep their original lifetimes.

The isolated comparison covered 3,115 roots from 59 distinct campaign level models. It compared material fields, texture asset paths, technique choices, bounding boxes and render flags against v1.0.4 for all three channels. It also checked the per-process vertex and effect keys and confirmed that the buffers and referenced textures were still usable. This was a separate comparison with the packaged build. It did not compare rendered frames.

For the pressure test the x86 harness loaded and unloaded the city, retained 100 additional effects and reserved the remaining available address ranges below 2 GiB in its own process before loading the arena. Existing heap space remained available. The v1.0.4 process failed in the effect constructor after registering 31 effects. The packaged v1.0.5 build loaded all 33 roots. The test raised an access violation on v1.0.4, while the reported game session returned an allocation failure. Both failures occurred in the same constructor. The test does not reproduce the exact memory layout of the player's session.

For live verification, enter the Chapter 4 arena from the city. Check that geometry, shadows, reflections and textures look correct and that the fight begins. Repeat after an extended session and in co-op.

### Chapter 3 model cleanup

The shared content manager counts references to each asset. XNA also keeps a list of objects created while reading an XNB file. The game can release its last reference while this second list still keeps the model's buffers and effects alive.

The patch records inline mesh resources separately for each read. When the last owner unloads, it removes those entries from XNA's list. The game still disposes skinned models and level models. Plain model buffers held by other code remain usable. Unloading a scene leaves external textures under their own reference counts. The patch neither forces garbage collection nor changes DirectX, shaders or graphics settings.

A separate x86 XNA test loaded the Highlands ruins, village and 30 model references from 15 village spawn types. After six load and unload cycles with collection for measurement, v1.0.3 retained 569 XNA entries. The candidate retained zero after each unload. In another test, after two warm-up cycles the harness reserved address ranges in its own process, leaving a 16 MiB budget below 2 GiB. With no forced collection during the measured cycles, v1.0.3 failed on cycle four and the first candidate completed 26 cycles including warm-up. A separate run with files installed by the packaged v1.0.4 EXE completed 40 cycles including warm-up. These figures come from an isolated asset loader. They do not establish a safe memory threshold or guarantee that a long campaign will complete.

A control kept all effects alive and repeatedly constructed SkinnedModelBasicEffect instances. With the same four initial effects, v1.0.4 created 160 more with a 128 MiB low-address budget. At 16 MiB it still failed after 24 with an invalid read at d3dx9_31.dll offset 0xFC0AD, matching v1.0.3. Model cleanup cannot recover memory belonging to live objects or change how DirectX interprets addresses.

To check the actual transition, play from earlier in Chapter 3 into the ruins and enter the village. Record session duration, whether the village loads and whether character models, water and effects render correctly. Repeat from the saved checkpoint in a new process if necessary. Keep the original save and dumps private.

### Automated co-op checks

The runtime suite runs the following tests on patched copies without joining a Steam lobby.

| Test | What it checks | Limits |
| --- | --- | --- |
| [Avatars.cs](tests/Avatars.cs) | Default robe preload, lookup by name and ID, cache reset and unknown IDs in offline, host and client states | Uses a synthetic profile and content manager. |
| [Scenes.cs](tests/Scenes.cs) | Checks all three geometry channels, deferred effect disposal, shared buffers and textures, skinned and plain model lifetimes, and unknown resource handling. | Five Havindr loads including the boss arena and four Highlands transitions. Larger comparisons used separate test processes. |
| [ClientSync.cs](tests/ClientSync.cs) | The real empty-queue wait stays active until client replacement, disposal or shutdown is signalled. The x86 runtime compiles the modified menu and exit methods. | Simulates session changes and flags. It does not run the full Steam disconnect or menu flow. |

Use a copy of a [published installer](https://github.com/Kozinas/Magicka_fix/releases) to test an upgrade. The test checks its SHA-256, installs it on a disposable copy, clicks **Update patch** in the new version, and checks the chapter, geometry, model cleanup and co-op hooks, previous backup and restoration hashes. It also checks a repeated installation of the current build and a clean installation.

The GUI suite injects a substitute for the Windows shell call. It checks the exact Steam URI, automatic window closure, and retry after a failed request. It does not start Magicka or Steam. During v1.0.6 testing, one simulated launch after a clean install failed the automatic close check. The full repeat run passed for all six previous versions. The cause of the intermittent failure is unknown.

```powershell
.\tests\Test-Setup.ps1 -PreviousSetup .\.local\previous\v1.0.0\MagickaFix-Setup.exe
.\tests\Test-Setup.ps1 -PreviousSetup .\.local\previous\v1.0.1\MagickaFix-Setup.exe
.\tests\Test-Setup.ps1 -PreviousSetup .\.local\previous\v1.0.2\MagickaFix-Setup.exe
.\tests\Test-Setup.ps1 -PreviousSetup .\.local\previous\v1.0.3\MagickaFix-Setup.exe
.\tests\Test-Setup.ps1 -PreviousSetup .\.local\previous\v1.0.4\MagickaFix-Setup.exe
.\tests\Test-Setup.ps1 -PreviousSetup .\.local\previous\v1.0.5\MagickaFix-Setup.exe
.\tests\Test-Setup.ps1 -PreviousSetup .\.local\previous\v1.0.6\MagickaFix-Setup.exe
.\tests\Test-Setup.ps1 -PreviousSetup .\.local\previous\v1.0.7\MagickaFix-Setup.exe
.\tests\Test-Setup.ps1 -PreviousSetup .\.local\previous\v1.0.8\MagickaFix-Setup.exe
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
