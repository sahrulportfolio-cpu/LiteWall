$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpf = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$out = Join-Path $PSScriptRoot "LiteWall.exe"
$ico = Join-Path $PSScriptRoot "LiteWall.ico"
$manifest = Join-Path $PSScriptRoot "app.manifest"

if (-not (Test-Path $csc)) {
    Write-Error "csc.exe (.NET Framework 4.x) tidak ditemukan di $csc"
}

Write-Host "Compiling standalone LiteWall.exe..." -ForegroundColor Cyan

$extraArgs = @()
if (Test-Path $ico) { $extraArgs += "/win32icon:$ico" }
if (Test-Path $manifest) { $extraArgs += "/win32manifest:$manifest" }

# Embed DM Sans font weights & recommended 4K site screenshots into standalone exe
$fontsDir = Join-Path $PSScriptRoot "assets\fonts"
foreach ($f in @("DMSans-Regular.ttf", "DMSans-Medium.ttf", "DMSans-SemiBold.ttf", "DMSans-Bold.ttf")) {
    $fp = Join-Path $fontsDir $f
    if (Test-Path $fp) { $extraArgs += "/resource:$fp,$f" }
}
$sitesDir = Join-Path $PSScriptRoot "assets\sites"
foreach ($s in @("motionbgs", "moewalls", "livewallpapers4free", "backiee")) {
    $sp = Join-Path $sitesDir "$s.jpg"
    if (Test-Path $sp) { $extraArgs += "/resource:$sp,site_$s.jpg" }
}

& $csc `
    /nologo `
    /target:winexe `
    /optimize+ `
    /platform:anycpu `
    @extraArgs `
    /out:$out `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.IO.Compression.dll `
    /reference:System.IO.Compression.FileSystem.dll `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    /reference:System.Xaml.dll `
    /reference:"$wpf\WindowsBase.dll" `
    /reference:"$wpf\PresentationCore.dll" `
    /reference:"$wpf\PresentationFramework.dll" `
    (Join-Path $PSScriptRoot "AssemblyInfo.cs") `
    (Join-Path $PSScriptRoot "ConfigManager.cs") `
    (Join-Path $PSScriptRoot "Win32Interop.cs") `
    (Join-Path $PSScriptRoot "PerformanceMonitor.cs") `
    (Join-Path $PSScriptRoot "LucideIcons.cs") `
    (Join-Path $PSScriptRoot "ShadcnUi.cs") `
    (Join-Path $PSScriptRoot "WallpaperWindow.cs") `
    (Join-Path $PSScriptRoot "MpvEngineManager.cs") `
    (Join-Path $PSScriptRoot "NativeWallpaperWindow.cs") `
    (Join-Path $PSScriptRoot "NativePlayer.cs") `
    (Join-Path $PSScriptRoot "MpvWallpaperWindow.cs") `
    (Join-Path $PSScriptRoot "ControlPanelWindow.cs") `
    (Join-Path $PSScriptRoot "Program.cs")

if ($LASTEXITCODE -ne 0) {
    Write-Error "Build gagal dengan exit code $LASTEXITCODE"
}

$sizeKb = [math]::Round((Get-Item $out).Length / 1KB, 1)
Write-Host "Build sukses: $out ($sizeKb KB)" -ForegroundColor Green

# Prepare Release folder & Portable ZIP for sharing
$releaseDir = Join-Path $PSScriptRoot "release"
New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null
Copy-Item $out (Join-Path $releaseDir "LiteWall.exe") -Force

$guidePath = Join-Path $releaseDir "CARA_PAKAI.txt"
@"
==================================================
  LiteWall v2.6.1 — Ultra-Light Live Wallpaper
==================================================

Cara Pakai (Tanpa Install):
1. Simpan file LiteWall.exe di mana saja (misal Desktop atau D:\Apps).
2. Klik 2x LiteWall.exe.
3. Klik "Pilih Video (.mp4 / .wmv)" atau tarik (drag & drop) video ke jendela LiteWall.
4. Klik "Tutup ke Tray (Hemat RAM)" agar berjalan senyap di pojok kanan bawah taskbar.

Fitur:
- Pilih Auto (Media Foundation / D3D11) di Video Engine untuk mencoba pemutar bawaan Windows.
- Cek Video Engine pada panel Performance. WPF (fallback) berarti pemutar cadangan aktif.
- Jika layar hitam, coba WPF (Compatibility) lalu simpan log melalui Settings > Save Log.
- mpv opsional. Pemakaian RAM dan GPU bergantung pada video, driver, dan jumlah monitor.
- Multi-Monitor (Maks. 4 Monitor): pilih Monitor Utama, Duplikat, atau Nyambung (Span) lengkap dengan Identify layar, drag-and-drop urutan monitor, serta setting Portrait & Landscape per monitor.
- Auto-Pause & otomatis lepas VRAM saat main game atau buka aplikasi fullscreen.
- Bisa diaktifkan otomatis saat Windows menyala (centang Startup di pengaturan).
- Klik 2x ikon LiteWall di System Tray (atau klik lagi LiteWall.exe) kapan saja untuk membuka pengaturan.

Cara Uninstall Bersih:
- Buka Pengaturan LiteWall lalu klik tombol "Uninstall" (atau klik kanan ikon di System Tray -> "Uninstall LiteWall...").
- Semua pengaturan, cache, startup Windows, shortcut Desktop, dan file LiteWall.exe akan dibersihkan otomatis tanpa menghapus video aslimu.

Catatan:
- Jika Windows SmartScreen muncul saat pertama kali buka (karena aplikasi buatan sendiri belum ada sertifikat digital berbayar), klik "More info" -> "Run anyway".
- Edisi Windows N atau sistem tanpa komponen media dapat memerlukan Media Feature Pack.
"@ | Set-Content -Path $guidePath -Encoding UTF8

$zipPath = Join-Path $releaseDir "LiteWall_v2.6.1_Portable.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path (Join-Path $releaseDir "LiteWall.exe"), $guidePath -DestinationPath $zipPath -CompressionLevel Optimal
$zipKb = [math]::Round((Get-Item $zipPath).Length / 1KB, 1)
Write-Host "Release package siap: $zipPath ($zipKb KB)" -ForegroundColor Green
