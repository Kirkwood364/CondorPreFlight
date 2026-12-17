# CondorPreFlight

A touch-screen front end and screen calibrator for a gliding club's Condor 3 simulator. It runs at Windows login and fills the instrument panel screen with a list of lessons; touching one takes Condor straight into it. A small always-on-top round button in the bottom-right opens a slide-out menu: End lesson, Instruments only, Restart lesson, Calibrate screens, and Admin (edit lessons, open Condor, screen tools) behind an optional PIN.

## Build and test

- C# on .NET Framework 4 WinForms, in one folder with no project file. `build.bat` compiles with the `csc.exe` that ships with Windows, so nothing has to be installed.
- Keep to C# 5: no `$""` strings, `?.`, `=>` members or `out var`. To compile-check on Linux:
  `mcs -langversion:5 -target:winexe -r:System.Windows.Forms.dll -r:System.Drawing.dll Ini.cs Config.cs Displays.cs Wizard.cs Demo.cs Dialogs.cs Condor.cs Lessons.cs LessonScreen.cs LessonDialogs.cs MainForm.cs`
- When adding a `.cs` file, also add it to `build.bat`.
- The owner builds and tests on the sim PC. Say plainly what has and has not been run there. His own PC also has Condor 3 (`G:\Condor3`, set to VR and the second monitor), where lessons can be run for real: back up `Documents\Condor3\Pilots` and `FlightTracks\LastTrack.ftr` first and put them back after.
- `demo.bat` (`CondorPreFlight.exe --demo`) previews the calibration wizard on one monitor and saves nothing. `--demo lessons` previews the lesson list.

## Files

- `MainForm.cs`: the overlay button and menu, the state of the simulator (`Sim`), starting and ending lessons, the screen report, the log, and `Program.Main`.
- `Condor.cs`: finds Condor's windows, presses its buttons, runs a lesson from start to flight, and closes Condor cleanly.
- `Lessons.cs`: the lesson list (Condor's own plus the club's `Lessons` folder), and friendlier names for Condor's lessons.
- `LessonScreen.cs`: the full-screen list and loading page, and the drawn icons.
- `LessonDialogs.cs`: Admin > Add / edit lessons.
- `Config.cs`: settings (`CondorPreFlight.ini`, created next to the exe), `ScreenLayout`, and writing Condor and instruments configs with a backup each time.
- `Displays.cs`: display enumeration, hardware IDs, scale, setting the main display, and resolving a saved calibration.
- `Wizard.cs`: the tap-the-numbers calibration wizard, shown on every display.
- `reset-pin.bat`: for a forgotten Admin PIN (`--reset-pin`).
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
- After Admin > Open Condor, Condor's windows are made topmost and focused for about 20 s, so its menu isn't hidden behind the instruments (`CondorOnTop`).
- Closing programs happens on a background thread so the button stays responsive.
- `CondorPreFlight-log.txt` records taps, anything covering the button, and times the panel stopped responding. Admin > Screen report writes everything known about the screens and configs, plus the end of the log.

## How lessons are started

- Condor has no command-line switch for lessons, and we do not modify Condor (signed, has anti-cheat, would break with each update).
- Its menus are Delphi forms created hidden at start-up: `TGUIForm` (main), `TGUIFlightSchoolForm`, `TGUIFlightPlannerForm`, `TGUIDebriefingForm`, `TspMessageForm`. Buttons are `TspSkinButton`, found by their English caption. They ignore a posted click unless sent CM_MOUSEENTER (0xB013) first. The real mouse is never moved.
- Condor's own lessons: FLIGHT SCHOOL, pick by file name, then "View lesson" or "Try lesson". Club flight plans: copied over the pilot's `Flightplan.fpl` (theirs is put back afterwards), then FREE FLIGHT, "Start flight".
- Condor only lists the groups it came with, so a club `.rpy` is lent to `FlightSchool\Basic` as "zz Club lesson" while in use.
- `Logs\Logfile.txt` says "ENTERED SIMULATION" once a flight has loaded, and "LEAVING SIMULATION" when it ends.
- WM_CLOSE to the flight window ends the flight properly: the track and logbook are saved, then the debrief shows.
- `Condor.exe` restarts itself while opening, so always find it by name, not process ID.
- The lesson screen is WS_EX_NOACTIVATE and sits directly under the round button, above everything else.
- If a lesson cannot be started, Condor is left open with a message saying why.
- Condor's `Startup.ini` AutoStart is left off on purpose, so the glider waits for "Ready for takeoff".

## Open questions

- Does starting and ending lessons work on the club PC (three projectors, the real instruments program)? So far it has only run on the owner's PC.
- Do recordings saved from Condor's own debrief work as club lessons? Only copies of Condor's lesson files have been tried.

- Is the button's tap reliability fixed (commit ce91741)? If not, ask for the screen report.
- Does Condor's menu window stay visible during a flight? If it does, `CondorOnTop=1` would cover the instruments.

## Working with the owner

- The owner is James, the club's sim maintainer, not a professional developer. Explain in plain English.
- Text the club sees on screen must suit non-technical members.
- Commit straight to `main` with clear messages.
