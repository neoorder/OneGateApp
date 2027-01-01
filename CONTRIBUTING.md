# Contributing to OneGate

For larger changes, consider opening an issue to discuss scope first. See the [README](README.md) for a project overview.

## Development setup

Install the .NET 11 SDK and the [.NET MAUI workloads](https://learn.microsoft.com/en-us/dotnet/maui/get-started/installation?view=net-maui-11.0)
for your target platforms.

- **Android** — Install the Android SDK and JDK required by the workload. The build includes
  [google-services.json](OneGateApp/Platforms/Android/google-services.json) from the repository.
- **Windows** — Install the Windows SDK and MSIX tools. For local unsigned builds, enable
  [Windows Developer Mode](https://learn.microsoft.com/en-us/windows/apps/develop/testing/loose-file-registration)
  and deploy with the **Windows Machine** MSIX profile in Visual Studio.
- **iOS and Mac Catalyst** — Use a Mac with Xcode matching the [.NET Apple workload](https://aka.ms/xcode-requirement).
  Use your own signing identities and provisioning profiles for device and distribution builds.
  For iOS builds on Windows, connect to the Mac with Visual Studio's **Pair to Mac**.

Declare each Swift framework as an `XcodeProject` in its binding project and set `SchemeName`
to the shared Xcode scheme matching the framework's product name. For Windows builds, import
[`RemoteXcodeProject.targets`](RemoteXcodeProject.targets) as shown in the
[translation binding](OneGate.Translation.Apple/OneGate.Translation.Apple.csproj).

Open [OneGateApp.slnx](OneGateApp.slnx), restore packages, and select `OneGateApp` as the startup project.
You can also build Android from the repository root with this command.

```sh
dotnet build OneGateApp/OneGateApp.csproj -f net11.0-android
```

## Repository layout

| Path | Purpose |
|---|---|
| [OneGateApp](OneGateApp) | MAUI wallet, chat, platform integrations, and UI resources |
| [OneGate.DebugProtocol](OneGate.DebugProtocol) | Shared protocol for encrypted DApp remote debugging |
| [OneGate.DebugProtocol.Tests](OneGate.DebugProtocol.Tests) | Remote-debugging protocol tests |
| [OneGate.Translation.Apple](OneGate.Translation.Apple) | Swift translation bridge and .NET binding |
| [OneGate.Tools](OneGate.Tools/README.md) | Payment and authentication QR/deep-link utilities |
| [OneGate.Codex](OneGate.Codex/README.md) | Codex plugin, browser mock, and remote debugger |

## Package versions

All projects use NuGet Central Package Management. To add a direct dependency, put a `PackageReference`
without a version in the consuming `.csproj` and define its `PackageVersion` in the direct dependencies
group in [Directory.Packages.props](Directory.Packages.props) at the repository root.

Transitive pinning is enabled. The shared pins for `Microsoft.Bcl.Cryptography` and
`SQLitePCLRaw.bundle_e_sqlite3` are grouped separately. The Android-only group aligns the AndroidX
Fragment, Lifecycle, and Tracing packages.

When updating Firebase or Google Play bindings, restore the project and check the resolved dependency
graph, then validate Android Release builds and device behavior. When switching Android bindings,
use a clean Android intermediate directory to avoid stale resource IDs.

## Chat and notifications

Keep the master preference per installation and the chat preference per chat device. Turning off the
master preference must preserve each device's setting. For remote push, the chat device
certificate must declare the gateway. Keep provider credentials on the server and message content
out of notification payloads. See the [server push guide](https://github.com/neoorder/OneGateServer/blob/master/docs/push.md)
for registration, callbacks, and deployment.

### Android / Firebase Cloud Messaging

Use a device with Google Play services. For a separate Firebase project, register `org.neoorder.onegate`
and replace the local `google-services.json`. Verify registration with the Firebase installation ID (FID).
Test direct messages with data-only FCM payloads so the client can check the local block list before display.

### iOS / Apple Push Notification service

Enable **Push Notifications** for `org.neoorder.onegate` and regenerate the provisioning profiles.
Verify `aps-environment` in the signed app. Use the profile to select the APNs environment.

### macOS / Mac Catalyst

Regenerate the Mac development and distribution profiles with **Push Notifications** enabled.
Verify `com.apple.developer.aps-environment` in the signed app and match the APNs topic to the bundle ID.

### Windows / Windows Push Notification Services

For remote push, follow the [server setup](https://github.com/neoorder/OneGateServer/blob/master/docs/push.md#windows-凭据与包身份)
and the [Windows App SDK quickstart](https://learn.microsoft.com/en-us/windows/apps/develop/notifications/push-notifications/push-quickstart).
Local notification tests can run without WNS credentials.

- Set `clientId` (Entra application ID) and `servicePrincipalObjectId` (service principal object ID)
  in `OneGateApp/Resources/Raw/wns.json`.
- Register the MSIX COM activator with the client ID as its class ID and
  `----WindowsAppRuntimePushServer:` as its executable arguments. Rebuild and install the signed MSIX.

### Local gateway development

To override the gateway in Debug builds, create `push-development.json` in the app-private data directory.
Set `endpoint` to the registration URL (HTTPS or loopback HTTP) and `audience` to the public HTTPS origin.
The relay must be able to reach `/api/push/notifications` at that origin. Release builds ignore this file.

## User files and chat avatars

Follow the [server upload contract](https://github.com/neoorder/OneGateServer/blob/master/docs/files.md).
Encode avatars as 512 × 512 JPEGs up to 128 KiB. Reuse the same `uploadId` for retries within 24 hours
and sign each attempt with a fresh timestamp. If profile publication fails after upload, retain the
uploaded reference for that account and retry publication without uploading again.

Require public HTTPS for downloads and redirects. Send no cookies or account credentials. Verify the
size, dimensions, format, and SHA-256 before display. On device, test crop cancellation, upload retries,
recovery after restart, account switching, offline cache reuse, and removal.

## Validation

Build each affected target and test UI and platform integrations on a device or emulator.

- **Chat** — The first outgoing message should appear immediately and stay visible. Sending while
  reading older messages should preserve your position. On Android, send a quoted reply at the bottom
  of the chat as the keyboard opens. It should stay visible, arrive once and leave no draft after restart.
  In short chats, visible replies should be marked read without scrolling. Replies behind an overlay
  should stay unread until visible. Check unread badges and reopen the chat to verify its history.
- **Notifications** — Test local and remote delivery separately where supported. Check permissions,
  both preference levels, foreground and background delivery, blocked contacts, duplicates, and taps
  after switching accounts. If the sender or recipient is missing or invalid, tapping the notification
  must neither open a chat nor override an earlier tap while the wallet loads. Opening a chat or marking
  it as read from the list should dismiss only its notifications. On Windows, verify activation with
  the installed MSIX.
- **Translation** — Keep translation on device. Exclude input, results, and native errors from logs and storage.
  Test model download consent, cancellation, network restrictions, offline use, and full-text copying.
  Preserve Google's [attribution](https://cloud.google.com/translate/attribution) in Android translation
  views, including the full-text reader. Keep the Google Translate credit and Google Cloud Translation
  link in the Android listing and help. Verify Apple download prompts on a physical device.
- **Remote debugging** — Use the [real-app test guide](OneGate.Codex/onegate/skills/onegate-dapp-debug/references/onegate-app.md)
  to check pairing, reconnection, and session cleanup. The trusted debugger handles wallet approvals
  for remote sessions. See the [plugin guide](OneGate.Codex/README.md) for validation and packaging.

Run the protocol tests when changing the shared remote-debugging protocol.

```sh
dotnet test OneGate.DebugProtocol.Tests/OneGate.DebugProtocol.Tests.csproj
```

## Contributing changes

Update the relevant documentation. In your pull request, describe the change and affected platforms.
Report build, device, and notification delivery results separately and identify any untested scenarios.
