CONDOR PREFLIGHT

Install
  1. Copy this folder to the sim PC, e.g. C:\CondorPreFlight
  2. Run CondorPreFlight.exe (or double-click build.bat to rebuild it from the .cs files)
  3. First run asks where Condor.exe, the instruments program and its .ini are
  4. Press "Calibrate screens" once
  5. Open Admin and press "Start with Windows" so it reads ON

Flying a lesson
  The lesson list fills the instrument panel screen. Pick a group along the top, then touch
  FLY to fly the lesson yourself, or WATCH to see the instructor's demonstration first.
  Condor opens, loads the lesson and starts it; nobody needs to use Condor's own menus.
  To take off, press Esc and choose "Ready for takeoff".
  The list comes back when the flight ends.

The round button
  It sits in the bottom-right corner of the instrument panel screen, always on top.
  Touch it to slide the menu out; touch it again to tuck it away.
  Green = screens OK. Amber = needs attention (open the menu to read why).
  For the button to show over the instruments, set Mode=2 in the instruments .ini
  (or Mode=2 under [Instruments] in CondorPreFlight.ini).

  End lesson          saves the flight, closes Condor and the instruments, and goes back to
                      the list. Touch it twice, so a stray tap cannot end a flight.
  Instruments only    opens just the instruments. "Lesson list" then takes you back.
  Restart lesson      starts the same lesson again from the beginning. Also needs two touches.
  Calibrate screens   see below.
  Admin               Add / edit lessons, Open Condor, Screen layout, Undo screen change, Start with
                      Windows, Screen report, Set PIN, Settings file, Exit.
                      Set a PIN to stop it being opened by accident.
                      Forgotten it? Double-click reset-pin.bat, which removes it.

Adding your own lessons
  1. Admin > Open Condor. Choose FREE FLIGHT and set up the flight: scenery, airfield, launch,
     weather and glider. Press Save in Condor's planner and give it a name.
  2. Round button > Close Condor.
  3. Admin > Add / edit lessons > Add. Choose the flight plan you saved, then give the lesson a name,
     group, description and picture.
  Lessons in a group are listed by name. Start the names with 1, 2, 3... to set the order.
  A new group name makes a new group along the top.
  Recorded lessons (.rpy files) can be added the same way and get a WATCH button too.
  There is no need to change Condor's FlightSchool folder. Any .rpy files put there do show
  in the list, but without a description or picture.
  The lessons are kept in the Lessons folder next to the program. Copy that folder to back
  them up or move them to another PC.

Calibration
  Every screen shows its number and a picture of the screen layout.
  Touch where the asked-for screen is in the picture. The last screen is worked out.
  Check the names shown on each screen, then press YES - save.
  Keyboard: A, B, C = top row left to right, P = panel, Y / N to confirm, Esc to cancel.

What it changes
  Condor:       [Graphics] MonitorCount, MonitorNID (and MonitorNFiOffset) in every
                pilot's Setup.ini
  Instruments:  [Window] Monitor
  Windows:      the instrument panel is made the main display (MakePanelPrimary in the
                settings file turns this off)
  Lessons:      a lesson made from a flight plan borrows the pilot's current Flightplan.fpl, and
                puts their own back afterwards. A recorded lesson is copied into Condor's
                FlightSchool\Basic folder while it is in use, then removed.
  Every screen change is backed up in the Backups folder. "Undo last screen change" puts it back.

Settings live in CondorPreFlight.ini next to the program (created on first run).

Different screen arrangement
  Admin > Screen layout shows a grid. Touch squares to match where the screens are in
  the room: one touch = outside view, two = instrument panel, three = empty.
  The calibration picture then matches the room. Calibrate again after changing it.

Preview without the simulator
  To see the lesson list on one monitor, without starting Condor: CondorPreFlight.exe --demo lessons
  Double-click demo.bat to try the calibration wizard on one monitor.
  The sim screens are drawn as tiles in the saved layout. Nothing is saved.
  For a different number of outside-view screens: CondorPreFlight.exe --demo 5

Log
  CondorPreFlight-log.txt next to the program records taps, and anything that covered the
  button or kept it busy. Admin > Screen report includes the latest lines.
