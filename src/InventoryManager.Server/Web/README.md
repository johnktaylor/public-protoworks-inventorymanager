# Inventory Manager web client

Mobile and tablet first browser client for the Inventory Manager embedded web
server. It is a React + Vite + TypeScript single-page app that talks to the
server on the same origin, using the HttpOnly session cookie.

## Commands

```sh
npm install
npm run dev        # Vite dev server; proxies /api to http://127.0.0.1:5180
npm run build      # type check, then build to dist/
npm run preview    # serve the built files
npm run typecheck  # tsc --noEmit
npm run lint       # ESLint (flat config, type aware)
npm test           # Vitest once
npm run test:watch
npm run test:coverage
```

The production build lands in `dist/` and is served by the .NET host; the Vite
proxy only exists so the browser sees one origin during development.

## Layout

```text
src/
  api/          typed fetch client, DTOs, endpoint functions, 401 signal
  auth/         auth provider, login screen, change-password dialog
  components/   shared UI: modal, confirm dialog, form field, notices, selects
  features/
    browser/    workspace: header, container picker, breadcrumb, node lists
    containers/ container list, form, move and delete dialogs, tree helpers
    items/      item list, form, list-entry editor, attachment metadata panel
    types/      dynamic field rendering and field-value conversion
  hooks/        useAsync (abortable loading) and useOnlineStatus
  test/         Vitest setup, MSW server, empty handler list
```

## Conventions

- No state library, no UI framework: React state and hooks plus plain CSS in
  `src/styles.css`, which follows the host light/dark preference.
- The API is same-origin only and the session cookie is never read or stored.
  Credentials never touch `localStorage` or `sessionStorage`.
- A 401 from any request reports through `api/sessionExpiry.ts` and the app
  returns to the login screen.
- Request bodies carry exactly the documented members; the server rejects
  unknown JSON members.
- Every request carries a 30 s timeout, so a stalled save fails with a clear
  message instead of leaving its dialog busy forever.
- A 409 conflict re-reads the record and rebases the editor's
  `expectedUpdatedAt`, so a deliberate second save cannot fail on a stale
  timestamp.
- Attachment bytes are never requested: attachment items show metadata and can
  be moved or deleted, and uploading, downloading, or replacing is desktop only.

## Tests

`src/test/setup.ts` starts MSW with `onUnhandledFrame: "error"`, so an
unexpected request fails the test instead of reaching the network. Add shared
handlers to `src/test/mocks/handlers.ts` and one-off responses with
`server.use(...)` inside a test.
