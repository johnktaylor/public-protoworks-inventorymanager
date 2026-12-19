import { screen, waitFor, within } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { describe, expect, it } from "vitest";
import {
  brandField,
  fieldValueView,
  foodItem,
  ids,
  labelField,
  nodeDetails,
  nodeSummary,
  typeCatalog,
  weightField,
} from "./mocks/fixtures";
import { noContent, problem } from "./mocks/http";
import { server } from "./mocks/server";
import { countRequests } from "./mocks/workspace";
import { openHeaderControls, renderSignedIn, waitForEnabled } from "./helpers/renderApp";

const beanOne = foodItem({
  id: "55555555-5555-4555-8555-000000000001",
  name: "Beans",
  quantity: 2,
  expiryDate: "2027-01-31",
});

const beanTwo = foodItem({
  id: "55555555-5555-4555-8555-000000000002",
  name: "Beans",
  quantity: 3,
  expiryDate: "2027-01-31",
});

const itemFieldsForBeans = {
  [beanOne.id]: [
    fieldValueView(brandField(), { textValue: "Acme" }),
    fieldValueView(weightField(), { numberValue: 0.4 }),
  ],
  [beanTwo.id]: [
    fieldValueView(brandField(), { textValue: "Acme" }),
    fieldValueView(weightField(), { numberValue: 0.4 }),
  ],
};

function itemAt<T>(items: readonly T[], index: number): T {
  const item = items[index];
  if (item === undefined) {
    throw new Error(`Expected element at index ${index}, found length ${items.length}.`);
  }
  return item;
}

describe("virtual item grouping", () => {
  it("toggles global Group items checkbox, calls PUT /api/database/virtual-grouping, and updates grouped display", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      children: { [ids.home]: [beanOne, beanTwo] },
      itemFields: itemFieldsForBeans,
      handlers: [
        http.put("/api/database/virtual-grouping", async ({ request }) => {
          const body = (await request.json()) as { enabled: boolean };
          sent.push(body);
          return HttpResponse.json({ virtualGroupingEnabled: body.enabled });
        }),
      ],
    });

    await openHeaderControls(user);
    const checkbox = screen.getByRole("checkbox", { name: "Group items" });
    await waitFor(() => {
      expect(checkbox).toBeEnabled();
    });
    expect(checkbox).not.toBeChecked();

    // Wait for initial children-view: two separate ungrouped rows.
    const itemsRegion = await screen.findByRole("region", { name: "Items" });
    expect(within(itemsRegion).getAllByRole("button", { name: /^Edit Beans$/ })).toHaveLength(2);

    expect(sent).toEqual([]);
    await user.click(checkbox);
    expect(sent).toEqual([{ enabled: true }]);
  });

  it("updates grouped display across global toggle on/off and surfaces server errors", async () => {
    const log: string[] = [];
    const user = await renderSignedIn({
      log,
      children: { [ids.home]: [beanOne, beanTwo] },
      itemFields: itemFieldsForBeans,
    });

    await openHeaderControls(user);
    const checkbox = screen.getByRole("checkbox", { name: "Group items" });
    await waitFor(() => {
      expect(checkbox).toBeEnabled();
    });

    const itemsRegion = await screen.findByRole("region", { name: "Items" });
    expect(within(itemsRegion).getAllByRole("button", { name: /^Edit Beans$/ })).toHaveLength(2);

    await user.click(checkbox);

    expect(checkbox).toBeChecked();
    expect(await screen.findByText("Virtual item grouping enabled.")).toBeInTheDocument();
    expect(countRequests(log, "PUT /api/database/virtual-grouping")).toBe(1);

    const groupToggle = await within(itemsRegion).findByRole("button", { name: /Beans 2 items/i });
    expect(groupToggle).toHaveAttribute("aria-expanded", "false");
    expect(within(itemsRegion).getByText(/Total 5/)).toBeInTheDocument();
    expect(within(itemsRegion).queryByRole("button", { name: /^Edit Beans$/ })).not.toBeInTheDocument();

    // Toggle back off -> ungrouped again.
    await user.click(checkbox);
    expect(checkbox).not.toBeChecked();
    expect(await screen.findByText("Virtual item grouping disabled.")).toBeInTheDocument();
    await waitFor(() => {
      expect(within(itemsRegion).getAllByRole("button", { name: /^Edit Beans$/ })).toHaveLength(2);
    });

    // Server error keeps checkbox unchanged and shows ErrorNotice.
    server.use(
      http.put(
        "/api/database/virtual-grouping",
        () => problem(400, "Could not update grouping."),
        { once: true },
      ),
    );
    await user.click(checkbox);
    expect(await screen.findByRole("alert")).toHaveTextContent("Could not update grouping.");
    expect(checkbox).not.toBeChecked();
  });

  it("changes per-container Grouping selector, calls PUT /api/containers/:id/virtual-grouping, and refreshes", async () => {
    const log: string[] = [];
    const user = await renderSignedIn({
      log,
      children: { [ids.home]: [beanOne, beanTwo] },
      itemFields: itemFieldsForBeans,
    });

    const groupingSelect = await screen.findByRole("combobox", { name: "Grouping" });
    await waitFor(() => {
      expect(groupingSelect).toBeEnabled();
    });
    expect(groupingSelect).toHaveValue("Inherit");

    const itemsRegion = await screen.findByRole("region", { name: "Items" });
    expect(within(itemsRegion).getAllByRole("button", { name: /^Edit Beans$/ })).toHaveLength(2);

    await user.selectOptions(groupingSelect, "Enabled");

    expect(await screen.findByText("Container grouping set to Always group.")).toBeInTheDocument();
    expect(countRequests(log, `PUT /api/containers/${ids.home}/virtual-grouping`)).toBe(1);
    expect(groupingSelect).toHaveValue("Enabled");
    expect(
      await within(itemsRegion).findByRole("button", { name: /Beans 2 items/i }),
    ).toBeInTheDocument();

    await user.selectOptions(groupingSelect, "Disabled");
    expect(await screen.findByText("Container grouping set to Never group.")).toBeInTheDocument();
    await waitFor(() => {
      expect(within(itemsRegion).getAllByRole("button", { name: /^Edit Beans$/ })).toHaveLength(2);
    });
  });

  it("expands a virtual group to show shared custom fields and nested member items with working Edit, Duplicate, Move, and Delete actions", async () => {
    const log: string[] = [];
    const moved: { id: string; body: unknown }[] = [];
    const deleted: string[] = [];
    const editedRequests: string[] = [];

    const user = await renderSignedIn({
      log,
      types: typeCatalog({ virtualGroupingEnabled: true }),
      children: { [ids.home]: [beanOne, beanTwo] },
      itemFields: itemFieldsForBeans,
      handlers: [
        http.get("/api/nodes/:nodeId", ({ params }) => {
          const id = String(params.nodeId);
          editedRequests.push(id);
          return HttpResponse.json(
            nodeDetails({
              id,
              kind: "Item",
              name: "Beans",
              typeId: ids.foodType,
              typeName: "Canned Food",
              parentContainerId: ids.home,
              itemKind: "Food",
              quantity: id === beanOne.id ? 2 : 3,
              expiryDate: "2027-01-31",
              fieldValues: itemFieldsForBeans[beanOne.id],
            }),
          );
        }),
        http.post("/api/items/:itemId/move", async ({ request, params }) => {
          moved.push({ id: String(params.itemId), body: await request.json() });
          return noContent();
        }),
        http.delete("/api/items/:itemId", ({ params }) => {
          deleted.push(String(params.itemId));
          return noContent();
        }),
      ],
    });

    const itemsRegion = await screen.findByRole("region", { name: "Items" });
    const groupToggle = await within(itemsRegion).findByRole("button", { name: /Beans 2 items/i });
    expect(groupToggle).toHaveAttribute("aria-expanded", "false");

    await user.click(groupToggle);
    expect(groupToggle).toHaveAttribute("aria-expanded", "true");

    // Shared custom fields are shown inside the expanded group.
    expect(within(itemsRegion).getByText("Brand")).toBeInTheDocument();
    expect(within(itemsRegion).getByText("Acme")).toBeInTheDocument();
    expect(within(itemsRegion).getByText("Net weight")).toBeInTheDocument();
    expect(within(itemsRegion).getByText("0.4")).toBeInTheDocument();

    // Both member rows render nested action buttons.
    const editButtons = within(itemsRegion).getAllByRole("button", { name: "Edit Beans" });
    expect(editButtons).toHaveLength(2);

    // 1. Edit first member
    await user.click(itemAt(editButtons, 0));
    const editDialog = await screen.findByRole("dialog", { name: "Edit item" });
    expect(editedRequests).toEqual([beanOne.id]);
    await user.click(within(editDialog).getByRole("button", { name: "Cancel" }));

    // 2. Duplicate second member
    const duplicateButtons = within(itemsRegion).getAllByRole("button", {
      name: "Duplicate Beans",
    });
    await user.click(itemAt(duplicateButtons, 1));
    expect(await screen.findByText('"Beans" duplicated.')).toBeInTheDocument();
    expect(countRequests(log, `POST /api/items/${beanTwo.id}/duplicate`)).toBe(1);

    // 3. Move first member
    const moveButtons = within(itemsRegion).getAllByRole("button", { name: "Move Beans" });
    await user.click(itemAt(moveButtons, 0));
    const moveDialog = screen.getByRole("dialog", { name: 'Move "Beans"' });
    await user.selectOptions(
      within(moveDialog).getByRole("combobox", { name: "Destination container" }),
      ids.kitchen,
    );
    await user.click(within(moveDialog).getByRole("button", { name: "Move" }));
    expect(moved).toEqual([{ id: beanOne.id, body: { containerId: ids.kitchen } }]);
    expect(await screen.findByText('"Beans" moved.')).toBeInTheDocument();

    // 4. Delete second member
    const deleteButtons = within(itemsRegion).getAllByRole("button", { name: "Delete Beans" });
    await user.click(itemAt(deleteButtons, 1));
    const deleteDialog = screen.getByRole("dialog", { name: 'Delete "Beans"' });
    await user.click(within(deleteDialog).getByRole("button", { name: "Delete item" }));
    expect(deleted).toEqual([beanTwo.id]);
    expect(await screen.findByText('Deleted "Beans".')).toBeInTheDocument();
  });

  it("submits virtualGroupingMode from ContainerFormDialog on create and edit", async () => {
    const createdBodies: unknown[] = [];
    const updatedBodies: unknown[] = [];
    const kitchenSummary = nodeSummary({ virtualGroupingMode: "Enabled" });

    const user = await renderSignedIn({
      types: typeCatalog({ virtualGroupingEnabled: true }),
      children: { [ids.home]: [kitchenSummary] },
      handlers: [
        http.post("/api/containers", async ({ request }) => {
          createdBodies.push(await request.json());
          return HttpResponse.json({ id: ids.garage }, { status: 201 });
        }),
        http.get("/api/nodes/:nodeId", () =>
          HttpResponse.json(
            nodeDetails({
              id: ids.kitchen,
              kind: "Container",
              name: "Kitchen",
              typeId: ids.boxType,
              typeName: "Box",
              parentContainerId: ids.home,
              virtualGroupingMode: "Enabled",
              fieldValues: [fieldValueView(labelField(), { textValue: "Spices" })],
            }),
          ),
        ),
        http.put("/api/containers/:containerId", async ({ request }) => {
          updatedBodies.push(await request.json());
          return noContent();
        }),
      ],
    });

    // Create container with virtualGroupingMode = Enabled
    await user.click(await waitForEnabled("New container"));
    const createDialog = screen.getByRole("dialog", { name: "New container" });
    const createGrouping = within(createDialog).getByRole("combobox", {
      name: "Virtual item grouping",
    });
    expect(
      within(createGrouping).getByRole("option", { name: "Inherit global (On)" }),
    ).toBeInTheDocument();
    await user.selectOptions(createGrouping, "Enabled");
    await user.type(within(createDialog).getByRole("textbox", { name: "Name" }), "Garage");
    await user.type(within(createDialog).getByRole("textbox", { name: "Label" }), "Tools");
    await user.click(within(createDialog).getByRole("button", { name: "Create container" }));

    expect(await screen.findByText('Container "Garage" created.')).toBeInTheDocument();
    expect(createdBodies).toEqual([
      expect.objectContaining({
        name: "Garage",
        virtualGroupingMode: "Enabled",
      }),
    ]);

    // Edit container: loads existing Enabled mode and submits Disabled mode
    await user.click(await waitForEnabled("Edit Kitchen"));
    const editDialog = screen.getByRole("dialog", { name: "Edit container" });
    await within(editDialog).findByRole("textbox", { name: "Name" });
    const editGrouping = within(editDialog).getByRole("combobox", {
      name: "Virtual item grouping",
    });
    expect(editGrouping).toHaveValue("Enabled");

    await user.selectOptions(editGrouping, "Disabled");
    await user.click(within(editDialog).getByRole("button", { name: "Save changes" }));

    expect(await screen.findByText('Container "Kitchen" updated.')).toBeInTheDocument();
    expect(updatedBodies).toEqual([
      expect.objectContaining({
        name: "Kitchen",
        virtualGroupingMode: "Disabled",
      }),
    ]);
  });

  it("relocates an entire virtual group via the Move button and MoveNodeDialog, refreshing and surfacing errors", async () => {
    const log: string[] = [];
    const user = await renderSignedIn({
      log,
      types: typeCatalog({ virtualGroupingEnabled: true }),
      children: { [ids.home]: [beanOne, beanTwo] },
      itemFields: itemFieldsForBeans,
    });

    const itemsRegion = await screen.findByRole("region", { name: "Items" });
    const moveGroupButton = await within(itemsRegion).findByRole("button", {
      name: "Move Beans group",
    });

    await user.click(moveGroupButton);

    const dialog = screen.getByRole("dialog", { name: 'Move "Beans" group' });
    expect(
      within(dialog).getByText("All 2 items in this virtual group will move to the chosen container."),
    ).toBeInTheDocument();

    const destination = within(dialog).getByRole("combobox", { name: "Destination container" });
    expect(within(destination).getByRole("option", { name: /Home/ })).toBeDisabled();
    expect(within(destination).getByRole("option", { name: /Kitchen/ })).toBeEnabled();

    const confirmMove = within(dialog).getByRole("button", { name: "Move" });
    expect(confirmMove).toBeDisabled();

    // Server error keeps dialog open and displays alert
    let failedAttempts = 0;
    server.use(
      http.post(
        `/api/containers/${ids.home}/virtual-groups/move`,
        () => {
          failedAttempts += 1;
          return problem(400, "Target container is unavailable.");
        },
        { once: true },
      ),
    );
    await user.selectOptions(destination, ids.kitchen);
    expect(confirmMove).toBeEnabled();
    await user.click(confirmMove);
    expect(await within(dialog).findByRole("alert")).toHaveTextContent(
      "Target container is unavailable.",
    );
    expect(failedAttempts).toBe(1);

    // Retry succeeds -> closes dialog, shows moved count notice, refreshes Home (empty) and Kitchen (grouped)
    await user.click(confirmMove);
    expect(await screen.findByText('Moved 2 items from "Beans".')).toBeInTheDocument();
    expect(countRequests(log, `POST /api/containers/${ids.home}/virtual-groups/move`)).toBe(1);
    expect(await screen.findByText("This container is empty.")).toBeInTheDocument();
  });
});
