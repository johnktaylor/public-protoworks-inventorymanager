# Code Walkthrough

Welcome to the Inventory Manager codebase. This guide gives you the big picture in five minutes so you can find your way around and start making changes with confidence.

## The big picture

Inventory Manager offers three ways to run against the same inventory file — the **desktop app** (which can also turn on the built-in web server), a **standalone headless web server** for running without a desktop window, and a standalone **AI assistant tool (MCP)** — and all of them share the exact same domain rules and database layer.

Dependencies always point inward toward `InventoryManager.Core`:

```text
  Desktop App (Avalonia)     Standalone Web Host        Optional AI Assistant (MCP)
  src/InventoryManager       src/InventoryManager.Web   src/InventoryManager.Mcp
           │   └──────────┐  ┌──────────┘   │                       │
           │              ▼  ▼              │                       │
           │     src/InventoryManager.Server│                       │
           │     (Shared web API & SPA)     │                       │
           │               │                │                       │
           └───────────────┴────────────────┴───────────────────────┘
                                            ▼
                 src/InventoryManager.Data  (SQLite, services, import/export, settings)
                                            │
                                            ▼
                 src/InventoryManager.Core  (domain models, rules, 16 profiles & icons)
```

Because every interface calls the same services in `Data` through interfaces defined in `Core`:

- Business rules (like preventing circular container moves or protecting system nodes) live in one place.
- `Core` knows nothing about Avalonia, SQLite, or web frameworks.
- The desktop app, standalone web host, shared web server library, and MCP server stay cleanly separated — the AI assistant never loads UI or web code, and neither web project references desktop UI code.

## Project map

| Project | What it is for | Key places to start |
| --- | --- | --- |
| `src/InventoryManager.Core` | The heart of the app: entities, request/response models, validation rules, service interfaces, and the 16 built-in profiles and icons. | `Domain/`, `Abstractions/`, `Profiles/`, `Validation/` |
| `src/InventoryManager.Data` | Everything that reads or writes the SQLite inventory file: table mappings, migrations, default seeding, tree/search/report/log queries, backups, JSON Lines & database transfer, and `settings.json`. | `InventoryDbContext.cs`, `Services/`, `Configuration/`, `Transfer/` |
| `src/InventoryManager` | The cross-platform Avalonia desktop app: main window, dialogs, view models, theme/zoom handling, icons, and printable PDF reports. | `Program.cs`, `App.axaml.cs`, `Views/`, `ViewModels/`, `Services/` |
| `src/InventoryManager.Server` | The shared local web server library (HTTP API, login sessions, opt-in reverse-proxy trust) plus the React + TypeScript browser app, hosted by both the desktop app and `InventoryManager.Web`. | `Hosting/`, `Endpoints/`, `Web/src/` |
| `src/InventoryManager.Web` | Standalone command-line web server and user manager for hosting the web interface without the desktop app (including optional reverse-proxy support). | `Program.cs`, `WebCommandLine.cs`, `WebHostRunner.cs` |
| `src/InventoryManager.Mcp` | Standalone console app that exposes the inventory to local AI assistants (like Claude Desktop) over standard input/output. | `Program.cs` and the tool files in the project root |
| `tests/InventoryManager.Tests` | Automated xUnit tests covering domain rules, real temporary SQLite files, desktop view models, both web server hosts, and MCP tools. | `Support/` (shared test helpers) and feature test files |

Web client unit tests live alongside the browser app in `src/InventoryManager.Server/Web/src/test/`.

## How a typical action flows

### 1. Starting the desktop app and opening a file

1. `Program.cs` starts Avalonia and hands off to `App.axaml.cs`.
2. `App.axaml.cs` wires up dependency injection (connecting `Core` interfaces to `Data` services, the optional web server, and desktop view models) and loads any custom profiles from the user's local `profiles` folder.
3. On startup, the app reads `settings.json` to restore your theme, pane zoom, recent file list, and last-opened inventory file.
4. When a database file opens, the data layer checks that it is a valid Inventory Manager file, creates a safety backup if a schema upgrade is needed, applies pending migrations, ensures built-in types and system containers exist, and loads the top of the tree into the main window.

### 2. Adding or moving an item

1. You click **Add item** or drag a row in a view under `src/InventoryManager/Views/`.
2. The view's matching view model in `src/InventoryManager/ViewModels/` handles the command (opening a dialog if needed) and calls a service interface from `Core`.
3. The service implementation in `src/InventoryManager.Data/Services/` validates the input, opens a short-lived `InventoryDbContext.cs` instance, performs the change in a short SQLite transaction, and closes the context.
4. The view model refreshes only the affected branch of the tree so your expanded folders and selection stay intact.

The web server (`src/InventoryManager.Server/Endpoints/`) and MCP tool (`src/InventoryManager.Mcp/`) follow the exact same step 3 — they just receive requests from a browser or an AI client instead of a desktop view model.

### 3. Adding or editing a built-in profile or icon

1. Built-in profiles live in `src/InventoryManager.Core/Profiles/<profile-key>/`. Each folder has a `profile.json` file defining its item types, container types, and fields, plus an `icons/` subfolder of monochrome JSON icons.
2. Those JSON files are embedded automatically when the project builds and loaded by the profile loader in `Core`.
3. Once built, the new or updated profile and icons automatically show up in the desktop app, the web browser UI, the MCP assistant tools, and new databases — no extra wiring needed.

## Where do I look if I want to…?

| Task | Where to look |
| --- | --- |
| Add or edit a built-in profile or icon | `src/InventoryManager.Core/Profiles/<profile-key>/` |
| Change a desktop window, menu, or dialog | `src/InventoryManager/Views/` and `src/InventoryManager/ViewModels/` |
| Change how items, containers, notes, checklists, or attachments work | `src/InventoryManager.Data/Services/` (and rules in `src/InventoryManager.Core/Validation/`) |
| Change a report's data or PDF layout | `src/InventoryManager.Data/Services/` for the query, `src/InventoryManager/Services/` for PDF export, and `src/InventoryManager/Views/Dialogs/` for the Reports window |
| Change SQLite tables or columns | `src/InventoryManager.Core/Domain/` (entities), `src/InventoryManager.Data/Configuration/` (table mapping), then add a migration under `src/InventoryManager.Data/Migrations/` |
| Change JSON Lines export/import or database import | `src/InventoryManager.Data/Transfer/` and `src/InventoryManager.Data/Services/` |
| Change the web API or browser UI | `src/InventoryManager.Server/Endpoints/` (API) and `src/InventoryManager.Server/Web/src/` (React UI) |
| Change standalone web server CLI flags or `users` commands | `src/InventoryManager.Web/` |
| Change AI assistant (MCP) tools | `src/InventoryManager.Mcp/` |
| Add or run automated tests | `tests/InventoryManager.Tests/` (.NET) and `src/InventoryManager.Server/Web/src/test/` (web UI) |

## A few ground rules worth knowing early

- **Short-lived database connections:** Services always create a fresh `InventoryDbContext.cs` for each operation and dispose it immediately — never hold one open across UI events or threads.
- **Keep views and view models clean:** Views handle layout and bindings; view models hold UI state and call `Core` interfaces without referencing Avalonia controls or database internals.
- **Warnings fail the build:** Treat compiler warnings as errors, and run `dotnet format --verify-no-changes` before wrapping up.
- **Real temporary files in tests:** Data, migration, transfer, and server tests always run against real temporary SQLite files so behavior matches production.

## Day-to-day dev commands

### .NET (desktop app, data layer, web server, standalone web host, MCP, tests)

```sh
dotnet build
dotnet run --project src/InventoryManager
dotnet run --project src/InventoryManager.Web -- --database <path-to-file.db>
dotnet run --project src/InventoryManager.Mcp -- --database <path-to-file.db> --read-only
dotnet test
dotnet format --verify-no-changes
```

### Web browser client (`src/InventoryManager.Server/Web`, requires Node 22.12+)

A normal `dotnet build` does **not** require Node. Use these commands when working on the browser UI:

```sh
cd src/InventoryManager.Server/Web
npm install
npm run dev        # Starts Vite dev server, proxying /api to the desktop app on port 5180
npm run typecheck
npm run lint
npm test
npm run build
```

### Adding a database migration (only when changing tables)

```sh
dotnet tool restore
dotnet ef migrations add <MigrationName> --project src/InventoryManager.Data --startup-project src/InventoryManager
```
