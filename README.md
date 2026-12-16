# Laptop Shortcuts

One click to switch a Windows laptop between long battery, quiet gaming and full power. Also: a touchpad on/off switch.

**Made for HP OMEN, built to work on other Windows 10/11 laptops too.** Only the fan profile is OMEN-only. The installer detects your hardware and skips anything your laptop doesn't have.

## Install

Open PowerShell (press Start, type `powershell`, press Enter), paste this and press Enter:

```powershell
irm https://raw.githubusercontent.com/FizzyGS/laptop-shortcuts/main/install.ps1 | iex
```

Windows asks for permission once. The shortcuts then appear on your desktop and in the Start menu.

The first click on **Max Battery**, **Quiet Gaming** or **Max Performance** opens a small setup window for that mode. Pick, click **Save and turn on**, and from then on a click only switches the mode.

Prefer a download? Click **Code > Download ZIP**, extract it, and double-click `Install.bat`.

## What you get

| Shortcut | What it does |
| --- | --- |
| **Max Battery** | Best power efficiency, CPU turbo off, 60 Hz, brightness 35%, graphics held to about a quarter of top speed. Plugged in, it also opens the [Fast Charge card](#fast-charge) |
| **Quiet Gaming** | Balanced power, CPU turbo off for less heat and fan noise, full refresh rate, graphics held to about 60% of top speed |
| **Max Performance** | Best performance, full turbo, full refresh rate, no graphics limit. Best plugged in |
| **Mode Settings** | Start menu only. Change the choices behind each mode (see below) |
| **Touchpad On-Off** | Turns the touchpad off or back on. Also `Ctrl+Alt+F9` |
| **Sifu** | Only if you have Sifu from Epic Games. Pick a mode: it sets the graphics, switches the laptop and starts the game. The front side mouse button becomes left + right click while you play. Also `Ctrl+Alt+F` |

The numbers above are the defaults. The screen follows the refresh rate you chose for the current mode when you plug in or unplug.

## Choices for each mode

The setup window asks four things. The defaults match how the modes always worked, so clicking straight through changes nothing.

| Choice | Options | Max Battery | Quiet Gaming | Max Performance |
| --- | --- | --- | --- | --- |
| Refresh rate | Every rate your screen supports, or **Auto** (60 Hz on battery, the highest plugged in) | 60 Hz | Auto | Auto |
| Resolution | **Full**, or lower sizes with the same shape that your screen supports | Full | Full | Full |
| Brightness | Leave alone, or a set level | 35% | Leave alone | Leave alone |
| CPU turbo | On or off | Off | Off | On |

Change them later with **Mode Settings** in the Start menu, or the gear button on the Fast Charge card. The fan profile and the graphics speed limit stay fixed per mode. They run as admin, so they never read a file that a normal program can edit. The choices are saved in `%LOCALAPPDATA%\LaptopShortcuts\settings.json`.

A lower resolution probably saves little on the desktop, because the screen still lights the same area. It mostly cuts graphics work. Windows may also move or resize open windows. That is why **Full** is the default.

Measured unplugged on an OMEN Transcend 14 (2880x1800 OLED), same brightness and apps, 2 minutes per row, one run each:

| Screen | Power drawn from the battery |
| --- | --- |
| 2880x1800 at 60 Hz | 13.5 W |
| 2880x1800 at 120 Hz | 18.2 W |
| 1920x1200 at 60 Hz | 19.2 W (a spike while Windows redrew the windows; the quietest sample was 14.1 W) |
| 1920x1200 at 120 Hz | 19.4 W |

60 Hz instead of 120 Hz saves about 4.7 W here. The lower resolution saved nothing that these runs could show.

## Fast Charge

Plug in with Max Battery on and a small card opens in the bottom right corner. It cannot make the charger faster. It cuts what the laptop uses while charging and shows the real charging speed.

![The Fast Charge card](card.png)

- **Watts going into the battery**, live, with a line of the last few minutes.
- **Battery %, time to 80% and time to 100%.** Charging slows down near full, so the time to 100% is an estimate and says so: it assumes the speed tapers off in a straight line after 80%. Above 80% the card says charging is slowing down, which is normal.
- **Graphics chip:** asleep, or awake with the app that uses it. **Close** asks first and never closes anything by itself, and never offers it for Windows' own processes.
- **Screen off:** blacks out the screen and holds the CPU to 20% until you touch the mouse or keyboard. (Turning the monitor off properly puts this laptop into Modern Standby, so the card draws a black window at the lowest brightness. On an OLED screen black pixels are off.) The 20% cap is removed on input, unplug, quit, and on the next start after a crash. Clicking any mode removes it too.
- **X** hides the card to the tray icon. Right-click the icon to quit.
- **Warning** if charging falls below half of the best speed of this session for a minute while under 70%, or if the laptop is plugged in but not charging.
- **Unplug** and the card closes. Max Battery stays on.

The graphics chip is read from Windows' own GPU counters and the device power state. The card never calls `nvidia-smi`, because asking the driver can wake the chip.

## Battery alerts

A tiny tray program starts at sign-in and tells you when to act. A Windows notification was too easy to miss, so it uses its own card:

- **80% on the charger:** unplug to keep the battery healthy.
- **100% on the charger:** the battery is full, unplug.
- **20% on battery:** plug in.

Each alert is a card on top of everything in the bottom right corner, with a sound. It stays until you click **Got it** or the situation ends (you unplug, or plug in), and comes back every 5 minutes if you ignore it. It comes once per crossing. Windows cannot stop charging by itself (that is a BIOS setting, for example HP's Adaptive Battery Extender), so this only tells you. Right-click its tray icon to quit. Uninstall removes it, and it exits by itself on a PC with no battery.

### What it really does

Measured on an OMEN Transcend 14 (RTX 4070) with the original HP charger, between 58% and 66% battery, about 2.5 minutes per row, the same apps open:

| State | Power into the battery |
| --- | --- |
| Max Performance | 45.9 W |
| Max Battery | 45.9 W |
| Max Battery + Screen off | 45.9 W |

The battery took the same power in every state, so with this charger the battery was already at its own limit and the saving does not show up as faster charging. At 35% it took 49 W, and the speed falls as the battery fills. The card exists to show you that number honestly, and to catch a charger or cable that is not delivering.

## What works on which laptop

| Feature | HP OMEN | Other laptops |
| --- | --- | --- |
| Power mode, CPU turbo, refresh rate, brightness | Yes | Yes |
| Fan profile (Eco / Default / Performance) | Yes | No |
| Graphics speed limit | NVIDIA only | NVIDIA only |
| Touchpad On-Off | Precision touchpads | Precision touchpads |

This grew out of scripts made for one laptop, an OMEN Transcend 14 with an RTX 4070. It has not been tried on other laptop models yet. If something doesn't work on yours, open an issue with your laptop model.

## Good to know

- The graphics limit resets when you restart. Click your mode again to bring it back.
- The touchpad stays off after a restart. Press `Ctrl+Alt+F9` to turn it on without a mouse.
- OMEN Gaming Hub can change the fan profile back.
- The one-click headphones connect moved to its own tool: [Earbuds Shortcut](https://github.com/FizzyGS/earbuds-shortcut). It works on any Windows PC.
- If you have Sifu from Epic Games, clicking a mode also changes Sifu's graphics settings.
- If a mode switch left the screen in a lower resolution, uninstalling puts the original resolution back.

## Uninstall

Start menu > **Laptop Shortcuts** > **Uninstall**. It puts back the power settings, the screen resolution and the Sifu settings you had before, and turns the touchpad on.

## Is it safe?

There are no ready-made programs in here, only source you can read. The two small `.exe` files (the Sifu combo and the Fast Charge card with the setup window) are built on your own laptop from the code in [`app`](app). The fan profile, graphics limit and touchpad need admin rights, so those scripts live in `Program Files`, where only an admin can change them. Nothing about you or your laptop is sent anywhere.

MIT license.
