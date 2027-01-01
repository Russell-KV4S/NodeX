NodeX 1.60 can **show your linked node on APRS** (Android): turn on Settings → APRS position → **Add linked node to comment** and your comment gets `NodeX listening ASL-<node>` for the node you transmit to. It is off until you turn it on, positions on APRS are public, and private nodes are never shown. A change of node shows at the next position. Thanks to Danny Lloyd, KB4MDD, for the idea.

Automated builds and the Core and headless UI tests pass. **Not yet tried on a phone or seen on aprs.fi.** A sideloaded APK will not install over the Google Play version, or the other way round; uninstall one first.

**From 1.59**

NodeX 1.59 lets you **remove an extra node window** on the desktop. In Settings → Run another node, press **Remove** beside the node, then **Delete**. That deletes its node number, password, favourites, logs and recordings on this computer and, on Windows, its desktop shortcut. Close that node's window first. The main NodeX can't be removed. Thanks to Dave for asking.

Automated builds and the Core and headless UI tests pass. **Not yet tried in the running app.** Android is unchanged. A sideloaded APK will not install over the Google Play version, or the other way round; uninstall one first.

**From 1.58**

NodeX 1.58 adds an optional **APRS position beacon** on Android: your phone's position shows on aprs.fi, sent every 5 to 60 minutes while your node is registered or linked. It only sends, and it is **off until you turn it on** in Settings → APRS position. Positions on APRS are public. Thanks to Danny Lloyd, KB4MDD, for the idea. You can also **remove a private node** from its edit screen now.

Automated builds and the Core and headless UI tests pass. A position reached aprs.fi from a Pixel 9 Pro XL. **Not yet tried:** beaconing with the screen off and nothing linked, starting from Android Auto, or battery use. The desktop builds have no APRS. A sideloaded APK will not install over the Google Play version, or the other way round; uninstall one first.

**From 1.57**

NodeX 1.57 **marks your favorites in use again**. AllStarLink changed its Keyed Nodes page, so no favorite was lighting up.

Automated builds, 1005 Core tests and 85 headless UI tests pass, and the new feed was read live. **Not yet tried on a phone.** A sideloaded APK will not install over the Google Play version, or the other way round; uninstall one first.

**From 1.56**

NodeX 1.56 **quiets the activity log** when a Bluetooth push-to-talk button is switched off: one "could not connect" line instead of one every 40 seconds. NodeX still keeps trying to connect.

Automated builds, 1002 Core tests and 85 headless UI tests pass. **Not yet tried on a phone.** A sideloaded APK will not install over the Google Play version, or the other way round; uninstall one first.

**From 1.55**

NodeX 1.55 saves **muted nodes in Audio Replay**: Mute now only silences the speaker, so you can replay what you missed. Muted clips count toward the clip limit (change it in Settings).

Automated builds, 1001 Core tests and 85 headless UI tests pass. **Not yet confirmed on a phone.** A sideloaded APK will not install over the Google Play version, or the other way round; uninstall one first.

**From 1.54**

NodeX 1.54 fixes the **Radio screen appearing frozen after NodeX has been in the background for a while** (Android): you could hear someone talking, but their node did not move to the top or turn green.

Automated builds, 1000 Core tests and 85 headless UI tests pass. **Not yet confirmed on a phone.** A sideloaded APK will not install over the Google Play version, or the other way round; uninstall one first.

**From 1.53**

NodeX 1.53 shows the **Bluetooth button's dot in green** when the button is connected (it was cyan). The badge is now labelled **BT PTT**, since classic buttons use it too.

Automated builds, 1000 Core tests and 84 headless UI tests pass. **Not yet seen on a phone.**

**From 1.52**

NodeX 1.52 adds **classic Bluetooth push-to-talk buttons** (Android), such as the button on many Bluetooth speaker mics.

1. Pair the mic with the phone. Close other PTT apps: usually only one can hold the button.
2. **Settings → Bluetooth push-to-talk button → Scan for buttons**, pick the entry marked **classic**, then **Set up button**. Press and hold the button, then release. **Save.**
3. **Try it on a parrot node first (55553).** With the loudspeaker selected, a button over uses the mic's own microphone; wait for the beep. With Toggle PTT on, press once to start and again to stop.

Automated builds, 1000 Core tests and 84 headless UI tests pass. **Not yet tried with a speaker mic.** If setup says the button sent nothing, use **Send logs**. A sideloaded APK will not install over the Google Play version, or the other way round; uninstall one first.

**From 1.51**

NodeX 1.51 brings back the **Bluetooth push-to-talk button** settings (Android).

- **Settings → Bluetooth push-to-talk button** (Scan for buttons, Set up button) was missing, and a button set up earlier did not key. Both are fixed.
- Turn the button on, tap **Scan for buttons**, pick it, then **Set up button**. Only BLE buttons work this way; not every speaker mic's big button is one. **Try it on a parrot node first (55553).**

The Android app builds cleanly. **Not yet tried on a phone or with a button.** A sideloaded APK will not install over the Google Play version, or the other way round; uninstall one first.

**From 1.50**

NodeX 1.50 makes a **Bluetooth headset's button talk through the headset** (Android).

- With **Headset Play/Pause button is push-to-talk** turned on and the loudspeaker selected, NodeX used to record from the phone's own mic. It now switches to the headset for that over, then back to the loudspeaker. Talk after the beep.
- If the headset's audio drops while you are on air, NodeX stops transmitting.
- **Test it on a parrot node first (55553).** Some speaker mics treat the button as "hang up" while their mic is in use; check that the second press takes you off air.

Automated builds, 994 Core tests and 84 headless UI tests pass. **Not yet tried on a phone or with a headset.** A sideloaded APK will not install over the Google Play version, or the other way round; uninstall one first.

**From 1.49**

NodeX 1.49 shows **which of your favorites are in use**, and lets you **change the colors**.

- A favorite turns green, with a small dot, while its node is on AllStarLink's Keyed Nodes list or is linked to one that is. It stays marked for 3 minutes so gaps between overs don't make it flicker. NodeX checks about once a minute while it is on screen. Private nodes aren't covered, and a node that doesn't report to AllStarLink may not light up.
- **Settings → Appearance:** pick the favorite button color and the in-use color, and under **Customize this theme's colors** change each theme's background, cards, header, text, accent and soft buttons. Transmit, receive and warning colors stay as they are.

Automated builds, 990 Core tests and 84 headless UI tests pass. **Not yet tried on a phone or in a running desktop app.**

**From 1.48**

NodeX 1.48 makes the **desktop app remember its window**.

- On Windows, Linux and macOS, NodeX now reopens with the window where you left it, the same size, and maximized if it was. Each "Run another node" window remembers its own spot.
- If you unplug the monitor it was on, it opens centred on your main screen instead.

Automated builds, 984 Core tests and 78 headless UI tests pass. **Not yet tried on a Mac or Linux PC.** (Wayland on Linux usually ignores window positions, so there only the size comes back.)

**From 1.47**

NodeX 1.47 fixes the **update prompt** in Settings → App updates on phones.

- When you update while nodes are linked, the red **Disconnect & update** button was cut off ("Disconnect & upda"). The buttons are now one above the other, full width, so the whole label shows, with **Cancel** below it.

Automated builds, 984 Core tests and 78 headless UI tests pass. **Not yet looked at on a phone.**

**From 1.46**

NodeX 1.46 adds an **echo test**, so you can hear how you sound before you talk on a node.

- **Settings → Push-to-talk and audio → Start echo test.** Talk, then stop talking: about a second and a half later NodeX plays your voice back on this device.
- It uses your microphone gain, voice clean-up and noise reduction, including changes you haven't saved yet, so you can try a setting and compare.
- **It never transmits.** Nothing is sent to any node and nothing is saved. Pressing PTT stops the test straight away.
- It stops listening after 15 seconds if it hears nothing, and records at most 30 seconds.

Automated builds, 984 Core tests and 74 headless UI tests pass. **The echo test has not yet been tried on a phone or PC with a real microphone.**

**From 1.45**

NodeX 1.45 lets you **run two of your own nodes on one PC**, and on Android you can **set the phone PTT button by its key number**.

- **Windows, Linux and macOS: Run another node.** Settings → **Run another node** → **Add and open** creates a second profile (for example "Node 2") with its own node number, password, favourites, audio devices, logs and history, and opens it in its own window. On Windows it also puts a "NodeX - Node 2" shortcut on the desktop. Your existing NodeX is unchanged. Opening a profile that is already running brings its window to the front.
- **Android: phone PTT button by number.** Under **Phone button for push-to-talk**, if **Choose button** doesn't pick up your button, type its key number (apps such as Button Mapper show it, e.g. 58) and press **Use number**, then Save.
- **Android: button logging.** NodeX now records the buttons it receives in its log. If a button still doesn't work, press it a few times with NodeX on screen, then use **Send logs**. Keys that type letters or numbers are never logged.

Automated builds, 971 Core tests and 71 headless UI tests pass. **Not yet tried: two nodes registered at once with audio in both windows, or the key-number entry on a phone.**

**From 1.44**

NodeX 1.44 adds **USB microphone** support on Android and a **push-to-talk key** on desktop.

- **Android:** if a USB microphone or USB headset is plugged in, NodeX asks Android to record from it, and phone mode now prefers a USB headset over the earpiece. Speaker mode is the most reliable with a plain USB mic. A USB-C headset's call or play/pause button already worked as push-to-talk.
- **Windows, Linux and macOS:** Settings has a new **Key or USB button for push-to-talk** with **Choose key**. Press a key, foot pedal or USB button (anything that types a key). It works like the Space bar: hold to talk, or tap to start and stop with Toggle PTT. It works only while the NodeX window is in front, with no panel open and not while typing in a box. There is no background hotkey, on purpose.

Automated builds, 933 Core tests and 71 headless UI tests pass. **Neither feature has been tried with real hardware yet (USB mic, USB headset button, pedal), on a phone, or on air.**

**From 1.43**

NodeX 1.43 updates the wording on the **Support NodeX** card in Settings. Nothing else in the app changed.

Automated builds, 932 Core tests and 71 headless UI tests pass.

**From 1.42**

NodeX 1.42 adds a **TX Auto button** beside the transmit gain slider.

- **Auto** turns automatic microphone level on and off while you are linked, the same way the receive Auto button does. It is **on by default**, so you sound as before until you press it.
- The rumble filter, limiter and noise reduction are not changed by it. Settings has a matching **Auto-level my voice** checkbox.

About the earlier reports of silent Android Auto transmit: the likely cause was the **listening device** not playing audio. If nobody seems to hear you, check on a second listening device too.

Automated builds, 932 Core tests and 71 headless UI tests pass. **The new button has not yet been tried on a phone or on air.**

**From 1.41**

NodeX 1.41 is a **diagnostic release** for reports that keying from Android Auto still did not get audio through on 1.40. **The cause has not been established.**

- **In Android Auto, noise reduction is now off** unless you tick **Use Strong noise reduction in the car**. The microphone also records at 8 kHz again, as up to 1.37.
- **Every transmission is written to the log**: what the microphone delivered, what was sent, and whether Android was silencing the microphone.
- **Silent microphone warning:** if the microphone gives pure silence for 2.5 seconds while keyed, NodeX says so, and beeps in the car.

After a transmission nobody heard, use **Send logs**. The key and unkey beeps come from your phone and do not show that anything reached the node.

Automated builds, 930 Core tests and 70 headless UI tests pass. **Not yet tried on a phone, in a car or on air.**

**From 1.40**

NodeX 1.40 fixes a report that **keying from Android Auto did not get your voice through** after 1.38.

- **Strong noise reduction in the car is now optional and off by default.** 1.38 switched it on by itself, and it could bury a voice.
- **Noise reduction cuts less** in both Standard and Strong. Very quiet speech is still weaker with noise reduction on than off.
- **Support NodeX** is now at the top of Settings, with a coffee-cup button.

If your car transmissions are still silent, set **Settings → Audio → Noise reduction** to **Off** and use **Send logs**. Check how you sound with the **Sent (TX)** clip in Audio Replay.

Automated builds, 926 Core tests and 70 headless UI tests pass. **The car fix has not yet been confirmed on a phone, in a car or on air.**

**From 1.39**

NodeX 1.39 fixes **Stop casting on Chromecast**: NodeX now closes the Cast connection cleanly, so the TV reliably receives the stop request instead of sometimes leaving the NodeX screen running.

Automated builds, 916 Core tests, and 69 headless UI tests pass; verification on a physical Chromecast remains pending.

**From 1.38**

NodeX 1.38 adds **transmit noise reduction and car voice focus** (`Off` / `Standard` / `Strong` in **Settings → Audio**) to cut road, wind, and cabin noise while keeping your voice clear.

- **Standard (`device + adaptive noise gate`):** Captures at 16 kHz on Android (downsampled to 8 kHz) with Android's native `NoiseSuppressor` and `AcousticEchoCanceler`, a 300–3,100 Hz voice bandpass, an adaptive noise-floor downward expander, and voice-aware AGC so cabin roar is not amplified between words.
- **Strong (`car / noisy cabin — voice focus`):** Runs a pure-.NET 8 kHz impulse/transient noise blanker and 256-point STFT spectral voice isolator (`350–2,900 Hz` bandpass, voice-probability-gated expander and AGC) while bypassing Android's native suppressor so the two never stack.
- **Automatic car mode:** Automatically steps `Standard` up to `Strong` while connected to Android Auto (unless you explicitly set Noise reduction to `Off`).

Automated builds, 916 Core tests, and 69 headless UI tests pass; real-drive on-air Android Auto audio verification remains pending.

**From 1.37**

NodeX 1.37 fixes **Android background-resume UI layout & missing-text glitches** (where returning to the app after being in the background could leave the station badge stretched, status pills clipped, or link titles / Bubble chart links missing until switching tabs) and centers the phone **Transmit here** button label.

- **Clean background-resume refresh:** Re-applies responsive layout and refreshes the visual tree on foreground resume, window focus restoration, and configuration changes, and defers dynamic link-card reordering while backgrounded until you return to the app.
- **Link card layout & button alignment:** Uses constrained grids for link card titles so ellipsis trimming and `PRIVATE` badges lay out reliably, replaces collection `Move` with remove/insert to avoid stale row containers, and vertically centers `Transmit here` and `Connect to a node…` button labels on phones.

Automated builds, 900 Core tests, and 69 headless UI tests pass (with Skia screenshot checks); physical Android phone background-resume verification remains pending.

**From 1.36**

NodeX 1.36 adds **Chromecast screen & sound** across Android and Desktop plus **automatic local-station callsign/description display** across the header, window title, Settings, notifications, and Android Auto.

- **Chromecast screen & sound (Android + Desktop):** Tap the new Cast button in the top header to discover Chromecast TVs and Cast speakers on your Wi-Fi (or enter a Chromecast IPv4 address directly).
  - **Works out of the box (no setup or fee):** Leave **Cast App ID** blank in **Settings → Chromecast** to stream live mixed 8 kHz node audio over your local network via Chromecast's built-in Default Media Receiver alongside a Now Playing card showing your station info, linked nodes, and NodeX icon.
  - **Optional 10-foot TV dashboard:** Add your Google Cast SDK Custom Receiver App ID pointing to the bundled receiver in `docs/cast/` (see `docs/cast/README.md`) to display a full-screen TV console with your station badge, ASL registration state, live SPK/MIC meters, and dynamically sorted link cards with green RX / red TX highlights and low-latency audio.
  - **Controls & privacy:** Adjust TV volume, mute the TV, or mute your phone/PC speaker while keeping push-to-talk mic capture and Audio Replay working. All discovery and streaming stays on your local Wi-Fi, and passwords or private hostnames are never sent.
- **Automatic station display:** Resolves your configured node's public callsign and description from AllStarLink (falling back cleanly to `Node <number>` offline or when unlisted) so the main header, desktop title, Settings summary, ID reminder, Android foreground notification, and Android Auto Now Playing show `Station: CALLSIGN · NODE · DESCRIPTION` (with a full-width header badge on portrait phones and large text).

Automated builds, 900 Core tests, and 66 headless UI tests pass; physical Android phone, Android Auto/DHU, and Chromecast hardware verification remain pending.

**From 1.35**

- **Dynamic recent-activity link ordering (`Sort: Recent`):** Linked-node cards automatically move the most recently active node (unmuted remote RX or your own PTT transmission) to the top, with older active nodes below and `Not heard yet` nodes at the bottom in connect order. Muted nodes still show RX activity without jumping, and inline favorite renaming pauses reordering until closed.
- **Quick `Sort: Recent` / `Sort: Fixed` toggle:** Added a compact toggle button in both the phone Radio **LINKS** header and desktop **Linked nodes** header so you can switch between recent activity order and fixed connect order at any time (saved across restarts).
- **Android Auto support:** Android Auto's **Active Links** tab and steering-wheel Next/Previous stepping follow the same shared recent-activity order and sync with the phone's `Sort: Recent` / `Sort: Fixed` setting (throttled to prevent screen flicker), while **Now Playing** stays locked to your selected node so Talk/Mute/Disconnect buttons stay safe.

**From 1.34**

- **Smoother RX indicator across speech pauses:** Raised `RxActivity.VoiceHold` from `500 ms` to `2000 ms` so hubs that omit `KEY` (`43136`, `60108`, `53431`) keep the green RX indicator lit during brief pauses or soft speech, while still clearing immediately on `UNKEY` when the over ends (preserving the `-40 dBFS` noise gate).
- **Wider Android device compatibility:** Declared `<uses-feature android:name="android.hardware.wifi" android:required="false" />` in `AndroidManifest.xml` so Android devices without Wi-Fi hardware can install NodeX (Google Play pre-review Wi-Fi feature warning confirmed cleared in 1.34).

**From 1.33**

- **Tighter PTT panel height:** Removed excess built-in vertical slider margins (`SliderPreContentMargin` / `SliderPostContentMargin`) on the **RX** and **TX** controls and made the **Auto** toggle slimmer without shrinking the `20×20` touch thumb.

**From 1.32**

- **Live RX & TX gain inside the PTT panel:** Shortened `PUSH TO TALK` / `Speaker` and moved the **RX** (`0.5×–4.0×` + **Auto** toggle) and **TX** (`0.5×–4.0×` microphone gain) sliders together directly inside the pinned PTT panel between `MIC`/`SPK` and `PTT`/`Speaker`, saving vertical scroll room for linked node cards (and collapsing onto one row in landscape).
- **Live TX mic gain updates:** Moving the **TX** slider applies immediately during active calls via `NodeAudioEngine.MicGain` / `NodeRuntime.SetLiveMicGain` without restarting capture and saves automatically alongside **RX** gain and **Auto**.

**From 1.31**

- **Receive gain (RX) & soft limiter:** Adjust receive gain from `0.5×` to `4.0×` right in the PTT panel or **Settings → Audio & PTT**. Changes apply immediately to all active links and **Audio Replay** playback with soft limiting, while saved Audio Replay WAV files remain clean at unity gain.
- **RX Auto-Level (optional):** Turn on **Auto** on the main screen (or **Auto-level incoming voices** in Settings) for gated AGC that lifts quiet stations and tames loud hubs without amplifying background hiss or squelch.
- **Android extra speaker boost (optional):** Enable **Extra speaker boost (Android LoudnessEnhancer)** in **Settings → Audio & PTT** (`+600` to `+1200 mB`) on supported Android devices.

**From 1.30**

- **IAX2 registration fix:** Fixed the Step 1 handshake with `register.allstarlink.org` (removed a premature `ACK` after `REGAUTH` and fixed sequence numbering), so IAX2 registration succeeds directly from the shared UDP call socket instead of timing out and falling back to HTTPS. Confirmed working live on AT&T cellular in v1.30 (`Registered (IAX2)`, `verdict=Consistent`, working live links).
- **Clearer diagnostics:** Reports numeric IAX2 rejection codes (such as `code 29`) and which step/server timed out.
- **Audio Replay:** Hardened saving the local replay index on Windows against brief file-lock interruptions.

**From 1.29**

- **Android playback:** NodeX now rebuilds stalled audio tracks and releases idle tracks so playback can recover without toggling Phone/Speaker.
- **Startup auto-connect on Android:** Fixed a background-thread error that could stop startup links from connecting.
- **Audio Replay:** Select several clips, optionally enter a title, and combine them in chronological order into one WAV. Your original clips are preserved.
- **Private nodes:** Saved hostnames stay out of the main screen, startup settings, and Android Auto browse. Edit the private node to see or change its host.
- **GitHub Android updates:** If links are active, choose **Disconnect & update** or **Cancel** in Settings. Leave Android Auto before installing an update.

Automated tests cover the changes. Physical phone retesting remains pending.

**From 1.28**

- **Audio Replay** saves received and transmitted clips on your device by default. Open the new replay button to hear the last received clip, browse, delete, or share clips. Replay plays through your local speaker and stops when you key PTT. You can turn clip saving off or change the clip limit in Settings.
- **Startup auto-connect** links to up to eight public or private nodes after the first successful registration each launch. Use the lightning bolt beside the favourite star to choose startup nodes. Your previous default node carries over.
- **Appearance** follows your system's light or dark mode by default. New choices include AMOLED black, Nord, Terminal green, and Sepia. Existing explicit theme selections are preserved.
- **Header controls** now use compact icon buttons for Exit and Audio Replay. The replay button indicates unheard clips.

The 1.28 changes passed automated tests. Physical phone and car checks remain pending.

**From 1.27**
- The MIC and SPK level meters now sit in the PTT and Speaker frame. GitHub Releases include the signed Play App Bundle and sideload APK.

**From 1.26**
- **Fewer false RX lights:** hubs that never announce their transmissions (53431, 60108, 43136 on a busy day) were lit by inaudible background noise. A node now has to be clearly louder than that noise to count as talking.
- **Transmit safety:** a node whose lookup or dial fails no longer quietly becomes your transmit node; unplugging Android Auto releases car push-to-talk and ends car mode; the key signal always goes out before any of your voice; a learned phone button can no longer have its release swallowed; Windows Spacebar push-to-talk lets go when you Alt+Tab away; a key that fails to send is no longer shown as "on air".
- **Connecting and reconnecting:** double-tapping Connect (or phone and car together) makes one call; Disconnect always removes the node; a network change no longer tears down a link that was set up during it; a node that rejects a reconnect is not retried forever; turning auto-reconnect off stops retries already running; a node that cannot be found yet is kept and retried until you disconnect it.
- **Android:** IPv6-only mobile data is no longer treated as offline; a crash when the audio route changes is fixed; the background service survives Android restarting it; Bluetooth call audio starts only when a headset is connected; tapping an active private node in the car works; a spoken favourite name dials that exact favourite; the car radio timer only runs when the option can apply.
- **Settings and privacy:** Save no longer switches IAX2 registration back on; a failed save restores the old password; the log hides JSON passwords and bearer tokens; registry error text never shows your password; the privacy notice now lists IAX2 registration and the STUN address checks.
- **Audio:** a very short blip (under 60 ms) no longer leaves that node's next transmission silent for up to half a minute.

**From 1.25**
- **Hear nodes over the car radio (new option, off by default):** Settings → "Android Auto: hear nodes over the car radio". When the car is playing its own radio, satellite or another app, a node is played the way navigation prompts are: the car turns the radio down while someone talks and back up about 1.5 s after they stop. Muted nodes stay silent. When NodeX itself is playing in the car, nothing changes.
- **Nothing is muted unless you press Mute:** car or Bluetooth Pause/Stop, navigation prompts, calls and other apps no longer mute your nodes, and Play no longer unmutes them. (Android Auto and some stereos send Pause on their own, which used to leave everything muted.) Node audio now keeps playing during a phone call in the car.
- **Fewer false "receiving" lights:** silent audio from an idle hub no longer lights it green, and NodeX remembers which hubs announce their transmissions across reconnects.
- **Private link cards** show the node number and name without the host name.

**From 1.24**
- **Bubble chart:** each public node now has a "Bubble chart ↗" link on its linked-node card, in Find a node results, and in a favourite's right-click / long-press menu. It opens the node's network map on stats.allstarlink.org in your browser. Private nodes don't have one, because they aren't on the stats site.

**From 1.23: private nodes**
- **Private nodes:** type `1999@host` or `1999@host:4570` in the Connect box, or paste a line from rpt.conf `[nodes]` (`radio@host:port/1999`). Save it and it appears with your favourites, marked PRIVATE. NodeX dials that address directly, looks the host name up fresh on every dial (so dynamic DNS works), and never asks allstarlink.org about it. It always logs in as `radio` with no password, which is how app_rpt links work.
- **Private Nodes screen:** add, edit, remove and test (IAX POKE) private nodes. A help card shows the exact `[nodes]` line the server's owner needs to add if their server doesn't load the public node list, with a copy button.
- **Share links:** `nodex://add?node=1999&host=...` links open NodeX on Android and Windows and ask before saving. They never connect on their own. On Windows, clicking a link while NodeX is open hands it to the running copy.
- **Android Auto:** private nodes show in the car's favourites, can be found by voice, and "play NodeX" resumes the last one you used.
- If a private server accepts the call and then hangs up straight away, NodeX now tells you the server probably doesn't know your node and points to the rpt.conf fix.

Includes all 1.22 changes (retry until you disconnect).

Downloads:
- **Android:** `NodeX-android.apk` is the full sideload edition, including optional Android Auto Talk and steering-wheel PTT.
- **Google Play:** `NodeX-android-play.aab` is the signed Play Console upload bundle. Use the APK above for direct installation.
- **Windows:** extract the x64 or ARM64 ZIP and run `NodeX.UI.Desktop.exe`.
- **Linux:** extract the x64 or ARM64 tarball and run `./NodeX.UI.Desktop`. Install the distribution's PortAudio/JACK, font, X11 and secret-service dependencies as needed.
- **macOS:** extract the Apple Silicon or Intel ZIP and move `NodeX.app` to Applications. Ad-hoc signed, not notarized; macOS may need approval in Privacy & Security.
- **iOS:** excluded from this release pipeline.

**Switching from Google Play:** Play and sideload signatures differ. Export your settings before uninstalling the Play build; you may need to re-enter the node password.

**Not yet verified:** in 1.39, the clean Stop casting close on a physical Chromecast; in 1.38, transmit noise reduction (`Standard`/`Strong`) and car auto-upgrade on a physical phone / Android Auto; in 1.36, Chromecast mDNS discovery (`WifiManager.MulticastLock` on Android and desktop LAN), `CC1AD845` Default Media Receiver WAV playback + TV volume/local-mute controls, Custom Web Receiver App ID registration/TV dashboard on physical Chromecast hardware, and automatic local-station display on a physical phone or Android Auto/DHU; in 1.35, dynamic recent-activity link ordering on a physical phone and live Active Links reload in Android Auto/DHU; in 1.34, the 2000 ms RX voice hold / immediate UNKEY clear on a phone; in 1.33, 1.32, and 1.31, the compact PTT/Speaker layout, tighter live RX/TX gain sliders inside the PTT panel, RX Auto-Level, Audio Replay playback gain, and Android `LoudnessEnhancer` speaker boost have not yet been verified on a physical phone. Earlier items also pending real-device/car verification: car-unplug PTT release, IPv6 network check, background-service restart, Windows Spacebar release on Alt+Tab, hub noise threshold and jitter-buffer fix on a phone, car radio mixing and mute behaviour in a car, bubble chart links tapped on a phone, private-node host-hiding UI checks and `nodex://add?...` share links on Android/Windows, IPv6 dialing (accepted only), macOS/Linux share-link registration, Android 1.29 playback stall recovery, clip combining, and GitHub update disconnect prompt on a phone.
