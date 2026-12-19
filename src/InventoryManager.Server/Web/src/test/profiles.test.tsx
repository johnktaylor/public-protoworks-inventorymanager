import { screen, waitFor, within } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { describe, expect, it } from "vitest";
import {
  ALL_PROFILES_VALUE,
  matchesProfileFilter,
  resolveInitialProfileKey,
} from "../features/types/profileFilter";
import {
  containerType,
  defaultProfiles,
  ids,
  itemType,
  nodeDetails,
  nodeSummary,
  profile,
  profiledTypeCatalog,
} from "./mocks/fixtures";
import { problem } from "./mocks/http";
import { openHeaderControls, renderSignedIn, waitForEnabled } from "./helpers/renderApp";

describe("profile filter helpers", () => {
  it("matches all profiles, content kinds, custom types, and explicit profile keys", () => {
    const emergencyFood = itemType({
      id: ids.foodType,
      name: "Canned Food",
      kind: "Food",
      profileKeys: ["emergency-preparation"],
    });
    const note = itemType({
      id: ids.noteType,
      name: "Note",
      kind: "Note",
      profileKeys: [],
    });
    const custom = itemType({
      id: ids.customItemType,
      name: "Custom Tool",
      kind: "Equipment",
      isBuiltIn: false,
      profileKeys: [],
    });
    const sharedBox = containerType({
      id: ids.boxType,
      name: "Box",
      profileKeys: ["emergency-preparation", "electronics-workshop"],
    });

    expect(matchesProfileFilter(emergencyFood, ALL_PROFILES_VALUE)).toBe(true);
    expect(matchesProfileFilter(emergencyFood, "emergency-preparation")).toBe(true);
    expect(matchesProfileFilter(emergencyFood, "electronics-workshop")).toBe(false);
    expect(matchesProfileFilter(note, "electronics-workshop")).toBe(true);
    expect(matchesProfileFilter(custom, "electronics-workshop")).toBe(true);
    expect(matchesProfileFilter(sharedBox, "electronics-workshop")).toBe(true);
    expect(matchesProfileFilter(sharedBox, "plumbers-storeroom")).toBe(false);
  });

  it("resolves the initial profile to the database default or the existing type's profile", () => {
    const profiles = defaultProfiles();
    const resistors = itemType({
      id: ids.resistorsType,
      name: "Resistors",
      kind: "Equipment",
      profileKeys: ["electronics-workshop"],
    });
    const custom = itemType({
      id: ids.customItemType,
      name: "Custom Tool",
      kind: "Equipment",
      isBuiltIn: false,
      profileKeys: [],
    });

    expect(resolveInitialProfileKey([], "emergency-preparation", null)).toBe(ALL_PROFILES_VALUE);
    expect(resolveInitialProfileKey(profiles, "electronics-workshop", null)).toBe(
      "electronics-workshop",
    );
    expect(resolveInitialProfileKey(profiles, "emergency-preparation", resistors)).toBe(
      "electronics-workshop",
    );
    expect(resolveInitialProfileKey(profiles, "emergency-preparation", custom)).toBe(
      "emergency-preparation",
    );
  });
});

describe("workspace database profile selector", () => {
  it("shows the database default profile, saves changes via PUT, and applies them to new forms", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      types: profiledTypeCatalog({ defaultProfileKey: "emergency-preparation" }),
      handlers: [
        http.put("/api/database/profile", async ({ request }) => {
          const body = (await request.json()) as { profileKey: string };
          sent.push(body);
          return HttpResponse.json({ defaultProfileKey: body.profileKey });
        }),
      ],
    });

    await openHeaderControls(user);
    const profileSelect = await screen.findByRole("combobox", { name: "Profile" });
    expect(profileSelect).toHaveValue("emergency-preparation");

    await user.selectOptions(profileSelect, "electronics-workshop");

    expect(
      await screen.findByText('Database profile set to "Electronics Workshop Storeroom".'),
    ).toBeInTheDocument();
    expect(sent).toEqual([{ profileKey: "electronics-workshop" }]);
    expect(profileSelect).toHaveValue("electronics-workshop");

    // Newly opened item dialog defaults to the updated database profile.
    await user.click(await waitForEnabled("New item"));
    const dialog = screen.getByRole("dialog", { name: "New item" });
    expect(within(dialog).getByRole("combobox", { name: "Profile" })).toHaveValue(
      "electronics-workshop",
    );
    expect(within(dialog).getByRole("option", { name: "Resistors" })).toBeInTheDocument();
    expect(within(dialog).queryByRole("option", { name: "Canned Food" })).not.toBeInTheDocument();
  });

  it("displays an error notice when updating the database profile fails", async () => {
    const user = await renderSignedIn({
      types: profiledTypeCatalog({ defaultProfileKey: "emergency-preparation" }),
      handlers: [
        http.put("/api/database/profile", () =>
          problem(400, "Unknown inventory profile 'electronics-workshop'."),
        ),
      ],
    });

    await openHeaderControls(user);
    const profileSelect = await screen.findByRole("combobox", { name: "Profile" });
    await user.selectOptions(profileSelect, "electronics-workshop");

    expect(
      await screen.findByText("Unknown inventory profile 'electronics-workshop'."),
    ).toBeInTheDocument();
    expect(profileSelect).toHaveValue("emergency-preparation");
  });

  it("renders a disabled unavailable option for a removed profile and allows switching away", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      types: profiledTypeCatalog({ defaultProfileKey: "removed-lab" }),
      handlers: [
        http.put("/api/database/profile", async ({ request }) => {
          const body = (await request.json()) as { profileKey: string };
          sent.push(body);
          return HttpResponse.json({ defaultProfileKey: body.profileKey });
        }),
      ],
    });

    await openHeaderControls(user);
    const profileSelect = await screen.findByRole("combobox", { name: "Profile" });
    expect(profileSelect).toHaveValue("removed-lab");
    const unavailableOption = within(profileSelect).getByRole("option", {
      name: "removed-lab (unavailable)",
    });
    expect(unavailableOption).toBeDisabled();

    await user.selectOptions(profileSelect, "emergency-preparation");

    expect(
      await screen.findByText('Database profile set to "Emergency Preparation".'),
    ).toBeInTheDocument();
    expect(sent).toEqual([{ profileKey: "emergency-preparation" }]);
    expect(profileSelect).toHaveValue("emergency-preparation");
    expect(
      within(profileSelect).queryByRole("option", { name: "removed-lab (unavailable)" }),
    ).not.toBeInTheDocument();
  });
});

describe("item and container form profile filtering", () => {
  it("defaults ItemForm to the database profile and supports pick-and-mix across profiles and All profiles", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      types: profiledTypeCatalog({ defaultProfileKey: "emergency-preparation" }),
      handlers: [
        http.post("/api/items", async ({ request }) => {
          sent.push(await request.json());
          return HttpResponse.json({ id: ids.beans }, { status: 201 });
        }),
      ],
    });

    await user.click(await waitForEnabled("New item"));
    const dialog = screen.getByRole("dialog", { name: "New item" });
    const profileFilter = within(dialog).getByRole("combobox", { name: "Profile" });

    expect(profileFilter).toHaveValue("emergency-preparation");
    expect(within(dialog).getByRole("option", { name: "Canned Food" })).toBeInTheDocument();
    expect(within(dialog).getByRole("option", { name: "Custom Tool" })).toBeInTheDocument();
    expect(within(dialog).queryByRole("option", { name: "Resistors" })).not.toBeInTheDocument();

    // Switch to Electronics Workshop to pick-and-mix Resistors into an Emergency Preparation DB.
    await user.selectOptions(profileFilter, "electronics-workshop");
    expect(within(dialog).getByRole("option", { name: "Resistors" })).toBeInTheDocument();
    expect(within(dialog).getByRole("option", { name: "Custom Tool" })).toBeInTheDocument();
    expect(within(dialog).queryByRole("option", { name: "Canned Food" })).not.toBeInTheDocument();

    // Switch to All profiles to see both profiles at once.
    await user.selectOptions(profileFilter, ALL_PROFILES_VALUE);
    expect(within(dialog).getByRole("option", { name: "Canned Food" })).toBeInTheDocument();
    expect(within(dialog).getByRole("option", { name: "Resistors" })).toBeInTheDocument();

    await user.selectOptions(
      within(dialog).getByRole("combobox", { name: "Item type" }),
      ids.resistorsType,
    );
    await user.type(within(dialog).getByRole("textbox", { name: "Name" }), "10k 0805");
    await user.click(within(dialog).getByRole("button", { name: "Create item" }));

    expect(await screen.findByText('Item "10k 0805" created.')).toBeInTheDocument();
    expect(sent).toEqual([
      {
        name: "10k 0805",
        itemTypeId: ids.resistorsType,
        containerId: ids.home,
        quantity: 1,
        expiryDate: null,
        maintenanceDate: null,
        fieldValues: [],
      },
    ]);
  });

  it("defaults ContainerFormDialog to the database profile and supports pick-and-mix", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      types: profiledTypeCatalog({ defaultProfileKey: "emergency-preparation" }),
      handlers: [
        http.post("/api/containers", async ({ request }) => {
          sent.push(await request.json());
          return HttpResponse.json({ id: ids.garage }, { status: 201 });
        }),
      ],
    });

    await user.click(await waitForEnabled("New container"));
    const dialog = screen.getByRole("dialog", { name: "New container" });
    const profileFilter = within(dialog).getByRole("combobox", { name: "Profile" });

    expect(profileFilter).toHaveValue("emergency-preparation");
    expect(within(dialog).getByRole("option", { name: "Box" })).toBeInTheDocument();
    expect(within(dialog).getByRole("option", { name: "Custom Locker" })).toBeInTheDocument();
    expect(
      within(dialog).queryByRole("option", { name: "Electrostatic Bag (ESD)" }),
    ).not.toBeInTheDocument();

    await user.selectOptions(profileFilter, "electronics-workshop");
    expect(
      within(dialog).getByRole("option", { name: "Electrostatic Bag (ESD)" }),
    ).toBeInTheDocument();
    expect(within(dialog).getByRole("option", { name: "Box" })).toBeInTheDocument();
    expect(within(dialog).getByRole("option", { name: "Custom Locker" })).toBeInTheDocument();
    expect(within(dialog).queryByRole("option", { name: "Shelf" })).not.toBeInTheDocument();

    await user.selectOptions(
      within(dialog).getByRole("combobox", { name: "Container type" }),
      ids.esdBagType,
    );
    await user.type(within(dialog).getByRole("textbox", { name: "Name" }), "IC Bag");
    await user.click(within(dialog).getByRole("button", { name: "Create container" }));

    expect(await screen.findByText('Container "IC Bag" created.')).toBeInTheDocument();
    expect(sent).toEqual([
      {
        name: "IC Bag",
        containerTypeId: ids.esdBagType,
        parentContainerId: ids.home,
        fieldValues: [],
        virtualGroupingMode: "Inherit",
        itemSortField: "Inherit",
        itemSortDirection: "Inherit",
      },
    ]);
  });

  it("selects the item's own profile when editing an item from a non-default profile", async () => {
    const resistorItem = nodeSummary({
      id: ids.torch,
      kind: "Item",
      name: "4.7k Resistor",
      typeId: ids.resistorsType,
      typeName: "Resistors",
      parentContainerId: ids.home,
      itemKind: "Equipment",
      quantity: 50,
    });
    const resistorDetails = nodeDetails({
      ...resistorItem,
      fieldValues: [],
    });

    const user = await renderSignedIn({
      types: profiledTypeCatalog({ defaultProfileKey: "emergency-preparation" }),
      children: { [ids.home]: [resistorItem] },
      handlers: [http.get("/api/nodes/:nodeId", () => HttpResponse.json(resistorDetails))],
    });

    await user.click(await waitForEnabled("Edit 4.7k Resistor"));
    const dialog = screen.getByRole("dialog", { name: "Edit item" });
    await within(dialog).findByRole("textbox", { name: "Name" });

    await waitFor(() => {
      expect(within(dialog).getByRole("combobox", { name: "Profile" })).toHaveValue(
        "electronics-workshop",
      );
    });
    expect(within(dialog).getByRole("combobox", { name: "Item type" })).toHaveValue(
      ids.resistorsType,
    );
  });

  it("shows empty-filter hints and never falls back to or submits a hidden type", async () => {
    const itemPosts: unknown[] = [];
    const containerPosts: unknown[] = [];
    const user = await renderSignedIn({
      types: {
        profiles: [
          ...defaultProfiles(),
          profile({ key: "empty-profile", name: "Empty Profile", displayOrder: 2 }),
        ],
        defaultProfileKey: "empty-profile",
        itemTypes: [
          itemType({
            id: ids.foodType,
            name: "Canned Food",
            kind: "Food",
            profileKeys: ["emergency-preparation"],
          }),
        ],
        containerTypes: [
          containerType({
            id: ids.boxType,
            name: "Box",
            profileKeys: ["emergency-preparation"],
          }),
        ],
      },
      handlers: [
        http.post("/api/items", async ({ request }) => {
          itemPosts.push(await request.json());
          return HttpResponse.json({ id: ids.beans }, { status: 201 });
        }),
        http.post("/api/containers", async ({ request }) => {
          containerPosts.push(await request.json());
          return HttpResponse.json({ id: ids.garage }, { status: 201 });
        }),
      ],
    });

    // Item form with zero matching item types for empty-profile
    await user.click(await waitForEnabled("New item"));
    const itemDialog = screen.getByRole("dialog", { name: "New item" });
    expect(
      within(itemDialog).getByText("No item types match this profile. Choose another profile."),
    ).toBeInTheDocument();
    const itemTypeSelect = within(itemDialog).getByRole("combobox", { name: "Item type" });
    expect(itemTypeSelect).toHaveValue("");
    expect(itemTypeSelect).toBeDisabled();

    await user.type(within(itemDialog).getByRole("textbox", { name: "Name" }), "Blocked Item");
    await user.click(within(itemDialog).getByRole("button", { name: "Create item" }));
    expect(within(itemDialog).getByText("Choose an item type.")).toBeInTheDocument();
    expect(itemPosts).toEqual([]);

    await user.click(within(itemDialog).getByRole("button", { name: "Cancel" }));

    // Container form with zero matching container types for empty-profile
    await user.click(await waitForEnabled("New container"));
    const containerDialog = screen.getByRole("dialog", { name: "New container" });
    expect(
      within(containerDialog).getByText(
        "No container types match this profile. Choose another profile.",
      ),
    ).toBeInTheDocument();
    const containerTypeSelect = within(containerDialog).getByRole("combobox", {
      name: "Container type",
    });
    expect(containerTypeSelect).toHaveValue("");
    expect(containerTypeSelect).toBeDisabled();

    await user.type(
      within(containerDialog).getByRole("textbox", { name: "Name" }),
      "Blocked Container",
    );
    await user.click(within(containerDialog).getByRole("button", { name: "Create container" }));
    expect(within(containerDialog).getByText("Choose a container type.")).toBeInTheDocument();
    expect(containerPosts).toEqual([]);
  });
});
