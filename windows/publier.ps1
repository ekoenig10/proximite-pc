# Publication : un seul ProximitePC.exe, autonome (runtime inclus), win-x64.
# Usage : .\publier.ps1            -> .\publish\ProximitePC.exe
$ErrorActionPreference = 'Stop'
$env:PATH = "$env:LOCALAPPDATA\dotnet;$env:PATH"
Set-Location $PSScriptRoot

dotnet test ProximitePC.Tests\ProximitePC.Tests.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw "Les tests ont echoue : publication annulee." }

dotnet publish ProximitePC\ProximitePC.csproj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:DebugSymbols=false `
    -o .\publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish a echoue." }

Get-Item .\publish\ProximitePC.exe | Select-Object FullName, @{n = 'Mo'; e = { [math]::Round($_.Length / 1MB, 1) } }
(Get-FileHash .\publish\ProximitePC.exe -Algorithm SHA256).Hash
