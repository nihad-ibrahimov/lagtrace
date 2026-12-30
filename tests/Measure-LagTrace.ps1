# Sample one existing LagTrace instance without changing its state or reading its history.
[CmdletBinding()]
param([ValidateRange(3,3600)][int]$Seconds=60,[int]$ProcessId=0)
$ErrorActionPreference='Stop'
$instances=@(Get-Process -Name LagTrace -ErrorAction SilentlyContinue)
if($ProcessId) { $instances=@($instances | Where-Object Id -eq $ProcessId) }
elseif($instances.Count -gt 1) {
    # The FPS and Smart Profiles workers use the same executable as the dashboard.
    $workers=@(Get-CimInstance Win32_Process -Filter "Name='LagTrace.exe'" | Where-Object { $_.ParentProcessId -in $instances.Id })
    $instances=@($instances | Where-Object Id -NotIn $workers.ProcessId)
}
if($instances.Count -ne 1) { throw 'Select a running LagTrace dashboard with -ProcessId.' }
$target=$instances[0]
$cores=[Environment]::ProcessorCount
if (-not ('LagTraceBench.Memory' -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
namespace LagTraceBench {
    public static class Memory {
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool K32GetProcessMemoryInfo(IntPtr h, [Out] ulong[] data, uint size);
        public static double PrivateMiB(IntPtr h) {
            // PROCESS_MEMORY_COUNTERS_EX2 on x64, PrivateWorkingSetSize at offset 80.
            if(IntPtr.Size!=8) return double.NaN;
            var counters=new ulong[12];
            if(!K32GetProcessMemoryInfo(h,counters,96) || counters[10]==0) return double.NaN;
            return counters[10]/1048576.0;
        }
    }
}
"@
}
$target.Refresh()
$start=$previous=$target.TotalProcessorTime.TotalSeconds
$timer=[Diagnostics.Stopwatch]::StartNew()
$last=0
$rows=for($i=0;$i -lt $Seconds;$i++) {
    Start-Sleep -Milliseconds 1000
    $target.Refresh()
    if ($target.HasExited) {throw 'LagTrace closed during the measurement.'}
    $now=$timer.Elapsed.TotalSeconds
    $total=$target.TotalProcessorTime.TotalSeconds
    [pscustomobject]@{
        CpuPercent=100*($total-$previous)/($cores*($now-$last))
        WorkingSetMiB=$target.WorkingSet64/1MB
        PrivateWorkingSetMiB=[LagTraceBench.Memory]::PrivateMiB($target.Handle)
        PrivateCommitMiB=$target.PrivateMemorySize64/1MB
    }
    $last=$now
    $previous=$total
}
function Get-LagTraceAverage([string]$Field) {
    [Math]::Round(($rows | Measure-Object -Property $Field -Average).Average,2)
}
[pscustomobject]@{
    Seconds=[Math]::Round($last,2)
    LogicalProcessors=$cores
    AverageCpuPercent=[Math]::Round(100*($total-$start)/($cores*$last),3)
    PeakOneSecondCpuPercent=[Math]::Round(($rows | Measure-Object CpuPercent -Maximum).Maximum,3)
    AveragePrivateWorkingSetMiB=Get-LagTraceAverage PrivateWorkingSetMiB
    AverageTotalWorkingSetMiB=Get-LagTraceAverage WorkingSetMiB
    AveragePrivateCommitMiB=Get-LagTraceAverage PrivateCommitMiB
}
