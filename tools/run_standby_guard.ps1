# The standby guard of run_autotest.ps1 (the relay, 2026-12-02: vc14 run 3 froze for 68 min when the lid closed at 00:26; a
# game in Modern Standby runs on with fake frames, memory note lid-standby). A run does not claim the game within -QuietMinutes
# of the machine entering Modern Standby (Kernel-Power 506), and a run that a 506 falls inside is VOID.
# Dot-sourced by run_autotest.ps1; tests: tools/tests/test_standby_guard.ps1 (pure functions; Get-StandbyEvents reads the log).

# Kernel-Power 506 / 507 (entering / leaving Modern Standby) since $since, oldest first, as {Time, Reason}. Either one inside a run
# means the machine slept in it. Empty when the log can't be read.
function Get-StandbyEvents([datetime]$since) {
    try {
        # 506 entering, 507 leaving: (12-02 07:00-07:55, vc15 things run) the machine slept 55 min and logged only the 507 at its end
        $ev = Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-Kernel-Power'; Id = 506, 507; StartTime = $since } -ErrorAction Stop
    } catch { return @() }
    return @($ev | Sort-Object TimeCreated | ForEach-Object {
        $r = ''; $m = [regex]::Match([string]$_.Message, 'Reason:\s*([^\r\n]+)'); if ($m.Success) { $r = $m.Groups[1].Value.Trim().TrimEnd('.') }
        [pscustomobject]@{ Time = $_.TimeCreated; Reason = $r }
    })
}

# Before the claim: '' when the machine has been awake for $quietMinutes, else why this run waits.
function Get-StandbyWait($events, [datetime]$now, [int]$quietMinutes = 15) {
    $last = @($events | Where-Object { $_.Time -le $now -and $_.Time -gt $now.AddMinutes(-$quietMinutes) } | Sort-Object Time | Select-Object -Last 1)
    if (-not $last.Count) { return '' }
    $free = $last[0].Time.AddMinutes($quietMinutes)
    return ("standby guard: the machine entered Modern Standby at {0:HH:mm:ss} (reason {1}); not claiming until {2:HH:mm:ss} ({3} min awake)" -f $last[0].Time, $(if ($last[0].Reason) { $last[0].Reason } else { '?' }), $free, $quietMinutes)
}

# After the run: a VOID line when standby fell inside [$from, $to], else ''.
function Get-StandbyVoid($events, [datetime]$from, [datetime]$to) {
    $in = @($events | Where-Object { $_.Time -ge $from -and $_.Time -le $to } | Sort-Object Time)
    if (-not $in.Count) { return '' }
    $what = ($in | Select-Object -First 3 | ForEach-Object { "{0:HH:mm:ss}{1}" -f $_.Time, $(if ($_.Reason) { " ($($_.Reason))" } else { '' }) }) -join ', '
    return "VOID: standby guard: the machine was in Modern Standby during the run ($($in.Count) Kernel-Power 506/507 events: $what); its frames and timings are not real (lid closed?)"
}
