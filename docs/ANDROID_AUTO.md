# NodeX and Android Auto

NodeX shows up in the car as a **media app** with your active links and favorites. Set it up on the phone first: enter your node number and password, check that you can connect to a node and hear it, and add the nodes you want as favorites.

## What works in the car

| | Google Play edition | Full edition (GitHub APK) |
|---|---|---|
| Listen, switch nodes, mute, disconnect | yes | yes |
| **Transmit here** and transmit status on the car screen | no (choose the transmit node on the phone) | yes |
| Talk button and steering-wheel talk | no | yes, off until you turn it on |

To see which you have, look at the version shown in NodeX Settings: it ends in **Google Play** or **Full · GitHub**.

## Buttons in the car

The pictures come from Google's Android Auto simulator. Your car's layout may differ.

Open NodeX from the car's app launcher. **Active Links** shows what you are connected to: the red microphone marks the node you talk to. **Favourites** connects to a saved node.

<img src="guide/car-links.png" width="360" alt="Active Links with one transmit node, one listen-only node and Disconnect all nodes"> <img src="guide/car-favorites.png" width="360" alt="The Favourites list">

Pick a link or a favorite to see its player screen. On the node you talk to, the microphone button is **Talk**:

<img src="guide/car-talk.png" width="480" alt="Player screen with Pause, Back, Next, Talk (microphone), Mute (crossed-out speaker) and Disconnect (handset)">

On a listen-only node, an antenna button (**Transmit here**) takes its place:

<img src="guide/car-transmit-here.png" width="480" alt="Player screen with the antenna button for Transmit here">

The buttons show as icons, without names:

| Button | What it does |
|---|---|
| **Talk** | Starts transmitting to the node on screen. Full edition only, with car Talk turned on |
| **Stop talking** | Stops transmitting |
| **Transmit here** | Shown instead of Talk on a listen-only node. Makes it the node you talk to |
| **Mute** / **Unmute** | Silences or restores that node |
| **Disconnect** | Drops that node |
| Play / Pause | Unmutes or mutes the linked nodes; they stay connected |
| Next / Back | Skips through your favorites, unless you gave one of them to Talk |

Where the buttons sit depends on the car's screen, and some may be behind a **⋮** button. On a wide screen split between maps and media, the small media card may not show Talk at all: open NodeX full screen.

## Setting the transmit node

You can link several nodes and hear them all, but you talk to only one: the **transmit node**. **Talk** appears only on that node.

**In the car** (full edition with car Talk turned on):

1. In **Active Links**, tap the node you want to talk to.
2. Tap the antenna button (**Transmit here**).

The antenna changes to the **Talk** microphone, and Active Links marks that node with the red microphone. Stop talking before you switch.

**On the phone:** connect to the node, then press **Transmit here** on its card on the **Radio** tab. The card shows **TRANSMIT**.

## How to push to talk

**In the car** (full edition only). Set it up once on the phone, while parked:

1. In NodeX **Settings**, turn on Talk from the car. Choose a steering-wheel button too if you want one.
2. Connect to a node and check it is the transmit node.

Then, in the car:

1. Tap **Talk** (the microphone) once. The button changes to **Stop talking**.
2. Speak into the phone's microphone.
3. Tap **Stop talking**.

It is tap on, tap off; you do not hold it. Any other media button also stops the transmission, and it stops by itself after 2 minutes.

**On the phone**, hold **PUSH TO TALK**, speak, then let go. With **Toggle PTT** ticked in Settings, tap to start and tap again to stop.

<img src="guide/radio.png" width="360" alt="The Radio tab with one linked node and the push-to-talk button">

More pictures of the phone screens are in the [user guide](USER_GUIDE.md).

## NodeX is not in the car

Work down this list.

1. **Installed from the APK (not the Play Store)?** Android Auto hides it until you allow it:
   1. Open **Android Auto** settings on the phone.
   2. Tap **Version** about 10 times and allow developer settings.
   3. Tap **⋮** → **Developer settings** and tick **Unknown sources**.

   A large Android Auto update can turn this off again.
2. In Android Auto settings, open **Customize launcher** and tick **NodeX**.
3. Unplug the phone and plug it in again (for wireless, turn the car off and on).
4. Update **Android Auto** and **NodeX**, then restart the phone.

## The Talk button is missing

- The Google Play edition is listen-only in the car. Talk needs the [full edition](INSTALL_ANDROID.md). Uninstall the Play version first; export your settings before you do.
- In the full edition, turn it on in NodeX **Settings** on the phone. It is off by default. Choose a steering-wheel button there if you want one.

## Talk keys up but nobody hears you

1. Open NodeX on the phone and allow **Microphone**.
2. Check which node is marked as the transmit node. Talk keys only that one.
3. Try a parrot node first (55553) so you can hear yourself.
4. In Settings, leave car noise reduction off.
5. If it is still silent, send the log (below).

## No sound, or the radio does not quiet down

- Check the node is not muted, and turn the car's **media** volume up while someone is talking.
- To hear nodes over the car radio or another app, turn on **Android Auto: hear nodes over the car radio** in Settings. Cars differ: some play it from one speaker or at a fixed volume.

## It stops when the screen is off

Allow NodeX notifications, and accept the battery exemption (or set NodeX's battery use to **Unrestricted** in the phone's app settings).

## Asking for help

Reproduce the problem, then use **Send logs** in NodeX right away. Say:

- your phone and Android version,
- your car, and whether Android Auto is wired or wireless,
- the NodeX version and edition shown in Settings,
- what you tapped, what you expected and what happened.

Do not send your node password.
