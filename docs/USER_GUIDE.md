# NodeX user guide

How to set up and use NodeX.

The pictures show version 1.49 in the dark theme with made-up node details. They come from the desktop build, so a few phone-only options are described in words but not pictured.

- [Before you start](#before-you-start)
- [First-time setup](#first-time-setup)
- [The main screen](#the-main-screen)
- [Connecting to nodes](#connecting-to-nodes)
- [Talking](#talking)
- [Keypad commands](#keypad-commands)
- [Private nodes](#private-nodes)
- [Settings reference](#settings-reference)
- [Android Auto](#android-auto)
- [Chromecast](#chromecast)
- [Audio replay](#audio-replay)
- [Troubleshooting](#troubleshooting)

## Before you start

You need:

- An amateur radio licence, if you want to transmit.
- An AllStarLink account with a **node number** and **node password** from [allstarlink.org](https://www.allstarlink.org/). The node password is the one set for the node, not your website login.

## First-time setup

NodeX opens **Settings** by itself the first time. Later, open it with the **⚙ Settings** button at the bottom.

<img src="guide/settings-your-node.png" width="360" alt="The Your node settings: node number, node password and register at startup">

1. Enter your **Node number**.
2. Enter your **Node password**. Tick **Show** to check your typing.
3. Leave **Register with AllStarLink when the app starts** ticked.
4. Press **Test registration** at the bottom to check the number and password.
5. Press **Save**.

**Nothing in Settings is kept until you press Save.**

## The main screen

On a phone, the bar at the bottom switches between **Radio**, **Nodes**, **Keypad**, **Log** and **Settings**.

<img src="guide/radio.png" width="360" alt="The Radio tab with one linked node and the push-to-talk button">

On a computer or wide screen everything is on one page, and the bottom buttons scroll to each part.

<img src="guide/desktop.png" width="720" alt="The desktop layout with push-to-talk on the left and linked nodes on the right">

At the top:

| Item | Meaning |
|---|---|
| **Station** | Your node, with its callsign when AllStarLink lists one |
| Registration dot | Green when registered with AllStarLink, amber when not |
| **BT PTT** | State of a Bluetooth push-to-talk button; its dot is green when the button is connected |
| Power button | Exit NodeX. On Android, the Back button only sends NodeX to the background |
| Replay button | [Audio replay](#audio-replay) |
| Cast button | [Chromecast](#chromecast) |

## Connecting to nodes

<img src="guide/nodes.png" width="360" alt="The Nodes tab with the connect box, favorites and a linked node">

- **By number:** type it in the box and press **Connect**.
- **Search:** press **Find a node…** and search by number, callsign, city or name. **Use** connects right away.
- **Favorites:** press **☆** to save the number in the box. Tap a favorite to connect. Right-click it, or press and hold, for more choices. **✎** renames it. A dot marks a favorite that is in use.
- **Auto-connect:** the **lightning bolt** connects that node each time NodeX starts.

You can link up to **8 nodes** at once and hear them all. You talk to **only one**: the node marked **Transmit**. Press **Transmit here** on another node to move your microphone there. Each linked node also has **Mute** and **Disconnect**.

**Sort: Recent** moves the latest talker to the top. Press it for **Sort: Fixed**, which keeps the order you connected in.

## Talking

Hold **PUSH TO TALK**, speak, then let go.

- To tap once to start and again to stop, tick **Toggle PTT** in Settings. The desktop screen also has a **Mode** button under the talk button.
- On a computer, the **Space bar** works as push-to-talk.
- **RX** sets how loud you hear others and **TX** sets your microphone level. **Auto** beside each one levels it for you.
- Transmit stops by itself after the **time-out** (180 seconds unless you change it).

To check how you sound without going on air, use **Echo test** in Settings.

## Keypad commands

<img src="guide/keypad.png" width="360" alt="The DTMF keypad and function shortcuts">

Tones go to the node you transmit to. **\*3 Link** and **\*1 Unlink** use the number in the Connect box and ask your transmit node to link to it or drop it. **\*70 Status** asks for the node's status. Which commands work depends on how that node is set up.

## Private nodes

Use this for a node that you reach directly by address, such as a club hub or a node on your home network.

<img src="guide/private-node.png" width="360" alt="The form for adding or editing a private node">

1. On the **Nodes** tab, press **+ Add private**.
2. Enter the **Node number**, **Host** (name or IP address) and **IAX port** (usually 4569). A name is optional.
3. Press **Save** or **Save & Connect**.

You can also type `1999@host:4569` straight into the Connect box.

To delete a private node, open the private node list and press **Remove**, or press **✎** beside it and then **Remove**.

If the other server hangs up at once, its owner may need to add your node to `[nodes]` in `rpt.conf`. Press **Show help** on the private node screen to get the exact line to send them. NodeX logs in as IAX user `radio` with no secret. Servers that require their own username and password are not supported.

## Settings reference

### Appearance

<img src="guide/settings-appearance.png" width="360" alt="Theme, text size and favorite colors">

Choose a theme, text size (100% to 150%), your own theme colors and favorite button colors. Changes apply when you save.

### Connecting

<img src="guide/settings-connecting.png" width="360" alt="Auto-connect, reconnect, favorites and private nodes">

| Setting | What it does | Default |
|---|---|---|
| Auto-connect on startup | Nodes to link when NodeX opens, up to 8, separated by commas | Empty |
| Reconnect automatically | Dials again if a link drops or the network changes | On |
| Favorite nodes | The same list as your stars | Empty |
| Private nodes | Opens the private node list | |

On Windows and other desktops, **Run another node** opens a second window with its own node number, password, favorites and audio devices. To get rid of one you no longer want, close its window, press **Remove** beside it, then **Delete**. That deletes its settings, logs and recordings on this computer and, on Windows, its desktop shortcut. The main NodeX can't be removed.

### Push-to-talk and audio

<img src="guide/settings-ptt-audio.png" width="360" alt="Push-to-talk and audio settings">

| Setting | What it does | Default |
|---|---|---|
| Toggle PTT | Tap to talk, tap again to stop | Off (hold to talk) |
| Use the loudspeaker by default | Android: loudspeaker instead of earpiece | Off |
| Clean up my voice | Rumble filter, automatic level and limiter | On |
| Auto-level my voice | Same as the TX **Auto** button | On |
| Noise reduction | **Off**, **Standard**, or **Strong** for noisy places | Standard |
| Transmit time-out | 10 to 600 seconds | 180 |
| Microphone gain / Receive gain | Same as the TX and RX sliders | 1.0× |
| Auto-level incoming voices | Boosts quiet stations and tames loud ones | Off |

#### Push-to-talk buttons

The options you see depend on your device. Save after choosing.

- **Bluetooth button:** turn it on, press **Scan for buttons**, pick it, then **Set up button** and follow the prompts. BLE buttons work, and on Android so do classic Bluetooth speaker mics that send a serial message: pair the mic with the phone first and pick the entry marked **classic**. On such a mic the button talks through the mic itself, even with the loudspeaker selected; wait for the beep.
- **Phone volume or headset button (Android):** press **Choose button**, then press the button. It works while NodeX is on screen.
- **Headset Play/Pause (Android):** tick **Headset Play/Pause button is push-to-talk**. It is always tap to talk, it works with the screen off, and it talks through the headset's microphone even with the loudspeaker selected.
- **Keyboard key, foot pedal or USB button (desktop):** press **Choose key**, then press it. It works while the NodeX window is in front.

Desktop also has **Microphone** and **Speaker** choices. They apply the next time you connect. A headset avoids echo.

### Station ID reminder

<img src="guide/settings-id-reminder.png" width="360" alt="Station ID reminder settings">

Shows a reminder 1 to 60 minutes after you start transmitting (10 by default). It never sends an ID for you.

### APRS position

Android only. Posts your phone's position so it shows on [aprs.fi](https://aprs.fi). NodeX only sends; it is not an APRS client. Thanks to Danny Lloyd, KB4MDD, for the idea.

1. Turn on **Send my position to APRS**.
2. Enter your callsign with SSID (for example `N0CALL-7`) and your APRS-IS passcode.
3. Choose 5 to 60 minutes between positions, a map symbol and, if you like, a comment.
   - **Add linked node to comment** (off by default) adds `NodeX listening ASL-<node>` for the node you transmit to, for example `Mobile NodeX listening ASL-53431`. Your comment is shortened if needed (43 characters in all). With no connected node it sends just your comment, or `NodeX` if that is blank; private nodes are not shown. A change of node shows at the next position.
4. Press **Save**, read the location notice, tap **Agree** and allow location.

NodeX sends only while your node is registered or linked. The line under the settings shows the last result (reopen Settings to refresh it). If it says there is no current location, check that the phone's location is on and open NodeX. With nothing linked, a sleeping phone may send later than the interval. Positions on APRS are public. The passcode is not included in exported settings.

### Audio replay and history

<img src="guide/settings-replay.png" width="360" alt="Audio history settings">

Turn saving on or off and keep the last 25, 50, 100 or 200 clips.

### Move settings to another device

<img src="guide/settings-move.png" width="360" alt="Export and import buttons">

1. On the old device, enter a **Passphrase** if you want the node password included.
2. Press **Export to file…** or **Copy to clipboard** and get it to the new device.
3. On the new device, enter the same passphrase, press **Import from file…** or **Paste from clipboard**, then **Save**.

### Permissions and advanced

- **Permissions and privacy:** explains each permission. **Review permissions** is there on devices that need it. If you deny the microphone, you can still listen.
- **Advanced:** registration server and the IAX2 port reported to AllStarLink. Leave these alone unless you know you need to change them.

On Android, allow notifications and consider the battery exemption so links stay up with the screen off.

## Android Auto

NodeX appears in the car as a media app with your active links and favorites. Not showing up, or something not working there? See [NodeX and Android Auto](ANDROID_AUTO.md).

- In the car, you can listen, switch between nodes, mute and disconnect.
- **Android Auto: hear nodes over the car radio** lets node audio cut in over the radio or another app.

## Chromecast

1. Put your device and the Chromecast on the same network.
2. Press the **Cast** button at the top, then **Cast** beside your device. If it is not listed, press **Scan** or enter its IP address.

<img src="guide/settings-chromecast.png" width="360" alt="Chromecast settings">

Casting works with **Cast App ID** left blank. The full TV dashboard needs your own App ID: see the [TV receiver guide](cast/README.md).

## Audio replay

Press the replay button at the top to hear what you received or sent. **Select** lets you combine clips into one file, and **↗** shares a clip (on desktop, it opens the file's folder). Audio from muted nodes is saved too, so you can replay what you missed. Clips stay on your device, and replaying never transmits.

## Troubleshooting

| Problem | What to try |
|---|---|
| Registration dot stays amber | Check the node number and password, then press **Test registration** |
| A hub refuses the link right after you start or change network | Wait a few minutes; it needs to learn your new address. NodeX keeps retrying |
| **LISTEN ONLY** or **MIC OFF** | Allow the microphone, using the **Allow microphone** button if shown |
| **CHOOSE TX NODE** | Press **Transmit here** on one of your links |
| Others cannot hear you well | Run the **Echo test**, then adjust microphone gain or noise reduction |
| Echo on a computer | Use a headset |
| A private server hangs up at once | See [Private nodes](#private-nodes) |

NodeX connects out to other nodes only; nodes cannot connect in to it. It uses IPv4.

**To report a problem:** tick **Detailed logging** under Troubleshooting and press **Save**, make the problem happen again, then press **Send logs…** (or copy the event log from the **Log** tab). Logs include your node number, callsign and IP addresses, never your password. Turn detailed logging off afterwards.

<img src="guide/settings-troubleshooting.png" width="360" alt="Troubleshooting settings">

Report issues at [github.com/Russell-KV4S/NodeX/issues](https://github.com/Russell-KV4S/NodeX/issues).
