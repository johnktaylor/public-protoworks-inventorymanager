# Inventory Manager

Inventory Manager is a cross-platform desktop application for keeping track of workshop parts, trade storerooms, creative gear, and emergency supplies. Everything lives in a single local file on your computer — no cloud account, subscription, or internet connection required.

It runs on Windows, macOS, and Linux, and comes ready to use with **20 built-in inventory profiles** tailored for different trades, workshops, retail storerooms, creative media, office, tailoring, unmanned vehicles, and household needs.

## Key features

- **Nested container tree:** Organize your supplies the way you actually store them — rooms, shelves, racks, bins, and cases inside `Storage`, plus an `Unallocated` area for items waiting to be put away.
- **20 built-in profiles (plus custom profiles):** Pick a starting profile when you create an inventory file so the most relevant item and container types appear first, while still mixing types from any profile whenever you need.
- **Expiry, maintenance, and low-stock tracking:** Set expiry dates, maintenance dates, and desired minimum quantities so you always know what is due or running low.
- **5 printable PDF reports:** Generate clean A4 reports for **Items by container**, **Upcoming maintenance**, **Upcoming expiry**, **Item resupply**, and **Consumption log**.
- **Notes, checklists, and file attachments:** Store plain-text notes, checkable lists, and files (such as manuals, receipts, or calibration sheets) directly inside your inventory file.
- **Usage and movement history:** Deduct supplies as you use them with **Consume…** and review a history of every item consumed or moved between containers.
- **Optional web browser access:** Turn on the built-in local web server in the desktop app — or run the standalone headless web server (`src/InventoryManager.Web`) on a home server or behind a reverse proxy — to browse and update your inventory from a phone, tablet, or another computer.
- **Optional AI assistant integration:** Connect a compatible local AI assistant (such as Claude Desktop) to search, ask questions about, or help organize your inventory.
- **Safe local storage:** Keep separate inventory files for different workshops or locations, rely on automatic safety backups before upgrades or imports, and move data cleanly between files.

## Built-in profiles

Every inventory file lets you pick a default profile (which you can change at any time). The 20 built-in profiles are:

1. **Electronics Workshop Storeroom** — Electronic components, SMD reels, PCBs, ESD-safe storage, soldering tools, and bench test gear.
2. **Electricians Storeroom** — Electrical cabling, breakers, outlets, conduit, enclosures, relays, meters, and trade tools.
3. **Plumbers Storeroom** — Pipes, fittings, valves, faucets, seals, solders, sealants, pumps, and plumbing trade tools.
4. **Metal Working / Fabrication Workshop Storeroom** — Sheet metal, bar stock, fasteners, welding consumables, shielding gases, abrasives, and tooling.
5. **Carpentry, Joinery & Woodworking Workshop Storeroom** — Lumber, sheet goods, bench joinery, doors and sashes, ironmongery, wood fasteners, adhesives, finishes, blades, clamps, and hand tools.
6. **Builders & General Construction Storeroom** — Masonry, bricks, cement, aggregates, structural fixings, membranes, site access, and general building gear.
7. **Plasterers & Drylining Storeroom** — Plasterboard, bagged plaster and render, corner beads, scrim tape, bonding agents, trowels, and drylining gear.
8. **Painters & Decorators Storeroom** — Interior and exterior paints, primers, wallpaper, brushes, rollers, fillers, masking, and decorating access gear.
9. **Glazing & Fenestration Storeroom** — Double and triple glazed units, uPVC and aluminium profiles, locks, friction stays, weatherseals, packers, and glazing tools.
10. **Gardening, Grounds & Landscaping Storeroom** — Seeds, compost, fertilisers, pots, irrigation, landscaping materials, garden hand tools, and grounds power machinery.
11. **Automotive Mechanics & Vehicle Workshop Storeroom** — Engine fluids, filters, brakes, belts, ignition parts, automotive fasteners, sockets, diagnostics, and lifting gear.
12. **Machinists & Precision Engineering Workshop Storeroom** — End mills, carbide inserts, collets, tool holders, taps and dies, metrology gauges, billet stock, and precision workholding.
13. **Videography & Photography Storeroom** — Camera bodies, lenses, filters, tripods, gimbals, studio lighting, audio gear, monitors, storage media, batteries, drones, and set consumables.
14. **Pest Control Storeroom** — Rodenticides, insecticides, traps, bait stations, proofing materials, sprayers, inspection tools, and chemical PPE.
15. **Product Reviewers Storeroom** — Review loaners, embargoed press samples, forwarding queues, seeded gear, test bench instruments, original packaging, and shipping supplies for video and print reviewers.
16. **Small Retailer & Online Seller Storeroom** — Retail shop merchandise, eBay and online marketplace listings, pre-owned and graded resale stock, bundles, customer returns, packing materials, shipping labels, POS supplies, and display fixtures.
17. **Home & Small Office** — Workstations, monitors, peripherals, networking hardware, printers and toner, cables and docks, stationery, filing and archive supplies, desk ergonomics, and office pantry consumables.
18. **Tailors & Seamstresses** — Fabrics and bolts, linings and interfacings, threads, zips, buttons and haberdashery, needles, shears, patterns, pressing equipment, sewing machines, and client alteration garments.
19. **Drones, UAVs & Submersibles** — Multirotor and fixed-wing UAVs, underwater ROVs and AUVs, propellers, thrusters, flight controllers, ESCs, radio links, FPV goggles, LiPo batteries and chargers, payloads, pressure hulls, tethers, and sonar.
20. **Emergency Preparation** *(default)* — Household emergency food stores, water, medical supplies, and preparedness gear.

You can also add your own custom profiles and icons in your local profiles folder — see [Using the App](docs/using-the-app.md#custom-profiles).

## Running the app

### Prerequisites

- **[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)** on Windows, macOS, or Linux.
- **Node.js 22.12 or later** *(optional)* — only needed if you want to build or publish the optional web browser interface.

### Start the desktop app

From the repository folder, run:

```sh
dotnet run --project src/InventoryManager
```

On first launch, Inventory Manager creates a default inventory file in your local application data folder (on Windows: `%LOCALAPPDATA%\InventoryManager\inventory.db`) and remembers it the next time you open the app.

### Publishing a release build

To package the desktop app along with the built-in web browser interface (requires Node.js 22.12+):

```sh
dotnet publish src/InventoryManager -c Release
```

To package the standalone headless web server instead (also includes the web browser interface):

```sh
dotnet publish src/InventoryManager.Web -c Release
```

To publish either host without Node.js (skipping the web client build), add `-p:SkipSpaBuild=true`:

```sh
dotnet publish src/InventoryManager -c Release -p:SkipSpaBuild=true
```

## Guides

- **[Using the App](docs/using-the-app.md)** — Day-to-day walkthrough: organizing containers, tracking expiry and stock levels, notes, checklists, attachments, reports, custom types, custom profiles, and keyboard shortcuts.
- **[Web Browser Access](docs/web-server.md)** — Turning on the optional local web server in the desktop app, or running the standalone headless web server (with optional reverse-proxy support), to browse and edit your inventory from a phone, tablet, or another computer.
- **[Exporting & Importing Data](docs/jsonl-format.md)** — Exporting portable `.jsonl` files, importing safely without overwriting your data, and combining two inventory files.
- **[Using an AI Assistant](docs/mcp-interface.md)** — Connecting Inventory Manager to a compatible local AI assistant such as Claude Desktop.
- **[Code Walkthrough](docs/code-walkthrough.md)** — A 5-minute developer tour of the repository layout, how actions flow through the app, and where to look for common changes.

## License

Inventory Manager is licensed under the **Apache License, Version 2.0** — see [LICENSE](LICENSE) and [NOTICE](NOTICE) for details. Your own inventory `.db` files and custom external profiles remain yours.
