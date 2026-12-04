# tempwatch

The CPU temperature as a number in the system tray, and a notification that stays on screen
until dismissed when it reaches the danger point.

## Linux

`linux/`: Python 3, reading the kernel's hwmon sensors (`k10temp` on AMD, `coretemp` on
Intel). No root and no extra driver.

- `tempwatch run` reads every 2 s. The latest reading goes to `$XDG_RUNTIME_DIR/tempwatch/now`,
  in memory. At the danger point (100 C on AMD, 90 C on Intel, `--danger C` to change) it sends
  a critical notification with `notify-send`, which stays until dismissed, and appends the event
  to `~/.local/state/tempwatch/danger-events.csv`. Only danger events are kept.
- `tempwatch-tray` (PySide6) shows the number: green, orange from 10 C under the danger point,
  red at it, grey `--` when `tempwatch run` is not writing.
- `tempwatch now` prints one reading.

Run both as user services started with the desktop session. Tests: `bash linux/test.sh`, which
uses pretend sensors and a fake `notify-send`.

## Windows

Not yet.
