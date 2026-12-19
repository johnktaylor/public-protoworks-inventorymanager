import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { HttpResponse, http } from "msw";
import { describe, expect, it, vi } from "vitest";
import { changePassword, getCurrentUser, login, logout } from "../api/authApi";
import { getTypes } from "../api/catalogApi";
import {
  createContainer,
  createItem,
  deleteContainer,
  deleteItem,
  duplicateContainer,
  duplicateItem,
  getContainerChildrenView,
  getContainerPath,
  getContainers,
  getNode,
  moveContainer,
  moveItem,
  updateContainer,
  updateItem,
} from "../api/nodesApi";
import {
  attachmentItem,
  attachmentMetadata,
  currentUser,
  fieldDefinition,
  foodItem,
  ids,
  itemType,
  nodeDetails,
  nodeSummary,
  typeCatalog,
} from "./mocks/fixtures";
import { noContent, problem } from "./mocks/http";
import { server } from "./mocks/server";
import { installWorkspace } from "./mocks/workspace";
import { openHeaderControls, renderApp, renderSignedIn, waitForEnabled } from "./helpers/renderApp";

interface CapturedRequest {
  method: string;
  url: string;
  credentials: string;
  headers: Headers;
}

function captureRequests(): { requests: CapturedRequest[]; stop: () => void } {
  const requests: CapturedRequest[] = [];
  const listener = (event: { request: Request }): void => {
    requests.push({
      method: event.request.method,
      url: event.request.url,
      credentials: event.request.credentials,
      headers: new Headers(event.request.headers),
    });
  };
  server.events.on("request:start", listener);
  return {
    requests,
    stop: () => {
      server.events.removeListener("request:start", listener);
    },
  };
}

const EMPTY_FIELD_VALUES: never[] = [];

describe("request security", () => {
  it("sends the session cookie and JSON headers on every API request", async () => {
    installWorkspace();
    server.use(
      http.get("/api/nodes/:nodeId", () =>
        HttpResponse.json(
          nodeDetails({
            id: ids.kitchen,
            kind: "Container",
            name: "Kitchen",
            typeId: ids.boxType,
            typeName: "Box",
            parentContainerId: ids.home,
          }),
        ),
      ),
      http.post("/api/containers", () => HttpResponse.json({ id: ids.garage }, { status: 201 })),
      http.put("/api/containers/:containerId", () => noContent()),
      http.delete("/api/containers/:containerId", () =>
        HttpResponse.json({
          deletedContainers: 0,
          deletedItems: 0,
          reparentedContainers: 0,
          reparentedItems: 0,
        }),
      ),
      http.post("/api/containers/:containerId/move", () => noContent()),
      http.post("/api/containers/:containerId/duplicate", () =>
        HttpResponse.json({ id: ids.garage }, { status: 201 }),
      ),
      http.post("/api/items", () => HttpResponse.json({ id: ids.beans }, { status: 201 })),
      http.put("/api/items/:itemId", () => noContent()),
      http.delete("/api/items/:itemId", () => noContent()),
      http.post("/api/items/:itemId/move", () => noContent()),
      http.post("/api/items/:itemId/duplicate", () =>
        HttpResponse.json({ id: ids.torch }, { status: 201 }),
      ),
      http.post("/api/auth/login", () => noContent()),
      http.post("/api/auth/logout", () => noContent()),
      http.post("/api/auth/change-password", () => noContent()),
    );
    const fetchSpy = vi.spyOn(globalThis, "fetch");
    const { requests, stop } = captureRequests();

    try {
      await getCurrentUser();
      await getTypes();
      await getContainers();
      await getContainerChildrenView(ids.home);
      await getContainerPath(ids.home);
      await getNode(ids.kitchen);
      await createContainer({
        name: "Garage",
        containerTypeId: ids.boxType,
        parentContainerId: ids.home,
        fieldValues: EMPTY_FIELD_VALUES,
      });
      await updateContainer(ids.kitchen, {
        name: "Kitchen",
        containerTypeId: ids.boxType,
        parentContainerId: ids.home,
        fieldValues: EMPTY_FIELD_VALUES,
      });
      await deleteContainer(ids.kitchen, "cascade");
      await moveContainer(ids.kitchen, ids.unallocated);
      await duplicateContainer(ids.kitchen);
      await createItem({
        name: "Beans",
        itemTypeId: ids.foodType,
        containerId: ids.home,
        quantity: 1,
        expiryDate: null,
        maintenanceDate: null,
        fieldValues: EMPTY_FIELD_VALUES,
      });
      await updateItem(ids.beans, {
        name: "Beans",
        itemTypeId: ids.foodType,
        containerId: ids.home,
        quantity: 1,
        expiryDate: null,
        maintenanceDate: null,
        fieldValues: EMPTY_FIELD_VALUES,
      });
      await deleteItem(ids.beans);
      await moveItem(ids.beans, ids.kitchen);
      await duplicateItem(ids.beans);
      await login("steward", "secret");
      await logout();
      await changePassword("old", "new");
    } finally {
      stop();
    }

    const calls = fetchSpy.mock.calls;
    expect(calls.length).toBeGreaterThanOrEqual(19);
    expect(calls.length).toBe(requests.length);
    for (const [, init] of calls) {
      expect(init?.credentials).toBe("include");
      const headers = new Headers(init?.headers);
      expect(headers.get("accept")).toBe("application/json");
      expect(headers.get("authorization")).toBeNull();
      const method = (init?.method ?? "GET").toUpperCase();
      if (method !== "GET") {
        expect(headers.get("content-type")).toContain("application/json");
      }
    }
  });

  it("renders a crafted node name as inert text", async () => {
    const payload = '<img src=x onerror="alert(1)">';
    await renderSignedIn({ children: { [ids.home]: [foodItem({ name: payload })] } });

    const items = await screen.findByRole("region", { name: "Items" });
    expect(within(items).getByText(payload)).toBeInTheDocument();
    expect(document.querySelector("img")).toBeNull();
    expect(document.querySelector("[onerror]")).toBeNull();
  });

  it("renders crafted note text as inert text", async () => {
    const payload = "<img src=x onerror=alert('note')>";
    const user = await renderSignedIn({
      children: {
        [ids.home]: [
          nodeSummary({
            id: ids.note,
            kind: "Item",
            name: "Note",
            typeId: ids.noteType,
            typeName: "Note",
            itemKind: "Note",
            parentContainerId: ids.home,
            quantity: null,
            expiryDate: null,
          }),
        ],
      },
    });
    server.use(
      http.get("/api/nodes/:nodeId", () =>
        HttpResponse.json(
          nodeDetails({
            id: ids.note,
            kind: "Item",
            name: "Note",
            typeId: ids.noteType,
            typeName: "Note",
            itemKind: "Note",
            parentContainerId: ids.home,
            quantity: null,
            noteText: payload,
          }),
        ),
      ),
    );

    await user.click(await waitForEnabled("Edit Note"));
    const dialog = screen.getByRole("dialog", { name: "Edit item" });

    expect(within(dialog).getByRole("textbox", { name: "Note text" })).toHaveValue(payload);
    expect(document.querySelector("img")).toBeNull();
  });

  it("renders crafted field help text as inert text", async () => {
    const payload = "<img src=x onerror=alert('help')>";
    const user = await renderSignedIn({
      types: typeCatalog({
        itemTypes: [
          itemType({
            id: ids.foodType,
            name: "Canned Food",
            kind: "Food",
            fields: [
              fieldDefinition({ id: ids.brandField, name: "Brand", helpText: payload }),
            ],
          }),
        ],
      }),
    });

    await user.click(await waitForEnabled("New item"));
    const dialog = screen.getByRole("dialog", { name: "New item" });

    expect(within(dialog).getByText(payload)).toBeInTheDocument();
    expect(document.querySelector("img")).toBeNull();
  });

  it("renders a crafted attachment file name as inert text", async () => {
    const payload = '<img src=x onerror="alert(1)">';
    const user = await renderSignedIn({
      children: { [ids.home]: [attachmentItem()] },
    });
    server.use(
      http.get("/api/nodes/:nodeId", () =>
        HttpResponse.json(
          nodeDetails({
            id: ids.attachment,
            kind: "Item",
            name: "Backup.pdf",
            typeId: ids.attachmentType,
            typeName: "Attachment",
            itemKind: "Attachment",
            parentContainerId: ids.home,
            quantity: null,
            attachment: attachmentMetadata({ fileName: payload, contentType: null }),
          }),
        ),
      ),
    );

    await user.click(await waitForEnabled("Details Backup.pdf"));
    const dialog = screen.getByRole("dialog", { name: 'Attachment "Backup.pdf"' });

    expect(within(dialog).getByText(payload)).toBeInTheDocument();
    expect(document.querySelector("img")).toBeNull();
  });

  it("renders a crafted problem detail as inert text", async () => {
    const payload = "<img src=x onerror=alert('problem')>";
    installWorkspace();
    server.use(http.get("/api/containers", () => problem(400, payload)));
    renderApp();

    expect(await screen.findByRole("alert")).toHaveTextContent(payload);
    expect(document.querySelector("img")).toBeNull();
  });

  it("never persists credentials, tokens, or cookies", async () => {
    const setItem = vi.spyOn(Storage.prototype, "setItem");
    const removeItem = vi.spyOn(Storage.prototype, "removeItem");
    const clear = vi.spyOn(Storage.prototype, "clear");
    const cookieSet = vi.spyOn(Document.prototype, "cookie", "set");
    let signedIn = false;
    installWorkspace();
    server.use(
      http.get("/api/auth/me", () =>
        signedIn
          ? HttpResponse.json(currentUser())
          : problem(401, "Sign in to continue.", "Authentication required"),
      ),
      http.post("/api/auth/login", () => {
        signedIn = true;
        return noContent();
      }),
      http.post("/api/auth/change-password", () => noContent()),
    );
    const { requests, stop } = captureRequests();

    try {
      const user = userEvent.setup();
      renderApp();
      await user.type(await screen.findByRole("textbox", { name: "User name" }), "steward");
      await user.type(screen.getByLabelText(/^Password/), "secret-password");
      await user.click(screen.getByRole("button", { name: "Sign in" }));
      await screen.findByRole("button", { name: /^Controls/i });
      await screen.findByRole("region", { name: "Containers" });

      await openHeaderControls(user);
      await user.click(screen.getByRole("button", { name: "Change password" }));
      const dialog = screen.getByRole("dialog", { name: "Change password" });
      await user.type(within(dialog).getByLabelText(/^Current password/), "secret-password");
      await user.type(within(dialog).getByLabelText(/^New password/), "new-password-one");
      await user.type(within(dialog).getByLabelText(/^Confirm new password/), "new-password-one");
      await user.click(within(dialog).getByRole("button", { name: "Change password" }));
      await screen.findByRole("status");
    } finally {
      stop();
    }

    expect(setItem).not.toHaveBeenCalled();
    expect(removeItem).not.toHaveBeenCalled();
    expect(clear).not.toHaveBeenCalled();
    expect(cookieSet).not.toHaveBeenCalled();
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
    expect(document.cookie).toBe("");
    for (const request of requests) {
      expect(request.headers.get("authorization")).toBeNull();
    }
  });
});
