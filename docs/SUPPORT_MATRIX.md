# Support matrix

| Area | Supported | Notes |
| --- | --- | --- |
| Client OS | Windows 10/11 x64, Linux x64 (systemd + CUPS) | App never runs elevated/root by default |
| Runtime | .NET 10 LTS, Avalonia 12.2.2 | Self-contained publish, no runtime install needed |
| Protocols | SMB shared printer, IPP/IPPS | Protocols are modeled separately from OS |
| Windows diagnostics | Environment/elevation, spooler, inventory, driver, queue, remote shares, RPC policy (read-only) | Non-admin |
| Linux diagnostics | Distro/kernel, CUPS capability/queues/jobs, Samba capability, IPP/SMB connectivity | Non-root; CUPS/Samba absence is Unavailable, not an error |
| Repairs (L1-L2 only) | Spooler restart, stale connection reconnect, CUPS restart, exact queue enable | Plan + confirmation + least-privilege elevation + verify; no registry mutation |
| Not supported | macOS client, registry auto-fixes, driver package removal, global CUPS config rewrite | See research docs for 0x0000011b / 0x00000709 guardrails |

Startup/memory budget (ADR 0002): measure on real Windows/Linux hardware
before first release tag and record numbers here; CI build alone is not
evidence. Accessibility/native dialogs likewise need real-machine checks.
