param(
    [string]$ExecutablePath = "SystemMonitoring\bin\Release\net8.0-windows\system-monitor.exe",
    [int]$DurationSeconds = 300,
    [double]$LimitMb = 100,
    [double]$AllowedGrowthMb = 15
)

$resolvedExecutable = (Resolve-Path -LiteralPath $ExecutablePath -ErrorAction Stop).Path
if ([System.IO.Path]::GetFileName($resolvedExecutable) -ne 'system-monitor.exe') {
    throw "Unexpected executable: $resolvedExecutable"
}

$previousSetting = $env:SYSTEM_MONITOR_DISABLE_AUTOSTART
$env:SYSTEM_MONITOR_DISABLE_AUTOSTART = '1'
$process = $null
try {
    $process = Start-Process -FilePath $resolvedExecutable -PassThru -WindowStyle Hidden
    $samples = [System.Collections.Generic.List[double]]::new()
    $elapsedSeconds = 0
    $nextSample = [Math]::Min(30, $DurationSeconds)
    while ($elapsedSeconds -lt $DurationSeconds) {
        $step = [Math]::Min(5, $DurationSeconds - $elapsedSeconds)
        Start-Sleep -Seconds $step
        $elapsedSeconds += $step
        if ($process.HasExited) {
            throw "system-monitor exited before the memory sample."
        }
        if ($elapsedSeconds -lt $nextSample -and $elapsedSeconds -lt $DurationSeconds) {
            continue
        }

        $counter = Get-Counter '\Process(system-monitor)\Working Set - Private' -ErrorAction Stop
        $sampleMb = [math]::Round($counter.CounterSamples[0].CookedValue / 1MB, 1)
        $samples.Add($sampleMb)
        Write-Output "Memory sample at ${elapsedSeconds}s: $sampleMb MB"
        $nextSample += 30
    }

    $privateWorkingSetMb = $samples[$samples.Count - 1]
    $peakMb = ($samples | Measure-Object -Maximum).Maximum
    $growthMb = [math]::Round($privateWorkingSetMb - $samples[0], 1)
    [pscustomobject]@{
        ProcessId = $process.Id
        DurationSeconds = $DurationSeconds
        PrivateWorkingSetMb = $privateWorkingSetMb
        PeakPrivateWorkingSetMb = $peakMb
        GrowthMb = $growthMb
        LimitMb = $LimitMb
        AllowedGrowthMb = $AllowedGrowthMb
        Passed = $peakMb -le $LimitMb -and $growthMb -le $AllowedGrowthMb
    }

    if ($peakMb -gt $LimitMb) {
        throw "Peak private working set $peakMb MB exceeds $LimitMb MB."
    }
    if ($growthMb -gt $AllowedGrowthMb) {
        throw "Private working set grew by $growthMb MB, exceeding $AllowedGrowthMb MB."
    }
}
finally {
    if ($process -and -not $process.HasExited) {
        $process.Kill()
        $process.WaitForExit(5000) | Out-Null
    }
    $env:SYSTEM_MONITOR_DISABLE_AUTOSTART = $previousSetting
}
