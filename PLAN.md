# Magicka Fix project plan

The goal is to reduce memory pressure when Magicka loads characters and items while preserving graphics quality. The supported version is 1.10.4.2 for Windows, Steam build 4143032.

## Investigation and implementation

- [x] Compare crash stacks, identify the affected loading paths and record the hashes of the supported game files.
- [x] Set up Git, configure the remote, exclude game and user files and add the MIT license.
- [x] Compare XNA 3.1 effect construction with cloning. In an isolated test of 700 instances across five shader variants, the private memory increase fell from 189.0 MiB to 134.5 MiB.
- [x] Cache templates for four effect classes. Separate entries by graphics device, shader byte array, compiler options and effect pool.
- [x] Load additional player avatars on demand in offline games. Keep the original multiplayer preload behavior.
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
- [ ] Compare any new crash stack with the earlier failures before expanding the patch.
