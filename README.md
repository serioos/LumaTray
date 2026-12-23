# LumaTray

A lightweight, unintrusive, local-only, portable Windows 11 desktop app for real-time display color control from the system tray.

<img width="442" height="678" alt="image" src="https://github.com/user-attachments/assets/61628dcd-10c4-4288-90fd-bafba33c3363" />

## Features

- **Six Real-Time Display Controls**
  - **Brightness** (`-50%` to `+50%`)
  - **Contrast** (`50%` to `150%`)
  - **Saturation** (`0%` to `200%`)
  - **Hue** (`-180°` to `+180°`)
  - **Gamma** (`0.50` to `2.50`)
  - **Color Temperature** (`2700K` to `10000K`, normalized around `6500K`)
  - Double-click any slider label or readout to reset that single control, or use **Effect: ON/OFF** to toggle bypass instantly.
- **Built-in Ready-Made Presets**
  - **Balanced Desktop** — Crisp, comfortable all-day clarity with gentle warmth.
  - **Gaming** — Lifted shadows, sharper contrast, and richer target separation.
  - **Visibility** — Boosted contrast and gamma lift for dark scenes and bright rooms.
  - **Vibrant Color** — Punchy, vivid saturation for media without clipping highlights.
  - **Neutral (Default)** — Unmodified native display output.
- **Custom Presets (Create, Save, Save As, Import, Export)**
  - Use **Save As...** to save any slider configuration as a named custom preset, and **Save** to update the currently edited custom preset in place with one click.
  - Export a single preset or your entire custom preset pack as a portable `.json` file, and import `.json` preset files on any PC.
- **System Tray First**
  - Left-click the tray icon to toggle the compact flyout panel; right-click for instant preset switching, effect bypass, neutral reset, startup toggles, and exit.
  - Closing the window hides it quietly to the tray; exiting cleanly restores your original display gamma ramps and neutral color matrix.
- **Startup & Minimized Options**
  - **Start with Windows** uses per-user Registry (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`) — no administrator privileges required.
  - **Start minimized to tray** (or launch with `--minimized`) starts silently in the tray with zero window flash.
- **100% Local-Only & Portable**
  - Zero internet access, zero telemetry, zero external NuGet dependencies.
  - Saves `settings.json` and `presets.json` in a `data/` folder right next to `LumaTray.exe` (falls back to `%LocalAppData%\LumaTray` only if run from a read-only folder).

## Build with GitHub Actions

1. Create a new GitHub repository and push the contents of this folder to `main`.
2. Open the **Actions** tab in your repository and run (or wait for) the **Build LumaTray (Windows 11)** workflow (`.github/workflows/build-windows.yml`).
3. Download your preferred artifact from the completed workflow run:
   - **`LumaTray-win-x64-portable.zip`** (or `win-arm64`) — Self-contained single-file `LumaTray.exe` that runs on any Windows 11 PC with no extra runtime installation.
   - **`LumaTray-win-x64-lite.zip`** — Tiny framework-dependent `LumaTray.exe` if you already have the .NET 8 Desktop Runtime installed.
4. *(Optional)* Push a git tag such as `v1.0.0` to automatically publish a GitHub Release with all ZIP archives attached.

## Build Locally on Windows 11

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0):

```powershell
dotnet publish src/LumaTray/LumaTray.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Run `publish\LumaTray.exe`.

## How It Works Under the Hood

- **Brightness, Contrast, Saturation, Hue, and Color Temperature** are composed into a 5×5 `MAGCOLOREFFECT` matrix applied in real time by the Windows Desktop Window Manager via `Magnification.dll` (`MagSetFullscreenColorEffect`).
- **Gamma** is applied across all connected monitors via hardware LUTs using `gdi32.dll` (`SetDeviceGammaRamp`) only when Gamma differs from `1.00`, capturing each monitor's baseline ramp lazily right before modification and restoring it cleanly on reset, bypass, exit, or Windows sign-out to stay friendly with Windows 11 Night Light and ICC color profiles.
- *Note:* If Windows HDR or Auto Color Management (ACM) is active on a monitor, Windows may lock legacy GDI gamma ramps while still allowing the 5×5 color matrix adjustments. LumaTray handles this gracefully and reports the active status in its footer.
