# Deployment checklist

## Windows 7 shop PC

- [ ] Extract USB kit r7 and run `1-Check-PC.cmd` as a standard user. Retain the PC-check report with deployment records. It includes the system inventory, sample tests and isolated performance measurements.
- [ ] Confirm Windows 7 SP1 edition, architecture, available RAM/disk, and .NET Framework 4.8 runtime from the diagnostic report's `Version` and `Release` values.
- [ ] Confirm the machine’s supported servicing, SHA-2, certificate, and secure HTTPS configuration.
- [ ] Transfer and extract the current release package; run `tools\install-update-garment-manager.cmd` elevated and test the x86 build on the actual x86/x64 shop PC; test x64 separately if shipped. For updates, first create and separately store a verified app backup; confirm rollback only after restoring the matching database backup.
- [ ] Verify the copied release zip with `certutil -hashfile FILENAME.zip SHA256` against the matching value in `artifacts\SHA256SUMS-20261213.txt` before extraction.
- [ ] Verify the bundled SQLite native provider loads on Windows 7 and can open/create the database.
- [ ] Run `tools\prepare-shop-data-folder.cmd` elevated; add only approved staff accounts to the `GarmentManagerUsers` group. Verify the protected shared ProgramData location. In the app, administrators can create an integrity-checked online backup and restore one with an automatic pre-restore safety backup.
- [ ] Verify startup without internet, graceful shutdown, backup/restore, update/rollback, and logs.
- [ ] Install and physically test the official compatible scanner and printer drivers. Configure 38 × 25 mm labels, 2-up, 4,000 labels/roll, 1-inch core; verify barcode readability and alignment.
- [ ] Verify cashier/admin permission boundaries and local database recovery.
- [ ] Exercise cashier checkout with cash and UPI, multiple cart lines, receipt/bill history, and failed/duplicate sale recovery on the target setup.
- [ ] Verify secure HTTPS synchronization; if TLS validation fails, preserve local billing and report sync failure.
- [ ] Record startup time, memory use, and SQLite response time measured on the target PC.

## Cloud API and Android

- [ ] Before production distribution, provision and securely back up an organization-owned Android release keystore, set all `GM_ANDROID_RELEASE_*` secrets for Gradle, choose the final application ID/version, and build without `-PallowDebugReleaseSigning=true`. The checked-in debug key is for internal testing only.
- [ ] Build and run the backend container in the selected deployment environment; provide database and optional AI credentials through its secret store, not the image.
- [ ] Provision PostgreSQL and apply the checked cloud schema before enabling any remote data flows.
- [ ] Configure `DATABASE_URL`, `OPENAI_API_KEY`, and `OPENAI_VISION_MODEL` as server-side secrets/settings; never put provider credentials in the Android app.
- [ ] Confirm model selection, account billing, image handling/retention terms, request limits and timeout behavior before enabling garment-photo suggestions.
- [ ] Verify the Android app sends an image only after the administrator taps **Get AI suggestions**; check every returned product field before use and retain manual entry as fallback.
- [ ] Verify images are not written to application databases or logs. Current suggestion calls request non-stored responses; review provider account retention settings separately.
- [ ] Install and test the internal APK or signed production APK on a supported Android device; verify secure login/session expiry, camera permission denial/grant, low-quality/unreadable photo handling, AI unavailable fallback, and image upload failure.
- [ ] Verify mobile stock requests are applied by the shop PC once, with local audit/stock ledger update before cloud acknowledgement.
- [ ] Verify account/store isolation and successful retry/reconnection against the deployed API and PostgreSQL.

Do not deploy until build, database, security, recovery, and physical hardware gates pass on the target system.
