# ADR-002: SQL Server, through the .NET backend, is the only system of record

**Status:** Accepted, 23 Nov 2026, by the CTO.

## Context

Today data lives in two places. The .NET backend's SQL Server holds users, companies and the project catalogue. The
deployed engine's own SQLite database, on one cloud VM (`56-228-129-51.sslip.io`), holds uploads, rules, scenarios, runs,
results and reports, plus one engine account per backend user, created from a bridge key (`AiEngine:BridgeKey`).

This means:
- there is no single backup;
- deleting a user's data means deleting it in two systems;
- changing the bridge key loses access to every engine project;
- one disk failure on the VM loses every analysis result.

## Decision

The .NET backend and its SQL Server database are the only system of record: users, companies, permissions, projects,
uploaded files, jobs, results and reports. The engine stores nothing between calls; it receives what it needs in each
request and returns results to the caller. Files are kept in object storage managed by the backend (details in ADR-004).

## Consequences

- **Backend:** stores the engine's result JSON with its `analysis_version` and request fingerprint, and the result files.
  The scientific sync and the per-user engine accounts are removed (work brief B10).
- **Engine:** its web app, user accounts and SQLite remain only as a local demo and test harness, never in production.
  The help assistant receives user and project context in the request instead of reading its own tables (E6).
- **Operations:** one database to back up, restore, secure and delete from; required for the Privacy Policy and for
  Egypt's Personal Data Protection Law (No. 151 of 2020).
- **Now:** until the move is done, the engine VM's data is backed up off the machine (workbook step 1).
- Demo projects that live only in the engine are re-created and re-run, not migrated.

## Options considered

- **Keep both databases and synchronise them:** rejected. Synchronisation bugs and two backups to keep consistent.
- **Make the engine the system of record:** rejected. The backend already has tenancy, permissions, audit logs and
  1,248 tests around its data.
