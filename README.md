# Laptop Shortcuts

One click to switch a Windows laptop between long battery, quiet gaming and full power. Also: a touchpad on/off switch, and a one-click connect for your Bluetooth headphones.

**Made for HP OMEN, built to work on other Windows 10/11 laptops too.** Only the fan profile is OMEN-only. The installer detects your hardware and skips anything your laptop doesn't have.

## Install

Open PowerShell (press Start, type `powershell`, press Enter), paste this and press Enter:

```powershell
irm https://raw.githubusercontent.com/FizzyGS/laptop-shortcuts/main/install.ps1 | iex
```

Windows asks for permission once. The shortcuts then appear on your desktop and in the Start menu.

Prefer a download? Click **Code > Download ZIP**, extract it, and double-click `Install.bat`.

## What you get

| Shortcut | What it does |
| --- | --- |
| **Max Battery** | Best power efficiency, CPU turbo off, 60 Hz, brightness 35%, graphics held to about a quarter of top speed |
| **Quiet Gaming** | Balanced power, CPU turbo off for less heat and fan noise, full refresh rate, graphics held to about 60% of top speed |
| **Max Performance** | Best performance, full turbo, full refresh rate, no graphics limit. Best plugged in |
| **Touchpad On-Off** | Turns the touchpad off or back on. Also `Ctrl+Alt+F9` |
| **Connect (your headphones)** | Connects any Bluetooth earbuds, headphones or speakers you've already paired. If you have more than one, the installer asks which ones you want. Click once: sound can take up to 15 seconds to start |
| **Sifu** | Only if you have Sifu from Epic Games. Pick a mode: it sets the graphics, switches the laptop and starts the game. The front side mouse button becomes left + right click while you play. Also `Ctrl+Alt+F` |

The screen also drops to 60 Hz when you unplug and goes back up when you plug in.

## What works on which laptop

| Feature | HP OMEN | Other laptops |
| --- | --- | --- |
| Power mode, CPU turbo, refresh rate, brightness | Yes | Yes |
| Fan profile (Eco / Default / Performance) | Yes | No |
| Graphics speed limit | NVIDIA only | NVIDIA only |
| Touchpad On-Off | Precision touchpads | Precision touchpads |
| Bluetooth connect | Yes | Yes |

This grew out of scripts made for one laptop, an OMEN Transcend 14 with an RTX 4070. It has not been tried on other laptop models yet. If something doesn't work on yours, open an issue with your laptop model.

## Good to know

- The graphics limit resets when you restart. Click your mode again to bring it back.
- The touchpad stays off after a restart. Press `Ctrl+Alt+F9` to turn it on without a mouse.
- OMEN Gaming Hub can change the fan profile back.
- Paired new headphones, or want different ones? Run the installer again and choose.
- If you have Sifu from Epic Games, clicking a mode also changes Sifu's graphics settings.

## Uninstall

Start menu > **Laptop Shortcuts** > **Uninstall**. It puts back the power settings and Sifu settings you had before, and turns the touchpad on.

## Is it safe?

There are no ready-made programs in here, only source you can read. The two small `.exe` files are built on your own laptop from the code in [`app`](app). The fan profile, graphics limit and touchpad need admin rights, so those scripts live in `Program Files`, where only an admin can change them. Nothing about you or your laptop is sent anywhere.

MIT license.
