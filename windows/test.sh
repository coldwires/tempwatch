#!/bin/bash
# Builds both Windows exes (with warnings as errors) and runs the OS-free tests. Runs on Linux or
# Windows (Git Bash). Output in $BUILDS/tempwatch/windows. The parts that need the PawnIO driver and
# a desktop are checked on a real machine: see the README.
set -u
D=$(dirname "$(readlink -f "$0")")
: "${BUILDS:?set BUILDS}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
fail=0
for p in tempwatch tempwatch-tray; do
  if dotnet build "$D/$p.csproj" -c Release -nologo -v q > "$BUILDS/tempwatch-$p-build.log" 2>&1; then
    echo "  ok   $p.exe builds with no warnings"
  else
    echo "  FAIL $p.exe: $(grep -E 'error|warning' "$BUILDS/tempwatch-$p-build.log" | head -5)"; fail=1
  fi
  rm -f "$BUILDS/tempwatch-$p-build.log"
done
out=$(dotnet run --project "$D/tests/tests.csproj" -c Release 2>&1); echo "$out" | grep -v '^$'
[[ $(tail -1 <<<"$out") == "ALL PASSED" ]] || fail=1
[[ $fail == 0 ]] && echo "ALL PASSED" || echo "SOME FAILED"
