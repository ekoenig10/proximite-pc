# Construit la DLL fournisseur + harnais (MSVC si dispo, sinon llvm-mingw).
# Usage : .\build-cpp.ps1 [-Configuration Release] [-Platform x64]
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [ValidateSet('x64')]
    [string]$Platform = 'x64',
    [string]$Version = '1.7.1'
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
$Out = Join-Path $Root 'out'
New-Item -ItemType Directory -Force -Path $Out | Out-Null

$Inc = Join-Path $Root 'src\provider\include'
$Src = @(
    (Join-Path $Root 'src\provider\dllmain.cpp'),
    (Join-Path $Root 'src\provider\px_common.cpp'),
    (Join-Path $Root 'src\provider\provider.cpp')
)
$Def = Join-Path $Root 'src\provider\provider.def'
$Dll = Join-Path $Out 'ProximiteDeverrouillageProvider.dll'
$Harness = Join-Path $Out 'ProviderHarness.exe'
$Rc = Join-Path $Out 'provider.rc'
$Res = Join-Path $Out 'provider.res'

$verParts = $Version.Split('.')
while ($verParts.Count -lt 4) { $verParts += '0' }
$fileVer = ($verParts[0..3] -join ',')

function Find-VcVars {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path $vswhere)) {
        $vswhere = Join-Path $env:ProgramFiles 'Microsoft Visual Studio\Installer\vswhere.exe'
    }
    if (-not (Test-Path $vswhere)) { return $null }
    $install = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (-not $install) { return $null }
    $vcvars = Join-Path $install 'VC\Auxiliary\Build\vcvars64.bat'
    if (Test-Path $vcvars) { return $vcvars }
    return $null
}

function Write-ProviderRc {
    @"
1 VERSIONINFO
FILEVERSION $fileVer
PRODUCTVERSION $fileVer
FILEFLAGSMASK 0x3fL
FILEFLAGS 0x0L
FILEOS 0x40004L
FILETYPE 0x2L
FILESUBTYPE 0x0L
BEGIN
  BLOCK "StringFileInfo"
  BEGIN
    BLOCK "040C04B0"
    BEGIN
      VALUE "CompanyName", "Enzo Koenig"
      VALUE "FileDescription", "ProximitePC Credential Provider"
      VALUE "FileVersion", "$Version"
      VALUE "InternalName", "ProximiteDeverrouillageProvider"
      VALUE "LegalCopyright", "Enzo Koenig"
      VALUE "OriginalFilename", "ProximiteDeverrouillageProvider.dll"
      VALUE "ProductName", "ProximitePC"
      VALUE "ProductVersion", "$Version"
    END
  END
  BLOCK "VarFileInfo"
  BEGIN
    VALUE "Translation", 0x40C, 1200
  END
END
"@ | Set-Content -Path $Rc -Encoding ASCII
}

function Invoke-ClDirect {
    Write-ProviderRc
    Write-Host "MSVC direct (cl déjà dans le PATH)"
    & rc /nologo /fo "$Res" "$Rc"
    if ($LASTEXITCODE -ne 0) { throw "rc failed ($LASTEXITCODE)" }
    $clArgs = @(
        '/nologo', '/std:c++17', '/EHsc', '/O2', '/DNDEBUG', '/DUNICODE', '/D_UNICODE', '/DWIN32_LEAN_AND_MEAN',
        "/I$Inc", '/LD'
    ) + $Src + @(
        "/Fe$Dll", "/Fo$Out\", '/link', "/DEF:$Def", "$Res",
        'bcrypt.lib', 'crypt32.lib', 'advapi32.lib', 'ole32.lib', 'oleaut32.lib', 'ncrypt.lib', 'uuid.lib', 'user32.lib'
    )
    & cl @clArgs
    if ($LASTEXITCODE -ne 0) { throw "cl DLL failed ($LASTEXITCODE)" }
    $harnessSrc = Join-Path $Root 'src\harness\main.cpp'
    & cl /nologo /std:c++17 /EHsc /O2 /DNDEBUG /DUNICODE /D_UNICODE /DWIN32_LEAN_AND_MEAN `
        "/I$Inc" "/Fe$Harness" "/Fo$Out\harness-" $harnessSrc /link ole32.lib advapi32.lib uuid.lib user32.lib
    if ($LASTEXITCODE -ne 0) { throw "cl harness failed ($LASTEXITCODE)" }
}

function Build-WithMsvc([string]$vcvars) {
    Write-Host "MSVC via $vcvars"
    Write-ProviderRc
    $srcList = ($Src | ForEach-Object { "`"$_`"" }) -join ' '
    # echo off + redirection : évite toute attente interactive ; vcvars non interactif.
    $cmd = @"
@echo off
set VSCMD_SKIP_SENDTELEMETRY=1
call `"$vcvars`" >nul 2>nul
if errorlevel 1 exit /b 1
rc /nologo /fo `"$Res`" `"$Rc`"
if errorlevel 1 exit /b 1
cl /nologo /std:c++17 /EHsc /O2 /DNDEBUG /DUNICODE /D_UNICODE /DWIN32_LEAN_AND_MEAN /I`"$Inc`" /LD $srcList /Fe`"$Dll`" /Fo`"$Out\\`" /link /DEF:`"$Def`" `"$Res`" bcrypt.lib crypt32.lib advapi32.lib ole32.lib oleaut32.lib ncrypt.lib uuid.lib user32.lib
if errorlevel 1 exit /b 1
cl /nologo /std:c++17 /EHsc /O2 /DNDEBUG /DUNICODE /D_UNICODE /DWIN32_LEAN_AND_MEAN /I`"$Inc`" /Fe`"$Harness`" /Fo`"$Out\\harness-`" `"$(Join-Path $Root 'src\harness\main.cpp')`" /link ole32.lib advapi32.lib uuid.lib user32.lib
exit /b %ERRORLEVEL%
"@
    $bat = Join-Path $Out '_build-msvc.bat'
    Set-Content -Path $bat -Value $cmd -Encoding ASCII
    $p = Start-Process -FilePath 'cmd.exe' -ArgumentList '/d', '/c', "`"$bat`"" -Wait -PassThru -NoNewWindow
    if ($p.ExitCode -ne 0) { throw "MSVC build failed ($($p.ExitCode))" }
}

function Build-WithMingw {
    $Clang = 'C:\Users\e.koenig\Outils-Dev\llvm-mingw-20251216-ucrt-x86_64\bin\clang++.exe'
    if (-not (Test-Path $Clang)) {
        $cmd = Get-Command clang++ -ErrorAction SilentlyContinue
        if ($cmd) { $Clang = $cmd.Source }
    }
    if (-not $Clang -or -not (Test-Path $Clang)) {
        throw "Ni MSVC ni clang++ (llvm-mingw) disponibles."
    }
    Write-Host "llvm-mingw : $Clang"
    $CommonFlags = @(
        '-std=c++17', '-O2', '-DUNICODE', '-D_UNICODE', '-DWIN32_LEAN_AND_MEAN',
        "-I$Inc", '-static', '-static-libgcc', '-static-libstdc++'
    )
    & $Clang @CommonFlags -shared -o $Dll $Src $Def -lbcrypt -lcrypt32 -ladvapi32 -lole32 -loleaut32 -lncrypt -luuid -luser32
    if ($LASTEXITCODE -ne 0) { throw "DLL mingw build failed" }
    & $Clang @CommonFlags -municode -o $Harness (Join-Path $Root 'src\harness\main.cpp') -lole32 -ladvapi32 -luuid -luser32
    if ($LASTEXITCODE -ne 0) { throw "Harness mingw build failed" }
}

$clCmd = Get-Command cl -ErrorAction SilentlyContinue
if ($clCmd) {
    Invoke-ClDirect
}
else {
    $vcvars = Find-VcVars
    if ($vcvars) { Build-WithMsvc $vcvars } else { Build-WithMingw }
}

if (-not (Test-Path $Dll)) { throw "DLL absente après build : $Dll" }
$hash = (Get-FileHash -Algorithm SHA256 $Dll).Hash.ToLowerInvariant()
Set-Content -Path "$Dll.sha256" -Value $hash -Encoding ASCII

$genDir = Join-Path $Root 'generated'
New-Item -ItemType Directory -Force -Path $genDir | Out-Null
$cs = @"
// Généré par tools/build-cpp — ne pas éditer à la main.
namespace ProximitePC.Services.Deverrouillage;

internal static class EmbeddedModuleMetadata
{
    public const string Version = "$Version";
    public const string Sha256Hex = "$hash";
    public const string ResourceName = "ProximitePC.Embedded.ProximiteDeverrouillageProvider.dll";
    public const string FileName = "ProximiteDeverrouillageProvider.dll";
}
"@
Set-Content -Path (Join-Path $genDir 'EmbeddedModuleMetadata.g.cs') -Value $cs -Encoding UTF8

Write-Host "OK DLL=$Dll"
Write-Host "SHA256=$hash"
Write-Host "Harness=$Harness"
Write-Host "Metadata=$(Join-Path $genDir 'EmbeddedModuleMetadata.g.cs')"
