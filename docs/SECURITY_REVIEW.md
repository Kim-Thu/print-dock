# Security review (Phase 6)

Scope reviewed against the implementation on master:

- Input validation: typed server/share/IPP targets; shell metacharacters,
  embedded URI credentials and path separators rejected (issue #4, #21).
- Process execution: Linux tools run through the safe process adapter
  (PATH-resolved executable name, ArgumentList, timeout, output cap);
  no shell, no user input concatenated into command strings.
- Elevation: app runs asInvoker/non-root; only the confirmed repair action
  relaunches elevated (UAC runas / pkexec) with one repair id and exact
  target arguments; cancelling elevation is a normal Skipped result.
- Repairs: risk ceiling L1-L2 enforced in the orchestrator; L3 system
  configuration (registry) is never executed; precondition + confirmation
  + snapshot evidence + separate verify; exact-target only.
- Secrets: no credential persistence; URI user-info rejected/redacted;
  session log and support report redact sensitive keys/tokens.
- Dependencies: NuGet audit enabled for all packages
  (`NuGetAudit` + `NuGetAuditMode=all` in Directory.Build.props), so CI
  restore fails on known-vulnerable packages.

Open items needing real hardware: startup/memory measurement,
accessibility/native dialog verification, guarded integration tests with
real printers (QA matrix), code-signing decision.
