import { act, screen, waitFor, within } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { describe, expect, it } from "vitest";
import { deferred } from "./mocks/http";
import { ids, nodeDetails, typeCatalog } from "./mocks/fixtures";
import { server } from "./mocks/server";
import { renderSignedIn } from "./helpers/renderApp";

describe("type catalog availability", () => {
  it("disables editing while the catalog is loading and never opens a dialog later", async () => {
    const types = deferred<void>();
    const user = await renderSignedIn({
      handlers: [
        http.get("/api/types", async () => {
          await types.promise;
          return HttpResponse.json(typeCatalog());
        }),
      ],
    });

    const editKitchen = await screen.findByRole("button", { name: "Edit Kitchen" });
    expect(editKitchen).toBeDisabled();
    expect(screen.getByRole("button", { name: "New container" })).toBeDisabled();
    expect(screen.getByRole("button", { name: "New item" })).toBeDisabled();

    await user.click(editKitchen);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();

    act(() => {
      types.resolve(undefined);
    });

    await waitFor(() => {
      expect(screen.getByRole("button", { name: "Edit Kitchen" })).toBeEnabled();
    });
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("keeps editing disabled after a failure and enables it again after a clean retry", async () => {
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
    );
    const user = await renderSignedIn({
      handlers: [http.get("/api/types", () => HttpResponse.error(), { once: true })],
    });

    expect(
      await screen.findByText(/Item and container types could not be loaded/),
    ).toBeInTheDocument();
    const editKitchen = await screen.findByRole("button", { name: "Edit Kitchen" });
    expect(editKitchen).toBeDisabled();
    await user.click(editKitchen);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Try again" }));

    await waitFor(() => {
      expect(screen.getByRole("button", { name: "Edit Kitchen" })).toBeEnabled();
    });
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Edit Kitchen" }));

    const dialog = await screen.findByRole("dialog", { name: "Edit container" });
    expect(within(dialog).getByRole("textbox", { name: "Name" })).toBeInTheDocument();
  });
});
