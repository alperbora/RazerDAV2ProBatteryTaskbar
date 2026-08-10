# Razer DeathAdder V2 Pro Battery Taskbar

![License](https://img.shields.io/badge/license-MIT-blue.svg)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-blue.svg)
![Memory](https://img.shields.io/badge/RAM_Usage-~15MB-success.svg)

A minimalist, highly optimized, and zero-bloat alternative to Razer Synapse for monitoring your Razer wireless mouse battery and managing its lighting. Written in C# (.NET 10).

## Why This Exists? (The 20MB vs 600MB Difference)
I created this project to get rid of the official Razer Synapse software, which can consume anywhere from 500MB to 600MB of RAM and constantly drain CPU resources in the background just to show a battery icon. 

This utility does the exact same job (and more) using only **~15-25 MB of total RAM (Working Set)** and literally **0% CPU**. 
* **Managed Heap (Actual App Data):** Consumes less than `10 MB` of pure data.
* **The rest:** Is just the fixed weight of the Windows .NET Core 10 runtime and the GDI graphics engine waiting in standby. There are zero memory leaks; the app stays consistently light forever.

## Comprehensive Feature List
* **Live Battery Status:** A beautiful, custom-built Fluent Design-inspired system tray icon that shows your current battery percentage and charging state (including wired/wireless detection).
* **Zero Performance Hit (0% CPU):** Replaced all legacy polling loops with zero-allocation `.NET PeriodicTimers`. The background service uses 0% CPU while idling and doesn't wake your processor unnecessarily.
* **Active Movement Shield (Stutter Protection):** Polling USB HID endpoints can cause a micro-stutter (mouse freeze) in Razer mice. This app features a built-in shield that monitors your cursor. If your hand is actively moving the mouse (gaming, working), it *pauses* USB polling. The battery is updated the millisecond you stop moving, ensuring a 100% stutter-free gaming experience!
* **Advanced RGB Lighting Control:** Control your mouse's brightness levels (0-100) and lighting effects (Static, Breathing, Reactive, Spectrum) directly from the taskbar without needing Synapse.
* **Smart Sleep Detection & Power Saving:** Turns off the mouse RGB lights instantly when your display turns off, or when the mouse is idle for a configurable time. When you touch the mouse, it wakes up instantly.
* **Hardware Disconnection Shield:** Safely detects if the USB dongle is pulled out or the mouse turns off, preventing zombie background loops or crashes.

## Configuration & Defaults
The application comes with carefully selected defaults optimized for battery saving, but everything is customizable via the right-click menu:
* **Low Battery Notification:** Enabled by default. You can set the warning threshold to **10%, 15%, or 20%** (Default: 15%).
* **100% Charge Notification:** Enabled by default. Alerts you when the battery is fully charged so you can unplug it and preserve battery health.
* **DPI Control:** Change your mouse DPI on the fly without Synapse. Supported profiles: **400, 800, 1600, 3200, 6400 DPI**.
* **Polling Rate (Hz):** The app reads the mouse's active polling rate directly from the hardware.
* **Idle Sleep Timers:** You can set the mouse to automatically sleep or turn off its RGB after **1, 2, 5, or 10 minutes** of inactivity. (Default: 5 minutes for sleep).

## Supported Devices
**Out of the box, this application ONLY supports the Razer DeathAdder V2 Pro** (Wired: `0x007C`, Wireless: `0x007D`). If you run this with another Razer mouse, it will not detect it.

**How to add support for your own Razer Mouse:**
Since this project uses the standard OpenRazer HID payloads, it can easily be modified to support almost any modern Razer wireless mouse (Basilisk, Viper, Naga, etc.). Here is how you can do it:

1. Go to `Core/RazerUsbManager.cs`.
2. Find the `SupportedProducts` array and add your mouse's USB Product ID (PID). You can find your mouse's PID in Device Manager or on the [OpenRazer Devices Page](https://github.com/openrazer/openrazer/tree/master/driver).
```csharp
// Example for adding Basilisk Ultimate (0x0086)
private static readonly int[] SupportedProducts = { 0x007C, 0x007D, 0x0086 };
```
3. Find the `transactionId` in `RazerUsbManager.cs` (currently set to `0x3F` or `0xFF` depending on the command). Different mice use different transaction IDs for the same payloads. You can check the OpenRazer driver source code for your specific mouse to see which transaction ID it expects.
4. Compile and run!

## Installation & Usage
1. Make sure you have the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/) installed.
2. Download the latest release `.exe` or compile the project yourself using `dotnet build -c Release`.
3. Run the executable. It will sit quietly in your System Tray.

> **Note on Stability & Bugs:** While there might be edge-case bugs depending on your Windows setup, I personally used this exact compiled version continuously for over a month, and I experienced absolutely zero issues, crashes, or memory leaks.
4. Right-click the tray icon to access settings, colors, and brightness.

## Developed with AI
This project was developed entirely through **AI pair-programming**. The entire architecture, from the UI renderer to the deeply optimized zero-allocation loops, was built through natural language conversations and AI assistance.

## Acknowledgements
* **[Tekk-Know/RazerBatteryTaskbar](https://github.com/Tekk-Know/RazerBatteryTaskbar):** The original inspiration for this project! The first version of this app was a port of Tekk-Know's Javascript/Node-based version. While the entire codebase has been rewritten from scratch in C# (.NET) for maximum performance and minimum memory footprint, the core idea and the original battery icon designs were inherited from their awesome work.
* **[OpenRazer](https://github.com/openrazer/openrazer):** A massive thank you to the OpenRazer project. Their open-source Linux drivers and extensive reverse-engineering of Razer's USB HID protocol provided the foundation for the advanced RGB lighting and sleep payload packets used in this software.

## Legal Disclaimer
**This is an unofficial, community-driven, open-source project.** 
This project is not affiliated with, endorsed by, or in any way officially connected with Razer Inc. The name "Razer" is a registered trademark of Razer Inc. This software does not use any proprietary Razer code or assets; it interacts with the hardware using standard, reverse-engineered USB HID feature reports. Use at your own risk.
