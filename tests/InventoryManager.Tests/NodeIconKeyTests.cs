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
            ["Bin or Tote"] = "box",
            ["Basket"] = "basket",
            ["Crate"] = "box",
            ["Drawer"] = "shelf",
            ["Cabinet or Cupboard"] = "shelf",
            ["Rack"] = "shelf",
            ["Jar"] = "jar",
            ["Canister or Tub"] = "jar",
            ["Fridge"] = "fridge",
            ["Freezer"] = "snowflake",
            ["Backpack or Go-Bag"] = "bag",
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
        };

        Assert.Equal(122, BuiltInTypes.ContainerTypes.Count);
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
            ["Conserves"] = "jar",
            ["Perishable"] = "leaf",
            ["Dry Goods"] = "sack",
            ["Frozen Food"] = "snowflake",
            ["Beverages and Water"] = "bottle",
            ["Snacks"] = "cookie",
            ["Baking Supplies"] = "bowl",
            ["Condiments, Sauces, and Oils"] = "bottle",
            ["Spices and Seasoning"] = "bottle",
            ["Emergency Rations"] = "box",
            ["Baby Food and Formula"] = "bottle",
            ["Pet Food"] = "paw",

            // Emergency Preparation - Equipment
            ["Water Storage and Filtration"] = "drop",
            ["Cooking Equipment and Fuel"] = "flame",
            ["Lighting"] = "bulb",
            ["Power, Batteries, and Solar"] = "battery",
            ["First Aid and Medical"] = "first-aid",
            ["Tools and Repair"] = "wrench",
            ["Communication and Signalling"] = "signal",
            ["Heating and Warmth"] = "flame",
            ["Sanitation and Hygiene"] = "drop",
            ["Shelter and Bedding"] = "tent",
            ["Fire Safety"] = "flame",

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

            // Reserved content kinds
            ["Note"] = "inbox",
            ["List"] = "basket",
            ["Attachment"] = "package",
        };

        Assert.Equal(217, BuiltInTypes.ItemTypes.Count);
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
    [InlineData("Backpack", "bag")]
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
            "snowflake",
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

        Assert.Equal("snowflake", node.IconKey);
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
}
