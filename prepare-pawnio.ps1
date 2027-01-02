$ErrorActionPreference = 'Stop'
$folder = Join-Path $PSScriptRoot 'artifacts/pawn'
New-Item -ItemType Directory -Force -Path $folder | Out-Null
$target = Join-Path $folder 'PawnIO_setup.exe'
$hash = '1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032'
function Test-LagTracePawnPackage([string]$Path) {
    if (!(Test-Path -LiteralPath $Path -PathType Leaf) -or (Get-FileHash -LiteralPath $Path).Hash -ne $hash) { return $false }
    $sig = Get-AuthenticodeSignature -LiteralPath $Path
    return ($sig.Status -eq 'Valid' -and $sig.SignerCertificate.GetNameInfo('SimpleName', $false) -eq 'namazso.eu')
}
if (!(Test-LagTracePawnPackage $target)) {
    $temp = Join-Path $folder ("download-" + [guid]::NewGuid() + ".exe")
    try {
        Invoke-WebRequest -Uri 'https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe' -OutFile $temp
        if (!(Test-LagTracePawnPackage $temp)) { throw 'PawnIO checksum or publisher verification failed.' }
        Move-Item -LiteralPath $temp -Destination $target -Force
    } finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    }
}
Write-Host 'Verified official PawnIO 2.2.0 installer (SHA-256 and Authenticode).'
