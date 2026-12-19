# Web Browser Access

Inventory Manager includes an optional web server so you can browse and update your inventory from a phone, tablet, or another computer on your network.

You can use it in two ways:
- **Inside the desktop app** *(turned off by default)* — runs while the desktop app is open and serves whichever inventory file you currently have open.
- **As a standalone headless server** — runs on its own from the command line (for example on a home server, NAS, or Raspberry Pi) without needing the desktop window open, with optional support for running behind a reverse proxy.

## Step 1: Create a web login

Before turning on the web server, you need at least one web user account for the open inventory file.

1. In the desktop app, choose **Server → Users…**.
2. Under **Add a user**, enter a username and a password (**12 to 256 characters**).
3. Click **Add user**.

A few things to know about web users:
- Web logins are stored inside each inventory file, so separate inventory files have their own user lists.
- Every web user has full permission to view and edit the entire inventory — there are no separate viewer or admin roles.
- You can rename users, reset passwords, or delete users from **Server → Users…** at any time (at least one user must remain). Resetting a password or deleting a user signs them out immediately.

## Step 2: Turn on the web server

1. Choose **Server → Server settings…**.
2. Tick **Enable the web server**.
3. Choose who can reach it under **Bind address**:
   - **This computer only (127.0.0.1)** *(default)* — only browsers on the same computer can connect.
   - **This network (0.0.0.0)** — lets phones, tablets, and other computers on your local Wi-Fi or LAN connect.
4. Set the **Port** (default `5180`).
5. *(Optional, recommended for network access)* Tick **Use HTTPS with a PFX certificate** and click **Browse…** to select your `.pfx` certificate file. If your certificate is password-protected, provide its password in the `INVENTORYMANAGER_CERT_PASSWORD` environment variable before starting Inventory Manager (the password is never saved in settings).
6. Click **Apply** (keeps the window open) or **Save** (closes the window).

The status box shows **Running** along with the address to open in your browser. If anything prevents the server from starting (for example, no user has been added yet or the port is already in use), the error is shown right in the window.

## Step 3: Open it in your browser

- **On the same computer:** Open the address shown in Server settings (by default `http://127.0.0.1:5180/`).
- **On a phone, tablet, or another computer:** Use this computer's local network address with the chosen port, such as `http://192.168.1.50:5180/` (or `https://…` if you configured HTTPS).
- Sign in with the username and password you created in Step 1.

Once signed in, you can change your own password from the web interface at any time (changing it signs out any other active browser sessions for your account).

Sessions stay active for up to **8 hours of inactivity** (or **7 days** maximum). Closing Inventory Manager, turning off the web server, or switching to a different inventory file signs everyone out automatically.

## What you can do in the browser

| Available in the browser | Desktop app (or command line) only |
| --- | --- |
| Browse the full container and item tree (with global and per-container item grouping and sorting, plus moving grouped items together) | Create, rename, reset, or delete web users *(desktop app or `users` CLI)* |
| Switch the inventory's default profile | Upload, download, replace, or save file attachments *(desktop app)* |
| Add, edit, move, and duplicate containers and items (with profile filtering) | Use **Consume…** and view the **Consumption log** or **Movement log** *(desktop app)* |
| Delete items, and delete containers (with either **Delete everything** or **Keep contents**) | Set desired minimum stock quantities *(desktop app)* |
| Create and edit **Note** text and **List** checklists | Generate and export the 5 PDF reports *(desktop app)* |
| View **Attachment** file names and sizes (and move, duplicate, or delete Attachment items) | Search the tree, customize types/fields, export/import, or switch inventory files *(desktop app)* |
| Change your own login password | |

### Grouping identical items in the browser

- **Global toggle:** Open **Controls** in the top bar and tick or untick **Group items** to turn grouping on or off across the whole inventory file.
- **Per-container override:** Use the **Grouping** dropdown in the container toolbar — or the **Virtual item grouping** selector when creating or editing a container — to choose **Inherit (On/Off)**, **Always group**, or **Never group**.
- **What must match and how to work with groups:** Two or more standard Food or Equipment items in the same container group together when they match exactly on **name** (case-sensitive), **item type**, **expiry date**, **maintenance date**, **minimum quantity**, and **custom field values** (notes, checklists, attachments, and single items stay ungrouped). Click **Move** on a group row to move all items in that group to another container at once, or click the group row to expand it, view its shared custom fields, and use **Edit**, **Duplicate**, **Move**, or **Delete** on the individual items inside.

### Sorting items in the browser

- **Default sort for the whole file:** Open **Controls** in the top bar and use **Sort** and the **Asc** / **Desc** button to sort items and groups by **Name**, **Expiry date**, or **Maintenance date**.
- **Per-container override:** Use **Sort items** and **Order** in the container toolbar — or **Item sort** and **Sort direction** when creating or editing a container — to inherit the file default or override it for that container. When sorting by expiry or maintenance date, items without a date always appear at the end in both ascending and descending order.

### Using the top bar

The compact top bar shows **Inventory Manager**, your user name, and a **Controls** button (collapsed by default so more of your inventory fits on screen). Click **Controls** to expand the container switcher, default profile selector, global **Group items** and **Sort** defaults, **Install app** (when supported), **Change password**, and **Log out**.

### Installing as an app on your phone or computer

You can install the browser interface onto your phone, tablet, or desktop home screen so it opens in its own window like a regular app:

- **Android (Chrome) or desktop (Chrome / Edge):** When your browser offers installation, open **Controls** in the top bar (or use the button on the sign-in card), click **Install app**, and confirm.
- **iPhone or iPad (Safari):** Tap **Share**, then choose **Add to Home Screen**.
- **Requirements and offline behavior:** Browser installation requires **HTTPS** (or connecting on the same computer). When a newer version of the web app is available, a banner appears at the top with a **Reload** button so you can update when you are ready. Your inventory data is never stored offline on your device — you still need a connection to the server to view or update your items.

## Running the standalone web server (without the desktop app)

If you want your inventory available even when the desktop app is closed — for example on an always-on computer, home server, or Raspberry Pi — you can run the standalone web server from the command line:

```sh
dotnet run --project src/InventoryManager.Web -- --database /path/to/inventory.db --bind 0.0.0.0 --port 5180
```

You can also publish it as a release build (including the web interface, requires Node.js 22.12+):

```sh
dotnet publish src/InventoryManager.Web -c Release
```

### Managing web logins from the command line

You can add, list, rename, reset, or remove web logins without opening the desktop app:

```sh
dotnet run --project src/InventoryManager.Web -- users list --database /path/to/inventory.db
dotnet run --project src/InventoryManager.Web -- users add alice --database /path/to/inventory.db
dotnet run --project src/InventoryManager.Web -- users rename alice alicia --database /path/to/inventory.db
dotnet run --project src/InventoryManager.Web -- users reset-password alicia --database /path/to/inventory.db
dotnet run --project src/InventoryManager.Web -- users delete alicia --database /path/to/inventory.db
```

Passwords are prompted interactively without echoing to the screen (or pass `--password-stdin` to supply a password over standard input in scripts).

### Running behind a reverse proxy

If you place the standalone web server behind a reverse proxy (such as Caddy, Nginx, or Traefik) that handles HTTPS for you, pass `--trust-proxy` so sign-in rate limits track each visitor separately and secure HTTPS cookies are issued properly:

- **Proxy on the same machine** (recommended whenever possible — keeps plain HTTP on loopback only):
  ```sh
  dotnet run --project src/InventoryManager.Web -- --database /path/to/inventory.db --bind 127.0.0.1 --port 5180 --trust-proxy
  ```
- **Proxy on another address or Docker subnet:** Pass the proxy's IP address or subnet (repeatable; add `--trust-proxy-hops <1-10>` if traffic passes through more than one trusted proxy):
  ```sh
  dotnet run --project src/InventoryManager.Web -- --database /path/to/inventory.db --bind 0.0.0.0 --port 5180 --trust-proxy 172.18.0.2
  ```

Two important reverse-proxy safeguards:

- **Lock down direct access with a firewall when binding beyond `127.0.0.1`.** If you bind plain HTTP to `0.0.0.0` (or another network address) with `--trust-proxy`, the server prints a warning reminding you to restrict direct access to that port with firewall rules so only your reverse proxy can reach it — otherwise browsers connecting directly over the network would bypass HTTPS. When the proxy runs on the same machine, prefer `--bind 127.0.0.1` (or enable `--https`).
- **Make sure your reverse proxy sets (overwrites) the forwarded HTTPS header.** Configure your proxy to overwrite `X-Forwarded-Proto` with the real scheme (`https` or `http`) on every forwarded request rather than passing through whatever a browser sent, so a visitor over plain HTTP cannot fake an HTTPS connection.

Only connections arriving from the proxy addresses you specify have their forwarded headers trusted; direct connections from other devices cannot spoof them.

## Practical safety tips

- **Avoid plain HTTP on shared or untrusted Wi-Fi.** When the server is bound to a network address (such as `0.0.0.0`) without HTTPS, passwords and session data travel unencrypted across the network (the desktop settings window shows a yellow warning, and the standalone server prints a warning on startup). Use HTTPS, place it behind a properly firewalled reverse proxy, or keep it set to **This computer only (`127.0.0.1`)**.
- **Use strong, unique passwords** of at least 12 characters for every web user.
- **Turn the server off when you don't need it** by unchecking **Enable the web server** in **Server → Server settings…** (or stopping the standalone server process).
- **Protect your inventory files and backups.** Because web logins live inside the inventory file, treat the file and its backups with the same care as any private document.
