import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { HttpResponse, http } from "msw";
import { describe, expect, it } from "vitest";
import { currentUser } from "./mocks/fixtures";
import { noContent, problem } from "./mocks/http";
import { server } from "./mocks/server";
import { installWorkspace } from "./mocks/workspace";
import { openHeaderControls, renderApp, renderSignedIn } from "./helpers/renderApp";

function anonymousSession(): void {
  server.use(
    http.get("/api/auth/me", () =>
      problem(401, "Sign in to continue.", "Authentication required"),
    ),
  );
}

async function signIn(userName: string, password: string) {
  const user = userEvent.setup();
  await user.type(await screen.findByRole("textbox", { name: "User name" }), userName);
  await user.type(screen.getByLabelText(/^Password/), password);
  await user.click(screen.getByRole("button", { name: "Sign in" }));
  return user;
}

describe("authentication", () => {
  it("shows the login screen when no session can be restored", async () => {
    anonymousSession();
    renderApp();

    expect(await screen.findByRole("button", { name: "Sign in" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Log out" })).not.toBeInTheDocument();
  });

  it("signs in and shows the workspace, sending only the documented credentials", async () => {
    let signedIn = false;
    const loginBodies: unknown[] = [];
    installWorkspace();
    server.use(
      http.get("/api/auth/me", () =>
        signedIn
          ? HttpResponse.json(currentUser())
          : problem(401, "Sign in to continue.", "Authentication required"),
      ),
      http.post("/api/auth/login", async ({ request }) => {
        loginBodies.push(await request.json());
        signedIn = true;
        return noContent();
      }),
    );
    renderApp();

    const user = await signIn("steward", "correct horse battery staple");

    expect(await screen.findByRole("region", { name: "Containers" })).toBeInTheDocument();
    expect(screen.getByText("steward")).toBeInTheDocument();
    await openHeaderControls(user);
    expect(screen.getByRole("button", { name: "Log out" })).toBeInTheDocument();
    expect(loginBodies).toEqual([
      { userName: "steward", password: "correct horse battery staple" },
    ]);
  });

  it("shows one generic message for rejected credentials", async () => {
    installWorkspace();
    server.use(
      http.get("/api/auth/me", () =>
        problem(401, "Sign in to continue.", "Authentication required"),
      ),
      http.post("/api/auth/login", () =>
        problem(401, "The user name or password is incorrect.", "Authentication failed"),
      ),
    );
    renderApp();

    await signIn("steward", "wrong");

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Incorrect user name or password.",
    );
    expect(screen.queryByRole("button", { name: "Log out" })).not.toBeInTheDocument();
  });

  it("reports a rate-limited sign-in without exposing the server wording", async () => {
    installWorkspace();
    server.use(
      http.get("/api/auth/me", () =>
        problem(401, "Sign in to continue.", "Authentication required"),
      ),
      http.post("/api/auth/login", () =>
        problem(429, "Too many login attempts. Try again in a few minutes.", "Too many attempts"),
      ),
    );
    renderApp();

    await signIn("steward", "whatever");

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Too many sign-in attempts. Wait a moment and try again.",
    );
  });

  it("returns to the login screen after signing out", async () => {
    const log: string[] = [];
    const user = await renderSignedIn({
      log,
      handlers: [
        http.post("/api/auth/logout", () => {
          log.push("POST /api/auth/logout");
          return noContent();
        }),
      ],
    });

    await openHeaderControls(user);
    await user.click(screen.getByRole("button", { name: "Log out" }));

    expect(await screen.findByRole("button", { name: "Sign in" })).toBeInTheDocument();
    expect(log).toContain("POST /api/auth/logout");
  });

  it("clears the local session even when the sign-out request fails", async () => {
    const user = await renderSignedIn({
      handlers: [
        http.post("/api/auth/logout", () =>
          problem(500, "The server could not complete the request."),
        ),
      ],
    });

    await openHeaderControls(user);
    await user.click(screen.getByRole("button", { name: "Log out" }));

    expect(await screen.findByRole("button", { name: "Sign in" })).toBeInTheDocument();
  });
});

describe("change password", () => {
  async function openChangePassword() {
    const user = await renderSignedIn();
    await openHeaderControls(user);
    await user.click(screen.getByRole("button", { name: "Change password" }));
    return {
      user,
      dialog: screen.getByRole("dialog", { name: "Change password" }),
    };
  }

  it("validates the current, new, and confirmation fields before sending anything", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      handlers: [
        http.post("/api/auth/change-password", async ({ request }) => {
          sent.push(await request.json());
          return noContent();
        }),
      ],
    });
    await openHeaderControls(user);
    await user.click(screen.getByRole("button", { name: "Change password" }));
    const dialog = screen.getByRole("dialog", { name: "Change password" });

    await user.click(within(dialog).getByRole("button", { name: "Change password" }));

    expect(within(dialog).getByText("Enter your current password.")).toBeInTheDocument();
    expect(within(dialog).getByText("Enter a new password.")).toBeInTheDocument();
    expect(within(dialog).getByText("Repeat the new password.")).toBeInTheDocument();
    expect(sent).toEqual([]);
  });

  it("rejects a confirmation that does not match the new password", async () => {
    const sent: unknown[] = [];
    const user = await renderSignedIn({
      handlers: [
        http.post("/api/auth/change-password", async ({ request }) => {
          sent.push(await request.json());
          return noContent();
        }),
      ],
    });
    await openHeaderControls(user);
    await user.click(screen.getByRole("button", { name: "Change password" }));
    const dialog = screen.getByRole("dialog", { name: "Change password" });

    await user.type(within(dialog).getByLabelText(/^Current password/), "old-password");
    await user.type(within(dialog).getByLabelText(/^New password/), "new-password-one");
    await user.type(within(dialog).getByLabelText(/^Confirm new password/), "new-password-two");
    await user.click(within(dialog).getByRole("button", { name: "Change password" }));

    expect(within(dialog).getByText("The new passwords do not match.")).toBeInTheDocument();
    expect(sent).toEqual([]);
  });

  it("shows the server's password policy message", async () => {
    const { user, dialog } = await openChangePassword();
    server.use(
      http.post("/api/auth/change-password", () =>
        problem(400, "Password must be at least 12 characters.", "The request is not valid"),
      ),
    );

    await user.type(within(dialog).getByLabelText(/^Current password/), "old-password");
    await user.type(within(dialog).getByLabelText(/^New password/), "short");
    await user.type(within(dialog).getByLabelText(/^Confirm new password/), "short");
    await user.click(within(dialog).getByRole("button", { name: "Change password" }));

    expect(await within(dialog).findByRole("alert")).toHaveTextContent(
      "Password must be at least 12 characters.",
    );
  });

  it("treats a 401 from the endpoint as a wrong current password, not an ended session", async () => {
    const { user, dialog } = await openChangePassword();
    server.use(
      http.post("/api/auth/change-password", () =>
        problem(401, "The current password is incorrect.", "Authentication failed"),
      ),
    );

    await user.type(within(dialog).getByLabelText(/^Current password/), "wrong");
    await user.type(within(dialog).getByLabelText(/^New password/), "new-password-one");
    await user.type(within(dialog).getByLabelText(/^Confirm new password/), "new-password-one");
    await user.click(within(dialog).getByRole("button", { name: "Change password" }));

    expect(await within(dialog).findByRole("alert")).toHaveTextContent(
      "The current password is incorrect.",
    );
    expect(screen.getByRole("button", { name: /^Controls/i })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Sign in" })).not.toBeInTheDocument();
  });

  it("returns to the login screen when the session really has ended", async () => {
    const { user, dialog } = await openChangePassword();
    server.use(
      http.post("/api/auth/change-password", () =>
        problem(401, "The current password is incorrect.", "Authentication failed"),
      ),
      http.get("/api/auth/me", () =>
        problem(401, "Sign in to continue.", "Authentication required"),
      ),
    );

    await user.type(within(dialog).getByLabelText(/^Current password/), "wrong");
    await user.type(within(dialog).getByLabelText(/^New password/), "new-password-one");
    await user.type(within(dialog).getByLabelText(/^Confirm new password/), "new-password-one");
    await user.click(within(dialog).getByRole("button", { name: "Change password" }));

    expect(await screen.findByRole("button", { name: "Sign in" })).toBeInTheDocument();
  });

  it("confirms a successful change and sends exactly the documented body", async () => {
    const { user, dialog } = await openChangePassword();
    const sent: unknown[] = [];
    server.use(
      http.post("/api/auth/change-password", async ({ request }) => {
        sent.push(await request.json());
        return noContent();
      }),
    );

    await user.type(within(dialog).getByLabelText(/^Current password/), "old-password");
    await user.type(within(dialog).getByLabelText(/^New password/), "new-password-one");
    await user.type(within(dialog).getByLabelText(/^Confirm new password/), "new-password-one");
    await user.click(within(dialog).getByRole("button", { name: "Change password" }));

    expect(await screen.findByRole("status")).toHaveTextContent("Your password has been changed.");
    expect(sent).toEqual([
      { currentPassword: "old-password", newPassword: "new-password-one" },
    ]);
    const success = screen.getByRole("dialog", { name: "Change password" });
    expect(success.contains(document.activeElement)).toBe(true);
    expect(document.activeElement).not.toBe(document.body);
  });
});
