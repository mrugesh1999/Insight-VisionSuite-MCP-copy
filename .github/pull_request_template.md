## What and why

<!-- What does this change, and why? Link the issue if there is one. -->

## How I tested it

- [ ] `.\build.ps1` builds, and the automatic **build** check on this pull request is green
- [ ] `bin\isvs-mcp.exe --selftest` reports `0 failed` (if job reading changed)
- [ ] Tried in Vision Suite on the demo (`examples/demo-ring-check`) or a scratch job - **not** a customer's job
- [ ] Tried in Claude (Desktop or Code), if tools, panels or instructions changed

## Checklist

- [ ] No customer data: images, jobs, account names or screenshots of real parts
- [ ] Docs, README and `CHANGELOG.md` updated if behaviour changed
- [ ] No code that writes, edits or signs `.jobx` files; Vision Suite still saves every job
