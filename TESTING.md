# First-device acceptance tests (not yet executed)

- Build against pinned source, run synthetic PK8 smoke test. Verify Android install and launch without network; then enable network and check update screen.
- Import a copied `.pk8` (e.g. Bunnelby). Compare species, level, original trainer and raw TID/SID with desktop PKHeX. Change one IV, held item and nature; apply, export, reopen desktop PKHeX and compare every relevant field. Test shiny toggling, including after raw ID edits. Confirm original input hash unchanged and exported backup matches input.
- Open a copied Sword/Shield or Scarlet/Violet save. Navigate boxes, select an occupied slot, edit one field, apply and export a new name. Reopen desktop PKHeX, check edited slot, other slots, trainer data and checksums. Test in a disposable emulator save profile only. Test malformed file and a canceled picker.
- Check legality indicator on known legal and invalid Pokémon; it is not a promise that an edited Pokémon will be accepted online. Test search fields, keyboard, scrolling, orientation and activity recreation.
- Test update on a release-signed APK with two real release versions: verify same package ID and signing certificate, new version code, no data loss, and rejection of wrong signature. Test offline and API failures. Verify original backups remain accessible.
- Before broad distribution, extend smoke tests to real (consented/sanitized) save fixtures for each supported generation and format; add Android UI tests and regression checks. Do not publish solely on the basis of a successful compilation.
