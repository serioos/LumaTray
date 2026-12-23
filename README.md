# LumaTray

A lightweight, unintrusive, local-only, portable Windows 11 desktop app for real-time display color control and automation from the system tray.

<img width="866" height="738" alt="image" src="https://github.com/user-attachments/assets/fa23c5f7-0d46-4b53-be7b-eeba6cb3986a" />

## Features

- **Core & Advanced Real-Time Display Controls**
  - **Brightness** (`-50%` to `+50%`), **Contrast** (`50%` to `150%`), **Saturation** (`0%` to `200%`), **Hue** (`-180°` to `+180°`), **Gamma** (`0.50` to `2.50`, formatted consistently with invariant `.` decimal separator), and **Color Temperature** (`2700K` to `10000K`).
  - **Advanced Color+ Drawer**: **Tint** (Green–Magenta `-50` to `+50`), **Black Level / Shadow Lift** (`-25` to `+25`), **Vibrance** (skin-tone-protective smart saturation `-50%` to `+100%`), **Per-Channel RGB Gain** (`50%` to `150%`), **Grayscale** (`0%` to `100%`), and **Color-Vision Correction / Simulation Filters** (Protanopia, Deuteranopia, Tritanopia).
  - **Hardware Brightness (DDC/CI & Laptop LCD)**: Optional physical backlight slider (`0%` to `100%`) using `dxva2.dll` DDC/CI for external monitors with automatic fallback to Windows internal laptop LCD control (`\\.\LCD`).
  - **Click-to-Type Exact Values**: Click any numeric slider readout (e.g., `115%`, `1.00`, `6500K`) to type an exact number by hand (`Enter` to apply, `Esc` to cancel); double-click any slider name to reset that single control.
- **Automation & Multi-Monitor Workflow**
  - **Per-Display Targeting & Sync**: Target **All Displays (Synced)** or select individual monitors independently via hardware LUT + DDC/CI, with one-click **Sync All**.
  - **Per-App Auto-Profiles**: Automatically switch presets or bypass effects when specific `.exe` apps (e.g., games, Photoshop, DaVinci Resolve) are in focus, and restore your previous settings when leaving.
  - **Global Hotkeys**: System-wide customizable shortcuts to toggle Effect ON/OFF, cycle starred presets, or nudge Brightness and Color Temp from any fullscreen window.
  - **Time / Sunrise–Sunset Scheduling**: Smoothly fade between Day and Night presets over a configurable transition window (`1–60` minutes) using fixed times or a 100% offline NOAA solar calculator.
  - **Tray Icon Quick Actions**: Right-click for instant Effect toggle, preset switching, display targeting, and optional **mouse-wheel scrolling over the tray icon** to adjust brightness on the fly.
- **Preset Management & UI Polish**
  - **Direct Save & Unsaved Indicator**: One-click **Save** to overwrite the active custom preset, **Save As...**, star/unstar (`★`/`☆`) for hotkey cycling, subtle modified indicator (`★ Name *`), and `.json` Import/Export.
  - **Hold-to-Compare (A/B Preview)**: Hold the **Hold A/B** button (or hold `Alt` / `Space` while focused) to temporarily preview the raw native display.
  - **Smooth Fades (~150ms)** & **Collapsible Advanced Drawer**: Optional smooth transition fades when switching presets or toggling effects, while keeping advanced controls tucked in a collapsible side drawer to preserve the compact default window.
- **100% Local-Only & Portable**
  - Zero internet access, zero telemetry, zero external NuGet dependencies.
  - Saves `settings.json` and `presets.json` in a `data/` folder right next to `LumaTray.exe` (falls back to `%LocalAppData%\LumaTray` only if run from a read-only folder).

## Build with GitHub Actions

1. Create a new GitHub repository and push the contents of this folder to `main`.
2. Open the **Actions** tab in your repository and run (or wait for) the **Build LumaTray (Windows 11)** workflow (`.github/workflows/build-windows.yml`).
3. Download your preferred artifact from the completed workflow run:
   - **`LumaTray-win-x64-portable.zip`** (or `win-arm64`) — Self-contained single-file `LumaTray.exe` that runs on any Windows 11 PC with no extra runtime installation.
   - **`LumaTray-win-x64-lite.zip`** — Tiny framework-dependent `LumaTray.exe` if you already have the .NET 8 Desktop Runtime installed.

## Build Locally on Windows 11

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0):

```powershell
dotnet publish src/LumaTray/LumaTray.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Run `publish\LumaTray.exe`.
