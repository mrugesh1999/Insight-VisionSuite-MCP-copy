---
id: events-registers
title: Time, registers and events in In-Sight spreadsheet jobs
covers: Event, event codes, $A$0, Acquisition Job Complete, AutoFocus Complete, Online/Offline, Discrete input events, External events, Button events, Timer, SetEvent, Trigger, Sleep, Now, GetClock, GetExposureTimestamp, GetElapsedTime, GetTime, GetAllTime, SetJobTimeOut, GetJobTimeOutRemaining, GetOnline, Count, CountPassFail, Accumulate, ClockedSum, Maximum, Minimum, ShiftRegister, GetValue, ComputeStats, Latch, LatchString, LatchImage, StoreData, Repeat, RepeatUntil, OneShot, ReadDiscrete, WriteDiscrete, ReadLatchedUserDataBuffer, cell states, enable conditions, previous versus current result, image sequencing, robot handshake, PLC commands, self-learning limits, counters, statistics, cycle time, watchdog, time stamps, output timing, reject tracking, scheduled actions, bursts, retakes, routing, debounce
sources: installed In-Sight 26.2 help (revision 26.2.0.88, 2026-08-08; read through the connector 2026-11-05 for ClockedMax, ClockedMin, Minimum, ClockedSum, StoreData, ShiftRegister, WriteDiscrete, ReadLatchedUserDataBuffer); registers triggered in Vision Suite on the 26.2 emulator, 2026-11-10 (function-notes card); Vision Suite 25.2 spreadsheet help on docs.cognex.com, read 2026-11-03 (ClockedMax/ClockedMin, StoreData, RepeatUntil); review of the user's own Vision Suite jobs (101 jobs, 85 with cells, firmware 24.2-26.2; anonymised, counts only)
---
# Time, registers and events in In-Sight spreadsheet jobs

In-Sight cells run when something they depend on fires: an acquisition (`$A$0`), an `Event(code)` cell, a control
(Button, CheckBox, Edit*) or incoming data. Event cells, clocked storage (values kept from one image to the next) and
cell states (enable conditions) turn a sheet into a small state machine. Two uses cover most applications:

- **Previous versus current result.** `ShiftRegister` keeps the last values of a cell inside the running job, so the
  job compares the previous result with the current one (P04), votes over the last images (P15) or follows a part to
  a rejector (P11). The camera keeps no run-time history: what must be kept (images, a log) leaves by FTP or SFTP to
  the customer's own server (P09).
- **Events sequence what one trigger cannot do.** Several images with a different focus or exposure each, started from
  a discrete input (P01, P13), or a cell state toggled by a button or a PLC external event (P02, P14). The inspection
  itself stays on `$A$0`.

Keep it simple: most jobs need only the acquisition event, a counter (P06) and the outputs. New jobs target firmware
26.2 or newer. "Seen in N field jobs" counts the user's own jobs (anonymised); "from the help" means the 26.2 help
only; "(inferred)" means neither says it, so check it on the target camera, Online.

## How events drive the sheet

- A function with an Event argument runs when that event fires: `$A$0` (every acquisition), a cell holding
  `Event(code)`, or a `Button` cell. A button click raises two events: press (0 to 1) and release (1 to 0).
- An event-driven cell reads the current values of the cells it references. With `E1 Event(1)`, a cell
  `WriteDiscrete(E1, ...)` writes this inspection's result after the whole job has run.
- Clocked functions run first in the execution order because they need old data. `Accumulate`, `ShiftRegister`,
  `Maximum` and `Minimum` take the value after it is updated on the event; `ClockedSum`, `ClockedMax` and `ClockedMin`
  take it before, so they see the previous value (measured in Vision Suite, function-notes card; the help words
  Maximum, Minimum, ClockedMax and ClockedMin the other way round). `Accumulate` and `ClockedSum` are swapped compared
  with In-Sight Explorer: the Job Converter handles that, hand-copied formulas do not.
- Reference the event source itself (`$A$0` or the Event cell). Known issue ISPROD-13536: a cell does not update when
  it references an image (event) indirectly. The stock snippets pass an alias cell (`T38 $A$0`) as the WriteImage
  event; use `$A$0` directly (inferred).
- To switch an event source on or off, put a cell state on its Event cell. The stock serial snippet does
  `T62 [enabled-if S62] Event(36)` (seen in 28 field jobs), and the Timer help recommends the same.
- External events (Timer, SetEvent, PLC bits, Native Mode) can delay the inspection of an image while Spreadsheet or
  VisionView is monitoring the camera. Cognex advises against them where timing must hold to tens of milliseconds. At
  most 30 events can be queued.
- A cell can be Disabled, Enabled, or Conditionally Enabled (runs only while the reference cell is non-zero). A cell
  that does not run keeps its value indefinitely: that is the sheet's latch.
- `Jump(Label, Cell)` only moves the editor's cursor (a navigation link). It does not branch execution.

## Event codes

`Event(Trigger)` cells; the acquisition has no code, reference the AcquireImage cell `$A$0`.

| Code | Event | Raised when | Typical use |
|---|---|---|---|
| `$A$0` | Acquisition | every image | default event of almost every function |
| 0 | Acquisition Missed | a trigger arrives during an acquisition, or no image buffer is free | count lost triggers, flush tracking |
| 1 | Acquisition Job Complete | the sheet run started by an acquisition has ended | outputs after all results (seen in 2 field jobs) |
| 2 | Encoder Overrun | line scan: the next line is requested while the previous one is still acquiring | line scan diagnostics |
| 3 | AutoFocus Complete | an AutoFocus operation finished | take the image after focusing (seen in 2 field jobs) |
| 22 | Network Error | WriteImage failed to send an image | count failed transfers |
| 32 | Manual Acquire | SetEvent(32), Button(Name,32), Timer(...,32) or a similar source | software acquisition (Trigger Type Single) |
| 33 | Online/Offline | the camera goes Online or Offline | `GetOnline(cell)` updates at once |
| 35 | Job Load Complete | a job finished loading | initialise state (inferred) |
| 36 | Serial | serial data received (terminator or fixed length) | `ReadSerial(cell)`; the stock snippet, switched off in all 28 field jobs that have it |
| 100-107 | Discrete 0-7 | rising edge on input line n | handshake, image sequencing: `Event(101)` (seen in 2 field jobs) |
| 200-207 | External 0-7 | an external event was executed | PLC commands, Timer, SetEvent: `Event(200)` (seen in 1 field job) |

What raises External n (code 200+n):

- **PLC:** the EtherNet/IP and PROFINET ExternalEvent Control bits 0-7. The camera answers on the matching Ack bit.
  Ack stays high until the PLC clears the trigger bit and the action has finished. If the event cannot be raised, the
  general fault bit goes high.
- **Native Mode:** `SEn` returns at once, `SWn` returns when the action has finished (Online only); n = 0-7. `SE8` and
  `SW8` acquire an image (Trigger Type Single). A PLC that triggers this way and then reads results must use `SW8`.
- **OPC UA:** the method `TriggerExternalEvent(Index 0-7)`.
- **In the sheet:** `SetEvent(200+n)`, `Timer(TimeString, 200+n)`, and a Button (the Event help lists Button as a
  source).
- **`Button(Name[, Event])` in field jobs:** 64 of 77 calls pass only the name, 10 pass -1 (none) and 1 passes 32
  (acquire on press). One field job passes 100 and 101; the help gives Button no such codes and 100-107 are input
  edges, so do not copy it.
- Jobs converted from In-Sight Explorer have different soft-event numbers: re-select every event number after the
  conversion.

## Function rules

Events and time:

- **`Timer(TimeString, Trigger)`:** an interval like `"00:10:00"` or daily times like `"@8:30, 20:00"` (default one
  minute). Trigger -1 none, 32 manual acquire, 200-207 (default 200). Raises events Online only. When the time comes
  from a cell, write it with a leading apostrophe (`B2 '00:01:00`, `A2 Timer(B2,200)`). Set the camera clock with the
  Time Settings utility (NTP).
- **`SetEvent(Trigger)`:** -1, 32 or 200-207. The event is queued to run after the current job. Never put it inside
  Repeat or RepeatUntil cells; give it a conditional cell state so it fires only when needed (help example).
- **`Trigger(Event, Number of acquisitions, Interval ms)`:** up to 30 images, up to 10000 ms apart; Online only.
- **`Sleep(Duration ms, Cell, ...)`:** pauses 5-5000 ms (default 100) after the last referenced cell updated. It does
  nothing if none of them updated.
- **`Now(Event)`:** returns a Time structure. Event must be `$A$0` or a Button. Known issue ISPROD-12592: Now can
  report a time that differs from the set time zone.
- **`GetClock(Time, Format[, Local/GMT])`:** format codes `%Y %m %d %H %M %S %3N %6N %9N` (`%y` also works; the stock
  snippet uses it). Local/GMT: 0 local with daylight saving (default), 1 UTC, 2 local standard time. All 61 calls in
  field jobs pass 2 arguments.
- **`GetExposureTimestamp(Image)`** returns the Time of exposure start; **`GetElapsedTime(Image)`** the ms between the
  last two acquisitions; **`GetTimeValue(Time)`** 64-bit microseconds, only with PTP enabled.
- **`SetJobTimeOut($A$0, ms)` with `GetJobTimedOut`, `GetJobTimeOutElapsed` and `GetJobTimeOutRemaining`:** firmware
  26.1.0 or later, one SetJobTimeOut per job; Edge AI tools keep running past the timeout. The layout template's SPEED
  panel is built on them.
- **`GetTime(Cell1[, Cell2, ...])` and `GetAllTime($A$0)`** (the timing of jobs before 26.1; 62 of 85 field jobs run
  24.4-25.3): GetTime returns the ms the listed cells take (summed), GetAllTime the ms from acquisition start to the end
  of the job. GetAllTime must be alone in its cell; its first value after a load is large and it reads higher Offline.
  Both return fractions of a millisecond. Known issue ISPROD-27330: `GetTime(A0)` and GetTime of a range containing A0
  differ.
- **`GetOnline(Event)`:** 1 when Online. Reference an `Event(33)` cell to update at once; with `$A$0` it updates only
  on the next image.

Registers and counters (kept between images):

- **`Count(Event, MaxValue, Reset, Preset)`:** adds 1 per event and returns to Preset after MaxValue (default 9999999).
  With Reset 1 the counter returns to Preset at the next event.
- **`CountPassFail(Event, Value, Reset)`:** Value > 0 counts a pass, = 0 a fail, < 0 an error. Inserting it adds a
  Reset button and `GetPassCount`, `GetFailCount`, `GetErrorCount` and `GetTotalCount` cells.
- **`Accumulate(Event, Value, Reset, Preset)` and `ClockedSum(...)`:** Accumulate keeps a running total after the
  update (-16777216 to 16777216) and resets at the next event; ClockedSum sums before the update (-9999999 to 9999999)
  and resets immediately. Measured: after five triggers on a counter Accumulate held 15 (1+2+3+4+5) and ClockedSum 10
  (0+1+2+3+4); on a constant 7 both held 35. ClockedSum needs all four arguments.
- **`ClockedMax`, `ClockedMin`, `Maximum`, `Minimum` `(Event, Value, Reset, Preset)`:** running extremes over an
  unbounded interval. All four arguments are needed: Vision Suite refuses the paste without the Preset, so the help's
  defaults only fill the property sheet (-9999999 for the maxima, 9999999 for ClockedMin; Minimum's page says -9999999,
  with which a minimum would never move: write 9999999). As measured in Vision Suite (function-notes card), Maximum and
  Minimum include this image's value, and ClockedMax and ClockedMin read the value from before the trigger, so they
  are one image behind. The help words it the other way round. A Preset outside the help's range is taken as it is.
  No field job uses them.
- **`ShiftRegister(Event, Value, Number of Steps 1-5000, Reset)`:** returns a Delay structure holding the last N values
  (-9999999 to 9999999). After a Reset the first value read fills every step. `GetValue(SR, Index)` reads one value:
  index 0 = this image, 1 = the previous one (measured: a counter at 5 gave 5 and 4). `GetMean`, `GetSDev` (N-1), `GetMin`, `GetMax`
  and `GetSum` give statistics; `GetCount` the number of values held. This is the way to compare the previous result
  with the current one; the history lives only in the running job.
- **`ComputeStats(Event, Value, Reset)`:** read it with `GetLatest`, `GetMin`, `GetMax`, `GetMean`, `GetSum`,
  `GetSDev`, `GetRange`, `GetVariance`, `GetNumSamples` and `GetErrorCount`.
- **`Latch(Event, Value)`, `LatchString(Event, String)`, `LatchImage(...)`:** Latch holds a bool, int or float. The
  LatchString help page prints the LatchImage syntax by mistake; its table lists Event and String.
  `LatchImage(Image, X, Y, Theta, X, Y, Width, Height, Angle, Event, Colorize, Show)`; Event must be `$A$0` or a Button.
- **`StoreData(Event, Data, Steps 1-5000, Reset)`:** four arguments in 26.2, Steps default 10 (no Manual or Online Reset
  as in In-Sight Explorer: a fifth argument is refused). A first-in first-out buffer meant for loops: new results go in at
  index 0 and push the others down; the Reset clears it (pass GetLoopReset of the loop); not saved with the job, so it
  is emptied on every job load. It cannot hold images.
- **`Repeat(Event, Iterations 0-5000, Cells)`** runs the cells Iterations + 1 times; **`RepeatUntil(Event, Exit, Max,
  Cells)`** stops on the exit condition or after Max repetitions (the help: the iterations are the repetitions after
  the first execution, so Max 5 runs the cells at most 6 times). `GetLoopCount` and `GetLoopReset` must sit inside the loop. Known
  issue ISPROD-31711: cells that reference a looped cell may run too early. Repeat is used in 0 of 85 field jobs: per-part
  work goes in table rows instead.
- **`OneShot(Value)`:** 1 only when the value went from 0 to non-zero since its previous evaluation.

Discrete I/O and data latched at the trigger:

- **`ReadDiscrete(Event, StartBit, Bits)`:** start bit 1-3 on the 2800, 3800 and 3900; 2-5 on the 6900. Start bit 0
  gives "#ERR Input argument is out of range" (seen in 1 field job).
- **`WriteDiscrete(Event, StartBit, Bits, Value[, Override Output Delay, Output Delay ms])`:** Online only. Highest
  start bit / bits: 2800 6/7, 3800 and 3900 5/6, 8900 3/4, 6900 15/16. The stock snippet writes 7 bits, which fails on
  the 3800 and 3900 (cached #ERR in 2 field jobs). The override works only if Output Delay is enabled on that line.
- **Discrete I/O Settings** are stored on the camera, not in the job (move them by backup and restore):
  - Outputs: a Programmed output is pulsed or steady, with a Pulse Length in ms.
  - Output Delay counts ms from the trigger; if the inspection takes longer, the output follows right after it.
  - Acquisition Delay N sends the output N acquisitions later, always pulsed.
  - Line types: Job Completed and Acquisition Start, End and Missed (all pulsed), Online, Busy.
  - Inputs have a Debounce Duration in µs (not on the trigger line). De-Energize Outputs While Offline.
- **`ReadLatchedUserDataBuffer(Event, Buffer, Protocol, Validate, Order)`:** reads PLC user data latched at the
  trigger's rising edge and carried with that image. Protocol 0 EtherNet/IP, 1 PROFINET, 2 SLMP, 3 Modbus TCP, 100
  any; `ReadUserDataBuffer` numbers the protocols 1-4, so use 100 in both.
- **Acquisition panel:** trigger Debounce 0-10 ms, Trigger Delay 0-10000 ms, Self trigger interval 0-10000 ms.

## What survives

- **From image to image:** clocked functions, Latch functions, StoreData, and every cell that did not run.
- **Saving and reloading:** saved field jobs carry the state of Count, CountPassFail, Accumulate, ShiftRegister, Latch
  and ComputeStats cells (counts in the thousands, statistics with hundreds of samples). Expect these values back after
  a reload (inferred) and reset them before releasing a job. StoreData is emptied on every load.
- **Offline (and the emulator):** Timer, Trigger and WriteDiscrete do nothing, and GetAllTime reads higher. Test
  sequences, outputs and timers on the camera, Online.
- **Nothing is kept on the camera as history.** Images and logs that must be kept go by FTP or SFTP to the customer's
  server (P09, or the layout template's `outputs` block).

## Choosing a pattern

| The application needs | Pattern |
|---|---|
| a robot or PLC to drive focus, exposure and the shot; image sequencing from a discrete input | P01 Station sequence |
| the PLC to reset, re-teach or switch the camera without an image | P02 PLC commands through external events |
| limits learned from the next N good parts | P03 Self-learning tolerance |
| to compare the previous result with the current one, or react to a change | P04 Previous image and change detection |
| to keep a value, a time or an image from one moment | P05 Sample and hold |
| production counts and fail % | P06 Counters with resets |
| drift, Cpk or duty cycle | P07 Running statistics |
| a timing report or a cycle-time alarm | P08 Timing and watchdogs |
| images or data files with the time in the name | P09 Time-stamped logging |
| outputs at a defined moment or for a defined length | P10 Output timing |
| a rejector downstream of the camera | P11 Reject tracking |
| actions at set times of day or at intervals | P12 Scheduled actions |
| several images per part, or an automatic retake | P13 Bursts and retakes |
| to run only the tools a part needs | P14 Routing with enable conditions |
| to ignore a value that flickers for one image | P15 Confirmation over images |

## P01 Station sequence

Robot or PLC handshake, and image sequencing from a discrete input. Seen in 2 field jobs (robot cells of one project).

**When to use:** an external device decides when the camera prepares, what it looks at (for example a different focus
or exposure per image) and waits for the result. Each step must start only after the previous one has finished.

```text
B2  Event(101)                          rising edge on IN1 = "prepare"
B3  ReadDiscrete(B2,2,2)                recipe bits IN2-IN3 (0-3), read on that edge (IN1 is the event line)
B9  Choose(B3,Setting_Exp0,Setting_Exp1,Setting_Exp2,Setting_Exp3)   exposure in ms (a nested If works too)
B12 ApplyAcquisitionSettings(1,B9)      as Vision Suite stores it; create it by dragging Exposure from the AcquireImage sheet
B10 AutoFocus($A$0,X,Y,W,H,B2,0)        focus on the same edge (Image, X, Y, Width, Height, Event, Show)
B13 Event(3)                            AutoFocus Complete
B14 Trigger(B13,1,200)                  one acquisition once focus is done
...                                     inspection on $A$0, decision in B25 (Result_Pass)
B15 Event(1)                            Acquisition Job Complete
B26 WriteDiscrete(B15,1,1,B25)          pass on OUT1 after the whole job has run
```

**Gotchas:**

- **AutoFocus.** Its Event must not be AutoFocus Complete or the acquisition, or it loops forever. Online, AutoFocus
  does not trigger an image by itself (Offline it does), hence `Event(3)` feeding `Trigger`. AutoFocus blocks the
  sheet, and triggers that arrive meanwhile are missed.
- **Exposure switching.** Known issue ISPROD-7167: ApplyAcquisitionSettings may not update the exposure while Online.
  With Apply Immediately, a change restarts acquisition and can drop a trigger (the Acquisition ID jumps). Test the
  switch Online on the target.
- **Online only.** Trigger and WriteDiscrete run only Online; Offline the emulator shows "#ERR Discrete output
  functions cannot run offline".
- **Result strobe.** An output keeps its level until the next write. Give the robot a "result ready" strobe: a second
  line of type Job Completed (always pulsed) or a pulsed Programmed line (inferred).
- **Trigger sources.** Both field jobs allow Input Line + Manual (bitmask 3).

## P02 PLC commands through external events

Seen in 1 field job (`Event(200)` clears learned data); the handshake is from the help.

**When to use:** the PLC must make the camera do something that is not an inspection: clear learned data, reset
counters, re-teach, change mode or write a report. This is how a cell state is toggled from outside.

```text
F0  Event(200)                            External Event 0: PLC bit 0, SE0/SW0, or OPC UA TriggerExternalEvent(0)
G0  Count($F$0,9999999,0,0)               how often the PLC fired it (diagnostics)
B31 ShiftRegister($A$0,$B$17,$D$1,$F$0)   the Event cell as Reset clears the register (seen in 1 field job)
X2  CheckBox("Reset counters")            alternative: a control the PLC or HMI writes by its tag name (seen in 1 field job)
X4  $X$1||$X$2||$X$3                      any reset source, used as the CountPassFail Reset
```

**Gotchas:**

- **Event cell as Reset.** One field job passes an Event cell as a Reset argument, but the help documents Reset as
  0/1. Verify it on the target (inferred).
- **Handshake.** Hold the trigger bit until its Ack bit goes high, then clear it; Ack falls once the action has
  finished. Over Native Mode, use `SWn` when the PLC must know the action is done.
- **One code per command.** Give each command its own event number and label it on the sheet (inferred). Keep
  external events out of timing-critical lines.
- **PLC data for this image.** For data that belongs to this image (part ID, recipe), use
  `ReadLatchedUserDataBuffer($A$0,FormatInputBuffer("d"),100,0,100)`: it is latched at the trigger edge. The 3 field
  jobs that read PLC data use `ReadUserDataBuffer` on `$A$0` instead.

## P03 Self-learning tolerance

Seen in 1 field job (6 regions x 6 colour channels, 36 ShiftRegister cells).

**When to use:** the good appearance changes with batch or material (colour, brightness), and the operator or PLC
should re-teach the limits from the next N good parts instead of editing numbers.

```text
D0  EditInt(0,1000)                       Setting_TolerancePct (100)
D1  EditInt(0,1000)                       Setting_LearnSamples (75)
B4  Button("Train")                       start learning
B5  Button("Cancel Train")
C4  Count($A$0,9999999,$B$4,0)            images since Train
C5  Count($B$5,9999999,$B$4,0)            cancels since Train
D4  InRange(C4,0,D1)                      1 during the first N images
E4  And(D4,C5==0)                         learning and not cancelled
F4  WriteDiscrete($A$0,0,1,$E$4)          tells the PLC that learning is active (Online only)
F0  Event(200)                            PLC: clear the learned data
B17 HistMean(A17,0,255,0)                 value to learn (red mean of an ExtractColorHistogram in A17)
B31 [enabled-if E4] ShiftRegister($A$0,$B$17,$D$1,$F$0)   records only while learning, then freezes
D31 GetMean(B31)   F31 GetMin(B31)   G31 GetMax(B31)   H31 GetCount(B31)
G29 If(H31>=$D$1,1,0)                     learning complete
C21 G31-F31                               learned span
G21 (C21/2)+(C21*$D$0*.01)                allowed deviation
J21 If(G21<3,3,G21)                       never tighter than 3 grey levels
I21 If(Abs(ErrFree(B17-D31))>J21,0,1)     pass
O5  Count($A$0,9999999,$B$5,0)            images since Cancel
P5  If(O5<10,1,0)
Q5  [enabled-if $P$5] PlotString($A$0,"Learning cancelled",300,50,0xFF4500,40,0,1)   message shown for 10 images
```

**Gotchas:**

- **The frozen register is the model.** A disabled cell keeps its values and the saved job carries them (inferred:
  they come back after a reload).
- **Thin model after a Reset.** The first value fills every step, so Mean, Min and Max describe a single part until N
  new samples have arrived. Trust the limits only when `GetCount` is at least N (G29).
- **Bad parts poison the model.** Learning from a bad part widens the limits. Learn only while the PLC confirms good
  parts, or while a locator score is high (inferred).
- Steps are limited to 5000, and each value needs its own ShiftRegister.

## P04 Previous image and change detection

Seen in 3 field jobs (ShiftRegister in 1; OneShot in 2 of one family).

**When to use:** compare the previous result with the current one, or act on a change between images: a lamp
switching on, a part arriving, a result flipping.

```text
H14 G14>1                                 condition on this image
A21 ShiftRegister($A$0,H14,10,$E$21)      the last 10 values
B21 GetValue(A21,1)                       previous image (index 0 = this image; inferred from field jobs)
C21 ErrFree(B21)
D21 And(C21=0,H14)                        rising edge: 0 before, 1 now
E21 CheckBox("")                          clears the history
L9  OneShot(L8)                           the same in one cell: 1 only on the step from 0 to non-zero
```

Use `And(B21,!H14)` for a falling edge and `H14<>B21` for any change (inferred). For a value rather than a flag,
`H14-B21` is the change since the previous image.

**Gotcha:** OneShot compares with its own previous evaluation, so drive it with the same event as its value
(inferred). Its 1 lasts one image and may not show on the display.

## P05 Sample and hold

Keep a value, a time or an image from one moment. Seen in 3 field jobs (held time stamps; Latch with OneShot), and
LatchImage in 3 more (the stock PatMax snippet).

```text
F21 Now($A$0)
G21 GetClock(F21,"%m/%d/%Y %H:%M:%S")
B28 [enabled-if D21] $G$21                time of the last 0-to-1 change; holds until the next one
L10 [enabled-if L9] Latch($A$0,L8)        latch only on the edge image
H6  LatchImage($A$3,0,0,0,GetX($C$3),GetY($C$3),GetWidth($C$3),GetHeight($C$3),0,$F$4,0,0)   trained-region picture; F4 = Button("Train")
```

Other uses (inferred): the first fail time of a shift, the last good code read, a value at the moment of a PLC
request, or the last reject image for the HMI:
`[enabled-if Result_Fail] LatchImage($A$0,0,0,0,0,0,Width,Height,0,$A$0,0,0)`.

**Gotcha:** a held cell shows an old value forever. Show its time stamp next to it, or clear it with a reset.

## P06 Counters with resets

Seen in 35 field jobs (16 families) with CountPassFail; Count in 2 and Accumulate in 2. The add-on block
`counters_reset` adds the first two cells and a fail % to a layout design.

```text
S17 Result_Pass                           1 pass, 0 fail
X19 Button("Reset")
S19 CountPassFail($A$0,$S$17,X19)
T19 GetPassCount(S19)   U19 GetFailCount(S19)   V19 GetErrorCount(S19)   W19 GetTotalCount(S19)
F11 $X$19                                 every tool block's counter takes the one Reset (seen in 6 field jobs)
D14 (U19/W19)*100                         fail %
X5  Count($A$0,1,0,0)                     0/1 toggle per inspection: a "new result" bit for a PLC or OPC UA tag (seen in 1 field job)
D2  Accumulate($A$0,$G$8,$C$0,0)          rejects of lane 1 (G8 = 1 when missing); C0 CheckBox("Reset counters")
```

**Gotchas:**

- **Errors as fails, or counted apart.** Feed CountPassFail an ErrFree'd pass cell when a tool error must count as a
  fail. Feed it the raw cell to count errors separately, since a negative value counts as an error (inferred from the
  Value rule).
- **When a reset happens.** Count, CountPassFail and Accumulate reset at the next event, not at the click. A CheckBox
  reset holds them at Preset for as long as it is ticked (inferred).
- **Counts are saved with the job.** They probably come back after a reload (inferred): reset them before releasing a
  job.
- **Toggle sequence.** The 0/1 toggle relies on Count returning to Preset after MaxValue 1 (inferred sequence: 1, 0,
  1, ...).
- **Every Nth image** (for example saving 1 image in N): put `Count($A$0,Setting_N-1,0,0)` in its own cell and act
  when it is 0 (inferred).

## P07 Running statistics

Drift, Cpk and duty cycle. Seen in 8 field jobs (6 families) with ComputeStats; the rolling window with ShiftRegister
in 1.

```text
K21 ComputeStats($A$0,M8,0)               statistics since the last reset
L21 GetLatest(K21)   M21 GetMin(K21)   N21 GetMax(K21)   O21 GetMean(K21)   Q21 GetSDev(K21)   R21 GetRange(K21)   T21 GetNumSamples(K21)
B31 ShiftRegister($A$0,Value,Setting_N,ResetCell)   rolling window of the last N
D31 GetMean(B31)   E31 GetSDev(B31)
Z1  If(Abs(D31-Setting_Nominal)>Setting_Drift,1,0)  drift alarm (inferred)
Z2  Min(Setting_USL-D31,D31-Setting_LSL)/(3*E31)     Cpk of the last N (inferred)
```

With a 0/1 flag as the Value, `GetMean` is the fraction of images where the flag was 1; one field job uses this as a
duty cycle.

**Gotchas:**

- `GetSDev` divides by N-1.
- A #ERR value lands in `GetErrorCount`, not in the mean.
- The state is saved with the job, so reset it after commissioning.

## P08 Timing and watchdogs

Seen in 30 field jobs (13 families) with GetTime and 21 (4 families) with GetAllTime, all from firmware before 26.1;
cycle-time statistics in 1. The job timer and the line watchdogs are from the help.

```text
-- firmware 26.1 and later (the layout template's SPEED panel uses these) --
B1  SetJobTimeOut($A$0,Setting_TimeLimitMs)
A18 GetJobTimeOutRemaining(A15)   C18 If(A18>B18,1,0)   A21 [enabled-if $C$18] EdgeAIRead(...)   (Cognex sample job: skip a slow tool when time is short)
-- reading older jobs --
I12 GetTime(A0)                           acquisition (label used in the stock timing block)
I14 GetTime(A15)                          one tool
G12 GetTime(A3:H11,A12:F12)               one tool block (sum of the listed cells)
I22 GetAllTime(A0)                        acquisition start to end of job; alone in its cell
I23 Button("Reset Time Stats",-1)
J22 ComputeStats($A$0,$I$22,I23)          min, mean and max cycle time since the last reset (seen in 1 field job)
-- line watchdogs (from the help) --
K1  GetElapsedTime($A$0)                  ms since the previous image = part pitch in time
K2  Event(0)                              Acquisition Missed
K3  Count($K$2,9999999,ResetCell,0)       lost triggers
K4  GetImageOverrunBufferCount($A$0)
K5  If(K1>Setting_MaxGapMs,1,0)           line stopped or part missing (inferred)
```

**Gotchas:**

- **Known issue ISPROD-27330.** `GetTime(A0)` and GetTime of a range containing A0 differ.
- **GetAllTime limits.** It cannot be used inside a formula, and it starts large after a load.
- **Emulator time.** Times measured on the PC are not camera times; quote them as emulator time.
- **Trigger interval.** Keep it at least 1.5 times the job time.

## P09 Time-stamped logging

Images and data files with the time in the name. Seen in 33 field jobs (15 families) with Now + GetClock; only 2 save
images (every image, with a time-stamped name), none on fail only. The camera keeps no history: this is how results
leave it. The layout template's `outputs` block (images, data) builds these cells; never put a password in a design.

```text
V41 Now($A$0)
T41 ListBox("YYYYMMDD_HHMMSS","MMDDYY","HHMMSS")
U41 Choose($T$41,"%Y%m%d_%H%M%S","%m%d%y","%H%M%S")
Y40 GetClock($V$41,$U$41)
X41 Concatenate($T$40,If($S$41,$Y$40,""))          T40 base name, S41 time stamp on or off
W41 [enabled-if $Z$40] WriteImage($A$0,$A$0,Storage,Server,User,Password,Path,$X$41,Format,-1,ResetButton,Graphics)
W42 [enabled-if Result_Fail] WriteImage(... the same arguments ...)   fail-only variant (help-backed cell state; not in field jobs)
```

**Simpler names:** the two logging field jobs rebuild `"%m/%d/%Y %H:%M:%S"` with `Mid()`. Ask GetClock for the final
form directly instead, for example `GetClock(V41,"%Y%m%d_%H%M%S_%3N")` (inferred).

**Gotchas:**

- **WriteImage arguments.** The field jobs' WriteImage calls have 12 arguments (Image, Event, Storage, Server, User,
  Password, Path, Name, Format, MaxAppend, Reset, Graphics); the help's syntax line has 18 in another order. Never mix
  the two.
- **MaxAppend.** `-1` adds no counter; use it when the time stamp already makes names unique.
- **Failed writes.** WriteImage returns #ERR when the file queue is full. Count failed sends with `Event(22)`.
- **Time zone.** Known issue ISPROD-12592: compare Now with the PC clock once.
- **BMP over SFTP.** Known issue ISPROD-31698: BMP files over 64 KB are corrupted over SFTP on the 3900 and 6900. Use
  PNG or JPEG there.

## P10 Output timing

After the job, pulsed, delayed, set and reset. Seen in 29 field jobs (packed output word), 2 (`Event(1)`), 1
(6-argument WriteDiscrete) and 1 (set and reset by buttons).

```text
X33 $V33   X34 $V34*2   X35 $V35*4 ...    each line's value times 2^line (stock I/O snippet)
X32 Sum($X$33:$X$46)                      one word for all lines
Y32 WriteDiscrete($A$0,0,6,$X$32)         all lines in one call (the snippet's 7 bits fail on 3800/3900)
B26 WriteDiscrete(B15,1,1,B25)            B15 = Event(1): written after the whole job
Y33 WriteDiscrete($A$0,0,Bits,Word,1,40)  6-argument form: Override Output Delay 1, Output Delay 40 ms
G4  WriteDiscrete($B$4,0,1,1)             OUT0 on when Train is pressed (the event is the Button)
H4  WriteDiscrete($B$5,0,1,0)             OUT0 off on Cancel
```

Pulse length, the delay from the trigger and the delay of N acquisitions are line settings in Discrete I/O Settings
(see Function rules). Those settings stay on the camera, so record them in the job notes (inferred). The layout
template's `outputs.discrete` builds the packed word.

## P11 Reject tracking

From the help (not seen in field jobs); ShiftRegister and GetValue are proven in 2 field jobs.

**When to use:** the rejector sits N parts, or T ms, downstream of the camera.

- **Fixed pitch, one trigger per part, no cells needed:** set the reject line to Programmed, Acquisition Delay = N
  and Pulse Length = gate time. Then `WriteDiscrete($A$0,1,1,Result_Fail)`; the camera holds each result for N
  acquisitions.
- **Fixed pitch in the sheet** (when the PLC wants a word, or there are several lanes):

```text
C1  EditInt(2,5000)                       Setting_RegisterSteps = N+1
C2  ShiftRegister($A$0,Result_Fail,C1,ResetCell)
C3  GetValue(C2,C1-1)                     result of the part now at the rejector (index order inferred)
C4  WriteDiscrete($A$0,1,1,C3)            pulse length from Discrete I/O Settings
```

- **Constant speed:** set Output Delay to the travel time from the trigger (in Discrete I/O Settings, or with the
  WriteDiscrete override). If the inspection takes longer than the delay, the output comes right after it.
- **Variable speed or gaps:** let the PLC track the parts by encoder and send each result with its inspection ID:
  `WriteResultsBuffer($A$0,$A$0,Buffer,ResultCode,100,100)` (inferred recommendation).

**Gotchas:**

- **Missed triggers.** A missed trigger shifts every result behind it by one part. Watch `Event(0)` and empty the
  queue (reset, or reject all parts in flight) when it fires (inferred).
- **Reset fills the register.** After a Reset the first value fills the whole register: if that part fails, N parts
  are rejected. Make the first value after a reset a pass, for example multiply Result_Fail by a flag that is 0 on the
  reset image (inferred).
- **Start-up.** Reset at start-up from `Event(33)` (Online) or `Event(35)` (job loaded) (inferred).

## P12 Scheduled actions

Timer: actions at set times of day or at intervals. From the help (not seen in field jobs).

```text
B2  '@6:00, 14:00, 22:00                  time text (leading apostrophe)
A2  Timer(B2,201)                         External 1 at each shift change (Online only)
A3  Event(201)                            give this cell a cell state to switch the timer on or off
A4  Stringf("%d;%d;%d",T19,U19,W19)       shift totals (pass;fail;total from P06)
A5  WriteData(A4,A3,Storage,Server,User,Password,Path,Name,Format,Append)   10-argument form of the stock snippet
S19 CountPassFail($A$0,$S$17,A3)          counters restart at each shift change (inferred: Event cell as Reset)
```

Other timers:

- `Timer("00:00:10",32)` takes an image every 10 s for slow monitoring (Trigger Type Single). The Self trigger type
  does the same up to 10000 ms.
- `Timer("01:00:00",200)` with `GetTemperature(EventCell, Component)` writes an hourly health log.

**Gotchas:**

- **Online and timing.** Timer raises events only Online, and external events can delay inspections.
- **Clock and time zone.** Set the camera clock by NTP or the shift times drift; keep the Now time-zone known issue in
  mind.
- **Time stamps on timer events.** `Now` accepts only `$A$0` or a Button, so a timer-driven file carries the time of
  the last image (inferred).

## P13 Bursts and retakes

Several images per part, or an automatic retake. Trigger is seen in 2 field jobs (one image after focusing);
multi-image decisions and retakes are from the help.

```text
A2  Event(200)                            PLC: part in place
A3  Trigger(A2,Setting_Shots,Setting_GapMs)   up to 30 images, at most 10000 ms apart (Online only)
B2  Count($A$0,9999999,A2,0)              shot number since the start event (inferred: Event cell as Reset)
B3  B2>=Setting_Shots                     last shot of the burst
C2  ShiftRegister($A$0,Defects,Setting_Shots,0)   on the last shot it holds exactly this burst
C3  [enabled-if B3] GetMax(C2)            worst view
C4  [enabled-if B3] If(C3<=Setting_MaxDefects,1,0)   part decision, held until the next burst
-- automatic retake (inferred) --
E1  Count($A$0,9999999,Result_Read,0)     images in a row without a read
E2  And(!Result_Read,E1<Setting_MaxRetakes)
E3  Choose(Min(E1,2),Setting_Exp0,Setting_Exp1,Setting_Exp2)
E4  ApplyAcquisitionSettings(1,E3)        created by drag-and-drop, Apply Immediately
E5  [enabled-if E2] SetEvent(32)          queue one more image after this run
```

**Gotchas:**

- **SetEvent(32) requirements.** It needs Trigger Type Single and the Manual Trigger source; at most 30 events can be
  queued.
- **Report only the final image.** The PLC must not trigger during a retake series, so report a result only when E2
  is 0 (inferred).
- **Exposure switching Online.** The exposure known issue from P01 applies here too.
- **Missed triggers.** A missed trigger breaks the burst count, so check `Event(0)`.

## P14 Routing with enable conditions

Run only the tools a part needs. Seen in 12 field jobs (12 families) that gate vision tools with enable conditions;
classifier routing in 2 (one project) and block On/Off switches in the stock snippets.

```text
A29 EdgeAIClassify(...)                   first decision: which view or variant
A30 Exact(E29,"ViewA")     A31 Exact(E29,"ViewB")
A35 [enabled-if A31] EdgeAIClassify(...)  runs only for ViewB parts
A45 [enabled-if A30] EdgeAIClassify(...)  runs only for ViewA parts
C20 If(And(C17=1,C18=1,C19=1),1,0)        the decision includes the route (C17 = ViewA selected)
A5  ListBox("Off","On")   B5 $A$5   every cell of the block [enabled-if $B$5]   (stock snippet block switch)
```

The same gating skips inspection rows when the locator found nothing (`[enabled-if Found]`), and on firmware 26.1 and
later skips a slow tool when the job timer is short (P08). Route to an Edge AI tool only where rules cannot decide:
a rule-based router (a PatMax score, a histogram) is faster and needs no licence.

**Gotchas:**

- **Stale values.** A cell that does not run keeps the previous image's result. Every decision must AND its route
  condition, as the routing field jobs do, or the old value leaks into the next part.
- **Jump is not a branch.** It only moves the editor's cursor.
- **Copying cell states.** A relative reference in a cell state moves when the cell is copied; an absolute one does
  not.

## P15 Confirmation over images

Software debounce: a value must hold for several images. From the help; the pieces (GetMin and GetMax of a
ShiftRegister) are seen in 2 field jobs.

```text
D2  ShiftRegister($A$0,Flag,3,0)
D3  GetMin(D2)                            1 only if the last 3 images were all 1
D4  GetSum(D2)>=2                         2 of the last 3
```

Electrical debounce is set elsewhere: trigger Debounce 0-10 ms in the Acquisition panel, and input Debounce Duration
in µs in Discrete I/O Settings (not on the trigger line). Use the image vote for flickering signals, such as lamp
states or presence on a moving line, where one image must not flip an output (inferred).

**Gotcha:** after a Reset the first value fills all three steps, so reset only to a known state.
