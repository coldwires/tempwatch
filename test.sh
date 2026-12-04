#!/bin/bash
# tempwatch against pretend sensors. Throwaway: $TMPDIR/tempwatch-test. Nothing on the real
# desktop is touched: notify-send is a fake that records its calls.
set -u
T=${TMPDIR:-/tmp}/tempwatch-test; D=$(dirname "$(readlink -f "$0")")
rm -rf "$T"; mkdir -p "$T/fakebin"
ok() { echo "  ok   $*"; }; bad() { echo "  FAIL $*"; FAIL=1; }; FAIL=0
printf '#!/bin/sh\necho "$*" >> %s/notify-calls\necho 42\n' "$T" > "$T/fakebin/notify-send"; chmod +x "$T/fakebin/notify-send"
export TEMPWATCH_NOTIFY=$T/fakebin/notify-send

machine() {   # machine NAME DRIVER LABEL...: a hwmon tree, cpufreq and /proc/stat for one machine
  local m=$T/$1 drv=$2; shift 2; mkdir -p "$m/hwmon/hwmon0" "$m/hwmon/hwmon1" "$m/cpu/cpu0/cpufreq" "$m/cpu/cpu1/cpufreq"
  echo nvme > "$m/hwmon/hwmon0/name"; echo 30000 > "$m/hwmon/hwmon0/temp1_input"
  echo "$drv" > "$m/hwmon/hwmon1/name"; local i=1
  for l in "$@"; do echo "$l" > "$m/hwmon/hwmon1/temp${i}_label"; echo 50000 > "$m/hwmon/hwmon1/temp${i}_input"; i=$((i+1)); done
  echo 3000000 > "$m/cpu/cpu0/cpufreq/scaling_cur_freq"; echo 2000000 > "$m/cpu/cpu1/cpufreq/scaling_cur_freq"
  echo "cpu  100 0 100 800 0 0 0 0 0 0" > "$m/stat"
}
use() { export TEMPWATCH_HWMON=$T/$1/hwmon TEMPWATCH_CPUFREQ=$T/$1/cpu TEMPWATCH_PROC_STAT=$T/$1/stat TEMPWATCH_STATE=$T/$1/state; }
temp() { echo "$(( $2 * 1000 ))" > "$T/$1/hwmon/hwmon1/temp${3:-1}_input"; }
today() { echo "$TEMPWATCH_STATE/$(date +%F).csv"; }
wait_for() { for _ in $(seq 50); do eval "$1" 2>/dev/null && return 0; sleep 0.1; done; return 1; }

echo "1. picks the CPU sensor"
machine amd k10temp Tctl Tdie; use amd
temp amd 61 1; temp amd 55 2
out=$("$D/tempwatch" now)
[[ $out == "55 C (k10temp), 2500 MHz" ]] && ok "Tdie over Tctl and over the nvme sensor, mean clock: $out" || bad "now printed: $out"

echo "2. logs, warns once, logs the event"
mkdir -p "$TEMPWATCH_STATE"; touch -d '8 days ago' "$TEMPWATCH_STATE/2020-01-01.csv"; echo keep > "$TEMPWATCH_STATE/notes.csv"
"$D/tempwatch" run --interval 0.2 > "$T/amd.out" 2>&1 & P=$!
wait_for '[ -s "$(today)" ]' && ok "daily log written" || bad "no daily log"
[ ! -e "$TEMPWATCH_STATE/2020-01-01.csv" ] && [ -e "$TEMPWATCH_STATE/notes.csv" ] && ok "old daily log pruned, other files kept" || bad "prune: $(ls "$TEMPWATCH_STATE")"
[[ $(cat "$TEMPWATCH_STATE/danger") == 100 ]] && ok "AMD danger point 100, written for the tray" || bad "danger file: $(cat "$TEMPWATCH_STATE/danger" 2>&1)"
head -1 "$(today)" | grep -qx 'time,cpu_c,mhz,load_pct' && ok "log header" || bad "header: $(head -1 "$(today)")"
temp amd 101 2
wait_for 'grep -q ",over,101," "$TEMPWATCH_STATE/danger-events.csv" 2>/dev/null' && ok "over line at 101" || bad "no over line: $(cat "$TEMPWATCH_STATE/danger-events.csv" 2>&1)"
temp amd 103 2; sleep 0.6; temp amd 97 2; sleep 0.6
[[ $(grep -c . "$T/notify-calls") == 1 ]] && ok "one notification while hot, not one per reading" || bad "notify calls: $(cat "$T/notify-calls")"
grep -q -- '-u critical' "$T/notify-calls" && ok "critical urgency, so it stays until dismissed" || bad "urgency: $(cat "$T/notify-calls")"
! grep -q "back below" "$TEMPWATCH_STATE/danger-events.csv" && ok "97 is not back below yet (5 C under 100 needed)" || bad "closed too early"
temp amd 70 2
wait_for 'grep -q ",back below,70,103," "$TEMPWATCH_STATE/danger-events.csv"' && ok "back below with peak 103" || bad "events: $(cat "$TEMPWATCH_STATE/danger-events.csv")"

echo "3. the tray reads the log"
o=$(TEMPWATCH_TRAY_ONCE=1 "$D/tempwatch-tray")
[[ $o == "70|ok|CPU 70 C"* ]] && ok "70 is green: ${o%%$'\n'*}" || bad "tray: $o"
temp amd 92 2; sleep 0.6; o=$(TEMPWATCH_TRAY_ONCE=1 "$D/tempwatch-tray")
[[ $o == "92|warm|"* ]] && ok "92 is orange (warm from 90)" || bad "tray at 92: $o"
grep -q "Last danger event: .* back below" <<<"$o" && ok "tooltip names the last danger event" || bad "tooltip: $o"

echo "4. stopped while hot"
temp amd 102 2
wait_for 'tail -1 "$TEMPWATCH_STATE/danger-events.csv" | grep -q ",over,102,"' || bad "second over line missing"
kill $P; wait $P 2>/dev/null
"$D/tempwatch" run --interval 0.2 > /dev/null 2>&1 & P=$!
wait_for 'grep -q "stopped while over" "$TEMPWATCH_STATE/danger-events.csv"' && ok "the next start logs that it stopped while over" || bad "events: $(cat "$TEMPWATCH_STATE/danger-events.csv")"
kill $P; wait $P 2>/dev/null
printf '%s,50,1000,5\n' "$(date -d '-5 min' +%H:%M:%S)" >> "$(today)"
o=$(TEMPWATCH_TRAY_ONCE=1 "$D/tempwatch-tray")
[[ $o == "--|stale|"* ]] && ok "a log line 5 minutes old shows grey --" || bad "stale: $o"

echo "5. Intel"
machine intel coretemp "Package id 0" "Core 0"; use intel; temp intel 77 1
"$D/tempwatch" run --interval 0.2 > /dev/null 2>&1 & P=$!
wait_for '[ -s "$TEMPWATCH_STATE/danger" ]' && [[ $(cat "$TEMPWATCH_STATE/danger") == 90 ]] && ok "Intel danger point 90" || bad "intel danger: $(cat "$TEMPWATCH_STATE/danger" 2>&1)"
wait_for 'tail -1 "$(today)" | grep -q ",77,"' && ok "reads Package id 0" || bad "intel log: $(tail -1 "$(today)")"
kill $P; wait $P 2>/dev/null
"$D/tempwatch" run --danger 60 --interval 0.2 > "$T/intel.out" 2>&1 & P=$!
wait_for 'grep -q "danger at 60" "$T/intel.out"' && ok "--danger overrides the default" || bad "override: $(cat "$T/intel.out")"
kill $P; wait $P 2>/dev/null

echo "6. no sensor"
mkdir -p "$T/none/hwmon"; use none
"$D/tempwatch" now > "$T/none.out" 2>&1; rc=$?
[[ $rc != 0 ]] && grep -q "no CPU temperature sensor" "$T/none.out" && ok "says so and exits non-zero" || bad "rc $rc: $(cat "$T/none.out")"

[[ $FAIL == 0 ]] && echo "ALL PASSED" || echo "SOME FAILED"
rm -rf "$T"
