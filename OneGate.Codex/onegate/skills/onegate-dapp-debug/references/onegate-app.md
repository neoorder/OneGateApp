# OneGate debug target

The plugin's `onegate` target controls DApp sessions in the installed OneGate app on Windows, Android, iOS, or Mac Catalyst. Other debuggers can implement the same pairing and session protocol. To opt in, enable **Developer Mode** in OneGate’s **Developer Center**. Turning it off closes the connection and remote sessions while keeping the list of trusted debuggers.

## Pairing and discovery

`debug-target pair start --output <png>` creates a two-minute QR invitation containing one or two local TCP endpoints, an ephemeral pairing secret, and the remote debugger's public identity. The invitation is not printed in the CLI JSON result. Select **Pair remote debugger** in the **Developer Center**, scan the code and verify the debugger’s name and fingerprint before authorizing it. On Android 17 and later, allow local network access when prompted.

Both peers authenticate independent persistent P-256 identities, derive session keys with signed ephemeral P-256 ECDH and HKDF-SHA256, and protect every subsequent frame with AES-256-GCM, monotonic sequence numbers, and replay rejection. A new random reconnect secret is exchanged inside the paired encrypted channel. This remote debugger implementation stores its identity and trusted debug targets only in local plugin state; OneGate keeps its side in operating-system secure storage.

The daemon advertises `_onegate-debug._tcp.local` over Bonjour/mDNS. With Developer Mode enabled, OneGate uses service discovery to reconnect to trusted debuggers even when their ports change. If multicast discovery is unavailable, generate a fresh QR code and scan it to connect directly. Only one remote debugger can be active in an app instance.

## Sessions and approvals

Keep a OneGate main window open. Starting a real-app session uses the **Quick launch** flow in that window and accepts only HTTPS DApp URLs. Wait for a session to open before starting another with the same URL. Status, visible-WebView PNG screenshot, reload, stop, console capture, dAPI trace, and main-world JavaScript evaluation are available through the common `session` commands.

Every dAPI call is recorded in `session trace`. OneGate's RPC method decides whether a call becomes a pending request, and any dAPI method may require approval; the remote debugger does not classify methods. Read pending methods and parameters with `session requests`, then explicitly approve or reject each request id. An approval can carry an optional arbitrary JSON result. The remote debugger transmits that result without interpreting it, while the specific OneGate RPC method decides whether and how to validate and consume it. Other calls continue, and there is no approve-all operation. A remote-debugger disconnect or two-minute approval timeout fails the pending request closed. Logs and traces are bounded in memory and are discarded with the remote session; a screenshot is written only to the explicit CLI output path.

In a remotely started DApp session, an explicit remote-debugger approval and its optional result replace the ordinary in-app interaction on every network according to the target RPC method's policy. Starting such a session delegates approval authority to the trusted remote debugger and accepts the associated wallet risk.

Trust outlives sessions. `debug-target forget --id <debug-target-id> --confirm` removes the debug target from the remote debugger. The user can independently remove a remote debugger under **Trusted remote debuggers** in OneGate’s **Developer Center**. Forgetting either side requires a new QR pairing before another connection succeeds.
