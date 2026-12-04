# 🎮 Gaming Optimisation Toolkit

An all-in-one Windows app to get your PC ready to play, then put your settings back afterwards.

## 📥 Download

**[Download the latest release](https://github.com/WhiffDiff/Gaming-Toolkit/releases/latest)**

1. Download `GamingToolkitApp.zip` and extract it
2. Run `GamingToolkit.exe`
3. Approve the administrator prompt

**Updating?** Close the toolkit and replace your old files with the new ones. Your settings are kept.

## ✨ Features

| Page | What it does |
|---|---|
| ⚡ **Game ready** | Applies your chosen apps, services, power plan and Game Mode in one go, with the option to skip any app or service |
| 🔌 **Power** | Switch between High performance and Balanced, and turn on Game Mode |
| ❎ **Close apps** | Choose apps to close, including background apps. Search, sort by name or memory, and add your own. **Tick suggested** picks well-known safe-to-close apps (browsers, chat and cloud apps) and never mic, mouse or other device software; **Tick all** and **Untick all** are there too |
| ⚙️ **Services** | Temporarily stop optional Windows services |
| 🧹 **Clean up** | Clear temporary files, shader, thumbnail and FiveM caches, and the Recycle Bin |
| 🖥️ **My PC** | PC details including your motherboard, a performance check and a storage view |
| 🌐 **Network** | Test your connection, flush DNS, show your configuration or reset Winsock |
| ↩️ **Undo changes** | Restore your power plan, services and Game Mode |
| 🎨 **Settings** | Light or dark theme, background and progress bar colours, FiveM folder and more |

### 📈 Performance check

- Shows whether a screen is running below its highest listed refresh rate
- Shows your memory speed and flags common default DDR4 and DDR5 speeds
- Only reports what it finds and changes nothing

### 💾 Storage view

- Shows how much space Games, Apps, Videos, Photos and Documents use on each drive
- Lists your largest games and apps, with a button to open each folder
- Scans only when you ask, and can be cancelled
- Remembers your last scan and shows it next time, marked as old until you scan again
- Lets you add game folders that it misses
- Figures are estimates. Nothing is changed or deleted

## 🛡️ What it won't do

It doesn't:

- Disable Windows Defender or Windows Update
- Apply random registry "FPS tweaks"
- Change CPU core parking or GPU scheduling
- Clear standby memory
- Stop NVIDIA or AMD services

## 🔒 Online activity and your data

- Checks GitHub for updates when it opens (you can turn this off in Settings) or when you ask
- Downloads an update only if you agree, then checks the file before saving it
- Contacts your router and public test addresses when you run a connection test
- Keeps its settings, log, restore backups and your last storage scan in `%LOCALAPPDATA%\GamingToolkit`. The saved scan includes folder paths, and **Clear saved scan** in Settings deletes it

## ⚠️ Before you use it

- For Windows 10 and 11
- This is an early version, so use it at your own risk
- It won't magically boost FPS
- Closed apps, deleted files and network resets can't be undone from the toolkit
- The app is unsigned, so Windows SmartScreen may warn you
- Updates are not installed automatically

## 🛠️ Source code

The source is in the `app` folder. The included `build.sh` builds the app on Linux using Mono, Python and Pillow. Run `tests/test.sh` to run the tests.

## 🐛 Found a bug?

Open an [issue](https://github.com/WhiffDiff/Gaming-Toolkit/issues) with a screenshot.

---

Made by **WhiffDiff**
