---
id: communications
title: In-Sight communications and PLC integration
covers: EtherNet/IP, PROFINET, SLMP, Modbus TCP, EtherCAT, OPC UA, Native Mode, Telnet, TCP/IP, FTP, SFTP, MQTT, UDP trigger, FormatOutputBuffer, WriteResultsBuffer, FormatInputBuffer, ReadUserDataBuffer, ReadLatchedUserDataBuffer, GetBufferData, CombineOutputBuffers, Event, WriteDiscrete, ReadDiscrete, discrete I/O, Signal Type, WriteImage, WriteData, TCPClient, TCPServer, WriteDevice, ReadSerial, WriteSerial, AutoFocus, Trigger, Job Pass/Fail cell, trigger sources, Studio 5000, RSLogix 5000, AOP, EDS, GSDML, job change, Edge AI licence, ViDi licence, FSU, CodeMeter
sources: Vision Suite 25.2 spreadsheet help on docs.cognex.com, read 2026-11-03 (FormatOutputBuffer WithErr, WriteDiscrete); installed In-Sight 26.2 help read through the connector on 2026-11-05 (WriteDiscrete, TCPClient, TCPServer, ReadLatchedUserDataBuffer, FormatOutputBuffer); Communications/Cognex Rockwell Quick Start Guide ISVS 09012023.pdf (rev 1, September 2023); ISE Communications Guide/Cognex Rockwell Quick Start Guide ISE 2023 11 01.pdf (rev 1, October 2023); Communications/Integration with RSLogix v1.pdf (rev 1.0, 2017 August 11); Communications/How to Update Your IS ViDi Licenses.pdf (undated, In-Sight ViDi 1.5); Communications/Industrial_Protocols_Manual.pdf (DataMan, 2025 September 26, rev 25.3.2.2); Communications/CommunicationsAndProgramming.pdf (DataMan, 2025 September 26, rev 25.3.2.2); In-Sight Spreadsheet Help (installed, rev 26.2.0.88, 2026 August 08); In-Sight 26.2.0 FFP folder (installed); review of the user's own Vision Suite jobs (101 jobs, firmware 24.2-26.2, anonymised)
---
# In-Sight communications and PLC integration

How an In-Sight Vision Suite spreadsheet job (IS2802, 3800, 3900, 6900 Controller, 8900, L38; the IS2800 and IS2801 only
through EasyBuilder) exchanges triggers, results and recipe data with PLCs, robots and PCs: protocols, the spreadsheet
functions, discrete I/O, image and data files, TCP and serial strings, the handshake bits, a Rockwell Studio 5000 recipe,
network triggering, gotchas and Edge AI / ViDi licensing. Values are from the In-Sight 26.2 help unless marked "2023 guide"
(Rockwell quick start for ISVS cameras) or "2017 guide" (RSLogix integration, In-Sight Explorer firmware 4.x/5.x). Patterns
marked "the user's jobs" come from a review of the user's own Vision Suite jobs (101 jobs, firmware 24.2-26.2); new jobs
target firmware 26.2 or newer.

## Protocols at a glance
| Protocol | Partner | In-Sight role | Notes |
|---|---|---|---|
| EtherNet/IP | Rockwell ControlLogix / CompactLogix | Adapter: implicit cyclic I/O (input assembly 13, output 22, up to 496 bytes each way, RPI 2-8000 ms) plus explicit CIP messages to the Vision Object (class 0x78) | EDS in ...\FFP\EDS, optional AOP; TCP/UDP 44818, UDP 2222 |
| PROFINET | Siemens S7 (TIA Portal, SIMATIC Manager) | IO-Device, Class B GSDML | GSDML in ...\FFP\GSD; Station Name = PROFINET device name; UDP 34964, SNMP 161/162; "Enable Traffic Control" for busy networks without QoS switches |
| SLMP | Mitsubishi (GX Works) | Scanner: the camera initiates reads/writes of PLC devices | 3800 and 3900: Ethernet 0 port only; TCP 32704-32768 |
| Modbus TCP | Any Modbus TCP client | Server: coils, discrete inputs, holding and input registers | Added in ISVS 23.2.0; port 502 per the DataMan manual's general statement (not in the In-Sight port table) |
| EtherCAT | EtherCAT masters | Slave | Only some models; 26.2 ships ESI files only for IS3900 and IS6900 |
| OPC UA | SCADA, MES, OPC clients | Server, port 4840, job tags and system tags, methods | Max 3500 tags, strings max 256 chars, up to 5 clients (26.1); optional secure channel with certificate |
| Native Mode | PC apps, Telnet, robots, PLC string blocks | ASCII 2-letter commands | Telnet port 23, off by default; also via Modbus String Command block, SLMP string blocks, EIP explicit (service 0x34), MQTT, USB serial |
| TCP/IP sockets | Robots, PCs | TCPClient / TCPServer device + WriteDevice / ReadDevice | Build messages with FormatString |
| Files | FTP/SFTP/TCP servers | WriteImage, WriteData, WritePointCloud (L38) | Camera FTP server port 21, passive 51000-51050; argument orders in "Images, data files, TCP and serial" |
| MQTT | Brokers | Enterprise Connectivity utility, MQTT v3.1.1 or v5, TLS / mTLS | Metric forwarding, Native Mode over MQTT |

- Select the protocol in ISVS Home > select camera > Industrial Ethernet utility: None, EtherNet/IP, PROFINET, SLMP, Modbus TCP
  Server, EtherCAT. Only one of these is active; OPC UA server and Telnet server are separate checkboxes in the same dialog.
- Signals are the same set for every protocol, mapped differently (separate tables per protocol; the 6900 has its own mappings).
- L38 datasheet protocol list: TCP/IP, PROFINET, EtherNet/IP, SLMP, Modbus TCP, (S)FTP, RS-232C.

## Sending results to the PLC (spreadsheet)
1. FormatOutputBuffer(WithErr, Format, Value1, ...) packs cells. WithErr 0 (default) puts the data in the buffer even when an input
   is #ERR; 1 makes the cell #ERR and stores nothing (help; what an #ERR value becomes in the buffer is not documented). Type codes: b bit (1 byte), i int8, u uint8, il int16, ul uint16,
   d int32, f float32, uq uint64, sN string of N bytes, ~sN byte-swapped string; colon separated, e.g. "d:d:f:d:s32". The Format
   argument is limited to 256 characters; split long layouts across buffers with offsets ("0il:2il:4il").
2. WriteResultsBuffer(Event, InspectionID, Buffer, ResultCode, Protocol, ByteWordOrder): Event usually $A$0 (or an Event/Button
   cell); InspectionID $A$0 = the acquisition ID; ResultCode fills the Inspection Result Code field; Protocol 1 EtherNet/IP,
   2 PROFINET, 3 SLMP, 4 Modbus TCP, 100 = active protocol; order 0 big endian, 1 little, 2 big + word swap, 3 little + word swap,
   100 default. Returns #ERR if inputs are invalid or no client is connected. Required for Inspection Completed and Job Passed to
   update (26.2 signal help).
3. The write is queued just after spreadsheet execution and reaches the PLC on the next RPI: the PLC must read on Results Valid.

EasyBuilder: Communication step > Add Device > PLC/Motion Controller > manufacturer > protocol, then the Format Output Data / Format
Input Data tabs. Output is sent after job execution, input read after acquisition; user data lags one trigger (no external events).

## Receiving data from the PLC
1. FormatInputBuffer("d:d:f:d:s32") describes the layout (same type codes).
2. ReadUserDataBuffer(Event, Buffer, Protocol, ValidateConnection, ByteWordOrder) copies the User Data area when Event fires.
   #ERR if no cyclic connection (with Validate) or nothing written since the connection started.
3. GetBufferData(ReadBuffer, Index) returns element Index (0-based).
4. ReadLatchedUserDataBuffer latches User Data on the trigger rising edge (hardware or protocol trigger) and carries it with the
   image; Event must be A0, an Event or a Button; max 4000 bytes. Its help numbers protocols 0-3 instead of 1-4: use 100.
5. Event(200) to Event(207) = External Event 0-7, raised by the PLC External Event bits, SetEvent, a Button or SE/SW Native Mode
   commands. Pattern from the 2023 guide: Event(200) cell, a Count of it for debugging, FormatInputBuffer, ReadUserDataBuffer on the
   event cell, then GetBufferData for indexes 0-4.
6. Default byte order (100): EtherNet/IP little endian, PROFINET big endian, SLMP little endian, Modbus TCP big endian.
7. Per-image variant (what all three of the user's jobs that read PLC data do): `ReadUserDataBuffer($A$0,<format>,100,1,
   <order>)` reads, once per image, the data the PLC set before the trigger. Then one `GetBufferData(<read cell>,i)` per
   field into a named Setting cell. None of the user's jobs turns PLC data into settings yet; the robot jobs choose their
   recipe from discrete inputs instead (see "Event-driven sequences").

Sizes: EtherNet/IP Inspection Results 484 bytes (input bytes 16-499), User Data 488 bytes (output bytes 8-495); EDS-generated
profiles connect up to 496 bytes. Modbus TCP: Inspection Results words 6-2004, User Data words 1-2000, String Command up to 960 words.

## Discrete I/O in the spreadsheet
- `WriteDiscrete(Event, StartBit, NumberOfBits, Value[, OverrideOutputDelay, OutputDelayMs])` writes a word: Value is the
  decimal of the written bits, bit 0 = StartBit. The 26.2 help syntax line omits Value, but its parameter table and its
  'Write Multiple Output Lines' example use all six arguments: `WriteDiscrete($A$0,0,4,$D$3,0,0)`. OverrideOutputDelay only
  works when Output Delay is enabled in Discrete I/O Settings; otherwise the cell returns #ERR. The user's jobs pass 4.
  Value is a positive integer; the cell holds the value written, or #ERR for an invalid input (help). The maximum value
  depends on the bits written, so a value wider than its bits is an invalid input: #ERR (the bench refuses it too).
- `ReadDiscrete(Event, StartBit, NumberOfBits)` returns the decimal of the input bits. `Event(100+n)` fires on the rising
  edge of discrete input n (`Event(101)` = IN1).
- Discrete outputs run Online only. In the emulator or offline the cells show `#ERR Discrete output functions cannot run
  offline`. On a camera they can show `Failed to write to Discrete I/O` / `Failed to read from Discrete I/O`. Treat those
  as expected offline. `Error in input arguments` and `Input argument is out of range` are real argument errors.
- On the camera: Discrete I/O Settings > Signal Type = Programmed for every output line the job writes, and the shared
  lines (INOUT2/INOUT3) set to input or output (26.2 help example). Signal type, line direction and output delay are
  device settings and are not stored in the job.

| Model | WriteDiscrete start bit max / bits max | ReadDiscrete start bit / bits |
|---|---|---|
| 2800 | 6 / 7 (4 output lines + 3 output LEDs) | 1-3 / 1-3 |
| 3800, 3900 | 5 / 6 | 1-3 / 1-3 |
| 8900 | 3 / 4 | not listed (the only input is the trigger) |
| 6900 | 15 / 16 | 2-5 / 1-4 |
| L38 (3D help) | 3 / 4 | not supported |

IN0 is the acquisition trigger, so inputs start at bit 1. On the 2800 (help examples) output bits 0-3 = OUT0, OUT1,
INOUT2, INOUT3, and `ReadDiscrete($A$0,2,2)` reads INOUT2 (bit 0) and INOUT3 (bit 1).

Packed output word (the Vision Suite Outputs snippet; 29 of the user's jobs carry it). One row per line, then one write:

```text
S68 0                      S69 S68+1 ...                line number
T68 {Result_Fail}          (0 for spare lines)          value for this line
U68 ListBox("None","On","Off")                          force for commissioning
V68 Status(Switch($U68,0,0,$T68,1,1,0,0),"","","",65280,0x808080,16711680)   value with force
W68 $V68*Power(2,$S68)                                   weight
W67 Sum($W$68:$W$83)                                     packed word (the snippet has 16 rows)
Y67 WriteDiscrete($A$0,0,<lines>,$W$67)                  one write per image
```

`<lines>`: at most 7 on the 2800, 6 on 3800/3900, 4 on 8900/L38 and 16 on the 6900. The snippet writes
`WriteDiscrete($A$0,0,7,$W$67)` on every model, which is over the documented 3800/3900 limit.

Decode inputs (snippet): `Y56 ReadDiscrete($A$0,1,3)`, then for line n `If(BitAnd(ErrFree($Y$56),Power(2,n-1)),1,0)`.
None of the 28 snippet jobs uses the decoded inputs.

Polarity: 21 of the user's jobs put Job.Fail on OUT0 (reject = 1), and 2 more output 1 when a defect is present. 5 drive
a pass/1 level, and two of those always output 1. Agree with the PLC programmer which state is safe when the camera is off,
offline or changing jobs: a pass = 1 line drops to 0, which reads as reject.

Other patterns from the user's jobs:
- Set/reset from buttons (one job): `WriteDiscrete($B$4,0,1,1)` where B4 is a Button cell, and `WriteDiscrete($B$5,0,1,0)`
  where B5 is a second Button. A Button raises an event on press and on release. Do not also write the same bit on
  `$A$0`, or the next image overwrites the button's state (that job does both).
- Never leave a bypass in the value cell: two large robot jobs output `If(Or(...),1,1)`, which is always 1.

## Industrial Ethernet block (as built by the Vision Suite snippet)
Seen in two of the user's jobs (593 and 1,325 cells). The byte-order list, the 2 x 4 output grid and CombineOutputBuffers
are from the snippet; the field formats and the input decode are the suggested use.

```text
Y14 ListBox("Big endian","Little endian","Big endian with 16-bit word swapping","Little endian with 16-bit word swapping","Default")
Z14 Switch($Y$14,0,0,0,1,1,2,2,3,3,4,100)                 byte/word order code (index 4 -> 100 = protocol default)
S16 FormatInputBuffer("d:f")                               PLC -> camera layout
T16 ReadUserDataBuffer($A$0,$S$16,100,1,$Z$14)             read on each image
U16 GetBufferData($T$16,0)    U17 GetBufferData($T$16,1)   one cell per field (index from 0); feed them to Setting cells
V16 FormatOutputBuffer(0,"b:d:f",{Result_Pass},{Result_PartsFound},{Result_WidthMm})
W16 FormatOutputBuffer(0,"",0)  ... Y17                    spare buffers (2 x 4 grid V16:Y17)
Z16 CombineOutputBuffers($V$16:$Y$17)                      max 128 elements and 4,000 bytes
Z17 WriteResultsBuffer($A$0,$A$0,$Z$16,{Result_Pass},100,$Z$14)
```

- Protocol 100 = the enabled protocol. Three of the user's four PLC jobs pass 1 (EtherNet/IP). Use 100 unless the job only
  ever talks EtherNet/IP.
- Send measurements as `f` (float32), or scale and round them into `d` (int32): `Round({Result_WidthMm}*1000,0)`. `il` is
  int16 (max 32767). Two of the user's jobs pack measurements such as 343.42 and 7160.59 as `d` and lose the fraction.
- ResultCode is an integer agreed with the PLC programmer; the user's jobs use 0, -1, the Job.Pass cell or a mask compare.
  Also select the pass cell as the Job Pass/Fail cell, so the protocol Job Pass bit matches.
- WriteResultsBuffer and ReadUserDataBuffer return #ERR when no PLC connection exists (help), so expect #ERR in the emulator.
  `FormatInputBuffer("")` is an argument error (seen in one job), not an offline error.
- PLC-triggered job: trigger source Factory Protocols only (mask 16), as in the user's 593-cell job.

## Event-driven sequences (robot or discrete handshake)
Events sequence work that one acquisition per trigger cannot do: several images with a different focus or exposure each,
started from a discrete input, or a cell state toggled by a button or a PLC event. The inspection itself stays on `$A$0`.
From the user's two robot-cell jobs (4,766 and 3,376 cells; trigger sources input line + manual, mask 3), with a simpler
recipe decode:

```text
B2  Event(101)                                 IN1 rising edge (robot: part in place)
B3  ReadDiscrete($B$2,2,2)                     recipe bits IN2..IN3 on that edge (shared lines set to input)
B4  Choose($B$3,<exp_a>,<exp_b>,<exp_c>,<exp_d>)   exposure per recipe (index from 0)
B5  ApplyAcquisitionSettings(1,$B$4)           create by dragging Exposure from the AcquireImage property sheet
B6  AutoFocus($A$0,<x>,<y>,<w>,<h>,$B$2,0)      focus on the same edge (never on Event(3) or the acquisition)
B7  Event(3)                                   AutoFocus complete
B8  Trigger($B$7,1,200)                        one acquisition; Online only, max 30 acquisitions, interval max 10000 ms
B9  Event(1)                                   acquisition job complete (end of the spreadsheet run)
B10 WriteDiscrete($B$9,1,1,{Result_Pass})      OUT1 only after the inspection finished
```

- The jobs themselves read `ReadDiscrete(B2,1,2)` and `ReadDiscrete(B2,1,3)` (from IN1) and choose the exposure with nested
  `If(And(...))`. On IN1's rising edge the first bit of those reads is normally 1 (inferred), so reading from bit 2 is simpler.
- Online, AutoFocus does not fire a trigger when it completes (help), hence `Event(3)` -> `Trigger`.
- ApplyAcquisitionSettings typed or pasted as text has no parameter binding (help), so add it in the editor. When reading a
  job, its bound parameters are in the cell state (`boundArgs`), not the formula.
- Gate a write on `Event(1)` when the line must change only after the result is final. Use `$A$0` for a level written with
  each image.
- `Event(200)`-`Event(207)` = External Events 0-7 (PLC External Event bits, SetEvent, Button, Set Event / Set Event and Wait
  Native Mode commands). One job counts them with `Count($F$0,9999999,0,0)` and uses one as the Reset of its
  `ShiftRegister($A$0,value,steps,$F$0)` cells.
- The jobs use `Button(name,-1)` (10 cells) and `Button(name,32)` (1 cell). 32 is the Manual Acquire event code; the
  meaning of the Button argument is inferred from the Event help.

## Images, data files, TCP and serial (argument orders as stored in the user's jobs)
Run-time history is never kept on the camera: images and result logs leave it only by FTP or SFTP to the user's own
server. Keep credentials in edit controls, never in the formula: `EditString(63)` <ftp-host>[:port], `EditString(255)`
<user>, `EditPassword(20)` for the password (masked; stored encrypted). The Vision Suite FTP snippet in 28 of the user's
jobs uses a plain `EditString` for the password: change it to `EditPassword`. A host or user typed literally travels with
every copy of the job.

Image on FAIL only, with a file-name-safe timestamp (the WriteImage cell is enabled by H40, as the snippet does):

```text
B40 EditString(63)        <ftp-host>      C40 EditString(255) <user>      D40 EditPassword(20)
E40 CheckBox("Save FAIL images only")
E40 Now($A$0)                                              its own cell: GetClock(Now(...)) is refused at paste
F40 GetClock($E$40,"%Y%m%d_%H%M%S")                        no / or : in file names
G40 Concatenate("<line-id>_",$F$40,"_",{Result_Code})
H40 If($E$40,{Result_Fail},1)
I40 [enabled-if $H$40] WriteImage($A$0,$A$0,1,$B$40,$C$40,$D$40,"<folder>",$G$40,1,-1,0,1)
```

WriteImage, 12-argument form (all 30 cells in the user's jobs, firmware 24.4-26.2): Image, Event, Storage (0 local, 1 FTP,
2 SFTP; the help also lists a TCP server), Server, User, Password, File Path, File Name, Format (0 BMP, 1 JPEG, 2 PNG),
Max Append (-1 = no counter, otherwise the counter wraps at that value), Reset, Overlay Graphics (0 off, 1 SVG file,
2 render on image). The 26.2 help syntax line shows 18 arguments: Block Execution and Timeout after Password, Resolution
after Format, and three file-cleanup arguments at the end. Its parameter table has no Resolution row. Do not mix the two
orders. Both of the user's active image saves write every image to FTP with no gate. Writing every image to Local Device
can exhaust the camera's storage (help).

CSV log, 10-argument WriteData (all 28 cells): Data, Event, Storage (0 local, 1 FTP, 2 SFTP; the snippet list adds
3 'MQTT Server'), Server, User, Password, File Path, File Name, Format (0 TXT, 1 HTML, 2 XML, 3 CSV; the snippet list adds
4 JSON, 5 no type), Append (0 overwrite, 1 append). Format comes before Append, as in the help's parameter table; the
help's 15-argument syntax line puts Append first. The MQTT and JSON options are not in the 26.2 help, so verify them on
the camera.

```text
J40 FormatString("%s,%d,%.3f",$F$40,{Result_Pass},{Result_WidthMm})
K40 WriteData($J$40,$A$0,1,$B$40,$C$40,$D$40,"<folder>","<log-name>",3,1)
```

TCP string to a PLC or robot:

```text
L40 TCPClient("<host>",<port>,0,1000,0,1024)   packet 0 CR+LF, 1 CR, 2 LF, 3 NUL, 5 custom terminator (arg 5); Packet 4 and 6 are taken without #ERR but the client never connects and sends nothing (measured); a FormatOutputBuffer buffer through WriteDevice goes out as the terminator alone, so send text (Stringf); timeout 1000-15000 ms
M40 FormatString("%d,%.2f,%.2f,%.2f",{Result_Pass},{Result_X},{Result_Y},{Result_Angle})
N40 WriteDevice($A$0,$L$40,$M$40)
O40 CountError($N$40)>0                         1 = no connection or timeout
```

Connection problems show on WriteDevice. TCPClient itself returns #ERR only for bad arguments, such as an empty host.
Server instead: `TCPServer(<port>,0,0,1024)` with `WriteDevice($A$0,<server cell>,<message>)`; it accepts one connection
at a time. Read incoming text with `ReadDevice(<device cell>)`.

Serial (not in the emulator; the port is set in the Serial Configuration utility): `P40 Event(36)`, `Q40 ReadSerial($P$40)`,
`R40 Stringf($Q$40)` for the text; `WriteSerial($A$0,$M$40,0)` (third argument 1 = raw bytes). Point `GetErrorCode` /
`GetErrorString` at the WriteSerial or ReadSerial cell itself. In all 28 snippet jobs the Read Serial error cells point at
the empty cell next to ReadSerial.

## Handshake signals (EtherNet/IP, ISVS cameras)
Input assembly 13 (camera to PLC):

| Byte | Content (bit 7 to 0) |
|---|---|
| 0 | Online; Offline Reason (3 bits: 0 online, 1 programming, 2 discrete, 3 comms); Acq Error; reserved; Trigger Ack; Trigger Ready |
| 1 | Error; Command Failed; Command Completed; Command Executing; Results Valid; Results Buffer Overrun; Inspection Completed; reserved |
| 2 | Reserved; SystemValidated; Job Pass (bit 4); Exposure Complete (bit 3); reserved; Set User Data Ack (bit 0) |
| 3 | External Event Ack 7-0 |
| 4-15 | Error ID, Command Result Code, Current Job ID, Acquisition ID, Inspection ID, Inspection Result Code (16-bit each) |
| 16-499 | Inspection Results 0-483 |

Output assembly 22 (PLC to camera):

| Byte | Content (bit 7 to 0) |
|---|---|
| 0 | Set Offline; reserved; reserved; Execute Command; Inspection Results Ack; Buffer Results Enable; Trigger; Trigger Enable |
| 2 | Reserved (7-4); Clear Exposure Complete; Clear Error; reserved; Set User Data |
| 3 | External Event 7-0 |
| 4-5 | Command ID (16-bit) |
| 8-495 | User Data 0-487 (bytes 1 and 6-7 reserved) |

- Trigger Ready = online, Trigger Enable set, acquisition trigger = Industrial Ethernet / Factory Protocols, not acquiring. Hold
  Trigger until Trigger Ack, then clear it. Acquisition ID changes per acquisition (set before Trigger Ack when the PLC triggers);
  Inspection ID tells which acquisition a result belongs to.
- Results Valid is set when the result fields are valid and cleared by Inspection Results Ack. Buffer Results Enable queues results
  until each is acknowledged: 16 sets per the 26.2 signal help, 8 per the 26.2 Modbus topic and the 2017 guide. Overrun = dropped
  results. With overlapped processing, enable buffering or latch on Inspection Completed (toggles per inspection).
- Set User Data: the camera latches User Data into a holding buffer and answers Set User Data Ack; the PLC then clears the bit.
  Skipped when "Enable User Data Bypass" is ticked in the Industrial Ethernet configuration (off by default).
- Command ID with Execute Command: 0-999 load job by ID (job file name starting with that number, e.g. 111_myjob.jobx); 0x4000 (16384)
  load job by name (null-terminated name without .jobx in User Data); 0x1007 job validation (result code 0x0010 valid, 0x0011 invalid,
  0x0012 error). Command Result Code 0x0002 = bad command, 0x208D = incompatible with system state.
- Error ID: 0x0100 trigger while Trigger Enable is off; 0x0101 trigger while offline; 0x0400 command already executing; 0x0401 job
  load while online; 0x0402 job not found; 0x0403-0x0405 job validation online / not configured / already running. Hold Clear Error
  until Error drops. Current Job ID = number prefix of the job file name (65535 if none).

## Rockwell Studio 5000 / RSLogix 5000, step by step
Camera (ISVS):
1. Home > select the camera (utilities are disabled while it is open in the spreadsheet) > Network Settings: IP on the PLC subnet.
   3900 and 6900 route factory protocol traffic through one port at a time; the 2023 guide shows "EtherNet/IP is not available on
   ENET 1" for an IS3805.
2. Industrial Ethernet > EtherNet/IP > optionally Enable User Data Bypass > OK; restart (a power cycle may be needed).

Job:
3. Acquisition trigger = Industrial Ethernet / Factory Protocols if the PLC triggers.
4. Result cells > FormatOutputBuffer > WriteResultsBuffer($A$0,$A$0,buffer,code,1 or 100,100). Set the Job Pass/Fail cell if the
   Job Pass bit is used.
5. PLC data: Event(200) (or `$A$0` for data set before each trigger) > FormatInputBuffer > ReadUserDataBuffer >
   GetBufferData. Save the job and go online.

PLC:
6. Install the EDS with the Rockwell EDS Wizard from C:\Program Files\Cognex\In-Sight\In-Sight Vision Suite Editors\In-Sight\
   In-Sight <version>\FFP\EDS (26.2: 2800, 3800, 3900, 6900, 8900 and L38 files). Optional AOP: download from support.cognex.com,
   close Rockwell software, run MPSetup.exe.
7. PLC offline > I/O Configuration > Ethernet > New Module > Cognex In-Sight series (e.g. "In-Sight L38 Series") > Create.
8. Name (tags become Name:I and Name:O), IP address, Module Definition > Change: Data (bidirectional) with input/output sizes (SINT-64
   each in the 2023 guide); keying can be disabled.
9. Connection tab: RPI 2-8000 ms, no more than half the time between job completion and when the PLC needs the data; a needlessly
   fast RPI wastes bandwidth. If the module sticks in Standby, inhibit and re-enable it. Download, check I/O OK.

Ladder (2023 guide sample):
- Trigger Enable = NOT job change in progress. Trigger: request AND Online AND Trigger Ready AND NOT Command Executing latches
  O.Control.Trigger; I.Status.TriggerAck unlatches Trigger and the request.
- Results: one-shot on I.Status.ResultsValid, COP I.InspectionResults[0] into a UDT that mirrors the FormatOutputBuffer layout; set
  InspectionResultsAck while Results Valid is high, clear it when Results Valid drops.
- Data to camera: COP into O.UserData[0], set O.Control.SetUserData, clear it on I.Status.SetUserDataAck, then pulse External
  Event 0 if the job reads on Event(200).
- Job change: latch Set Offline, MOV the job ID (or 16384 plus COP of the name into UserData) into O.Control.CommandID; once Online
  is low, one-shot latch ExecuteCommand; on Command Completed (or Failed) unlatch ExecuteCommand and Set Offline.
- Mixed data types: RSLogix gives the whole InspectionResults array one type, so COP into a UDT; COP Length counts destination
  elements (2 REAL = 4 INT = 8 SINT = 64 bits).

Explicit messages (MSG, CIP Generic, class 0x78, instance 1): Native Mode = Service Type Custom, code 0x34 SendNativeCmd, attribute 0,
source = command string, destination = response tag (26.2). From the 2017 guide (firmware 5.x): 0x0E Get / 0x10 Set Attribute Single,
0x32 Acquire, 0x35 GetInspectionResults (for PLCs that cannot take 260-byte messages), 0x36 Transfer User Data, 0x37 Set User Data;
attribute 0x14 JobName (string with 2-byte length; camera offline).

Legacy (2017 guide): AOP 1.28 needs RSLogix 5000 v15+; EDS profiles v20+; v17-19 EDS plus a copy-rung .L5X; v14-16 Generic
ETHERNET-MODULE plus copy rung; Studio 5000 v21-25 cannot edit EDS assembly sizes (496 bytes). Firmware 5.x used assemblies 13/22,
4.x used 11 or 12 / 21. 26.2 still ships InSight2800_CopyRung.L5X, InSightGenEth2800_CopyRung.L5X and InSight6900_CopyRung.L5X.

## PROFINET (Siemens) in brief
Industrial Ethernet > PROFINET > set Station Name. TIA Portal: Options > Install GSD from ...\FFP\GSD (GSDML V2.44 Class B for 2800,
3800, 3900, 6900, 8900, L38); drag from Other field devices > PROFINET IO > Sensors > Cognex Corp. > Cognex Vision Systems; connect to
the PLC; untick automatic device name and enter the Station Name; download; go online (green status when connected), else right-click the camera > Assign device name.
FFP\TIAPortal holds a "Cognex ProfiNet Tag Generator v3.xlsm" and a TIA Portal integration guide.

## Triggering over the network
- Protocol bit: as above (Factory Protocols trigger source, online, Trigger Enable, Trigger Ready, Trigger, Trigger Ack).
- Native Mode: SE8 or SW8 acquires (SW returns only after acquisition and spreadsheet finish, so the PLC never reads stale results;
  needs trigger type Single; 23.1.1 listed a known issue where SW8 answered early). Returns 1 ok, 0 unknown command, -1 out of range,
  -2 failed or offline, -6 no Full Access. MT = Send Manual Trigger; SE0-SE7 / SW0-SW7 fire External Events.
- Other sources: Network (UDP) packet, WebHMI trigger button, Manual (SetEvent, button). OPC UA cannot use the Industrial Ethernet
  trigger: use a Software trigger and the TriggerManualAcquisition method. 26.1 added overlapping software triggers.
- L38: the 3D help lists only Software and Input Line trigger sources; how a PLC trigger bit maps on the L38 is not stated, so verify.

## Job-level settings the outputs depend on
- The Job Pass/Fail cell (sheet `passFailCell`; condition 11 = fail on #ERR, < 0, = 0, inferred mapping) drives the
  protocol Job Pass bit, the result queue and the HMI. It does not follow inserted rows. In 19 of the user's jobs it watches
  an empty cell after the Job.Pass cell moved six rows down, and in two more it points at a text label. Re-select it after
  inserting rows; the result-queue watch cell drifts the same way. The connector's build does not set it: tell the user
  to select the `Result_Pass` cell.
- Trigger sources (`enabledTriggerSources` bitmask): 1 input line, 2 manual/camera button, 4 Native Mode, 8 UDP,
  16 Factory Protocols, 32 WebHMI. In the user's jobs: 63 (all) in 76, 35 (input line + button + WebHMI) in 19,
  3 (input line + manual) in the 2 robot jobs, 16 (Factory Protocols only) in the PLC-triggered job, and 1 (input line)
  in one job. Restrict the sources in production so a stray UDP or Native Mode trigger cannot fire.
- Trigger delay (0-10000 ms) and debounce (0-10 ms) apply to the Single trigger type. The user's jobs use a 7 ms delay in
  19 jobs and 30 ms in 1; debounce is 0.5 ms in 94 jobs and 0 in the protocol-triggered job.
- Device settings, not in the job export: industrial protocol, Discrete I/O settings (signal type, line direction, output
  delay) and the serial port. Record them in the job report (`application.proposed_system.io` / `communication`).
- Emulator: discrete, serial and protocol I/O cannot run. Expect offline #ERR on those cells and test them on the camera.

## Gotchas
- Changing protocol can need a restart or power cycle. SLMP only on Ethernet 0 on 3800 and 3900.
- Never read on a timer or on Inspection Completed alone: use Results Valid. With buffering, ack every result or results drop.
- User Data Bypass off (default) means no new PLC data reaches the job without the Set User Data / Ack handshake.
- Byte order: Siemens and Modbus default big endian, Rockwell little endian; wrong order shows as garbage floats.
- Strings are fixed size (sN); load-by-name needs a null-terminated name; a Rockwell STRING carries LEN plus DATA.
- Job change: must be offline (0x0401), job must exist (0x0402), takes at least 3-5 s, reloads the WebHMI, de-energises I/O and can
  lose unsaved spreadsheet edits. 2017 guide: Command Completed could time out after 2 s on long loads, so also watch System Busy.
- 2017 guide: soft events used while In-Sight Explorer or VisionView monitors the job can delay inspections in applications timed in
  tens of ms.
- 2023 guide (as of Feb 2023): job pass/fail bit not supported on D900, IS2800, IS3800 and Inspection Result Code only on 2800/3800;
  26.2 documents both. Verify on the installed firmware.
- Firewall: FTP 21 and passive 51000-51050, EtherNet/IP 44818 and 2222, OPC UA 4840, Telnet 23, device discovery UDP 1069.
- The emulator binds everything to ephemeral ports except UDP 1069, so plan PLC protocol tests on a real camera (inference).
- Ground the Ethernet cable shield at the switch end.

## Edge AI (ViDi EL) and In-Sight ViDi licences
- ViDi EL tools were renamed Edge AI in 26.1 (EdgeAISegment, EdgeAIClassify, EdgeAIRead, EdgeAIAnomalyDetect; 3D: EdgeAISegment3D,
  EdgeAIClassify3D). New jobs target firmware 26.2 or newer and use these names; ViDiEL* names appear only in legacy jobs.
- Camera licence upgrade (License Configuration utility, 26.2): order through Cognex, MyCognex account; ISVS Home > select camera >
  License Configuration > Create License Request (camera reboots and is unusable meanwhile) > save <MAC>.WibuCmRaC (default
  Documents\In-Sight Vision Suite) > send to Cognex Support > receive *.WibuCmRaU > Import License Update (reboots). Only the device
  that created the request accepts the update.
- In-Sight ViDi 1.5 free software update (licence guide): D900 request as above (file named with the MAC); USB dongle: CodeMeter
  Control Center > License Update > Create License Request > Extend existing license > Cognex vendor ID starting with "6" (file named
  with the dongle serial). Open a case at support.cognex.com (Create New Support Request) with MAC/serial, the request files and the
  FSU part number: swap the product prefix for FSU (ISD905M-61-3708 to FSU905M-61-3708, ISP3YT-3709 to FSU3YT-3709; the guide's text
  says "INS" for D900 but its example uses ISD). Import the returned files the same way (CodeMeter > License Update > import).
- Emulator: needs an Offline Programming Key (System Settings > Emulator > copy the Offline Programming Reference > support.cognex.com/
  en/InsightEmulatorKey > paste the key). Edge AI tools in the emulator need a licence: a USB licence dongle (user's setup) or a
  Cloud Licence credential file from MyCognex imported in CodeMeter Control Center (PC must stay online; a 23.1.1 known issue: a
  network drop or removed cloud dongle while using EL tools gave licence errors and crashed the emulator).
- L38 product IDs: -SA includes the AI tools, -SR is rule-based only.

## Job design notes
- Define the result map first (cell, type, bytes, offset) and give the PLC programmer the matching UDT; keep EtherNet/IP results
  within 484 bytes and user data within 488 bytes, or split.
- Send Result_* cells through one FormatOutputBuffer; include a pass/fail integer or bit and use the ResultCode; let Inspection ID pair
  results with triggers.
- Recipe values: write Setting_* cells from ReadUserDataBuffer on an External Event (or on `$A$0` for data set before each
  trigger), which is faster than a 3-5 s job change.
- Images and logs: gate WriteImage to FAIL images (or a check box), send them and the CSV log to the user's own (S)FTP server,
  and keep host, user and password in EditString / EditPassword cells.
- Speed_TotalMs covers acquisition and spreadsheet time only; the PLC sees results up to one RPI plus one PLC scan later.
- Robots: TCP/IP strings (TCPClient + WriteDevice) or Native Mode; Siemens: mind big-endian floats; Mitsubishi: SLMP scanner settings
  live on the camera side.

## Sources
- Communications/Cognex Rockwell Quick Start Guide ISVS 09012023.pdf - Rockwell PLC comms basics for ISVS cameras, rev 1, September
  2023 - EDS path, module setup, sample ladder, buffers, User Data Bypass, timing (pages 6-17, 24-27 rendered).
- ISE Communications Guide/Cognex Rockwell Quick Start Guide ISE 2023 11 01.pdf - same for In-Sight Explorer cameras, rev 1,
  October 2023 - soft event pattern, explicit job change message.
- Communications/Integration with RSLogix v1.pdf - Integration of In-Sight with AB PLCs running RSLogix, rev 1.0, 2017 August 11 -
  assemblies, Vision Object services, legacy RSLogix versions, timing caveats.
- Communications/How to Update Your IS ViDi Licenses.pdf - In-Sight ViDi 1.5 FSU licence guide (undated) - procedure, FSU numbers.
- Communications/Industrial_Protocols_Manual.pdf and CommunicationsAndProgramming.pdf - DataMan manuals, 2025 September 26, rev
  25.3.2.2 - DataMan-specific; used only for the Modbus port 502 statement and RPI background.
- Communications/Reader_Configuration_Codes.pdf - DataMan configuration codes - reviewed, not relevant to In-Sight.
- In-Sight Spreadsheet Help rev 26.2.0.88, 2026 August 08 (installed) - protocols, assemblies, signals, error codes, functions,
  Native Mode, OPC UA, ports, PROFINET/SLMP setup, licensing, emulator key, release history.
- In-Sight 26.2.0 FFP folder (installed) - EDS, GSDML, ESI, copy-rung and TIA Portal file names.
- Review of the user's own Vision Suite jobs (101 exported jobs, firmware 24.2-26.2; anonymised, counts only) - discrete I/O,
  Industrial Ethernet, event, image, data, TCP and serial patterns, the Job Pass/Fail cell and trigger-source settings.
