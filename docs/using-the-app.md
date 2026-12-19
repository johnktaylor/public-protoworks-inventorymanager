# Using Inventory Manager

This guide covers everything you need to organize and maintain your inventory day to day.

## Inventory files and profiles

Each inventory is stored in a single file on your computer (by default `%LOCALAPPDATA%\InventoryManager\inventory.db` on Windows, or your system's equivalent local application-data folder). You can create as many separate inventory files as you like — for example, one for your workshop and another for household emergency stores.

- **Create a new inventory file:** Choose **File → New database…** (`Ctrl+N`), pick where to save the file, and select its default **inventory profile** (such as *Electronics Workshop Storeroom* or *Emergency Preparation*).
- **Open or switch files:** Choose **File → Open database…** (`Ctrl+O`), or pick from your last ten files under **File → Open recent**. The active file path and profile name are shown in the status bar at the bottom of the window.
- **Change the default profile anytime:** Choose **File → Database profile…**. Changing the profile only updates which types are shown first in the Add/Edit dialogs — it never hides or deletes items or types from other profiles.
- **Back up your active file anytime:** Choose **File → Back up database…** to save a complete backup copy of your open inventory file (including attachments, logs, and web user accounts) to another folder. The save dialog suggests a dated `.db` file name, and your current working file stays open with your recent files list unchanged.
- **Automatic safety backups:** Whenever Inventory Manager upgrades an existing file or runs an import, it first saves a backup copy beside your inventory file (named `<file>.bak-...`). Backups are never deleted automatically, so you can keep them for peace of mind or remove old ones yourself.
- **Automatic refresh:** If another program (such as a connected AI assistant) updates your open inventory file, the window detects the change, refreshes your view in place while keeping your open folders and selection, and shows a notice banner. You can also press `F5` anytime to refresh manually.

## How your inventory is organized

Your inventory is arranged as a tree on the left, with details for the selected item or container on the right:

- **`Root`** sits at the very top of the tree. Beneath it are two parallel containers:
  - **`Storage`** — your main top-level container for organized rooms, shelves, racks, toolboxes, and cases. You can rename it or change its type (for example, to *Main Workshop* or *Home*), though it cannot be moved or deleted.
  - **`Unallocated`** — a system catch-all container for newly added items that do not have a home yet, imported items, or items kept when a container is deleted.
- **Containers** hold other containers and items. Each container shows a direct child count badge for what sits directly inside it, and when that container or its sub-containers hold inventory items, it also shows the combined item count and total quantity across the whole branch (excluding notes, checklists, and file attachments). Selecting a container shows both the direct child count and those sub-container totals in the details pane.
- **Items** live inside containers and never contain other items.

`Root` and `Unallocated` are marked with a `SYS` badge and cannot be renamed, moved, duplicated, or deleted.

### Grouping identical items

If a container holds several identical batches or units of the same item, you can collapse them into a single expandable group row for tidier browsing:

- **Turn grouping on or off for the whole file:** Click **Group items** at the top of the tree pane, or choose **Inventory → Group identical items (global)** (off by default).
- **Override grouping for one container:** Right-click any container (except `Root`) and choose **Virtual grouping** (or open **Inventory → Virtual grouping**), then pick **Inherit global**, **Always group**, or **Never group**. You can also set **Virtual item grouping** when adding or editing a container.
- **What must match:** Grouping only combines standard Food or Equipment items in the **same container** when they match exactly on **name** (including uppercase and lowercase), **item type**, **expiry date**, **maintenance date**, **minimum quantity**, and all **custom field values**. Notes, checklists, file attachments, and single items are never grouped.
- **Working with grouped items:** A group row shows a layered plural icon (or a custom grouped icon when provided by a profile) so it stands out visually from individual items, along with an item count badge (such as `2 items`) and the combined total quantity (`×5 total`), while the container's own child count still reflects the true number of items and containers inside. You can move an entire group to another container by dragging the group row onto a container in the tree, or by selecting the group and using **Move group** in the details pane. To edit, consume, duplicate, or delete, expand the group in the tree to select an individual item, or click the group and choose **Select** next to any entry under **Grouped items** in the details pane. When you add, duplicate, or move an item into a group, the tree expands the group automatically and selects it.

### Sorting items

- **Set the default sort for the whole file:** Use the **Sort** picker and **Asc** / **Desc** button at the top of the tree pane — or **Inventory → Sort items (global)** — to sort items and groups by **Name**, **Expiry date**, or **Maintenance date**, in **Ascending** or **Descending** order.
- **Override sorting for one container:** Right-click any container (except `Root`) and choose **Sort items** (or open **Inventory → Sort items**) to pick **Inherit global**, **Name**, **Expiry date**, or **Maintenance date**, and **Inherit global**, **Ascending**, or **Descending**. You can also set **Item sort** and **Sort direction** when adding or editing a container.
- **Undated items stay last:** When sorting by expiry date or maintenance date, items without a date always appear at the end in both ascending and descending order.

## Adding, editing, moving, and deleting

### Adding containers and items

- **Add a container:** Select the parent container where it belongs, then click **Add container** (`Ctrl+Shift+C`). Give it a name, pick a container type, optionally choose its **Virtual item grouping**, **Item sort**, and **Sort direction** settings, fill in any custom fields, and click **Save**.
- **Add an item:** Select the container that holds it, then click **Add item** (`Ctrl+I`). Pick a kind:
  - **Food** or **Equipment** — standard inventory items with a type, quantity, optional desired minimum quantity (leave at `0` for no minimum), optional expiry date, optional maintenance date, and any custom fields for that type.
  - **Note**, **List**, or **Attachment** — content items stored inside the container (see [Notes, checklists, and file attachments](#notes-checklists-and-file-attachments)).
- **Mix and match profiles:** The **Profile** dropdown in the Add and Edit dialogs defaults to your file's profile so lists stay tidy, but you can switch to any other profile or **All profiles** at any time. Your own custom types stay visible regardless of the selected profile.

### Editing and duplicating

- **Edit (`F2`):** Select any item or container and click **Edit** to change its name, type, parent container, quantity, dates, fields, or content. If you switch to a different type that does not have some of the old fields, the app warns you before discarding those values. Use **Clear** next to an expiry or maintenance date to remove it.
- **Duplicate (`Ctrl+D`):** Copies the selected item into the same container while keeping its name (so matching copies group together when virtual grouping is enabled), or copies a container along with everything inside it into the same parent as `<name> (copy)`.

### Moving items and containers

- **Drag and drop:** Drag any item, container, or virtual group onto another container (including `Storage` or `Unallocated`) to move it. Valid targets highlight in green. Dragging near the top or bottom edge of the tree scrolls it automatically so you can move items across large inventories without letting go.
- **Keyboard alternative:** For items and containers, open **Edit** (`F2`) and choose a new parent from the **Parent** dropdown. For virtual groups, select the group and use **Move group** in the details pane.

Moving a container moves everything inside it together. You cannot drop items onto other items, move anything directly under `Root`, or move a container into itself.

### Deleting items and containers

- **Deleting an item (`Delete`):** Confirms by item name and type, then permanently removes the item (including any attached file).
- **Deleting a container (`Delete`):** Shows the exact count of containers and items inside and gives you two clear choices:
  - **Delete everything** — removes the container and everything inside it.
  - **Keep contents** — deletes only that container and moves its direct children safely to `Unallocated`.

## Searching, navigating, and personalizing

- **Search:** Type into the toolbar search box and press `Enter` (or click **Search**). Search matches item and container names, type names, note text, checklist entries, and node IDs (paste a full ID from the details pane or a report, or just the first 8 or more hex characters). Matching rows are highlighted and shown alongside their parent containers so you always see where they live. Click **Clear** to return to the full tree.
- **Expanding and collapsing:** Click the arrow next to a container, or right-click any container with children to choose **Expand** / **Collapse** (just that container) or **Expand all** / **Collapse all** (the entire branch beneath it).
- **Independent pane zoom:** Both the tree pane and the details pane zoom independently from **50% to 200%** in 10% steps. Hold `Ctrl` and scroll the mouse wheel over either pane, click the `−` / `+` / **Reset** buttons at the top of each pane, or press `Ctrl+Plus`, `Ctrl+Minus`, and `Ctrl+0` for the focused pane.
- **Theme:** Use the toolbar theme picker to switch between **System** (follows your OS), **Light**, and **Dark**. Your theme and zoom settings apply across all inventory files.

## Notes, checklists, and file attachments

Instead of cluttering container forms, notes, checklists, and files are stored as clean leaf items inside any container:

- **Note:** Free-form text up to 32,768 characters — great for wiring notes, maintenance instructions, or storage reminders.
- **List:** An ordered checklist of up to 200 entries. Add entries, tick them off as you go, and reorder them with **Up** and **Down**.
- **Attachment:** Stores a copy of a file (PDF manual, receipt, calibration certificate, or photo) directly inside your inventory file so it stays with your backups.
  - **Limits:** Up to **10 MB per file**, **50 files (100 MB total) per container**, and **256 MB per inventory file**.
  - **Opening an attachment:** For safety, Inventory Manager does not auto-launch attached files. Select the Attachment item, click **Edit** (`F2`), and click **Save as…** to save a copy to your computer.

## Tracking stock, usage, and reports

### Consuming supplies

Select any Food or Equipment item with a quantity above zero and click **Consume…** in the details pane. Enter how much you used and confirm:

- Your item's quantity decreases immediately (and if the remaining quantity reaches zero, the item is automatically removed).
- An entry is added to your local **Consumption log** recording the item, container, amount used, and date/time.
- If the remaining quantity falls below the item's **Minimum**, it automatically appears on the **Item resupply** report.

### Movement log

Choose **Reports → Movement log…** (`Ctrl+L`) to see a newest-first history of every time an item or container changed locations (by dragging, changing parent in the editor, or keeping contents during a container delete).

- Select an item before opening to see just that item's moves, select a container to see moves in or out of that branch, or click **Clear filter** to view everything.
- Use **Load more** to browse older entries. A banner at the top confirms the log's integrity.

### Five printable PDF reports

Choose any report from the **Reports** menu (or press `Ctrl+R` / click **Reports** in the toolbar):

1. **Items by container** — Full list of inventory items, quantities, and locations.
2. **Upcoming maintenance** — Items with a maintenance date, sorted oldest first so overdue items appear at the top in red.
3. **Upcoming expiry** — Items with an expiry date, sorted oldest first with overdue items highlighted in red.
4. **Item resupply** — Items with a minimum quantity above zero whose current stock is below that minimum, showing the exact shortfall.
5. **Consumption log** — Complete history of quantities consumed with **Consume…**, newest first.

Tips for using reports:
- The four inventory reports cover the **selected container and everything inside it** (or the whole file when nothing or `Root` is selected). The Consumption log always covers the whole file.
- Switch between all five reports using the dropdown at the top of the Reports window.
- Click any column header to sort (click again to reverse) — including **Status** on the maintenance and expiry reports (ordered by urgency from overdue or expired to upcoming) and **Consumed at** on the consumption log. Drag a column's right-edge divider to resize it, or double-click the divider to auto-fit the column to its header and contents. Click **Export PDF…** to save a formatted A4 PDF matching your current sort order.

## Customizing types, fields, icons, and profiles

### Managing types

Choose **Inventory → Manage types…** (`Ctrl+T`) to customize the item and container types in your inventory:

- **Edit any type:** Rename types, pick from over 260 monochrome icons (or leave it on **Automatic**), preview both the **Single** and **Grouped** icon appearance for item types, and add, reorder, or remove custom fields (`Number`, `String`, or `Text`, with optional **Required** flags and help text). Renaming a field preserves all existing values; removing a field asks for confirmation before deleting its stored values.
- **Create custom types:** Click **New item type** (Food or Equipment) or **New container type**, add any fields you want, and click **Save**.
- **Delete custom types:** Unused custom types can be deleted (built-in types can be edited but not deleted).

### Custom profiles

If you want your own reusable set of item types, container types, and icons across multiple inventory files, you can add custom profile folders to your local profiles directory:

```text
<local application data>/InventoryManager/profiles/
  my-workshop/
    profile.json
    icons/                # optional custom icons
      my-tool.json
```

On Windows, the folder is `%LOCALAPPDATA%\InventoryManager\profiles`.

1. Create a folder whose name uses lowercase letters, numbers, and hyphens (for example, `my-workshop`).
2. Inside it, create a `profile.json` file whose `key` matches the folder name:

```json
{
  "key": "my-workshop",
  "name": "My Custom Workshop",
  "description": "Custom types for my studio and gear.",
  "itemTypes": [
    {
      "name": "Specialty Tool",
      "kind": "Equipment",
      "iconKey": "wrench",
      "fields": [
        { "name": "Serial Number", "fieldType": "String" }
      ]
    }
  ],
  "containerTypes": [
    {
      "name": "Project Crate",
      "iconKey": "box"
    }
  ]
}
```

3. *(Optional)* Add custom monochrome icon JSON files in `icons/<icon-name>.json` (with an optional grouped icon path if you want a custom grouped icon, plus optional `"keywords"` and `"keywordPriority"` for automatic icon matching on custom types), then reference `<icon-name>` as the `iconKey` in your `profile.json`. Types in `profile.json` can also list optional `"aliases"` for automatic icon matching.
4. Restart Inventory Manager. Your profile will appear alongside the 20 built-in profiles in **File → New database…**, **File → Database profile…**, and every profile filter.

## Moving data between inventory files

You can back up or share your inventory as a portable `.jsonl` file (**File → Export JSON Lines…** / **File → Import JSON Lines…**), or merge directly from another Inventory Manager file (**File → Import database…**). Imports always back up your current file first and place imported items neatly under `Unallocated` without overwriting anything.

See [Exporting & Importing Data](jsonl-format.md) for the full guide.

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+N` | New database |
| `Ctrl+O` | Open database |
| `Ctrl+I` | Add item |
| `Ctrl+Shift+C` | Add container |
| `F2` | Edit selected item or container |
| `Ctrl+D` | Duplicate selected item or container |
| `Delete` | Delete selected item or container |
| `Ctrl+T` | Manage types |
| `Ctrl+R` | Open reports (Items by container) |
| `Ctrl+L` | Open Movement log |
| `Ctrl+Plus` / `Ctrl+Minus` | Zoom focused pane in / out |
| `Ctrl+0` | Reset focused pane zoom to 100% |
| `F5` | Refresh tree |
| `F1` | About Inventory Manager |
