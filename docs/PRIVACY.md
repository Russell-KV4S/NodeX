# NodeX privacy policy

*Last updated: 2026-11-21. Applies to NodeX on Android, Windows, Linux and macOS.*

NodeX is a free, open-source AllStarLink node app. It has no accounts, no advertising, no analytics and no telemetry. The developer runs no server that receives your data.

## What NodeX does with your data

**Stays on your device**
- Your settings (node number, favourites, audio options) are saved in the app's private storage.
- Your AllStarLink node password is stored only in the platform's secret store (the Android Keystore on Android). It is never written to the settings file or to the log.
- Android Auto Backup may copy the settings file (not the password) to your own Google account backup, as for any app. You can switch that off in Android settings.
- Starting in NodeX 1.28, Audio Replay saves received and transmitted audio clips in the app's private storage by default. You can turn saving off or change the number of retained clips in Settings. In Audio Replay you can delete a clip, clear the history, or explicitly share a WAV file. NodeX keeps clips on your device, and Android's app backup excludes them.

**Sent over the network, only because you asked NodeX to connect**
- **AllStarLink registration** (`register.allstarlink.org`): your node number and the public IP address and port your connection comes from. By default NodeX registers over IAX2 (UDP), which proves the password with a one-time MD5 challenge instead of sending it; if that does not work on your network it registers over HTTPS, which sends the node password inside the encrypted connection. This is how an AllStarLink node tells the network where it is. It is governed by AllStarLink's own policies.
- **Network address checks (STUN)**: once after registering on a network, and then every 25 seconds while registered over IAX2, NodeX sends a tiny STUN request from its call socket to `stun.l.google.com` (Google) and, for the one-time check, also `stun.cloudflare.com` (Cloudflare). They see your public IP address and port, nothing else. This keeps the mobile carrier's address mapping alive and spots an address change, so other nodes keep accepting your links.
- **Looking up and linking nodes** (`stats.allstarlink.org`, DNS, and IAX2 over UDP to the node you link): the node numbers you search for or connect to, your node number (the IAX caller identity is `NodeX-<node number>`) and your public IP address. NodeX does not ask for your callsign. Other nodes on the network can see these, as with any AllStarLink node. To find which port a node listens on, NodeX asks your device's DNS servers and, when it cannot use them, the public resolvers 1.1.1.1 (Cloudflare) and 8.8.8.8 (Google), which then see the number of the node being looked up.
- **Favorites in use**: while the app is on screen and you have favorites, NodeX fetches AllStarLink's public list of keyed nodes from `api.allstarlink.org` about once a minute. The request does not say which nodes are your favorites; the server sees your IP address.
- **Find a node**: the text you type in the search box is sent to `stats.allstarlink.org`.
- **Station display**: when your node number is set, NodeX queries `stats.allstarlink.org` for your node's public callsign and description (`node_frequency`) so the header, window title, and notifications show your station cleanly. Nothing is queried for unlisted/offline use beyond that public stats page.
- **Bubble chart links**: tapping "Bubble chart" opens that node's page on `stats.allstarlink.org` in your web browser. Nothing is sent unless you tap it.
- **Chromecast (optional)**: when you open **Cast** and choose a Chromecast on your local Wi-Fi/LAN, NodeX discovers devices via mDNS (`224.0.0.251:5353`), connects directly over your local network to port `8009`, and streams live node audio and link status to your Chromecast. Unless you configure a Custom Web Receiver App ID, NodeX uses Chromecast's built-in Default Media Receiver (`CC1AD845`) with a local LAN-only HTTP stream secured by a random per-session token; with a custom App ID, Chromecast loads Google's Cast Web Receiver framework and the static receiver page you configure (for example, `https://russell-kv4s.github.io/NodeX/cast/`). Private node hostnames and node passwords are never sent to the TV.
- **Your voice**: while you key the transmitter, microphone audio is sent to the node you chose, and through it possibly onto the air and to anyone linked to that node. Audio Replay plays saved clips through your device's speaker.

**APRS position (optional; Android only).** If you turn on **APRS position** in Settings, NodeX reads the phone's location and sends it, with your callsign, comment and passcode, to the APRS-IS server you choose (by default `rotate.aprs2.net`), at the interval you set, while your node is registered or linked, including with the screen off. The connection is not encrypted. Positions on APRS are public, are kept as history by sites such as aprs.fi, may be transmitted over radio, and cannot be withdrawn by NodeX or its developer. If you also turn on **Add linked node to comment**, each position publicly shows which AllStarLink node you are transmitting to (private nodes are never included). It is off by default, and NodeX asks you to agree before it reads your location for this.

**Not collected** (apart from the APRS option above): your location, contacts, photos, files, advertising ID, or anything about other apps. Bluetooth permissions are used only to find and read a push-to-talk button you choose, and the "neverForLocation" flag is set.

**GitHub updates (full sideload Android edition only)**
- Opening the phone app checks the project's latest stable GitHub release at most once per day while the process stays running; Settings also has a manual check. GitHub receives your public IP address and a generic NodeX updater user-agent, but no node password, node number or GitHub credentials.
- An APK downloads only when you choose Download and install. It is kept in the app's private cache and shared temporarily with Android's package installer after verification. Android asks you to approve installation. The Play edition does not use this updater or request installation permission.
- The repository and its releases are public. The app contains no GitHub token and reads release information anonymously.

## Diagnostic log

NodeX keeps a small rolling log file on your device (node numbers, IP addresses, connection events; never the password). It is not sent anywhere. If you choose **Settings → Troubleshooting → Send logs**, Android's share sheet opens and you decide where it goes.

## Permissions (Android)

| Permission | Why |
|---|---|
| Microphone | Your voice, only while you key the transmitter (if you deny it you can still listen) |
| Internet / network state / Wi-Fi state / Wi-Fi multicast | Linking to nodes, reconnecting when your network changes, and optional Chromecast mDNS discovery on local Wi-Fi |
| Notifications | The always-on notification shown while NodeX stays linked in the background |
| Foreground service, wake lock | Keep the link and audio alive with the screen off |
| Bluetooth (connect, scan) | Optional Bluetooth push-to-talk button or headset |
| Ignore battery optimisation (request only) | Optional, so Android does not stop a link you left running |
| Request package installs (full sideload edition only) | Open Android's installer for an update you choose; Android still requires your confirmation |

## Children

NodeX is for licensed and prospective amateur radio operators and is not directed at children.

## Your control

Delete the app to remove its data from your device. To stop your node being listed, stop NodeX (Exit) and, if you want it gone, delete the node from your AllStarLink account. NodeX holds no copy of your data elsewhere, so there is nothing for the developer to delete on your behalf.

## Changes and contact

Changes to this policy will be committed to this file in the project repository. Questions: open an issue at <https://github.com/Russell-KV4S/NodeX/issues>; for security problems use the private route in [SECURITY.md](../SECURITY.md).
