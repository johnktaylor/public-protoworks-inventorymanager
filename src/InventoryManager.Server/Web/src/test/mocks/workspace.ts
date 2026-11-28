import { HttpResponse, http } from "msw";
import type { HttpHandler } from "msw";
import type {
  ContainerChoiceDto,
  ContainerPathNodeDto,
  CurrentUserDto,
  NodeSummaryDto,
  TypeCatalogDto,
} from "../../api/types";
import { server } from "./server";
import {
  currentUser,
  defaultContainers,
  defaultPaths,
  nodeSummary,
  typeCatalog,
  ids,
} from "./fixtures";

export interface WorkspaceOptions {
  user?: CurrentUserDto;
  types?: TypeCatalogDto;
  containers?: ContainerChoiceDto[];
  /** Children keyed by container id; a missing container is empty. */
  children?: Record<string, NodeSummaryDto[]>;
  /** Breadcrumb chains keyed by container id. */
  paths?: Record<string, ContainerPathNodeDto[]>;
  /** Extra handlers, registered after the defaults so they take precedence. */
  handlers?: HttpHandler[];
  /** Receives `"<METHOD> <pathname>"` for every request the app makes. */
  log?: string[];
}

/**
 * Installs the read endpoints a signed-in workspace needs. Tests that care
 * about one endpoint can add a later handler through `handlers` or
 * `server.use(...)`; MSW checks the most recently registered handler first.
 */
export function installWorkspace(options: WorkspaceOptions = {}): void {
  const user = options.user ?? currentUser();
  const types = options.types ?? typeCatalog();
  const containers = options.containers ?? defaultContainers();
  const children = options.children ?? { [ids.home]: [nodeSummary()] };
  const paths = options.paths ?? defaultPaths();
  const log = options.log;

  server.use(
    http.get("/api/auth/me", ({ request }) => {
      record(log, request);
      return HttpResponse.json(user);
    }),
    http.get("/api/types", ({ request }) => {
      record(log, request);
      return HttpResponse.json(types);
    }),
    http.get("/api/containers", ({ request }) => {
      record(log, request);
      return HttpResponse.json(containers);
    }),
    http.get("/api/containers/:containerId/children", ({ request, params }) => {
      record(log, request);
      return HttpResponse.json(children[String(params.containerId)] ?? []);
    }),
    http.get("/api/containers/:containerId/path", ({ request, params }) => {
      record(log, request);
      return HttpResponse.json(paths[String(params.containerId)] ?? []);
    }),
  );

  // Registered separately so a test's handlers are prepended above the defaults.
  if (options.handlers !== undefined) {
    server.use(...options.handlers);
  }
}

export function record(log: string[] | undefined, request: Request): void {
  if (log === undefined) {
    return;
  }
  log.push(`${request.method} ${new URL(request.url).pathname}`);
}

export function countRequests(log: readonly string[], entry: string): number {
  return log.filter((candidate) => candidate === entry).length;
}
