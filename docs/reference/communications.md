---
id: communications
title: In-Sight communications and PLC integration
covers: EtherNet/IP, PROFINET, SLMP, Modbus TCP, EtherCAT, OPC UA, Native Mode, Telnet, TCP/IP, FTP, SFTP, MQTT, UDP trigger, FormatOutputBuffer, WriteResultsBuffer, FormatInputBuffer, ReadUserDataBuffer, ReadLatchedUserDataBuffer, GetBufferData, Event, Studio 5000, RSLogix 5000, AOP, EDS, GSDML, job change, Edge AI licence, ViDi licence, FSU, CodeMeter
sources: Communications/Cognex Rockwell Quick Start Guide ISVS 09012023.pdf (rev 1, September 2023); ISE Communications Guide/Cognex Rockwell Quick Start Guide ISE 2023 11 01.pdf (rev 1, October 2023); Communications/Integration with RSLogix v1.pdf (rev 1.0, 2017 August 11); Communications/How to Update Your IS ViDi Licenses.pdf (undated, In-Sight ViDi 1.5); Communications/Industrial_Protocols_Manual.pdf (DataMan, 2025 September 26, rev 25.3.2.2); Communications/CommunicationsAndProgramming.pdf (DataMan, 2025 September 26, rev 25.3.2.2); In-Sight Spreadsheet Help (installed, rev 26.2.0.88, 2026 August 08); In-Sight 26.2.0 FFP folder (installed)
---
# In-Sight communications and PLC integration

How an In-Sight Vision Suite spreadsheet job (3800, 3900, 6900 Controller, 8900, L38; the 2800 through EasyBuilder) exchanges
triggers, results and recipe data with PLCs, robots and PCs: protocols, the spreadsheet functions, the handshake bits, a Rockwell
Studio 5000 recipe, network triggering, gotchas and Edge AI / ViDi licensing. Values are from the In-Sight 26.2 help unless marked
"2023 guide" (Rockwell quick start for ISVS cameras) or "2017 guide" (RSLogix integration, In-Sight Explorer firmware 4.x/5.x).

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
| Files | FTP/SFTP/TCP servers | WriteImage, WriteData, WritePointCloud (L38) | Camera FTP server port 21, passive 51000-51050 |
| MQTT | Brokers | Enterprise Connectivity utility, MQTT v3.1.1 or v5, TLS / mTLS | Metric forwarding, Native Mode over MQTT |

- Select the protocol in ISVS Home > select camera > Industrial Ethernet utility: None, EtherNet/IP, PROFINET, SLMP, Modbus TCP
  Server, EtherCAT. Only one of these is active; OPC UA server and Telnet server are separate checkboxes in the same dialog.
- Signals are the same set for every protocol, mapped differently (separate tables per protocol; the 6900 has its own mappings).
- L38 datasheet protocol list: TCP/IP, PROFINET, EtherNet/IP, SLMP, Modbus TCP, (S)FTP, RS-232C.

## Sending results to the PLC (spreadsheet)
1. FormatOutputBuffer(WithErr, Format, Value1, ...) packs cells. Type codes: b bit (1 byte), i int8, u uint8, il int16, ul uint16,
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

Sizes: EtherNet/IP Inspection Results 484 bytes (input bytes 16-499), User Data 488 bytes (output bytes 8-495); EDS-generated
profiles connect up to 496 bytes. Modbus TCP: Inspection Results words 6-2004, User Data words 1-2000, String Command up to 960 words.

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
5. PLC data: Event(200) > FormatInputBuffer > ReadUserDataBuffer > GetBufferData. Save the job and go online.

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
  EdgeAIClassify3D).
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
- Recipe values: write Setting_* cells from ReadUserDataBuffer on an External Event, which is faster than a 3-5 s job change.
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
