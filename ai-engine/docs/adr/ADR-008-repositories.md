# ADR-008: All code lives in the `Urbanoova` GitHub organisation

**Status:** Accepted, 23 Nov 2026, by the CTO.

## Context

The engine is in the `Urbanoova` organisation (`Urbanoova/urbanova-1.1`). The backend and frontend are under a personal
account (`AbdulrahmanTawhed/Urbanova`). For a startup, the company must own its code, control who can change it, and
keep access if a person leaves.

## Decision

All repositories move to, or are created in, the `Urbanoova` GitHub organisation, owned by the company. The organisation
has at least two owners. In every repository:

- `main` is protected: changes only through pull requests, CI must pass, and at least one review;
- a `CODEOWNERS` file names who reviews each part (engine, backend, frontend, contract);
- secrets are never committed; they live in GitHub Actions secrets or on the servers.

## Consequences

- **Backend lead:** transfers `AbdulrahmanTawhed/Urbanova` to `Urbanoova` (GitHub keeps redirects from the old address,
  and history, issues and pull requests move with it), after merging `dev` into `main` (work brief B1).
- **CTO:** invites each team member with the right role (write for developers, admin only for owners).
- **Everyone:** updates their git remote (`git remote set-url origin …`) after the transfer.
- The same rule applies to other company accounts: the cloud account, the domain and the AI keys are registered to a
  company email, not a personal one.

## Options considered

- **Leave the backend under a personal account and add the team as collaborators:** rejected. The company would not
  own the code, and one person controls access.
- **One repository for everything (monorepo):** possible later. The engine and platform have different languages and
  release rhythms, so separate repositories under one organisation are simpler now.
