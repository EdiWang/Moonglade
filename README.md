# Moonglade Blog

Moonglade is a self-hosted personal blog built with ASP.NET Core Razor Pages on .NET 10. It supports PostgreSQL (default) and SQL Server.

[Quick start](#quick-start-with-docker) · [Documentation](#documentation) · [Development](#development) · [Releases](https://github.com/EdiWang/Moonglade/releases)

## Features

- Write HTML or [Markdown posts](docs/writing.md) with Mermaid diagrams. Schedule publication, organize posts with categories and tags, and create standalone pages.
- Invite up to two collaborators to publish content and moderate comments. The owner manages accounts, themes, menus and widgets.
- Track reading trends and find popular or outdated articles on the owner Dashboard.
- Publish RSS and Atom feeds, receive Webmentions and choose from six interface languages.

The admin interface supports desktop browsers at least 1440 CSS pixels wide.

## Quick Start with Docker

Anyone who can reach an uninitialized site can claim it. Restrict access before starting the containers.

From the repository root, copy [`.env.example`](.env.example) to `.env`, set a unique `POSTGRES_PASSWORD` and start Compose.

```bash
docker compose up -d
```

Open `http://localhost:8080` for [first-run setup](#first-run). Compose starts Moonglade and PostgreSQL. Keep the database and both image volumes when replacing containers.

## First Run

Open `/auth/setup-account`. Set the owner's email and password, then verify the authenticator code when TOTP is required. [Setup behavior and password requirements](docs/operations.md#first-run)

## Deployment

> This blogging system must not be used to serve users in mainland China or to publish content prohibited by Chinese law or any applicable regulations.

Run one Moonglade application process per blog database. Stop the running process before starting its replacement. Deploy a published release at the URL root with HTTPS and HTTP/2. Behind a reverse proxy, configure `ForwardedHeaders:KnownProxies` with the trusted proxy addresses. Use separate persistent paths for public images and private originals. [Published releases](https://github.com/EdiWang/Moonglade/releases) · [Image storage](docs/operations.md#image-storage)

### Database Upgrades

Fresh installations create and seed the database automatically. For upgrades, stop Moonglade, back up the database, verify the applicable provider scripts on a restored copy, then apply them before starting the new version. For rollback, restore the backup and its matching application version together. [Script order and recovery](database/README.md#upgrade-order)

## Configuration

Set host options in `appsettings.json` or with environment variables (`:` becomes `__`). Manage blog preferences at `/admin/settings`. [Host settings](src/Moonglade.Web/appsettings.json) · [Operations guide](docs/operations.md)

### Authentication

The owner and up to two collaborators sign in with email and password. TOTP is required by default. The owner manages collaborators and optional OpenID Connect sign-in at `/admin/account`. [Account configuration and permissions](docs/operations.md#authentication)

## Documentation

| I want to… | Guide |
| --- | --- |
| Format a post | [Markdown examples](docs/writing.md) |
| Manage access, storage, email or health checks | [Operations](docs/operations.md) |
| Upgrade an existing database | [Script order and recovery](database/README.md#upgrade-order) |
| Understand the code or run tests | [Engineering reference](docs/agent-reference.md) · [Test guide](src/Tests/README.md) |

<details>
<summary>Preview the owner Dashboard with sample data</summary>

![Moonglade Dashboard showing a 28-day reading trend, popular posts and outdated posts](docs/images/dashboard.png)

</details>

## Development

Install the .NET 10 SDK and start PostgreSQL or SQL Server. The solution is `src/Moonglade.slnx`. Set `ConnectionStrings:DatabaseProvider` to `PostgreSql` or `SqlServer` and set `ConnectionStrings:MoongladeDatabase` or the `ConnectionStrings__MoongladeDatabase` environment variable.

### Build & Run

```bash
dotnet run --project src/Moonglade.Web/Moonglade.Web.csproj
```

In PowerShell, you can also run `./start.ps1`. Open `https://localhost:10210`. [PowerShell launcher](start.ps1) · [Test commands](src/Tests/README.md#run-tests)

## License

[GPL-3.0](LICENSE)
