param([Parameter(Mandatory=$true)][string]$Tag)
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    $exe = (Resolve-Path 'bin\UPSCheck.exe').Path
    $version = [System.Reflection.AssemblyName]::GetAssemblyName($exe).Version
    if ($version.Revision -ne 0 -or $Tag -cne "v$($version.ToString(3))") {throw 'Release tag and file version must match'}
    if (([xml](Get-Content 'app.manifest' -Raw)).assembly.assemblyIdentity.version -ne $version.ToString()) {throw 'Manifest version mismatch'}
    $output = Join-Path (Get-Location) 'dist'
    New-Item -ItemType Directory -Force $output | Out-Null
    Copy-Item -LiteralPath $exe -Destination 'dist\UPSCheck.exe' -Force
    $hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
    $size = (Get-Item -LiteralPath $exe).Length
    $message = "UPSCheck-1" + [char]10 + $version.ToString() + [char]10 + $size + [char]10 + $hash
    $rsa = [System.Security.Cryptography.RSA]::Create()
    try {
        $keyBytes = [Convert]::FromBase64String($env:UPSCHECK_SIGNING_KEY)
        $env:UPSCHECK_SIGNING_KEY = $null
        $read = 0
        $rsa.ImportPkcs8PrivateKey($keyBytes,[ref]$read)
        if ($read -ne $keyBytes.Length -or $rsa.KeySize -ne 3072 -or $rsa.ToXmlString($false) -cne (Get-Content 'release\public.xml' -Raw).Trim()) {throw 'Signing identity mismatch'}
        $signed = $rsa.SignData([Text.Encoding]::ASCII.GetBytes($message),[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
        [IO.File]::WriteAllText((Join-Path $output 'UPSCheck.update'),($message + [char]10 + [Convert]::ToBase64String($signed)),[Text.Encoding]::ASCII)
    } finally {
        if ($keyBytes) {[Array]::Clear($keyBytes,0,$keyBytes.Length)}
        $rsa.Dispose()
    }
    Compress-Archive -LiteralPath 'bin\UPSCheck.exe','README.md' -DestinationPath 'dist\UPSCheck-Portable.zip' -Force
} finally { Pop-Location }
