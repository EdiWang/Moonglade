---
name: moonglade-release-acceptance
description: Run or plan Moonglade release acceptance using a Release build, isolated PostgreSQL and SQL Server fresh-install and upgrade scenarios, and feature-specific runtime and browser checks. Use for release candidates and integrated feature acceptance such as account or Widget Composer releases. For SQL authoring or migration-only verification, use moonglade-db-upgrade.
---

# Moonglade Release Acceptance

Work from the Moonglade repository root. Read `AGENTS.md`, the relevant sections of `src/Tests/README.md`, and the relevant operator instructions in `docs/operations.md` and `database/README.md`. Check `git status --short` at the start and finish.

## Prepare the acceptance run

1. Identify the target revision, affected features, expected scenarios, and previous release or supported starting schema. For full acceptance, schedule independent fresh and representative upgrade paths on both PostgreSQL and SQL Server. Record narrower requested scopes and the paths they leave uncovered. For account or Widget Composer changes, read [feature checklists](references/feature-checklists.md).
2. Run the full .NET and Node suites and build Web separately for full release acceptance. Use the test commands from `src/Tests/README.md`; the solution suite is `dotnet test --solution src/Moonglade.slnx`. Build with `dotnet build src/Moonglade.Web/Moonglade.Web.csproj -c Release` and publish with `dotnet publish src/Moonglade.Web/Moonglade.Web.csproj -c Release --output <isolated-output-directory>`, substituting an absolute path outside the repo. Record actual test and build results separately from runtime results. Confirm that the publish output excludes `appsettings.Development.json`.
3. Run the published artifact in isolated hosts. Use explicit test-only connection strings, unique database and image storage roots, synthetic identities, and loopback HTTPS. Use an isolated Production environment for runtime release behavior. Keep outbound email and protocol traffic in local test sinks or controlled fixtures. Use synthetic OIDC where applicable. Keep secrets out of evidence and require separate authorization before using real external services or modifying a deployment.

## Run each environment

- **Fresh install:** Start with an empty database and verify application-driven schema creation and seeding, pending setup and first sign-in, health and static assets, and restart without reseeding. Run the relevant feature checks against this instance.
- **Upgrade:** Start the supported previous application on a representative fixture to establish the baseline. Stop the rehearsal hosts. Take and prove a restorable provider-native backup. Use `moonglade-db-upgrade` for applicable scripts, rerun preservation, and backup restoration with the previous application. Pass it the existing fixture and matrix evidence so the fresh paths run once. Keep the upgraded and restored instances available through their runtime checks. Keep the upgraded and restored instances separate. Start the matching new artifact and check preserved data and real feature behavior. For releases without required SQL, exercise the previous-to-current application upgrade with its existing data and record that no script applied.
- **Browser:** Run relevant journeys on the actual published host. Use at least 1440 CSS pixels for admin checks and separate browser contexts for distinct accounts. Check rendered output, permissions, and relevant public routes after state transitions and restart. Record viewport, culture, theme and role where they affect the result. Pair HTTP and Node assertions with observed browser behavior where presentation or real browser interaction is part of acceptance.
- If an environment is unavailable, use an authorized isolated substitute when feasible and continue independent checks. Mark every affected row blocked if a provider stays unavailable, and leave full acceptance incomplete when required coverage is missing. Clean up only the temporary resources created for this run. Retain authorized, sanitized evidence.

## Report

Identify the tested revision and published artifact. List automated suites and show one row per provider and install/upgrade path with the fixture or previous version, migration and recovery results if applicable, and browser/runtime observations. Mark each result as pass, fail, blocked, unrun, or not applicable. Link to sanitized evidence for material checks. Separate synthetic-provider and live-provider results. Require separate authorization before deploying.
