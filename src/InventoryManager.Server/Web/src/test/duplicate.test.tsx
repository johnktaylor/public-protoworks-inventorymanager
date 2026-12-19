import { act, render, screen, waitFor, within } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { describe, expect, it, vi } from "vitest";
import { AttachmentPanel } from "../features/items/AttachmentPanel";
import {
  attachmentItem,
  attachmentMetadata,
  foodItem,
  ids,
  listItem,
  nodeDetails,
  nodeSummary,
  noteItem,
} from "./mocks/fixtures";
import { deferred, problem } from "./mocks/http";
import { server } from "./mocks/server";
import { countRequests } from "./mocks/workspace";
import { renderSignedIn, waitForContainerPicker, waitForEnabled } from "./helpers/renderApp";

function optionLabels(select: HTMLElement): string[] {
  return within(select)
    .getAllByRole("option")
    .map((option) => (option.textContent ?? "").replace(/\u00a0/g, "").trim());
}

describe("duplicate visibility", () => {
  it("shows Duplicate on ordinary containers and items (including Note, List, and Attachment), and hides it on system or non-duplicable containers", async () => {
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
          nodeSummary({
            id: ids.unallocated,
            name: "Unallocated",
            typeName: "Unallocated",
            isSystem: true,
            canEdit: false,
            canMove: false,
            canDelete: false,
            canDuplicate: false,
          }),
          nodeSummary({
            id: ids.pantry,
            name: "System Override",
            typeId: ids.shelfType,
            typeName: "Shelf",
            isSystem: true,
            canEdit: false,
            canMove: true,
            canDelete: true,
            canDuplicate: true,
          }),
          nodeSummary({ id: ids.kitchen, name: "Kitchen", childCount: 1 }),
          foodItem(),
          noteItem(),
          listItem(),
          attachmentItem(),
        ],
      },
    });

    const containers = await screen.findByRole("region", { name: "Containers" });
    expect(
      within(containers).queryByRole("button", { name: "Duplicate Home" }),
    ).not.toBeInTheDocument();
    expect(
      within(containers).queryByRole("button", { name: "Duplicate Unallocated" }),
    ).not.toBeInTheDocument();
    expect(
      within(containers).queryByRole("button", { name: "Duplicate System Override" }),
    ).not.toBeInTheDocument();
    expect(
      within(containers).getByRole("button", { name: "Duplicate Kitchen" }),
    ).toBeInTheDocument();

    const items = screen.getByRole("region", { name: "Items" });
    expect(within(items).getByRole("button", { name: "Duplicate Beans" })).toBeInTheDocument();
    expect(
      within(items).getByRole("button", { name: "Duplicate Gate code" }),
    ).toBeInTheDocument();
    expect(within(items).getByRole("button", { name: "Duplicate Shopping" })).toBeInTheDocument();
    expect(
      within(items).getByRole("button", { name: "Duplicate Backup.pdf" }),
    ).toBeInTheDocument();
  });
});

describe("duplicating containers and items", () => {
  it("duplicates a container, refreshes the list and container picker, and shows a status notice", async () => {
    const log: string[] = [];
    const user = await renderSignedIn({
      log,
      children: { [ids.home]: [nodeSummary()] },
    });

    const picker = await waitForContainerPicker(user);
    expect(optionLabels(picker)).toEqual(["Home", "Kitchen", "Pantry", "Unallocated"]);

    await user.click(await waitForEnabled("Duplicate Kitchen"));

    expect(await screen.findByText('"Kitchen" duplicated.')).toBeInTheDocument();
    await waitFor(() => {
      const containersRegion = screen.getByRole("region", { name: "Containers" });
      expect(within(containersRegion).getByText("Kitchen")).toBeInTheDocument();
      expect(within(containersRegion).getByText("Kitchen (copy)")).toBeInTheDocument();
      expect(optionLabels(picker)).toContain("Kitchen (copy)");
    });
    expect(countRequests(log, `POST /api/containers/${ids.kitchen}/duplicate`)).toBe(1);
    expect(countRequests(log, "GET /api/containers")).toBeGreaterThanOrEqual(2);
    expect(
      countRequests(log, `GET /api/containers/${ids.home}/children-view`),
    ).toBeGreaterThanOrEqual(2);
  });

  it("duplicates ordinary, Note, List, and Attachment items from ItemList and refreshes the list", async () => {
    const log: string[] = [];
    const user = await renderSignedIn({
      log,
      children: {
        [ids.home]: [foodItem(), noteItem(), listItem(), attachmentItem()],
      },
    });

    await user.click(await waitForEnabled("Duplicate Beans"));
    expect(await screen.findByText('"Beans" duplicated.')).toBeInTheDocument();
    const itemsRegion = screen.getByRole("region", { name: "Items" });
    await waitFor(() => {
      expect(within(itemsRegion).getAllByText("Beans")).toHaveLength(2);
      expect(within(itemsRegion).getAllByRole("button", { name: "Duplicate Beans" })).toHaveLength(2);
    });

    await user.click(await waitForEnabled("Duplicate Gate code"));
    expect(await screen.findByText('"Gate code" duplicated.')).toBeInTheDocument();
    await waitFor(() => {
      expect(within(itemsRegion).getAllByText("Gate code")).toHaveLength(2);
      expect(within(itemsRegion).getAllByRole("button", { name: "Duplicate Gate code" })).toHaveLength(2);
    });

    await user.click(await waitForEnabled("Duplicate Shopping"));
    expect(await screen.findByText('"Shopping" duplicated.')).toBeInTheDocument();
    await waitFor(() => {
      expect(within(itemsRegion).getAllByText("Shopping")).toHaveLength(2);
      expect(within(itemsRegion).getAllByRole("button", { name: "Duplicate Shopping" })).toHaveLength(2);
    });

    await user.click(await waitForEnabled("Duplicate Backup.pdf"));
    expect(await screen.findByText('"Backup.pdf" duplicated.')).toBeInTheDocument();
    await waitFor(() => {
      expect(within(itemsRegion).getAllByText("Backup.pdf")).toHaveLength(2);
      expect(within(itemsRegion).getAllByRole("button", { name: "Duplicate Backup.pdf" })).toHaveLength(2);
    });

    expect(countRequests(log, `POST /api/items/${ids.beans}/duplicate`)).toBe(1);
    expect(countRequests(log, `POST /api/items/${ids.note}/duplicate`)).toBe(1);
    expect(countRequests(log, `POST /api/items/${ids.shoppingList}/duplicate`)).toBe(1);
    expect(countRequests(log, `POST /api/items/${ids.attachment}/duplicate`)).toBe(1);
  });

  it("duplicates an Attachment item from AttachmentPanel, closes the dialog, and refreshes the list", async () => {
    const log: string[] = [];
    const user = await renderSignedIn({
      log,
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
              quantity: null,
              attachment: attachmentMetadata(),
            }),
          ),
        ),
      ],
    });

    await user.click(await waitForEnabled("Details Backup.pdf"));
    const dialog = screen.getByRole("dialog", { name: 'Attachment "Backup.pdf"' });
    await user.click(within(dialog).getByRole("button", { name: "Duplicate" }));

    expect(screen.queryByRole("dialog", { name: 'Attachment "Backup.pdf"' })).not.toBeInTheDocument();
    expect(await screen.findByText('"Backup.pdf" duplicated.')).toBeInTheDocument();
    const itemsRegion = screen.getByRole("region", { name: "Items" });
    await waitFor(() => {
      expect(within(itemsRegion).getAllByText("Backup.pdf")).toHaveLength(2);
      expect(within(itemsRegion).getAllByRole("button", { name: "Duplicate Backup.pdf" })).toHaveLength(2);
    });
    expect(countRequests(log, `POST /api/items/${ids.attachment}/duplicate`)).toBe(1);
  });
});

describe("in-flight state and error recovery", () => {
  it("disables all Duplicate buttons, shows Duplicating…, and ignores double-clicks while in flight", async () => {
    const pending = deferred<void>();
    let duplicateCalls = 0;
    const user = await renderSignedIn({
      children: { [ids.home]: [nodeSummary(), foodItem()] },
      handlers: [
        http.post("/api/containers/:containerId/duplicate", async () => {
          duplicateCalls += 1;
          await pending.promise;
          return HttpResponse.json({ id: ids.garage }, { status: 201 });
        }),
      ],
    });

    const duplicateKitchen = await waitForEnabled("Duplicate Kitchen");
    const duplicateBeans = await waitForEnabled("Duplicate Beans");

    try {
      await user.click(duplicateKitchen);

      expect(duplicateKitchen).toHaveTextContent("Duplicating…");
      expect(duplicateKitchen).toHaveAttribute("aria-busy", "true");
      expect(duplicateKitchen).toBeDisabled();
      expect(duplicateBeans).toBeDisabled();

      await user.click(duplicateKitchen);
      await user.click(duplicateBeans);
      expect(duplicateCalls).toBe(1);
    } finally {
      act(() => {
        pending.resolve(undefined);
      });
    }

    expect(await screen.findByText('"Kitchen" duplicated.')).toBeInTheDocument();
    await waitFor(() => {
      expect(duplicateKitchen).toBeEnabled();
      expect(duplicateBeans).toBeEnabled();
    });
    expect(duplicateKitchen).toHaveTextContent("Duplicate");
    expect(duplicateKitchen).not.toHaveAttribute("aria-busy");
  });

  it("shows Duplicating… and disables the button inside AttachmentPanel when isDuplicating is true", () => {
    render(
      <AttachmentPanel
        details={nodeDetails({
          id: ids.attachment,
          kind: "Item",
          name: "Backup.pdf",
          typeId: ids.attachmentType,
          typeName: "Attachment",
          itemKind: "Attachment",
          attachment: attachmentMetadata(),
        })}
        isDuplicating
        onDuplicate={vi.fn()}
        onMove={vi.fn()}
        onDelete={vi.fn()}
      />,
    );

    const button = screen.getByRole("button", { name: "Duplicating…" });
    expect(button).toBeDisabled();
    expect(button).toHaveAttribute("aria-busy", "true");
  });

  it("disables AttachmentPanel Duplicate when another node's duplicate is in flight via Workspace", async () => {
    const pending = deferred<void>();
    let itemDuplicateCalls = 0;
    const user = await renderSignedIn({
      children: { [ids.home]: [nodeSummary(), attachmentItem()] },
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
              quantity: null,
              attachment: attachmentMetadata(),
            }),
          ),
        ),
        http.post("/api/containers/:containerId/duplicate", async () => {
          await pending.promise;
          return HttpResponse.json({ id: ids.garage }, { status: 201 });
        }),
        http.post("/api/items/:itemId/duplicate", () => {
          itemDuplicateCalls += 1;
          return HttpResponse.json({ id: ids.torch }, { status: 201 });
        }),
      ],
    });

    const duplicateKitchen = await waitForEnabled("Duplicate Kitchen");
    try {
      await user.click(duplicateKitchen);
      expect(duplicateKitchen).toHaveTextContent("Duplicating…");

      await user.click(await waitForEnabled("Details Backup.pdf"));
      const dialog = screen.getByRole("dialog", { name: 'Attachment "Backup.pdf"' });
      const panelDuplicate = within(dialog).getByRole("button", { name: "Duplicate" });
      expect(panelDuplicate).toBeDisabled();
      expect(panelDuplicate).not.toHaveAttribute("aria-busy");

      await user.click(panelDuplicate);
      expect(itemDuplicateCalls).toBe(0);
    } finally {
      act(() => {
        pending.resolve(undefined);
      });
    }

    expect(await screen.findByText('"Kitchen" duplicated.')).toBeInTheDocument();
  });

  it("surfaces 400 and 404 server errors in ErrorNotice, allows dismissing, and recovers on retry", async () => {
    let failMode: "400" | "404" | "ok" = "400";
    const user = await renderSignedIn({
      children: { [ids.home]: [foodItem()] },
      handlers: [
        http.post("/api/items/:itemId/duplicate", () => {
          if (failMode === "400") {
            return problem(400, "Container already has 50 attachments.");
          }
          if (failMode === "404") {
            return problem(404, "The item was not found.");
          }
          return HttpResponse.json({ id: ids.torch }, { status: 201 });
        }),
      ],
    });

    await user.click(await waitForEnabled("Duplicate Beans"));
    const alert400 = await screen.findByRole("alert");
    expect(alert400).toHaveTextContent("Container already has 50 attachments.");
    expect(screen.queryByText('"Beans" duplicated.')).not.toBeInTheDocument();

    await user.click(within(alert400).getByRole("button", { name: "Dismiss" }));
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();

    failMode = "404";
    await user.click(await waitForEnabled("Duplicate Beans"));
    expect(await screen.findByRole("alert")).toHaveTextContent("The item was not found.");

    failMode = "ok";
    await user.click(await waitForEnabled("Duplicate Beans"));
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    expect(await screen.findByText('"Beans" duplicated.')).toBeInTheDocument();
  });

  it("surfaces network failures in ErrorNotice and recovers when dismissed or retried", async () => {
    const user = await renderSignedIn({
      children: { [ids.home]: [nodeSummary()] },
    });

    server.use(
      http.post("/api/containers/:containerId/duplicate", () => HttpResponse.error(), {
        once: true,
      }),
    );

    await user.click(await waitForEnabled("Duplicate Kitchen"));

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent(
      "Cannot reach the server. Check your connection and try again.",
    );

    await user.click(within(alert).getByRole("button", { name: "Dismiss" }));
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();

    await user.click(await waitForEnabled("Duplicate Kitchen"));
    expect(await screen.findByText('"Kitchen" duplicated.')).toBeInTheDocument();
  });

  it("clears duplicateError when switching containers", async () => {
    const user = await renderSignedIn({
      children: { [ids.home]: [nodeSummary(), foodItem()] },
      handlers: [
        http.post("/api/items/:itemId/duplicate", () =>
          problem(400, "Cannot duplicate item."),
        ),
      ],
    });

    await user.click(await waitForEnabled("Duplicate Beans"));
    expect(await screen.findByRole("alert")).toHaveTextContent("Cannot duplicate item.");

    const picker = await waitForContainerPicker(user);
    await user.selectOptions(picker, ids.kitchen);

    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });
});

describe("duplicate accessibility and keyboard navigation", () => {
  it("exposes accessible Duplicate <name> labels and can be reached and activated by keyboard", async () => {
    const user = await renderSignedIn({
      children: { [ids.home]: [nodeSummary(), foodItem()] },
    });

    const duplicateKitchen = await waitForEnabled("Duplicate Kitchen");
    const duplicateBeans = await waitForEnabled("Duplicate Beans");

    expect(duplicateKitchen).toHaveAccessibleName("Duplicate Kitchen");
    expect(duplicateBeans).toHaveAccessibleName("Duplicate Beans");

    duplicateKitchen.focus();
    expect(duplicateKitchen).toHaveFocus();
    await user.keyboard("{Enter}");
    expect(await screen.findByText('"Kitchen" duplicated.')).toBeInTheDocument();

    // Tab forward from Beans's Edit button to Duplicate to confirm keyboard reachability.
    const editBeans = await waitForEnabled("Edit Beans");
    editBeans.focus();
    await user.tab();
    expect(duplicateBeans).toHaveFocus();
    await user.keyboard(" ");
    expect(await screen.findByText('"Beans" duplicated.')).toBeInTheDocument();
  });
});
