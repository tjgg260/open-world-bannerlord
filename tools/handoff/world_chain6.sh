#!/bin/bash
SP=/c/Users/tjgg2/AppData/Local/Temp/claude/C--Users-tjgg2-Openworldbannerlord--claude-worktrees-unruffled-wu-e19816/4e2b7657-c59a-4ca1-be08-0cdadadf399b/scratchpad
SPW=$(cygpath -w $SP)
RUN='C:\Users\tjgg2\Openworldbannerlord\tools\run_autotest.ps1'
PROJ='C:\Users\tjgg2\Openworldbannerlord\.claude\worktrees\unruffled-wu-e19816\CalradiaWorldEngine\CalradiaWorldEngine.csproj'
SCR="/c/Program Files (x86)/Steam/steamapps/common/Mount & Blade II Bannerlord/Modules/CalradiaWorldEngine/screens"
while powershell -NoProfile -Command "if (Get-Process -Id 36448 -ErrorAction SilentlyContinue) { exit 0 } else { exit 1 }"; do sleep 10; done
mkdir -p $SP/leftovers; cp "$SCR"/snap_[0-5].png "$SCR"/snapo_[0-5].png $SP/leftovers/ 2>/dev/null
grep -a -E "snaps [0-9]|floating|saved logs|not starting|CRASH" $SP/leftovers.log | cut -c1-2500
echo "$(date +%T) build queued"
taskkill //F //IM AWGameLibrary.UCSubAgent.exe >/dev/null 2>&1
powershell -NoProfile -ExecutionPolicy Bypass -File "$SPW\build_full_world.ps1" -Scene cwe_naval_full -Stream -Default -Hideouts -Water -Rivers -Roadside -RoadDecals -LetFinish 0 -Extra '--wilderness|--water-fill|--custom-assets|cwe_watchtower_a,25400,25440,20;cwe_inn_vlandia,25360,25470,200;cwe_watchtower_vlandia,25420,25400,35|--mem-profile|C:\Users\tjgg2\AppData\Local\Temp\cwe_runs\build_mem_naval_full6' > $SP/full_build_run19.log 2>&1
tail -12 $SP/full_build_run19.log
grep -a -E "water fill|settlement ground: [0-9]|far stand|native ground: allocation" $SP/build_cwe_naval_full.log | cut -c1-300
grep -a "gates," $SP/gates_cwe_naval_full.log
if grep -q "build ok: True" $SP/full_build_run19.log; then
  A="livingnew town_EN1 1 snaps:25314.2,25684.4,217;25314.5,25659.9,101;25423.4,25378.7,187;25430.7,25352.5,132;25462.9,25494.4,57;25425.7,25706.2,6;25491.6,25566.7,256;25478.1,25526.7,101;25534.8,25502.1,128;25437,25680,0"
  powershell -NoProfile -ExecutionPolicy Bypass -File "$RUN" -Naval -Project "$PROJ" -Mode "$A" -TimeoutSeconds 1200 > $SP/after3.log 2>&1
  grep -a -E "snaps [0-9]|floating|water streamer: plane|saved logs|not starting|CRASH" $SP/after3.log | cut -c1-2500
  mkdir -p $SP/after3; cp "$SCR"/snap_[0-9].png "$SCR"/snapo_[0-9].png $SP/after3/ 2>/dev/null
fi
echo "$(date +%T) ride queued"
powershell -NoProfile -ExecutionPolicy Bypass -File "$RUN" -Naval -Project "$PROJ" -Mode "livingnew town_EN1 1 roadride:13,1500" -TimeoutSeconds 2700 > $SP/ride.log 2>&1
grep -a -E "roadride|flora stream|saved logs|not starting|CRASH|STALL|AUTOTEST" $SP/ride.log | cut -c1-600
echo "$(date +%T) chain6 done"
