param(
    [string]$OutputFolder = 'bin',
    [string]$DotnetPath = 'dotnet',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$projectDir = $PSScriptRoot
$binDir = Join-Path $projectDir $OutputFolder
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'

New-Item -ItemType Directory -Force -Path $binDir | Out-Null

& $DotnetPath publish (Join-Path $projectDir 'KiWeave.csproj') `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    --output $binDir
if ($LASTEXITCODE -ne 0) { throw 'KiWeave WPF publish failed.' }

if (-not (Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework 4.x C# compiler is required to build the uninstaller.' }
$uninstallerReferences = @('/r:System.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll')
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /warn:4 "/win32manifest:$projectDir\app.manifest" "/win32icon:$projectDir\uninstall.ico" "/out:$binDir\UninstallKiWeave.exe" $uninstallerReferences "$projectDir\tools\UninstallKiWeave.cs"
if ($LASTEXITCODE -ne 0) { throw 'Uninstaller build failed.' }

Copy-Item -LiteralPath (Join-Path $projectDir 'LICENSE') -Destination (Join-Path $binDir 'LICENSE') -Force
Copy-Item -LiteralPath (Join-Path $projectDir 'NOTICE') -Destination (Join-Path $binDir 'NOTICE') -Force

if (-not $SkipTests) {
    $tests = Join-Path $projectDir 'archive\winforms\tests\Tests.cs'
    $legacySource = Join-Path $projectDir 'archive\winforms\src'
    if (Test-Path -LiteralPath $tests) {
        $sources = @(Get-ChildItem -LiteralPath $legacySource -Filter '*.cs' | ForEach-Object FullName)
        $sources += Join-Path $projectDir 'src\PublicBuildIdentity.cs'
        $references = @('/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll','/r:System.Security.dll')
        & $compiler /nologo /target:exe /platform:x64 /optimize+ /warn:4 /main:FunctionRowRemapper.Tests "/resource:$projectDir\app.ico,KiWeave.AppIcon" "/out:$binDir\KiWeave.Tests.exe" $references $sources $tests
        if ($LASTEXITCODE -ne 0) { throw 'Legacy compatibility test build failed.' }
        & "$binDir\KiWeave.Tests.exe"
        if ($LASTEXITCODE -ne 0) { throw 'Legacy compatibility tests failed.' }
    }
}

Write-Output "Built WPF application: $binDir\KiWeave.exe"
Write-Output "Built uninstaller: $binDir\UninstallKiWeave.exe"
