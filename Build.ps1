$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$uiDest = Join-Path $dist 'ui'

New-Item -ItemType Directory -Path $dist -Force | Out-Null
New-Item -ItemType Directory -Path $uiDest -Force | Out-Null

# Locate Roslyn C# compiler (VS 18 BuildTools) or fallback to .NET Framework 4.8 csc.exe
$roslynCsc = "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe"
$fxCsc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$csc = if (Test-Path $roslynCsc) { $roslynCsc } else { $fxCsc }
$fxRef = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"

Write-Host "Using C# compiler: $csc"

# Generate temporary app icon (.ico) for embedding into executables, then remove temp file
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap(64, 64)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush((New-Object System.Drawing.Rectangle(0,0,64,64)), [System.Drawing.Color]::FromArgb(14,24,48), [System.Drawing.Color]::FromArgb(42,16,74), 45)
$g.FillRectangle($bg, 2, 2, 60, 60)
$pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(56,232,255), 5.5)
$pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawLines($pen, [System.Drawing.PointF[]]@(
    (New-Object System.Drawing.PointF(15, 48)),
    (New-Object System.Drawing.PointF(32, 14)),
    (New-Object System.Drawing.PointF(49, 48))
))
$g.DrawLine($pen, 22, 36, 42, 36)
$icoPath = Join-Path $env:TEMP "AuraWall_build.ico"
$ico = [System.Drawing.Icon]::FromHandle($bmp.GetHicon())
$fs = [System.IO.File]::Create($icoPath)
$ico.Save($fs)
$fs.Dispose(); $ico.Dispose(); $pen.Dispose(); $bg.Dispose(); $g.Dispose(); $bmp.Dispose()

try {
    # 1. Build AuraWallEngine.exe
    $engineOut = Join-Path $dist "AuraWallEngine.exe"
    $engineSources = @(
        (Join-Path $root "src\Shared\Models.cs"),
        (Join-Path $root "src\Engine\NativeWin32.cs"),
        (Join-Path $root "src\Engine\NativeD3D11.cs"),
        (Join-Path $root "src\Engine\Shaders.cs"),
        (Join-Path $root "src\Engine\VideoPlayerMF.cs"),
        (Join-Path $root "src\Engine\AudioCapture.cs"),
        (Join-Path $root "src\Engine\D3D11WallpaperRenderer.cs"),
        (Join-Path $root "src\Engine\DesktopHostWindow.cs"),
        (Join-Path $root "src\Engine\GameDetector.cs"),
        (Join-Path $root "src\Engine\LibraryManager.cs"),
        (Join-Path $root "src\Engine\IpcServer.cs"),
        (Join-Path $root "src\Engine\SelfTest.cs"),
        (Join-Path $root "src\Engine\EngineProgram.cs")
    )

    Write-Host "Building AuraWallEngine.exe..."
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /langversion:latest `
        "/out:$engineOut" "/win32icon:$icoPath" `
        "/lib:$fxRef" `
        /reference:mscorlib.dll /reference:System.dll /reference:System.Core.dll `
        /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll `
        @engineSources
    if ($LASTEXITCODE -ne 0) { throw "AuraWallEngine build failed!" }

    # 2. Build AuraWallStudio.exe (references WebView2 DLLs directly inside dist/)
    $studioOut = Join-Path $dist "AuraWallStudio.exe"
    $studioSources = @(
        (Join-Path $root "src\Shared\Models.cs"),
        (Join-Path $root "src\Studio\StudioProgram.cs")
    )
    $wv2Core = Join-Path $dist "Microsoft.Web.WebView2.Core.dll"
    $wv2Forms = Join-Path $dist "Microsoft.Web.WebView2.WinForms.dll"

    Write-Host "Building AuraWallStudio.exe..."
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /langversion:latest `
        "/out:$studioOut" "/win32icon:$icoPath" `
        "/lib:$fxRef" `
        /reference:mscorlib.dll /reference:System.dll /reference:System.Core.dll `
        /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll `
        "/reference:$wv2Core" "/reference:$wv2Forms" `
        @studioSources
    if ($LASTEXITCODE -ne 0) { throw "AuraWallStudio build failed!" }
} finally {
    Remove-Item $icoPath -Force -ErrorAction SilentlyContinue
}

Write-Host "`nBUILD SUCCESS!"
Get-ChildItem $dist | Select-Object Name, Length
