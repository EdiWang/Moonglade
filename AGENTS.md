# AGENTS.md

Run commands from the repository root. Read only the relevant sections below.

## Working Rules

- Check `git status --short` before editing and before finishing. Preserve user edits. Inspect the owning code, callers and tests.
- Keep the diff focused. Check contracts, both providers, configuration, localization and postcommit effects.
- Ask before resolving ambiguity that materially affects requirements, behavior, architecture, ownership or public contracts. Continue independent work while waiting.
- Require explicit authorization for destructive operations, production data changes, deployments, external service changes or overwriting important human-maintained docs outside scope.
- Treat `src/Moonglade.Web/appsettings.Development.json` as private. Keep secrets out of source, docs, logs and task records. If you suspect a secret, ask how to handle it without copying it.
- Update durable docs for changes to workflows, architecture, configuration, dependencies or development practices. Report changes, verification and remaining risks. State when no docs update was needed.

## Read By Task

| Task | Reference |
| --- | --- |
| Ownership, startup, DI or LiteBus | [Project responsibilities](docs/agent-reference.md#layers-and-project-responsibilities), [Web entry point](docs/agent-reference.md#web-entry-point) |
| Data, UTC or migrations | [EF Core](docs/agent-reference.md#ef-core), [upgrade skill](.agents/skills/moonglade-db-upgrade/SKILL.md) |
| Settings, defaults, initialization or activity | [Configuration](docs/agent-reference.md#configuration), [activity history](docs/agent-reference.md#activity-history), [settings skill](.agents/skills/moonglade-blog-settings/SKILL.md) |
| Dashboard | [Dashboard](docs/agent-reference.md#dashboard) |
| Posts, publishing, slugs, or comments | [Blog content](docs/agent-reference.md#blog-content), [comments and moderation](docs/agent-reference.md#comments-and-moderation), [caching and side effects](docs/agent-reference.md#caching-and-side-effects) |
| Accounts, rate limits or security | [Authentication and security](docs/agent-reference.md#authentication-and-security) |
| Images, CDN, themes, feeds, verification or Webmention | [Images, themes, feeds, and protocols](docs/agent-reference.md#images-themes-feeds-and-protocols) |
| Post lists and editor | [Published](docs/agent-reference.md#published-posts), [Drafts](docs/agent-reference.md#drafts), [Scheduled](docs/agent-reference.md#scheduled-posts), [Recycle Bin](docs/agent-reference.md#recycle-bin-and-undo), [editor](docs/agent-reference.md#post-editor-and-markdown) |
| Razor, scripts, or UI text | [Frontend index](docs/agent-reference.md#frontend-and-localization), [localization](docs/agent-reference.md#localization) |
| Release or integrated acceptance | [Feature checks](src/Tests/README.md#integrated-acceptance), [release skill](.agents/skills/moonglade-release-acceptance/SKILL.md) |

## Architecture and Compatibility

- Keep Web responsible for HTTP binding, authorization, responses, and view data. Put business rules in the owning library. Keep startup orchestration in `Program.cs` and reuse existing service registration and endpoint mapping.
- Support PostgreSQL and SQL Server. Keep provider-specific behavior in the provider projects. Every schema or persisted-data change that requires an upgrade must include manual, idempotent scripts for both providers under [database/](database/README.md). Preserve fresh database creation and seeding.
- Keep application code, configuration, and runtime cloud-platform-neutral. Use standard environment variables and OCI-compatible containers. Keep the public and private image mounts separate. Vendor-specific infrastructure belongs in optional deployment guides.
- Preserve published URLs, protocol endpoints, HTTPS and forwarded-header handling, health semantics, authorization, security headers, and moderation unless the task targets them.

## C# and HTTP

- Target `net10.0`. Follow nearby C# conventions, keep namespaces aligned with folders, and use constructor injection. Preserve existing concrete service lifetimes and avoid interfaces or virtual methods solely for mocking.
- Use nullable-safe async APIs and propagate `CancellationToken` where supported. Persist and pass UTC timestamps across application boundaries. Convert wall-clock input at the UI or HTTP boundary.
- Avoid anonymous object initializers (`new { ... }`) in C# source and tests. Razor files may use them.
- Log with structured placeholders. Log external failures with safe operation and correlation context.
- Validate public input using existing attributes and domain validation. Have handlers express distinct business outcomes and let Web map them to the existing response conventions. Use ProblemDetails-compatible errors for new APIs where practical. Preserve existing response shapes.

## Development and Verification

- Follow [.editorconfig](.editorconfig), [Build & Run](README.md#build--run) and [Run Tests](src/Tests/README.md#run-tests). Use `dotnet test --project` for individual projects.
- Cover business, HTTP, security, and protocol behavior in the owning test project. Use `TestContext.Current.CancellationToken` in async xUnit tests. Avoid tests that only prove removed code is absent.
- Run the affected test project. For cross-module or startup registration changes, at least build the Web project.
- Verify presentation in a browser. Admin support starts at 1440 CSS pixels. Keep visual layout, translated UI wording, and asset source assertions out of C# tests.
- Verify SQL in disposable PostgreSQL and SQL Server databases. Clean up fixtures and keep migration tests outside the repo.

## Language and License

- Write repository content in English. Localization resources and test data that requires another language are exceptions.
- Preserve the GPL-3.0 license and third-party license files. Add license or copyright headers only when requested.
