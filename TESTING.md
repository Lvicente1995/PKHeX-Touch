# v0.2.0 acceptance tests (new tests not yet executed)

- Verify the startup fix and official updater still work. Open a copied Emerald save after obtaining a starter and depositing a second Pokémon. Check full six-by-five box layout, box names, selection dropdown, party slots and sprites. Use standard Emerald first; G1R Deluxe is an experimental compatibility check.
- Select a party Pokémon, change one IV or held item, apply, export a new filename and compare the result in desktop PKHeX. Party stats are recalculated (HP restored and status cleared). Check that box edits do not alter party slots and vice versa. Verify all original and unrelated data.
- Create standalone PK3, PK8 and PK9 drafts using the species search. Export and reopen in desktop PKHeX; drafts are not guaranteed legal. Gen III PID-dependent fields remain locked. Verify read-only formats and eggs cannot be applied.
- Check sprite variants and fallback for eggs/unknown sprites; no network should be necessary. Confirm all six columns fit the display and the Met editor scrolls correctly.

# First-device acceptance tests (not yet executed)

- Build against pinned source, run synthetic PK8 smoke test. Verify Android install and launch without network; then enable network and check update screen.
- Import a copied `.pk8` (e.g. Bunnelby). Compare species, level, original trainer and raw TID/SID with desktop PKHeX. Change one IV, held item and nature; apply, export, reopen desktop PKHeX and compare every relevant field. Test shiny toggling, including after raw ID edits. Confirm original input hash unchanged and exported backup matches input.
- Open a copied Sword/Shield or Scarlet/Violet save. Navigate boxes, select an occupied slot, edit one field, apply and export a new name. Reopen desktop PKHeX, check edited slot, other slots, trainer data and checksums. Test in a disposable emulator save profile only. Test malformed file and a canceled picker.
- Check legality indicator on known legal and invalid Pokémon; it is not a promise that an edited Pokémon will be accepted online. Test search fields, keyboard, scrolling, orientation and activity recreation.
- Test update on a release-signed APK with two real release versions: verify same package ID and signing certificate, new version code, no data loss, and rejection of wrong signature. Test offline and API failures. Verify original backups remain accessible.
- Before broad distribution, extend smoke tests to real (consented/sanitized) save fixtures for each supported generation and format; add Android UI tests and regression checks. Do not publish solely on the basis of a successful compilation.
