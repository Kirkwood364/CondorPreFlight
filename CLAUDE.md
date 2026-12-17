# CondorPreFlight

A touch-screen launcher and screen calibrator for a gliding club's Condor 3 simulator. It runs at Windows login as a small always-on-top round button in the bottom-right of the instrument panel screen. The button opens a slide-out menu: Start / Restart simulator, Instruments only, Calibrate screens, and Admin behind an optional PIN.

## Build and test

- C# on .NET Framework 4 WinForms, in one folder with no project file. `build.bat` compiles with the `csc.exe` that ships with Windows, so nothing has to be installed.
- Keep to C# 5: no `$""` strings, `?.`, `=>` members or `out var`. To compile-check on Linux:
  `mcs -langversion:5 -target:winexe -r:System.Windows.Forms.dll -r:System.Drawing.dll Ini.cs Config.cs Displays.cs Wizard.cs Demo.cs Dialogs.cs MainForm.cs`
- When adding a `.cs` file, also add it to `build.bat`.
- The owner builds and tests on the sim PC. Changes are compiled here but not run on Windows, so say so when reporting them.
- `demo.bat` (`CondorPreFlight.exe --demo`) previews the calibration wizard on one monitor and saves nothing.

## Files

- `MainForm.cs`: the overlay button and menu, launching programs, Condor focus, the screen report, the log, and `Program.Main`.
- `Config.cs`: settings (`CondorPreFlight.ini`, created next to the exe), `ScreenLayout`, and writing Condor and instruments configs with a backup each time.
- `Displays.cs`: display enumeration, hardware IDs, scale, setting the main display, and resolving a saved calibration.
- `Wizard.cs`: the tap-the-numbers calibration wizard, shown on every display.
- `Dialogs.cs`: the PIN pad and the screen layout grid editor.
- `Ini.cs`: an INI editor that keeps the lines it doesn't change.

## The club simulator

- Windows PC with 3 projectors across the top, all on the NVIDIA GPU, and a 4th touch screen below them for instruments and control (a T layout).
- Condor 3 is at `C:\Condor3\Condor.exe`. Its per-pilot settings are `Documents\Condor3\Pilots\<pilot>\Setup.ini`, in `[Graphics]`: `MonitorCount`, `Monitor<i>ID`, `Monitor<i>FiOffset` (-1, 0, 1 for left, centre, right).
- Free Condor Instruments 1.0.11.4 lives in Documents. Its config is `Cfg\Default.ini`, with `[Window] Monitor=` setting the screen.
- Working settings: Condor runs in **Fullscreen Emulation**, and **every screen is at 125% Windows scale**. With true fullscreen the instruments froze after each flight (Direct3D 8 device loss, logged as "Render Present error"). With mixed scaling, Condor filled only part of each projector.

## Display numbering

Windows renumbers displays unpredictably, and its device names have gaps (DISPLAY1, 4, 5, 6). Calibration stores each screen's hardware ID, and every start-up rewrites both configs from it.

- **Condor** lists only the displays on the GPU it draws with: `Numbering=AdapterOrder`, `NumberOffset=-1`.
- **Instruments** count displays in Windows' enumeration order from 1: `Numbering=ListOrder`, `NumberOffset=0`.
- The panel is made the Windows main display (`MakePanelPrimary=1`).
- The tool warns when screens are at different scales (`CheckScale=1`).

## Behaviour worth knowing

- The button window is WS_EX_NOACTIVATE, so it never takes the keyboard from Condor. It handles WM_POINTERDOWN directly, ignores taps within 0.4 s of the last, and re-raises itself every second.
- After Start, Condor's windows are made topmost and focused for about 20 s, so its menu isn't hidden behind the instruments (`CondorOnTop`).
- Closing programs happens on a background thread so the button stays responsive.
- `CondorPreFlight-log.txt` records taps, anything covering the button, and times the panel stopped responding. Admin > Screen report writes everything known about the screens and configs, plus the end of the log.

## Open questions

- Is the button's tap reliability fixed (commit ce91741)? If not, ask for the screen report.
- Does Condor's menu window stay visible during a flight? If it does, `CondorOnTop=1` would cover the instruments.

## Working with the owner

- The owner is James, the club's sim maintainer, not a professional developer. Explain in plain English.
- Text the club sees on screen must suit non-technical members.
- Commit straight to `main` with clear messages.
