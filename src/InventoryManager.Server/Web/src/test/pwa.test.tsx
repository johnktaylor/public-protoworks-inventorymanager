import { act, cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { HttpResponse, http } from "msw";
import { afterEach, describe, expect, it, vi } from "vitest";
import App from "../App";
import { AuthProvider } from "../auth/AuthProvider";
import { UpdateBanner } from "../components/UpdateBanner";
import { usePwaInstall } from "../hooks/usePwaInstall";
import { registerServiceWorker } from "../pwa/serviceWorker";
import type {
  ServiceWorkerContainerLike,
  ServiceWorkerLike,
  ServiceWorkerRegistrationLike,
} from "../pwa/serviceWorker";
import { openHeaderControls, renderSignedIn } from "./helpers/renderApp";
import { server } from "./mocks/server";
import { installWorkspace } from "./mocks/workspace";

interface BuiltinProcess {
  getBuiltinModule?(id: string): unknown;
}

interface NodeFs {
  existsSync(path: string): boolean;
  readFileSync(path: string, encoding: string): string;
}

interface NodePath {
  dirname(p: string): string;
  join(...paths: string[]): string;
  resolve(...paths: string[]): string;
}

interface NodeUrl {
  fileURLToPath(url: string): string;
}

interface NodeVm {
  runInNewContext(code: string, context: Record<string, unknown>): unknown;
}

function getNodeModules(): { fs: NodeFs; path: NodePath; vm: NodeVm; webRoot: string } {
  const proc = (globalThis as unknown as { process?: BuiltinProcess }).process;
  if (!proc?.getBuiltinModule) {
    throw new Error("Node builtin module loader is unavailable.");
  }
  const fs = proc.getBuiltinModule("node:fs") as NodeFs;
  const path = proc.getBuiltinModule("node:path") as NodePath;
  const url = proc.getBuiltinModule("node:url") as NodeUrl;
  const vm = proc.getBuiltinModule("node:vm") as NodeVm;
  const testDir = path.dirname(url.fileURLToPath(import.meta.url));
  const webRoot = path.resolve(testDir, "../..");
  return { fs, path, vm, webRoot };
}

class FakeWorker implements ServiceWorkerLike {
  state: ServiceWorkerState;
  readonly postedMessages: unknown[] = [];
  readonly listeners = new Set<() => void>();

  constructor(state: ServiceWorkerState = "installing") {
    this.state = state;
  }

  postMessage(message: unknown): void {
    this.postedMessages.push(message);
  }

  addEventListener(_type: "statechange", listener: () => void): void {
    this.listeners.add(listener);
  }

  removeEventListener(_type: "statechange", listener: () => void): void {
    this.listeners.delete(listener);
  }

  setState(next: ServiceWorkerState): void {
    this.state = next;
    for (const listener of [...this.listeners]) {
      listener();
    }
  }
}

class FakeRegistration implements ServiceWorkerRegistrationLike {
  installing: FakeWorker | null = null;
  waiting: FakeWorker | null = null;
  readonly listeners = new Set<() => void>();

  addEventListener(_type: "updatefound", listener: () => void): void {
    this.listeners.add(listener);
  }

  removeEventListener(_type: "updatefound", listener: () => void): void {
    this.listeners.delete(listener);
  }

  triggerUpdateFound(worker: FakeWorker): void {
    this.installing = worker;
    for (const listener of [...this.listeners]) {
      listener();
    }
  }
}

class FakeServiceWorkerContainer implements ServiceWorkerContainerLike {
  controller: FakeWorker | null;
  readonly registration: FakeRegistration;
  readonly registerMock = vi.fn<ServiceWorkerContainerLike["register"]>();
  readonly listeners = new Set<() => void>();

  constructor(options: { controller?: FakeWorker | null; registration?: FakeRegistration } = {}) {
    this.controller = options.controller ?? null;
    this.registration = options.registration ?? new FakeRegistration();
    this.registerMock.mockResolvedValue(this.registration);
  }

  register(scriptUrl: string, options?: RegistrationOptions): Promise<ServiceWorkerRegistrationLike> {
    return this.registerMock(scriptUrl, options);
  }

  addEventListener(_type: "controllerchange", listener: () => void): void {
    this.listeners.add(listener);
  }

  removeEventListener(_type: "controllerchange", listener: () => void): void {
    this.listeners.delete(listener);
  }

  triggerControllerChange(): void {
    for (const listener of [...this.listeners]) {
      listener();
    }
  }
}

function createBeforeInstallPromptEvent(outcome: "accepted" | "dismissed" = "accepted"): {
  event: Event;
  prompt: ReturnType<typeof vi.fn<() => Promise<void>>>;
} {
  const prompt = vi.fn<() => Promise<void>>().mockResolvedValue(undefined);
  const event = new Event("beforeinstallprompt", { cancelable: true });
  Object.defineProperty(event, "prompt", { value: prompt });
  Object.defineProperty(event, "userChoice", {
    value: Promise.resolve({ outcome, platform: "web" }),
  });
  return { event, prompt };
}

const originalMatchMedia = Object.getOwnPropertyDescriptor(window, "matchMedia");

afterEach(() => {
  if (originalMatchMedia === undefined) {
    delete (window as unknown as Record<string, unknown>).matchMedia;
  } else {
    Object.defineProperty(window, "matchMedia", originalMatchMedia);
  }
});

function mockStandaloneMedia(matches: boolean): {
  setMatches: (next: boolean) => void;
  listeners: Set<() => void>;
} {
  let current = matches;
  const listeners = new Set<() => void>();
  const mockImpl = (query: string) => ({
    get matches() {
      return query === "(display-mode: standalone)" ? current : false;
    },
    media: query,
    onchange: null,
    addEventListener: (_type: string, listener: EventListenerOrEventListenerObject) => {
      if (typeof listener === "function") {
        listeners.add(() => {
          listener(new Event("change"));
        });
      }
    },
    removeEventListener: vi.fn(),
    addListener: vi.fn(),
    removeListener: vi.fn(),
    dispatchEvent: vi.fn(() => true),
  });
  Object.defineProperty(window, "matchMedia", {
    configurable: true,
    writable: true,
    value: vi.fn(mockImpl),
  });
  return {
    setMatches(next: boolean) {
      current = next;
      for (const listener of listeners) {
        listener();
      }
    },
    listeners,
  };
}

describe("registerServiceWorker", () => {
  it("skips registration when not in production, not in a secure context, or unsupported", () => {
    const container = new FakeServiceWorkerContainer();
    const onUpdateAvailable = vi.fn();

    const cleanupNonProd = registerServiceWorker({
      onUpdateAvailable,
      isProd: false,
      isSecureContext: true,
      navigatorObj: { serviceWorker: container },
    });
    cleanupNonProd();

    const cleanupInsecure = registerServiceWorker({
      onUpdateAvailable,
      isProd: true,
      isSecureContext: false,
      navigatorObj: { serviceWorker: container },
    });
    cleanupInsecure();

    const cleanupUnsupported = registerServiceWorker({
      onUpdateAvailable,
      isProd: true,
      isSecureContext: true,
      navigatorObj: {},
    });
    cleanupUnsupported();

    expect(container.registerMock).not.toHaveBeenCalled();
    expect(onUpdateAvailable).not.toHaveBeenCalled();
  });

  it("registers /sw.js, surfaces waiting worker, posts SKIP_WAITING, and reloads once only when requested", async () => {
    const waiting = new FakeWorker("installed");
    const registration = new FakeRegistration();
    registration.waiting = waiting;
    const container = new FakeServiceWorkerContainer({
      controller: new FakeWorker("activated"),
      registration,
    });
    const reload = vi.fn();
    let capturedApply: (() => void) | null = null;

    const cleanup = registerServiceWorker({
      onUpdateAvailable: (apply) => {
        capturedApply = apply;
      },
      isProd: true,
      isSecureContext: true,
      navigatorObj: { serviceWorker: container },
      reload,
    });

    await waitFor(() => {
      expect(container.registerMock).toHaveBeenCalledWith("/sw.js", { scope: "/" });
      expect(capturedApply).not.toBeNull();
    });

    // Controller change before applyUpdate (e.g. initial claim) must not reload.
    container.triggerControllerChange();
    expect(reload).not.toHaveBeenCalled();

    capturedApply!();
    expect(waiting.postedMessages).toEqual([{ type: "SKIP_WAITING" }]);

    // Subsequent controllerchange reloads exactly once.
    container.triggerControllerChange();
    container.triggerControllerChange();
    expect(reload).toHaveBeenCalledTimes(1);

    cleanup();
    expect(container.listeners.size).toBe(0);
    expect(registration.listeners.size).toBe(0);
  });

  it("surfaces updatefound only when an existing controller is present and removes all listeners on cleanup", async () => {
    // 1. First install (controller is null) must NOT notify update.
    const firstContainer = new FakeServiceWorkerContainer({ controller: null });
    const firstOnUpdate = vi.fn();
    const cleanupFirst = registerServiceWorker({
      onUpdateAvailable: firstOnUpdate,
      isProd: true,
      isSecureContext: true,
      navigatorObj: { serviceWorker: firstContainer },
    });
    await waitFor(() => {
      expect(firstContainer.registerMock).toHaveBeenCalledTimes(1);
    });
    const firstInstalling = new FakeWorker("installing");
    firstContainer.registration.triggerUpdateFound(firstInstalling);
    firstInstalling.setState("installed");
    expect(firstOnUpdate).not.toHaveBeenCalled();
    cleanupFirst();
    expect(firstInstalling.listeners.size).toBe(0);

    // 2. Subsequent install (controller exists) notifies update once installed.
    const activeContainer = new FakeServiceWorkerContainer({
      controller: new FakeWorker("activated"),
    });
    const activeOnUpdate = vi.fn();
    const cleanupActive = registerServiceWorker({
      onUpdateAvailable: activeOnUpdate,
      isProd: true,
      isSecureContext: true,
      navigatorObj: { serviceWorker: activeContainer },
    });
    await waitFor(() => {
      expect(activeContainer.registerMock).toHaveBeenCalledTimes(1);
    });
    const nextInstalling = new FakeWorker("installing");
    activeContainer.registration.triggerUpdateFound(nextInstalling);
    expect(activeOnUpdate).not.toHaveBeenCalled();
    nextInstalling.setState("installed");
    expect(activeOnUpdate).toHaveBeenCalledTimes(1);

    cleanupActive();
    expect(activeContainer.listeners.size).toBe(0);
    expect(activeContainer.registration.listeners.size).toBe(0);
    expect(nextInstalling.listeners.size).toBe(0);
  });
});

describe("PWA install prompt and UpdateBanner UI", () => {
  it("renders UpdateBanner with Reload and Dismiss actions", async () => {
    const user = userEvent.setup();
    const onReload = vi.fn();
    const onDismiss = vi.fn();

    render(<UpdateBanner onReload={onReload} onDismiss={onDismiss} />);

    const banner = screen.getByRole("status");
    expect(banner).toHaveTextContent("A new version of Inventory Manager is available.");

    await user.click(screen.getByRole("button", { name: "Reload" }));
    expect(onReload).toHaveBeenCalledTimes(1);

    await user.click(screen.getByRole("button", { name: "Dismiss" }));
    expect(onDismiss).toHaveBeenCalledTimes(1);
  });

  it("shows Install app on Workspace when beforeinstallprompt fires, prompts on click, and hides on appinstalled", async () => {
    mockStandaloneMedia(false);
    const user = await renderSignedIn();
    await openHeaderControls(user);

    expect(screen.queryByRole("button", { name: "Install app" })).not.toBeInTheDocument();

    const { event: promptEvent1, prompt: prompt1 } = createBeforeInstallPromptEvent("accepted");
    act(() => {
      window.dispatchEvent(promptEvent1);
    });
    expect(promptEvent1.defaultPrevented).toBe(true);

    const installButton = await screen.findByRole("button", { name: "Install app" });
    await user.click(installButton);
    expect(prompt1).toHaveBeenCalledTimes(1);
    await waitFor(() => {
      expect(screen.queryByRole("button", { name: "Install app" })).not.toBeInTheDocument();
    });

    // Firing again then receiving appinstalled hides the button.
    const { event: promptEvent2 } = createBeforeInstallPromptEvent("dismissed");
    act(() => {
      window.dispatchEvent(promptEvent2);
    });
    expect(await screen.findByRole("button", { name: "Install app" })).toBeInTheDocument();

    act(() => {
      window.dispatchEvent(new Event("appinstalled"));
    });
    await waitFor(() => {
      expect(screen.queryByRole("button", { name: "Install app" })).not.toBeInTheDocument();
    });
  });

  it("shows Install app on LoginScreen when installable and hides it in standalone mode", async () => {
    mockStandaloneMedia(false);
    server.use(
      http.get("/api/auth/me", () => new HttpResponse(null, { status: 401 })),
    );
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <App />
      </AuthProvider>,
    );

    await screen.findByRole("button", { name: "Sign in" });
    await act(async () => {});
    expect(screen.queryByRole("button", { name: "Install app" })).not.toBeInTheDocument();

    const { event, prompt } = createBeforeInstallPromptEvent("accepted");
    act(() => {
      window.dispatchEvent(event);
    });
    expect(event.defaultPrevented).toBe(true);

    const installButton = await screen.findByRole("button", { name: "Install app" });
    await user.click(installButton);
    expect(prompt).toHaveBeenCalledTimes(1);

    // Standalone display mode suppresses Install app even if beforeinstallprompt fires.
    cleanup();
    mockStandaloneMedia(true);
    render(
      <AuthProvider>
        <App />
      </AuthProvider>,
    );
    await screen.findByRole("button", { name: "Sign in" });
    await act(async () => {});
    const { event: standalonePrompt } = createBeforeInstallPromptEvent("accepted");
    act(() => {
      window.dispatchEvent(standalonePrompt);
    });
    expect(screen.queryByRole("button", { name: "Install app" })).not.toBeInTheDocument();
  });

  it("preserves beforeinstallprompt fired during checking or on LoginScreen across sign-in into Workspace", async () => {
    mockStandaloneMedia(false);
    let resolveSessionCheck!: () => void;
    const sessionCheckGate = new Promise<void>((resolve) => {
      resolveSessionCheck = resolve;
    });
    let signedIn = false;

    installWorkspace();
    server.use(
      http.get("/api/auth/me", async () => {
        if (!signedIn) {
          await sessionCheckGate;
          return new HttpResponse(null, { status: 401 });
        }
        return HttpResponse.json({ id: "u1", userName: "steward" });
      }),
      http.post("/api/auth/login", () => {
        signedIn = true;
        return new HttpResponse(null, { status: 204 });
      }),
    );

    const user = userEvent.setup();
    render(
      <AuthProvider>
        <App />
      </AuthProvider>,
    );

    // 1. Fire beforeinstallprompt while status === "checking".
    await screen.findByText("Checking your session…");
    await act(async () => {});
    const { event: earlyEvent, prompt: earlyPrompt } = createBeforeInstallPromptEvent("accepted");
    act(() => {
      window.dispatchEvent(earlyEvent);
    });
    expect(earlyEvent.defaultPrevented).toBe(true);

    // Finish session check -> transitions to LoginScreen and keeps Install app available.
    resolveSessionCheck();
    await screen.findByRole("button", { name: "Sign in" });
    expect(screen.getByRole("button", { name: "Install app" })).toBeInTheDocument();

    // 2. Sign in -> transitions to Workspace and STILL keeps the deferred prompt available.
    await user.type(screen.getByRole("textbox", { name: "User name" }), "steward");
    await user.type(screen.getByLabelText(/Password/i), "correct horse battery");
    await user.click(screen.getByRole("button", { name: "Sign in" }));

    await screen.findByRole("button", { name: /^Controls/i });
    await openHeaderControls(user);
    const workspaceInstall = screen.getByRole("button", { name: "Install app" });
    await user.click(workspaceInstall);
    expect(earlyPrompt).toHaveBeenCalledTimes(1);
    await waitFor(() => {
      expect(screen.queryByRole("button", { name: "Install app" })).not.toBeInTheDocument();
    });
  });

  it("handles a rejected prompt() call in usePwaInstall cleanly without throwing", async () => {
    mockStandaloneMedia(false);
    let capturedPromptInstall: (() => Promise<boolean>) | null = null;
    function Harness() {
      const { canInstall, promptInstall } = usePwaInstall();
      capturedPromptInstall = promptInstall;
      return <span>{canInstall ? "ready" : "idle"}</span>;
    }

    render(<Harness />);
    await act(async () => {});

    const failingEvent = new Event("beforeinstallprompt", { cancelable: true });
    Object.defineProperty(failingEvent, "prompt", {
      value: vi.fn<() => Promise<void>>().mockRejectedValue(new Error("prompt rejected")),
    });
    Object.defineProperty(failingEvent, "userChoice", {
      value: Promise.resolve({ outcome: "dismissed", platform: "web" }),
    });

    act(() => {
      window.dispatchEvent(failingEvent);
    });
    expect(screen.getByText("ready")).toBeInTheDocument();

    let outcome = true;
    await act(async () => {
      outcome = await capturedPromptInstall!();
    });
    expect(outcome).toBe(false);
    expect(screen.getByText("idle")).toBeInTheDocument();
  });
});

describe("PWA manifest, icons, and service worker script", () => {
  it("ships a valid manifest.webmanifest with existing icon files and no favicon.ico", () => {
    const { fs, path, webRoot } = getNodeModules();
    const manifestPath = path.join(webRoot, "public", "manifest.webmanifest");
    const raw = fs.readFileSync(manifestPath, "utf8");
    const manifest = JSON.parse(raw) as {
      id: string;
      name: string;
      short_name: string;
      start_url: string;
      scope: string;
      display: string;
      icons: Array<{ src: string; sizes: string; type: string; purpose?: string }>;
    };

    expect(manifest.id).toBe("/");
    expect(manifest.name).toBe("Inventory Manager");
    expect(manifest.short_name).toBe("Inventory");
    expect(manifest.start_url).toBe("/");
    expect(manifest.scope).toBe("/");
    expect(manifest.display).toBe("standalone");
    expect(manifest.icons.length).toBeGreaterThanOrEqual(3);

    for (const icon of manifest.icons) {
      const iconPath = path.join(webRoot, "public", icon.src.replace(/^\//, ""));
      expect(fs.existsSync(iconPath)).toBe(true);
    }

    expect(fs.existsSync(path.join(webRoot, "public", "icons", "apple-touch-icon.png"))).toBe(true);
    expect(fs.existsSync(path.join(webRoot, "public", "favicon.ico"))).toBe(false);
  });

  it("enforces sw.js install/activate cleanup, /api and /sw.js bypass, navigate fallback, and /assets caching", async () => {
    const { fs, path, vm, webRoot } = getNodeModules();
    const swSource = fs.readFileSync(path.join(webRoot, "public", "sw.js"), "utf8");

    const store = new Map<string, Map<string, Response>>();
    const addAllCalls: string[][] = [];
    const deletedCaches: string[] = [];

    function getBucket(name: string): Map<string, Response> {
      let bucket = store.get(name);
      if (bucket === undefined) {
        bucket = new Map<string, Response>();
        store.set(name, bucket);
      }
      return bucket;
    }

    function makeCacheHandle(name: string) {
      const bucket = getBucket(name);
      return {
        addAll: (urls: string[]) => {
          addAllCalls.push(urls);
          for (const entry of urls) {
            bucket.set(entry, new Response(`cached:${entry}`, { status: 200 }));
          }
          return Promise.resolve();
        },
        put: (req: string | Request, res: Response) => {
          const key = typeof req === "string" ? req : new URL(req.url).pathname;
          bucket.set(key, res);
          return Promise.resolve();
        },
        match: (req: string | Request) => {
          const key = typeof req === "string" ? req : new URL(req.url).pathname;
          return Promise.resolve(bucket.get(key));
        },
      };
    }

    const cachesMock = {
      open: (name: string) => Promise.resolve(makeCacheHandle(name)),
      keys: () => Promise.resolve([...store.keys()]),
      delete: (name: string) => {
        deletedCaches.push(name);
        return Promise.resolve(store.delete(name));
      },
    };

    const swListeners = new Map<string, Array<(event: Record<string, unknown>) => void>>();
    const skipWaitingMock = vi.fn().mockResolvedValue(undefined);
    const claimMock = vi.fn().mockResolvedValue(undefined);
    const fetchMock = vi.fn<(req: Request) => Promise<Response>>();

    const selfObj: Record<string, unknown> = {
      location: { origin: "https://inventory.local" },
      skipWaiting: skipWaitingMock,
      clients: { claim: claimMock },
      addEventListener: (type: string, listener: (event: Record<string, unknown>) => void) => {
        const list = swListeners.get(type) ?? [];
        list.push(listener);
        swListeners.set(type, list);
      },
    };

    vm.runInNewContext(swSource, {
      self: selfObj,
      caches: cachesMock,
      fetch: fetchMock,
      URL,
      Response,
      Promise,
    });

    // 1. install caches shell URLs without calling skipWaiting()
    const installWaits: Promise<unknown>[] = [];
    for (const listener of swListeners.get("install") ?? []) {
      listener({
        waitUntil: (p: Promise<unknown>) => {
          installWaits.push(p);
        },
      });
    }
    await Promise.all(installWaits);
    expect(addAllCalls).toEqual([
      [
        "/index.html",
        "/manifest.webmanifest",
        "/icons/icon-192.png",
        "/icons/icon-512.png",
        "/icons/icon-512-maskable.png",
        "/icons/apple-touch-icon.png",
      ],
    ]);
    expect(skipWaitingMock).not.toHaveBeenCalled();

    // 2. activate removes stale inventory-manager-shell-* caches, keeps unrelated caches, and claims clients
    store.set("inventory-manager-shell-v0", new Map());
    store.set("unrelated-cache", new Map());
    const activateWaits: Promise<unknown>[] = [];
    for (const listener of swListeners.get("activate") ?? []) {
      listener({
        waitUntil: (p: Promise<unknown>) => {
          activateWaits.push(p);
        },
      });
    }
    await Promise.all(activateWaits);
    expect(deletedCaches).toEqual(["inventory-manager-shell-v0"]);
    expect(store.has("unrelated-cache")).toBe(true);
    expect(store.has("inventory-manager-shell-v1")).toBe(true);
    expect(claimMock).toHaveBeenCalledTimes(1);

    // 3. message SKIP_WAITING ignores cross-origin senders and invokes skipWaiting only for same-origin
    for (const listener of swListeners.get("message") ?? []) {
      listener({ origin: "https://evil.example", data: { type: "SKIP_WAITING" } });
    }
    expect(skipWaitingMock).not.toHaveBeenCalled();

    for (const listener of swListeners.get("message") ?? []) {
      listener({ origin: "https://inventory.local", data: { type: "SKIP_WAITING" } });
    }
    expect(skipWaitingMock).toHaveBeenCalledTimes(1);

    function dispatchFetch(request: { url: string; method?: string; mode?: string }): Promise<Response> | null {
      let responded: Promise<Response> | null = null;
      const reqObj = {
        url: request.url,
        method: request.method ?? "GET",
        mode: request.mode ?? "cors",
      };
      for (const listener of swListeners.get("fetch") ?? []) {
        listener({
          request: reqObj,
          respondWith: (p: Promise<Response>) => {
            responded = p;
          },
        });
      }
      return responded;
    }

    function requireFetchResponse(request: {
      url: string;
      method?: string;
      mode?: string;
    }): Promise<Response> {
      const response = dispatchFetch(request);
      expect(response).not.toBeNull();
      if (response === null) {
        throw new Error(`Expected service worker to handle ${request.url}`);
      }
      return response;
    }

    // 4. Bypass non-GET, cross-origin, /api, /api/* (case-insensitive), and /sw.js (case-insensitive)
    expect(dispatchFetch({ url: "https://inventory.local/api/items", method: "POST" })).toBeNull();
    expect(dispatchFetch({ url: "https://inventory.local/api", method: "GET" })).toBeNull();
    expect(dispatchFetch({ url: "https://inventory.local/Api", method: "GET" })).toBeNull();
    expect(dispatchFetch({ url: "https://inventory.local/api/types", method: "GET" })).toBeNull();
    expect(dispatchFetch({ url: "https://inventory.local/API/types", method: "GET" })).toBeNull();
    expect(dispatchFetch({ url: "https://inventory.local/API/types", method: "GET", mode: "navigate" })).toBeNull();
    expect(dispatchFetch({ url: "https://evil.example/assets/app.js", method: "GET" })).toBeNull();
    expect(dispatchFetch({ url: "https://inventory.local/sw.js", method: "GET" })).toBeNull();
    expect(dispatchFetch({ url: "https://inventory.local/SW.JS", method: "GET" })).toBeNull();

    // 5. Navigate: network-first caches basic 200 text/html under "/index.html" and falls back on network failure
    const htmlRes = new Response("<html>fresh</html>", {
      status: 200,
      headers: { "Content-Type": "text/html; charset=utf-8" },
    });
    Object.defineProperty(htmlRes, "type", { value: "basic" });
    fetchMock.mockResolvedValueOnce(htmlRes);

    const navResponse = await requireFetchResponse({
      url: "https://inventory.local/containers/123",
      method: "GET",
      mode: "navigate",
    });
    expect(await navResponse.text()).toBe("<html>fresh</html>");

    // Offline fallback returns cached "/index.html"
    fetchMock.mockRejectedValueOnce(new Error("offline"));
    const cachedFallback = await requireFetchResponse({
      url: "https://inventory.local/containers/456",
      method: "GET",
      mode: "navigate",
    });
    expect(cachedFallback.status).toBe(200);
    expect(await cachedFallback.text()).toBe("<html>fresh</html>");

    // Offline with no cached "/index.html" returns 503 HTML fallback
    store.get("inventory-manager-shell-v1")?.delete("/index.html");
    fetchMock.mockRejectedValueOnce(new Error("offline"));
    const offlineFallback = await requireFetchResponse({
      url: "https://inventory.local/",
      method: "GET",
      mode: "navigate",
    });
    expect(offlineFallback.status).toBe(503);
    expect(offlineFallback.headers.get("Content-Type")).toBe("text/html; charset=utf-8");

    // 6. /assets/*: cache-first caches basic 200 and serves subsequent hits without fetch; skips 206 and opaque responses
    const assetRes = new Response("console.log(1)", {
      status: 200,
      headers: { "Content-Type": "text/javascript" },
    });
    Object.defineProperty(assetRes, "type", { value: "basic" });
    fetchMock.mockResolvedValueOnce(assetRes);

    const firstAsset = await requireFetchResponse({ url: "https://inventory.local/assets/index-abc.js" });
    expect(await firstAsset.text()).toBe("console.log(1)");
    expect(fetchMock).toHaveBeenCalledTimes(4);

    const secondAsset = await requireFetchResponse({ url: "https://inventory.local/assets/index-abc.js" });
    expect(await secondAsset.text()).toBe("console.log(1)");
    expect(fetchMock).toHaveBeenCalledTimes(4);

    // 206 Partial Content and opaque responses must NOT be cached
    const partialRes = new Response("part", { status: 206 });
    Object.defineProperty(partialRes, "type", { value: "basic" });
    fetchMock.mockResolvedValueOnce(partialRes);
    const partialOut = await requireFetchResponse({ url: "https://inventory.local/assets/partial.js" });
    expect(partialOut.status).toBe(206);
    expect(store.get("inventory-manager-shell-v1")?.has("/assets/partial.js")).toBe(false);

    const opaqueRes = new Response("opaque", { status: 200 });
    Object.defineProperty(opaqueRes, "type", { value: "opaque" });
    fetchMock.mockResolvedValueOnce(opaqueRes);
    const opaqueOut = await requireFetchResponse({ url: "https://inventory.local/assets/opaque.js" });
    expect(opaqueOut.type).toBe("opaque");
    expect(store.get("inventory-manager-shell-v1")?.has("/assets/opaque.js")).toBe(false);

    // 7. /icons/* and /manifest.webmanifest: network-first updates cache on basic 200 and falls back to cache on error
    const freshManifest = new Response('{"name":"Updated"}', {
      status: 200,
      headers: { "Content-Type": "application/manifest+json" },
    });
    Object.defineProperty(freshManifest, "type", { value: "basic" });
    fetchMock.mockResolvedValueOnce(freshManifest);

    const manifestNetwork = await requireFetchResponse({
      url: "https://inventory.local/manifest.webmanifest",
    });
    expect(await manifestNetwork.text()).toBe('{"name":"Updated"}');

    fetchMock.mockRejectedValueOnce(new Error("offline"));
    const manifestFallback = await requireFetchResponse({
      url: "https://inventory.local/manifest.webmanifest",
    });
    expect(await manifestFallback.text()).toBe('{"name":"Updated"}');

    fetchMock.mockRejectedValueOnce(new Error("offline"));
    const iconFallback = await requireFetchResponse({
      url: "https://inventory.local/icons/icon-192.png",
    });
    expect(await iconFallback.text()).toBe("cached:/icons/icon-192.png");
  });
});
