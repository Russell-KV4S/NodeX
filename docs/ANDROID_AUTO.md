# NodeX and Android Auto

NodeX shows up in the car as a **media app** with your active links and favorites. Set it up on the phone first: enter your node number and password, check that you can connect to a node and hear it, and add the nodes you want as favorites.

## What works in the car

| | Google Play edition | Full edition (GitHub APK) |
|---|---|---|
| Listen, switch nodes, mute, disconnect | yes | yes |
| Talk button and steering-wheel talk | no | yes, off until you turn it on |

To see which you have, look at the version shown in NodeX Settings: it ends in **Google Play** or **Full · GitHub**.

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
