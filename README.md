# LiteWall — Ultra-Light Live Wallpaper untuk Windows

Aplikasi live wallpaper native Windows yang super ringan (tanpa Electron/Chromium, hanya 1 file `.exe` kecil) dengan fitur **Auto-Pause otomatis** saat bermain game atau membuka aplikasi fullscreen.

## Fitur Utama
- **Super Ringan**: Memakai hardware-accelerated video decoding bawaan Windows (WPF / Direct3D / Media Foundation).
- **Auto-Pause Pintar (0% GPU/CPU saat bermain game)**:
  - Mendeteksi game DirectX/Vulkan fullscreen (`SHQueryUserNotificationState`).
  - Mendeteksi game *Borderless Fullscreen*, YouTube/browser fullscreen, dan VLC fullscreen.
  - Opsi mode **Fullscreen + Window Maximized** untuk penghematan maksimal.
  - Otomatis pause saat layar dikunci (`Win + L`) dan opsi pause saat laptop memakai baterai.
- **Drag & Drop**: Cukup tarik file `.mp4` / `.wmv` / `.mov` ke jendela pengaturan.
- **System Tray**: Berjalan senyap di pojok kanan bawah taskbar, dan otomatis mengembalikan wallpaper statis dengan bersih saat keluar.
- **Startup Windows**: Bisa dinyalakan langsung dari pengaturan.

## Cara Menjalankan
1. Jalankan `LiteWall.exe`.
2. Klik **Pilih Video (.mp4 / .wmv)** atau *drag & drop* video ke jendela LiteWall.
3. Klik **Sembunyikan ke Tray** agar berjalan di background.

## Cara Build Ulang (Jika Ingin Edit Kode)
Jalankan di PowerShell:
```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```
