import { render, screen } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { describe, expect, it } from "vitest";
import { LoadingState } from "../components/LoadingState";
import { server } from "./mocks/server";

// These tests only prove the harness is wired up: jsdom, Testing Library,
// jest-dom matchers, and MSW. Behaviour coverage belongs in feature tests.
describe("test harness", () => {
  it("renders a component into jsdom", () => {
    render(<LoadingState label="Loading test data…" />);

    expect(screen.getByRole("status")).toHaveTextContent("Loading test data…");
  });

  it("intercepts fetch through MSW", async () => {
    server.use(http.get("/api/harness-check", () => HttpResponse.json({ ok: true })));

    const response = await fetch("/api/harness-check");

    await expect(response.json()).resolves.toEqual({ ok: true });
  });
});
