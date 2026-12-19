import { render, screen, waitFor, within } from "@testing-library/react";
import { http } from "msw";
import { describe, expect, it, vi } from "vitest";
import { MoveNodeDialog } from "../features/containers/MoveNodeDialog";
import { defaultContainers, foodItem, ids, nodeSummary, virtualItemGroup } from "./mocks/fixtures";
import { noContent, problem } from "./mocks/http";
import { countRequests } from "./mocks/workspace";
import { renderSignedIn } from "./helpers/renderApp";

describe("moving nodes", () => {
  it("moves an item to the chosen container and refreshes both the list and the branch", async () => {
    const log: string[] = [];
    const moves: { id: string; body: unknown }[] = [];
    const user = await renderSignedIn({
      log,
      children: { [ids.home]: [foodItem()] },
      handlers: [
        http.post("/api/items/:itemId/move", async ({ request, params }) => {
          moves.push({ id: String(params.itemId), body: await request.json() });
          return noContent();
        }),
      ],
    });

    await user.click(await screen.findByRole("button", { name: "Move Beans" }));
    const dialog = screen.getByRole("dialog", { name: 'Move "Beans"' });
    const destination = within(dialog).getByRole("combobox", {
      name: "Destination container",
    });

    expect(within(destination).getByRole("option", { name: /Home/ })).toBeDisabled();
    expect(within(destination).getByRole("option", { name: /Unallocated/ })).toBeEnabled();
    expect(destination).toHaveValue("");
    expect(
      within(destination).getByRole("option", { name: "Choose a container…" }),
    ).toBeInTheDocument();

    const moveButton = within(dialog).getByRole("button", { name: "Move" });
    expect(moveButton).toBeDisabled();
    await user.click(moveButton);
    expect(moves).toEqual([]);

    await user.selectOptions(destination, ids.kitchen);
    expect(moveButton).toBeEnabled();
    await user.click(moveButton);

    expect(moves).toEqual([{ id: ids.beans, body: { containerId: ids.kitchen } }]);
    expect(await screen.findByText('"Beans" moved.')).toBeInTheDocument();
    await waitFor(() => {
      expect(
        countRequests(log, `GET /api/containers/${ids.home}/children-view`),
      ).toBeGreaterThanOrEqual(2);
      expect(countRequests(log, "GET /api/containers")).toBeGreaterThanOrEqual(2);
    });
  });

  it("blocks a container from being moved onto itself or a descendant", async () => {
    const moves: unknown[] = [];
    const user = await renderSignedIn({
      children: { [ids.home]: [nodeSummary({ childCount: 2 })] },
      handlers: [
        http.post("/api/containers/:containerId/move", async ({ request }) => {
          moves.push(await request.json());
          return noContent();
        }),
      ],
    });

    await user.click(await screen.findByRole("button", { name: "Move Kitchen" }));
    const dialog = screen.getByRole("dialog", { name: 'Move "Kitchen"' });
    const destination = within(dialog).getByRole("combobox", {
      name: "Destination container",
    });

    expect(within(destination).getByRole("option", { name: /Kitchen/ })).toBeDisabled();
    expect(within(destination).getByRole("option", { name: /Pantry/ })).toBeDisabled();
    expect(within(destination).getByRole("option", { name: /Home/ })).toBeDisabled();
    expect(within(destination).getByRole("option", { name: /Unallocated/ })).toBeEnabled();

    await user.selectOptions(destination, ids.unallocated);
    await user.click(within(dialog).getByRole("button", { name: "Move" }));

    expect(moves).toEqual([{ containerId: ids.unallocated }]);
  });

  it("shows the server's reason when a move is rejected", async () => {
    const user = await renderSignedIn({
      children: { [ids.home]: [nodeSummary({ childCount: 1 })] },
      handlers: [
        http.post("/api/containers/:containerId/move", () =>
          problem(400, "A container cannot be moved into its own subtree."),
        ),
      ],
    });

    await user.click(await screen.findByRole("button", { name: "Move Kitchen" }));
    const dialog = screen.getByRole("dialog", { name: 'Move "Kitchen"' });
    await user.selectOptions(
      within(dialog).getByRole("combobox", { name: "Destination container" }),
      ids.unallocated,
    );
    await user.click(within(dialog).getByRole("button", { name: "Move" }));

    expect(await within(dialog).findByRole("alert")).toHaveTextContent(
      "A container cannot be moved into its own subtree.",
    );
    expect(screen.getByRole("dialog", { name: 'Move "Kitchen"' })).toBeInTheDocument();
  });

  it("refuses to move a system container and disables the move button", () => {
    render(
      <MoveNodeDialog
        node={nodeSummary({
          id: ids.unallocated,
          name: "Unallocated",
          typeName: "Unallocated",
          parentContainerId: ids.root,
          isSystem: true,
          canMove: false,
          canDelete: false,
          canEdit: false,
        })}
        containers={defaultContainers()}
        onCancel={vi.fn()}
        onMoved={vi.fn()}
      />,
    );

    const dialog = screen.getByRole("dialog", { name: 'Move "Unallocated"' });

    expect(within(dialog).getByRole("alert")).toHaveTextContent(
      "This system container cannot be moved.",
    );
    expect(within(dialog).getByRole("button", { name: "Move" })).toBeDisabled();
  });

  it("renders virtual group move dialog blocking current container and showing plural/singular wording", () => {
    render(
      <MoveNodeDialog
        virtualGroup={virtualItemGroup({
          name: "Bolts",
          containerId: ids.kitchen,
          members: [foodItem({ id: "m1", parentContainerId: ids.kitchen })],
        })}
        containers={defaultContainers()}
        onCancel={vi.fn()}
        onMoved={vi.fn()}
      />,
    );

    const dialog = screen.getByRole("dialog", { name: 'Move "Bolts" group' });
    expect(
      within(dialog).getByText("All 1 item in this virtual group will move to the chosen container."),
    ).toBeInTheDocument();

    const destination = within(dialog).getByRole("combobox", {
      name: "Destination container",
    });
    expect(within(destination).getByRole("option", { name: /Kitchen/ })).toBeDisabled();
    expect(within(destination).getByRole("option", { name: /Home/ })).toBeEnabled();
    expect(within(dialog).getByRole("button", { name: "Move" })).toBeDisabled();
  });
});
