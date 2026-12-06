# tempwatch

The CPU temperature as a number in the system tray, and a warning that stays on screen until you
dismiss it when the CPU gets close to the temperature it throttles at. For Linux and Windows.

It is a notifier, not a monitoring suite: one number, one warning, and a short log of the times
it got dangerous. Readings are kept in memory and nothing else is written to disk unless you ask
for a daily log.

## The danger point

Each chip has a temperature it throttles at (Tjmax). tempwatch warns 5 C under it:

- **Intel**: the throttle point the chip reports itself (Linux: coretemp's `tempN_crit`,
  Windows: MSR 0x1A2). An i7-8550U (100 C) warns at 95 C.
- **AMD**: the throttle point of its model, looked up by name in
  [`amd-tjmax.txt`](amd-tjmax.txt), since AMD chips do not report it. A Ryzen 7 5800H (105 C)
  warns at 100 C, a Ryzen 9 3950X (95 C) at 90 C.
- **Unknown**: 90 C.

`--danger C` sets it yourself. The margin is small on purpose: laptop chips of both makes run in
the 80s and 90s under heavy load by design, and a warning that fires during normal work gets
ignored.

A danger event starts when the temperature reaches the danger point and ends once it is 5 C
under it, so a reading that hovers around the line is one event. Every event is logged at once,
with its peak and how long it lasted (`danger-events.csv`). The warning on screen waits until an
event has lasted 30 s: a short boost spike to the line is normal, half a minute there means the
cooling is not keeping up. An "over" line with nothing after it means tempwatch stopped while
the CPU was hot: a hang, a crash or a power cut.

The tray number is green, orange from 10 C under the danger point, red at it, and a grey `--`
when the watcher is not running.

## Linux

`linux/`: Python 3 and, for the tray, PySide6. It reads the kernel's hwmon sensors (`k10temp` or
`zenpower` on AMD, `coretemp` on Intel), so it needs no root and no extra driver.

    tempwatch run [--danger C] [--interval S]   the watcher: reads every 2 s
    tempwatch-tray                              the number in the tray
    tempwatch now                               one reading, printed

Run `tempwatch run` and `tempwatch-tray` as user services that start with the desktop session.
The warning is a critical desktop notification (`notify-send`), which stays until dismissed and
is refreshed in place every 5 minutes while the CPU stays hot.

- latest reading: `$XDG_RUNTIME_DIR/tempwatch/now` (memory)
- danger log: `~/.local/state/tempwatch/danger-events.csv`

`tempwatch` looks for `amd-tjmax.txt` one folder up from itself, as in this repo, or where
`TEMPWATCH_TJMAX` points.

## Windows

`windows/`: C# on .NET Framework 4.8, which Windows 10 and 11 already have. Reading CPU
temperatures on Windows needs a kernel driver: tempwatch uses [PawnIO](https://pawnio.eu), a
signed driver that runs small vetted modules.

Install, as administrator, with `tempwatch.exe` and `tempwatch-tray.exe` in one folder:

    tempwatch install [--danger C] [--log-days N] [--with-pawnio]
    tempwatch uninstall [--purge]
    tempwatch now

`install` copies both to `%ProgramFiles%\tempwatch` and registers two scheduled tasks:

- `tempwatch` runs `tempwatch.exe run` as SYSTEM at boot (PawnIO needs administrator rights). It
  reads every 2 s: the package temperature and power on Intel, the temperature register on AMD
  (families 17h to 1Ah, Ryzen 1000 onwards).
- `tempwatch-tray` runs `tempwatch-tray.exe` for each user at logon: the number, and a warning
  window above other windows that stays until Dismiss.

`--with-pawnio` installs PawnIO 2.2.0 first, downloaded from its GitHub releases and checked
against its SHA-256. Without it, install PawnIO yourself. `--log-days N` also keeps a daily log
(every 10 s, with the busiest process) for N days, which helps with a machine that hangs.
`uninstall` leaves PawnIO, which other tools may use, and keeps the danger log unless `--purge`.

- latest reading: `%ProgramData%\tempwatch\now`
- danger log: `%ProgramData%\tempwatch\danger-events.csv`
- daily logs, if on: `%ProgramData%\tempwatch\logs\`

## Building and tests

- Linux: `bash linux/test.sh` runs the watcher and the tray against pretend sensors and a fake
  `notify-send`.
- Windows: `BUILDS=<folder> bash windows/test.sh` builds both exes into
  `<folder>/tempwatch/windows/Release` and runs the register decoding, model table and danger
  event tests. It runs on Linux or Windows with the .NET SDK. Reading a real sensor needs Windows
  with PawnIO installed.

## Limits

- One temperature: the CPU package (Intel) or Tctl (AMD), not each core.
- `amd-tjmax.txt` is by family, not chip by chip. Where a family varies, it uses the lower value.
  Check your chip's page if the exact point matters, or pass `--danger`.
- On Windows the CPU clock is Windows' own estimate. Power is Intel only.
- Tested on an Intel Core i7-8550U (Windows 11), a Ryzen 9 3950X (Windows 11) and a Ryzen 7
  5800H (NixOS).

## Licence

tempwatch is MIT licensed (`LICENSE`).

The Windows version embeds two of PawnIO's official signed modules, unmodified, under the
GNU LGPL 2.1 (`windows/modules/`, with their licence and a link to their source). It talks to the
PawnIO driver only through the driver's device I/O control interface, which PawnIO's licence
allows for independent programs. PawnIO itself is not included.
