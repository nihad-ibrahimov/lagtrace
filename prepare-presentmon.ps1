$ErrorActionPreference = 'Stop'
$folder = Join-Path $PSScriptRoot 'artifacts/pm'
New-Item -ItemType Directory -Force -Path $folder | Out-Null
$name = 'PresentMon-2.6.1-x64.exe'
$target = Join-Path $folder $name
$hash = '809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A'
if ((Test-Path -LiteralPath $target) -and (Get-FileHash -LiteralPath $target).Hash -eq $hash) { return }
$temp = Join-Path $folder "$name.download"
Invoke-WebRequest -Uri "https://github.com/GameTechDev/PresentMon/releases/download/v2.6.1/$name" -OutFile $temp
if ((Get-FileHash -LiteralPath $temp).Hash -ne $hash) { throw 'PresentMon checksum mismatch.' }
Move-Item -LiteralPath $temp -Destination $target -Force
