export interface ServiceWorkerLike {
  readonly state: ServiceWorkerState;
  postMessage(message: unknown): void;
  addEventListener(type: "statechange", listener: () => void): void;
  removeEventListener(type: "statechange", listener: () => void): void;
}

export interface ServiceWorkerRegistrationLike {
  readonly installing: ServiceWorkerLike | null;
  readonly waiting: ServiceWorkerLike | null;
  addEventListener(type: "updatefound", listener: () => void): void;
  removeEventListener(type: "updatefound", listener: () => void): void;
}

export interface ServiceWorkerContainerLike {
  readonly controller: ServiceWorkerLike | null;
  register(scriptUrl: string, options?: RegistrationOptions): Promise<ServiceWorkerRegistrationLike>;
  addEventListener(type: "controllerchange", listener: () => void): void;
  removeEventListener(type: "controllerchange", listener: () => void): void;
}

export interface RegisterServiceWorkerOptions {
  onUpdateAvailable: (applyUpdate: () => void) => void;
  isProd?: boolean;
  isSecureContext?: boolean;
  navigatorObj?: { serviceWorker?: ServiceWorkerContainerLike } | null;
  reload?: () => void;
}

export function registerServiceWorker({
  onUpdateAvailable,
  isProd = import.meta.env.PROD,
  isSecureContext = typeof window !== "undefined" && window.isSecureContext,
  navigatorObj = typeof navigator !== "undefined" ? navigator : null,
  reload = () => {
    window.location.reload();
  },
}: RegisterServiceWorkerOptions): () => void {
  const serviceWorker = navigatorObj?.serviceWorker;
  if (!isProd || !isSecureContext || serviceWorker === undefined) {
    return () => undefined;
  }

  let disposed = false;
  let updateRequested = false;
  let hasReloaded = false;
  let notifiedWorker: ServiceWorkerLike | null = null;
  let activeRegistration: ServiceWorkerRegistrationLike | null = null;
  const workerListeners: Array<{ worker: ServiceWorkerLike; listener: () => void }> = [];

  const notifyWaiting = (waitingWorker: ServiceWorkerLike | null): void => {
    if (disposed || waitingWorker === null || waitingWorker === notifiedWorker) {
      return;
    }
    notifiedWorker = waitingWorker;
    onUpdateAvailable(() => {
      if (disposed) {
        return;
      }
      updateRequested = true;
      waitingWorker.postMessage({ type: "SKIP_WAITING" });
    });
  };

  const handleControllerChange = (): void => {
    if (!disposed && updateRequested && !hasReloaded) {
      hasReloaded = true;
      reload();
    }
  };

  const handleUpdateFound = (): void => {
    if (disposed || activeRegistration === null) {
      return;
    }
    const installing = activeRegistration.installing;
    if (installing === null) {
      return;
    }

    const handleStateChange = (): void => {
      if (disposed || activeRegistration === null) {
        return;
      }
      if (installing.state === "installed" && serviceWorker.controller !== null) {
        notifyWaiting(activeRegistration.waiting ?? installing);
      }
    };

    installing.addEventListener("statechange", handleStateChange);
    workerListeners.push({ worker: installing, listener: handleStateChange });
  };

  serviceWorker.addEventListener("controllerchange", handleControllerChange);

  void serviceWorker.register("/sw.js", { scope: "/" }).then(
    (registration) => {
      if (disposed) {
        return;
      }
      activeRegistration = registration;
      if (registration.waiting !== null) {
        notifyWaiting(registration.waiting);
      }
      registration.addEventListener("updatefound", handleUpdateFound);
    },
    () => {
      // Service worker registration is progressive enhancement; ignore failures on unsupported hosts.
    },
  );

  return () => {
    disposed = true;
    serviceWorker.removeEventListener("controllerchange", handleControllerChange);
    if (activeRegistration !== null) {
      activeRegistration.removeEventListener("updatefound", handleUpdateFound);
    }
    for (const { worker, listener } of workerListeners) {
      worker.removeEventListener("statechange", listener);
    }
  };
}
