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
  printf 'processor\t: 0\nmodel name\t: %s\n' "${MODEL:-AMD Ryzen 7 5800H with Radeon Graphics}" > "$m/cpuinfo"
}
use() { export TEMPWATCH_HWMON=$T/$1/hwmon TEMPWATCH_CPUFREQ=$T/$1/cpu TEMPWATCH_PROC_STAT=$T/$1/stat \
               TEMPWATCH_STATE=$T/$1/state TEMPWATCH_RUN=$T/$1/run TEMPWATCH_CPUINFO=$T/$1/cpuinfo; }
danger_of() { "$D/tempwatch" run --interval 0.2 > "$T/$1.out" 2>&1 & local p=$!   # the start line, then stop
  wait_for 'grep -q "danger at" "$T/$1.out"'; kill $p; wait $p 2>/dev/null; grep -o 'danger at [^,]*' "$T/$1.out"; }
temp() { echo "$(( $2 * 1000 ))" > "$T/$1/hwmon/hwmon1/temp${3:-1}_input"; }
wait_for() { for _ in $(seq 50); do eval "$1" 2>/dev/null && return 0; sleep 0.1; done; return 1; }
EV() { echo "$TEMPWATCH_STATE/danger-events.csv"; }
tray() { TEMPWATCH_TRAY_ONCE=1 "$D/tempwatch-tray"; }

echo "1. picks the CPU sensor"
machine amd k10temp Tctl Tdie; use amd
temp amd 61 1; temp amd 55 2
out=$("$D/tempwatch" now)
[[ $out == "55 C (k10temp), 2500 MHz" ]] && ok "Tdie over Tctl and over the nvme sensor, mean clock: $out" || bad "now printed: $out"

echo "2. readings in memory, one warning once it lasts, the event logged"
export TEMPWATCH_SUSTAIN=1          # 30 s in real use
"$D/tempwatch" run --interval 0.2 > "$T/amd.out" 2>&1 & P=$!
wait_for 'grep -q ",55," "$TEMPWATCH_RUN/now"' && ok "latest reading in <run>/now" || bad "now file: $(cat "$TEMPWATCH_RUN/now" 2>&1)"
[[ $(cat "$TEMPWATCH_RUN/danger") == 100 ]] && ok "AMD danger point 100, written for the tray" || bad "danger file: $(cat "$TEMPWATCH_RUN/danger" 2>&1)"
[[ -z $(ls "$TEMPWATCH_STATE") ]] && ok "nothing on disk while all is well" || bad "state folder: $(ls "$TEMPWATCH_STATE")"
temp amd 101 2
wait_for 'grep -q ",over,101," "$(EV)"' && ok "a spike is logged at once" || bad "no over line: $(cat "$(EV)" 2>&1)"
temp amd 70 2
wait_for 'grep -q ",back below,70,101," "$(EV)"' && [ ! -s "$T/notify-calls" ] && ok "a spike shorter than the sustain time: logged, no notification" || bad "spike: $(cat "$T/notify-calls" 2>&1)"
temp amd 102 2
wait_for 'tail -1 "$(EV)" | grep -q ",over,102,"'; sleep 0.4
[ ! -s "$T/notify-calls" ] && ok "no notification before it has lasted" || bad "notified early: $(cat "$T/notify-calls")"
temp amd 103 2; sleep 1.2; temp amd 97 2; sleep 0.6
[[ $(grep -c . "$T/notify-calls") == 1 ]] && ok "one notification once it lasts, not one per reading" || bad "notify calls: $(cat "$T/notify-calls")"
grep -q -- '-u critical' "$T/notify-calls" && ok "critical urgency, so it stays until dismissed" || bad "urgency: $(cat "$T/notify-calls")"
tail -1 "$(EV)" | grep -q ",over,102," && ok "97 is not back below yet (5 C under 100 needed)" || bad "closed too early: $(tail -1 "$(EV)")"
temp amd 70 2
wait_for 'grep -q ",back below,70,103," "$(EV)"' && ok "back below with peak 103" || bad "events: $(cat "$(EV)")"
[[ $(ls "$TEMPWATCH_STATE") == danger-events.csv ]] && ok "only the danger log is kept" || bad "state folder: $(ls "$TEMPWATCH_STATE")"

echo "3. the tray"
o=$(tray); [[ $o == "70|ok|CPU 70 C"* ]] && ok "70 is green: ${o%%$'\n'*}" || bad "tray: $o"
temp amd 92 2; wait_for 'grep -q ",92," "$TEMPWATCH_RUN/now"'
o=$(tray); [[ $o == "92|warm|"* ]] && ok "92 is orange (warm from 90)" || bad "tray at 92: $o"
grep -q "Warns at 100 C. Last danger event: .* back below" <<<"$o" && ok "tooltip has the danger point and the last event" || bad "tooltip: $o"

echo "4. stopped while hot"
temp amd 102 2
wait_for 'tail -1 "$(EV)" | grep -q ",over,102,"' || bad "second over line missing"
kill $P; wait $P 2>/dev/null
"$D/tempwatch" run --interval 0.2 > /dev/null 2>&1 & P=$!
wait_for 'grep -q "stopped while over" "$(EV)"' && ok "the next start logs that it stopped while over" || bad "events: $(cat "$(EV)")"
kill $P; wait $P 2>/dev/null
echo "$(( $(date +%s) - 30 )),50,1000,5" > "$TEMPWATCH_RUN/now"
o=$(tray); [[ $o == "--|stale|"* ]] && ok "a reading 30 s old shows grey --" || bad "stale: $o"
rm "$TEMPWATCH_RUN/now"; o=$(tray); [[ $o == "--|stale|"* ]] && ok "no reading at all shows grey --" || bad "missing: $o"

echo "5. the danger point by model"
MODEL="AMD Ryzen 9 3950X 16-Core Processor" machine desk k10temp Tctl; use desk
[[ $(danger_of desk) == "danger at 90 C (AMD Ryzen 9 3950X 16-Core Processor throttles at 95 C)" ]] && ok "3950X: 5 under its 95" || bad "3950X: $(danger_of desk)"
MODEL="AMD Ryzen 7 5800X3D 8-Core Processor" machine x3d k10temp Tctl; use x3d
[[ $(danger_of x3d) == *"danger at 84 C"* ]] && ok "5800X3D: 5 under its 89" || bad "5800X3D: $(danger_of x3d)"
TEMPWATCH_TJMAX=$T/missing machine notable k10temp Tctl; use notable
[[ $(TEMPWATCH_TJMAX=$T/missing danger_of notable) == "danger at 90 C (throttle point unknown)" ]] && ok "no table: 90" || bad "no table: $(TEMPWATCH_TJMAX=$T/missing danger_of notable)"

echo "6. Intel"
machine intel coretemp "Package id 0" "Core 0"; use intel; temp intel 77 1
echo 100000 > "$T/intel/hwmon/hwmon1/temp1_crit"
[[ $(danger_of intel) == "danger at 95 C (the chip throttles at 100 C)" ]] && ok "5 under the chip's own 100 (tempN_crit), as on AMD" || bad "intel crit: $(danger_of intel)"
echo 105000 > "$T/intel/hwmon/hwmon1/temp1_crit"
[[ $(danger_of intel) == *"danger at 100 C"* ]] && ok "a chip that throttles at 105 warns at 100" || bad "intel 105: $(danger_of intel)"
rm "$T/intel/hwmon/hwmon1/temp1_crit"
[[ $(danger_of intel) == *"danger at 90 C (throttle point unknown)"* ]] && ok "no tempN_crit: 90" || bad "intel no crit: $(danger_of intel)"
"$D/tempwatch" run --interval 0.2 > /dev/null 2>&1 & P=$!
wait_for '[ -s "$TEMPWATCH_RUN/danger" ]' && [[ $(cat "$TEMPWATCH_RUN/danger") == 90 ]] && ok "Intel danger point 90 written for the tray" || bad "intel danger: $(cat "$TEMPWATCH_RUN/danger" 2>&1)"
wait_for 'grep -q ",77," "$TEMPWATCH_RUN/now"' && ok "reads Package id 0" || bad "intel now: $(cat "$TEMPWATCH_RUN/now" 2>&1)"
kill $P; wait $P 2>/dev/null
"$D/tempwatch" run --danger 60 --interval 0.2 > "$T/intel.out" 2>&1 & P=$!
wait_for 'grep -q "danger at 60 C" "$T/intel.out"' && ok "--danger overrides the default" || bad "override: $(cat "$T/intel.out")"
kill $P; wait $P 2>/dev/null
grep -q "every 2 s" <<<"$("$D/tempwatch" run --help; timeout 1 "$D/tempwatch" run 2>&1)" && ok "every 2 s by default" || bad "default interval"

echo "7. no sensor"
mkdir -p "$T/none/hwmon"; use none
"$D/tempwatch" now > "$T/none.out" 2>&1; rc=$?
[[ $rc != 0 ]] && grep -q "no CPU temperature sensor" "$T/none.out" && ok "says so and exits non-zero" || bad "rc $rc: $(cat "$T/none.out")"

[[ $FAIL == 0 ]] && echo "ALL PASSED" || echo "SOME FAILED"
rm -rf "$T"
