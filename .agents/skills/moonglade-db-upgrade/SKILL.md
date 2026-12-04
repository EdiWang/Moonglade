---
name: moonglade-db-upgrade
description: Author, review, or verify Moonglade's manual PostgreSQL and SQL Server database upgrade scripts. Use for schema changes and existing-data conversions that require paired SQL, disposable upgrade rehearsals, rerun checks, or rollback evidence. For published application and browser acceptance, use moonglade-release-acceptance.
---

# Moonglade Database Upgrade

Work from the Moonglade repository root. Read `AGENTS.md`, `database/README.md`, and the EF Core and Migration Verification sections of `docs/agent-reference.md`. Check `git status --short` at the start and finish. Use the selected branch's docs, scripts, and mappings for the applicable versions.

## Determine and author the upgrade

1. Identify the starting release or schema, target revision, affected data, and prerequisites. Read the entity mappings and corresponding SQL for both providers. Distinguish a change to EF mappings or persisted data that requires an upgrade from a change to settings defaults that needs only application-level compatibility.
2. When an upgrade is required, use the next shared execution number in `database/PostgreSql/` and `database/SqlServer/`. Give both scripts the same number and purpose. Identify the source state, target release, and order. Use provider-specific naming and transactional behavior. Guard schema changes and data conversions so reruns preserve valid target state and subsequent edits. Verify related keys, indexes, constraints, and UTC storage where affected. Preserve fresh schema creation and seeding.
3. Keep the operator's execution and recovery procedure in `database/README.md` when it changes. Keep upgrades manual and apply applicable scripts in numerical order before starting the matching application. Follow documented host-stop requirements. Require separate explicit authorization for destructive operations or any execution against a shared or production database.

## Verify on both providers

- Use independent, disposable PostgreSQL and SQL Server databases restored from representative pre-upgrade fixtures. Use synthetic data unless an authorized source has been provided. Before running any SQL, verify the actual server, database, provider, origin of the fixture, and whether the application hosts are stopped for the rehearsal. Use explicit targets and error-failing database clients. Keep connection secrets out of commands shown to the user, logs, and evidence. Never use the private development override as a fixture.
- Capture expected source and target values or safe summaries. Include affected identities, relationships, UTC values and unrelated sentinel rows where relevant. Apply the applicable scripts in order and check the resulting schema and data. Run the same script again and compare with the first verified result. When conversion could overwrite later edits, apply a representative valid edit and repeat the check. Exercise partial or invalid input when the script has a relevant guard and confirm its documented transaction behavior. Clear any aborted transaction before further inspection or retry.
- Check that the target application can initialize its schema and seed correctly in separate empty databases through its normal startup path without applying the upgrade SQL. For changes to mappings or initialization, run `dotnet test --project src/Tests/Moonglade.Setup.Tests/Moonglade.Setup.Tests.csproj` and the affected owning tests as appropriate. An EF InMemory or SQLite result is supplemental evidence.
- When recovery is in scope, restore the native pre-upgrade backup into a separate disposable target and prove that the matching previous application can use it. State whether the old application is compatible with the upgraded schema. When acting as part of release acceptance, reuse the caller's fresh and upgrade evidence and leave the upgraded and restored instances available until runtime checks finish. In a standalone rehearsal, remove the temporary fixtures and environments created for the task after verification.

### Widget region and order (script 12)

Use the region bounds and sorting contract in `database/README.md`. If the historical fixture link in `src/Tests/README.md` is missing, retrieve the synthetic fixture read-only with `git show 2d47f78035fe012780c5e88fe751e303c233d3b0:docs/tasks/widget-composer-fixtures.json` when that commit is available. Otherwise derive equivalent synthetic input from the current conversion contract and record the fixture source.

When the request includes a subsequent admin reorder, run and verify the first upgrade and plain rerun, then start the matching isolated target application. Reorder and save through the admin composer, verify the persisted region and order, stop the rehearsal hosts, and run the script again. Compare the persisted result and verify it after restart. If the browser or host is blocked, record any data-only rerun evidence separately from the admin journey.

## Report

For each provider record source revision or schema, script numbers, first-run result, rerun preservation, fresh initialization, and recovery if in scope. Include concrete checks and observed failures. Mark blocked and unrun rows explicitly. Report any change to the operator guide, or state that no update was needed.
