# Magicka Fix project plan

The patch targets Magicka 1.10.4.2 on Windows, Steam build 4143032. It addresses loading memory use, GameSparks retries, co-op session recovery and borderless display. The [v1.0.3 installer](https://github.com/Kozinas/Magicka_fix/releases/tag/v1.0.3) includes the co-op changes from v1.0.1, closes after handing off to Steam and supports reinstallation after Steam verification. Live co-op testing is pending.

## Investigation and implementation

- [x] Compare crash stacks, identify the affected loading paths and record the hashes of the supported game files.
- [x] Set up Git, configure the remote, exclude game and user files and add the MIT license.
- [x] Compare XNA 3.1 effect construction with cloning. In an isolated test of 700 instances across five shader variants, the private memory increase fell from 189.0 MiB to 134.5 MiB.
- [x] Cache templates for four effect classes. Separate entries by graphics device, shader byte array, compiler options and effect pool.
- [x] In v1.0.0, load additional player avatars on demand in offline games. That release retains the original multiplayer preload behavior.
- [x] Support both the original executable and a copy with only the Large Address Aware flag enabled. Verify the flag after patching.
- [x] Implement file checks, backup, installation, status reporting and exact restoration.

## Verification and publication

- [x] Test independent effect parameters, resource disposal, avatar lookups and level cache resets.
- [x] Test both supported input executables, rejection of unknown builds, repeated installation and restoration on copies. Simulate a locked DLL during installation and verify automatic rollback.
- [x] Install locally and verify the resulting files. The campaign and settings hashes stayed unchanged during installation.
- [x] Launch through Steam and confirm that Magicka loads the runtime and both patched libraries.
- [x] Observe one live campaign session for over three minutes. The game wrote campaign saves and remained responsive. No new Magicka crash dump or Windows crash event appeared during that interval.
- [x] Prepare English installation, compatibility, testing and rollback instructions. Keep the public source tree free of game files, build output and backups.
- [ ] Test repeated loads of the affected campaign section and transitions between levels.
- [ ] Test a full co-op session, including joining an active game and changing robes.
- [x] Compare the new crash stacks with the earlier failures before expanding the patch.

## GameSparks update

- [x] Identify the repeated Winsock 10055 error in four crash dumps and verify rapid growth in the game's TCP port usage.
- [x] Reproduce the timer failure at retry 21 with the original SDK on x86 CLR 2, without sending network traffic.
- [x] Integrate bounded retry delays and synchronous socket failure handling in the patch.
- [x] Check both SDK files and preserve rollback for the original three-file installer.
- [x] Test a fresh installation, upgrade, error paths, network callbacks and restoration on isolated copies. The patched timer passed 10,000 updates. The simulated 10055 failure produced one completion and released the failed socket.
- [x] Update the instructions, install locally and verify file hashes. The five backed-up originals match the pre-patch files, and the installer left the saves, settings and Steam API untouched.
- [x] Include the network fix and its tests in the public source update.
- [x] Observe one live session past the previous crash window. At 23 minutes the game was responsive, with 52 TCP ports in use and no new Windows crash report.
- [x] Confirm slower socket accumulation after the retry update. TCP connections in CLOSE_WAIT grew from 51 at 23 minutes to 68 at 33 minutes.

## Socket lifetime

- [x] Reproduce the leak with the production SDK on the loopback interface. All 12 failed setups retained a socket in CLOSE_WAIT.
- [x] Release the affected socket on setup failure while preserving normal connections, retry delays and error reporting.
- [x] Test repeated disconnects, callback ordering, installation, upgrade and restoration on copies. The 65-attempt regression test also verifies a replacement socket can still send data.
- [x] Check the installed files and repeat the 12-attempt reproduction with the installed SDK. No sockets remained in CLOSE_WAIT and all errors were reported.
- [ ] Check the socket count across an extended live session with the cleanup fix.

## Windowed startup and taskbar icon

- [x] Confirm a successful windowed start and test a 1920x1080 borderless window in a live session. The original and patched executables contain identical, nonempty icon resources.
- [x] Apply a borderless frame at desktop resolution after Magicka reads its settings. Preserve exclusive fullscreen, smaller windows and the original graphics settings.
- [x] Set both window icon sizes from the local copy of Magicka and check that they survive frame changes.
- [x] Compare the actual Windows taskbar button with the window icons. A live test confirmed that an explicit window AppUserModelID restored the Magicka logo when the taskbar showed a generic icon.
- [x] Reproduce Explorer's generic group icon during a second Steam launch. Removing the temporary identity after startup restored the correct logo and normal window grouping.
- [x] Verify the automatic refresh after the window opens and exercise early disposal in the XNA test.
- [x] Exercise XNA window sizes, the frame override, both icon sizes and taskbar identity on copies. Verify upgrade and rollback from all three published versions and the first display test build.
- [x] Document the display behavior and install locally. Verify the five backup originals, all 24 files in SaveData and both Steam libraries.
- [x] Check the 1920x1080 borderless display across three Steam launches. Verify the actual taskbar logo on the final launch after the automatic refresh.
- [ ] Test additional monitor layouts and check for intermittent black screens over longer use.

## Graphical installer

- [x] Record the reports from a second PC. PowerShell blocked scripts in each new session. Status required a manual Mono.Cecil download. Missing XNA 3.1 raised DirectoryNotFoundException before the prerequisite instructions appeared. The GitHub ZIP also had a different folder name from the backup directory.
- [x] Build a portable Windows application with the patch runtime, a verified Mono.Cecil package and license notices. No PowerShell, compilation or file placement for players.
- [x] Locate Magicka in Steam libraries including secondary drives. Support manual selection, reject unknown builds and recover from locked files.
- [x] Detect system prerequisites, offer the game-supplied XNA installer and Windows .NET setup, and check again after setup.
- [x] Provide graphical installation, status, recovery, restoration and launch controls. Keep the existing backups and avoid changing saves or graphics settings.
- [x] Test the packaged application on isolated copies, including simulated missing prerequisites, rollback, prior installations, window rendering and a second library path.
- [x] Launch the single EXE from an empty directory and verify that it recognizes a previously patched Steam installation.
- [x] Update the English player guide and package the tested installer separately from the game.
- [x] Publish [version 1.0.0](https://github.com/Kozinas/Magicka_fix/releases/tag/v1.0.0) and verify the downloaded EXE against the local build using SHA-256.
- [ ] Test the Windows component installers on a clean PC missing both runtimes, including the standalone .NET 3.5 path on Windows 11 build 28000 or later.

## Co-op scene changes

- [x] Trace the host crash during a scene change to an XNA effect allocation failure (0x8007000E). Check that the running build had Large Address Aware enabled.
- [x] Reproduce the allocation failure in a separate x86 process under address pressure. The crash dump does not establish the exact address layout.
- [x] Reproduce retention of disposed scene resources in XNA 3.1 using the game's shared content manager and real level files.
- [x] Locate a second allocation failure inside item loading during multiplayer avatar initialization.
- [x] Load optional robes on demand in co-op. Resolve numeric requests only against the current profile and keep normal template hits intact.
- [x] Drop stale tracking references after the game disposes the last owner's level. Preserve active resources and other owners.
- [x] Compare repeated unloads on the previous build and the candidate. Verify shared ownership, rendering resources, installation, upgrade and restoration on copies.
- [x] Install locally without starting Magicka. Verify the original backup, installed files, saves, settings and Steam libraries.
- [ ] Validate repeated transitions in a live co-op campaign with the local player hosting.

## Client recovery after losing the host

- [x] Trace the empty sync queue wait, connection task queue, shutdown order and menu unwinding.
- [x] Reproduce an abandoned sync wait without contacting Steam. Check that an active session still waits for its host.
- [x] Stop waiting when the client is disposed, replaced or the game is shutting down. Leave packet handling and normal synchronization unchanged.
- [x] Bound network menu unwinding when there is no previous page.
- [ ] Test reconnecting to a new lobby and exiting after a host disconnect in live co-op.

## Co-op documentation and verification

- [x] Distinguish the published installer from the development build in the player guide.
- [x] Document automated coverage and the [live co-op checks](BUILDING.md#live-co-op-checks).
- [x] Verify the documentation links and confirm the source update leaves the release manifest and tag unchanged.

## Windows installer v1.0.1

- [x] Package the co-op fixes and use the executable version in the window and diagnostic report.
- [x] Exercise a clean install, the v1.0.0 upgrade button and exact rollback on copies. Run the runtime tests.
- [x] Verify the tag, release notes, download links and SHA-256 checksum.
- [x] Publish the installer, download it from GitHub and compare it with the local copy.

The public [v1.0.1 installer](https://github.com/Kozinas/Magicka_fix/releases/download/v1.0.1/MagickaFix-Setup.exe) matched the tested executable byte for byte. Its [SHA-256 checksum](https://github.com/Kozinas/Magicka_fix/releases/download/v1.0.1/MagickaFix-Setup.exe.sha256) matched the release manifest. The isolated upgrade test used the original v1.0.0 installer. Live co-op checks remain open.

## Windows installer v1.0.2

- [x] Check the reported button against the running processes, taskbar menu and installer source. The previous version left its window open after launching Steam.
- [x] Close setup when Windows accepts the Steam launch request. Keep it open with a retry option on failure.
- [x] Exercise both outcomes without starting Steam or the game. Verify fresh installation, the v1.0.0 upgrade and recognition of an existing v1.0.1 patch.
- [x] Publish [v1.0.2](https://github.com/Kozinas/Magicka_fix/releases/tag/v1.0.2) and verify its downloadable installer and SHA-256 checksum against the tested build.

The GUI tests exercised the Steam launch button with a simulated shell response. Automatic closure after a live Steam launch and the behavior of the Windows taskbar during a real game session remain unverified.

## Steam verification recovery in v1.0.3

- [x] Reproduce the rejection of a Steam-restored executable when the saved original already had the 4 GB flag.
- [x] Recognize both supported executable hashes. Retain backup checks and reject unknown files.
- [x] Reuse **Install patch** after Steam restores files. Keep **Restore** available and preserve the previous backup.
- [x] Test recovery, cancellation, rollback, and refusal to overwrite unrecognized files on copies.
- [x] Verify the packaged installer and update the player guide.
- [x] Publish [v1.0.3](https://github.com/Kozinas/Magicka_fix/releases/tag/v1.0.3) and verify both public downloads. The downloaded EXE matched the tested installer byte for byte and the SHA-256 file matched the manifest.

## Chapter 3 transitions and D3DX9 address pressure

- [x] Match the single-player crash to the Highlands village transition and reproduce the native fault with both original and v1.0.3 effect constructors.
- [x] Measure resource retention after loading and unloading real level and character models on copies.
- [x] Test a targeted fix under low-address pressure while preserving the executable flag, shader variants and independent effect parameters.
- [x] Run ownership, disposal, repeat-load, upgrade and rollback checks on isolated installations.
- [x] Document the results and remaining limits in English.
- [x] Repeat the stress check with the packaged build and record the separate failure case with all effects live.
- [x] Build v1.0.4 and verify the installed files locally without starting the game. Confirm the original backup, saves, settings, Steam libraries and system DirectX file are intact.
- [x] Publish [v1.0.4](https://github.com/Kozinas/Magicka_fix/releases/tag/v1.0.4) and verify both public downloads. The installer matched the tested local EXE byte for byte and the checksum matched the release manifest.
- [ ] Verify the transition after a long live campaign session.
- [ ] Address the separate D3DX9 failure when live effects exhaust low addresses.

## Static level geometry in v1.0.5

- [x] Match the reported city to boss transition to the level geometry reader and the XNA effect clone allocation failure.
- [x] Trace when the renderer copies materials and when the game disposes the source effect.
- [x] Prototype per-tree material capture in the shared reader and compare all three channels on 59 campaign models.
- [x] Exercise the city and arena on copies with limited space for new allocations below 2 GiB.
- [x] Add the generic reader change and regression checks to the installer and test suite.
- [x] Verify the packaged update, older installations and rollback on isolated copies.
- [x] Install v1.0.5 locally without launching the game. Verify the runtime and graphics library against the tested package, and verify the original files, settings and saves.
- [x] Publish [v1.0.5](https://github.com/Kozinas/Magicka_fix/releases/tag/v1.0.5) and verify both public downloads. The EXE matched the tested package byte for byte and the checksum matched the manifest.
- [ ] Verify the boss transition, lighting, shadows and textures in a live campaign.

## Chapter transitions and effect caches in v1.0.6

- [x] Locate the allocation failure in RadialBlur.InitializeCache during PlayState initialization.
- [x] Measure old cache lifetimes and the number of effects built before first use in an isolated XNA process.
- [x] Retire inactive chapter caches before the existing collection and create radial blur effects on demand.
- [x] Check first use, simultaneous effects, reuse, repeated transitions, graphics ownership and disposal.
- [x] Verify the packaged update on game copies, including upgrade from v1.0.5, Steam recovery and exact rollback.
- [x] Document the scope and test limits in English.
- [x] Install v1.0.6 locally without launching Magicka. Verify the backup, installed files, saves and settings.
- [x] Publish [v1.0.6](https://github.com/Kozinas/Magicka_fix/releases/tag/v1.0.6) and verify both public downloads. The installer matched the tested local EXE byte for byte and its checksum matched the manifest.
- [ ] Verify a live chapter transition and the affected spell effects in a campaign.

## Equipment and shared effects in v1.0.7

- [x] Trace the Battlefield load failure to the XNA effect copy constructor for an attached item.
- [x] Compare the installed v1.0.6 with a candidate using the same models, pressure budgets and loading orders.
- [x] Protect the common effect creation path without changing graphics settings or system DLLs.
- [x] Test parameter independence, rendering, device and pool lifetimes, real equipment and chapter loading on copies.
- [x] Verify the standalone installer, previous versions, recovery and exact rollback.
- [x] Document the measured scope and remaining limitations in English.
- [x] Verify the packaged runtime and the local installer checksum.
- [x] Install v1.0.7 locally without launching Magicka. Verify the original backup, installed files, saves, settings and DirectX libraries.
- [x] Publish [v1.0.7](https://github.com/Kozinas/Magicka_fix/releases/tag/v1.0.7) and verify both public downloads. The installer matched the tested local EXE byte for byte and the SHA-256 file matched the release manifest.
- [ ] Verify a live save load and campaign transitions.

## Chapter startup and XNA shader copies in v1.0.8

- [x] Reproduce both the NPC invisibility allocation failure and the health bar parameter failure on v1.0.7.
- [x] Trace shared parameters and camera updates across the content effects.
- [x] Preserve the original shader code and pooling semantics while changing how XNA creates copies.
- [x] Verify both failing paths under address pressure, including camera changes, resource lifetimes and fallback.
- [x] Test the packaged installer, previous versions, Steam recovery and exact rollback.
- [x] Document results and limitations in English.
- [x] Install v1.0.8 locally without starting Magicka. Verify the original backup, installed files, settings, saves and DirectX libraries.
- [x] Publish [v1.0.8](https://github.com/Kozinas/Magicka_fix/releases/tag/v1.0.8) and verify both public downloads. The EXE matched the tested local installer byte for byte and the checksum matched the release manifest.
- [ ] Verify chapter 7 startup, health bars, invisible characters and camera motion in a live game.

## Swamp transitions and embedded shaders in v1.0.9

- [x] Match the crash to the second Swamp scene and reproduce the water constructor failure on v1.0.8.
- [x] Inventory the remaining direct XNA bytecode constructors and their effect pool callers.
- [x] Route embedded shaders through compatible templates while preserving shared parameters and fallback.
- [x] Verify scene loads, water rendering, parameter isolation, pool sharing, device reset and cleanup on copies.
- [x] Check address pressure and missing DirectX providers using isolated processes.
- [x] Verify the packaged installer, upgrades from v1.0.0 through v1.0.8, Steam recovery and exact rollback.
- [x] Document scope, results and limitations in English.
- [x] Install the tested build without starting Magicka and check the protected files.
- [x] Publish [v1.0.9](https://github.com/Kozinas/Magicka_fix/releases/tag/v1.0.9) and verify both public downloads. The EXE matched the local installer byte for byte and the checksum matched the manifest.
- [ ] Verify a real Swamp transition in single player and co-op.
