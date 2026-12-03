# AuraWall — Ultra-Light Direct3D 11 Live Wallpaper Engine & Studio

[![Website](https://img.shields.io/badge/Website-aurawallpaper.giahuydevtrai.online-7498f4?style=flat-square)](https://aurawallpaper.giahuydevtrai.online/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2011%2024H2%20%2F%2010%20x64-121a2a?style=flat-square)](https://github.com/25020616/AuraWall/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-a9c8ff?style=flat-square)](LICENSE)

A next-generation **Windows 11 / 10 live wallpaper engine** built with native Win32, Direct3D 11, HLSL, Windows Media Foundation, and WASAPI. Engineered for **ultra-low RAM (~13 MB)**, **Zero-VRAM Game Mode Freeze (0% GPU while gaming)**, **real-time AMD FidelityFX CAS auto-sharpening below 2K**, **60 FPS hover-to-play previews**, and a bilingual **English / Tiếng Việt** Studio UI (English default).

![AuraWall Studio Preview](https://aurawallpaper.giahuydevtrai.online/assets/aurawall-dark.jpg)

---

## Key Highlights

1. **Ultra-Low RAM Two-Process Architecture**
   - **`AuraWallEngine.exe`** (~287 KB, pure Win32 + Direct3D 11 + Media Foundation + WASAPI — **zero Electron / WebView2**): runs silently in the System Tray at **~13 MB RAM** live and **~4–10 MB RAM** while frozen.
   - **`AuraWallStudio.exe`**: spatial glass control studio (WebView2) with Navy Dark & Editorial Light themes and instant **EN / VI** language switching. Closing the Studio window exits the UI process completely (**0 MB UI RAM**).
2. **Zero-VRAM Game Mode Freeze (0% GPU in Games, Exact-Second Resume)**
   - Automatically detects DirectX Exclusive Fullscreen, Borderless Fullscreen, popular games (Valorant, League of Legends, CS2, Genshin Impact, Cyberpunk 2077, Elden Ring, Unreal `*-Win64-Shipping`), plus custom `.exe` rules and whitelists.
   - When entering a game: snapshots the current CAS-sharpened video frame into a lightweight GDI static image and **completely releases the Video Decoder + Direct3D 11 device (`0.0% GPU`, `0 MB VRAM`)**.
   - When leaving the game (after a configurable anti-Alt+Tab grace delay): reloads seamlessly and **resumes playback at the exact saved second** with a smooth fade-in.
   - Also supports automatic freeze on laptop battery or maximized windows.
3. **Auto-Sharpen Below 2K (`< 2560×1440`) with AMD FidelityFX CAS**
   - **Real-Time GPU Pipeline (HLSL)**: automatically detects media below 2K and activates **AMD FidelityFX Contrast Adaptive Sharpening (CAS)** + **5-Tap Catmull-Rom Bicubic Upscaling** + **Micro-Clarity** for both **60 FPS videos** and **images/GIFs** — razor-sharp edges with anti-ringing and zero extra disk space.
   - **Live Desktop Split Compare**: drag a Before / After divider directly across your live desktop wallpaper.
   - **Offline 2K / 4K Super-Res Upscaler**: permanently upscale static images below 2K to crisp `2560×1440` or `3840×2160` PNG via a 16-Tap Bicubic + Edge-Directed CAS GPU pass.
4. **Hover-to-Play Live Previews**
   - Hover over any card in AuraWall Studio to preview **60 FPS WebGL live shaders**, **instant local video loops** (via native WebView2 HTTPS `206 Partial Content` byte-Range streaming), animated GIFs, or smooth motion — released immediately on pointer leave.
5. **Full Live Wallpaper Feature Suite**
   - **Media Support**: Hardware-decoded DXVA videos (`.mp4`, `.mkv`, `.webm`, `.mov`, `.wmv`, `.avi`), static images (`.jpg`, `.png`, `.bmp`, `.webp`), animated `.gif`, and **6 Built-in 4K Procedural HLSL Shaders** (*Aurora Borealis*, *Cyberpunk Horizon*, *Cosmic Nebula*, *Liquid Silk*, *Midnight Rain Bokeh*, *Zen Bokeh Drift*).
   - **Living Photo FX & Audio**: Mouse 3D parallax, Breathing Zoom, GPU weather particles (Rain, Snow, Embers, Fireflies, Sakura), real-time color grading, **32-Band WASAPI Loopback Audio Visualizer** (*Bars*, *Pulse*, *Wave*), and a minimal clock overlay on static freeze.
   - **Windows 11 24H2 / 25H2 Raised Desktop Ready**: native `Progman` + `WS_EX_LAYERED` attachment behind `SHELLDLL_DefView`, with full legacy `WorkerW` fallback for Windows 10.
   - **Multi-Monitor, Scheduler & Steam Workshop**: Per-Monitor / Clone / Span layouts, interval playlists & Morning/Afternoon/Evening/Night scheduling, and 1-click **Steam Wallpaper Engine Workshop** (`steamapps\workshop\content\431960`) import.
   - **Bilingual UI (English Default / Tiếng Việt)**: instant `EN | VI` pill in the top bar, Workspace menu, System tab, and localized System Tray & file dialogs.

---

## Quick Start

1. Download **`AuraWall-Windows-x64.zip`** from the [Latest Release](https://github.com/25020616/AuraWall/releases) or [aurawallpaper.giahuydevtrai.online](https://aurawallpaper.giahuydevtrai.online/).
2. Extract anywhere on Windows 11 / 10 x64 (no installer or admin rights required).
3. Double-click **[Launch-AuraWall.bat](Launch-AuraWall.bat)** (or run `dist\AuraWallStudio.exe`).
4. Close Studio when finished — `AuraWallEngine.exe` stays ultra-light in your **System Tray** (double-click the tray icon anytime to reopen Studio).

---

## Build from Source & Hardware Self-Test

Requires Windows 10/11 x64 with .NET Framework 4.8 (built-in) and Visual Studio Build Tools (`csc.exe`):

```powershell
powershell -ExecutionPolicy Bypass -File .\Build.ps1
.\dist\AuraWallEngine.exe --selftest
```

## License

MIT License — see [LICENSE](LICENSE). Built by **Nguyễn Gia Huy** ([giahuydevtrai.online](https://giahuydevtrai.online/)).
