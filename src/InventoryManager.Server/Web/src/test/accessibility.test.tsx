import { act, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { HttpResponse, http } from "msw";
import { useState } from "react";
import { describe, expect, it } from "vitest";
import { Modal } from "../components/Modal";
import { childrenView, foodItem, ids } from "./mocks/fixtures";
import { deferred, noContent } from "./mocks/http";
import { renderSignedIn, waitForEnabled } from "./helpers/renderApp";

function ModalHarness({ busy = false }: { busy?: boolean }) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button
        type="button"
        onClick={() => {
          setOpen(true);
        }}
      >
        Open dialog
      </button>
      {open && (
        <Modal
          title="Test dialog"
          onClose={() => {
            setOpen(false);
          }}
          busy={busy}
        >
          <button type="button">First action</button>
          <button type="button">Second action</button>
        </Modal>
      )}
    </>
  );
}

function BusySubmitHarness() {
  const [busy, setBusy] = useState(false);
  return (
    <>
      <button type="button">Outside</button>
      <Modal
        title="Busy submit dialog"
        onClose={() => {
          setBusy(false);
        }}
        busy={busy}
        footer={
          <button
            type="button"
            disabled={busy}
            onClick={() => {
              setBusy(true);
            }}
          >
            Submit
          </button>
        }
      >
        <button type="button">First action</button>
      </Modal>
    </>
  );
}

describe("dialog accessibility", () => {
  it("names the dialog and moves focus to its first control", async () => {
    const user = userEvent.setup();
    render(<ModalHarness />);

    await user.click(screen.getByRole("button", { name: "Open dialog" }));

    const dialog = screen.getByRole("dialog", { name: "Test dialog" });
    expect(within(dialog).getByRole("button", { name: "Close dialog" })).toHaveFocus();
  });

  it("traps Tab and Shift+Tab inside the dialog", async () => {
    const user = userEvent.setup();
    render(<ModalHarness />);
    await user.click(screen.getByRole("button", { name: "Open dialog" }));
    const dialog = screen.getByRole("dialog", { name: "Test dialog" });
    const close = within(dialog).getByRole("button", { name: "Close dialog" });
    const last = within(dialog).getByRole("button", { name: "Second action" });

    last.focus();
    await user.tab();
    expect(close).toHaveFocus();

    await user.tab({ shift: true });
    expect(last).toHaveFocus();
  });

  it("closes on Escape and restores focus to the trigger", async () => {
    const user = userEvent.setup();
    render(<ModalHarness />);
    const trigger = screen.getByRole("button", { name: "Open dialog" });
    await user.click(trigger);

    await user.keyboard("{Escape}");

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(trigger).toHaveFocus();
  });

  it("cannot be dismissed with Escape while busy", async () => {
    const user = userEvent.setup();
    render(<ModalHarness busy />);
    await user.click(screen.getByRole("button", { name: "Open dialog" }));
    const dialog = screen.getByRole("dialog", { name: "Test dialog" });

    await user.keyboard("{Escape}");

    expect(screen.getByRole("dialog", { name: "Test dialog" })).toBeInTheDocument();
    expect(within(dialog).getByRole("button", { name: "Close dialog" })).toBeDisabled();
  });

  it("pulls focus back into the dialog when Tab follows a disabled submit", async () => {
    const user = userEvent.setup();
    render(<BusySubmitHarness />);
    const dialog = screen.getByRole("dialog", { name: "Busy submit dialog" });
    const submit = within(dialog).getByRole("button", { name: "Submit" });
    const outside = screen.getByRole("button", { name: "Outside" });

    submit.focus();
    await user.click(submit);
    expect(submit).toBeDisabled();

    // A disabled control can lose focus to the page behind the modal.
    outside.focus();
    expect(dialog.contains(document.activeElement)).toBe(false);

    await user.tab();

    expect(within(dialog).getByRole("button", { name: "First action" })).toHaveFocus();
  });
});

describe("focus after an action", () => {
  it("returns focus to the main landmark after deleting the focused row", async () => {
    let children = [foodItem()];
    const user = await renderSignedIn({
      children: { [ids.home]: [foodItem()] },
      handlers: [
        http.get("/api/containers/:containerId/children-view", ({ params }) =>
          HttpResponse.json(
            childrenView({
              containerId: String(params.containerId),
              items: children,
              ungroupedItems: children,
            }),
          ),
        ),
        http.delete("/api/items/:itemId", () => {
          children = [];
          return noContent();
        }),
      ],
    });

    await user.click(await waitForEnabled("Delete Beans"));
    const dialog = screen.getByRole("dialog", { name: 'Delete "Beans"' });
    await user.click(within(dialog).getByRole("button", { name: "Delete item" }));

    expect(await screen.findByText('Deleted "Beans".')).toBeInTheDocument();
    expect(screen.getByRole("main")).toHaveFocus();
  });

  it("returns focus to the main landmark after moving the focused row", async () => {
    let children = [foodItem()];
    const user = await renderSignedIn({
      children: { [ids.home]: [foodItem()] },
      handlers: [
        http.get("/api/containers/:containerId/children-view", ({ params }) =>
          HttpResponse.json(
            childrenView({
              containerId: String(params.containerId),
              items: children,
              ungroupedItems: children,
            }),
          ),
        ),
        http.post("/api/items/:itemId/move", () => {
          children = [];
          return noContent();
        }),
      ],
    });

    await user.click(await waitForEnabled("Move Beans"));
    const dialog = screen.getByRole("dialog", { name: 'Move "Beans"' });
    await user.selectOptions(
      within(dialog).getByRole("combobox", { name: "Destination container" }),
      ids.kitchen,
    );
    await user.click(within(dialog).getByRole("button", { name: "Move" }));

    expect(await screen.findByText('"Beans" moved.')).toBeInTheDocument();
    expect(screen.getByRole("main")).toHaveFocus();
  });
});

describe("editors while saving", () => {
  it("keeps the new-item dialog open while a save is in flight", async () => {
    const pending = deferred<void>();
    const user = await renderSignedIn({
      handlers: [
        http.post("/api/items", async () => {
          await pending.promise;
          return HttpResponse.json({ id: ids.beans }, { status: 201 });
        }),
      ],
    });
    await user.click(await waitForEnabled("New item"));
    const dialog = screen.getByRole("dialog", { name: "New item" });

    try {
      await user.type(within(dialog).getByRole("textbox", { name: "Name" }), "Beans");
      await user.click(within(dialog).getByRole("button", { name: "Create item" }));

      expect(within(dialog).getByRole("button", { name: "Saving…" })).toBeDisabled();

      await user.keyboard("{Escape}");

      expect(screen.getByRole("dialog", { name: "New item" })).toBeInTheDocument();
    } finally {
      act(() => {
        pending.resolve(undefined);
      });
    }
  });

  it("keeps the new-container dialog open while a save is in flight", async () => {
    const pending = deferred<void>();
    const user = await renderSignedIn({
      handlers: [
        http.post("/api/containers", async () => {
          await pending.promise;
          return HttpResponse.json({ id: ids.garage }, { status: 201 });
        }),
      ],
    });
    await user.click(await waitForEnabled("New container"));
    const dialog = screen.getByRole("dialog", { name: "New container" });

    try {
      await user.type(within(dialog).getByRole("textbox", { name: "Name" }), "Garage");
      await user.type(within(dialog).getByRole("textbox", { name: "Label" }), "Tools");
      await user.click(within(dialog).getByRole("button", { name: "Create container" }));

      expect(within(dialog).getByRole("button", { name: "Saving…" })).toBeDisabled();

      await user.keyboard("{Escape}");

      expect(screen.getByRole("dialog", { name: "New container" })).toBeInTheDocument();
    } finally {
      act(() => {
        pending.resolve(undefined);
      });
    }
  });
});
