# In-Sight Vision Suite `.jobx` / `.cxdx` file format

How the connector reads these files. Everything here was confirmed by round-tripping all of the
`.jobx`/`.cxdx` files in a real workspace (firmware 23.1 through 26.2) byte for byte. Run
`bin\isvs-mcp.exe --selftest` to repeat that check on your own files.

## Container

A `.jobx` (job) or `.cxdx` (snippet) is a **tar archive** with classic V7 headers:

- There's no `ustar` magic and no long-name extensions. Names are 100 characters or fewer.
- Mode is `664`, uid is `0`, the gid field is empty, and mtime is `0`.
- The checksum field is written as 6 octal digits, then NUL, then a space.
- The archive ends with two 512-byte zero blocks and has no extra blocking.

### Job (`.jobx`) entries

| Entry | Content |
|---|---|
| `data/<id>` | Binary model data, such as a trained PatMax pattern. Cells point to these files through a `FileRef` in their state. |
| `sheets/<id>` | The spreadsheet (sheet JSON, obfuscated as described below). |
| `computeResourceOrchestrator/<id>` | JSON, e.g. `{"slots":[]}` |
| `JobValidationSet/<id>` | JSON validation-set definition |
| `EdgeAgentAdapterConfig/<id>` | JSON |
| `Job.json` | The manifest (plain JSON) |
| `Job.json.sig` | Base64 of a 32-byte **keyed signature** created by Cognex software |

The `<id>` names are 64-character hex digests that are **not** a plain SHA-256 of the content.
They're part of Cognex's integrity scheme.

### Snippet (`.cxdx`) entries

`version`, `range` (for example `A0:F12`), `snippet.json` (sheet JSON, obfuscated as described below) and `snippet.json.sig`.

## Sheet obfuscation

Sheet payloads are XOR-ed with a repeating 4-byte key. Every sheet begins with the plaintext
`{"$type"`, so the connector recovers the key from the first four bytes. No key is stored in this
repo.

## `Job.json` (manifest)

```text
AcqSettings            camera acquisition: exposure, gain, numRows/numCols, trigger sources, HDR,
                       ... plus <name>Range / <name>Values describing what the camera allows
EdgeAgentAdapterConfig FileRef
JobID                  GUID
JobSettings            HMI pages, recording, result queue, easy view
JobValidationSet       FileRef
JobVersion             e.g. "24.4"
Metadata               { CameraType: "IS3812M", FirmwareVersion: "26.2.0 (4052)", JobType: "Spreadsheet" }
Sheets                 { "Inspection": FileRef }
computeResourceOrchestrator FileRef
```

A `FileRef` is `{"$type":"FileRef","id":"<entry name>"}`.

## Sheet JSON

```text
{ "$type":"Sheet", "cells":[...], "columnWidths":[], "coreThreshold":0.05, "metadata":{},
  "outputs":"", "passFailCell":"", "passFailCondition":11, "processingCores":1,
  "rowHeights":[], "timeout":60000 }
```

`cells` is sorted row-major. Each cell is a 12-element array:

| # | Field | Example |
|---|---|---|
| 0 | address | `"A0"` (rows start at 0; columns A–Z; rows 0–399) |
| 1 | expression | `"AcquireImage()"`, `"'Label"` (text cell), `"0"` |
| 2 | enable | `1`, or a cell reference such as `"P9"` (the cell runs only when P9 is true) |
| 3 | cached result | number, string, `{"$type":"Error","message":"...","status":-2147483648}`, `{"$type":"Image",...}` |
| 4 | cell name | `"Job.Pass"` |
| 5 | editor state | `EditInt`: `{"max":255,"min":0,"value":150}`; regions: `{"$type":"Byte[]","sz":71,"base64":"..."}`; trained models: `FileRef` |
| 6 | cell style (CSS) | `".cell {font: bold 9pt Arial ; }"` |
| 7 | graphics style | `"stroke-width:4"` |
| 8 | tool or snippet tag | GUID |
| 9–11 | reserved | `0` |

## Signing

The firmware rejects an archive whose signature doesn't verify; the runtime contains the message
`Invalid job signature`. Only Cognex software can produce a valid signature. The connector:

- reads signed files without changing them;
- writes new jobs **without** `Job.json.sig` and names new sheet entries by their own SHA-256;
- never copies, reuses or forges a signature.

Whether an unsigned job opens depends on how the firmware treats unsigned files. The README
explains how to test this, and how to get a signed job through Vision Suite.
