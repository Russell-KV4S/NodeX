# Installing NodeX on an iPhone or iPad by sideloading

> **There is no NodeX `.ipa` on the releases page yet.** A test build can be made with the manually started [iOS unsigned IPA](https://github.com/Russell-KV4S/NodeX/actions/workflows/ios-unsigned.yml) workflow; download the `NodeX-ios-unsigned` artifact from the run (a GitHub sign-in is needed, and artifacts expire after 30 days) and unzip it. It has not yet been run on an iPhone or iPad, so expect rough edges with audio, Bluetooth buttons and running in the background.

Sideloading means installing an app yourself, without the App Store. The tool you use signs NodeX with **your own** Apple Account. No Apple developer fee is needed.

## Limits with a free Apple Account

These are Apple's rules, so every tool has them.

| Limit | What it means |
|---|---|
| Apps expire after 7 days | NodeX stops opening until you refresh it |
| 3 sideloaded apps per device | SideStore and AltStore each use one of the three |
| 10 new App IDs in 7 days | Mostly matters if you sideload many different apps |

A paid Apple Developer account ($99/year) of your own raises the expiry to a year and removes the 3-app limit.

## Pick a tool

| Tool | Computer needed | Refreshing | Best for |
|---|---|---|---|
| **Sideloadly** | Windows or Mac, every time | From the computer (can be automatic) | The simplest first install |
| **AltStore Classic** | Windows or Mac running AltServer | From the phone while AltServer is on the same network | A computer that is usually on at home |
| **SideStore** (iOS 15 or later) | Only for the first install | On the phone, over Wi-Fi with a VPN turned on | Not wanting to depend on a computer |

Download these tools only from their own sites: [sideloadly.io](https://sideloadly.io/), [altstore.io](https://altstore.io/), [sidestore.io](https://sidestore.io/).

## Before you start

- An iPhone or iPad with a passcode, and a USB cable.
- An Apple Account. You will type its password into the sideloading tool. If you would rather not use your main account, make a second one.
- The file `NodeX.ipa` from the releases page.

## Option 1: Sideloadly

1. On Windows, install iTunes and iCloud **from Apple's website**. Remove the Microsoft Store versions first.
2. Install Sideloadly from [sideloadly.io](https://sideloadly.io/).
3. Plug in the iPhone, unlock it and tap **Trust**.
4. Open Sideloadly, drag in `NodeX.ipa`, choose your device, enter your Apple Account and press **Start**.
5. Do [the two steps on the iPhone](#finish-on-the-iphone).

To refresh, run the same steps again with the same Apple Account, or leave Sideloadly's auto-refresh on. Auto-refresh needs the computer to see the phone over USB or Wi-Fi.

## Option 2: AltStore Classic

Official guide: [faq.altstore.io](https://faq.altstore.io/altstore-classic/how-to-install-altstore-windows).

1. Install iTunes, then download AltServer and run its setup. iCloud is not required.
2. Run AltServer **as administrator** and allow it on private networks.
3. Plug in the iPhone, trust the computer, open iTunes and turn on **Wi-Fi sync** for the phone.
4. Click the AltServer icon in the system tray, choose **Install AltStore**, pick the phone and sign in.
5. Do [the two steps on the iPhone](#finish-on-the-iphone).
6. Save `NodeX.ipa` to the Files app on the phone. In AltStore, open **My Apps**, tap **+** and choose it.

To refresh, keep AltServer running on the same Wi-Fi, or tap **Refresh All** in My Apps.

## Option 3: SideStore

SideStore's setup changes often, so follow [docs.sidestore.io](https://docs.sidestore.io/docs/installation/prerequisites) for the current steps. In outline:

1. On the computer, install iTunes (on Windows) and **iloader**.
2. Plug in the iPhone, sign in to iloader and choose **Install SideStore (Stable)**.
3. Do [the two steps on the iPhone](#finish-on-the-iphone).
4. Set up the VPN that the SideStore guide names, and turn it on.
5. In SideStore, sign in with the same Apple Account, open **My Apps**, tap **+** and choose `NodeX.ipa`.

To refresh, turn the VPN on and tap the **7 DAYS** counter. An iOS update or reset can invalidate the pairing file; place a new one with iloader.

## Finish on the iPhone

1. **Trust your account:** Settings → General → **VPN & Device Management** → tap your Apple Account → **Trust**.
2. **Turn on Developer Mode** (iOS 16 or later): Settings → Privacy & Security → **Developer Mode**, then restart when asked.

The Developer Mode switch may not appear until you have tried to install an app.

## First run

- Allow **Microphone** (needed to transmit) and **Bluetooth** (for a push-to-talk button).
- Enter your AllStarLink node number and node password. See the [user guide](USER_GUIDE.md).
- Transmitting requires an amateur radio licence.

## Updating

Install the new `.ipa` with the **same tool and the same Apple Account**, without deleting the app first. Deleting it, or switching accounts, can lose your settings.

## Problems

| Message or symptom | What to do |
|---|---|
| NodeX will not open after a week | It expired. Refresh it. |
| "Maximum App ID limit has been reached" | Wait for the 7-day window to pass. |
| Cannot install a fourth app | Remove or deactivate another sideloaded app. |
| "Untrusted Developer" | Trust your account (see above). |
| The computer does not see the phone | Unlock it, tap **Trust**, try another cable, and reinstall Apple's iTunes. |

## Reporting what you find

Nobody has run NodeX on iOS yet, so reports are useful. Open an [issue](https://github.com/Russell-KV4S/NodeX/issues) with your device, iOS version, the tool you used and what happened. Leave out your node password.
