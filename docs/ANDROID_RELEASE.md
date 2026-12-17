# Android build and signing

## Internal test APK

The current workspace artifact is [Garment Manager internal test APK r10](../artifacts/GarmentManager-Android-internal-test-debug-signed-v20261214r10.apk). It includes durable mobile stock-adjustment retries, PC result polling that stops when a command is applied or rejected, exact money display for sales, employee ledger and expense amounts, safe decimal-text conversion for rupee prices in reviewed product entry, and on-device photo downsampling plus JPEG compression before base64 upload. Android `versionCode` is 5 so it can be installed over the prior internal version. It was rebuilt from the release variant, verified with Android APK Signature Scheme v2, and its manifest reports package `com.anonymous.garmentmanager`, min SDK 24 and target SDK 36. It is signed with React Native's default Android debug key. Use it only for internal installation testing. Do not publish it or use it as a production update; a production build signed by another key cannot update an installation signed by this debug key.

The internal build can be reproduced from `mobile\android` with Gradle 9.4.1:

```powershell
$env:GRADLE_USER_HOME = 'E:\Billing Software\.task-temp\gradle-home'
.\gradlew.bat --no-daemon --console=plain :app:assembleRelease -PallowDebugReleaseSigning=true
```

The debug signing opt-in is explicit. A release build without a production keystore now fails instead of silently using the debug certificate.

## Production signing

Expo regenerates the signing rules through `mobile/withReleaseSigning.js`, registered in `mobile/app.json`. After template changes, run `:app:preReleaseBuild` without signing variables or the internal flag and confirm that `verifyGarmentReleaseSigning` rejects the build.

Create a release key in a protected location and preserve an independent secure backup. Loss of the private key prevents updates to apps signed by it. Never commit a keystore, password, or signing secret, and never put them in an APK or source file.

For example, `keytool -genkeypair` can create an RSA signing key; omit password command-line options so the tool prompts securely. Load these environment variables from a protected secret store in the build session:

```powershell
$env:GM_ANDROID_RELEASE_KEYSTORE = 'C:\secure\garment-manager-release.jks'
$env:GM_ANDROID_RELEASE_STORE_PASSWORD = $storePasswordFromSecretStore
$env:GM_ANDROID_RELEASE_KEY_ALIAS = 'garment-manager'
$env:GM_ANDROID_RELEASE_KEY_PASSWORD = $keyPasswordFromSecretStore
```

Run `:app:assembleRelease` without `-PallowDebugReleaseSigning=true`. The Gradle build requires all four values and uses that key. Prefer a protected CI secret store over persistent shell history. Before distribution, choose an organization-owned Android application ID (the current `com.anonymous.garmentmanager` is a development identifier), set the final version code/name, and test install/upgrade on supported devices.

## Verification limits

GM-037 preserves final command results when older requests arrive late. GM-032 adds desktop price limits and allows corrections after HTTP 422 validation errors. Deploy the updated backend alongside r9. Handset testing of r9 remains pending.

The current APK bundles ARM and x86 ABIs, has min SDK 24 and target SDK 36. Its signature and manifest were checked locally. On 2026-12-12, r6 was installed and then upgraded to r7 on a Samsung SM-A307FN running Android 11; both streamed installs succeeded, and r7 versionCode 2 opened with `MainActivity` in the foreground. No account was entered and no business data was created. The app-specific crash-log query could not be rerun after the command approval system rejected further device access, so a clean crash log is not claimed. The configured Pixel 8 API 37 AVD has remained `offline` in earlier attempts. Camera, authenticated cloud session, backend, AI and feature workflows remain unverified. A built APK is not evidence of live API or AI service operation.





