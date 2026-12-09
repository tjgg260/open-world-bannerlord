# The mode word must lead the -Mode line (dot-sourced by tools/run_autotest.ps1; tests: tools/tests/test_mode_guard.ps1).
# The game takes the line's FIRST word as the mode (src/AutoTest.cs: Mode = the text up to the first space) and the rest as
# arguments. R-158's compat run 20261202_170227 began "set:compat_aiinfluence_bridge=1 ... livingnew town_V1 1 play:...": the mode
# became the set: word, livingnew was never seen, the game ran the default custom-battle walk and the run was void (12-02).
# Refused before any ticket is written, with the line in the right order.

function Get-ModeWordRefusal([string]$Mode) {
    if ($null -eq $Mode) { return '' }
    $words = @($Mode.Trim() -split '\s+' | Where-Object { $_ -ne '' })
    if ($words.Count -eq 0) { return '' }   # (the game trims the line: leading spaces are harmless)
    if ($words[0] -notmatch '^(?i)set:') { return '' }
    $sets = @($words | Where-Object { $_ -match '^(?i)set:' })
    $rest = @($words | Where-Object { $_ -notmatch '^(?i)set:' })
    if ($rest.Count -eq 0) {
        return "-Mode has only set: words and no mode word ('$($words[0])' would be read as the mode). Not queuing; put the mode word first, e.g. -Mode `"walk $($sets -join ' ')`""
    }
    $fixed = (@($rest) + @($sets)) -join ' '
    return "-Mode starts with a set: word ('$($words[0])'): the game takes the first word as the mode, so '$($rest[0])' would never run (R-158 run 20261202_170227 was void this way). Not queuing; the mode word must lead, e.g. -Mode `"$fixed`""
}
