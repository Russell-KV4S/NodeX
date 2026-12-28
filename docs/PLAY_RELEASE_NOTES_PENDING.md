# Pending Google Play release notes

Changes that have shipped on GitHub but **not yet on Google Play**. When the next Play release is made, paste the
block below into Play Console's release notes, then move the entry under "Play releases" and empty "Pending".

**Last Play release:** 1.53 (code 56), production and closed Alpha (in review), 2026-12-13.
**Bundle to upload next** is the car-talk build 1.57 (code 62) from branch `play-car-talk`, resubmitting after code 59 was rejected (2026-12-27). Do not upload the 1.57 release's `NodeX-android-play.aab`: it still has the line Google rejected.

Rules:
- Play limit is **500 characters per language**; Re-count after every edit (`wc -m`).
- Each `<en-US>` tag goes on its own line or Play rejects the notes.
- Write for the **Play edition**: no Android Auto Talk / steering-wheel transmit (those are GitHub-only).
- Add a line here every time a release goes to GitHub while Play is held. If it no longer fits, merge or drop the smallest items.

## Pending

1.54-1.57, for the car-talk resubmission (code 62). The car-talk line only applies to that build.

```
<en-US>
New: talk from Android Auto with the Talk button or a steering-wheel button (off until you turn it on in Settings).
Audio Replay now saves muted nodes too.
Fixed: favorites in use are marked again.
Fixed: the Radio screen could stop showing who is talking after time in the background.
A switched-off Bluetooth PTT button is no longer logged every 40 seconds.
</en-US>
```

## Play releases

- 1.53 (code 56), 2026-12-13, **first production release** (submitted for review; 177 countries plus rest of world; restarted the closed Alpha review of the same build). Notes sent:

```
<en-US>
First public release of NodeX, a standalone AllStarLink node for your phone.
Link to repeaters, hubs and nets, listen, and talk (amateur radio licence required).
Push-to-talk on screen, headset or Bluetooth button. Favorites, node search and Android Auto listening.
Needs an AllStarLink node number and password.
</en-US>
```

- 1.53 (code 56), 2026-12-12, closed Alpha only (sent for review; restarted the 1.49 review; covers 1.50-1.53). Notes sent:

```
<en-US>
Headset and speaker-mic buttons now talk through that mic, even with the loudspeaker selected.
Speaker mics with a classic Bluetooth PTT button can be set up under Bluetooth push-to-talk button (pair the mic first).
Fixed: those settings were missing.
</en-US>
```

- 1.49 (code 52), 2026-12-11, closed Alpha only (sent for review). Notes sent: favorites change color when their node is in use; pick your own colors for favorites and each theme.

- 1.48 (code 51), 2026-12-09, closed Alpha only (sent for review; covers 1.35-1.48). Notes sent:

1.48 (code 51),  (2026-12-09; covers 1.35–1.48; 1.48 is desktop-only; 1.47 only fixes the sideload-only update prompt, not listed; 1.43 only rewords the Support NodeX card, not listed).

```
<en-US>
Transmit noise reduction (Off/Standard/Strong) and a TX Auto level button.
Cast status and live audio to Chromecast on Wi-Fi.
Callsign and description shown in header, notifications and Android Auto.
Linked nodes sort recent first (Sort: Recent/Fixed).
Fixed background-resume layout glitches.
Uses a plugged-in USB mic or headset as input.
Phone PTT button can be set by its key number.
Echo test in Settings: hear your own voice played back.
</en-US>
```

- 1.34 (code 37), 2026-11-22, closed Alpha only (sent for review; restarted the 1.33 review; Wi-Fi feature warning gone, nothing to ignore). Notes sent:

```
<en-US>
Kept the green RX indicator steady during brief speech pauses on hubs that do not send KEY, while clearing right away on UNKEY.
Marked Wi-Fi hardware as optional in the Android manifest to widen device compatibility.
</en-US>
```

- 1.33 (code 36), 2026-11-22, closed Alpha only (sent for review; restarted the 1.25 review; android.hardware.wifi warning ignored again; covers 1.26-1.33). Notes sent:

```
<en-US>
Added live RX/TX gain, auto-level, and Android speaker boost in the PTT panel and Settings.
Fixed IAX2 registration on cellular carrier NAT so calls and registration share one IP.
Replay local audio and combine clips into one shareable WAV.
Auto-connect to up to eight nodes; fixed Android startup auto-connect and audio stalls.
Follow the system theme or try four new themes; hide private hosts outside edit.
Fewer false receiving lights and reconnect/IPv6 fixes.
</en-US>
```

- 1.25 (code 27), 2026-11-20, closed Alpha only (sent for review with the switch to Google Group testers-nodex): private nodes and Private Nodes screen, bubble chart link, early-hangup message, fewer false receiving lights, no automatic mute, car radio option (covers 1.23-1.25).
- 1.22 (code 24), 2026-11-19: retry until you disconnect; IAX2 retried after an HTTPS fallback; Send logs newest-first.
