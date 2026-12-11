[CmdletBinding()]
param(
    [string]$Version = "1.0.0"
)

$ErrorActionPreference = "Stop"

$RootDir = $PSScriptRoot
$GodotExe = Join-Path $RootDir "portable\CV10Player.exe"
$DistDir = Join-Path $RootDir "dist"
$AppDir = Join-Path $DistDir "app"
$InstallerDir = Join-Path $RootDir "installer"
$ToolsDir = Join-Path $InstallerDir "tools"
$IssPath = Join-Path $InstallerDir "CV10VRPlayer.iss"
$IcoPath = Join-Path $InstallerDir "CV10Player.ico"
$IslPath = Join-Path $InstallerDir "ChineseSimplified.isl"
$IconPng = Join-Path $RootDir "icon.png"
$RegisterCs = Join-Path $RootDir "launcher\NoloRegister.cs"
$DesktopCaptureCs = Join-Path $RootDir "launcher\DesktopCapture.cs"
$HubCs = Join-Path $RootDir "launcher\CV10Hub.cs"
$HuaweiDriverSrc = Join-Path $RootDir "thirdparty\huawei_vr_driver"

function Write-Step([string]$Message) {
    Write-Host ""
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Ensure-Utf8Bom([string]$FilePath) {
    $bytes = [System.IO.File]::ReadAllBytes($FilePath)
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
        return
    }
    $utf8Strict = New-Object System.Text.UTF8Encoding($false, $true)
    try {
        $text = $utf8Strict.GetString($bytes)
        $utf8Bom = New-Object System.Text.UTF8Encoding($true)
        [System.IO.File]::WriteAllText($FilePath, $text, $utf8Bom)
    }
    catch {
        # Leave non-UTF8 (e.g., ANSI/GBK) files untouched.
    }
}

function Ensure-ExportTemplates {
    $templateDir = Join-Path $env:APPDATA "Godot\export_templates\4.4.1.stable"
    $releaseTemplate = Join-Path $templateDir "windows_release_x86_64.exe"
    if (Test-Path $releaseTemplate) {
        Write-Host "Godot 4.4.1 export templates already installed: $templateDir"
        return
    }

    Write-Step "Downloading Godot 4.4.1 export templates..."
    $tpzUrl = "https://github.com/godotengine/godot/releases/download/4.4.1-stable/Godot_v4.4.1-stable_export_templates.tpz"
    $tempTpz = Join-Path $env:TEMP "Godot_v4.4.1-stable_export_templates.tpz"
    if (Test-Path $tempTpz) {
        Remove-Item -Force $tempTpz
    }

    & curl.exe -fL --retry 3 --retry-delay 2 -o $tempTpz $tpzUrl | Out-Host
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $tempTpz)) {
        throw "Failed to download Godot 4.4.1 export templates from $tpzUrl"
    }

    New-Item -ItemType Directory -Force -Path $templateDir | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($tempTpz)
    try {
        foreach ($entry in $zip.Entries) {
            if ([string]::IsNullOrEmpty($entry.Name)) {
                continue
            }
            if ($entry.FullName -like "templates/*") {
                $relPath = $entry.FullName.Substring("templates/".Length).Replace('/', [System.IO.Path]::DirectorySeparatorChar)
                $destPath = Join-Path $templateDir $relPath
                $destParent = Split-Path -Parent $destPath
                if (-not (Test-Path $destParent)) {
                    New-Item -ItemType Directory -Force -Path $destParent | Out-Null
                }
                [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $destPath, $true)
            }
        }
    }
    finally {
        $zip.Dispose()
        Remove-Item -Force $tempTpz -ErrorAction SilentlyContinue
    }

    if (-not (Test-Path $releaseTemplate)) {
        throw "Export template extraction succeeded, but $releaseTemplate was not found."
    }
}

function Find-Iscc {
    $cmd = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
    if ($cmd) {
        return $cmd.Source
    }
    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path $candidate)) {
            return $candidate
        }
    }
    return $null
}

function Ensure-InnoSetup {
    $iscc = Find-Iscc
    if ($iscc) {
        Write-Host "Found Inno Setup compiler: $iscc"
        return $iscc
    }

    Write-Step "Installing Inno Setup 6 via winget..."
    & winget install --id JRSoftware.InnoSetup --silent --accept-package-agreements --accept-source-agreements | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to install JRSoftware.InnoSetup via winget (exit code $LASTEXITCODE)."
    }

    $iscc = Find-Iscc
    if (-not $iscc) {
        throw "Inno Setup 6 was installed, but ISCC.exe could not be located."
    }
    return $iscc
}

function Ensure-ChineseIsl([string]$IsccPath) {
    if (-not (Test-Path $IslPath)) {
        $innoRoot = Split-Path -Parent $IsccPath
        $bundled = Join-Path $innoRoot "Languages\ChineseSimplified.isl"
        if (Test-Path $bundled) {
            Copy-Item -Force $bundled $IslPath
        }
        else {
            Write-Step "Downloading ChineseSimplified.isl for Inno Setup..."
            $islUrl = "https://raw.githubusercontent.com/jrsoftware/issrc/main/Files/Languages/ChineseSimplified.isl"
            & curl.exe -fL --retry 3 --retry-delay 2 -o $IslPath $islUrl | Out-Host
            if ($LASTEXITCODE -ne 0 -or -not (Test-Path $IslPath)) {
                throw "Failed to download ChineseSimplified.isl from $islUrl"
            }
        }
    }
    Ensure-Utf8Bom $IslPath
}

function Ensure-Rcedit {
    $rcedit = Join-Path $ToolsDir "rcedit-x64.exe"
    if (Test-Path $rcedit) {
        return $rcedit
    }
    Write-Step "Downloading rcedit-x64.exe..."
    New-Item -ItemType Directory -Force -Path $ToolsDir | Out-Null
    $rceditUrl = "https://github.com/electron/rcedit/releases/latest/download/rcedit-x64.exe"
    & curl.exe -fL --retry 3 --retry-delay 2 -o $rcedit $rceditUrl | Out-Host
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $rcedit)) {
        throw "Failed to download rcedit-x64.exe from $rceditUrl"
    }
    return $rcedit
}

function New-IconFromPng([string]$SourcePng, [string]$TargetIco) {
    Add-Type -AssemblyName System.Drawing
    $sizes = @(16, 32, 48, 256)
    $pngBlobs = New-Object System.Collections.Generic.List[byte[]]

    $srcImg = [System.Drawing.Image]::FromFile($SourcePng)
    try {
        foreach ($size in $sizes) {
            $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
            $gfx = [System.Drawing.Graphics]::FromImage($bmp)
            try {
                $gfx.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
                $gfx.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
                $gfx.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $gfx.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
                $gfx.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
                $gfx.DrawImage($srcImg, 0, 0, $size, $size)
            }
            finally {
                $gfx.Dispose()
            }

            $ms = New-Object System.IO.MemoryStream
            try {
                $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
                $pngBlobs.Add($ms.ToArray())
            }
            finally {
                $ms.Dispose()
                $bmp.Dispose()
            }
        }
    }
    finally {
        $srcImg.Dispose()
    }

    $fs = [System.IO.File]::Create($TargetIco)
    $bw = New-Object System.IO.BinaryWriter($fs)
    try {
        # ICONDIR header
        $bw.Write([UInt16]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]$sizes.Count)

        $offset = 6 + (16 * $sizes.Count)
        for ($i = 0; $i -lt $sizes.Count; $i++) {
            $sz = $sizes[$i]
            $blob = $pngBlobs[$i]
            $dimByte = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
            $bw.Write($dimByte)            # bWidth
            $bw.Write($dimByte)            # bHeight
            $bw.Write([byte]0)             # bColorCount
            $bw.Write([byte]0)             # bReserved
            $bw.Write([UInt16]1)           # wPlanes
            $bw.Write([UInt16]32)          # wBitCount
            $bw.Write([UInt32]$blob.Length)# dwBytesInRes
            $bw.Write([UInt32]$offset)     # dwImageOffset
            $offset += $blob.Length
        }

        foreach ($blob in $pngBlobs) {
            $bw.Write($blob)
        }
    }
    finally {
        $bw.Dispose()
        $fs.Dispose()
    }
}

if (-not (Test-Path $GodotExe)) {
    throw "Godot binary not found at $GodotExe"
}

Write-Step "Checking prerequisites..."
Ensure-ExportTemplates
$IsccPath = Ensure-InnoSetup
Ensure-ChineseIsl $IsccPath
Ensure-Utf8Bom $IssPath
$RceditExe = Ensure-Rcedit

Write-Step "Generating Windows icon from icon.png..."
New-IconFromPng $IconPng $IcoPath

Write-Step "Cleaning output staging directory..."
if (Test-Path $AppDir) {
    Remove-Item -Recurse -Force $AppDir
}
New-Item -ItemType Directory -Force -Path $AppDir | Out-Null

Write-Step "Exporting Godot 4.4.1 Windows Release build..."
$ExportExe = Join-Path $AppDir "CV10Player.exe"
$exportProc = Start-Process -FilePath $GodotExe -ArgumentList @(
    "--headless",
    "--path", "`"$RootDir`"",
    "--export-release", "`"Windows Desktop`"",
    "`"$ExportExe`""
) -Wait -NoNewWindow -PassThru
if ($exportProc.ExitCode -ne 0) {
    throw "Godot export failed with exit code $($exportProc.ExitCode)"
}

$ExportPck = Join-Path $AppDir "CV10Player.pck"
if (-not (Test-Path $ExportExe) -or -not (Test-Path $ExportPck)) {
    throw "Expected exported files CV10Player.exe and CV10Player.pck were not generated in $AppDir"
}

$RequiredDlls = @(
    "libgdffmpeg.windows.template_release.x86_64.dll",
    "avcodec-60.dll",
    "avfilter-9.dll",
    "avformat-60.dll",
    "avutil-58.dll",
    "postproc-57.dll",
    "swresample-4.dll",
    "swscale-7.dll"
)
foreach ($dll in $RequiredDlls) {
    $found = Get-ChildItem -Path $AppDir -Recurse -Filter $dll -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $found) {
        throw "Required FFmpeg GDExtension DLL '$dll' was not exported into $AppDir"
    }
}

Write-Step "Copying FFmpeg CLI binaries, icon, and licenses..."
foreach ($cliFile in @("ffmpeg.exe", "ffprobe.exe", "avdevice-60.dll")) {
    $cliSrc = Join-Path $RootDir "addons\ffmpeg\win64\$cliFile"
    if (-not (Test-Path $cliSrc)) {
        throw "Required FFmpeg CLI file was not found at $cliSrc"
    }
    Copy-Item -Force $cliSrc $AppDir
    $cliDest = Join-Path $AppDir $cliFile
    if (-not (Test-Path $cliDest)) {
        throw "Failed to copy $cliFile to $AppDir"
    }
}
Copy-Item -Force $IconPng $AppDir
Copy-Item -Force (Join-Path $RootDir "LICENSE") $AppDir
foreach ($lic in @("Godot-LICENSE.txt", "EIRTeam.FFmpeg-LICENSE.txt", "FFmpeg-tools-LICENSE.txt")) {
    $licSrc = Join-Path $RootDir "portable\$lic"
    if (Test-Path $licSrc) {
        Copy-Item -Force $licSrc $AppDir
    }
}

Write-Step "Staging Huawei VR Glass runtime & SteamVR driver..."
$RequiredDriverFiles = @(
    "runtime\Nolo_Device.dll",
    "runtime\libzmq-mt-4_3_3.dll",
    "huaweicv1pro\driver.vrdrivermanifest",
    "huaweicv1pro\bin\win64\driver_huaweicv1pro.dll"
)
foreach ($rel in $RequiredDriverFiles) {
    $srcPath = Join-Path $HuaweiDriverSrc $rel
    if (-not (Test-Path $srcPath)) {
        throw "Required Huawei VR Glass driver file missing: $srcPath"
    }
}
Copy-Item -Force (Join-Path $HuaweiDriverSrc "runtime\Nolo_Device.dll") $AppDir
Copy-Item -Force (Join-Path $HuaweiDriverSrc "runtime\libzmq-mt-4_3_3.dll") $AppDir
$HuaweiDriverDest = Join-Path $AppDir "drivers\huaweicv1pro"
New-Item -ItemType Directory -Force -Path $HuaweiDriverDest | Out-Null
Copy-Item -Recurse -Force (Join-Path $HuaweiDriverSrc "huaweicv1pro\*") $HuaweiDriverDest
$UsbDriverSrc = Join-Path $HuaweiDriverSrc "usb_driver"
if (Test-Path $UsbDriverSrc) {
    $UsbDriverDest = Join-Path $AppDir "drivers\usb_driver"
    New-Item -ItemType Directory -Force -Path $UsbDriverDest | Out-Null
    Copy-Item -Recurse -Force (Join-Path $UsbDriverSrc "*") $UsbDriverDest
}

Write-Step "Compiling NOLO HOME / SteamVR registration helper..."
$CscExe = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $CscExe)) {
    throw "C# compiler not found at $CscExe"
}
$RegisterExe = Join-Path $AppDir "RegisterNoloHome.exe"
& $CscExe /nologo /optimize+ /target:winexe /out:$RegisterExe /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll $RegisterCs
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $RegisterExe)) {
    throw "Failed to compile $RegisterCs"
}

Write-Step "Compiling CV10 VR Hub launcher (x64)..."
$HubExe = Join-Path $AppDir "CV10Hub.exe"
& $CscExe /nologo /platform:x64 /optimize+ /target:winexe /out:$HubExe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Management.dll /r:System.Core.dll $HubCs
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $HubExe)) {
    throw "Failed to compile $HubCs"
}

Write-Step "Compiling Virtual Desktop capture helper..."
$DesktopCaptureExe = Join-Path $AppDir "DesktopCapture.exe"
& $CscExe /nologo /unsafe /optimize+ /target:winexe /out:$DesktopCaptureExe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll $DesktopCaptureCs
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $DesktopCaptureExe)) {
    throw "Failed to compile $DesktopCaptureCs"
}

Write-Step "Stamping Windows icon and version metadata..."
& $RceditExe $ExportExe `
    --set-icon $IcoPath `
    --set-file-version $Version `
    --set-product-version $Version `
    --set-version-string "ProductName" "CV10 VR Player" `
    --set-version-string "FileDescription" "CV10 VR Player"
if ($LASTEXITCODE -ne 0) {
    throw "rcedit failed on $ExportExe"
}

& $RceditExe $HubExe `
    --set-icon $IcoPath `
    --set-file-version $Version `
    --set-product-version $Version `
    --set-version-string "ProductName" "CV10 VR Player" `
    --set-version-string "FileDescription" "CV10 VR 启动器 (华为 VR Glass)"
if ($LASTEXITCODE -ne 0) {
    throw "rcedit failed on $HubExe"
}

& $RceditExe $RegisterExe `
    --set-icon $IcoPath `
    --set-file-version $Version `
    --set-product-version $Version `
    --set-version-string "ProductName" "CV10 VR Player" `
    --set-version-string "FileDescription" "CV10 VR Player - NOLO HOME / SteamVR Integration"
if ($LASTEXITCODE -ne 0) {
    throw "rcedit failed on $RegisterExe"
}

& $RceditExe $DesktopCaptureExe `
    --set-icon $IcoPath `
    --set-file-version $Version `
    --set-product-version $Version `
    --set-version-string "ProductName" "CV10 VR Player" `
    --set-version-string "FileDescription" "CV10 VR Player - Virtual Desktop Capture"
if ($LASTEXITCODE -ne 0) {
    throw "rcedit failed on $DesktopCaptureExe"
}

Write-Step "Building Inno Setup installer..."
& $IsccPath "/DMyAppVersion=$Version" "/DSourceDir=$AppDir" "/DOutputDir=$DistDir" $IssPath
if ($LASTEXITCODE -ne 0) {
    throw "ISCC.exe failed with exit code $LASTEXITCODE"
}

$SetupExe = Join-Path $DistDir "CV10_VR_Player_Setup_$Version.exe"
if (-not (Test-Path $SetupExe)) {
    throw "Installer was not produced at $SetupExe"
}

Write-Host ""
Write-Host "Build completed successfully:" -ForegroundColor Green
Write-Host "  App staging : $AppDir"
Write-Host "  Installer   : $SetupExe"
