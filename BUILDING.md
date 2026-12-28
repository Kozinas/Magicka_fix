# Developer guide

Players only need [the graphical installer](README.md). These instructions are for maintainers who want to audit the source or run tests.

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

## Publish an audited build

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
