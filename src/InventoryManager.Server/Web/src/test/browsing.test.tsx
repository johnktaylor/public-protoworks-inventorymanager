import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { HttpResponse, http } from "msw";
import { describe, expect, it } from "vitest";
import { deferred } from "./mocks/http";
import { problem } from "./mocks/http";
import { ids, nodeSummary, foodItem } from "./mocks/fixtures";
import { server } from "./mocks/server";
import { installWorkspace } from "./mocks/workspace";
import { renderApp, renderSignedIn, waitForContainerPicker } from "./helpers/renderApp";

function optionLabels(select: HTMLElement): string[] {
  return within(select)
    .getAllByRole("option")
    .map((option) => (option.textContent ?? "").replace(/\u00a0/g, "").trim());
}

describe("container browsing", () => {
  it("lists containers parents-first and starts on the organised inventory", async () => {
    await renderSignedIn();

    const picker = await waitForContainerPicker();

    expect(picker).toHaveValue(ids.home);
    expect(optionLabels(picker)).toEqual(["Home", "Kitchen", "Pantry", "Unallocated"]);

    const containers = await screen.findByRole("region", { name: "Containers" });
    expect(within(containers).getByText("Kitchen")).toBeInTheDocument();
  });

  it("loads the chosen container's children and updates the breadcrumb", async () => {
    const log: string[] = [];
    const user = await renderSignedIn({
      log,
      children: {
        [ids.home]: [nodeSummary()],
        [ids.kitchen]: [
          nodeSummary({
            id: ids.pantry,
            name: "Pantry",
            typeId: ids.shelfType,
            typeName: "Shelf",
            parentContainerId: ids.kitchen,
            childCount: 0,
          }),
        ],
      },
    });
    const picker = await waitForContainerPicker();

    await user.selectOptions(picker, ids.kitchen);

    await waitFor(() => {
      expect(log).toContain(`GET /api/containers/${ids.kitchen}/children`);
    });
    const breadcrumb = screen.getByRole("navigation", { name: "Container path" });
    await waitFor(() => {
      expect(within(breadcrumb).getByText("Kitchen")).toHaveAttribute("aria-current", "page");
    });
    expect(within(breadcrumb).getByRole("button", { name: "Home" })).toBeInTheDocument();
    expect(
      within(screen.getByRole("region", { name: "Containers" })).getByText("Pantry"),
    ).toBeInTheDocument();

    await user.click(within(breadcrumb).getByRole("button", { name: "Home" }));

    await waitFor(() => {
      expect(picker).toHaveValue(ids.home);
    });
  });

  it("lists containers and items in separate panels", async () => {
    await renderSignedIn({ children: { [ids.home]: [nodeSummary(), foodItem()] } });

    const containers = await screen.findByRole("region", { name: "Containers" });
    expect(within(containers).getByText("Kitchen")).toBeInTheDocument();
    expect(within(containers).queryByText("Beans")).not.toBeInTheDocument();

    const items = screen.getByRole("region", { name: "Items" });
    expect(within(items).getByText("Beans")).toBeInTheDocument();
    expect(within(items).getByText(/Quantity 4/)).toBeInTheDocument();
    expect(within(items).getByText(/Expires 2027-01-31/)).toBeInTheDocument();
    expect(within(items).queryByText("Kitchen")).not.toBeInTheDocument();
  });

  it("shows an empty state for a container with no children", async () => {
    await renderSignedIn({ children: {} });

    expect(await screen.findByText("This container is empty.")).toBeInTheDocument();
    expect(screen.queryByRole("region", { name: "Containers" })).not.toBeInTheDocument();
    expect(screen.queryByRole("region", { name: "Items" })).not.toBeInTheDocument();
  });

  it("shows a loading state until the children arrive", async () => {
    const pending = deferred<void>();
    await renderSignedIn({
      handlers: [
        http.get("/api/containers/:containerId/children", async () => {
          await pending.promise;
          return HttpResponse.json([]);
        }),
      ],
    });

    await waitForContainerPicker();

    expect(await screen.findByText("Loading contents…")).toBeInTheDocument();

    act(() => {
      pending.resolve(undefined);
    });

    expect(await screen.findByText("This container is empty.")).toBeInTheDocument();
  });

  it("returns to the login screen when a data request answers 401", async () => {
    installWorkspace();
    server.use(
      http.get("/api/containers", () =>
        problem(401, "Your session has ended.", "Authentication required"),
      ),
    );
    renderApp();

    expect(await screen.findByRole("button", { name: "Sign in" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Log out" })).not.toBeInTheDocument();
  });

  it("shows an unreachable-server message and retries on demand", async () => {
    installWorkspace();
    server.use(http.get("/api/containers", () => HttpResponse.error(), { once: true }));
    renderApp();

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Cannot reach the server. Check your connection and try again.",
    );

    const user = userEvent.setup();
    await user.click(screen.getByRole("button", { name: "Try again" }));

    const containers = await screen.findByRole("region", { name: "Containers" });
    expect(within(containers).getByText("Kitchen")).toBeInTheDocument();
  });

  it("warns while the browser reports it is offline", async () => {
    await renderSignedIn();
    // Wait for the workspace's async load to settle so the online-status
    // listener is attached before the event is dispatched.
    await screen.findByRole("region", { name: "Containers" });

    act(() => {
      window.dispatchEvent(new Event("offline"));
    });
    expect(
      screen.getByText("You are offline. Changes cannot be saved until the connection returns."),
    ).toBeInTheDocument();

    act(() => {
      window.dispatchEvent(new Event("online"));
    });
    expect(
      screen.queryByText(
        "You are offline. Changes cannot be saved until the connection returns.",
      ),
    ).not.toBeInTheDocument();
  });

  it("drops the previous container's rows as soon as the loader changes", async () => {
    const kitchenChildren = deferred<void>();
    const user = await renderSignedIn({
      children: { [ids.home]: [foodItem()] },
      handlers: [
        http.get("/api/containers/:containerId/children", async ({ params }) => {
          const containerId = String(params.containerId);
          if (containerId === ids.kitchen) {
            await kitchenChildren.promise;
            return HttpResponse.json([
              nodeSummary({
                id: ids.pantry,
                name: "Pantry",
                typeId: ids.shelfType,
                typeName: "Shelf",
                parentContainerId: ids.kitchen,
              }),
            ]);
          }
          return HttpResponse.json([foodItem()]);
        }),
      ],
    });
    await screen.findByRole("region", { name: "Items" });
    expect(screen.getByText("Beans")).toBeInTheDocument();
    const picker = await waitForContainerPicker();

    await user.selectOptions(picker, ids.kitchen);

    expect(screen.queryByText("Beans")).not.toBeInTheDocument();
    expect(screen.getByText("Loading contents…")).toBeInTheDocument();

    act(() => {
      kitchenChildren.resolve(undefined);
    });
    expect(
      within(await screen.findByRole("region", { name: "Containers" })).getByText("Pantry"),
    ).toBeInTheDocument();
  });

  it("drops the previous container's error as soon as the loader changes", async () => {
    const kitchenChildren = deferred<void>();
    const user = await renderSignedIn({
      children: { [ids.home]: [] },
      handlers: [
        http.get("/api/containers/:containerId/children", async ({ params }) => {
          const containerId = String(params.containerId);
          if (containerId === ids.kitchen) {
            await kitchenChildren.promise;
            return HttpResponse.json([
              nodeSummary({
                id: ids.pantry,
                name: "Pantry",
                typeId: ids.shelfType,
                typeName: "Shelf",
                parentContainerId: ids.kitchen,
              }),
            ]);
          }
          return HttpResponse.error();
        }),
      ],
    });
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Cannot reach the server. Check your connection and try again.",
    );
    const picker = await waitForContainerPicker();

    await user.selectOptions(picker, ids.kitchen);

    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    expect(screen.getByText("Loading contents…")).toBeInTheDocument();

    act(() => {
      kitchenChildren.resolve(undefined);
    });
    expect(
      within(await screen.findByRole("region", { name: "Containers" })).getByText("Pantry"),
    ).toBeInTheDocument();
  });
});
