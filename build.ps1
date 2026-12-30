param([switch]$Tests,[switch]$Package,[switch]$Probe)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
    $compiler = Join-Path $framework 'csc.exe'
    New-Item -ItemType Directory -Force bin | Out-Null
    $refs = 'WindowsBase','PresentationCore','PresentationFramework' | ForEach-Object { "/reference:$framework\WPF\$_.dll" }
    $options = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/reference:System.Xaml.dll','/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll',
        '/resource:src\Main.xaml,Main.xaml','/resource:release\public.xml,release.public.xml','/win32manifest:app.manifest') + $refs
    & .\icon.ps1
    $options += '/win32icon:bin\UPSCheck.ico'
    & $compiler @options /target:winexe /out:bin\UPSCheck.exe src\*.cs
    if ($LASTEXITCODE) {throw 'Build failed'}
    if ($Tests) {
        & $compiler @options /target:exe /main:Tests /out:bin\Tests.exe src\*.cs tests\*.cs
        if ($LASTEXITCODE) {throw 'Test build failed'}
        & .\bin\Tests.exe
        if ($LASTEXITCODE) {throw 'Tests failed'}
    }
    if ($Probe) {
        & $compiler @options /target:exe /main:Probe /out:bin\Probe.exe src\*.cs tests\Probe.cs
        if ($LASTEXITCODE) {throw 'Probe build failed'}
    }
    if ($Package) {
        New-Item -ItemType Directory -Force dist | Out-Null
        $version = [System.Diagnostics.FileVersionInfo]::GetVersionInfo((Resolve-Path 'bin\UPSCheck.exe')).FileVersion
        Copy-Item -LiteralPath 'bin\UPSCheck.exe' -Destination "dist\UPSCheck-$version.exe" -Force
        Compress-Archive -LiteralPath 'bin\UPSCheck.exe','README.md' -DestinationPath 'dist\UPSCheck-Portable.zip' -Force
    }
} finally { Pop-Location }
