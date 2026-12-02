# Permanent APK signing and releases

This is a separate, one-time setup. The existing android.yml already supports signed release builds. Do not generate or enter credentials on a borrowed computer. Use your own Android phone with a trusted Termux installation, or your own PC with a JDK. Keep a private encrypted backup of the keystore and passwords; losing them can prevent future in-place updates. Never commit the key or secrets, send them in chat or print them in a public workflow log.

On a trusted device with JDK keytool, generate a dedicated key:

```
keytool -genkeypair -v -keystore pkhex-touch.jks -storetype JKS -alias pkhex-touch -keyalg RSA -keysize 3072 -validity 10000
```

Use a strong password and store it securely. You may use the same key and store password if desired. To encode the file on a trusted device with GNU base64:

```
base64 -w 0 pkhex-touch.jks > pkhex-touch-key.b64
```

The .b64 file contains the private keystore, not a public certificate. Keep it private. Go to the repository Settings > Secrets and variables > Actions > New repository secret. Set these four values:

- ANDROID_KEYSTORE_BASE64: entire single-line contents of the .b64 file
- ANDROID_KEY_ALIAS: pkhex-touch
- ANDROID_STORE_PASSWORD: chosen store password
- ANDROID_KEY_PASSWORD: chosen key password

Keep the original .jks and password backup in a secure private location. Delete unnecessary plaintext copies of the encoded file after adding the secret.

Run Android build manually on main with publish enabled. It runs smoke tests, builds a release-signed APK and creates a draft release with checksum. Review the signed-release artifact and test it. Export all backups and save edits before the one-time removal of the debug build. Install the signed APK. Publish the draft as a stable (not prerelease) release only after testing and providing corresponding GPL source. Do not use the debug test artifact to update the signed APK. Future updates must be built with publish enabled and the same secrets. The existing workflow uses GITHUB_RUN_NUMBER for ApplicationVersion; keep version codes increasing and do not reset the workflow numbering. The in-app updater uses GitHub's latest stable release, opens its APK link in the system browser and leaves installation to Android. No silent installation is implemented.
