import { screen, within } from "@testing-library/react";
import type { UserEvent } from "@testing-library/user-event";
import { HttpResponse, http } from "msw";
import type { HttpHandler } from "msw";
import { describe, expect, it } from "vitest";
import {
  containerNotesField,
  fieldValueView,
  ids,
  labelField,
  nodeDetails,
  nodeSummary,
  volumeField,
} from "./mocks/fixtures";
import { noContent, problem } from "./mocks/http";
import { server } from "./mocks/server";
import { renderSignedIn, waitForEnabled } from "./helpers/renderApp";

async function openNewContainer(user: UserEvent): Promise<HTMLElement> {
  await user.click(await waitForEnabled("New container"));
  return screen.getByRole("dialog", { name: "New container" });
}

const kitchenDetails = nodeDetails({
  id: ids.kitchen,
  kind: "Container",
  name: "Kitchen",
  typeId: ids.boxType,
  typeName: "Box",
  parentContainerId: ids.home,
  childCount: 3,
  updatedAt: "2026-02-01T12:00:00.000Z",
  fieldValues: [
    fieldValueView(labelField(), { textValue: "Spices" }),
    fieldValueView(volumeField(), { numberValue: 40 }),
    fieldValueView(containerNotesField(), { textValue: "Top shelf" }),
  ],
});

async function openKitchenEditor(
  user: UserEvent,
  handlers: HttpHandler[] = [],
): Promise<HTMLElement> {
  server.use(
    http.get("/api/nodes/:nodeId", () => HttpResponse.json(kitchenDetails)),
    ...handlers,
  );
  await user.click(await waitForEnabled("Edit Kitchen"));
  const dialog = screen.getByRole("dialog", { name: "Edit container" });
  await within(dialog).findByRole("textbox", { name: "Name" });
  return dialog;
}

describe("container create", () => {
  it("renders the dynamic fields and required markers of the selected type", async () => {
    const user = await renderSignedIn();
    const dialog = await openNewContainer(user);

    expect(within(dialog).getByRole("combobox", { name: "Container type" })).toHaveValue(
      ids.boxType,
    );
    expect(within(dialog).getByRole("textbox", { name: "Label" })).toBeRequired();
    expect(within(dialog).getByRole("spinbutton", { name: "Volume" })).toBeInTheDocument();
    expect(within(dialog).getByRole("textbox", { name: "Notes" })).toBeInTheDocument();
  });

  it("blocks submission while a required field is empty", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      handlers: [
        http.post("/api/containers", async ({ request }) => {
          sent.push(await request.json());
          return HttpResponse.json({ id: ids.garage }, { status: 201 });
        }),
      ],
    });
    const dialog = await openNewContainer(user);

    await user.type(within(dialog).getByRole("textbox", { name: "Name" }), "Garage");
    await user.click(within(dialog).getByRole("button", { name: "Create container" }));

    expect(within(dialog).getByText("This field is required.")).toBeInTheDocument();
    expect(sent).toEqual([]);
  });

  it("sends exactly the documented create body and reports the new container", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      handlers: [
        http.post("/api/containers", async ({ request }) => {
          sent.push(await request.json());
          return HttpResponse.json({ id: ids.garage }, { status: 201 });
        }),
      ],
    });
    const dialog = await openNewContainer(user);

    await user.type(within(dialog).getByRole("textbox", { name: "Name" }), "Garage");
    await user.type(within(dialog).getByRole("textbox", { name: "Label" }), "Tools");
    await user.type(within(dialog).getByRole("spinbutton", { name: "Volume" }), "120");
    await user.type(within(dialog).getByRole("textbox", { name: "Notes" }), "Shelving");
    await user.click(within(dialog).getByRole("button", { name: "Create container" }));

    expect(sent).toEqual([
      {
        name: "Garage",
        containerTypeId: ids.boxType,
        parentContainerId: ids.home,
        fieldValues: [
          { fieldDefinitionId: ids.labelField, textValue: "Tools" },
          { fieldDefinitionId: ids.volumeField, numberValue: 120 },
          { fieldDefinitionId: ids.containerNotesField, textValue: "Shelving" },
        ],
        virtualGroupingMode: "Inherit",
        itemSortField: "Inherit",
        itemSortDirection: "Inherit",
      },
    ]);
    expect(await screen.findByText('Container "Garage" created.')).toBeInTheDocument();
  });
});

describe("container edit", () => {
  it("sends the edited body with the expected timestamp", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({ children: { [ids.home]: [nodeSummary()] } });
    const dialog = await openKitchenEditor(user, [
      http.put("/api/containers/:containerId", async ({ request }) => {
        sent.push(await request.json());
        return noContent();
      }),
    ]);

    const name = within(dialog).getByRole("textbox", { name: "Name" });
    await user.clear(name);
    await user.type(name, "Kitchenette");
    await user.click(within(dialog).getByRole("button", { name: "Save changes" }));

    expect(sent).toEqual([
      {
        name: "Kitchenette",
        containerTypeId: ids.boxType,
        parentContainerId: ids.home,
        fieldValues: [
          { fieldDefinitionId: ids.labelField, textValue: "Spices" },
          { fieldDefinitionId: ids.volumeField, numberValue: 40 },
          { fieldDefinitionId: ids.containerNotesField, textValue: "Top shelf" },
        ],
        virtualGroupingMode: "Inherit",
        itemSortField: "Inherit",
        itemSortDirection: "Inherit",
        expectedUpdatedAt: "2026-02-01T12:00:00.000Z",
      },
    ]);
    expect(await screen.findByText('Container "Kitchenette" updated.')).toBeInTheDocument();
  });

  it("asks for confirmation before discarding values from the old type", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({ children: { [ids.home]: [nodeSummary()] } });
    const dialog = await openKitchenEditor(user, [
      http.put("/api/containers/:containerId", async ({ request }) => {
        sent.push(await request.json());
        return noContent();
      }),
    ]);

    await user.selectOptions(
      within(dialog).getByRole("combobox", { name: "Container type" }),
      ids.shelfType,
    );

    expect(within(dialog).getByRole("status")).toHaveTextContent(
      /The new type has different fields/,
    );
    const save = within(dialog).getByRole("button", { name: "Save changes" });
    expect(save).toBeDisabled();

    await user.click(
      within(dialog).getByRole("checkbox", { name: "Discard values that no longer apply" }),
    );
    expect(save).toBeEnabled();
    await user.click(save);

    expect(sent).toEqual([
      {
        name: "Kitchen",
        containerTypeId: ids.shelfType,
        parentContainerId: ids.home,
        fieldValues: [],
        virtualGroupingMode: "Inherit",
        itemSortField: "Inherit",
        itemSortDirection: "Inherit",
        confirmTypeChange: true,
        expectedUpdatedAt: "2026-02-01T12:00:00.000Z",
      },
    ]);
  });

  it("keeps stored values when the type changes away and back", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({ children: { [ids.home]: [nodeSummary()] } });
    const dialog = await openKitchenEditor(user, [
      http.put("/api/containers/:containerId", async ({ request }) => {
        sent.push(await request.json());
        return noContent();
      }),
    ]);
    const typeSelect = within(dialog).getByRole("combobox", { name: "Container type" });
    const save = within(dialog).getByRole("button", { name: "Save changes" });

    await user.selectOptions(typeSelect, ids.shelfType);
    expect(within(dialog).getByRole("status")).toHaveTextContent(
      /The new type has different fields/,
    );
    expect(save).toBeDisabled();

    await user.selectOptions(typeSelect, ids.boxType);

    expect(within(dialog).queryByRole("status")).not.toBeInTheDocument();
    expect(save).toBeEnabled();
    expect(within(dialog).getByRole("textbox", { name: "Label" })).toHaveValue("Spices");
    expect(within(dialog).getByRole("spinbutton", { name: "Volume" })).toHaveValue(40);
    expect(within(dialog).getByRole("textbox", { name: "Notes" })).toHaveValue("Top shelf");

    await user.click(save);

    expect(sent).toEqual([
      {
        name: "Kitchen",
        containerTypeId: ids.boxType,
        parentContainerId: ids.home,
        fieldValues: [
          { fieldDefinitionId: ids.labelField, textValue: "Spices" },
          { fieldDefinitionId: ids.volumeField, numberValue: 40 },
          { fieldDefinitionId: ids.containerNotesField, textValue: "Top shelf" },
        ],
        virtualGroupingMode: "Inherit",
        itemSortField: "Inherit",
        itemSortDirection: "Inherit",
        expectedUpdatedAt: "2026-02-01T12:00:00.000Z",
      },
    ]);
  });

  it("warns when an unchanged type has a stored value its fields no longer define", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({ children: { [ids.home]: [nodeSummary()] } });
    server.use(
      http.get("/api/nodes/:nodeId", () =>
        HttpResponse.json({
          ...kitchenDetails,
          fieldValues: [
            ...kitchenDetails.fieldValues,
            {
              fieldDefinitionId: "dead-field-definition",
              name: "Retired",
              fieldType: "String",
              isRequired: false,
              textValue: "old value",
            },
          ],
        }),
      ),
      http.put("/api/containers/:containerId", async ({ request }) => {
        sent.push(await request.json());
        return noContent();
      }),
    );
    await user.click(await waitForEnabled("Edit Kitchen"));
    const dialog = screen.getByRole("dialog", { name: "Edit container" });
    await within(dialog).findByRole("textbox", { name: "Name" });

    expect(within(dialog).getByRole("status")).toHaveTextContent(
      "Stored values that no longer exist on this type are discarded when you save.",
    );
    const save = within(dialog).getByRole("button", { name: "Save changes" });
    expect(save).toBeDisabled();

    await user.click(
      within(dialog).getByRole("checkbox", { name: "Discard values that no longer apply" }),
    );
    await user.click(save);

    expect(sent).toEqual([
      {
        name: "Kitchen",
        containerTypeId: ids.boxType,
        parentContainerId: ids.home,
        fieldValues: [
          { fieldDefinitionId: ids.labelField, textValue: "Spices" },
          { fieldDefinitionId: ids.volumeField, numberValue: 40 },
          { fieldDefinitionId: ids.containerNotesField, textValue: "Top shelf" },
        ],
        virtualGroupingMode: "Inherit",
        itemSortField: "Inherit",
        itemSortDirection: "Inherit",
        confirmTypeChange: true,
        expectedUpdatedAt: "2026-02-01T12:00:00.000Z",
      },
    ]);
  });

  it("disables the container itself and its descendants as parent choices", async () => {
    const user = await renderSignedIn({ children: { [ids.home]: [nodeSummary()] } });
    const dialog = await openKitchenEditor(user);

    const parent = within(dialog).getByRole("combobox", { name: "Parent container" });

    expect(within(parent).getByRole("option", { name: /Kitchen/ })).toBeDisabled();
    expect(within(parent).getByRole("option", { name: /Pantry/ })).toBeDisabled();
    expect(within(parent).getByRole("option", { name: /Home/ })).toBeEnabled();
  });

  it("submits Item sort and Sort direction dropdowns from ContainerFormDialog on create and edit", async () => {
    const createdBodies: unknown[] = [];
    const updatedBodies: unknown[] = [];
    const user = await renderSignedIn({
      types: {
        itemTypes: [],
        containerTypes: [
          {
            id: ids.boxType,
            name: "Box",
            isBuiltIn: true,
            iconKey: null,
            fields: [labelField()],
          },
        ],
        itemSortField: "ExpiryDate",
        itemSortDirection: "Descending",
      },
      children: {
        [ids.home]: [
          nodeSummary({
            itemSortField: "MaintenanceDate",
            itemSortDirection: "Ascending",
          }),
        ],
      },
      handlers: [
        http.post("/api/containers", async ({ request }) => {
          createdBodies.push(await request.json());
          return HttpResponse.json({ id: ids.garage }, { status: 201 });
        }),
        http.get("/api/nodes/:nodeId", () =>
          HttpResponse.json({
            ...kitchenDetails,
            fieldValues: [fieldValueView(labelField(), { textValue: "Spices" })],
            itemSortField: "MaintenanceDate",
            itemSortDirection: "Ascending",
          }),
        ),
        http.put("/api/containers/:containerId", async ({ request }) => {
          updatedBodies.push(await request.json());
          return noContent();
        }),
      ],
    });

    await user.click(await waitForEnabled("New container"));
    const createDialog = screen.getByRole("dialog", { name: "New container" });
    const createSortField = within(createDialog).getByRole("combobox", { name: "Item sort" });
    const createSortDir = within(createDialog).getByRole("combobox", { name: "Sort direction" });

    expect(
      within(createSortField).getByRole("option", { name: "Inherit (Expiry date)" }),
    ).toBeInTheDocument();
    expect(
      within(createSortDir).getByRole("option", { name: "Inherit (Descending)" }),
    ).toBeInTheDocument();

    await user.selectOptions(createSortField, "Name");
    await user.selectOptions(createSortDir, "Ascending");
    await user.type(within(createDialog).getByRole("textbox", { name: "Name" }), "Garage");
    await user.type(within(createDialog).getByRole("textbox", { name: "Label" }), "Tools");
    await user.click(within(createDialog).getByRole("button", { name: "Create container" }));

    expect(await screen.findByText('Container "Garage" created.')).toBeInTheDocument();
    expect(createdBodies).toEqual([
      expect.objectContaining({
        name: "Garage",
        itemSortField: "Name",
        itemSortDirection: "Ascending",
      }),
    ]);

    await user.click(await waitForEnabled("Edit Kitchen"));
    const editDialog = screen.getByRole("dialog", { name: "Edit container" });
    await within(editDialog).findByRole("textbox", { name: "Name" });
    const editSortField = within(editDialog).getByRole("combobox", { name: "Item sort" });
    const editSortDir = within(editDialog).getByRole("combobox", { name: "Sort direction" });

    expect(editSortField).toHaveValue("MaintenanceDate");
    expect(editSortDir).toHaveValue("Ascending");

    await user.selectOptions(editSortField, "ExpiryDate");
    await user.selectOptions(editSortDir, "Descending");
    await user.click(within(editDialog).getByRole("button", { name: "Save changes" }));

    expect(await screen.findByText('Container "Kitchen" updated.')).toBeInTheDocument();
    expect(updatedBodies).toEqual([
      expect.objectContaining({
        name: "Kitchen",
        itemSortField: "ExpiryDate",
        itemSortDirection: "Descending",
      }),
    ]);
  });
});

describe("container delete", () => {
  it("keeps the contents by default and reports how many children moved", async () => {
    const calls: { id: string; mode: string | null }[] = [];
    const user = await renderSignedIn({
      children: { [ids.home]: [nodeSummary({ childCount: 3 })] },
      handlers: [
        http.delete("/api/containers/:containerId", ({ request, params }) => {
          calls.push({
            id: String(params.containerId),
            mode: new URL(request.url).searchParams.get("mode"),
          });
          return HttpResponse.json({
            deletedContainers: 0,
            deletedItems: 0,
            reparentedContainers: 1,
            reparentedItems: 2,
          });
        }),
      ],
    });

    await user.click(await screen.findByRole("button", { name: "Delete Kitchen" }));
    const dialog = screen.getByRole("dialog", { name: 'Delete "Kitchen"' });
    expect(within(dialog).getByRole("radio", { name: /Keep the contents/ })).toBeChecked();

    await user.click(within(dialog).getByRole("button", { name: "Delete container" }));

    expect(calls).toEqual([{ id: ids.kitchen, mode: "reparent" }]);
    expect(
      await screen.findByText('Deleted "Kitchen". 1 container and 2 items moved to Unallocated.'),
    ).toBeInTheDocument();
  });

  it("deletes the whole subtree when the user chooses cascade", async () => {
    const modes: (string | null)[] = [];
    const user = await renderSignedIn({
      children: { [ids.home]: [nodeSummary({ childCount: 3 })] },
      handlers: [
        http.delete("/api/containers/:containerId", ({ request }) => {
          modes.push(new URL(request.url).searchParams.get("mode"));
          return HttpResponse.json({
            deletedContainers: 2,
            deletedItems: 3,
            reparentedContainers: 0,
            reparentedItems: 0,
          });
        }),
      ],
    });

    await user.click(await screen.findByRole("button", { name: "Delete Kitchen" }));
    const dialog = screen.getByRole("dialog", { name: 'Delete "Kitchen"' });

    await user.click(within(dialog).getByRole("radio", { name: /Delete the contents/ }));
    await user.click(within(dialog).getByRole("button", { name: "Delete container" }));

    expect(modes).toEqual(["cascade"]);
    expect(
      await screen.findByText('Deleted "Kitchen" with 2 containers and 3 items.'),
    ).toBeInTheDocument();
  });

  it("keeps the dialog open and shows the server message when deleting fails", async () => {
    const user = await renderSignedIn({
      children: { [ids.home]: [nodeSummary({ childCount: 1 })] },
      handlers: [
        http.delete("/api/containers/:containerId", () =>
          problem(400, "The container still has content that cannot be moved."),
        ),
      ],
    });

    await user.click(await screen.findByRole("button", { name: "Delete Kitchen" }));
    const dialog = screen.getByRole("dialog", { name: 'Delete "Kitchen"' });
    await user.click(within(dialog).getByRole("button", { name: "Delete container" }));

    expect(await within(dialog).findByRole("alert")).toHaveTextContent(
      "The container still has content that cannot be moved.",
    );
    expect(screen.getByRole("dialog", { name: 'Delete "Kitchen"' })).toBeInTheDocument();
  });
});

describe("container list actions", () => {
  it("offers only the actions the server allows and edits Home like an ordinary type", async () => {
    await renderSignedIn({
      children: {
        [ids.home]: [
          nodeSummary({
            id: ids.home,
            name: "Home",
            typeName: "Household",
            isSystem: false,
            canEdit: true,
            canMove: false,
            canDelete: false,
            canDuplicate: false,
          }),
          nodeSummary({ id: ids.kitchen, name: "Kitchen", childCount: 1 }),
          nodeSummary({
            id: ids.pantry,
            name: "Pantry",
            typeId: ids.shelfType,
            typeName: "Shelf",
            isSystem: true,
            canEdit: false,
            canMove: true,
            canDelete: true,
            canDuplicate: true,
          }),
        ],
      },
    });

    const containers = await screen.findByRole("region", { name: "Containers" });

    expect(within(containers).getByRole("button", { name: "Edit Home" })).toBeInTheDocument();
    expect(
      within(containers).queryByRole("button", { name: "Duplicate Home" }),
    ).not.toBeInTheDocument();
    expect(
      within(containers).queryByRole("button", { name: "Move Home" }),
    ).not.toBeInTheDocument();
    expect(
      within(containers).queryByRole("button", { name: "Delete Home" }),
    ).not.toBeInTheDocument();

    expect(within(containers).getByRole("button", { name: "Edit Kitchen" })).toBeInTheDocument();
    expect(
      within(containers).getByRole("button", { name: "Duplicate Kitchen" }),
    ).toBeInTheDocument();
    expect(within(containers).getByRole("button", { name: "Move Kitchen" })).toBeInTheDocument();
    expect(within(containers).getByRole("button", { name: "Delete Kitchen" })).toBeInTheDocument();

    expect(
      within(containers).queryByRole("button", { name: "Edit Pantry" }),
    ).not.toBeInTheDocument();
    expect(
      within(containers).queryByRole("button", { name: "Duplicate Pantry" }),
    ).not.toBeInTheDocument();
    expect(
      within(containers).queryByRole("button", { name: "Move Pantry" }),
    ).not.toBeInTheDocument();
    expect(
      within(containers).queryByRole("button", { name: "Delete Pantry" }),
    ).not.toBeInTheDocument();
  });
});
