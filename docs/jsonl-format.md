# Exporting, Importing & Combining Inventories

Inventory Manager gives you two safe ways to back up, share, or combine inventory files:

- **JSON Lines (`.jsonl`) export and import** — a portable, plain-text snapshot you can archive, inspect, or send to another computer.
- **Direct database import** — merge items and containers straight from another Inventory Manager file without touching the original file.

## Exporting to a `.jsonl` file

1. Choose **File → Export JSON Lines…** (or click **Export** on the toolbar).
2. Choose where to save the file (Inventory Manager suggests a dated filename like `inventory-20261122-1430.jsonl`).
3. Review the **Export JSON Lines** confirmation dialog:
   - **Include file attachments** is **unchecked by default**. Leaving it unchecked keeps the exported file compact and avoids accidentally sharing attached PDFs, receipts, or photos.
   - Tick **Include file attachments** if you want Attachment items and their stored files included in the export.
4. Click **Export** (or **Cancel** to abort without creating a file).

Export is completely read-only — it never changes your open inventory, and it refuses to overwrite your active inventory file.

## Importing a `.jsonl` file

1. Open the inventory file you want to import **into**.
2. Choose **File → Import JSON Lines…** (or click **Import** on the toolbar) and select a `.jsonl` file.
3. Confirm the import prompt.

Imports are designed to be **safe and merge-only**:

- **Automatic backup first:** Inventory Manager saves a backup copy of your current inventory file before writing anything.
- **All-or-nothing validation:** The entire file is checked before any changes are made. If anything is invalid, nothing is written and you are told the exact line and reason.
- **Never overwrites your existing layout:** Everything from the imported file — including its `Storage` container and anything in its `Unallocated` container — is placed neatly under your current **`Unallocated`** container. From there, you can review it and drag containers into `Storage` however you like.
- **Custom type conflicts:** If the imported file contains a custom type with the exact same name as an existing custom type in your inventory (from a different origin), the import stops and lets you know so you can rename one first and keep every type cleanly editable.

## Combining two inventory files directly

If you already have another Inventory Manager database file (`.db`, `.sqlite`, or `.sqlite3`) and want to pull its contents into your current inventory, you do not need to export it first:

1. Choose **File → Import database…** (or click **Import database** on the toolbar).
2. Select the other Inventory Manager file and confirm.

Inventory Manager reads the other file **without modifying it**, automatically backs up your currently open file first, and merges all imported containers, items, custom types, notes, checklists, and file attachments under **`Unallocated`**.

> **Tip:** Direct database import expects the other file to be up to date with your current version of Inventory Manager. If it was created by an older version, simply open it once in Inventory Manager (which updates it cleanly after making a backup), then import it — or transfer it using a `.jsonl` export.

## What travels and what stays local

| Travels with export & import | Stays local to each inventory file |
| --- | --- |
| All containers, items, quantities, and minimum quantities | **Movement log** history |
| Expiry dates and maintenance dates | **Consumption log** history |
| Custom item types, container types, icons, and custom fields | Web server users and passwords |
| **Note** text and **List** checklists | Default inventory profile selection |
| **Attachment** items and files *(always for database import; opt-in for `.jsonl` export)* | App preferences (theme, pane zoom, recent files, web server settings) |

## About `.jsonl` files

A `.jsonl` ("JSON Lines") file is a plain-text file where each line is a self-contained record (one container, one item, one note, one checklist entry, and so on). You can open it in any text editor to inspect what is inside, and older Inventory Manager export versions remain importable.
