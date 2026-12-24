# OneGate Codex Plugin

The installable plugin bundle is in [`onegate`](onegate). It is a Skills-only plugin for the official Plugins Directory and includes a Browser Mock, one remote debugger implementation for OneGate's encrypted DApp debugging interface, and a guided workflow for submitting public DApp catalog listing requests.

The debugging skill invokes a stable JSON CLI through `scripts/onegate.cmd` on Windows or `scripts/onegate.sh` on macOS/Linux. These launchers find Node on `PATH`, through `ONEGATE_NODE`, or in Codex's bundled-runtime cache, so Codex does not depend on a globally configured `node` command. The CLI automatically starts an authenticated loopback-only command daemon that owns browser sessions, debug-target connections, and local identities across separate Codex calls. There is no public MCP endpoint, cloud relay, or fixed remote service.

Browser Mock starts an isolated CDP-compatible Chromium-family browser, registers a private dAPI binding and `Page.addScriptToEvaluateOnNewDocument`, and only then navigates to the DApp. It does not proxy or rewrite the page, so ordinary navigation preserves the DApp URL and Origin. Browser discovery is portable and accepts an explicit executable; no browser brand is required.

For platform-WebView or real-wallet testing, the bundled CLI acts as a compatible remote debugger and `debug-target pair start` creates a short-lived QR invitation. In OneGate's **Developer Center**, enable **Developer Mode** and select **Pair remote debugger** to scan the invitation. Once you confirm pairing, OneGate saves the debugger's identity and uses Bonjour/mDNS to reconnect while Developer Mode is enabled. Signed ephemeral P-256 ECDH, HKDF-SHA256, AES-256-GCM, monotonic frame sequences, and independent remote-debugger/debug-target identities protect the LAN transport. Every dAPI request is traced. OneGate decides which calls become pending requests; the remote debugger presents any pending method for an explicit approve/reject command without classifying methods itself, and can attach an optional JSON result that OneGate validates for the specific RPC method. In a remotely started DApp session, remote approval replaces the ordinary in-app confirmation on every network. The app-side interface does not depend on Codex-specific session semantics, so other trusted tools can implement compatible remote debuggers in the future.

On first use, the runtime creates one persistent Neo N3 development account in the operating system's application-data directory. The private key stays in the daemon. DApps receive normal NEP-21 account and signing results through the injected provider, and the same address is reused until `identity regenerate --confirm` is explicitly requested.

The bundled profile uses `offline` transaction mode: signing works with real P-256 signatures, balances default to zero, transactions fail with insufficient-funds or RPC errors, and nothing is broadcast. A custom profile can set `transactionMode` to `simulate` to opt into clearly fake transaction-success paths. `review start` also serves an included DApp fixture on a temporary loopback URL, giving reviewers a reproducible end-to-end test without external hosting.

The `onegate-submit-dapp` skill follows the repository's canonical DApp submission issue form. It can inspect public project metadata, collect missing fields, validate URLs and catalog choices, screen the draft for secrets, and show the exact public issue before submission. It creates an issue only after the user confirms the form declarations and authorizes the public write. An authenticated GitHub connector or CLI can complete the submission; otherwise the skill returns the completed draft with the canonical form URL.

## Validate

Node.js 22 or newer is required. Run the tests from the project directory:

```text
node --test tests/browser_mock.test.mjs
```

The integration test drives the public CLI through the daemon and uses any available compatible browser in headless mode. If none is installed, only the browser-dependent test is skipped. The plugin and both Skills are also validated before packaging `onegate` for submission.

## Package

After validation, build the release archive from the project directory:

```text
pwsh -File scripts/Package-OneGatePlugin.ps1
```

The script reads the release version from `onegate/.codex-plugin/plugin.json`, includes hidden plugin metadata, verifies required ZIP entries, and prints the archive's byte count and SHA-256 hash. It creates `dist/onegate-plugin-<version>.zip` for the official Skills-only submission and local plugin distribution. The bundle includes the plugin manifest and both Skills.

Existing release archives are protected by default. Pass `-Force` only when intentionally rebuilding the same version.
