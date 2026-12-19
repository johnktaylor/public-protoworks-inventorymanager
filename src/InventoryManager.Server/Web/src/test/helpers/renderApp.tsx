import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { UserEvent } from "@testing-library/user-event";
import { expect } from "vitest";
import App from "../../App";
import { AuthProvider } from "../../auth/AuthProvider";
import { installWorkspace } from "../mocks/workspace";
import type { WorkspaceOptions } from "../mocks/workspace";

/** Renders the real application with its auth provider, as `main.tsx` does. */
export function renderApp(): ReturnType<typeof render> {
  return render(
    <AuthProvider>
      <App />
    </AuthProvider>,
  );
}

/**
 * Installs the signed-in read endpoints, renders the app, and waits until the
 * session check has resolved into the workspace.
 */
export async function renderSignedIn(options: WorkspaceOptions = {}): Promise<UserEvent> {
  installWorkspace(options);
  const user = userEvent.setup();
  renderApp();
  await screen.findByRole("button", { name: /^Controls/i });
  return user;
}

/** Expands the collapsible header Controls panel if it is currently collapsed. */
export async function openHeaderControls(user: UserEvent): Promise<HTMLElement> {
  const toggle = await screen.findByRole("button", { name: /^Controls/i });
  if (toggle.getAttribute("aria-expanded") !== "true") {
    await user.click(toggle);
    await waitFor(() => {
      expect(toggle).toHaveAttribute("aria-expanded", "true");
    });
  }
  return toggle;
}

/** Waits for a button to exist and to be enabled, not merely rendered. */
export async function waitForEnabled(name: string | RegExp): Promise<HTMLElement> {
  const button = await screen.findByRole("button", { name });
  await waitFor(() => {
    expect(button).toBeEnabled();
  });
  return button;
}

/** Waits until the header container picker has its options loaded. */
export async function waitForContainerPicker(user?: UserEvent): Promise<HTMLSelectElement> {
  if (user !== undefined) {
    await openHeaderControls(user);
  }
  const picker = screen.getByRole("combobox", { name: "Container" });
  await waitFor(() => {
    expect(picker).toBeEnabled();
  });
  return picker as HTMLSelectElement;
}
