# Local Windows regression run. -Live adds physical sensors, network probes and the longer game trace.
[CmdletBinding()]
param([switch]$Live,[string]$Blender,[switch]$Publish)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if($Blender){ $Blender=(Get-Item -LiteralPath $Blender).FullName }
    $version=([xml](Get-Content -Raw LagTrace.csproj)).Project.PropertyGroup.Version
    $out=New-Item -ItemType Directory -Path ("artifacts/e2e-"+(Get-Date -Format 'yyyyMMdd-HHmmss'))
    $exe=Join-Path $PSScriptRoot 'bin\Release\net10.0-windows\Tests.exe'
    $results=[System.Collections.Generic.List[object]]::new()
    function Invoke-LagTraceCheck([string]$Label,[string[]]$Parameters) {
        $log=Join-Path $out.FullName "$Label.log"
        $timer=[Diagnostics.Stopwatch]::StartNew()
        & $exe @Parameters *> $log
        $code=$LASTEXITCODE
        $detail=Get-Content -LiteralPath $log -Raw
        $state=if($code -ne 0){'FAIL'}elseif($detail -match 'Windows denied frame tracing|Shortcut unavailable'){ 'LIMITED' }else{'PASS'}
        $results.Add([pscustomobject]@{Suite=$Label;Status=$state;ExitCode=$code;Seconds=[Math]::Round($timer.Elapsed.TotalSeconds,2)})
        $results|Export-Csv (Join-Path $out.FullName 'results.csv')
        Write-Host "$state  $Label"
        if($code -ne 0){Get-Content -LiteralPath $log -First 12}
    }
    Write-Host "LagTrace $version - $($out.FullName)"
    dotnet build tests/Tests.csproj -c Release
    if($LASTEXITCODE -ne 0){throw 'Build failed'}
    Invoke-LagTraceCheck 'core' @()
    Invoke-LagTraceCheck 'radeon-sim' @('--radeon-sim')
    Invoke-LagTraceCheck 'black-box' @('--black-box')
    Invoke-LagTraceCheck 'integration' @('--integration')
    $profileArgs=@('--profiles')
    if($Blender){ $profileArgs+=$Blender }
    Invoke-LagTraceCheck 'profiles' $profileArgs
    Invoke-LagTraceCheck 'game-auto' @('--game-auto')
    if($Live) {
        Invoke-LagTraceCheck 'game-network' @('--game-auto','--internet-live')
        foreach($suite in 'thermal-device','activity-device','internet-device','tools','insights','game-device') {
            Invoke-LagTraceCheck $suite @("--$suite")
        }
    }
    Invoke-LagTraceCheck 'software-memory' @('--footprint','--software')
    Invoke-LagTraceCheck 'ui-bench' @('--bench')
    $results | Format-Table | Out-Host
    if($results.Status -contains 'FAIL'){throw 'At least one check failed. See the logs beside results.csv.'}
    if($Publish) {
        $dir="publish/v$version"
        dotnet publish LagTrace.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -o $dir
        if($LASTEXITCODE -ne 0){throw 'Publish failed'}
        $app=Get-Item (Join-Path $dir LagTrace.exe)
        if($app.VersionInfo.ProductVersion.Split('+')[0] -ne $version){throw 'Unexpected executable version'}
        $start=[Diagnostics.ProcessStartInfo]::new($app.FullName,'--profile-worker')
        $start.CreateNoWindow=$true
        $start.UseShellExecute=$false
        $start.RedirectStandardInput=$true
        $start.RedirectStandardOutput=$true
        $worker=[Diagnostics.Process]::Start($start)
        try {
            $worker.StandardInput.WriteLine('{"Rules":[],"Manual":[],"Suggested":[]}')
            $worker.StandardInput.Close()
            if(!$worker.WaitForExit(25000)){ $worker.Kill();throw 'Profile worker timed out' }
            $response=$worker.StandardOutput.ReadToEnd()
            $result=$response|ConvertFrom-Json
            if($worker.ExitCode -ne 0 -or $result.Changed -ne 0 -or $result.Active.Count){throw 'Packaged worker check failed'}
            $response | Set-Content (Join-Path $out.FullName 'packaged-worker.json')
            (Get-FileHash $app.FullName).Hash | Set-Content (Join-Path $out.FullName 'package.sha256')
            Write-Host 'PASS  Packaged worker round trip'
        } finally {$worker.Dispose()}
    }
} finally {Pop-Location}
