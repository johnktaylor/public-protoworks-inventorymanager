import { fireEvent, render, screen, within } from "@testing-library/react";
import type { UserEvent } from "@testing-library/user-event";
import { HttpResponse, http } from "msw";
import type { HttpHandler } from "msw";
import { useState } from "react";
import { describe, expect, it } from "vitest";
import { ListEntriesEditor } from "../features/items/ListEntriesEditor";
import type { ListEntryDraft } from "../features/items/itemContentLimits";
import {
  attachmentItem,
  attachmentMetadata,
  brandField,
  fieldValueView,
  foodItem,
  ids,
  itemNotesField,
  nodeDetails,
  nodeSummary,
  weightField,
} from "./mocks/fixtures";
import { noContent, problem } from "./mocks/http";
import { server } from "./mocks/server";
import { renderSignedIn, waitForEnabled } from "./helpers/renderApp";

async function openNewItem(user: UserEvent): Promise<HTMLElement> {
  await user.click(await waitForEnabled("New item"));
  return screen.getByRole("dialog", { name: "New item" });
}

function chooseItemType(
  user: UserEvent,
  dialog: HTMLElement,
  typeId: string,
): Promise<void> {
  return user.selectOptions(
    within(dialog).getByRole("combobox", { name: "Item type" }),
    typeId,
  );
}

const beansDetails = nodeDetails({
  id: ids.beans,
  kind: "Item",
  name: "Beans",
  typeId: ids.foodType,
  typeName: "Canned Food",
  parentContainerId: ids.home,
  itemKind: "Food",
  quantity: 4,
  expiryDate: "2027-01-31",
  updatedAt: "2026-02-01T12:00:00.000Z",
  fieldValues: [
    fieldValueView(brandField(), { textValue: "Acme" }),
    fieldValueView(weightField(), { numberValue: 400 }),
    fieldValueView(itemNotesField(), { textValue: "Pantry" }),
  ],
});

const foodDetailsWithHiddenMaintenance = nodeDetails({
  ...beansDetails,
  maintenanceDate: "2026-12-01",
});

const torchDetails = nodeDetails({
  id: ids.torch,
  kind: "Item",
  name: "Torch",
  typeId: ids.equipmentType,
  typeName: "Lighting",
  parentContainerId: ids.home,
  itemKind: "Equipment",
  quantity: 1,
  expiryDate: "2027-01-31",
  maintenanceDate: "2026-12-01",
  updatedAt: "2026-02-01T12:00:00.000Z",
  fieldValues: [],
});

function torchSummary() {
  return nodeSummary({
    id: ids.torch,
    kind: "Item",
    name: "Torch",
    typeId: ids.equipmentType,
    typeName: "Lighting",
    parentContainerId: ids.home,
    itemKind: "Equipment",
    quantity: 1,
    expiryDate: "2027-01-31",
    maintenanceDate: "2026-12-01",
  });
}

async function openBeansEditor(
  user: UserEvent,
  handlers: HttpHandler[] = [],
): Promise<HTMLElement> {
  return openItemEditor(user, beansDetails, "Edit Beans", handlers);
}

async function openItemEditor(
  user: UserEvent,
  details: ReturnType<typeof nodeDetails>,
  editButtonName: string,
  handlers: HttpHandler[] = [],
): Promise<HTMLElement> {
  server.use(
    http.get("/api/nodes/:nodeId", () => HttpResponse.json(details)),
    ...handlers,
  );
  await user.click(await waitForEnabled(editButtonName));
  const dialog = screen.getByRole("dialog", { name: "Edit item" });
  await within(dialog).findByRole("textbox", { name: "Name" });
  return dialog;
}

describe("item create", () => {
  it("shows quantity and expiry for food and sends exactly the documented body", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      handlers: [
        http.post("/api/items", async ({ request }) => {
          sent.push(await request.json());
          return HttpResponse.json({ id: ids.beans }, { status: 201 });
        }),
      ],
    });
    const dialog = await openNewItem(user);

    expect(within(dialog).getByRole("spinbutton", { name: "Quantity" })).toHaveValue(1);
    expect(within(dialog).getByLabelText(/^Expiry date/)).toBeInTheDocument();
    expect(within(dialog).queryByLabelText(/^Maintenance date/)).not.toBeInTheDocument();
    expect(within(dialog).queryByRole("option", { name: "Attachment" })).not.toBeInTheDocument();

    const name = within(dialog).getByRole("textbox", { name: "Name" });
    await user.type(name, "Beans");
    const quantity = within(dialog).getByRole("spinbutton", { name: "Quantity" });
    await user.clear(quantity);
    await user.type(quantity, "3");
    fireEvent.change(within(dialog).getByLabelText(/^Expiry date/), {
      target: { value: "2027-01-31" },
    });
    await user.type(within(dialog).getByRole("textbox", { name: "Brand" }), "Acme");
    await user.click(within(dialog).getByRole("button", { name: "Create item" }));

    expect(sent).toEqual([
      {
        name: "Beans",
        itemTypeId: ids.foodType,
        containerId: ids.home,
        quantity: 3,
        expiryDate: "2027-01-31",
        maintenanceDate: null,
        fieldValues: [
          { fieldDefinitionId: ids.brandField, textValue: "Acme" },
          { fieldDefinitionId: ids.weightField, numberValue: null },
          { fieldDefinitionId: ids.itemNotesField, textValue: null },
        ],
      },
    ]);
    expect(await screen.findByText('Item "Beans" created.')).toBeInTheDocument();
  });

  it("shows a maintenance date instead of an expiry date for equipment", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      handlers: [
        http.post("/api/items", async ({ request }) => {
          sent.push(await request.json());
          return HttpResponse.json({ id: ids.torch }, { status: 201 });
        }),
      ],
    });
    const dialog = await openNewItem(user);

    await chooseItemType(user, dialog, ids.equipmentType);

    expect(within(dialog).queryByLabelText(/^Expiry date/)).not.toBeInTheDocument();
    expect(within(dialog).getByLabelText(/^Maintenance date/)).toBeInTheDocument();

    await user.type(within(dialog).getByRole("textbox", { name: "Name" }), "Torch");
    fireEvent.change(within(dialog).getByLabelText(/^Maintenance date/), {
      target: { value: "2027-06-01" },
    });
    await user.click(within(dialog).getByRole("button", { name: "Create item" }));

    expect(sent).toEqual([
      {
        name: "Torch",
        itemTypeId: ids.equipmentType,
        containerId: ids.home,
        quantity: 1,
        expiryDate: null,
        maintenanceDate: "2027-06-01",
        fieldValues: [],
      },
    ]);
  });

  it("shows a note textarea and sends the note text", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      handlers: [
        http.post("/api/items", async ({ request }) => {
          sent.push(await request.json());
          return HttpResponse.json({ id: ids.note }, { status: 201 });
        }),
      ],
    });
    const dialog = await openNewItem(user);

    await chooseItemType(user, dialog, ids.noteType);

    expect(within(dialog).queryByRole("spinbutton", { name: "Quantity" })).not.toBeInTheDocument();
    expect(within(dialog).queryByLabelText(/^Expiry date/)).not.toBeInTheDocument();
    expect(within(dialog).queryByLabelText(/^Maintenance date/)).not.toBeInTheDocument();

    await user.type(within(dialog).getByRole("textbox", { name: "Name" }), "Gate code");
    await user.type(
      within(dialog).getByRole("textbox", { name: "Note text" }),
      "The spare key is in the shed.",
    );
    await user.click(within(dialog).getByRole("button", { name: "Create item" }));

    expect(sent).toEqual([
      {
        name: "Gate code",
        itemTypeId: ids.noteType,
        containerId: ids.home,
        quantity: 0,
        expiryDate: null,
        maintenanceDate: null,
        fieldValues: [],
        noteText: "The spare key is in the shed.",
      },
    ]);
  });

  it("adds, checks, and reorders list entries, sending them in display order", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      handlers: [
        http.post("/api/items", async ({ request }) => {
          sent.push(await request.json());
          return HttpResponse.json({ id: ids.shoppingList }, { status: 201 });
        }),
      ],
    });
    const dialog = await openNewItem(user);

    await chooseItemType(user, dialog, ids.listType);
    await user.type(within(dialog).getByRole("textbox", { name: "Name" }), "Shopping");
    await user.click(within(dialog).getByRole("button", { name: "Add entry" }));
    await user.click(within(dialog).getByRole("button", { name: "Add entry" }));
    await user.type(within(dialog).getByRole("textbox", { name: "Entry 1 text" }), "Milk");
    await user.type(within(dialog).getByRole("textbox", { name: "Entry 2 text" }), "Bread");
    await user.click(within(dialog).getByRole("checkbox", { name: "Entry 1 is done" }));
    await user.click(within(dialog).getByRole("button", { name: "Move entry 2 up" }));
    await user.click(within(dialog).getByRole("button", { name: "Create item" }));

    expect(sent).toEqual([
      {
        name: "Shopping",
        itemTypeId: ids.listType,
        containerId: ids.home,
        quantity: 0,
        expiryDate: null,
        maintenanceDate: null,
        fieldValues: [],
        listEntries: [
          { text: "Bread", isChecked: false },
          { text: "Milk", isChecked: true },
        ],
      },
    ]);
  });

  it("removes a list entry before saving", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      handlers: [
        http.post("/api/items", async ({ request }) => {
          sent.push(await request.json());
          return HttpResponse.json({ id: ids.shoppingList }, { status: 201 });
        }),
      ],
    });
    const dialog = await openNewItem(user);

    await chooseItemType(user, dialog, ids.listType);
    await user.type(within(dialog).getByRole("textbox", { name: "Name" }), "Shopping");
    await user.click(within(dialog).getByRole("button", { name: "Add entry" }));
    await user.click(within(dialog).getByRole("button", { name: "Add entry" }));
    await user.type(within(dialog).getByRole("textbox", { name: "Entry 1 text" }), "Milk");
    await user.type(within(dialog).getByRole("textbox", { name: "Entry 2 text" }), "Bread");
    await user.click(within(dialog).getByRole("button", { name: "Remove entry 1" }));
    await user.click(within(dialog).getByRole("button", { name: "Create item" }));

    expect(sent).toEqual([
      {
        name: "Shopping",
        itemTypeId: ids.listType,
        containerId: ids.home,
        quantity: 0,
        expiryDate: null,
        maintenanceDate: null,
        fieldValues: [],
        listEntries: [{ text: "Bread", isChecked: false }],
      },
    ]);
  });

  it("refuses to save a list with a blank entry", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      handlers: [
        http.post("/api/items", async ({ request }) => {
          sent.push(await request.json());
          return HttpResponse.json({ id: ids.shoppingList }, { status: 201 });
        }),
      ],
    });
    const dialog = await openNewItem(user);

    await chooseItemType(user, dialog, ids.listType);
    await user.type(within(dialog).getByRole("textbox", { name: "Name" }), "Shopping");
    await user.click(within(dialog).getByRole("button", { name: "Add entry" }));
    await user.click(within(dialog).getByRole("button", { name: "Create item" }));

    expect(within(dialog).getByText("Entry text is required.")).toBeInTheDocument();
    expect(sent).toEqual([]);
  });

  it("stops adding entries at the 200-entry limit", () => {
    function Harness() {
      const [entries, setEntries] = useState<ListEntryDraft[]>(() =>
        Array.from({ length: 200 }, (_, index) => ({
          key: `entry-${index}`,
          id: null,
          text: `Entry ${index + 1}`,
          isChecked: false,
        })),
      );
      return (
        <ListEntriesEditor
          entries={entries}
          errors={{}}
          onChange={setEntries}
          createEntry={() => ({ key: "unused", id: null, text: "", isChecked: false })}
        />
      );
    }

    render(<Harness />);

    expect(screen.getAllByRole("textbox")).toHaveLength(200);
    expect(screen.getByRole("button", { name: "Add entry" })).toBeDisabled();
    expect(screen.getByText(/at most 200 entries/)).toBeInTheDocument();
  });
});

describe("attachment items", () => {
  it("shows metadata only and offers move and delete but no upload or download", async () => {
    const metadata = attachmentMetadata();
    const user = await renderSignedIn({ children: { [ids.home]: [attachmentItem()] } });
    server.use(
      http.get("/api/nodes/:nodeId", () =>
        HttpResponse.json(
          nodeDetails({
            id: ids.attachment,
            kind: "Item",
            name: "Backup.pdf",
            typeId: ids.attachmentType,
            typeName: "Attachment",
            parentContainerId: ids.home,
            itemKind: "Attachment",
            quantity: null,
            attachment: metadata,
          }),
        ),
      ),
    );

    await user.click(await waitForEnabled("Details Backup.pdf"));
    const dialog = screen.getByRole("dialog", { name: 'Attachment "Backup.pdf"' });

    expect(within(dialog).getByText(metadata.fileName)).toBeInTheDocument();
    expect(within(dialog).getByText(metadata.contentType ?? "")).toBeInTheDocument();
    expect(within(dialog).getByText("2.0 KiB")).toBeInTheDocument();
    expect(within(dialog).getByText(metadata.sha256)).toBeInTheDocument();
    expect(
      within(dialog).getByText(/Uploading, downloading, and replacing attachments/),
    ).toBeInTheDocument();
    expect(within(dialog).queryAllByRole("textbox")).toHaveLength(0);
    expect(
      within(dialog).queryByRole("button", { name: /upload|download|choose file|save as/i }),
    ).not.toBeInTheDocument();

    await user.click(within(dialog).getByRole("button", { name: "Move" }));

    expect(screen.getByRole("dialog", { name: 'Move "Backup.pdf"' })).toBeInTheDocument();
  });

  it("deletes an attachment item only after confirmation", async () => {
    const deleted: string[] = [];
    const user = await renderSignedIn({
      children: { [ids.home]: [attachmentItem()] },
      handlers: [
        http.get("/api/nodes/:nodeId", () =>
          HttpResponse.json(
            nodeDetails({
              id: ids.attachment,
              kind: "Item",
              name: "Backup.pdf",
              typeId: ids.attachmentType,
              typeName: "Attachment",
              parentContainerId: ids.home,
              itemKind: "Attachment",
              attachment: attachmentMetadata(),
            }),
          ),
        ),
        http.delete("/api/items/:itemId", ({ params }) => {
          deleted.push(String(params.itemId));
          return noContent();
        }),
      ],
    });

    await user.click(await waitForEnabled("Details Backup.pdf"));
    await user.click(
      within(screen.getByRole("dialog", { name: 'Attachment "Backup.pdf"' })).getByRole(
        "button",
        { name: "Delete" },
      ),
    );
    const confirm = screen.getByRole("dialog", { name: 'Delete "Backup.pdf"' });

    expect(deleted).toEqual([]);
    await user.click(within(confirm).getByRole("button", { name: "Delete item" }));

    expect(deleted).toEqual([ids.attachment]);
    expect(await screen.findByText('Deleted "Backup.pdf".')).toBeInTheDocument();
  });
});

describe("item edit", () => {
  it("sends the edited body with the expected timestamp", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({ children: { [ids.home]: [foodItem()] } });
    const dialog = await openBeansEditor(user, [
      http.put("/api/items/:itemId", async ({ request }) => {
        sent.push(await request.json());
        return noContent();
      }),
    ]);

    const name = within(dialog).getByRole("textbox", { name: "Name" });
    await user.clear(name);
    await user.type(name, "Black Beans");
    const quantity = within(dialog).getByRole("spinbutton", { name: "Quantity" });
    await user.clear(quantity);
    await user.type(quantity, "5");
    await user.click(within(dialog).getByRole("button", { name: "Save changes" }));

    expect(sent).toEqual([
      {
        name: "Black Beans",
        itemTypeId: ids.foodType,
        containerId: ids.home,
        quantity: 5,
        expiryDate: "2027-01-31",
        maintenanceDate: null,
        fieldValues: [
          { fieldDefinitionId: ids.brandField, textValue: "Acme" },
          { fieldDefinitionId: ids.weightField, numberValue: 400 },
          { fieldDefinitionId: ids.itemNotesField, textValue: "Pantry" },
        ],
        expectedUpdatedAt: "2026-02-01T12:00:00.000Z",
      },
    ]);
    expect(await screen.findByText('Item "Black Beans" updated.')).toBeInTheDocument();
  });

  it("keeps the stored entry ids when a list entry is edited", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      children: {
        [ids.home]: [
          nodeSummary({
            id: ids.shoppingList,
            kind: "Item",
            name: "Shopping",
            typeId: ids.listType,
            typeName: "List",
            parentContainerId: ids.home,
            itemKind: "List",
            quantity: null,
            expiryDate: null,
          }),
        ],
      },
      handlers: [
        http.get("/api/nodes/:nodeId", () =>
          HttpResponse.json(
            nodeDetails({
              id: ids.shoppingList,
              kind: "Item",
              name: "Shopping",
              typeId: ids.listType,
              typeName: "List",
              parentContainerId: ids.home,
              itemKind: "List",
              quantity: null,
              expiryDate: null,
              updatedAt: "2026-02-01T12:00:00.000Z",
              listEntries: [{ id: "entry-1", text: "Milk", isChecked: true }],
            }),
          ),
        ),
        http.put("/api/items/:itemId", async ({ request }) => {
          sent.push(await request.json());
          return noContent();
        }),
      ],
    });

    await user.click(await waitForEnabled("Edit Shopping"));
    const dialog = screen.getByRole("dialog", { name: "Edit item" });
    const entry = await within(dialog).findByRole("textbox", { name: "Entry 1 text" });
    await user.clear(entry);
    await user.type(entry, "Oat milk");
    await user.click(within(dialog).getByRole("button", { name: "Save changes" }));

    expect(sent).toEqual([
      {
        name: "Shopping",
        itemTypeId: ids.listType,
        containerId: ids.home,
        quantity: 0,
        expiryDate: null,
        maintenanceDate: null,
        fieldValues: [],
        listEntries: [{ id: "entry-1", text: "Oat milk", isChecked: true }],
        expectedUpdatedAt: "2026-02-01T12:00:00.000Z",
      },
    ]);
  });

  it("surfaces a 409 concurrency conflict and keeps the editor open", async () => {
    const user = await renderSignedIn({ children: { [ids.home]: [foodItem()] } });
    const dialog = await openBeansEditor(user, [
      http.put("/api/items/:itemId", () =>
        problem(
          409,
          "The item was changed by another session. Refresh and try again.",
          "Conflict",
        ),
      ),
    ]);

    await user.click(within(dialog).getByRole("button", { name: "Save changes" }));

    expect(await within(dialog).findByRole("alert")).toHaveTextContent(
      "The item was changed by another session. Refresh and try again.",
    );
    expect(screen.getByRole("dialog", { name: "Edit item" })).toBeInTheDocument();
  });

  it("sends a hidden maintenance date unchanged when a food item is saved", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      children: { [ids.home]: [foodItem({ maintenanceDate: "2026-12-01" })] },
    });
    const dialog = await openItemEditor(user, foodDetailsWithHiddenMaintenance, "Edit Beans", [
      http.put("/api/items/:itemId", async ({ request }) => {
        sent.push(await request.json());
        return noContent();
      }),
    ]);

    expect(within(dialog).queryByLabelText(/^Maintenance date/)).not.toBeInTheDocument();
    await user.click(within(dialog).getByRole("button", { name: "Save changes" }));

    expect(sent).toEqual([
      {
        name: "Beans",
        itemTypeId: ids.foodType,
        containerId: ids.home,
        quantity: 4,
        expiryDate: "2027-01-31",
        maintenanceDate: "2026-12-01",
        fieldValues: [
          { fieldDefinitionId: ids.brandField, textValue: "Acme" },
          { fieldDefinitionId: ids.weightField, numberValue: 400 },
          { fieldDefinitionId: ids.itemNotesField, textValue: "Pantry" },
        ],
        expectedUpdatedAt: "2026-02-01T12:00:00.000Z",
      },
    ]);
  });

  it("clears only the visible expiry date and keeps the hidden maintenance date", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      children: { [ids.home]: [foodItem({ maintenanceDate: "2026-12-01" })] },
    });
    const dialog = await openItemEditor(user, foodDetailsWithHiddenMaintenance, "Edit Beans", [
      http.put("/api/items/:itemId", async ({ request }) => {
        sent.push(await request.json());
        return noContent();
      }),
    ]);

    fireEvent.change(within(dialog).getByLabelText(/^Expiry date/), { target: { value: "" } });
    await user.click(within(dialog).getByRole("button", { name: "Save changes" }));

    expect(sent).toEqual([
      {
        name: "Beans",
        itemTypeId: ids.foodType,
        containerId: ids.home,
        quantity: 4,
        expiryDate: null,
        maintenanceDate: "2026-12-01",
        fieldValues: [
          { fieldDefinitionId: ids.brandField, textValue: "Acme" },
          { fieldDefinitionId: ids.weightField, numberValue: 400 },
          { fieldDefinitionId: ids.itemNotesField, textValue: "Pantry" },
        ],
        expectedUpdatedAt: "2026-02-01T12:00:00.000Z",
      },
    ]);
  });

  it("sends a hidden expiry date unchanged when equipment is saved", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({ children: { [ids.home]: [torchSummary()] } });
    const dialog = await openItemEditor(user, torchDetails, "Edit Torch", [
      http.put("/api/items/:itemId", async ({ request }) => {
        sent.push(await request.json());
        return noContent();
      }),
    ]);

    expect(within(dialog).getByLabelText(/^Maintenance date/)).toBeInTheDocument();
    expect(within(dialog).queryByLabelText(/^Expiry date/)).not.toBeInTheDocument();
    await user.click(within(dialog).getByRole("button", { name: "Save changes" }));

    expect(sent).toEqual([
      {
        name: "Torch",
        itemTypeId: ids.equipmentType,
        containerId: ids.home,
        quantity: 1,
        expiryDate: "2027-01-31",
        maintenanceDate: "2026-12-01",
        fieldValues: [],
        expectedUpdatedAt: "2026-02-01T12:00:00.000Z",
      },
    ]);
  });

  it("clears only the visible maintenance date and keeps the hidden expiry date", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({ children: { [ids.home]: [torchSummary()] } });
    const dialog = await openItemEditor(user, torchDetails, "Edit Torch", [
      http.put("/api/items/:itemId", async ({ request }) => {
        sent.push(await request.json());
        return noContent();
      }),
    ]);

    fireEvent.change(within(dialog).getByLabelText(/^Maintenance date/), {
      target: { value: "" },
    });
    await user.click(within(dialog).getByRole("button", { name: "Save changes" }));

    expect(sent).toEqual([
      {
        name: "Torch",
        itemTypeId: ids.equipmentType,
        containerId: ids.home,
        quantity: 1,
        expiryDate: "2027-01-31",
        maintenanceDate: null,
        fieldValues: [],
        expectedUpdatedAt: "2026-02-01T12:00:00.000Z",
      },
    ]);
  });

  it("keeps both dates when the kind changes from food to equipment", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      children: { [ids.home]: [foodItem({ maintenanceDate: "2026-12-01" })] },
    });
    const dialog = await openItemEditor(user, foodDetailsWithHiddenMaintenance, "Edit Beans", [
      http.put("/api/items/:itemId", async ({ request }) => {
        sent.push(await request.json());
        return noContent();
      }),
    ]);

    await chooseItemType(user, dialog, ids.equipmentType);

    expect(within(dialog).getByRole("status")).toHaveTextContent(/different fields/);
    expect(within(dialog).queryByLabelText(/^Expiry date/)).not.toBeInTheDocument();
    expect(within(dialog).getByLabelText(/^Maintenance date/)).toBeInTheDocument();
    await user.click(
      within(dialog).getByRole("checkbox", { name: "Discard values that no longer apply" }),
    );
    await user.click(within(dialog).getByRole("button", { name: "Save changes" }));

    expect(sent).toEqual([
      {
        name: "Beans",
        itemTypeId: ids.equipmentType,
        containerId: ids.home,
        quantity: 4,
        expiryDate: "2027-01-31",
        maintenanceDate: "2026-12-01",
        fieldValues: [],
        confirmTypeChange: true,
        expectedUpdatedAt: "2026-02-01T12:00:00.000Z",
      },
    ]);
  });

  it("keeps stored field values when an item type changes away and back", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({ children: { [ids.home]: [foodItem()] } });
    const dialog = await openBeansEditor(user, [
      http.put("/api/items/:itemId", async ({ request }) => {
        sent.push(await request.json());
        return noContent();
      }),
    ]);
    const save = within(dialog).getByRole("button", { name: "Save changes" });

    await chooseItemType(user, dialog, ids.equipmentType);
    expect(within(dialog).getByRole("status")).toHaveTextContent(/different fields/);
    expect(save).toBeDisabled();

    await chooseItemType(user, dialog, ids.foodType);
    expect(within(dialog).queryByRole("status")).not.toBeInTheDocument();
    expect(save).toBeEnabled();
    expect(within(dialog).getByRole("textbox", { name: "Brand" })).toHaveValue("Acme");
    expect(within(dialog).getByRole("spinbutton", { name: "Net weight" })).toHaveValue(400);
    expect(within(dialog).getByRole("textbox", { name: "Notes" })).toHaveValue("Pantry");

    await user.click(save);

    expect(sent).toEqual([
      {
        name: "Beans",
        itemTypeId: ids.foodType,
        containerId: ids.home,
        quantity: 4,
        expiryDate: "2027-01-31",
        maintenanceDate: null,
        fieldValues: [
          { fieldDefinitionId: ids.brandField, textValue: "Acme" },
          { fieldDefinitionId: ids.weightField, numberValue: 400 },
          { fieldDefinitionId: ids.itemNotesField, textValue: "Pantry" },
        ],
        expectedUpdatedAt: "2026-02-01T12:00:00.000Z",
      },
    ]);
  });

  it("warns when an unchanged item type has a stored value its fields no longer define", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({ children: { [ids.home]: [foodItem()] } });
    const dialog = await openItemEditor(
      user,
      nodeDetails({
        ...beansDetails,
        fieldValues: [
          ...beansDetails.fieldValues,
          {
            fieldDefinitionId: "dead-field-definition",
            name: "Retired",
            fieldType: "String",
            isRequired: false,
            textValue: "old value",
          },
        ],
      }),
      "Edit Beans",
      [
        http.put("/api/items/:itemId", async ({ request }) => {
          sent.push(await request.json());
          return noContent();
        }),
      ],
    );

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
        name: "Beans",
        itemTypeId: ids.foodType,
        containerId: ids.home,
        quantity: 4,
        expiryDate: "2027-01-31",
        maintenanceDate: null,
        fieldValues: [
          { fieldDefinitionId: ids.brandField, textValue: "Acme" },
          { fieldDefinitionId: ids.weightField, numberValue: 400 },
          { fieldDefinitionId: ids.itemNotesField, textValue: "Pantry" },
        ],
        confirmTypeChange: true,
        expectedUpdatedAt: "2026-02-01T12:00:00.000Z",
      },
    ]);
  });

  it("rebases the expected timestamp after a 409 and succeeds on the second save", async () => {
    const rebased = { ...beansDetails, updatedAt: "2026-02-05T08:00:00.000Z" };
    const sent: unknown[] = [];
    let getCalls = 0;
    let putCalls = 0;
    const user = await renderSignedIn({
      children: { [ids.home]: [foodItem()] },
      handlers: [
        http.get("/api/nodes/:nodeId", () => {
          getCalls += 1;
          return HttpResponse.json(getCalls === 1 ? beansDetails : rebased);
        }),
        http.put("/api/items/:itemId", async ({ request }) => {
          sent.push(await request.json());
          putCalls += 1;
          return putCalls === 1
            ? problem(409, "The item was changed by another session.", "Conflict")
            : noContent();
        }),
      ],
    });
    await user.click(await waitForEnabled("Edit Beans"));
    const dialog = screen.getByRole("dialog", { name: "Edit item" });
    await within(dialog).findByRole("textbox", { name: "Name" });

    await user.click(within(dialog).getByRole("button", { name: "Save changes" }));

    expect(await within(dialog).findByRole("alert")).toHaveTextContent(
      /The item was changed by another session\..*saving again will overwrite the newer version/,
    );
    expect(getCalls).toBe(2);

    await user.click(within(dialog).getByRole("button", { name: "Save changes" }));

    expect(await screen.findByText('Item "Beans" updated.')).toBeInTheDocument();
    expect(sent).toHaveLength(2);
    expect((sent[0] as { expectedUpdatedAt: string }).expectedUpdatedAt).toBe(
      "2026-02-01T12:00:00.000Z",
    );
    expect((sent[1] as { expectedUpdatedAt: string }).expectedUpdatedAt).toBe(
      rebased.updatedAt,
    );
  });
});
