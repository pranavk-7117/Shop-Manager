# Implementation status

Last updated: 2026-12-13

## Current position

GM-044. Windows r11 and USB r9 protect the existing cloud Store ID across sign-out. Verify the first link with the intended hosted store before using real data.

Milestones 5 and 9 — Windows r10 and USB r8 include GM-043. The next live check is a sale during a slow upload, followed by a mobile adjustment while the administrator has an empty local queue. A hosted endpoint and active cloud session are required.

Part D and milestone 12 — USB r7 keeps the Windows r9 application and adds a WPF scanner, recovery and performance test to the combined report. Next run it on the shop PC and compare the isolated results with normal startup and billing under actual store load.

Milestone 9 — Local container verification passed with an offline wheel directory. The API archive and load instructions are in backend/README.md. Next provision the hosted database, TLS endpoint and deployment secrets, then verify remote sign-in and synchronization. No public service was deployed.

Milestone 9 — Rebuilt and verified the API wheel in a fresh Python environment. GM-042 covers shop dates outside the UTC range. Next verify container startup when a Docker engine is available, then deployed HTTPS with the configured production database.

Milestones 7 and 9 — PostgreSQL now excludes reversed returns within the report query using the existing store, type and entity key index. Dashboard and report requests no longer transfer all reversal payloads into Python. Cross-day and cross-store checks passed. Next deploy the rebuilt API and verify hosted reporting with the shop timezone.

Milestones 6–10 — Added replay of WPF exchanges after restart and reversal. The local API matched both variant balances and desktop totals after duplicate delivery. The change is test-only. Next verify the same sequence with a deployed service and a connected handset.

Milestones 4 and 6 — Windows r9 and USB kit r6 correct the repeated exchange scan display and guard invalid quantities. Next confirm two consecutive replacement scans with the iBall scanner and compare both the displayed quantity and settlement with the original bill.

Milestone 6 — Windows r8 and USB kit r5 preserve refund and reversal confirmations. Both architectures passed post-restart WPF checks. Next run the kit on the shop PC, then verify a mixed-condition return in a disposable setup.

Milestones 5 and 12 — Offline process exit with an open SQLite transaction passed on both desktop architectures. The test build uses isolated data and the desktop installer is unchanged. Next verify persistence after an actual Windows 7 restart and reconnection with the hosted API.

Milestones 3–5 — WPF scanner-to-checkout regression passed on x86 and x64. Test-only changes leave Windows r7 and USB r4 unchanged. Next repeat continuous scanning and manual fallback with the physical iBall, including a disconnect during billing.

GM-039 — Windows r7 and USB r4 supersede r6 and USB r3. Next check the TE244 driver paper settings and verify two different labels on the actual roll. Measure the physical gap and scan both labels before batch printing.

GM-038 — Windows r6 and USB kit r3 supersede r5h and kit r2 for printing. The new renderer tests verify separate barcodes in both columns. Next run the r3 check on Windows 7 SP1 and verify a two-variant row on the actual TE244 and iBall scanner. Measure the gap between labels before adjusting the nominal 76 mm page width.

Milestones 0 and 12 — USB kit r2 combines hardware details and isolated checks in one PC-check report. Next run the extracted 1-Check-PC.cmd on the actual Windows 7 PC. Resolve STOP or REVIEW before installing. Review device and printer names before sharing.

Milestone 12 — Packaged the unchanged x86 r5h desktop installer with a separate offline Release smoke executable and double-click checker. Next run 1-Check-PC.cmd from the extracted kit on the Windows 7 SP1 shop computer and review the generated PC-check report before installation.

Milestone 10 — Seven Android view functions passed empty and populated checks with local API data from the desktop payroll replay. This is test coverage only. Next validate native layout, interaction and camera on a device with a configured service.

Milestones 7–10 and 12 — The desktop reporting database now feeds automated replay checks for attendance corrections, employee deactivation, salary, advances, loans, expenses and missing-cost profit handling. The full suite passed 24 tests. Next compare the populated Android screens against these API results on a device with the deployed service. This change affects tests only.

Milestones 9–12 — Local mobile command delivery, interrupted acknowledgement, rejection and inventory refresh passed on x86 Release and x64 Debug. Internal APK r9 includes GM-037. ADB showed no connected device. Next verify r9 on a handset with the deployed API, including camera entry, delayed command status and stock refresh.

Milestones 5, 9 and 12 — Verified a truncated HTTPS acknowledgement after PostgreSQL commit on loopback with x64 Debug and x86 Release smoke builds. The sender retried identical bytes and cleared SQLite only after a complete response. Next check mobile-to-PC command delivery and acknowledgement over the same local transport. Production hosting and physical Windows 7 checks remain open.

Milestones 5, 9 and 12 (GM-036) — Desktop retry batches now feed a repeatable local API and PostgreSQL integration test covering lost acknowledgements, sales and active inventory. Next verify a dropped connection during desktop HTTPS sync and handset refresh against a configured service. Local replay used the smoke transport and in-process HTTP requests.

Milestones 9 and 11 (GM-034 and GM-035) — Rebuilt the backend with corrected AI field validation and PostgreSQL retry handling. Next verify lost acknowledgements and reconnection against the deployed HTTPS service, then confirm corrected AI entry on Android. The deployment needs the rebuilt wheel including Pillow. No mobile runtime code changed in these fixes.

Milestone 11 (GM-033) — Added image decoding and a 16,777,216 pixel limit to bound processing per photo. Rebuilt the API wheel. Next deploy with Pillow and test a real handset photo, unreadable text and a corrected suggestion against the configured vision provider.

GM-032 — Mobile and backend product price limits match desktop. Internal Android r8 supports corrected submissions after validation errors. Deploy the rebuilt API and test r8 on a handset before shop use.

Milestone 9 — Updated backend/app/sync_contract.py and backend/tests/test_sync_api.py for bulk return and reversal sync. All 21 tests passed locally. Hosted retry and desktop outbox acknowledgement still require a configured service.

Milestone 9 — Corrected exchange totals in backend/app/main.py and settlement checks in backend/app/sync_contract.py. Expanded backend/tests/test_sync_api.py. All 20 tests passed locally. Next compare deployed Android daily totals with the desktop after a synced exchange.

Milestone 9 — Centralized shop date validation in backend/app/main.py and covered midnight boundaries in backend/tests/test_sync_api.py. The 18-test suite passed. Next verify the deployed service uses the same local day as the Windows shop PC.

Milestones 9–10 — Fixed mobile employee response compatibility and current-record limits in backend/app/main.py. Regression added in backend/tests/test_sync_api.py. The updated wheel requires deployment before r7 can use these changes. Next check populated employee and inventory screens against the deployed service.

Milestone 9 — Updated backend/app/main.py and repository.py to stream complete report inputs. Added a 5,001-sale regression in backend/tests/test_sync_api.py. All 16 tests passed locally. Next verify hosted sync and compare device totals with the shop ledger.

Android release signing (GM-026) — Restored the signing guard in the generated app Gradle file and registered withReleaseSigning.js in app.json. Disposable Expo regeneration and both Gradle guard checks passed. Next verify production signing with the owner's keystore and final package ID. The existing r7 APK remains internal only.

- **Milestone 0 — Environment and architecture: COMPLETE.** WPF .NET Framework 4.8 x86/x64 and FastAPI build independently; architecture, diagnostics and Windows 7 deployment documents are present.
- **Milestone 1 — Authentication and database: COMPLETE.** Checksummed SQLite migrations, first-admin setup, cashier accounts, PBKDF2 password/PIN hashing, sign-in throttling, persisted/revocable sessions, role policy, audit events and account screens are implemented and pass x86/x64 regression suites.
- **Milestone 2 — Products and inventory: COMPLETE.** Product/variant persistence, generated unique barcodes, transactional opening stock and adjustments, stock ledger/history, search, pagination, low-stock results, templates, archive and the admin inventory screen are implemented. Isolated x86/x64 tests pass; an interactive WPF run created a disposable admin and product variant and displayed its generated barcode.
- **Milestone 3 — Barcode scanner and label printer: IN PROGRESS.** Added two-across 38×25 mm vector labels, Code 39 barcodes, optional cost-code output, multi-variant preview/print, Windows printer queue detection, and an admin keyboard-wedge/manual barcode diagnostic for known, unknown and repeated codes. Physical iBall and TE244 workflows remain unverified.
- **Milestone 4 — Billing: COMPLETE (software gate).** Transactional cash/UPI checkout, idempotency, role-filtered financial data, scanner-first cart, paged bill history and cashier tracking are implemented. x86/x64 tests include multi-line totals, quantity/stock, persistence and retries; one isolated interactive admin checkout passed. Actual HID scanner use remains physically unverified.
- **Milestone 5 — Offline billing: COMPLETE (software gate).** Local sales atomically add a durable sale snapshot to a retryable outbox and the Billing screen reports pending events. x86/x64 tests cover retry persistence, valid JSON, acknowledgement rules and duplicate acknowledgements. The optional HTTPS sender is implemented in Milestone 9; local billing does not depend on it. Physical scanner/printer work remains blocked on devices.
- **Milestone 6 — Returns and exchanges: COMPLETE (software gate).** Partial returns, damaged/resalable classification, exchange replacements, price differences, admin-only reversal, return history and return UI are implemented. x86/x64 service suites pass including rollback, duplicate prevention and compensating stock movements. Separate interactive WPF screen automation and Windows 7 physical checks remain outstanding.
- **Milestone 7 — Business analytics: COMPLETE (software gate).** Admin-only local reports cover date ranges, sales/returns/exchanges, net sales, cash/UPI, expenses and expense categories, gross/estimated operating profit, stock valuation, top variants, categories, trends and low stock. x86/x64 reports reconcile with hand-calculated fixtures; profit stays unavailable when cost data is missing.
- **Milestone 8 — Employee management: COMPLETE (software gate).** Admin employee profiles, attendance, partial monthly salary payments, advance/repayment, loan/repayment, active status and employee ledger are implemented. Payroll payment and salary expense are one transaction; x86/x64 tests validate monthly due, retries, overpayment denial, balance calculations and role boundaries.
- **Milestone 9 — Cloud backend and synchronization: IN PROGRESS.** Added store-scoped cloud admin auth, hashed 12-hour bearer sessions, HTTPS enforcement, strict event validation, checksummed PostgreSQL schema, idempotent ingestion and conflict detection. WPF has HTTPS login, CurrentUser DPAPI token storage, two-minute background retry, exact-ack clearing, and transactional outbox events for current local business records. It polls mobile stock and reviewed product requests, applies each once inside a local SQLite transaction, updates ledger/outbox/audit records, then acknowledges the cloud command. Standard API tests plus real PostgreSQL route tests cover concurrent duplicate sale acceptance, persisted logout revocation, changed-payload/business-key conflicts, atomic rollback of a partially conflicting batch, dashboard/sales reads and tenant isolation; desktop smoke tests simulate repeated transport failures and recovery in x86/x64. Hosted PostgreSQL/API operation, live desktop transport and real-network reconnection remain unverified.
- **Milestone 10 — Android application: IN PROGRESS.** Expo admin client includes HTTPS sign-in, SecureStore sessions, sales/dashboard/inventory, auditable stock requests, camera capture and photo preview, employees/attendance, expenses, reports and cloud receipt status. Expo SDK and React Native are aligned; TypeScript and Android Hermes export pass. Native `assembleRelease` passes with Gradle 9.4.1; current debug-key internal APK r9 has versionCode 4 and verified signature/manifest. On 2026-12-12, r6 installed and r7 upgraded successfully on Samsung SM-A307FN / Android 11 and opened with the app's main activity foregrounded. No app account or business data was entered. App-specific crash-log review, camera and authenticated live API remain unverified. Gradle requires production key material except with an explicit internal-test opt-in; production signing key and final organization-owned application ID remain outstanding.
- **Milestone 11 — Camera and AI stock entry: IN PROGRESS.** Added an HTTPS-only, size/type-validated image suggestion endpoint that calls a configured OpenAI Responses vision model without requesting response storage. Mobile displays editable product/category/colour/description, OCR text and possible barcode digits; digits are never accepted automatically and admin review is required. Admins can submit a reviewed product draft with variants and opening stock. The shop PC validates and creates product/variants, opening-stock movements, outbox snapshots, audit record and idempotent receipt in one SQLite transaction, then reports applied/rejected status to mobile. Eleven in-memory API tests plus one PostgreSQL integration test, mobile TypeScript check, and desktop smoke suites pass. Emulator startup is verified; camera permissions/capture, authenticated live provider/API and command round trips remain untested.
- **Milestone 12 — Final system testing and deployment: IN PROGRESS.** Added administrator-only verified SQLite backup/restore controls with automatic pre-restore safety copy, repeatable offline x86/x64 desktop release archives and SHA-256 checksums, plus an installer/update/rollback helper written to target Windows PowerShell 2 syntax. PowerShell 2 runtime validation is unavailable on this host. The helper validates package architecture, requires confirmation of a verified backup before updates, preserves previous binaries and never modifies ProgramData. Disposable x86 install/update/rollback and rejection cases pass; x64 install reports Amd64 in Windows PowerShell/.NET Framework. Release builds and full x86/x64 regression suites pass. An Android release APK builds and verifies but is debug-key signed for internal tests; its initial screen starts on an API 36 emulator. Final end-to-end, Windows 7, physical hardware/handset, live cloud/AI and production Android signing remain outstanding.

## Environment audit

- Development host: Windows, `E:\Billing Software`; workspace had no project files or Git metadata at the start.
- .NET Framework 4.8 runtime and Developer Pack are installed. Legacy MSBuild 4.8.9221 builds desktop x86 and x64.
- `System.Data.SQLite` 2.0.4 and SQLite 3.54.1 x86/x64 native DLLs are staged. Builds and isolated database tests pass on this development host. Windows 7 runtime compatibility has **not** been physically tested.
- Backend wheel build, health unit test, Python syntax compilation and `pip check` pass. Use `tools\build-backend.cmd` for wheel builds on this host.
- Expo SDK 58 dependencies are aligned to Expo 58.1.1 and React Native 0.88.1, including `expo-image-picker`, `expo-crypto`, and `expo-system-ui`. The current TypeScript check and Android Hermes export pass with a reduced Node heap. Native prebuild succeeds; React Native 0.88 requires the New Architecture, so the ignored `newArchEnabled: false` setting was removed. Gradle 9.4.1 was downloaded to `.task-temp\gradle-home`; SDK Platform 37.0 was installed and the native release APK built. It is debug-key signed for internal testing only. Production builds now require an explicit private keystore unless the internal-test flag is used. ADB found no attached device, so device testing remains outstanding.
- Windows 7 SP1 shop PC and hardware are unavailable. iBall WBS-650MV scanner and TSC TE244 printer have not been connected or verified.

## Work completed

- Created WPF, FastAPI and Expo project shells, PC diagnostics and architecture/compatibility/deployment records.
- Implemented SQLite initialization and checksummed schema migrations, first-run admin creation, password/PIN sign-in, five-attempt lockout, persisted sessions, role checks, audit logging and admin cashier creation.
- Implemented product and variant management, unique barcode generation, stock ledger and adjustments, templates, archive/search and low-stock pagination. Connected these services to the admin Products & Stock WPF screen.
- Implemented the first billing slice: transactional sale completion and stock deduction, monotonic daily bill numbering, cash/UPI payment, retry-safe request IDs, sales history and permission-filtered financial snapshots. Connected a scanner-first cart and bill history to the WPF app.
- Implemented the offline sync foundation: migration 4 adds a durable outbox; sale event snapshots are written in the same SQLite transaction as sales, stock movements and audit records. The WPF billing view reports how many events await a secure connection. Failed attempts remain pending; acknowledged events cannot be acknowledged again.
- Implemented return/exchange services and the WPF Returns screen: original bill lookup, returnable balances, partial quantities, resalable/damaged disposition, replacement scans, payment difference, immutable return records, transactional stock ledger updates and audited actions.
- Implemented admin-only return reversal: immutable reversal records, compensating stock movements, restoration of original bill returnable balances, reversal of replacement stock and audit history. The Returns screen includes recent history and an admin reversal form.
- Implemented admin-only SQLite analytics and expense entry: custom date ranges, returns/exchanges adjustment, cash and UPI settlement, net sales, gross profit only when known, expense categories and estimated operating profit, current stock valuation, top variants, category/trend analysis and low-stock results. Connected Reports & Expenses WPF screen.
- Implemented employee profiles and financial ledgers with admin-only access: employee activation, attendance upsert by employee/date, snapshotted monthly salary due, idempotent partial salary payments, salary expense integration, advance/loan disbursements and bounded repayments. Connected Employees & Payroll WPF screen.
- Implemented the cloud API foundation: store-scoped admin login with PBKDF2 password hashes, random hashed session tokens, 12-hour expiry/revocation, five-attempt lockout, enforced HTTPS (or explicitly trusted HTTPS proxy), checksummed PostgreSQL schema, idempotent sync-event storage, event conflict detection and initial mobile query endpoints. Added schema/bootstrap CLI scripts and an isolated test repository.
- Verified official SQLite archive SHA3 hashes before staging the native DLLs.
- Upgraded the Expo shell from SDK 52 to SDK 58 and aligned package declarations to the current Expo SDK reference.

## Milestone 2 verification record

- Changed: `desktop/GarmentManager/Inventory/`, SQLite migration/auth data layer, `desktop/GarmentManager/MainWindow.xaml` and code-behind, and `tests/desktop/Program.cs` / project references.
- Verified: desktop x86/x64 builds and isolated x86/x64 authentication/inventory regressions pass, including cashier access boundaries and stock ledger totals. Expo TypeScript check and Android JavaScript export pass.
- Failed/unavailable: default Hermes export could not write to the host's managed temporary mount; rerun with workspace-local `TEMP`/`TMP` succeeds. Expo SDK alignment requires RN 0.88.1, but registry DNS blocked synchronization. WPF interactive UI, native Android build, Windows 7 and physical hardware remain unverified.
- Bugs fixed: native SQLite DLL naming/build compatibility; stock cost visibility is role-filtered and admin inventory/history services reject cashier tokens.
- Gate: **COMPLETE** after x86/x64 business tests and interactive isolated setup/sign-in/product creation passed; service tests cover cashier permission boundaries. Windows 7 and hardware checks stay separately marked physical test required.

## Milestone 3 progress record

- Changed: added `desktop/GarmentManager/Printing/LabelPrintService.cs`, print/preview and queue-detection actions in `MainWindow`, and printing references in desktop/test projects. Added focused tests to `tests/desktop/Program.cs`.
- Verified: x86/x64 desktop builds and isolated suites pass. Tests validate compact unique barcode format, Code 39 input constraints, cost-code conversion, stock profile, 38×25 mm two-up dimensions, odd copy counts, multiple variants and invalid requests. WPF UIA checks created a disposable account/product, discovered host virtual printers, opened/closed label preview, and checked known/repeated/unknown barcode inputs.
- Not yet verified: scanner Enter suffix and disconnect on the actual iBall, TSC driver/media configuration, printed barcode readability, label spacing/alignment, multiple physical labels and cost-code readability.
- User stock: 38 × 25 mm labels, 2-up (two across), 4,000 labels per roll, 1-inch core. Each print page is 76 × 25 mm. The Windows driver must be configured to the matching media.
- Cost code definition: optional label suffix `C` plus the variant's stored minor-unit cost in uppercase hexadecimal. This is a compact code, not an encrypted value.
- Gate: **IN PROGRESS**; software preview and printer queue discovery pass. Physical output remains `PHYSICAL TEST REQUIRED`.

## Milestone 4 progress record

- Changed: added migration 3 and `desktop/GarmentManager/Billing/`; added the Billing screen and navigation to the WPF window; extended isolated desktop regression coverage.
- Verified: x86 and x64 application builds and smoke suites pass. Tests cover Cash/UPI, unique bill sequence, atomic stock deduction and rollback, insufficient stock, idempotency across service restart, cashier/admin visibility rules, historical cost/profit, audit records and history paging. Isolated UI Automation completed a two-unit cash sale at 225.50 each; the app showed bill `GM-20261205-000001`, total 451.00 and one history entry, while SQLite showed stock reduced from 7 to 5. Simulated keyboard-wedge Enter added a scanned item to the cart.
- Not yet verified: cashier-specific interactive workflow, multiple distinct cart lines through UI, and a real scanner scan. Physical Windows 7, iBall scanner and TE244 printer checks remain outstanding.
- Gate: **IN PROGRESS**; service-level billing and one admin UI checkout pass. Do not use for shop transactions until the remaining deployment and hardware gates pass.

## Milestone 5 progress record

- Changed: added migration 4, `desktop/GarmentManager/Sync/OutboxService.cs`, sale-to-outbox transactional coupling, pending count display in Billing, and outbox tests.
- Verified: x86/x64 desktop and smoke-test builds pass. Offline-path tests confirm local checkout needs no network client, sale/outbox atomic persistence, JSON payload validity including quoted/tabbed product names, pending retention after a simulated failed attempt and service restart, and one-time acknowledgement.
- Implemented later in Milestone 9: HTTPS sender/retry scheduler and server-side event ingestion. This milestone's offline billing remains independent of network availability. Physical scanner and label printing remain unverified.
- Gate: **IN PROGRESS**; durable local queue and pending tracking pass. Full offline end-to-end physical checks remain required.

## Milestone 6 progress record

- Changed: added migration 5; `Billing/ReturnModels.cs` and `Billing/ReturnService.cs`; return UI with original bill lookup, quantity/condition entry, replacement barcode cart, cash/UPI settlement and result display; added isolated regression cases.
- Verified: x86 and x64 desktop and smoke-test builds pass. Service tests cover original bill lookup, partial return, resalable stock restoration, damaged item refund without restock, remaining quantity limits, retry idempotency, exchange collection difference, insufficient replacement stock rollback, audit records and original bill linkage.
- Verified: x86/x64 tests cover return reversal role checks, stock restore and removal, returnable balance reopening, duplicate reversal prevention, history state and audit trail. Desktop XAML builds include the Returns screen.
- Not yet verified: interactive UI Automation of the Returns screen and Windows 7 runtime. Returns are not yet included in analytics or cloud sync; those are later milestones.
- Gate: **COMPLETE (software gate)**; physical Windows 7 and hardware checks remain separate deployment blockers.

## Milestone 7 progress record

- Changed: migration 7 adds business expenses; `Analytics/AnalyticsModels.cs` and `Analytics/AnalyticsService.cs` compute date-range reports and expense totals; admin Reports & Expenses UI supports date filters and expense entry.
- Verified: x86/x64 desktop and smoke suites pass. A separate SQLite fixture verifies gross sales 50.00, refund 25.00, net sales 25.00, cash 50.00, UPI -25.00, gross profit 15.00, expenses 3.50, estimated operating profit 11.50, stock value 40.00, top variant/category and low stock. Missing-cost tests verify profit is not fabricated in either summary or daily trend. Cashier report/expense access is denied.
- Limitations: operating profit is an estimate based on recorded expenses and gross profit; payroll will join the calculation in Milestone 8. Category history follows the product's current category. Hardware/Windows 7 remain separate.
- Gate: **COMPLETE (software gate)**; service, hand-calculated regression and WPF builds pass.

## Milestone 8 progress record

- Changed: migration 8 adds employees, unique daily attendance, monthly payroll periods and idempotent employee transactions; added `Employees/EmployeeModels.cs` and `EmployeeService.cs`; connected profile, attendance, balances and transaction-ledger controls to WPF.
- Verified: x86/x64 builds and suites pass. Tests validate profile persistence, single attendance per employee/day, idempotent salary retry, monthly due/paid/pending, overpayment rejection, advance and loan repayment bounds, separate balances, ledger history, admin-only access, salary expense recorded once and inactive employee restrictions.
- Accounting rule: wages are counted as expenses when paid; advances and loans remain separate balance-sheet-style employee balances and do not reduce operating profit until classified through another accounting action.
- Gate: **COMPLETE (software gate)**; calculations reconcile and role enforcement passes. Interactive screen UI Automation and Windows 7 physical validation remain outstanding.

## Milestone 9 progress record

- Changed: replaced health-only API shell with `backend/app/security.py`, `schemas.py`, `sync_contract.py`, PostgreSQL `repository.py`, checksummed `schema.sql`, admin bootstrap/init commands and auth/sync/mobile routes. Added isolated API regression tests and an opt-in PostgreSQL integration case. Extended the pending-command index to include mobile product-creation requests.
- Verified: standard mode passes eleven in-memory API tests and skips the opt-in integration case. With the isolated PostgreSQL URL set, all twelve backend tests pass; the database test exercises actual FastAPI HTTP routes and covers schema install/idempotency, HTTPS-only login, authentication, product-command request parsing/retry, rejection acknowledgement/status, tenant isolation and changed-payload conflict. WPF x86/x64 suites test sender acknowledgements, stock and product command receipt/apply idempotency, validation rejection, and transactional events for current local business event types.
- Added: WPF HTTPS cloud sign-in, CurrentUser-protected token persistence, background sender, and exact acknowledgement handling connect the durable outbox to `/sync/events`. Events now cover sales, inventory snapshots/stock adjustments, returns/reversals, expenses, employee profiles/transactions and attendance.
- Verified locally: PostgreSQL 18.6 DDL and FastAPI HTTP routes were exercised through HTTPX ASGI transport against a disposable localhost cluster; the complete backend suite passed 12 tests with the integration URL set. Test tenant fixtures and cluster files were removed; the run completed without deprecation warnings.
- Deployment preparation: added `backend/Dockerfile` (non-root runtime) and `.dockerignore`; corrected `backend/README.md` with the actual local PostgreSQL integration status, separate schema/admin bootstrap steps, HTTPS proxy constraints, and optional vision-provider settings. Container image build is unverified because the local Docker Desktop engine pipe is unavailable.
- Not verified: no deployed `DATABASE_URL` or cloud service is configured. Desktop login, public TLS certificate chain, hosted event delivery/commit, service restart and network reconnection have not been exercised against deployment.
- Current desktop event producers are covered by isolated SQLite regressions: product creation/archive, stock adjustments, sale stock changes, returns/reversals, expenses/payroll expenses, employee profiles/transactions and attendance upserts.
- Mobile stock adjustments are submitted as store-scoped immutable commands; the PC's local stock ledger remains authoritative. The desktop applies/rejects exactly once and only then acknowledges the pending cloud command. Live service and offline retry behavior are not integration-tested.
- Gate: **IN PROGRESS**; isolated sender/API behavior passes, live database and end-to-end sync remain required.

## Milestone 12 progress record

- Changed: added an administrator-only local database protection section with integrity-checked SQLite online backup, confirmed restore, automatic pre-restore safety backup, and recovery from a failed restore. Added repeatable offline x86/x64 Windows desktop packages and a helper script for assigning shared ProgramData access only to an explicit shop staff group. The current v20261206r5h x86/x64 archives include the updated PC diagnostic and PE-header architecture detection in the installer helper. The backend and mobile bundle are also rebuilt and verified in the current workspace.
- Changed: Debug database and log output default to an isolated `debug-data` directory; Release smoke builds fail closed if their explicit test data directory is missing, preventing accidental fallback to shop ProgramData. Also widened the first-run navigation rail and fixed sidebar text wrapping after visual inspection.
- Verified: desktop WPF app and smoke test Release builds for x86 and x64 pass. Both complete Release smoke suites exit 0, including backup creation, restore, safety-copy, corrupt-backup rejection and live-database preservation. Package archive contents were inspected. Mobile TypeScript, Android Hermes export and the complete 12-test backend suite (including real local PostgreSQL integration) pass.
- Not verified: full workflow against a deployed PostgreSQL service, physical Android/Windows 7/scanner/printer checks, update/rollback installation, and target-PC performance/recovery measurements.
- Gate: **IN PROGRESS**; local software regression passes, external deployment and hardware gates remain.

## Milestone 10 progress record

- Changed: implemented HTTPS-only cloud admin sign-in, SecureStore session persistence, dashboard/date filters, sales, inventory and desktop-applied stock requests, camera capture/preview, employee and attendance views, expenses, reports, cloud receipt status, and editable reviewed product creation drafts. Requests are saved locally before send and polled until the shop PC applies or rejects them.
- Verified: latest TypeScript check and Android Hermes export pass. Backend tests cover image validation, provider-unconfigured fallback, product draft validation/status and rejection reason; all 12 pass when the PostgreSQL integration URL is set. Desktop app and x86/x64 smoke suites rebuild and pass. No external provider call was made.
- Verified: native release APK build succeeds with explicit internal-test debug signing; `apksigner` and `aapt` verified its signature and package/SDK/ABI metadata. The APK is copied to `artifacts` and its SHA-256 is recorded in `TEST_RESULTS.md`. A normal debug build also succeeds after the release-signing guard was added, and a production release without key material is rejected.
- Verified: installed/launched the APK on a disposable API 36 emulator, inspected the sign-in screen and captured a clean startup log/memory sample; screenshot evidence is in `artifacts`.
- Not verified: camera and authenticated/live cloud workflows on handset, live hosted API/PostgreSQL, cloud stock command round trip, production signing key/final organization-owned application ID, AI provider credential/model operation, and app-specific crash-log review for r7. Pixel 8 API 37 AVD remains ADB-offline.
- Remaining: test on a supported Android handset, provision production signing identity/application ID, hosted PostgreSQL/API and AI provider. Current API reports/admin views remain isolated tests until a live database is configured.
- Gate: **IN PROGRESS**; app source, Hermes bundle and native release APK build and emulator startup pass. Physical device and live-service verification remain outstanding.

## Tests and outstanding defects

See [TEST_RESULTS.md](TEST_RESULTS.md), [BUG_TRACKER.md](BUG_TRACKER.md), and [HARDWARE_TEST_RESULTS.md](HARDWARE_TEST_RESULTS.md). Physical Windows 7 and device checks remain outstanding.

## Exact next task

Provision hosted PostgreSQL and configured AI model credentials, then verify desktop sync and image suggestions against the live HTTPS API. Provision the Android signing key/application ID and test the APK on a supported device. Complete physical Windows 7, scanner and label-printer testing before deployment.

## Latest continuation check — 2026-12-06

- Fixed mobile report reconciliation for returns and exchanges: desktop outbox return/exchange lines now include barcode and category snapshots; API reports use these fields with legacy variant-to-snapshot fallback, reduce category/product totals for returns, add exchange replacements, and ignore reversed returns. Release desktop smoke suites pass for x86/x64, and the full backend/PostgreSQL HTTP suite passes **15 tests** using a disposable cluster that was removed after the run.
- Re-ran the complete backend suite with the opt-in PostgreSQL test enabled against a disposable PostgreSQL 18.6 cluster on localhost port 55439: **15 passed**. The cluster was shut down after the run; no hosted database or shop data was used.
- Corrected cloud report money formatting to preserve cents for large values using integer arithmetic. The Android sales endpoint now also returns exact formatted sale totals, with a regression for a valid sale above JavaScript's exact-integer range. Full backend suite against a fresh disposable PostgreSQL cluster passes **14 tests**; mobile typecheck and Android release rebuild pass. Updated internal APK: `artifacts/GarmentManager-Android-internal-test-debug-signed-v20261206r4.apk`.
- Corrected stale mobile sync copy so it explains that cloud-synchronized records appear in the app and unsent events remain on the shop PC. Fixed mobile stock-command retries by saving the exact payload/event ID before send, replaying it on uncertain outcomes, locking rapid submits, and polling PC application status; product and stock polling stops on a terminal result. Mobile TypeScript check, API idempotency regressions (11 passed, PostgreSQL opt-in skipped in this run), Android release build, `apksigner`, APK metadata and every artifact checksum verify. The updated internal APK is `artifacts/GarmentManager-Android-internal-test-debug-signed-v20261206r3.apk`.
- Remaining delivery gates are unchanged: hosted API/database and AI credentials, organization-owned Android signing key and final app ID, physical Android handset/camera, and the unavailable Windows 7 PC plus scanner/printer. These require external resources and cannot be verified from this workspace.

- Desktop release refresh: rebuilt Release app and isolated smoke suites for x86/x64 after the report reconciliation change, then packaged `v20261206r5e` for both architectures. Package manifests, required files and SHA-256 values were checked. Full backend/PostgreSQL suite: 15 passed; desktop smoke suites: both architectures passed. Windows 7/helper behavior was not validated by this refresh. The current APK has since been refreshed to internal r6 with mobile money and image-compression fixes.



- Latest continuation check: Release solution rebuilt and isolated business smoke suites completed for x86 and x64. Standard backend run: 14 passed, 1 opt-in PostgreSQL test skipped; the latest full PostgreSQL-enabled run remains 15 passed. Code inspection confirms cloud network/command work is off the WPF UI thread. The rebuild revealed r5d executable bytes differed from the just-built outputs, so I regenerated r5e; both staged architecture binaries and SQLite libraries now match the rebuilt outputs exactly. Checksums and deployment links point to r5e. UI auth-protected pages, Windows 7 and hardware are not verified here.


- Mobile money input audit found reviewed product creation used floating point to convert rupee text to paise. Replaced it with decimal-text parsing bounded to JavaScript's safe integer range and added a Node regression suite. `npm run test:money`, TypeScript, Expo Android export (608 modules), and cached offline native release build pass. Internal APK r5 v2 signature and SDK/package metadata verify; no r5 emulator/device launch is claimed. Tracked as GM-021 resolved.
- Standard backend tests rerun after the mobile-only change: **14 passed, 1 skipped** (the opt-in PostgreSQL integration was not configured for that run). Android money regression and TypeScript tests pass; current-source Hermes export and native internal release build pass. The r5 APK at that point was signature/manifest verified but not device-tested.
- Camera stock-entry images are now downsampled during native decode to a maximum 1280 px dimension and JPEG-compressed before base64 encoding. Oversized compressed images retry at smaller bounds and are rejected locally if they still exceed the API's 5 MB decoded image limit. The user sees the prepared local preview; upload still occurs only on explicit request. Expo ImageManipulator SDK 58.0.16 was added. TypeScript, Android Hermes export and r6 native debug-signed release build/signature/manifest checks pass. No device or camera runtime check is claimed; GM-022 records that limit.

- Security dependency audit surfaced three moderate minimatch advisories through Expo fingerprint. Added a root override to `^11.0.8`; the resolved tree uses 11.0.10. `npm install` reports zero vulnerabilities, and TypeScript, money regression, Hermes export, and native r6 Gradle build pass with the override. Refreshed r6 APK signature/manifest and artifact checksum. Direct `npm audit --omit=dev` could not resolve registry DNS from the sandbox; this limitation is recorded rather than interpreted as a pass. GM-023 resolved.
- Windows 7 diagnostic script now captures both .NET Framework v4 Full `Version` and `Release` values from native and 32-bit registry views. The deployment checklist references both. Script contents and documentation were reviewed; execution still requires a Windows PC, and Windows 7 runtime/hardware gates remain open.
- Completion audit rerun: backend suite **14 passed, 1 PostgreSQL integration skipped**; mobile TypeScript and money regression pass; direct x86/x64 desktop Release builds and isolated business/database smoke suites pass. The solution-level MSBuild invocation with an unsupported platform label failed, so builds were re-run successfully against each desktop and smoke-test project directly. Regenerated current desktop archives as `v20261206r5f` so both packages contain the revised diagnostics; manifests, required files and SHA-256 entries were verified.
- Ran a temporary copy of the diagnostic script on the development Windows host. It generated all seven expected report sections; the machine-specific report was deleted. This confirms local report generation only, not Windows 7 compatibility.
- Installer audit found .NET `AssemblyName.ProcessorArchitecture` reports `None` for both valid app binaries here, causing the packaged helper to reject valid releases. Replaced it with bounded PE-header machine-field detection (I386/x86 and AMD64/x64). Under Windows PowerShell 5.1, isolated install/update/rollback passed for both architectures, and a cross-architecture update was rejected without altering the installed binary. Generated current `v20261206r5h` packages with the fix; both archives were extracted, installed via their packaged helper, and hash-verified. PowerShell 2/Windows 7 execution remains a physical test requirement.
- Label final audit confirms the smoke-tested software page is 76 × 25 mm with two 38 × 25 mm labels across, matching the requested 2-up stock description (4,000 labels, 1-inch core). Recorded the layout as a software check in `HARDWARE_TEST_RESULTS.md`; TE244 driver/media alignment and readable physical barcode remain PHYSICAL TEST REQUIRED.
- Mobile employee-ledger and expense amount rendering now formats integer minor units as decimal text without floating-point division and refuses malformed/unsafe values. Node regression and TypeScript pass; Expo export and native release build pass. Published internal APK r7 with versionCode 2, v2 signature and manifest verified; r6/r7 package ID and signing certificate match and version code increases 1→2. On Samsung SM-A307FN / Android 11, r6 install, r7 upgrade and foreground launch passed; the app-specific crash-log query was unavailable after the command approval system rejected the follow-up. No account or business data was entered. GM-025 records the money fix.
