import { screen, waitFor, within } from "@testing-library/react";
import { http } from "msw";
import { describe, expect, it } from "vitest";
import { compareItemEntries } from "../features/items/itemSort";
import type { SortableItemEntry } from "../features/items/itemSort";
import { attachmentItem, foodItem, ids, noteItem, typeCatalog } from "./mocks/fixtures";
import { problem } from "./mocks/http";
import { server } from "./mocks/server";
import { countRequests } from "./mocks/workspace";
import { openHeaderControls, renderSignedIn } from "./helpers/renderApp";

function entry(
  overrides: Partial<SortableItemEntry> & Pick<SortableItemEntry, "id" | "name">,
): SortableItemEntry {
  return {
    kind: "item",
    typeName: "Canned Food",
    expiryDate: null,
    maintenanceDate: null,
    ...overrides,
  };
}

describe("compareItemEntries", () => {
  it("sorts by Name case-insensitively in Ascending and Descending order", () => {
    const entries = [
      entry({ id: "3", name: "charlie" }),
      entry({ id: "1", name: "alpha" }),
      entry({ id: "2", name: "Bravo" }),
    ];

    expect(
      entries.toSorted((a, b) => compareItemEntries(a, b, "Name", "Ascending")).map((e) => e.name),
    ).toEqual(["alpha", "Bravo", "charlie"]);

    expect(
      entries.toSorted((a, b) => compareItemEntries(a, b, "Name", "Descending")).map((e) => e.name),
    ).toEqual(["charlie", "Bravo", "alpha"]);
  });

  it("folds case using uppercase matching .NET StringComparer.OrdinalIgnoreCase on ASCII punctuation", () => {
    const entries = [entry({ id: "underscore", name: "A_1" }), entry({ id: "letter", name: "Ab" })];

    // Uppercase: "AB" ('B'=66) < "A_1" ('_'=95), whereas lowercase "ab" ('b'=98) > "a_1" ('_'=95).
    expect(
      entries.toSorted((a, b) => compareItemEntries(a, b, "Name", "Ascending")).map((e) => e.name),
    ).toEqual(["Ab", "A_1"]);
  });

  it("sorts by ExpiryDate and keeps null/empty dates last in both Ascending and Descending", () => {
    const entries = [
      entry({ id: "note", name: "AAA Note", expiryDate: null }),
      entry({ id: "late", name: "Late Beans", expiryDate: "2028-06-01" }),
      entry({ id: "empty", name: "Empty Torch", expiryDate: "" }),
      entry({ id: "early", name: "Early Beans", expiryDate: "2027-01-15" }),
    ];

    expect(
      entries
        .toSorted((a, b) => compareItemEntries(a, b, "ExpiryDate", "Ascending"))
        .map((e) => e.id),
    ).toEqual(["early", "late", "note", "empty"]);

    expect(
      entries
        .toSorted((a, b) => compareItemEntries(a, b, "ExpiryDate", "Descending"))
        .map((e) => e.id),
    ).toEqual(["late", "early", "note", "empty"]);
  });

  it("sorts by MaintenanceDate and keeps null dates last in both Ascending and Descending", () => {
    const entries = [
      entry({ id: "undated", name: "AAA Rope", maintenanceDate: null }),
      entry({ id: "late", name: "Generator", maintenanceDate: "2027-09-01" }),
      entry({ id: "early", name: "Pump", maintenanceDate: "2026-11-10" }),
    ];

    expect(
      entries
        .toSorted((a, b) => compareItemEntries(a, b, "MaintenanceDate", "Ascending"))
        .map((e) => e.id),
    ).toEqual(["early", "late", "undated"]);

    expect(
      entries
        .toSorted((a, b) => compareItemEntries(a, b, "MaintenanceDate", "Descending"))
        .map((e) => e.id),
    ).toEqual(["late", "early", "undated"]);
  });

  it("applies deterministic ascending tie-breakers: name, typeName, item-before-group, id", () => {
    const entries = [
      entry({ id: "group-b", kind: "group", name: "Same", typeName: "Beta", expiryDate: "2027-05-01" }),
      entry({ id: "z-item", kind: "item", name: "Zeta", typeName: "Alpha", expiryDate: "2027-05-01" }),
      entry({ id: "item-2", kind: "item", name: "Same", typeName: "Beta", expiryDate: "2027-05-01" }),
      entry({ id: "group-a", kind: "group", name: "Same", typeName: "Beta", expiryDate: "2027-05-01" }),
      entry({ id: "item-1", kind: "item", name: "Same", typeName: "Beta", expiryDate: "2027-05-01" }),
      entry({ id: "alpha-type", kind: "item", name: "Same", typeName: "Alpha", expiryDate: "2027-05-01" }),
    ];

    expect(
      entries
        .toSorted((a, b) => compareItemEntries(a, b, "ExpiryDate", "Descending"))
        .map((e) => e.id),
    ).toEqual(["alpha-type", "item-1", "item-2", "group-a", "group-b", "z-item"]);
  });
});

describe("workspace global and per-container item sorting", () => {
  const earlyBeans = foodItem({
    id: "55555555-5555-4555-8555-000000000011",
    name: "Beans",
    expiryDate: "2027-02-01",
    maintenanceDate: "2027-08-01",
  });
  const lateWater1 = foodItem({
    id: "55555555-5555-4555-8555-000000000012",
    name: "Water",
    expiryDate: "2029-05-01",
    maintenanceDate: "2026-12-01",
  });
  const lateWater2 = foodItem({
    id: "55555555-5555-4555-8555-000000000013",
    name: "Water",
    expiryDate: "2029-05-01",
    maintenanceDate: "2026-12-01",
  });
  const undatedNote = noteItem({
    id: "77777777-7777-4777-8777-000000000014",
    name: "AAA Note",
  });
  const undatedAttachment = attachmentItem({
    id: "99999999-9999-4999-8999-000000000015",
    name: "ZZZ Manual.pdf",
  });

  function renderedItemNames(itemsRegion: HTMLElement): string[] {
    return within(itemsRegion)
      .getAllByRole("button")
      .filter((button) => button.classList.contains("node-open"))
      .map((button) => {
        const nameEl = button.querySelector(".node-name");
        return nameEl?.textContent?.trim() ?? "";
      });
  }

  it("changes global Sort and Asc/Desc toggle, calls PUT /api/database/item-sort, and reorders items and virtual groups", async () => {
    const log: string[] = [];
    const user = await renderSignedIn({
      log,
      types: typeCatalog({ virtualGroupingEnabled: true }),
      children: { [ids.home]: [undatedNote, lateWater1, lateWater2, earlyBeans, undatedAttachment] },
    });

    await openHeaderControls(user);
    const sortSelect = screen.getByRole("combobox", { name: "Sort" });
    const directionToggle = screen.getByRole("button", { name: "Sort direction: Ascending" });
    await waitFor(() => {
      expect(sortSelect).toBeEnabled();
      expect(directionToggle).toBeEnabled();
    });
    expect(directionToggle).toHaveAttribute("aria-pressed", "false");
    expect(directionToggle).toHaveTextContent("Asc");

    const itemsRegion = await screen.findByRole("region", { name: "Items" });
    // Default Name Ascending -> AAA Note, Beans, Water 2 items, ZZZ Manual.pdf
    expect(renderedItemNames(itemsRegion)).toEqual([
      "AAA Note",
      "Beans",
      "Water 2 items",
      "ZZZ Manual.pdf",
    ]);

    // Switch global sort to ExpiryDate (Ascending) -> Beans (2027), Water (2029), AAA Note, ZZZ Manual.pdf
    await user.selectOptions(sortSelect, "ExpiryDate");
    expect(
      await screen.findByText("Default item sort set to Expiry date (ascending)."),
    ).toBeInTheDocument();
    expect(countRequests(log, "PUT /api/database/item-sort")).toBe(1);
    await waitFor(() => {
      expect(renderedItemNames(itemsRegion)).toEqual([
        "Beans",
        "Water 2 items",
        "AAA Note",
        "ZZZ Manual.pdf",
      ]);
    });

    // Toggle direction to Descending -> Water (2029), Beans (2027), undated content items still last
    await user.click(directionToggle);
    expect(
      await screen.findByText("Default item sort set to Expiry date (descending)."),
    ).toBeInTheDocument();
    const descButton = screen.getByRole("button", { name: "Sort direction: Descending" });
    expect(descButton).toHaveAttribute("aria-pressed", "true");
    expect(descButton).toHaveTextContent("Desc");
    await waitFor(() => {
      expect(renderedItemNames(itemsRegion)).toEqual([
        "Water 2 items",
        "Beans",
        "AAA Note",
        "ZZZ Manual.pdf",
      ]);
    });

    // Server error keeps previous state and surfaces ErrorNotice
    server.use(
      http.put("/api/database/item-sort", () => problem(400, "Could not save sort."), { once: true }),
    );
    await user.selectOptions(sortSelect, "MaintenanceDate");
    expect(await screen.findByRole("alert")).toHaveTextContent("Could not save sort.");
    expect(sortSelect).toHaveValue("ExpiryDate");
  });

  it("changes per-container Sort items and Order selects, calls PUT /api/containers/:id/item-sort, and refreshes", async () => {
    const log: string[] = [];
    const user = await renderSignedIn({
      log,
      types: typeCatalog({
        virtualGroupingEnabled: true,
        itemSortField: "ExpiryDate",
        itemSortDirection: "Descending",
      }),
      children: { [ids.home]: [undatedNote, lateWater1, lateWater2, earlyBeans] },
    });

    const fieldSelect = await screen.findByRole("combobox", { name: "Sort items" });
    const orderSelect = await screen.findByRole("combobox", { name: "Order" });
    await waitFor(() => {
      expect(fieldSelect).toBeEnabled();
      expect(orderSelect).toBeEnabled();
    });

    expect(
      within(fieldSelect).getByRole("option", { name: "Inherit (Expiry date)" }),
    ).toBeInTheDocument();
    expect(
      within(orderSelect).getByRole("option", { name: "Inherit (Descending)" }),
    ).toBeInTheDocument();

    const itemsRegion = await screen.findByRole("region", { name: "Items" });
    expect(renderedItemNames(itemsRegion)).toEqual(["Water 2 items", "Beans", "AAA Note"]);

    await user.selectOptions(fieldSelect, "Name");
    expect(
      await screen.findByText("Container item sort set to Name (inherit global)."),
    ).toBeInTheDocument();
    expect(countRequests(log, `PUT /api/containers/${ids.home}/item-sort`)).toBe(1);
    await waitFor(() => {
      expect(renderedItemNames(itemsRegion)).toEqual(["Water 2 items", "Beans", "AAA Note"]);
    });

    await user.selectOptions(orderSelect, "Ascending");
    expect(
      await screen.findByText("Container item sort set to Name (ascending)."),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(renderedItemNames(itemsRegion)).toEqual(["AAA Note", "Beans", "Water 2 items"]);
    });

    // Server error surfaces ErrorNotice
    server.use(
      http.put(
        `/api/containers/${ids.home}/item-sort`,
        () => problem(400, "Could not save container sort."),
        { once: true },
      ),
    );
    await user.selectOptions(fieldSelect, "MaintenanceDate");
    expect(await screen.findByRole("alert")).toHaveTextContent("Could not save container sort.");
  });
});
