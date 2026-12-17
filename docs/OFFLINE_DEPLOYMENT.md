# Offline desktop package

Before first cloud sign-in, verify the server and Store ID with the shop administrator. Windows r11 keeps the database linked to that Store ID even after sign-out. A different shop needs a separate database. Signing out does not transfer queued records.

Windows r10 checks synchronization every two minutes while signed in. A cashier session can upload queued records automatically when the current Windows account has a valid saved cloud session. An administrator must configure the cloud connection and sign in again when the session expires. Only a signed-in local administrator receives and applies mobile requests, including when there are no outgoing records. Local checkout works without a cloud session.

The r6 USB checker includes system and printer details in its PC-check report. STOP indicates a failed prerequisite or sample test. REVIEW indicates incomplete diagnostic information. Resolve either result before installing. A PASS still requires physical hardware testing. Review private paths and printer names before sharing.

For the reported Windows 7 Professional 64-bit shop PC with 6 GB RAM, use the [x64 USB kit](../artifacts/GarmentManager-Shop-PC-x64-v20261217r1.zip) for a fresh installation. Extract locally and run 1-Check-PC.cmd before installation. Confirm SP1 using winver and check .NET Framework 4.8 in the report. Keep existing installations on their original architecture.

For a new 32-bit PC, copy the [x86 USB test kit](../artifacts/GarmentManager-Shop-PC-x86-v20261217r1.zip) to a writable local folder and extract it. Read `0-START-HERE.txt` and run `1-Check-PC.cmd` as a normal user. A passing result covers sample transactions only. Confirm Windows 7 SP1, printer, scanner and restart behavior separately. The corrected x86 r5 installer is under `Desktop\tools`. Existing x64 installations must stay on x64.

Build a release zip from the workspace with PowerShell:

```powershell
$env:TEMP = 'E:\Billing Software\.task-temp'
$env:TMP = $env:TEMP
& 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\MSBuild.exe' GarmentManager.sln /p:Configuration=Release /p:Platform=x86 /m:1 /nr:false
& 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\MSBuild.exe' GarmentManager.sln /p:Configuration=Release /p:Platform=x64 /m:1 /nr:false
.\tools\package-desktop.ps1
```

The resulting archives are under `artifacts`. Current development-host packages: [Windows x86 r1](../artifacts/GarmentManager-Windows7-x86-v20261217r1.zip) and [Windows x64 r1](../artifacts/GarmentManager-Windows7-x64-v20261217r1.zip). Their SHA-256 values are listed in [the artifact checksum file](../artifacts/SHA256SUMS-20261217.txt). After copying to the shop PC, run `certutil -hashfile GarmentManager-Windows7-x86-v20261217r1.zip SHA256` (or the x64 filename) and compare the 64-digit hash before extracting. Use the x86 package for broad x86/x64 compatibility unless the target PC is confirmed to run 64-bit Windows and the x64 native SQLite runtime is separately validated.

## Transfer and first setup

The shop PC does not need Codex, Antigravity, Python or Node.js. Transfer the chosen zip with a USB drive or another approved offline method and extract it. Run `tools\install-update-garment-manager.cmd` as a Windows administrator to install under Program Files. The helper checks the executable architecture and includes rollback support. It changes application binaries only; it does not touch the shop database. The package README lists the runtime requirements and first-use steps.

Before the first launch, run `tools\prepare-shop-data-folder.cmd` as a Windows administrator. It creates a dedicated local `GarmentManagerUsers` group and sets Modify access on `C:\ProgramData\GarmentManager` for that group, while keeping Administrators and SYSTEM in control. Add only the shop Windows accounts with `net localgroup GarmentManagerUsers ACCOUNTNAME /add`. The application then creates its SQLite database and logs there. Do not put the live database in the install folder or a USB drive.

Before updating, close the app and create a verified backup from the application, then copy it to a separate device. The helper preserves old binaries in a `rollback-*` folder. To roll back, first restore the database backup matching that older release, then run the helper from its extracted package and pass `-RollbackDirectory` with the chosen folder. The helper never performs a database migration or restore.

The packages contain the desktop executable and matching SQLite libraries. They do not configure the cloud service, carry cloud credentials, install device drivers, or certify Windows 7 compatibility. First test on the shop PC with a disposable database and verify startup, backup/restore, scanner, printer, offline billing and TLS sync. Retain a known-good database backup before shop data entry.




## Shop labels, 2026-12-14

For the SANJAY D. S. label select 79 x 25 mm for a full two-up page at 100% scale. Each label is 38 x 25 mm with a 3 mm center gap. The native test used a 3 mm feed gap. The left lines use category, description (colour if empty) and product name. The optional vertical code wraps rupees in 01 and 10, so 100 becomes 0110010. This is readable by customers and does not encrypt the cost.


## Desktop r3 and USB r4, 2026-12-14

Press Enter after entering your password or PIN. F2 opens billing and focuses the barcode field. Double-click the shaded quantity or final price to edit it. Payment and total remain at the bottom while scrolling. Admins can preview selected variants before choosing Print on TE244. This sends 203 dpi bitmap rows to the local USB queue named TSC TE244 with 3 mm gaps. Check the count and cost code before confirming. Other print options opens the Windows driver dialog. Check the queue before retrying any interrupted batch.


## Desktop r4 and USB r5

Home shows daily net sales, bills and expenses to administrators. Refresh to update them. Expand Shop settings sections to manage backups, cashier accounts and cloud access. On Billing, use Recent bills to review an earlier sale and Back to bill or F2 to resume the open cart. Choose Cash or UPI before completing the sale. In Inventory, press Enter to search and choose New item, then More options for detailed entry and templates.


## Stock entry in desktop r5 and USB r6

Choose Receive stock and scan one existing label, or choose a row and Receive selected. Enter the number delivered or use the + buttons. Check the new total before choosing Add to stock. Cost and selling price stay unchanged. Use Stock corrections and cost changes for a new unit cost.

For New item enter the name and selling price once, then fill only the sizes received. Blank category and colour become Other and Unspecified. Enter cost for profit reports and the optional label code. The initial low stock threshold is two per size. Save item generates barcodes. Select More options for the full form when prices differ by size.

[Signed Windows updates and hosting](UPDATES.md)
