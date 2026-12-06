$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$ver = '1.3.0'
$rtUrl = 'https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/10.0.14/windowsdesktop-runtime-10.0.14-win-x64.exe'
$rtExe = Join-Path $root 'tmp\windowsdesktop-runtime-10.0.14-win-x64.exe'
$payloadDir = Join-Path $root 'installer\payload'
$payloadZip = Join-Path $root 'tmp\app_payload.zip'
$outDir = Join-Path $root 'dist'
$outExe = Join-Path $outDir "ProArtConsole-$ver-Setup.exe"

New-Item -ItemType Directory -Force -Path (Join-Path $root 'tmp'), $outDir | Out-Null

# 1. 发布 WinForms 产物
if (Test-Path $payloadDir) { Remove-Item $payloadDir -Recurse -Force }
dotnet publish (Join-Path $root 'app\ProArtConsole.csproj') -c Release -o $payloadDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# 2. 压缩 payload 为 zip
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
Compress-Archive -Path (Join-Path $payloadDir '*') -DestinationPath $payloadZip -CompressionLevel Optimal

# 3. 准备离线 .NET 10 Desktop Runtime x64 安装包
if (-not (Test-Path $rtExe)) {
    Write-Host "Downloading .NET 10 Desktop Runtime..."
    curl.exe -L -o $rtExe $rtUrl
    if ($LASTEXITCODE -ne 0) { throw "Download runtime failed ($LASTEXITCODE)" }
}

# 4. 查找 MSVC 环境并编译打包原生安装器
$vcvars = @(
    'C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\VC\Auxiliary\Build\vcvars64.bat',
    'C:\Program Files\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat',
    'C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat'
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $vcvars) {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $vsPath = & $vswhere -latest -products * -property installationPath
        if ($vsPath) {
            $cand = Join-Path $vsPath 'VC\Auxiliary\Build\vcvars64.bat'
            if (Test-Path $cand) { $vcvars = $cand }
        }
    }
}
if (-not $vcvars) { throw "vcvars64.bat not found" }

$resFile = Join-Path $root 'tmp\setup.res'
$objFile = Join-Path $root 'tmp\setup.obj'
$rcFile  = Join-Path $root 'installer\setup.rc'
$cppFile = Join-Path $root 'installer\setup.cpp'

$cmd = "`"$vcvars`" >nul && rc /nologo /fo `"$resFile`" `"$rcFile`" && cl /nologo /O2 /EHsc /MT /utf-8 /Fo`"$objFile`" `"$cppFile`" `"$resFile`" /Fe`"$outExe`""
cmd.exe /c $cmd
if ($LASTEXITCODE -ne 0) { throw "MSVC compile failed ($LASTEXITCODE)" }

$mb = [math]::Round((Get-Item $outExe).Length / 1MB, 2)
Write-Host "Built offline installer: $outExe ($mb MB)"
