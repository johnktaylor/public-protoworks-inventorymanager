# Using an AI Assistant

Inventory Manager includes an optional local assistant connector (an **MCP server**) that lets compatible AI assistants — such as Claude Desktop — search your inventory, answer questions about what you have, and help you organize items and containers.

Everything runs locally on your computer. Instead of reading or editing your inventory file directly, the assistant works through the same built-in rules and safety checks as the desktop app.

## Setting it up

Start the connector from a compatible AI client by pointing it at the `InventoryManager.Mcp` project and the path to your inventory file:

```sh
dotnet run --project src/InventoryManager.Mcp -- --database "C:\Users\you\AppData\Local\InventoryManager\inventory.db" --read-only
```

- **`--database <path>`** — The inventory file to open. If you omit this option, the connector uses whichever inventory file you last opened in the desktop app.
- **`--read-only`** *(recommended to start)* — Lets the assistant browse and answer questions without being able to make any changes. Remove `--read-only` when you want to allow edits.

### Example configuration (Claude Desktop)

In your AI client's MCP server configuration file (for example, `claude_desktop_config.json`), add an entry pointing to your repository folder and inventory file:

```json
{
  "mcpServers": {
    "inventory-manager": {
      "command": "dotnet",
      "args": [
        "run",
        "--project",
        "C:\\path\\to\\protoworks-inventorymanager\\src\\InventoryManager.Mcp",
        "--",
        "--database",
        "C:\\Users\\you\\AppData\\Local\\InventoryManager\\inventory.db",
        "--read-only"
      ]
    }
  }
}
```

Restart your AI client to connect. Once connected, you can ask natural questions like *"Where are my spare 10A fuses?"*, *"List everything in the camera flight case"*, or *"Add 4 AA lithium batteries to the go-bag."*

## Read-only vs read-write mode

- **Read-only mode (`--read-only`):** The safest way to start. Your inventory file is opened strictly read-only, so the assistant can browse, search, and answer questions, while every edit, move, delete, or import is blocked.
- **Read-write mode (omit `--read-only`):** Lets the assistant create, update, move, duplicate, and delete containers and items, edit notes and checklists, manage types, and run exports or imports. If the desktop app is open to the same file at the same time, it automatically refreshes to show the assistant's changes.

## What the assistant can (and cannot) do

### Available to the assistant

- Browse your container tree, inspect any item or container, and view full container paths.
- Search by name, type, note text, checklist text, or node ID.
- View installed inventory profiles, filter types by profile, and switch the file's default profile.
- Add, edit, move, duplicate, and delete containers and items (in read-write mode).
- Create and update **Note** text and **List** checklists.
- Create, edit, and delete custom item and container types and their fields.
- Export to `.jsonl` or merge-import from a `.jsonl` file or another Inventory Manager database.

### Kept desktop-only

- **File attachment contents:** The assistant can see an attachment's file name and size, but it can **never** read, upload, download, or replace the attached file itself.
- **Consuming items & history logs:** Using **Consume…**, setting minimum stock quantities, and reading the **Movement log** or **Consumption log** stay desktop-only.
- **PDF reports:** Generating and exporting reports stays in the desktop app.
- **Switching inventory files:** One connector session serves one inventory file; update your configuration and restart the client to switch files.

## Built-in safeguards

- **Local-only:** The connector talks directly to your AI client on your computer and never opens a network port.
- **Accident guards:** Deleting an item, container, or type requires explicit confirmation along with the exact current name; removing custom fields requires confirming the exact field names; and importing data requires confirmation and creates an automatic backup first.
- **Safe exports:** Exports omit attached files unless explicitly confirmed (and read-only mode blocks exporting attachments altogether), and never overwrite your active inventory file, backups, or settings.
- **Your approval still matters:** In read-write mode, rely on your AI client's tool-approval prompt before approving changes — or keep `--read-only` enabled whenever you only want to ask questions.
