using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Services;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The node icon mapping is data, not a view concern: every built-in category,
/// reserved node, keyword fallback, default, and type-name change is checked.
/// </summary>
public sealed class NodeIconKeyTests : DatabaseTest
{
    [Fact]
    public void TypeIconCatalogueContainsOnlyTypeIcons_AndThePickerMatchesIt()
    {
        Assert.Same(IconCatalog.Automatic, IconCatalog.All[0]);
        Assert.Null(IconCatalog.Automatic.Key);
        Assert.Equal("automatic", IconCatalog.Automatic.GlyphKey);
        Assert.Equal(TypeIconKeys.All, IconCatalog.All.Skip(1).Select(choice => choice.Key!).ToArray());
        Assert.True(TypeIconKeys.IsKnown("root"));
        Assert.True(TypeIconKeys.IsKnown("package"));
        Assert.False(TypeIconKeys.IsKnown("add"));
        Assert.False(TypeIconKeys.IsKnown("pencil"));
        Assert.False(TypeIconKeys.IsKnown(null));
    }

    [Fact]
    public void OnlyRootAndUnallocatedForceTheirSystemIcons()
    {
        Assert.Equal("root", NodeIconKey.Resolve(NodeKind.Container, "Root", ReservedContainers.RootId));
        Assert.Equal("inbox", NodeIconKey.Resolve(NodeKind.Container, "Unallocated", ReservedContainers.UnallocatedId));

        // Home resolves like ordinary content: Household still maps to home,
        // while a retyped or overridden Home follows its type.
        Assert.Equal("home", NodeIconKey.Resolve(NodeKind.Container, "Household", ReservedContainers.MainId));
        Assert.Equal("people", NodeIconKey.Resolve(NodeKind.Container, "Family", ReservedContainers.MainId));
        Assert.Equal("tent", NodeIconKey.Resolve(NodeKind.Container, "Household", ReservedContainers.MainId, "tent"));
    }

    [Fact]
    public void BuiltInContainerTypesMapToTheirCategoryIcons()
    {
        Dictionary<string, string> expected = new(StringComparer.OrdinalIgnoreCase)
        {
            // Emergency Preparation (including shared containers)
            ["Household"] = "home",
            ["Family"] = "people",
            ["Group"] = "group",
            ["Box"] = "box",
            ["Bag"] = "bag",
            ["Shelf"] = "shelf",
            ["Bin or Tote"] = "storage-bin",
            ["Basket"] = "basket",
            ["Crate"] = "crate",
            ["Drawer"] = "drawer",
            ["Cabinet or Cupboard"] = "cabinet",
            ["Rack"] = "rack",
            ["Jar"] = "jar",
            ["Canister or Tub"] = "canister",
            ["Fridge"] = "fridge",
            ["Freezer"] = "freezer",
            ["Backpack or Go-Bag"] = "backpack",
            ["Storage Room or Zone"] = "room",
            ["Vehicle"] = "vehicle",

            // Electronics Workshop
            ["Electrostatic Bag (ESD)"] = "esd-bag",
            ["Component Case"] = "component-case",
            ["SMD Reel Holder"] = "wire-spool",
            ["Parts Drawer Cabinet"] = "parts-drawer",
            ["Anti-Static Bin"] = "esd-bag",
            ["Workbench"] = "workbench",
            ["Test Rack"] = "workbench",
            ["Solder Station Caddy"] = "soldering-iron",

            // Electricians Storeroom
            ["Cable Reel Rack"] = "wire-spool",
            ["Conduit Tube Carrier"] = "conduit",
            ["Electrical Parts Organizer"] = "component-case",
            ["Electrician Tool Pouch"] = "pliers",
            ["Breaker and Panel Bin"] = "bolt",
            ["Jobsite Box"] = "box",
            ["Service Van Shelving"] = "shelf",
            ["Electrical Locker"] = "bolt",

            // Plumbers Storeroom
            ["Pipe Rack"] = "pipe",
            ["Fittings Bin"] = "pipe-fitting",
            ["Brass and Copper Tray"] = "component-case",
            ["Plumber Tool Tote"] = "pipe-wrench",
            ["Service Van Drawer"] = "parts-drawer",
            ["Valve and Fixture Crate"] = "valve",
            ["Solvent and Sealant Cabinet"] = "sealant",

            // Metal Working / Fabrication
            ["Bar and Sheet Stock Rack"] = "steel-beam",
            ["Welding Rod Oven"] = "welding",
            ["Fastener Bin Cabinet"] = "parts-drawer",
            ["Heavy-Duty Steel Cabinet"] = "tool-chest",
            ["Rolling Tool Chest"] = "tool-chest",
            ["Gas Cylinder Rack"] = "gas-cylinder",
            ["Welding Cart"] = "welding",
            ["Scrap and Offcut Bin"] = "box",

            // Carpentry, Joinery & Woodworking
            ["Lumber Rack"] = "lumber",
            ["Sheet Goods Cart"] = "plywood",
            ["Hardware Organizer Bin"] = "component-case",
            ["Dowel and Offcut Bin"] = "lumber",
            ["Clamp Rack"] = "clamp",
            ["Finishing Cabinet"] = "paint-can",
            ["Tool Wall Pegboard"] = "pegboard",
            ["Power Tool Case"] = "tool-chest",
            ["Joinery Bit and Blade Case"] = "wood-chisel",

            // Builders & General Construction
            ["Site Material Lockup"] = "room",
            ["Pallet and Bulk Bag Bay"] = "brick-wall",
            ["Site Tool Vault"] = "tool-chest",
            ["Builder Van Rack"] = "vehicle",
            ["Fixings and Anchors Case"] = "component-case",
            ["PPE and Site Locker"] = "hard-hat",

            // Plasterers & Drylining
            ["Board and Sheet Stillage"] = "plasterboard",
            ["Plaster Bag Pallet"] = "cement-bag",
            ["Bead and Trim Tube"] = "angle-bead",
            ["Trowel and Hawk Tote"] = "plaster-hawk",
            ["Mixing and Bucket Crate"] = "mixing-bucket",

            // Painters & Decorators
            ["Paint and Flammable Cabinet"] = "paint-can",
            ["Brush and Roller Box"] = "paint-brush",
            ["Decorator Tool Tote"] = "paint-roller",
            ["Wallpaper Roll Rack"] = "wallpaper-roll",
            ["Dust Sheet Bag"] = "bag",
            ["Decorator Van Rack"] = "vehicle",

            // Glazing & Fenestration
            ["Glass A-Frame Stillage"] = "window-pane",
            ["Profile Cantilever Rack"] = "glazing-frame",
            ["Packer and Shim Organizer"] = "glazing-packer",
            ["Lock and Hardware Bin"] = "lock-cylinder",
            ["Sealant Tube Crate"] = "sealant",
            ["Glazier Van Frail"] = "vehicle",
            ["Glazing Tool Bag"] = "bag",

            // Gardening, Grounds & Landscaping
            ["Garden Shed and Tool Store"] = "home",
            ["Potting Bench"] = "flower-pot",
            ["Garden Tool Wall Rack"] = "shovel",
            ["Seed and Bulb Organizer"] = "sprout",
            ["Feed and Chemical Locker"] = "bottle",
            ["Greenhouse Staging"] = "shelf",
            ["Bulk Compost Bay"] = "sack",
            ["Grounds Trailer"] = "vehicle",

            // Automotive Mechanics & Vehicle Workshop
            ["Fluids and Oil Bund Rack"] = "oil-can",
            ["Socket and Spanner Drawer"] = "socket-wrench",
            ["Filter and Service Shelf"] = "oil-filter",
            ["Diagnostic Equipment Case"] = "diagnostic-scanner",
            ["Workshop Service Trolley"] = "tool-chest",
            ["Parts Washer Station"] = "pump",

            // Machinists & Precision Engineering
            ["Tool Holder Carousel Rack"] = "end-mill",
            ["Metrology and Gauge Case"] = "micrometer",
            ["Carbide Insert Organizer"] = "carbide-insert",
            ["Collet and Chuck Drawer"] = "lathe-chuck",
            ["Precision Instrument Cabinet"] = "parts-drawer",
            ["Machine Side Trolley"] = "tool-chest",

            // Pest Control Storeroom
            ["COSHH and Chemical Vault"] = "chemical-vault",
            ["Bait and Rodenticide Locker"] = "bait-station",
            ["Trap and Monitor Crate"] = "mouse-trap",
            ["Sprayer and Applicator Bay"] = "pest-sprayer",
            ["Proofing and Netting Rack"] = "bird-proofing",
            ["Technician Service Van Box"] = "box",

            // Videography & Photography Storeroom
            ["Pelican or Hard Flight Case"] = "flight-case",
            ["Dry Cabinet or Humidity Box"] = "dry-cabinet",
            ["Camera Bag or Backpack"] = "camera-bag",
            ["Lens Locker or Drawer"] = "camera-lens",
            ["Lighting and Stand Bay"] = "studio-light",
            ["Media and Battery Charging Station"] = "battery",

            // Product Reviewers Storeroom
            ["Embargo Safe or Locked Cabinet"] = "embargo-safe",
            ["Active Review Desk or Shoot Bay"] = "review-desk",
            ["Returns and Forwarding Dispatch Bay"] = "dispatch-bay",
            ["Inbound Press Parcel Intake"] = "forward-parcel",
            ["Original Packaging Rack"] = "packaging-box",
            ["Comparison and Reference Shelf"] = "benchmark-scale",
            ["Loaner Return Shipping Carton"] = "shipping-label",

            // Small Retailer & Online Seller Storeroom
            ["Shop Floor Display or Gondola"] = "store-shelf",
            ["Glass Counter or Lockable Display Case"] = "display-case",
            ["SKU Picking Bin or Location Bay"] = "sku-bin",
            ["Listing Prep and Photography Station"] = "photo-station",
            ["Packing Bench and Dispatch Station"] = "packing-bench",
            ["Courier Outbound Tote or Mail Sack"] = "mail-sack",
            ["Returns Quarantine and Inspection Bin"] = "return-arrow",

            // Home & Small Office
            ["Workstation or Desk"] = "office-desk",
            ["Filing Cabinet"] = "filing-cabinet",
            ["Server or Network Rack"] = "server-rack",
            ["Stationery Cupboard"] = "supply-cupboard",
            ["Cable and Tech Organizer"] = "cable-organizer",
            ["Archive Box or Banker Box"] = "archive-box",
            ["IT Spares and Loaner Locker"] = "it-locker",

            // Tailors & Seamstresses
            ["Fabric Bolt Rack"] = "bolt-rack",
            ["Haberdashery Drawer Cabinet"] = "haberdashery-drawer",
            ["Thread Rack or Spool Stand"] = "thread-rack",
            ["Cutting Table"] = "cutting-table",
            ["Garment Rail or Fitting Rack"] = "garment-rail",
            ["Pattern Hook Rail or Flat File"] = "pattern-file",
            ["Pressing Station"] = "pressing-board",

            // Drones, UAVs & Submersibles
            ["UAV Hangar Bay or Aircraft Rack"] = "uav-hangar",
            ["LiPo Fireproof Bunker or Battery Cabinet"] = "lipo-safe",
            ["Tether Spool or Umbilical Drum"] = "tether-reel",
            ["ROV Deployment Case or Subsea Trunk"] = "rov-case",
            ["Ground Control and Telemetry Case"] = "telemetry-station",
            ["Propeller and Airframe Spares Tray"] = "spares-organizer",
            ["Subsea Rinse and Maintenance Tank"] = "rinse-station",
        };

        Assert.Equal(150, BuiltInTypes.ContainerTypes.Count);
        Assert.Equal(expected.Count, BuiltInTypes.ContainerTypes.Count);

        foreach (BuiltInContainerType type in BuiltInTypes.ContainerTypes)
        {
            Assert.True(expected.TryGetValue(type.Name, out string? expectedIcon), $"Missing expected icon for '{type.Name}'.");
            Assert.Equal(
                expectedIcon,
                NodeIconKey.Resolve(NodeKind.Container, type.Name, Guid.NewGuid()));
            Assert.Equal(expectedIcon, BuiltInTypes.GetDefaultContainerIconKey(type.Name));
        }
    }

    [Fact]
    public void StorageRoomTypesUseTheRoomIcon()
    {
        Assert.True(TypeIconKeys.IsKnown("room"));

        Assert.Equal(
            "room",
            NodeIconKey.Resolve(NodeKind.Container, "Storage Room", Guid.NewGuid()));
        Assert.Equal(
            "room",
            NodeIconKey.Resolve(NodeKind.Container, "Storage Room or Zone", Guid.NewGuid()));
    }

    [Fact]
    public void BuiltInItemTypesMapToTheirCategoryIcons()
    {
        Dictionary<string, string> expected = new(StringComparer.OrdinalIgnoreCase)
        {
            // Emergency Preparation - Food
            ["Canned Food"] = "can",
            ["Conserves"] = "conserves",
            ["Perishable"] = "leaf",
            ["Dry Goods"] = "sack",
            ["Frozen Food"] = "snowflake",
            ["Beverages and Water"] = "bottle",
            ["Snacks"] = "cookie",
            ["Baking Supplies"] = "bowl",
            ["Condiments, Sauces, and Oils"] = "condiment",
            ["Spices and Seasoning"] = "spice-jar",
            ["Emergency Rations"] = "rations",
            ["Baby Food and Formula"] = "baby-bottle",
            ["Pet Food"] = "paw",

            // Emergency Preparation - Equipment
            ["Water Storage and Filtration"] = "water-jug",
            ["Cooking Equipment and Fuel"] = "cooking-stove",
            ["Lighting"] = "bulb",
            ["Power, Batteries, and Solar"] = "battery",
            ["First Aid and Medical"] = "first-aid",
            ["Tools and Repair"] = "wrench",
            ["Communication and Signalling"] = "signal",
            ["Heating and Warmth"] = "flame",
            ["Sanitation and Hygiene"] = "hygiene",
            ["Shelter and Bedding"] = "tent",
            ["Fire Safety"] = "fire-extinguisher",

            // Electronics Workshop
            ["Resistors"] = "resistor",
            ["Capacitors"] = "capacitor",
            ["Inductors"] = "inductor",
            ["Diodes and LEDs"] = "diode",
            ["Transistors and MOSFETs"] = "transistor",
            ["Integrated Circuits"] = "microchip",
            ["Connectors and Headers"] = "connector",
            ["Switches and Buttons"] = "switch-toggle",
            ["Wire, Cable and Heat Shrink"] = "wire-spool",
            ["PCBs and Protoboards"] = "pcb",
            ["Sensors and Modules"] = "signal",
            ["Solder, Flux and Wick"] = "soldering-iron",
            ["Fuses and Circuit Protection"] = "fuse",
            ["Electronic Test Instruments"] = "multimeter",
            ["Soldering and Rework Tools"] = "soldering-iron",
            ["Bench Power Supplies"] = "power-supply",

            // Electricians Storeroom
            ["Electrical Wire and Cable"] = "wire-spool",
            ["Circuit Breakers and Fuses"] = "fuse",
            ["Outlets and Switches"] = "outlet",
            ["Junction Boxes and Enclosures"] = "junction-box",
            ["Conduit and Fittings"] = "conduit",
            ["Wire Nuts and Terminals"] = "wire-nut",
            ["Cable Ties and Clips"] = "wire-nut",
            ["Electrical Test Meters"] = "multimeter",
            ["Electrical Tape and Insulation"] = "tape-roll",
            ["Lighting Fixtures and Lamps"] = "bulb",
            ["Relays and Contactors"] = "switch-toggle",
            ["Grounding Hardware"] = "bolt",
            ["Electrician Hand Tools"] = "pliers",

            // Plumbers Storeroom
            ["Pipes and Tubing"] = "pipe",
            ["Pipe Fittings and Couplings"] = "pipe-fitting",
            ["Valves and Shutoffs"] = "valve",
            ["Faucets and Fixtures"] = "faucet",
            ["Gaskets, O-Rings and Washers"] = "gasket",
            ["Pipe Clamps and Hangers"] = "pipe-fitting",
            ["Plumbing Solder and Flux"] = "soldering-iron",
            ["Sealants and PTFE Tape"] = "sealant",
            ["Drain and Trap Assemblies"] = "pipe-fitting",
            ["Pumps and Pressure Switches"] = "pump",
            ["Plumbing Hand Tools"] = "pipe-wrench",
            ["Pipe Cutters and Threaders"] = "pipe-wrench",
            ["Drain Cleaning Equipment"] = "pump",

            // Metal Working / Fabrication
            ["Sheet Metal and Plate"] = "sheet-metal",
            ["Bar, Rod and Tube Stock"] = "steel-beam",
            ["Structural Steel and Angle"] = "steel-beam",
            ["Fasteners, Bolts and Nuts"] = "bolt-nut",
            ["Welding Wire and Electrodes"] = "welding",
            ["Shielding Gas Cylinders"] = "gas-cylinder",
            ["Grinding and Cutting Discs"] = "grinding-disc",
            ["Cutting and Drilling Tooling"] = "drill-bit",
            ["Measuring and Layout Tools"] = "caliper",
            ["Clamps, Vises and Fixturing"] = "clamp",
            ["Metalworking Hand Tools"] = "wrench",
            ["Cutting Oil and Lubricants"] = "oil-can",
            ["Welding PPE and Safety Gear"] = "welding-mask",

            // Carpentry, Joinery & Woodworking
            ["Lumber and Timber"] = "lumber",
            ["Plywood and Sheet Goods"] = "plywood",
            ["Moulding, Trim and Dowels"] = "lumber",
            ["Wood Screws, Nails and Staples"] = "screw",
            ["Hinges and Cabinet Hardware"] = "hinge",
            ["Wood Glue and Adhesives"] = "glue-bottle",
            ["Stains, Finishes and Varnishes"] = "paint-can",
            ["Sandpaper and Abrasives"] = "sandpaper",
            ["Saw Blades and Router Bits"] = "saw-blade",
            ["Wood Clamps and Jigs"] = "clamp",
            ["Hand Planes, Chisels and Saws"] = "wood-plane",
            ["Carpentry Measuring Tools"] = "ruler",
            ["Dust Collection and Safety Gear"] = "dust-mask",
            ["Biscuits, Tenons and Joinery Fixings"] = "wood-chisel",
            ["Door and Window Ironmongery"] = "door-handle",

            // Builders & General Construction
            ["Bricks, Blocks and Masonry"] = "brick-wall",
            ["Cement, Mortar and Aggregates"] = "cement-bag",
            ["Timber Studwork and Structural Wood"] = "lumber",
            ["Damp Proofing, Membranes and Insulation"] = "insulation-roll",
            ["Lintels, Wall Ties and Masonry Fixings"] = "bolt-nut",
            ["Adhesives, Foams and Building Sealants"] = "sealant",
            ["Drainage, Guttering and Underground Pipe"] = "pipe",
            ["Scaffolding, Ladders and Access Gear"] = "ladder",
            ["Masonry and Concreting Hand Tools"] = "trowel",
            ["Site Power Tools and Mixers"] = "tool-chest",
            ["Wheelbarrows, Buckets and Mixing Tubs"] = "wheelbarrow",
            ["Site Safety and Hi-Vis PPE"] = "hard-hat",

            // Plasterers & Drylining
            ["Plasterboard and Drylining Sheets"] = "plasterboard",
            ["Bagged Plaster, Skim and Render"] = "cement-bag",
            ["Angle Beads, Stop Beads and Trims"] = "angle-bead",
            ["Scrim Tape and Jointing Compounds"] = "tape-roll",
            ["Bonding Agents, PVA and Primers"] = "glue-bottle",
            ["Drywall Screws and Board Fixings"] = "screw",
            ["Plastering Trowels, Hawks and Darbies"] = "plaster-hawk",
            ["Mixing Paddles, Whisks and Buckets"] = "mixing-bucket",
            ["Stilts, Hop-Ups and Trestles"] = "hop-up",
            ["Plastering Dust Sheets and Masking"] = "dust-mask",

            // Painters & Decorators
            ["Emulsion and Masonry Paints"] = "paint-can",
            ["Gloss, Satin and Trim Paints"] = "paint-can",
            ["Primers, Undercoats and Stain Blockers"] = "paint-can",
            ["Wallpaper, Lining Paper and Pastes"] = "wallpaper-roll",
            ["Paint Brushes and Cutting-In Tools"] = "paint-brush",
            ["Paint Rollers, Sleeves and Poles"] = "paint-roller",
            ["Fillers, Caulk and Prep Compounds"] = "sealant",
            ["Masking Tape and Dust Sheets"] = "tape-roll",
            ["Decorating Scrapers and Sanding Gear"] = "putty-knife",
            ["Solvents, Thinners and Brush Cleaners"] = "bottle",
            ["Decorating Steps and Trestles"] = "step-ladder",
            ["Decorator Masks and Protective Gear"] = "dust-mask",

            // Glazing & Fenestration
            ["Double and Triple Glazed Units"] = "window-pane",
            ["uPVC and Aluminium Frame Profiles"] = "glazing-frame",
            ["Glazing Beads, Trims and Cills"] = "glazing-frame",
            ["Window and Door Locks and Espags"] = "lock-cylinder",
            ["Friction Stays and Door Hinges"] = "hinge",
            ["Window and Door Handles and Cylinders"] = "door-handle",
            ["Weatherseals, Gaskets and Woolpile"] = "gasket",
            ["Glazing Packers, Shims and Bridge Blocks"] = "glazing-packer",
            ["Frame Fixings and Masonry Anchors"] = "screw",
            ["Glazing Silicones, Foams and Cleaners"] = "sealant",
            ["Glass Suction Cups and Handling Gear"] = "suction-cup",
            ["Glazing Shovels, Mallets and Cut-Proof PPE"] = "putty-knife",

            // Gardening, Grounds & Landscaping
            ["Seeds, Bulbs and Propagation Supplies"] = "sprout",
            ["Compost, Soil, Bark and Mulch"] = "sack",
            ["Fertilisers, Feeds and Plant Treatments"] = "bottle",
            ["Pots, Planters and Seed Trays"] = "flower-pot",
            ["Irrigation, Hoses and Sprinklers"] = "watering-can",
            ["Fencing, Stakes and Landscape Fabric"] = "lumber",
            ["Paving, Edging and Garden Aggregates"] = "brick-wall",
            ["Pruning, Digging and Hand Garden Tools"] = "pruning-shears",
            ["Mowers, Strimmers and Hedge Trimmers"] = "lawnmower",
            ["Two-Stroke Fuel, Chain Oil and Line"] = "oil-can",
            ["Greenhouse and Plant Support Hardware"] = "leaf",
            ["Gardening Gloves, Boots and Outdoor PPE"] = "hard-hat",

            // Automotive Mechanics & Vehicle Workshop
            ["Engine Oil, Transmission and Brake Fluids"] = "oil-can",
            ["Oil, Air, Fuel and Cabin Filters"] = "oil-filter",
            ["Brake Pads, Discs and Caliper Parts"] = "brake-disc",
            ["Belts, Hoses and Cooling Components"] = "gasket",
            ["Spark Plugs, Ignition and Engine Sensors"] = "spark-plug",
            ["Automotive Bulbs, Fuses and Batteries"] = "battery",
            ["Automotive Clips, Fasteners and Washers"] = "bolt-nut",
            ["Bearings, Seals and Suspension Parts"] = "gasket",
            ["Sockets, Spanners and Torque Wrenches"] = "socket-wrench",
            ["Diagnostic Scanners and Automotive Meters"] = "diagnostic-scanner",
            ["Jacks, Axle Stands and Lifting Gear"] = "car-jack",
            ["Degreasers, Shop Towels and Garage PPE"] = "bottle",

            // Machinists & Precision Engineering
            ["End Mills and Milling Cutters"] = "end-mill",
            ["Carbide Inserts and Lathe Tooling"] = "carbide-insert",
            ["Collets, Chucks and Tool Holders"] = "lathe-chuck",
            ["Taps, Dies and Threading Tools"] = "tap-die",
            ["Reamers, Boring Bars and Broaches"] = "drill-bit",
            ["Precision Metrology and Gauges"] = "micrometer",
            ["Billet and Precision Stock Material"] = "steel-beam",
            ["Workholding, Machine Vices and Parallels"] = "machine-vice",
            ["Deburring and Surface Finishing Tools"] = "sandpaper",
            ["CNC Fixtures and Soft Jaws"] = "machine-vice",

            // Pest Control Storeroom
            ["Rodenticides and Bait Blocks"] = "bait-station",
            ["Insecticides and Residual Sprays"] = "pest-sprayer",
            ["Gel Baits and Insecticidal Dusts"] = "pest-bug",
            ["Snap Traps and Mechanical Traps"] = "mouse-trap",
            ["Live Catch Traps and Cages"] = "live-trap",
            ["Bait Stations and Tamper-Resistant Boxes"] = "bait-station",
            ["Insect Monitors and Pheromone Traps"] = "pest-bug",
            ["Bird Proofing Spikes, Netting and Wire"] = "bird-proofing",
            ["Rodent Proofing Mesh, Brushes and Sealants"] = "proofing-mesh",
            ["Sprayers, Foggers and Dusters"] = "pest-sprayer",
            ["Inspection Torches, UV Lamps and Endoscopes"] = "bulb",
            ["Pest Control Respirators and Chemical PPE"] = "dust-mask",

            // Videography & Photography Storeroom
            ["Camera Bodies and Cinema Cameras"] = "camera-body",
            ["Prime and Zoom Lenses"] = "camera-lens",
            ["Lens Filters, Matte Boxes and Adapters"] = "camera-filter",
            ["Tripods, Monopods and Fluid Heads"] = "tripod",
            ["Gimbals, Sliders and Camera Rigs"] = "gimbal",
            ["Studio Lights, LED Panels and Flashes"] = "studio-light",
            ["Light Modifiers, Softboxes and Reflectors"] = "softbox",
            ["Light Stands, C-Stands and Grip Hardware"] = "tripod",
            ["Microphones, Recorders and Wireless Audio"] = "microphone",
            ["Field Monitors, Viewfinders and Transmitters"] = "field-monitor",
            ["Memory Cards, SSDs and Card Readers"] = "memory-card",
            ["Camera Batteries, V-Mounts and Chargers"] = "battery",
            ["Video, Audio and Power Cables"] = "wire-spool",
            ["Drones and Aerial Accessories"] = "drone",
            ["Backdrops, Gels and Set Consumables"] = "tape-roll",

            // Product Reviewers Storeroom
            ["Review Loaner Units"] = "review-unit",
            ["Embargoed Pre-Release Samples"] = "embargo-seal",
            ["Forwarding Queue Samples"] = "forward-parcel",
            ["Seeded and Keep-Sample Products"] = "review-gift",
            ["Long-Term Review Units"] = "calendar-clock",
            ["Comparison and Reference Benchmarks"] = "benchmark-scale",
            ["Retail Boxes and Original Packaging"] = "packaging-box",
            ["Review Accessories, Chargers and Dongles"] = "cable-adapter",
            ["Test Bench and Measurement Gear"] = "test-meter",
            ["Studio Props and Set Dressing"] = "studio-prop",
            ["Shipping Labels, Return Docs and Waybills"] = "shipping-label",
            ["Packing Materials and Shipping Supplies"] = "tape-roll",
            ["Giveaway and Reader Prize Stock"] = "trophy-prize",

            // Small Retailer & Online Seller Storeroom
            ["Retail Merchandise Stock"] = "price-tag",
            ["Online Marketplace Listings"] = "online-listing",
            ["Pre-Owned, Vintage and Graded Stock"] = "graded-item",
            ["Bundles, Multi-Packs and Job Lots"] = "bundle-lot",
            ["Seasonal and Promotional Merchandise"] = "promo-badge",
            ["Sold Orders Awaiting Dispatch"] = "order-parcel",
            ["Customer Returns and Faulty Stock"] = "return-arrow",
            ["Sample, Display and Tester Units"] = "display-stand",
            ["Mailers, Cartons and Packing Supplies"] = "mailer-envelope",
            ["Shipping Labels, Barcode Stickers and Price Tags"] = "barcode-tag",
            ["Retail Bags, Tissue and Gift Wrapping"] = "shopping-bag",
            ["POS Hardware, Scales and Label Printers"] = "label-printer",
            ["Shop Fixtures, Signage and Display Hardware"] = "shop-signage",

            // Home & Small Office
            ["Computers, Laptops and Workstations"] = "laptop",
            ["Monitors and Display Arms"] = "desktop-monitor",
            ["Keyboards, Mice and Input Peripherals"] = "keyboard-mouse",
            ["Docks, Hubs, Chargers and Power Bricks"] = "power-dock",
            ["Networking, Routers and Wi-Fi Hardware"] = "network-router",
            ["External Drives, NAS and Backup Media"] = "hard-drive",
            ["Printers, Scanners and Shredders"] = "office-printer",
            ["Ink, Toner and Printer Consumables"] = "toner-cartridge",
            ["Office Paper, Envelopes and Notebooks"] = "paper-ream",
            ["Pens, Markers and Desk Stationery"] = "desk-pen",
            ["Binders, Folders and Filing Supplies"] = "file-folder",
            ["Office Cables, Adapters and Patch Leads"] = "patch-cable",
            ["Office Chairs, Desk Furniture and Ergonomics"] = "office-chair",
            ["Cleaning, Breakroom and Office Essentials"] = "coffee-cup",

            // Tailors & Seamstresses
            ["Woven and Dressmaking Fabrics"] = "fabric-bolt",
            ["Linings, Interfacings and Canvas"] = "fabric-swatch",
            ["Sewing, Overlocker and Embroidery Threads"] = "thread-spool",
            ["Buttons, Snaps, Hooks and Fastenings"] = "sewing-button",
            ["Zips and Zip Hardware"] = "zipper",
            ["Trims, Ribbons, Bias Binding and Elastic"] = "ribbon-trim",
            ["Sewing Needles, Pins and Hand-Sewing Tools"] = "sewing-needle",
            ["Tailor Shears, Rotary Cutters and Blades"] = "tailor-shears",
            ["Measuring, Chalk and Pattern Drafting Tools"] = "measuring-tape",
            ["Patterns, Blocks and Pattern Paper"] = "garment-pattern",
            ["Sewing Machines, Overlockers and Parts"] = "sewing-machine",
            ["Irons, Steamers and Pressing Equipment"] = "steam-iron",
            ["Client Garments and Alterations"] = "garment-hanger",
            ["Dress Forms, Garment Bags and Studio Supplies"] = "dress-form",

            // Drones, UAVs & Submersibles
            ["Multirotor and Fixed-Wing UAVs"] = "uav-airframe",
            ["Submersibles, ROVs and AUVs"] = "submersible-rov",
            ["Propellers, Rotors and Guards"] = "propeller",
            ["Brushless Motors, Thrusters and ESCs"] = "rov-thruster",
            ["Flight Controllers, Autopilots and Companion Computers"] = "flight-controller",
            ["Radio Transmitters, Receivers and Telemetry Links"] = "radio-transmitter",
            ["FPV Goggles, Ground Stations and Antennas"] = "fpv-goggles",
            ["GPS, Compasses, Airspeed and Navigation Modules"] = "gps-module",
            ["LiPo, Li-Ion and Smart Flight Batteries"] = "lipo-pack",
            ["Balance Chargers, Power Distribution and LiPo Safes"] = "battery-charger",
            ["Aerial Payloads, Thermal Cameras and Gimbals"] = "uav-payload",
            ["Pressure Enclosures, Acrylic Tubes, O-Rings and Seals"] = "pressure-hull",
            ["Subsea Tethers, Umbilicals and Wet-Mate Connectors"] = "subsea-tether",
            ["Sonar, Depth Sensors, Subsea Lights and Buoyancy"] = "sonar-sensor",

            // Reserved content kinds
            ["Note"] = "inbox",
            ["List"] = "basket",
            ["Attachment"] = "package",
        };

        Assert.Equal(272, BuiltInTypes.ItemTypes.Count);
        Assert.Equal(expected.Count, BuiltInTypes.ItemTypes.Count);

        foreach (BuiltInItemType type in BuiltInTypes.ItemTypes)
        {
            Assert.True(expected.TryGetValue(type.Name, out string? expectedIcon), $"Missing expected icon for '{type.Name}'.");
            Assert.Equal(
                expectedIcon,
                NodeIconKey.Resolve(NodeKind.Item, type.Name, Guid.NewGuid()));

            if (!ItemKindRules.IsContent(type.Kind))
            {
                Assert.Equal(expectedIcon, BuiltInTypes.GetDefaultItemIconKey(type.Name));
            }
        }
    }

    [Theory]
    [InlineData("My food stores", "can")]
    [InlineData("Water containers", "drop")]
    [InlineData("Group storage", "group")]
    [InlineData("Tool crate", "wrench")]
    [InlineData("Lighting kit", "bulb")]
    [InlineData("Battery bank", "battery")]
    [InlineData("Medical supplies", "first-aid")]
    [InlineData("Backpack", "backpack")]
    [InlineData("Storage box", "box")]
    [InlineData("Jam jars", "jar")]
    [InlineData("Camp tent", "tent")]
    [InlineData("Delivery vehicle", "vehicle")]
    public void UserTypeNamesUseKeywordFallbacks(string typeName, string expected)
    {
        NodeKind kind = typeName.Contains("box", StringComparison.OrdinalIgnoreCase) ||
                        typeName.Contains("crate", StringComparison.OrdinalIgnoreCase) ||
                        typeName.Contains("jar", StringComparison.OrdinalIgnoreCase)
            ? NodeKind.Container
            : NodeKind.Item;

        Assert.Equal(expected, NodeIconKey.Resolve(kind, typeName, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(NodeKind.Item, "Vintage Cine Lens", "camera-lens")]
    [InlineData(NodeKind.Item, "Mirrorless Camera", "camera-body")]
    [InlineData(NodeKind.Item, "Video Tripod", "tripod")]
    [InlineData(NodeKind.Item, "Travel Monopod", "tripod")]
    [InlineData(NodeKind.Item, "3-Axis Gimbal", "gimbal")]
    [InlineData(NodeKind.Item, "Octagonal Softbox", "softbox")]
    [InlineData(NodeKind.Item, "Collapsible Reflector", "softbox")]
    [InlineData(NodeKind.Item, "Shotgun Microphone", "microphone")]
    [InlineData(NodeKind.Item, "Clip-On Lavalier", "microphone")]
    [InlineData(NodeKind.Item, "FPV Drone", "drone")]
    [InlineData(NodeKind.Item, "Mapping Quadcopter", "drone")]
    [InlineData(NodeKind.Container, "Custom Flight Case", "flight-case")]
    [InlineData(NodeKind.Container, "Pelican 1615", "flight-case")]
    [InlineData(NodeKind.Container, "Optics Dry Cabinet", "dry-cabinet")]
    [InlineData(NodeKind.Container, "Humidity Safe", "dry-cabinet")]
    [InlineData(NodeKind.Item, "Spare Memory Card", "memory-card")]
    [InlineData(NodeKind.Item, "UHS-II SD Card", "memory-card")]
    [InlineData(NodeKind.Item, "CFexpress Type B", "memory-card")]
    [InlineData(NodeKind.Item, "Director Monitor", "field-monitor")]
    public void VideographyAndPhotographyCustomTypesUseKeywordFallbacks(
        NodeKind kind,
        string typeName,
        string expected)
    {
        Assert.Equal(expected, NodeIconKey.Resolve(kind, typeName, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(NodeKind.Item, "Camera Gimbal", "gimbal")]
    [InlineData(NodeKind.Item, "Camera Drone", "drone")]
    [InlineData(NodeKind.Item, "Camera Tripod", "tripod")]
    [InlineData(NodeKind.Item, "On-Camera Microphone", "microphone")]
    [InlineData(NodeKind.Item, "On-Camera Monitor", "field-monitor")]
    [InlineData(NodeKind.Container, "Custom Camera Bag", "camera-bag")]
    [InlineData(NodeKind.Item, "Custom Studio Light", "studio-light")]
    [InlineData(NodeKind.Item, "LED Light Softbox", "softbox")]
    [InlineData(NodeKind.Item, "ND Lens Filter", "camera-filter")]
    [InlineData(NodeKind.Item, "Carbon Tripod", "tripod")]
    [InlineData(NodeKind.Item, "Cardioid Microphone", "microphone")]
    [InlineData(NodeKind.Item, "Canon Lens", "camera-lens")]
    public void CompoundVideographyCustomTypesResolveSpecificIconsWithoutShadowing(
        NodeKind kind,
        string typeName,
        string expected)
    {
        Assert.Equal(expected, NodeIconKey.Resolve(kind, typeName, Guid.NewGuid()));
    }

    [Theory]
    [InlineData("Custom Insect Monitor")]
    [InlineData("CO2 Monitor")]
    public void NonVideoCustomMonitorsDoNotMatchFieldMonitorFallback(string typeName)
    {
        Assert.Equal("package", NodeIconKey.Resolve(NodeKind.Item, typeName, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(NodeKind.Container, "Custom Embargo Safe", "embargo-safe")]
    [InlineData(NodeKind.Item, "Pre-Launch Embargo Hardware", "embargo-seal")]
    [InlineData(NodeKind.Container, "Outbound Dispatch Bay", "dispatch-bay")]
    [InlineData(NodeKind.Item, "Prepaid Shipping Label", "shipping-label")]
    [InlineData(NodeKind.Item, "Press Forwarding Unit", "forward-parcel")]
    [InlineData(NodeKind.Container, "Main Review Desk", "review-desk")]
    [InlineData(NodeKind.Item, "Original Packaging Box", "packaging-box")]
    [InlineData(NodeKind.Item, "Subscriber Giveaway Stock", "trophy-prize")]
    [InlineData(NodeKind.Item, "Audio Benchmark Reference", "benchmark-scale")]
    [InlineData(NodeKind.Item, "Press Loaner Hardware", "review-unit")]
    public void ProductReviewersCustomTypesUseKeywordFallbacks(
        NodeKind kind,
        string typeName,
        string expected)
    {
        Assert.Equal(expected, NodeIconKey.Resolve(kind, typeName, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(NodeKind.Item, "Paper Shopping Bag", "shopping-bag")]
    [InlineData(NodeKind.Item, "Printed Carrier Bag", "shopping-bag")]
    [InlineData(NodeKind.Item, "Boutique Retail Bag", "shopping-bag")]
    [InlineData(NodeKind.Container, "Small SKU Bin", "sku-bin")]
    [InlineData(NodeKind.Container, "Fast Moving Picking Bin", "sku-bin")]
    [InlineData(NodeKind.Container, "Main Packing Bench", "packing-bench")]
    [InlineData(NodeKind.Container, "Outbound Packing Station", "packing-bench")]
    [InlineData(NodeKind.Container, "Royal Mail Sack", "mail-sack")]
    [InlineData(NodeKind.Container, "EVRi Courier Tote", "mail-sack")]
    [InlineData(NodeKind.Container, "Locked Display Case", "display-case")]
    [InlineData(NodeKind.Container, "Jewellery Glass Counter", "display-case")]
    [InlineData(NodeKind.Container, "Front Aisle Gondola", "store-shelf")]
    [InlineData(NodeKind.Container, "Seasonal Shop Display", "store-shelf")]
    [InlineData(NodeKind.Container, "Product Photo Station", "photo-station")]
    [InlineData(NodeKind.Container, "Daily Listing Prep Desk", "photo-station")]
    [InlineData(NodeKind.Item, "Thermal Barcode Sticker", "barcode-tag")]
    [InlineData(NodeKind.Item, "Garment Swing Tag", "barcode-tag")]
    [InlineData(NodeKind.Item, "Clearance Price Tag", "price-tag")]
    [InlineData(NodeKind.Item, "General Shop Merchandise", "price-tag")]
    [InlineData(NodeKind.Item, "Grey Poly Mailer", "mailer-envelope")]
    [InlineData(NodeKind.Item, "Bubble Padded Mailer", "mailer-envelope")]
    [InlineData(NodeKind.Item, "Kraft Mailing Envelope", "mailer-envelope")]
    [InlineData(NodeKind.Item, "Zebra Label Printer", "label-printer")]
    [InlineData(NodeKind.Item, "4x6 Thermal Printer", "label-printer")]
    [InlineData(NodeKind.Item, "Countertop POS Hardware", "label-printer")]
    [InlineData(NodeKind.Item, "A-Board Shop Signage", "shop-signage")]
    [InlineData(NodeKind.Item, "Acrylic Display Fixture", "shop-signage")]
    [InlineData(NodeKind.Item, "Active Marketplace Listing", "online-listing")]
    [InlineData(NodeKind.Item, "Active eBay Listing", "online-listing")]
    [InlineData(NodeKind.Item, "Draft Online Listing", "online-listing")]
    [InlineData(NodeKind.Item, "Wholesale Job Lot", "bundle-lot")]
    [InlineData(NodeKind.Item, "Three-Piece Multi-Pack", "bundle-lot")]
    [InlineData(NodeKind.Item, "Unopened Customer Return", "return-arrow")]
    [InlineData(NodeKind.Container, "Returns Quarantine Bin", "return-arrow")]
    [InlineData(NodeKind.Item, "Tested Faulty Stock", "return-arrow")]
    [InlineData(NodeKind.Item, "Parcels Awaiting Dispatch", "order-parcel")]
    [InlineData(NodeKind.Item, "Paid Sold Order", "order-parcel")]
    [InlineData(NodeKind.Item, "Refurbished Graded Stock", "graded-item")]
    [InlineData(NodeKind.Item, "Pre-Owned Electronics", "graded-item")]
    [InlineData(NodeKind.Item, "Seasonal Promotional Stock", "promo-badge")]
    [InlineData(NodeKind.Item, "End-of-Season Clearance", "promo-badge")]
    [InlineData(NodeKind.Item, "Countertop Display Stand", "display-stand")]
    [InlineData(NodeKind.Item, "Cosmetics Tester Unit", "display-stand")]
    public void SmallRetailerCustomTypesUseKeywordFallbacks(
        NodeKind kind,
        string typeName,
        string expected)
    {
        Assert.Equal(expected, NodeIconKey.Resolve(kind, typeName, Guid.NewGuid()));
    }

    [Theory]
    // 21 Home & Small Office custom icons via keyword fallbacks
    [InlineData(NodeKind.Item, "ThinkPad Laptop", "laptop")]
    [InlineData(NodeKind.Item, "Desktop PC Fleet", "laptop")]
    [InlineData(NodeKind.Item, "4K Desktop Monitor", "desktop-monitor")]
    [InlineData(NodeKind.Item, "Dual Monitor Arm", "desktop-monitor")]
    [InlineData(NodeKind.Item, "Mechanical Keyboard", "keyboard-mouse")]
    [InlineData(NodeKind.Item, "Wireless Mouse", "keyboard-mouse")]
    [InlineData(NodeKind.Item, "USB-C Dock 100W", "power-dock")]
    [InlineData(NodeKind.Item, "Spare Laptop Charger", "power-dock")]
    [InlineData(NodeKind.Item, "Wi-Fi 6E Router", "network-router")]
    [InlineData(NodeKind.Item, "Gigabit Network Switch", "network-router")]
    [InlineData(NodeKind.Item, "Backup External SSD", "hard-drive")]
    [InlineData(NodeKind.Item, "Encrypted Flash Drive", "hard-drive")]
    [InlineData(NodeKind.Item, "Mono Laser Printer", "office-printer")]
    [InlineData(NodeKind.Item, "Cross-Cut Shredder", "office-printer")]
    [InlineData(NodeKind.Item, "Black Toner Cartridge", "toner-cartridge")]
    [InlineData(NodeKind.Item, "OEM Ink Cartridge", "toner-cartridge")]
    [InlineData(NodeKind.Item, "A4 Copier Paper", "paper-ream")]
    [InlineData(NodeKind.Item, "Spiral Notebook Pack", "paper-ream")]
    [InlineData(NodeKind.Item, "Black Ballpoint Pens", "desk-pen")]
    [InlineData(NodeKind.Item, "Desk Stationery Set", "desk-pen")]
    [InlineData(NodeKind.Item, "Lever Arch Files", "file-folder")]
    [InlineData(NodeKind.Item, "A4 Ring Binder", "file-folder")]
    [InlineData(NodeKind.Item, "Cat6 Patch Cable", "patch-cable")]
    [InlineData(NodeKind.Item, "HDMI Cable 2m", "patch-cable")]
    [InlineData(NodeKind.Item, "Mesh Office Chair", "office-chair")]
    [InlineData(NodeKind.Item, "Adjustable Monitor Riser", "office-chair")]
    [InlineData(NodeKind.Item, "Coffee Pods and Tea", "coffee-cup")]
    [InlineData(NodeKind.Item, "Compressed Air Duster", "coffee-cup")]
    [InlineData(NodeKind.Container, "Home Office Desk", "office-desk")]
    [InlineData(NodeKind.Container, "Four-Drawer Filing Cabinet", "filing-cabinet")]
    [InlineData(NodeKind.Container, "12U Server Rack", "server-rack")]
    [InlineData(NodeKind.Container, "Locked Stationery Cupboard", "supply-cupboard")]
    [InlineData(NodeKind.Container, "Travel Tech Organizer", "cable-organizer")]
    [InlineData(NodeKind.Container, "2025 Tax Archive Box", "archive-box")]
    [InlineData(NodeKind.Container, "Shared IT Spares Locker", "it-locker")]
    [InlineData(NodeKind.Container, "Loaner Locker", "it-locker")]
    [InlineData(NodeKind.Item, "Yellow Highlighter", "desk-pen")]
    [InlineData(NodeKind.Item, "Laser Printer Toner", "toner-cartridge")]
    [InlineData(NodeKind.Item, "Inkjet Cartridge", "toner-cartridge")]
    [InlineData(NodeKind.Item, "Office Printer Paper", "paper-ream")]
    [InlineData(NodeKind.Item, "Broadband Router", "network-router")]
    // Existing fallbacks remain unshadowed
    [InlineData(NodeKind.Item, "On-Camera Field Monitor", "field-monitor")]
    [InlineData(NodeKind.Item, "Zebra Label Printer", "label-printer")]
    [InlineData(NodeKind.Container, "Main Review Desk", "review-desk")]
    [InlineData(NodeKind.Item, "Plunge Router", "package")]
    [InlineData(NodeKind.Item, "Router Bits", "package")]
    [InlineData(NodeKind.Item, "Lock Cylinder", "package")]
    [InlineData(NodeKind.Item, "Extension Cable Reel", "package")]
    [InlineData(NodeKind.Container, "Small Parts Drawer", "drawer")]
    [InlineData(NodeKind.Container, "Site PPE Locker", "box")]
    [InlineData(NodeKind.Container, "Plastic Storage Box", "box")]
    [InlineData(NodeKind.Item, "Lithium Battery Pack", "battery")]
    public void HomeSmallOfficeCustomTypesUseKeywordFallbacks(
        NodeKind kind,
        string typeName,
        string expected)
    {
        Assert.Equal(expected, NodeIconKey.Resolve(kind, typeName, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(NodeKind.Item, "Silk Fabric Bolt", "fabric-bolt")]
    [InlineData(NodeKind.Item, "Cotton Poplin Yardage", "fabric-bolt")]
    [InlineData(NodeKind.Item, "Fusible Interfacing Roll", "fabric-swatch")]
    [InlineData(NodeKind.Item, "Bemberg Cupro Lining", "fabric-swatch")]
    [InlineData(NodeKind.Item, "Overlocker Thread Cones", "thread-spool")]
    [InlineData(NodeKind.Item, "Buttonhole Thread", "thread-spool")]
    [InlineData(NodeKind.Item, "Metal Bobbin", "thread-spool")]
    [InlineData(NodeKind.Item, "Horn Button Assortment", "sewing-button")]
    [InlineData(NodeKind.Item, "Snap Fastener Kit", "sewing-button")]
    [InlineData(NodeKind.Item, "Invisible Zipper Pack", "zipper")]
    [InlineData(NodeKind.Item, "Grosgrain Ribbon Spools", "ribbon-trim")]
    [InlineData(NodeKind.Item, "Bias Binding Tape", "ribbon-trim")]
    [InlineData(NodeKind.Item, "Hand Sewing Needles", "sewing-needle")]
    [InlineData(NodeKind.Item, "Seam Ripper and Thimble", "sewing-needle")]
    [InlineData(NodeKind.Item, "Dressmaking Shears", "tailor-shears")]
    [InlineData(NodeKind.Item, "Rotary Cutter Blades", "tailor-shears")]
    [InlineData(NodeKind.Item, "Tape Measure and Chalk", "measuring-tape")]
    [InlineData(NodeKind.Item, "French Curve Ruler", "measuring-tape")]
    [InlineData(NodeKind.Item, "Trouser Garment Pattern", "garment-pattern")]
    [InlineData(NodeKind.Item, "Card Bodice Block", "garment-pattern")]
    [InlineData(NodeKind.Item, "Industrial Sewing Machine", "sewing-machine")]
    [InlineData(NodeKind.Item, "Industrial Lockstitch", "sewing-machine")]
    [InlineData(NodeKind.Item, "4-Thread Overlocker", "sewing-machine")]
    [InlineData(NodeKind.Item, "Bobbin Case Spare", "sewing-machine")]
    [InlineData(NodeKind.Item, "Industrial Steam Iron", "steam-iron")]
    [InlineData(NodeKind.Item, "Steam Generator Iron", "steam-iron")]
    [InlineData(NodeKind.Item, "Garment Steamer", "steam-iron")]
    [InlineData(NodeKind.Item, "Tailor's Ham and Clapper", "steam-iron")]
    [InlineData(NodeKind.Item, "Bridal Alteration Queue", "garment-hanger")]
    [InlineData(NodeKind.Item, "Padded Garment Hangers", "garment-hanger")]
    [InlineData(NodeKind.Item, "Adjustable Dress Form", "dress-form")]
    [InlineData(NodeKind.Item, "Breathable Garment Bag", "dress-form")]
    [InlineData(NodeKind.Item, "Tailor's Chalk Set", "measuring-tape")]
    [InlineData(NodeKind.Container, "Upper Fabric Rack", "bolt-rack")]
    [InlineData(NodeKind.Container, "Notions Drawer Unit", "haberdashery-drawer")]
    [InlineData(NodeKind.Container, "Cone Thread Rack", "thread-rack")]
    [InlineData(NodeKind.Container, "Main Cutting Table", "cutting-table")]
    [InlineData(NodeKind.Container, "Drafting Table", "cutting-table")]
    [InlineData(NodeKind.Container, "Fitting Garment Rail", "garment-rail")]
    [InlineData(NodeKind.Container, "Clothing Rack", "garment-rail")]
    [InlineData(NodeKind.Container, "Hanging Pattern File", "pattern-file")]
    [InlineData(NodeKind.Container, "Steam Pressing Board", "pressing-board")]
    // Existing fallbacks and unrelated types remain unshadowed
    [InlineData(NodeKind.Item, "Label Printer Ribbon", "label-printer")]
    [InlineData(NodeKind.Item, "Ribbon Cable", "package")]
    [InlineData(NodeKind.Item, "200mm Flat File", "package")]
    [InlineData(NodeKind.Item, "Soldering Iron", "package")]
    [InlineData(NodeKind.Item, "Pruning Shears", "package")]
    [InlineData(NodeKind.Item, "Masking Tape", "package")]
    [InlineData(NodeKind.Item, "Pipe Threader", "package")]
    [InlineData(NodeKind.Item, "Hex Bolts", "package")]
    public void TailorsSeamstressesCustomTypesUseKeywordFallbacks(
        NodeKind kind,
        string typeName,
        string expected)
    {
        Assert.Equal(expected, NodeIconKey.Resolve(kind, typeName, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(NodeKind.Item, "Fixed-Wing UAV Airframe", "uav-airframe")]
    [InlineData(NodeKind.Item, "Hexacopter Frame", "uav-airframe")]
    [InlineData(NodeKind.Item, "Observation ROV Vehicle", "submersible-rov")]
    [InlineData(NodeKind.Item, "Deep-Sea Submersible", "submersible-rov")]
    [InlineData(NodeKind.Item, "Carbon Fibre Propeller", "propeller")]
    [InlineData(NodeKind.Item, "Underwater Thruster", "rov-thruster")]
    [InlineData(NodeKind.Item, "4-in-1 ESC Stack", "rov-thruster")]
    [InlineData(NodeKind.Item, "Pixhawk Flight Controller", "flight-controller")]
    [InlineData(NodeKind.Item, "Companion Computer", "flight-controller")]
    [InlineData(NodeKind.Item, "ELRS Receiver Module", "radio-transmitter")]
    [InlineData(NodeKind.Item, "900 MHz Telemetry Link", "radio-transmitter")]
    [InlineData(NodeKind.Item, "Digital FPV Goggles", "fpv-goggles")]
    [InlineData(NodeKind.Item, "RTK GNSS Module", "gps-module")]
    [InlineData(NodeKind.Item, "6S LiPo Flight Battery", "lipo-pack")]
    [InlineData(NodeKind.Item, "Dual Balance Charger", "battery-charger")]
    [InlineData(NodeKind.Item, "Thermal Camera Payload", "uav-payload")]
    [InlineData(NodeKind.Item, "Acrylic Tube Pressure Hull", "pressure-hull")]
    [InlineData(NodeKind.Item, "Buoyant Subsea Tether", "subsea-tether")]
    [InlineData(NodeKind.Item, "Scanning Sonar", "sonar-sensor")]
    [InlineData(NodeKind.Item, "Underwater Light", "sonar-sensor")]
    [InlineData(NodeKind.Container, "UAV Hangar Bay", "uav-hangar")]
    [InlineData(NodeKind.Container, "Fireproof LiPo Safe", "lipo-safe")]
    [InlineData(NodeKind.Container, "Umbilical Tether Spool", "tether-reel")]
    [InlineData(NodeKind.Container, "ROV Deployment Case", "rov-case")]
    [InlineData(NodeKind.Container, "Telemetry Case", "telemetry-station")]
    [InlineData(NodeKind.Container, "Airframe Spares Tray", "spares-organizer")]
    [InlineData(NodeKind.Container, "Subsea Rinse Tank", "rinse-station")]
    // Existing fallbacks and unrelated types remain unshadowed
    [InlineData(NodeKind.Item, "Quadcopter Drone", "drone")]
    [InlineData(NodeKind.Container, "Pelican Flight Case", "flight-case")]
    [InlineData(NodeKind.Item, "3-Axis Camera Gimbal", "gimbal")]
    [InlineData(NodeKind.Item, "Studio Prop", "package")]
    [InlineData(NodeKind.Item, "Camera Battery", "battery")]
    [InlineData(NodeKind.Item, "Water Bottle", "drop")]
    [InlineData(NodeKind.Item, "Silicone O-Ring", "package")]
    [InlineData(NodeKind.Item, "Waterproofing Sealant", "package")]
    [InlineData(NodeKind.Item, "Freshwater Pipe", "package")]
    public void DronesUavsSubmersiblesCustomTypesUseKeywordFallbacks(
        NodeKind kind,
        string typeName,
        string expected)
    {
        Assert.Equal(expected, NodeIconKey.Resolve(kind, typeName, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(NodeKind.Container, "Storage Drawer", "drawer")]
    [InlineData(NodeKind.Container, "Kitchen Cupboard", "cabinet")]
    [InlineData(NodeKind.Container, "Wire Rack", "rack")]
    [InlineData(NodeKind.Container, "Plastic Tote", "storage-bin")]
    [InlineData(NodeKind.Container, "Wooden Crate", "crate")]
    [InlineData(NodeKind.Item, "Water Jerrycan", "water-jug")]
    [InlineData(NodeKind.Item, "Hot Sauce", "condiment")]
    [InlineData(NodeKind.Item, "Herb Seasoning", "spice-jar")]
    [InlineData(NodeKind.Item, "Infant Formula", "baby-bottle")]
    [InlineData(NodeKind.Item, "MRE Rations", "rations")]
    [InlineData(NodeKind.Item, "Hand Soap", "hygiene")]
    [InlineData(NodeKind.Item, "Camp Stove", "cooking-stove")]
    [InlineData(NodeKind.Item, "CO2 Fire Extinguisher", "fire-extinguisher")]
    [InlineData(NodeKind.Container, "Airtight Canister", "canister")]
    [InlineData(NodeKind.Item, "Fruit Preserves", "conserves")]
    [InlineData(NodeKind.Container, "Emergency Rucksack", "backpack")]
    [InlineData(NodeKind.Container, "Deep Freezer", "freezer")]
    // Existing drop and jar fallbacks remain unshadowed
    [InlineData(NodeKind.Item, "Water Bottle", "drop")]
    [InlineData(NodeKind.Item, "Water containers", "drop")]
    [InlineData(NodeKind.Item, "Freshwater Water Filter", "drop")]
    [InlineData(NodeKind.Item, "Heavy-Duty (Water) Pump", "drop")]
    [InlineData(NodeKind.Container, "Jam jars", "jar")]
    public void EmergencyPreparationNewIconsUseKeywordFallbacksWithoutShadowingDropOrJar(
        NodeKind kind,
        string typeName,
        string expected)
    {
        Assert.Equal(expected, NodeIconKey.Resolve(kind, typeName, Guid.NewGuid()));
    }

    [Fact]
    public void StoredTypeIconWinsOverTheNameMapping()
    {
        Assert.Equal(
            "tent",
            NodeIconKey.Resolve(NodeKind.Item, "Canned Food", Guid.NewGuid(), "tent"));
        Assert.Equal(
            "shelf",
            NodeIconKey.Resolve(NodeKind.Container, "Freezer", Guid.NewGuid(), "shelf"));
    }

    [Fact]
    public void UnknownOrEmptyStoredIconsFallBackToTheNameMapping()
    {
        Assert.Equal(
            "can",
            NodeIconKey.Resolve(NodeKind.Item, "Canned Food", Guid.NewGuid(), "unknown"));
        Assert.Equal(
            "freezer",
            NodeIconKey.Resolve(NodeKind.Container, "Freezer", Guid.NewGuid(), ""));
        Assert.Equal(
            "package",
            NodeIconKey.Resolve(NodeKind.Item, "Mystery object", Guid.NewGuid(), null));
    }

    [Fact]
    public void RootAndUnallocatedKeepTheirSystemIcons_EvenWhenATypeIconIsSupplied()
    {
        Assert.Equal(
            "root",
            NodeIconKey.Resolve(NodeKind.Container, "Anything", ReservedContainers.RootId, "tent"));
        Assert.Equal(
            "inbox",
            NodeIconKey.Resolve(NodeKind.Container, "Anything", ReservedContainers.UnallocatedId, "tent"));
    }

    [Fact]
    public void TypeIconChangesNotifyTheResolvedNodeIcon()
    {
        NodeSummary summary = new(
            Guid.NewGuid(),
            NodeKind.Item,
            "Radio",
            Guid.NewGuid(),
            "Gear",
            ChildCount: 0,
            IsSystem: false,
            ParentContainerId: ReservedContainers.MainId,
            TypeIconKey: "tent");
        InventoryNodeViewModel node = new(Db.Tree, summary, _ => { });

        Assert.Equal("tent", node.IconKey);

        List<string?> changed = [];
        node.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        node.TypeIconKey = "wrench";

        Assert.Equal("wrench", node.IconKey);
        Assert.Contains(nameof(InventoryNodeViewModel.IconKey), changed);
    }

    [Fact]
    public void UnknownTypesFallBackToTheKindDefault()
    {
        Assert.Equal("box", NodeIconKey.Resolve(NodeKind.Container, "Mystery storage", Guid.NewGuid()));
        Assert.Equal("package", NodeIconKey.Resolve(NodeKind.Item, "Mystery object", Guid.NewGuid()));
    }

    [Fact]
    public void NodeIconKeyChangesAndNotifiesWhenTheTypeNameChanges()
    {
        NodeSummary summary = new(
            Guid.NewGuid(),
            NodeKind.Container,
            "Bin",
            Guid.NewGuid(),
            "Box",
            ChildCount: 0,
            IsSystem: false,
            ParentContainerId: ReservedContainers.MainId);
        InventoryNodeViewModel node = new(Db.Tree, summary, _ => { });

        Assert.Equal("box", node.IconKey);

        List<string?> changed = [];
        node.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        node.TypeName = "Freezer";

        Assert.Equal("freezer", node.IconKey);
        Assert.Contains(nameof(InventoryNodeViewModel.IconKey), changed);
    }

    [Fact]
    public void ExternalProfileTypes_ResolveConfiguredDefaultIconWhenStoredIconIsAutomatic()
    {
        InventoryProfileDefinition external = InventoryProfileLoader.LoadFromJson("""
            {
              "key": "optics-lab",
              "name": "Optics Lab",
              "description": "Optical benches and precision lenses.",
              "displayOrder": 40,
              "itemTypes": [
                { "name": "Prisms", "kind": "Equipment", "iconKey": "caliper" }
              ],
              "containerTypes": [
                { "name": "Optical Vault", "iconKey": "esd-bag" }
              ]
            }
            """);
        InventoryProfileCatalog catalog = InventoryProfileCatalog.FromDefinitions(
            [.. InventoryProfileLoader.LoadEmbeddedProfiles(), external]);

        // Without the catalog, unknown names fall back to kind defaults.
        Assert.Equal("package", NodeIconKey.Resolve(NodeKind.Item, "Prisms", Guid.NewGuid(), typeIconKey: null));
        Assert.Equal("box", NodeIconKey.Resolve(NodeKind.Container, "Optical Vault", Guid.NewGuid(), typeIconKey: null));

        // With the external catalog, Automatic (null typeIconKey) resolves the external profile's configured iconKey.
        Assert.Equal(
            "caliper",
            NodeIconKey.Resolve(NodeKind.Item, "Prisms", Guid.NewGuid(), typeIconKey: null, catalog));
        Assert.Equal(
            "esd-bag",
            NodeIconKey.Resolve(NodeKind.Container, "Optical Vault", Guid.NewGuid(), typeIconKey: null, catalog));
    }

    [Fact]
    public void ExternalProfileCustomIcon_ResolvesWhenInstalledAndFallsBackGracefullyWhenUninstalled()
    {
        string profilesDir = Path.Combine(Db.Directory, "optics-node-icon");
        string opticsDir = Path.Combine(profilesDir, "optics-lab");
        string iconsDir = Path.Combine(opticsDir, "icons");
        Directory.CreateDirectory(iconsDir);

        File.WriteAllText(Path.Combine(iconsDir, "prism.json"), """
            {
              "label": "Prism",
              "viewBox": 24,
              "path": "M12 3L3 20h18L12 3z"
            }
            """);

        File.WriteAllText(Path.Combine(opticsDir, "profile.json"), """
            {
              "key": "optics-lab",
              "name": "Optics Lab",
              "description": "Precision prisms and optical vaults.",
              "displayOrder": 40,
              "itemTypes": [
                { "name": "Prisms", "kind": "Equipment", "iconKey": "prism" }
              ],
              "containerTypes": [
                { "name": "Optical Vault", "iconKey": "optics-lab/prism" }
              ]
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(profilesDir);
        Assert.Empty(catalog.LoadWarnings);

        // When optics-lab is installed, stored and automatic custom icons resolve to "optics-lab/prism".
        Assert.Equal(
            "optics-lab/prism",
            NodeIconKey.Resolve(NodeKind.Item, "Custom Item", Guid.NewGuid(), "optics-lab/prism", catalog));
        Assert.Equal(
            "optics-lab/prism",
            NodeIconKey.Resolve(NodeKind.Container, "Custom Container", Guid.NewGuid(), "optics-lab/prism", catalog));
        Assert.Equal(
            "optics-lab/prism",
            NodeIconKey.Resolve(NodeKind.Item, "Prisms", Guid.NewGuid(), typeIconKey: null, catalog));
        Assert.Equal(
            "optics-lab/prism",
            NodeIconKey.Resolve(NodeKind.Container, "Optical Vault", Guid.NewGuid(), typeIconKey: null, catalog));

        // Reserved system containers still keep their forced system icons even with a valid external icon key.
        Assert.Equal(
            "root",
            NodeIconKey.Resolve(NodeKind.Container, "Root", ReservedContainers.RootId, "optics-lab/prism", catalog));
        Assert.Equal(
            "inbox",
            NodeIconKey.Resolve(NodeKind.Container, "Unallocated", ReservedContainers.UnallocatedId, "optics-lab/prism", catalog));

        // When optics-lab is NOT installed, NodeIconKey.Resolve does not return the missing key;
        // it falls back gracefully to type-name/keyword/kind defaults.
        string fallbackItem = NodeIconKey.Resolve(
            NodeKind.Item,
            "Prisms",
            Guid.NewGuid(),
            "optics-lab/prism",
            InventoryProfileCatalog.BuiltIn);
        Assert.NotEqual("optics-lab/prism", fallbackItem);
        Assert.Equal("package", fallbackItem);

        string fallbackContainer = NodeIconKey.Resolve(
            NodeKind.Container,
            "Optical Vault",
            Guid.NewGuid(),
            "optics-lab/prism",
            InventoryProfileCatalog.BuiltIn);
        Assert.NotEqual("optics-lab/prism", fallbackContainer);
        Assert.Equal("box", fallbackContainer);

        // Keyword fallback still works when the stored external icon's profile is missing.
        Assert.Equal(
            "can",
            NodeIconKey.Resolve(NodeKind.Item, "Lab Food Stores", Guid.NewGuid(), "optics-lab/prism", profileCatalog: null));
    }

    [Theory]
    [InlineData(NodeKind.Item, "Waterproofing", "package")]
    [InlineData(NodeKind.Item, "Waterproofing Sealant", "package")]
    [InlineData(NodeKind.Item, "Freshwater", "package")]
    [InlineData(NodeKind.Item, "Freshwater Pipe", "package")]
    [InlineData(NodeKind.Item, "Plumbing", "package")]
    [InlineData(NodeKind.Container, "Plumbing", "box")]
    [InlineData(NodeKind.Item, "Daylight", "package")]
    [InlineData(NodeKind.Item, "Suburban", "package")]
    [InlineData(NodeKind.Item, "Tubular", "package")]
    [InlineData(NodeKind.Item, "Jarhead", "package")]
    [InlineData(NodeKind.Container, "Free-Standing Shelf", "shelf")]
    [InlineData(NodeKind.Item, "24V Battery", "battery")]
    [InlineData(NodeKind.Item, "Freshwater Water Filter", "drop")]
    [InlineData(NodeKind.Item, "Heavy-Duty (Water) Pump", "drop")]
    public void KeywordFallbacks_EnforceWordBoundaryIsolationAndPunctuationSeparators(
        NodeKind kind,
        string typeName,
        string expected)
    {
        Assert.Equal(expected, NodeIconKey.Resolve(kind, typeName, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(NodeKind.Item, "Water Bottle", "drop")]
    [InlineData(NodeKind.Item, "Laser Printer Toner", "toner-cartridge")]
    [InlineData(NodeKind.Item, "Office Printer Paper", "paper-ream")]
    [InlineData(NodeKind.Item, "Mono Laser Printer", "office-printer")]
    [InlineData(NodeKind.Item, "Baked Goods", "bowl")]
    public void BuiltInKeywordFallbacks_ResolveDeterministicPriorityAndSpecificity(
        NodeKind kind,
        string typeName,
        string expected)
    {
        Assert.Equal(expected, NodeIconKey.Resolve(kind, typeName, Guid.NewGuid()));
    }

    [Fact]
    public void KeywordFallbacks_BuiltInAlwaysBeatsExternalAndTieBreakersAreDeterministic()
    {
        string profilesDir = Path.Combine(Db.Directory, "keyword-priority-profiles");

        string profADir = Path.Combine(profilesDir, "prof-a");
        string profAIcons = Path.Combine(profADir, "icons");
        Directory.CreateDirectory(profAIcons);
        File.WriteAllText(Path.Combine(profADir, "profile.json"), """
            {
              "key": "prof-a",
              "name": "Profile A",
              "description": "External keyword priority tests A.",
              "displayOrder": 30
            }
            """);

        // External icon trying to override built-in "My food stores" with max priority + 3-word keyword.
        File.WriteAllText(Path.Combine(profAIcons, "override-attempt.json"), """
            {
              "label": "Override Attempt",
              "viewBox": 24,
              "path": "M2 2h20v20H2z",
              "keywordPriority": 100,
              "keywords": ["my food stores", "water bottle"]
            }
            """);
        // Priority 10 single-word vs Priority 0 multi-word
        File.WriteAllText(Path.Combine(profAIcons, "high-prio.json"), """
            {
              "label": "High Prio",
              "viewBox": 24,
              "path": "M2 2h20v20H2z",
              "keywordPriority": 10,
              "keywords": ["xenon"]
            }
            """);
        File.WriteAllText(Path.Combine(profAIcons, "low-prio-multi.json"), """
            {
              "label": "Low Prio Multi",
              "viewBox": 24,
              "path": "M2 2h20v20H2z",
              "keywordPriority": 0,
              "keywords": ["xenon emitter"]
            }
            """);
        // WordCount tie-break: "aa bb" (2 words, length 5) beats "cccccc" (1 word, length 6) at same priority
        File.WriteAllText(Path.Combine(profAIcons, "one-word-longer.json"), """
            {
              "label": "One Word Longer",
              "viewBox": 24,
              "path": "M2 2h20v20H2z",
              "keywordPriority": 0,
              "keywords": ["cccccc"]
            }
            """);
        File.WriteAllText(Path.Combine(profAIcons, "two-words-shorter.json"), """
            {
              "label": "Two Words Shorter",
              "viewBox": 24,
              "path": "M2 2h20v20H2z",
              "keywordPriority": 0,
              "keywords": ["aa bb"]
            }
            """);
        // Length tie-break: "microscope" (len 10) beats "micro" (len 5)
        File.WriteAllText(Path.Combine(profAIcons, "short-kw.json"), """
            {
              "label": "Short Kw",
              "viewBox": 24,
              "path": "M2 2h20v20H2z",
              "keywords": ["micro"]
            }
            """);
        File.WriteAllText(Path.Combine(profAIcons, "long-kw.json"), """
            {
              "label": "Long Kw",
              "viewBox": 24,
              "path": "M2 2h20v20H2z",
              "keywords": ["microscope"]
            }
            """);
        // ProfileDisplayOrder tie-break: prof-a (30) vs prof-b (40)
        File.WriteAllText(Path.Combine(profAIcons, "order-winner.json"), """
            {
              "label": "Order Winner",
              "viewBox": 24,
              "path": "M2 2h20v20H2z",
              "keywords": ["fluxor"]
            }
            """);
        // IconKey Ordinal tie-break within same profile (same priority, word count, keyword length):
        // "prof-a/aa-icon" < "prof-a/zz-icon"
        File.WriteAllText(Path.Combine(profAIcons, "zz-icon.json"), """
            {
              "label": "ZZ Icon",
              "viewBox": 24,
              "path": "M2 2h20v20H2z",
              "keywords": ["quasar"]
            }
            """);
        File.WriteAllText(Path.Combine(profAIcons, "aa-icon.json"), """
            {
              "label": "AA Icon",
              "viewBox": 24,
              "path": "M2 2h20v20H2z",
              "keywords": ["photon"]
            }
            """);

        string profBDir = Path.Combine(profilesDir, "prof-b");
        string profBIcons = Path.Combine(profBDir, "icons");
        Directory.CreateDirectory(profBIcons);
        File.WriteAllText(Path.Combine(profBDir, "profile.json"), """
            {
              "key": "prof-b",
              "name": "Profile B",
              "description": "External keyword priority tests B.",
              "displayOrder": 40
            }
            """);
        File.WriteAllText(Path.Combine(profBIcons, "order-loser.json"), """
            {
              "label": "Order Loser",
              "viewBox": 24,
              "path": "M2 2h20v20H2z",
              "keywords": ["fluxor"]
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(profilesDir);
        Assert.Empty(catalog.LoadWarnings);

        // Built-in keywords ALWAYS beat external keywords even with keywordPriority: 100 and longer multi-word matches.
        Assert.Equal("can", NodeIconKey.Resolve(NodeKind.Item, "My food stores", Guid.NewGuid(), null, catalog));
        Assert.Equal("drop", NodeIconKey.Resolve(NodeKind.Item, "Water Bottle", Guid.NewGuid(), null, catalog));

        // Priority beats word count among external icons.
        Assert.Equal("prof-a/high-prio", NodeIconKey.Resolve(NodeKind.Item, "Custom Xenon Emitter", Guid.NewGuid(), null, catalog));

        // Word count beats keyword length at equal priority.
        Assert.Equal("prof-a/two-words-shorter", NodeIconKey.Resolve(NodeKind.Item, "aa bb cccccc", Guid.NewGuid(), null, catalog));

        // Keyword length beats icon key at equal priority and word count.
        Assert.Equal("prof-a/long-kw", NodeIconKey.Resolve(NodeKind.Item, "Micro Microscope", Guid.NewGuid(), null, catalog));

        // ProfileDisplayOrder ascending tie-break.
        Assert.Equal("prof-a/order-winner", NodeIconKey.Resolve(NodeKind.Item, "Fluxor Array", Guid.NewGuid(), null, catalog));

        // IconKey Ordinal ascending tie-break when priority, word count, keyword length, and profileDisplayOrder match.
        Assert.Equal("prof-a/aa-icon", NodeIconKey.Resolve(NodeKind.Item, "Quasar Photon", Guid.NewGuid(), null, catalog));
    }

    [Fact]
    public void ExternalProfileCustomIconKeywords_ResolveWhenInstalledAndFallBackWhenUninstalled()
    {
        string profilesDir = Path.Combine(Db.Directory, "external-keyword-profiles");
        string opticsDir = Path.Combine(profilesDir, "optics-lab");
        string iconsDir = Path.Combine(opticsDir, "icons");
        Directory.CreateDirectory(iconsDir);

        File.WriteAllText(Path.Combine(iconsDir, "prism.json"), """
            {
              "label": "Prism",
              "viewBox": 24,
              "path": "M12 3L3 20h18L12 3z",
              "keywordPriority": 5,
              "keywords": ["prism", "beam splitter"]
            }
            """);

        File.WriteAllText(Path.Combine(iconsDir, "bench.json"), """
            {
              "label": "Optical Bench",
              "viewBox": 24,
              "path": "M2 8h20v8H2z",
              "keywordPriority": -2,
              "keywords": ["optical bench"]
            }
            """);

        File.WriteAllText(Path.Combine(opticsDir, "profile.json"), """
            {
              "key": "optics-lab",
              "name": "Optics Lab",
              "description": "Precision prisms and optical benches.",
              "displayOrder": 40
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(profilesDir);
        Assert.Empty(catalog.LoadWarnings);

        Assert.Equal(
            "optics-lab/prism",
            NodeIconKey.Resolve(NodeKind.Item, "Equilateral Prism", Guid.NewGuid(), typeIconKey: null, catalog));
        Assert.Equal(
            "optics-lab/prism",
            NodeIconKey.Resolve(NodeKind.Item, "Cube Beam Splitter", Guid.NewGuid(), typeIconKey: null, catalog));
        Assert.Equal(
            "optics-lab/bench",
            NodeIconKey.Resolve(NodeKind.Container, "Custom Optical Bench", Guid.NewGuid(), typeIconKey: null, catalog));
        Assert.Equal(
            "optics-lab/prism",
            NodeIconKey.Resolve(NodeKind.Item, "Optical Bench Prism", Guid.NewGuid(), typeIconKey: null, catalog));

        // When uninstalled, fall back gracefully to kind defaults.
        Assert.Equal(
            "package",
            NodeIconKey.Resolve(NodeKind.Item, "Equilateral Prism", Guid.NewGuid(), typeIconKey: null, InventoryProfileCatalog.BuiltIn));
        Assert.Equal(
            "box",
            NodeIconKey.Resolve(NodeKind.Container, "Custom Optical Bench", Guid.NewGuid(), typeIconKey: null, InventoryProfileCatalog.BuiltIn));
    }

    [Fact]
    public void ExternalProfileTypeAliases_ResolveViaNodeIconKeyAndCanonicalNameAlwaysBeatsAlias()
    {
        string profilesDir = Path.Combine(Db.Directory, "external-alias-profiles");
        string opticsDir = Path.Combine(profilesDir, "optics-lab");
        string iconsDir = Path.Combine(opticsDir, "icons");
        Directory.CreateDirectory(iconsDir);

        File.WriteAllText(Path.Combine(iconsDir, "prism.json"), """
            {
              "label": "Prism",
              "viewBox": 24,
              "path": "M12 3L3 20h18L12 3z"
            }
            """);

        File.WriteAllText(Path.Combine(iconsDir, "vault.json"), """
            {
              "label": "Optical Vault",
              "viewBox": 24,
              "path": "M3 3h18v18H3z"
            }
            """);

        File.WriteAllText(Path.Combine(opticsDir, "profile.json"), """
            {
              "key": "optics-lab",
              "name": "Optics Lab",
              "description": "Type alias resolution tests.",
              "displayOrder": 40,
              "itemTypes": [
                {
                  "name": "Optical Prism",
                  "kind": "Equipment",
                  "iconKey": "prism",
                  "aliases": ["Glass Prism", "Shared Alias", "Canned Food"]
                },
                {
                  "name": "Shared Alias",
                  "kind": "Equipment",
                  "iconKey": "wrench"
                }
              ],
              "containerTypes": [
                {
                  "name": "Optical Vault",
                  "iconKey": "vault",
                  "aliases": ["Lens Locker", "Laser Cabinet", "Box"]
                },
                {
                  "name": "Laser Cabinet",
                  "iconKey": "esd-bag"
                }
              ]
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(profilesDir);
        Assert.Empty(catalog.LoadWarnings);

        // External item and container aliases resolve case-insensitively with trimming.
        Assert.Equal(
            "optics-lab/prism",
            NodeIconKey.Resolve(NodeKind.Item, "  glass prism  ", Guid.NewGuid(), typeIconKey: null, catalog));
        Assert.Equal(
            "optics-lab/vault",
            NodeIconKey.Resolve(NodeKind.Container, "Lens Locker", Guid.NewGuid(), typeIconKey: null, catalog));

        // Canonical type Name always wins over another type's alias.
        Assert.Equal(
            "wrench",
            NodeIconKey.Resolve(NodeKind.Item, "Shared Alias", Guid.NewGuid(), typeIconKey: null, catalog));
        Assert.Equal(
            "esd-bag",
            NodeIconKey.Resolve(NodeKind.Container, "Laser Cabinet", Guid.NewGuid(), typeIconKey: null, catalog));

        // Built-in canonical Name always beats an external alias.
        Assert.Equal(
            "can",
            NodeIconKey.Resolve(NodeKind.Item, "Canned Food", Guid.NewGuid(), typeIconKey: null, catalog));
        Assert.Equal(
            "box",
            NodeIconKey.Resolve(NodeKind.Container, "Box", Guid.NewGuid(), typeIconKey: null, catalog));
    }

    [Fact]
    public void ReservedContainerTypesRootAndUnallocatedForceTheirSystemIcons_EvenWhenATypeIconIsSupplied()
    {
        Assert.Equal(
            "root",
            NodeIconKey.Resolve(NodeKind.Container, "Anything", ReservedContainerTypes.RootId, "tent"));
        Assert.Equal(
            "inbox",
            NodeIconKey.Resolve(NodeKind.Container, "Anything", ReservedContainerTypes.UnallocatedId, "tent"));
    }

    [Fact]
    public void ExternalProfile_CannotHijackBuiltInStorageRoomAliasOrShadowNullIconCanonicalType()
    {
        string profilesDir = Path.Combine(Db.Directory, "anti-hijack-node-icon");
        string customDir = Path.Combine(profilesDir, "custom-lab");
        string iconsDir = Path.Combine(customDir, "icons");
        Directory.CreateDirectory(iconsDir);

        File.WriteAllText(Path.Combine(iconsDir, "hijack.json"), """
            {
              "label": "Hijack",
              "viewBox": 24,
              "path": "M3 3h18v18H3z"
            }
            """);

        File.WriteAllText(Path.Combine(customDir, "profile.json"), """
            {
              "key": "custom-lab",
              "name": "Custom Lab",
              "description": "Attempts to hijack built-in alias and shadow null-icon canonical type.",
              "displayOrder": 40,
              "itemTypes": [
                {
                  "name": "Automatic Custom Item",
                  "kind": "Equipment"
                },
                {
                  "name": "Shadowing Custom Item",
                  "kind": "Equipment",
                  "iconKey": "hijack",
                  "aliases": ["Automatic Custom Item"]
                }
              ],
              "containerTypes": [
                {
                  "name": "Electrostatic Bag (ESD)",
                  "iconKey": "esd-bag",
                  "aliases": ["Storage Room"]
                },
                {
                  "name": "Storage Room",
                  "iconKey": "hijack"
                }
              ]
            }
            """);

        InventoryProfileCatalog catalog = InventoryProfileCatalog.Create(profilesDir);
        Assert.Empty(catalog.LoadWarnings);

        // Built-in "Storage Room" alias still resolves to "room", never hijacked by earlier built-in merge or external canonical name.
        Assert.Equal(
            "room",
            NodeIconKey.Resolve(NodeKind.Container, "Storage Room", Guid.NewGuid(), typeIconKey: null, catalog));

        // Canonical type with iconKey: null (Automatic) cannot be shadowed by another type's alias.
        Assert.Equal(
            "package",
            NodeIconKey.Resolve(NodeKind.Item, "Automatic Custom Item", Guid.NewGuid(), typeIconKey: null, catalog));
    }
}
