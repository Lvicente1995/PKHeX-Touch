# PKHeX Touch — v0.2.0 development preview

Unofficial Android frontend for the official PKHeX.Core by Kaphotics and contributors. Not affiliated with Project Pokémon, Nintendo, or The Pokémon Company. GPL-3.0 licensed. Official upstream: https://github.com/kwsch/PKHeX ; pinned release: https://github.com/kwsch/PKHeX/tree/26.10.18 . No ROMs or save files are bundled. CI embeds sprite PNGs from the pinned upstream PKHeX.Drawing.PokeSprite checkout; see upstream README for asset credits and review redistribution rights before public binary distribution. The patch contains no sprite binaries.

**Status:** development source update, not a verified APK. The authoring environment lacked .NET, Android SDK, network access for Git and an Android test device. No compilation or smoke tests were executed. Do not use on your only copy of a save. Build errors may need correcting against the pinned packages.

## Start on GitHub (recommended)
1. Create an empty public GitHub repository named `PKHeX-Touch` (or another name). Extract this archive and upload its contents including `.github/workflows/` at the repository root. Use `main` as the default branch. Git is recommended so hidden files are included.
2. Open Actions > Android build > Run workflow. Leave `publish` unchecked. GitHub Actions clones the exact official Core source tag, runs the synthetic PK3/PK8/PK9 smoke tests and builds an ARM64 APK.
3. If successful, open the workflow run and download `PKHeX-Touch-test-apk` under Artifacts. Extract the APK on your PC, copy to Android, and install with Android's permission for your chosen installer. Test builds use a runner debug signing key and are not suitable for long-term updates; uninstall may be required when moving to a release signing key. Export all work before uninstalling.
4. Test with a duplicate `.pk8` file and duplicate game save. See `TESTING.md`. Report build errors and device logs before treating this as stable.

## Local build (Windows / Linux with .NET 10)
Install .NET 10 SDK, JDK 21 and Android SDK. Set Android SDK/JDK paths as necessary. From the repository root:

```sh
dotnet workload install android
git clone --depth 1 --branch 26.10.18 https://github.com/kwsch/PKHeX.git upstream
dotnet run --project tests/Smoke -c Release -p:UseUpstreamSource=true
dotnet build src/PKHeX.Android -t:InstallAndroidDependencies -f net10.0-android -p:AcceptAndroidSDKLicenses=true -p:UseUpstreamSource=true
dotnet publish src/PKHeX.Android -c Release -p:UseUpstreamSource=true
```
Without `UseUpstreamSource=true`, the project uses the official version-pinned NuGet package, not a third-party legality engine. CI intentionally builds from the official source. For public binary distribution, retain the port source and the exact corresponding upstream source with GPL notices; publish the source alongside the APK or provide compliant access to it.

## Design and current scope
Avalonia 12 + .NET 10, Android 8+ (API 26), ARM64. v0.2 adds compact six-column 30-slot boxes, party navigation and editing, box names, offline base/form sprites with shiny fallback, a Met tab, modern gender selector, and standalone PK3/PK8/PK9 draft creation. Drafts are not legal encounter generators. Existing species changes, advanced form controls, PID-dependent Gen III nature/ability/gender/shiny changes and Gen I–II/IV–V edits remain disabled. Eggs and invalid entities are read-only. Party edits recalculate stats and restore HP/clear status. Gen III editing is experimental and intended for standard saves; ROM hacks may have incompatible formats and species/item mappings. No promise of compatibility with G1R Deluxe beyond the user's observed save recognition. Landscape split, complete legality reports, batch/Showdown, trainer/inventory and complete generation coverage remain future work.

The file picker uses Android document access; no broad storage permission. Input bytes get a private backup before editing. Export uses a separate file name and reload/checksum checks for changed saves. The picker may create an empty file when a conflicting name is rejected, so always choose a distinct output file. Backups are private and removed on uninstall; export a backup if you need it outside the app. The editor stays in memory and does not yet persist a session across process death. Apply commits to memory; Export writes a copy; Discard session closes the current file (including applied changes). Use the backup export button in Updates to retrieve the newest backup.

## Upstream and Android updates
- App launch and manual check query `kwsch/PKHeX/releases/latest`. It distinguishes official Core releases from the Android APK release channel, and works offline if the check fails.
- `upstream.yml` checks daily and proposes a version bump PR. GitHub Actions must be enabled and allowed to create pull requests. A bot-created PR may not trigger workflows using the default token: manually run Android build on the update branch before merging. Never auto-merge a Core change without device testing.
- Signed releases: create and retain a private Android keystore. Add repository Actions secrets `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEY_ALIAS`, `ANDROID_STORE_PASSWORD`, `ANDROID_KEY_PASSWORD`. Never commit keys or passwords. Run Android build on `main` with publish enabled after testing. It creates a **draft** release with APK and SHA256 checksum. Review and publish it as a stable release (not a prerelease) to make GitHub's latest-release API expose it. Test before publishing.
- The port release tag includes port version, Core version, and monotonically increasing Android build number. Increase `PortVersion` for interface fixes, keep package ID and signing key unchanged. The current app compares Core and port versions; same-version rebuilds aren't offered automatically. APK download opens the system browser; the user installs and Android verifies the update signature. Direct embedded installer/download progress is a future enhancement. The app never installs official Windows EXEs or loads downloaded code as DLLs.
- No release repository or signing secrets are configured in the provided ZIP. The CI embeds the repository automatically. The automation only runs after uploading and enabling workflows; no hosted repository has been created here.
