# Garment Manager

For a new Windows 7 SP1 PC, start with the [offline x64 USB test kit](artifacts/GarmentManager-Shop-PC-x64-v20261217r1.zip) and [checksum](artifacts/SHA256SUMS-20261217.txt). Extract the ZIP and run `1-Check-PC.cmd` before installation. See [offline deployment](docs/OFFLINE_DEPLOYMENT.md).

Local-first garment shop management software. The required Windows desktop target is WPF on .NET Framework 4.8 with SQLite; cloud services are independent FastAPI/PostgreSQL projects, and the admin client is React Native with Expo.

## Current state

The WPF app provides initial administrator setup, admin/cashier sign-in, product/inventory tools, two-up labels for the requested 38×25 mm, 4,000-label, 1-inch-core stock, scanner-first cash/UPI billing, backup/restore, durable local sync outbox, returns/exchanges with admin reversal/history, local business reports and expense entry, and employee attendance/payroll/advance/loan ledgers. Isolated x86/x64 tests pass for these software services. The FastAPI service has passed isolated tests and an opt-in HTTP integration run against disposable PostgreSQL. The Expo app includes cloud-backed admin screens and queued stock/product requests. The current [internal Android test APK](artifacts/GarmentManager-Android-internal-test-debug-signed-v20261214r10.apk) builds and verifies, uses version code 5 and is debug-key signed. GM-037 keeps delayed responses from overwriting final command results. GM-032 fixes price validation and rejected request retries. Handset verification is pending for r10. On 2026-12-12 r7 installed over r6 and opened to its main activity on an Android 11 Samsung test handset. No app account or business data was entered; camera, backend, AI and crash-log checks remain outstanding. Hosted PostgreSQL, public HTTPS, live desktop sync, production Android signing, AI-provider operation, Windows 7 and physical scanner/printer operation remain unverified.

See [implementation status](docs/IMPLEMENTATION_STATUS.md), [Windows 7 compatibility](docs/WINDOWS7_COMPATIBILITY.md), and [Android build/signing instructions](docs/ANDROID_RELEASE.md). Desktop x86/x64 builds and isolated authentication, inventory and billing tests pass on the development host. Windows 7 and physical device operation remain unverified.

Current Windows packages: [x86 r1](artifacts/GarmentManager-Windows7-x86-v20261217r1.zip) and [x64 r1](artifacts/GarmentManager-Windows7-x64-v20261217r1.zip). They include the current PC diagnostic and installer helpers and are development-host packages; they do not certify Windows 7 operation.

The current Android build is an [internal test APK](artifacts/GarmentManager-Android-internal-test-debug-signed-v20261214r10.apk), signed with the default debug key and not suitable for production distribution. The desktop release packages and APK have SHA-256 values in [the artifact checksum list](artifacts/SHA256SUMS-20261215.txt).

[Assistant commands, stock entry, checkout and voice setup](docs/SHOP_ASSISTANT.md)

[Signed Windows updates and hosting](docs/UPDATES.md)

[Supabase setup for the desktop and mobile backend](supabase/README.md)
## Desktop dependencies for a fresh checkout

Restore desktop/GarmentManager/packages.config with NuGet into packages at the repository root. The main desktop project targets .NET Framework 4.8. Obtain the SQLite 3.54.1 Windows DLL archives from sqlite.org. Extract sqlite3.dll from each archive, verify the SHA-256 below and place it at the matching path.

| Destination | SQLite DLL SHA-256 |
| --- | --- |
| native/sqlite/x64/e_sqlite3.dll | 4b59d3cded9dc1608544160f3b4b10ac974c6ac0d6ffc23064e5f4c8dbd05aea |
| native/sqlite/x86/e_sqlite3.dll | bcdd589d95be8ff0fe38e3e610ed585d8bf6393ad69224e7ef6adbbb9bf913e2 |

The separate Windows 7 sample build used a legacy SQLite provider. The main build still requires the newer framework. Keep the shop PC on the tested demo until the production build is verified there.
