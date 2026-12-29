# Laptop Shortcuts

<p align="center"><img src="docs/hero.png" width="100%" alt="The Laptop Hub with its modes and live charging speed, next to a battery alert"></p>

<div align="center">

![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6) ![Made for HP OMEN](https://img.shields.io/badge/made%20for-HP%20OMEN-17BE8C) ![Works on other laptops](https://img.shields.io/badge/other%20laptops-supported-17BE8C) ![MIT license](https://img.shields.io/badge/license-MIT-2ea44f)

</div>

One control hub for a Windows laptop: switch between **long battery**, **quiet gaming** and **full power**, see what the battery is doing, and get told when to plug in or unplug.

## Install

Open PowerShell (press Start, type `powershell`, press Enter), paste this and press Enter:

```powershell
irm https://raw.githubusercontent.com/FizzyGS/laptop-shortcuts/main/install.ps1 | iex
```

Windows asks for permission once. A **Laptop Hub** shortcut appears on your desktop and in the Start menu, and the hub starts hidden in the tray at every sign-in so the battery alerts always run.

Prefer a download? Click **Code > Download ZIP**, extract it, and double-click `Install.bat`.

## What it does

<img src="docs/guide.png" width="100%" alt="Pick a mode, see the real numbers, and change what each mode does">

## The tray icon is your battery

<img src="docs/tray.png" width="100%" alt="Tray icon states: full, half, and red when you should act">

## The three modes

| | Max Battery | Quiet Gaming | Max Performance |
| --- | --- | --- | --- |
| **Power** | Best efficiency | Balanced | Best performance |
| **CPU turbo** | Off | Off | On |
| **Screen** | 60 Hz, 35% brightness | Auto refresh rate | Auto refresh rate |
| **Graphics limit** | About a quarter of top speed | About 60% of top speed | None |

These are the defaults. The first click on a mode lets you choose; **Edit** changes it later.

## What works on which laptop

| Feature | HP OMEN | Other laptops |
| --- | --- | --- |
| Power mode, CPU turbo, refresh rate, brightness | Yes | Yes |
| Fan profile (Eco / Default / Performance) | Yes | No |
| Graphics speed limit | NVIDIA only | NVIDIA only |
| Touchpad On-Off | Precision touchpads | Precision touchpads |
| Sifu (Epic Games) and Destiny 2 (Steam) | If installed | If installed |

This grew out of scripts made for one laptop, an OMEN Transcend 14 with an RTX 4070. It has not been tried on other laptop models yet. If something doesn't work on yours, open an issue with your laptop model.

## More

<details>
<summary><b>Everything in the hub</b></summary>

One window for everything. Open it from the desktop shortcut, the Start menu, or a click on its tray icon (its base shows the battery level). **X** or `Esc` hides it to the tray, where it keeps watching the battery.

| In the hub | What it does |
| --- | --- |
| **Max Battery** | Best power efficiency, CPU turbo off, 60 Hz, brightness 35%, graphics held to about a quarter of top speed. Plugged in, the hub also opens by itself to show the charging speed |
| **Quiet Gaming** | Balanced power, CPU turbo off for less heat and fan noise, full refresh rate, graphics held to about 60% of top speed |
| **Max Performance** | Best performance, full turbo, full refresh rate, no graphics limit. Best plugged in |
| **Edit** | The choices behind the mode that is on (see below) |
| **Power panel** | Plugged in: watts into the battery, a line of the last minutes, time to 80% and to 100%. On battery: watts the laptop uses and the time left. Both: the graphics chip state and **Screen off** (see Power panel below) |
| **Battery alerts** | On or off, and **Test alert** to see and hear one (see Battery alerts below) |
| **Touchpad** | Turns the touchpad off or back on. Also `Ctrl+Alt+F9` |
| **Switch mode with the charger** | Off until you turn it on. Unplug: Max Battery. Plug in: Quiet Gaming. Only when the charger changes, so a mode you pick yourself stays until then |
| **Sifu** | Only if you have Sifu from Epic Games. Choose resolution, quality and frame rate limit per mode, then **Play**: it sets the graphics, switches the laptop and starts the game. Also `Ctrl+Alt+F` |
| **Destiny 2** | The same for Destiny 2 from Steam. Also `Ctrl+Alt+D` |

The numbers above are the defaults. The screen follows the refresh rate you chose for the current mode when you plug in or unplug. The hotkeys live on Start menu shortcuts.

</details>

<details>
<summary><b>Choices for each mode, with power measurements</b></summary>

The setup window asks four things. The defaults match how the modes always worked, so clicking straight through changes nothing.

| Choice | Options | Max Battery | Quiet Gaming | Max Performance |
| --- | --- | --- | --- | --- |
| Refresh rate | Every rate your screen supports, or **Auto** (60 Hz on battery, the highest plugged in) | 60 Hz | Auto | Auto |
| Resolution | **Full**, or lower sizes with the same shape that your screen supports | Full | Full | Full |
| Brightness | Leave alone, or a set level | 35% | Leave alone | Leave alone |
| CPU turbo | On or off | Off | Off | On |

Change them later with **Edit** in the hub. The fan profile and the graphics speed limit stay fixed per mode. They run as admin, so they never read a file that a normal program can edit. The choices are saved in `%LOCALAPPDATA%\LaptopShortcuts\settings.json`.

A lower resolution probably saves little on the desktop, because the screen still lights the same area. It mostly cuts graphics work. Windows may also move or resize open windows. That is why **Full** is the default.

Measured unplugged on an OMEN Transcend 14 (2880x1800 OLED), same brightness and apps, 2 minutes per row, one run each:

| Screen | Power drawn from the battery |
| --- | --- |
| 2880x1800 at 60 Hz | 13.5 W |
| 2880x1800 at 120 Hz | 18.2 W |
| 1920x1200 at 60 Hz | 19.2 W (a spike while Windows redrew the windows; the quietest sample was 14.1 W) |
| 1920x1200 at 120 Hz | 19.4 W |

60 Hz instead of 120 Hz saves about 4.7 W here. The lower resolution saved nothing that these runs could show.

</details>

<details>
<summary><b>Power panel</b></summary>

Plug in with Max Battery on and the hub opens in the bottom right corner. It cannot make the charger faster. It cuts what the laptop uses while charging and shows the real charging speed. Unplugged, the same panel shows what the laptop draws, which is the number to watch when you want the battery to last.

- **Watts**, live, with a line of the last few minutes.
- **Battery %, time to 80% and time to 100%** while charging. Charging slows down near full, so the time to 100% is an estimate and says so: it assumes the speed tapers off in a straight line after 80%. Above 80% the panel says charging is slowing down, which is normal. On battery it shows the time left at the current draw.
- **Graphics chip:** asleep, or awake with the app that uses it. **Close** asks first and never closes anything by itself, and never offers it for Windows' own processes.
- **Screen off:** blacks out the screen and holds the CPU to 20% until you touch the mouse or keyboard. (Turning the monitor off properly puts this laptop into Modern Standby, so the hub draws a black window at the lowest brightness. On an OLED screen black pixels are off.) The 20% cap is removed on input, quit, and on the next start after a crash. Clicking any mode removes it too.
- **Warning** if charging falls below half of the best speed of this session for a minute while under 70%, or if the laptop is plugged in but not charging.

The graphics chip is read from Windows' own GPU counters and the device power state. The hub never calls `nvidia-smi`, because asking the driver can wake the chip.

</details>

<details>
<summary><b>Battery alerts</b></summary>

The hub runs from sign-in and tells you when to act. A Windows notification was too easy to miss, so it uses its own card:

- **80% on the charger:** unplug to keep the battery healthy.
- **100% on the charger:** the battery is full, unplug.
- **20% on battery:** plug in. **10%:** plug in now.

Each alert is a card on top of everything in the bottom right corner, with a sound. It stays until you click **Got it** or the situation ends (you unplug, or plug in). Ignored, it comes back every 5 minutes (every 3 at 20%, every minute at 10%). The hub also checks the moment the laptop wakes from sleep or the charger changes, and an alert also comes if the hub starts when you are already past a line. The percent is the one Windows shows in the taskbar.

Windows cannot stop charging by itself (that is a BIOS setting, for example HP's Adaptive Battery Extender), so this only tells you. A card cannot show over a game in exclusive full screen; use borderless windowed for that. Turn alerts off in the hub, or **Quit** from the tray icon (alerts stop until the next sign-in). Something not working? `%LOCALAPPDATA%\LaptopShortcuts\hub.log` lists every alert and error, and `hub-status.txt` is what the hub saw a minute ago.

</details>

<details>
<summary><b>Does it charge faster? Measured</b></summary>

Measured on an OMEN Transcend 14 (RTX 4070) with the original HP charger, between 58% and 66% battery, about 2.5 minutes per row, the same apps open:

| State | Power into the battery |
| --- | --- |
| Max Performance | 45.9 W |
| Max Battery | 45.9 W |
| Max Battery + Screen off | 45.9 W |

The battery took the same power in every state, so with this charger the battery was already at its own limit and the saving does not show up as faster charging. At 35% it took 49 W, and the speed falls as the battery fills. The hub shows you that number honestly, and to catch a charger or cable that is not delivering.

</details>

<details>
<summary><b>Good to know</b></summary>

- The graphics limit resets when you restart. Click your mode again to bring it back.
- The touchpad stays off after a restart. Press `Ctrl+Alt+F9` to turn it on without a mouse.
- The modes switch OMEN Gaming Hub's own performance mode (Eco, Balanced, Performance) when it is running. HP does not document that switch, so an OMEN Gaming Hub update can break it. You get a notification if it does.
- The one-click headphones connect moved to its own tool: [Earbuds Shortcut](https://github.com/FizzyGS/earbuds-shortcut). It works on any Windows PC.
- Clicking a mode also writes the graphics choices of Sifu and Destiny 2 for that mode, if you have them and they are not running.
- Destiny 2 makes its settings file the first time it runs, so the graphics choices work from the second start. The hub only changes values that are already in that file (`cvars.xml`): resolution, frame rate limit, textures, shadows and detail. Bungie does not officially support editing it. If the game ever starts with odd graphics, delete the file and Destiny 2 makes a new one (key bindings reset too).
- The Sifu mouse combo is for Sifu only. Bungie bans input macros, so the hub closes the combo before it starts Destiny 2.
- If a mode switch left the screen in a lower resolution, uninstalling puts the original resolution back.

</details>

<details>
<summary><b>Is it safe?</b></summary>

There are no ready-made programs in here, only source you can read. The two small `.exe` files (the Sifu combo and the Laptop Hub, which also holds the alerts and the setup windows) are built on your own laptop from the code in [`app`](app). The fan profile, graphics limit and touchpad need admin rights, so those scripts live in `Program Files`, where only an admin can change them. Nothing about you or your laptop is sent anywhere.

</details>

<details>
<summary><b>Uninstall</b></summary>

Start menu > **Laptop Shortcuts** > **Uninstall**. It puts back the power settings, the screen resolution and the Sifu and Destiny 2 graphics you had before, and turns the touchpad on.

</details>

MIT license.
