# Garment Manager updates

## One-time setup

1. Use the r3 USB kit matching the existing installation. Verify a separate database backup first. Run the PC check and then the installer under Desktop\tools as administrator. Keep the entire kit for recovery. Only use an installation folder protected from ordinary user writes, such as Program Files.
2. Create a dedicated Oracle Object Storage bucket for public software downloads, or use an HTTPS static folder. Allow anonymous object reads only if you want anyone with the URLs to be able to download the software. Keep writing private. Never put backups, private keys, service credentials or shop files here.
3. Upload the four files in artifacts/Oracle-updates-20261215r3 individually at the same level, ZIPs first and .sig files last. Do not unpack the ZIPs. Use direct HTTPS URLs without redirects. Test the latest-x64.sig URL without signing in. Copy its address up to and including the final slash before latest-x64.sig.
4. Sign in as admin. In Home → Shop settings → Software updates → Update server paste the folder address. Choose Save and check. This setting is per Windows user. The installed r3 build should say it is current.

## At the counter

The app checks at admin sign-in. Check for updates works on demand. Remind me later defers automatic checks until an admin signs in after 24 hours. Finish transactions and drafts, close other instances, and press Update now. Approve the Windows prompt. No connection is required to continue using the installed application.

The app verifies the release notice and ZIP, then verifies a SQLite backup under C:\ProgramData\GarmentManager\Backups before closing. The helper verifies the signed bytes again and stages only four program files. It saves the previous files in a rollback folder. The normal startup database initializer handles migrations. Retain an independent backup on another device. Same-disk backups cannot recover a failed disk.

If the copy fails the helper attempts to put back the previous program files. Power loss, startup errors or migration problems may require manual recovery. Stop entering transactions, preserve the current database and logs, and follow the USB rollback instructions with the matching pre-update backup. Restoring a backup discards changes made after that snapshot. Do not restore over newer bills without reconciling them first.

## Publishing future builds

Build and test Release for each platform. Run tools/package-desktop.ps1 with a new YYYYMMDDrN version. Inspect the ZIPs. Use tools/sign-desktop.ps1 -Version YYYYMMDDrN -Notes "Short description" from the original Windows publisher account. Publish the two versioned desktop ZIPs and then the two latest signatures. Keep earlier ZIPs during rollout. Never publish the entire artifacts directory. The updater checks architecture and numeric release order. The updater itself is serviced separately by trusted installer maintenance.

The signing key is held in the Windows user key container GarmentManager.Publisher.v1. Back it up securely offline before replacing this PC. Losing the key requires trusted manual reinstallation with a new public key. The public part is in tools/update-public.xml. No hosting credentials are bundled.

Oracle resources and quotas are described in https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm . The phone sync API and PostgreSQL require a separate deployment.
