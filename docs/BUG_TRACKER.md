# Bug tracker

GM-044 (fixed in Windows r11). Switching cloud stores could redirect queued records because sign-in immediately starts synchronization. Validate the saved store UUID before HTTPS login and inside the session write transaction.

## Open

| ID | Severity | Status | Finding | Next action |
|---|---|---|---|---|
| GM-002 | Blocker | BLOCKED | The shop Windows 7 SP1 PC and required scanner/printer are not available to this development environment. | Run the PC diagnostic script and physical compatibility/hardware checks before deployment. |
| GM-009 | Major | RESOLVED | Expo SDK alignment was fixed to Expo 58.1.1 and React Native 0.88.1 after npm registry access recovered. | Keep SDK package versions aligned during future Expo upgrades. |
| GM-011 | Major | BLOCKED | PostgreSQL DDL and repository transactions pass against a disposable local PostgreSQL 18.6 cluster, but no hosted service or production `DATABASE_URL` is configured. Live cloud integration and reconnection remain unverified. | Provision the hosted PostgreSQL service, apply the checksummed schema, then run deployed HTTPS integration and reconnection tests before enabling sync. |
| GM-012 | Blocker | IN PROGRESS | WPF HTTPS sender and transactional producers now cover current local business event types, but live PostgreSQL/API receipt and reconnect behavior remain unverified. | Configure PostgreSQL; verify WPF login, commit, retry, expiry and reconnection against the deployed API. |
| GM-013 | Major | IN PROGRESS | Android camera capture, editable AI/OCR suggestions (including review-only possible barcode digits), and reviewed product creation requests are implemented. The shop PC applies product, variants, opening stock, outbox snapshots, audit and idempotent receipt transactionally. Provider needs `OPENAI_API_KEY` and `OPENAI_VISION_MODEL`; live provider/API/device tests remain outstanding. | Configure PostgreSQL and vision provider; verify suggestions and reviewed entry on a device and live service. |
| GM-017 | Major | IN PROGRESS | Internal r7 installed over r6 and opened to its main activity on Samsung SM-A307FN / Android 11. No account or business data was entered; app-specific crash-log review and camera, authenticated/live API and AI flows remain unverified. Production release signing key and final organization-owned Android application ID are not provisioned. Pixel 8 API 37 AVD remains `offline`. | Test camera and authenticated workflows on a supported device when hosted services are provisioned; provision production signing identity/final application ID before distribution. |

## Resolved

GM-043 — The desktop timer ignored queued sales during cashier sessions and skipped mobile commands when there were no local uploads. Windows r10 allows automatic outbound delivery during an authenticated cashier session using the configured cloud session. Only administrators poll and apply incoming changes. Session reads and queue checks run off the UI thread.

GM-042 — Converting the earliest accepted shop date to UTC raised OverflowError. The dashboard and reports now return HTTP 422 for unrepresentable date boundaries. The API declares Pydantic 2 and tzdata directly.

GM-041 — Repeated replacement scans changed the stored quantity while the WPF display still showed one. Exchange rows now notify the binding when quantity changes. Both cart types preserve invalid quantities for correction instead of incrementing them or resetting them to one.

GM-040 — Reloading the original bill immediately hid the return confirmation and the administrator reversal confirmation. Windows r8 preserves the receipt details and treats a refresh error after commit as a display problem, with instructions to avoid resubmission.

GM-039 — The label paginator reported US Letter even for 76 × 25 mm fixed pages. Windows r7 explicitly sets the paginator size. The app asks before printing on unknown or mismatched paper, non-100% scaling or multiple pages per sheet. It leaves driver settings unchanged.

GM-038 — WPF positioned both labels in the first slot because the parent was a FixedPage and the offsets were Canvas properties. FixedPage offsets now separate the columns. Centering bars with two nominal 203 dpi dots per narrow element corrected uneven widths on generated eight-character codes. Use Windows r6 or USB kit r3 for printing. Physical alignment is pending.

GM-037 — A delayed mobile poll could replace a final command result with pending after polling stopped. Stock and product handlers now ignore late responses once a final state arrives. Product creation confirmation also distinguishes local creation from subsequent inventory sync.

GM-036 — Debug smoke tests selected the desktop debug fallback when the test database directory was absent. Both smoke-test architectures now use GARMENT_MANAGER_TEST in Debug and Release. Debug retains symbols and disabled optimization. Application builds are unchanged.

GM-035 — Concurrent identical sales sometimes returned HTTP 409 when the bill index won the insert race. PostgreSQL now handles either unique index and verifies the stored event ID, type and payload digest before acknowledging a retry.

GM-034 — AI colours could exceed the mobile variant limit. Provider schema and response validation now enforce 40 UTF-16 units for colour. Unexpected fields and non-ASCII barcode digits are rejected.

GM-033 — A JPEG header followed by junk reached the vision provider. The API now verifies and decodes still images and limits decoded pixel count before forwarding. Confirmed locally with a mocked provider.

GM-032 — Mobile entry and API requests allowed prices above the desktop limit. Confirmed validation failures also locked saved requests. Both prices now cap at 99,999,999,999 paise. Product and stock retries clear on HTTP 422 with detail after successful secure deletion. Ambiguous outcomes keep the saved request.

GM-031 — The API applied a unit price ceiling to entire returns and reversals. It now checks line totals against quantity and unit price and allows signed 64-bit nonnegative settlement totals.

GM-030 (Major) — Daily trends deducted the settlement refund instead of the returned merchandise credit during exchanges. Reports now deduct the full line credit. Sync rejects settlements inconsistent with the merchandise totals.

GM-029 (Major) — The API rejected the new shop day while a UTC server was still on yesterday. Dashboard and report validation now use the configured shop clock.

GM-028 (Major) — Android r7 expected a nested employee payload. The API now provides it alongside the existing flat fields. Inventory, profiles and attendance now count distinct current records toward the requested limit after filtering archived products.

GM-027 (Major) — Fixed silent truncation of cloud dashboard and report calculations at 5,000 transactions or 10,000 reversals and product snapshots. PostgreSQL now streams matching rows in batches of 256.

GM-026 (Major) — Expo regeneration restored unconditional debug signing. The local config plugin now reapplies signing selection and credential validation on prebuild.

| ID | Severity | Finding | Resolution |
|---|---|---|---|
| GM-001 | Blocker | .NET Framework 4.8 reference assemblies were absent from the development host. | Installed the Developer Pack; WPF x86 and x64 builds pass. |
| GM-003 | Major | SQLite provider could not load its native library. | Pinned provider 2.0.4 and staged the matching x86/x64 native libraries; isolated database tests pass on this host. |
| GM-005 | Major | Initial project selected C# 7.3, which the installed legacy compiler rejected. | Set the project language version to C# 5; current source uses no newer syntax. |
| GM-006 | Major | Initial SQLite package pin was on the deprecated 1.0.x line. | Replaced it with `System.Data.SQLite` 2.0.4. |
| GM-007 | Major | Database smoke test initially failed to load `e_sqlite3.dll`; the upstream SQLite archive names it `sqlite3.dll`. | Staged each architecture-specific archive under the provider's required `e_sqlite3.dll` name; x86/x64 tests pass. |
| GM-008 | Minor | Backend wheel build initially lacked `bdist_wheel` and pip's default temp path was inaccessible. | Installed compatible wheel tooling and added `tools\build-backend.cmd` to select a writable workspace temp directory. |
| GM-010 | Major | WPF window did not remain available after a standalone smoke command. | Re-ran all UI actions inside one interactive test session using an isolated database; setup, sign-in, product creation, barcode lookup and label preview succeeded. Gracefully closed the test windows. |
| GM-015 | Major | Debug and smoke builds could fall back to the production ProgramData database or log directory when their isolation setting was missing. | Debug database/log paths now default to `debug-data` beside the development executable. The Release smoke harness fails closed without an explicit test data path, and regressions cover both database and log paths in x86/x64. Removed the isolated UI-test log created before the logger fix; no shop database or account was created. |
| GM-016 | Minor | First-run sidebar copy was clipped by the narrow navigation rail. | Widened the rail and constrained metadata width so labels wrap; verified in the isolated WPF first-run screen. |
| GM-014 | Major | Native Expo prebuild succeeded, but Gradle 9.4.1 was not cached and prior wrapper downloads failed. | Downloaded the pinned distribution with approved network access, redirected Gradle cache to workspace storage, installed required Android SDK Platform 37.0, and built the release APK successfully. APK signature and manifest verified; startup/install passed on a separate disposable API 36 emulator. |
| GM-018 | Major | A mobile stock-adjustment retry created a new event ID after a timeout, which could queue the same adjustment twice if the API had accepted the first request. | Persist the exact stock payload and event ID in SecureStore before sending, reuse it on retry, prevent rapid duplicate submits, and poll the shop PC's applied/rejected result until terminal status. API regression verifies identical retry acceptance and changed-payload conflict; mobile typecheck and release APK build pass. Physical offline retry still needs handset testing. |
| GM-019 | Major | Cloud report and Android sales currency display could round cents when large accepted minor-unit values crossed float/JavaScript exact-integer limits. | Switched backend formatting to signed integer division/remainder and added an exact `total_amount` string to mobile sales responses; Android displays that string rather than converting the raw sale total. Regression tests cover backend formatting and a valid sale above JavaScript's exact-integer range. Backend suite passes; mobile typecheck and release build pass. |
| GM-020 | Major | Mobile report product/category totals did not reconcile desktop returns because return lines carried variant IDs without barcodes, category totals ignored returns, and exchange replacements were omitted from category totals. | Desktop return/exchange outbox events now carry item identity/category snapshots. API reports reconcile variant-ID legacy returns via product snapshots, net return lines, add exchange replacements, and omit reversed returns. Backend regressions cover memory and real PostgreSQL HTTP routes; x86/x64 desktop outbox smoke suites pass. |
| GM-021 | Major | Reviewed mobile product entry converted rupee text to floating point before producing paise, risking rounded prices for very large inputs. | Decimal text is parsed into safe integer paise and malformed, over-precision, or unsafe values are rejected. Node regression cases and TypeScript check pass; updated internal APK r5 builds and verifies. |
| GM-022 | Major | Camera capture requested a full-resolution base64 image, increasing memory use and risking oversized AI upload payloads. | Capture no longer creates base64 in the picker; image manipulator downsamples during decode to bounded dimensions, compresses JPEG, retries smaller sizes if needed and rejects output above the API upload limit. Typecheck, Android export and r6 native build pass; physical camera execution remains unverified. |
| GM-023 | Major | Expo fingerprint pulled `minimatch` 10.2.6, which had two moderate advisories. | Added a root override to patched `minimatch` 11.0.8 or later; resolved tree uses 11.0.10. `npm install` audit reports zero vulnerabilities; Expo TypeScript, money tests and Android export pass. |
| GM-024 | Major | Installer helper used `.NET AssemblyName.ProcessorArchitecture`, which reported `None` on valid x86/x64 application binaries in the current Windows PowerShell host, so installation would reject both releases. | Read and validate the PE signature and machine field directly. Windows PowerShell 5.1 install/update/rollback checks pass for x86 and x64, and cross-architecture update is rejected without changing installed binaries. Windows PowerShell 2 and actual Windows 7 still require physical verification. |
| GM-025 | Major | Mobile employee ledger and expense screens converted integer paise through floating-point division, unlike sale displays. | Added validated integer minor-unit text formatting with exact cents and grouping, returning “Unavailable” for malformed or unsafe values rather than showing a false zero. Boundary regression tests, TypeScript, Expo export, and Android r7 build pass. |





## GM-045 (2026-12-14)

Android r10 (version code 5) blocks stock and product submissions during saved request recovery and while previous PC confirmation is outstanding. TypeScript, money tests and retry tests including delayed and failed storage reads passed. Verified source map lines, packaged bundle, v2 signature and same debug certificate as r9. Handset and hosted sync testing remain pending.
