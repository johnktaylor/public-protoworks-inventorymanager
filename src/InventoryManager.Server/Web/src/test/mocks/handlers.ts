import type { HttpHandler } from "msw";

/**
 * Request handlers shared by every test.
 *
 * There are deliberately none here: a suite-wide default would hide a test that
 * forgets to declare the endpoints it uses. Instead, `mocks/workspace.ts`
 * installs the read endpoints a signed-in workspace needs, and a test adds
 * one-off responses with `server.use(...)` or the `handlers` option.
 */
export const handlers: HttpHandler[] = [];
