# AuraWall — Ultra-Light Direct3D 11 Live Wallpaper Engine & Studio

Ứng dụng hình nền động Windows 11/10 phong cách **Wallpaper Engine**, tối ưu cho **RAM siêu thấp**, **Game Mode Zero-VRAM Freeze (chuyển video thành ảnh tĩnh khi vào game)**, và **tự động làm sắc nét Ảnh/Video dưới 2K** theo thời gian thực trên GPU.

## Điểm cải tiến vượt trội

1. **Kiến trúc 2 tiến trình siêu nhẹ (Ultra-Low RAM)**
   - `AuraWallEngine.exe` (~287 KB, thuần Win32 + Direct3D 11 + Media Foundation + WASAPI, **không dùng Electron / WebView2**): chạy ngầm dưới System Tray, ăn chỉ **~4–15 MB RAM** khi ở chế độ ảnh tĩnh / Game Mode.
   - `AuraWallStudio.exe`: giao diện quản lý Dark Glassmorphism (WebView2), **tự thoát hoàn toàn (0 MB RAM)** ngay khi bạn đóng cửa sổ.
2. **Game Mode Zero-VRAM Freeze (Vô game → Ảnh tĩnh 0% GPU, Out game → Phát tiếp đúng giây)**
   - Tự động nhận diện Game (DirectX Exclusive Fullscreen, Borderless Fullscreen, danh sách game phổ biến như Valorant, LoL, CS2, Genshin, Cyberpunk, Elden Ring, Unreal `*-Win64-Shipping`, + quy tắc `.exe` tùy chỉnh).
   - Khi vào game: chụp ngay khung hình video hiện tại (đã làm nét CAS) làm ảnh tĩnh GDI, **giải phóng 100% Video Decoder + Direct3D 11 + VRAM (`0.0% GPU`, `0 MB VRAM`, `~4–10 MB RAM`)**.
   - Khi thoát game (sau khoảng trễ chống giật khi Alt+Tab): tự khởi tạo lại và **phát tiếp đúng giây đang xem** kèm hiệu ứng fade-in mượt mà.
   - Hỗ trợ tự động đóng băng khi rút sạc Laptop (chạy Pin) hoặc khi có cửa sổ Maximized.
3. **Tự động làm sắc nét Ảnh & Video dưới 2K (`< 2560×1440`)**
   - **Thời gian thực trên GPU (HLSL Shader)**: tự phát hiện độ phân giải gốc `< 2K` và kích hoạt bộ lọc **AMD FidelityFX CAS (Contrast Adaptive Sharpening)** + **Catmull-Rom Bicubic 5-Tap Upscaling** + **Micro-Clarity** cho cả **Video 60fps** lẫn **Ảnh/GIF**, không tốn dung lượng ổ cứng, không gây viền trắng (anti-ringing).
   - **Thanh so sánh Trước / Sau trực tiếp trên Desktop** (`Split Compare`).
   - **Nâng cấp Offline 2K / 4K cho Ảnh tĩnh**: bộ lọc GPU **16-Tap Bicubic + Edge-Directed CAS** xuất ảnh 2560×1440 hoặc 3840×2160 sắc nét.
4. **Đầy đủ tính năng Wallpaper Engine + nâng cấp**
   - Hỗ trợ **Video** (`.mp4`, `.mkv`, `.webm`, `.mov`, `.wmv`, `.avi` giải mã phần cứng DXVA/D3D11 zero-copy), **Ảnh tĩnh** (`.jpg`, `.png`, `.bmp`, `.webp`), **GIF động**, và **6 Shader 4K dựng sẵn** (*Aurora Borealis*, *Cyberpunk Horizon*, *Cosmic Nebula*, *Liquid Silk*, *Midnight Rain Bokeh*, *Zen Bokeh Drift*).
   - **Biến Ảnh tĩnh thành Live Wallpaper**: Parallax 3D theo chuột, Breathing Zoom, hiệu ứng hạt GPU (Mưa, Tuyết, Tàn lửa, Đom đóm, Hoa anh đào), chỉnh màu thời gian thực, **Sóng nhạc WASAPI Loopback 32-Band** (Bars / Pulse / Wave), đồng hồ tối giản.
   - **Windows 11 24H2 / 25H2 (Build 26100+/26300) Raised Desktop** & Legacy `WorkerW` tương thích hoàn toàn.
   - **Đa màn hình** (Per-Monitor / Clone / Span), **Playlist** & **Lịch đổi theo khung giờ** (Sáng / Trưa / Chiều / Đêm).
   - **Quét tự động Steam Wallpaper Engine Workshop** (`steamapps\workshop\content\431960`).

## Cách mở nhanh

- Nhấn đúp **[Launch-AuraWall.bat](Launch-AuraWall.bat)** (hoặc chạy `dist\AuraWallStudio.exe`).
- Đóng cửa sổ Studio sau khi chọn xong hình nền để giải phóng 100% RAM giao diện — `AuraWallEngine` vẫn chạy siêu nhẹ ở **System Tray** (nhấp đúp icon khay hệ thống để mở lại Studio).

## Build lại từ mã nguồn & Tự kiểm tra phần cứng

```powershell
powershell -ExecutionPolicy Bypass -File .\Build.ps1
.\dist\AuraWallSelfTest.exe --selftest
```
