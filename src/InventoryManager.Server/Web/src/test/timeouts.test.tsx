import { act, screen, waitFor, within } from "@testing-library/react";
import { http } from "msw";
import { describe, expect, it, vi } from "vitest";
import { requestNoContent } from "../api/client";
import { server } from "./mocks/server";
import { renderSignedIn, waitForEnabled } from "./helpers/renderApp";

function neverSettles(): Promise<Response> {
  return new Promise<Response>(() => undefined);
}

describe("request timeouts", () => {
  it("composes the caller's abort signal into the fetch signal", async () => {
    let captured: AbortSignal | undefined;
    server.use(
      http.get("/api/slow", ({ request }) => {
        captured = request.signal;
        return neverSettles();
      }),
    );
    const controller = new AbortController();

    const pending = requestNoContent("/api/slow", {
      signal: controller.signal,
      timeoutMs: 60_000,
    });
    await waitFor(() => {
      expect(captured).toBeDefined();
    });
    expect(captured?.aborted).toBe(false);

    controller.abort();

    await expect(pending).rejects.toMatchObject({ name: "AbortError" });
    expect(captured?.aborted).toBe(true);
  });

  it("reports a distinct timeout message and aborts the composed signal", async () => {
    let captured: AbortSignal | undefined;
    server.use(
      http.get("/api/slow", ({ request }) => {
        captured = request.signal;
        return neverSettles();
      }),
    );

    await expect(requestNoContent("/api/slow", { timeoutMs: 10 })).rejects.toMatchObject({
      status: 0,
      timedOut: true,
      message: "The server did not respond in time. Try again.",
    });
    expect(captured?.aborted).toBe(true);
  });

  it("clears a stalled save's busy state so the dialog can be dismissed", async () => {
    const realSetTimeout = globalThis.setTimeout;
    let fireTimeout: (() => void) | undefined;
    const user = await renderSignedIn({
      handlers: [http.post("/api/items", () => neverSettles())],
    });
    await user.click(await waitForEnabled("New item"));
    const dialog = screen.getByRole("dialog", { name: "New item" });
    await user.type(within(dialog).getByRole("textbox", { name: "Name" }), "Beans");

    const setTimeoutSpy = vi
      .spyOn(globalThis, "setTimeout")
      .mockImplementation(((handler: TimerHandler, delay?: number) => {
        if (delay === 30_000) {
          fireTimeout = handler as () => void;
          return 0;
        }
        return realSetTimeout(handler, delay);
      }) as typeof setTimeout);

    try {
      await user.click(within(dialog).getByRole("button", { name: "Create item" }));
      expect(within(dialog).getByRole("button", { name: "Saving…" })).toBeDisabled();

      await waitFor(() => {
        expect(fireTimeout).toBeDefined();
      });
      act(() => {
        fireTimeout?.();
      });

      expect(await within(dialog).findByRole("alert")).toHaveTextContent(
        "The server did not respond in time. Try again.",
      );
      expect(within(dialog).getByRole("button", { name: "Create item" })).toBeEnabled();

      await user.keyboard("{Escape}");
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    } finally {
      setTimeoutSpy.mockRestore();
    }
  });
});
