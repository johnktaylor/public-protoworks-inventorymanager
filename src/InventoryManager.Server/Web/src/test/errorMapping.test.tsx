import { screen } from "@testing-library/react";
import { HttpResponse, http } from "msw";
import { describe, expect, it } from "vitest";
import { problem } from "./mocks/http";
import { server } from "./mocks/server";
import { installWorkspace } from "./mocks/workspace";
import { renderApp } from "./helpers/renderApp";

function renderWithContainersResponse(response: () => Response): void {
  installWorkspace();
  server.use(http.get("/api/containers", response));
  renderApp();
}

describe("API error mapping", () => {
  it("shows the problem detail for a 400", async () => {
    renderWithContainersResponse(() =>
      HttpResponse.json(
        {
          type: "about:blank",
          title: "The request is not valid",
          status: 400,
          detail: "The container could not be read.",
        },
        { status: 400, headers: { "Content-Type": "application/problem+json" } },
      ),
    );

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "The container could not be read.",
    );
  });

  it("prefers the first validation message when the problem carries errors", async () => {
    renderWithContainersResponse(() =>
      HttpResponse.json(
        {
          type: "about:blank",
          title: "One or more validation errors occurred.",
          status: 400,
          errors: { name: ["Enter a name."], containerTypeId: ["Choose a type."] },
        },
        { status: 400, headers: { "Content-Type": "application/problem+json" } },
      ),
    );

    expect(await screen.findByRole("alert")).toHaveTextContent("Enter a name.");
  });

  it("shows the problem detail for a 409", async () => {
    renderWithContainersResponse(() =>
      HttpResponse.json(
        {
          type: "about:blank",
          title: "Conflict",
          status: 409,
          detail: "The container was changed by another session.",
        },
        { status: 409, headers: { "Content-Type": "application/problem+json" } },
      ),
    );

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "The container was changed by another session.",
    );
  });

  it("falls back to the rate-limit message for a bodiless 429", async () => {
    renderWithContainersResponse(
      () => new HttpResponse("slow down", { status: 429 }),
    );

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Too many attempts. Wait a moment and try again.",
    );
  });

  it("falls back to the server-failure message for a bodiless 500", async () => {
    renderWithContainersResponse(() => new HttpResponse(null, { status: 500 }));

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "The server could not complete the request.",
    );
  });

  it("distinguishes an unreachable server from an HTTP error", async () => {
    renderWithContainersResponse(() => HttpResponse.error());

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Cannot reach the server. Check your connection and try again.",
    );
  });

  it("hides a 5xx problem detail behind the fixed server-failure message", async () => {
    renderWithContainersResponse(() =>
      problem(500, "Internal stack trace at InventoryService.Query", "Server error"),
    );

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("The server could not complete the request.");
    expect(alert).not.toHaveTextContent("Internal stack trace");
  });

  it("shows the problem detail for a 404", async () => {
    renderWithContainersResponse(() =>
      problem(404, "The container was not found.", "Not found"),
    );

    expect(await screen.findByRole("alert")).toHaveTextContent("The container was not found.");
  });
});
