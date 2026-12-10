# Switchboard

**Unofficial.** Not made by, affiliated with, or supported by Keychron, Logitech, SteelSeries or Apple.

Switchboard is a small Windows tray app that ties a keyboard, a mouse, a headset and Windows audio together into named **modes**. When a game you've listed starts, the keyboard profile, the mouse's onboard profile, the backlight and the audio output all switch together, and switch back when the game closes. It also shows every battery and your audio levels at a glance: on the tray icon, in a quick panel and in an optional on-screen widget.

<p align="center">
  <img src="docs/images/preview.png" alt="Switchboard's Devices page with a card each for the keyboard, mouse and headset; the quick panel; the tray icon; and the status widget">
</p>

## Devices

Switchboard is written for these devices. Each is found automatically.

| Device | What Switchboard does with it | What it needs |
|---|---|---|
| **Keychron K10 HE** keyboard, over the 2.4 GHz receiver or the cable | Switches the HE profile and backlight, locks the Windows key, shows battery and charging, keeps it awake in games | The [custom firmware](#keyboard-firmware) in this repo |
| **Logitech mouse with onboard profiles** (tested only on a PRO X3 Superstrike) | Switches the onboard profile slot, shows battery, DPI, polling rate and click settings | Slots set up in G HUB, then G HUB closed |
| **SteelSeries Arctis Nova 7 Gen 2** headset | Shows battery, whether it is on, and the ChatMix dial; shows and sets Sonar's channel levels | SteelSeries GG running, for the Sonar levels only |
| **Apple AirPods** over Bluetooth (tested only on AirPods Pro 2) | Shows each bud's and the case's battery, charging, and which buds are in an ear; can pause when a bud is taken out and switch the sound to them when they connect | AirPods paired with the PC; nothing else |

The mouse, the headset and the AirPods are optional. The app also runs without the keyboard: it then goes by the game list alone and still sets the mouse. It has been used mostly with all three present, though, and it began as a keyboard-only tool (first released as K10Tray).

## What it does

**Modes**

- **Switches modes automatically** when a game you've listed starts, and switches back when it closes. A mode is a named setup, such as "Desktop" or "Gaming". It sets the keyboard's HE profile and, if you want, the mouse's onboard slot, the keyboard's backlight (on at a brightness you choose, or off) and the Windows audio output device.
- **Shows what each mode will set:** the keyboard reports its profile names as set in Keychron Launcher, the actuation point most of its keys use, how many keys are on rapid trigger, and its backlight. The mouse reports each slot's DPI, polling rate and click settings.
- **A brief on-screen note** when the mode changes, in the screen corner you choose.

**At a glance**

- **The tray icon** shows the active mode's number and the battery levels. With a headset present, the three batteries form a ring in thirds around the number: headset on top (or AirPods, while they are connected), keyboard lower left, mouse lower right. A battery that is charging has a white cap on its gauge that slowly pulses.
- **A quick panel:** right-click the tray icon for each battery, the modes and an auto-switch toggle. It also shows the audio output device (click it to switch to another) and sliders for the volume levels you choose.
- **A status widget:** an optional small pane that shows the mode, each device's battery and your audio. It never takes the focus from a game. Choose its rows and their order, a card or ring layout, opacity, whether it stays on top, and whether it snaps to screen and window edges or is locked in place. The Widget page previews it as you change things.
- **A window for everything else:** double-click the tray icon for a card per device (battery, charging and connection state, roughly how long the charge will last, and what the active profile is set to), the list of games, the modes and the settings.

**Audio**

- The widget and the panel show Windows' output device and volume. Click a level in the widget, then turn the mouse wheel, to change it.
- Each output device can have its own choice of rows, so the speakers can show just the Windows volume while a headset shows its own levels. Output devices can be renamed, reordered and hidden from the switch menu.
- With SteelSeries GG running, the widget and the panel also show and set Sonar's channel levels (Game, Chat and the others). Switchboard can remind you when GG is not running.

**Batteries**

- **Low-battery and charged notifications.** "Charged" can be a level below full, such as 90%, for unplugging early.
- **A reminder to unplug:** one note when a device is still on the cable an hour (or the time you choose) after it was charged. Until it is unplugged, its state reads "Still on the cable" and its gauge on the tray icon has a red cap.
- **Time left** for each device, worked out from its recent battery history.
- **Battery history:** click a device's card on the Devices page for its history over 7, 30 or 90 days or all of it, with an estimated count of charge cycles.
- The keyboard works its battery level out from the battery's voltage, which reads high while it charges. Switchboard shows an estimate while the keyboard is on the cable, and says so.

**Keyboard extras**

- **Locks the Windows key** (and the Win+Tab / Win+E keys) on the profiles you choose.
- **Keeps the keyboard awake** while a listed game is running.

**AirPods**

- **Read-only, no driver.** AirPods broadcast their state over Bluetooth, and Switchboard listens: each bud's level, the case's, whether each is charging, and whether each is in an ear. Levels come in steps of 10%. Switchboard cannot change noise cancelling or any other AirPods setting; Windows gives ordinary programs no way to.
- **They take the headset's place while connected.** While a pair is connected to the PC, it stands where the headset does: the top arc of the tray icon, the third card on the Devices page, and the headset's row in the quick panel and the widget. The headset is back when they disconnect.
- **One ring, three segments.** The card's ring shows the left bud, the right bud and the case, each with its level. A bud shut in the case stops reporting; its last level stays, in grey, with how long ago it was read. The case reports only while a bud sits in it with the lid open; its last level is remembered too.
- **On the widget** the AirPods' row gives the three levels ("L 90 · R 90 · Case 40"), and the audio side can show an *In ear* row: a dot for each bud, solid green in the ear, a green outline out of it, grey while it is not reporting.
- **Two options,** on the AirPods' battery page (click their card): *Switch the sound to the AirPods when they connect*, and *Pause when a bud is taken out, resume when it is put back*. Pausing only acts while Windows is playing through the AirPods, and resumes only what it paused. Both are off until you switch them on.
- **Limits.** The broadcasts carry no name, so Switchboard takes up the pair with a strong signal and follows it; another pair of the same model on your desk could be mistaken for yours. "Connected" is judged by a paired Bluetooth device with "AirPods" in its name. The AirPods broadcast every few seconds, so in-ear changes can take that long to show.

**Mouse notes**

On the PRO X3 Superstrike each slot carries its own click (HITS) settings, DPI and polling rate; Switchboard reads those from the mouse and shows them for every slot that is switched on, under the name the slot was given in G HUB. Set the slots up in G HUB under *Settings → Onboard Mode*, then keep G HUB closed, or at least out of software mode, or it will override the slot. Switchboard says so on the mouse's line while G HUB is running (this reminder can be switched off).

## Quick start

1. If you have the keyboard, flash the custom firmware first: see [Keyboard firmware](#keyboard-firmware) below and [docs/FLASHING.md](docs/FLASHING.md).
2. Get the app. A prebuilt `app\Switchboard.exe` is included (SHA-256 in `app\SHA256SUMS`); it's unsigned, so Windows SmartScreen may warn the first time. To build it yourself instead, run `app\build.cmd`. It uses the C# compiler that ships with Windows (.NET Framework 4.x) and Windows 10 or 11's own Bluetooth components, so nothing needs installing.
3. Run `Switchboard.exe`. On first run it creates `config.ini` next to itself; [app/config.example.ini](app/config.example.ini) shows every setting.
4. Double-click the tray icon to open the window:
   - **Games:** *Add running program* or *Add program...* to link a game to a mode.
   - **Modes:** what each mode sets (keyboard profile and backlight, mouse slot, audio output), and the keyboard profiles to lock the Windows key on.
   - **Widget:** the status widget's rows, look and position, and the names and order of your audio output devices.
   - **Settings:** switching, notifications, reminders, and *Start with Windows*.

<p align="center">
  <img src="docs/images/modes.png" width="420" alt="The Modes page: what each mode sets on the keyboard, mouse and audio">
</p>

A mode sets a keyboard profile and, if you want, a mouse slot, the keyboard's backlight and the audio output device. Leave one out of a mode to leave it alone. Switching the keyboard's profile with its Fn keys selects the first mode that uses that profile. The settings are kept in `config.ini`, which can also be edited by hand; modes are in its `[modes]` section, one per line: `Gaming = keyboard 2, mouse 2, light 60, output Speakers (Realtek(R) Audio)`.

Switchboard keeps a `battery-history.csv` next to the exe, which is what the time-left estimate and the history view are worked out from, a `keyboard-lift.csv` with one line per keyboard charge, a `keyboard-profiles.txt` with what each keyboard profile was set to when it was last active, and an `airpods-last.txt` with the AirPods' last levels.

Run `Switchboard.exe --log` to write `Switchboard.log` next to the exe for troubleshooting.

## Keyboard firmware

The keyboard needs the custom firmware in this repo, because stock firmware doesn't accept commands from the PC over 2.4 GHz. The firmware changes are small. They're documented in [docs/PROTOCOL.md](docs/PROTOCOL.md) so people with other Keychron QMK keyboards can port them; see [docs/PORTING.md](docs/PORTING.md).

### Supported hardware

| Board | USB PID | Prebuilt firmware |
|---|---|---|
| K10 HE Special Edition, ANSI | `0x0EA3` | [firmware/k10he_0ea3_custom_v7.bin](firmware/k10he_0ea3_custom_v7.bin) |

The prebuilt binary is **only** for PID `0x0EA3`. Keychron's published source has only `0x0EA0`/`0x0EA1` for the K10 HE. If your board has a different PID, don't flash this file: build your own from the patch (see [firmware/README.md](firmware/README.md)).

To find your PID: plug the keyboard in with the cable, open Device Manager, find the keyboard under *Keyboards* or *Human Interface Devices*, then go to *Properties → Details → Hardware Ids*. Look for `VID_3434&PID_xxxx`.

### Warning

**You flash firmware at your own risk.** The STM32 chip's built-in DFU bootloader can't be overwritten, so a bad flash can normally be recovered: hold **Esc** while plugging in the cable, then flash your backup. Still, this is a firmware flash on hardware you paid for.

Before you flash:

- **Export your Keychron Launcher settings** (keymap, HE profiles, lighting). Flashing resets them, and you'll need to re-import them.
- **Back up the stock firmware** from your own keyboard first. [docs/FLASHING.md](docs/FLASHING.md) shows how. This repo doesn't include Keychron's stock firmware.
- **Don't accept a firmware update in Keychron Launcher afterwards.** It replaces the custom build with stock firmware, and the app's keyboard features stop working until you flash again.

## Repo layout

- `app/`: app source (two C# files), prebuilt exe and its SHA-256, build script, icon and the program that draws it, example settings.
- `firmware/`: the patch against Keychron's QMK source, the new `host_status.c`, the prebuilt binary and its SHA-256.
- `docs/`: flashing guide, raw HID protocol, porting notes, screenshots.

## License

GPL-2.0-or-later (see [LICENSE](LICENSE)). The firmware is a modified version of [Keychron's QMK fork](https://github.com/Keychron/qmk_firmware), which is GPL-licensed. The app uses the same license for simplicity.

Keychron and K10 are trademarks of Keychron; Logitech, G HUB and PRO X are trademarks of Logitech; SteelSeries, Arctis and Sonar are trademarks of SteelSeries; Apple and AirPods are trademarks of Apple. They're used here only to say which hardware and software this works with.
