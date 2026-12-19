const CACHE_NAME = "inventory-manager-shell-v1";
const SHELL_URLS = [
  "/index.html",
  "/manifest.webmanifest",
  "/icons/icon-192.png",
  "/icons/icon-512.png",
  "/icons/icon-512-maskable.png",
  "/icons/apple-touch-icon.png",
];

self.addEventListener("install", (event) => {
  event.waitUntil(
    caches.open(CACHE_NAME).then((cache) => cache.addAll(SHELL_URLS)),
  );
});

self.addEventListener("activate", (event) => {
  event.waitUntil(
    caches
      .keys()
      .then((keys) =>
        Promise.all(
          keys
            .filter(
              (key) =>
                key.startsWith("inventory-manager-shell-") &&
                key !== CACHE_NAME,
            )
            .map((key) => caches.delete(key)),
        ),
      )
      .then(() => self.clients.claim()),
  );
});

self.addEventListener("message", (event) => {
  if (event.origin !== self.location.origin) {
    return;
  }

  if (event.data && event.data.type === "SKIP_WAITING") {
    void self.skipWaiting();
  }
});

self.addEventListener("fetch", (event) => {
  const { request } = event;
  if (request.method !== "GET") {
    return;
  }

  const url = new URL(request.url);
  if (url.origin !== self.location.origin) {
    return;
  }

  const pathname = url.pathname.toLowerCase();
  if (
    pathname === "/api" ||
    pathname.startsWith("/api/") ||
    pathname === "/sw.js"
  ) {
    return;
  }

  if (request.mode === "navigate") {
    event.respondWith(handleNavigate(request));
    return;
  }

  if (pathname.startsWith("/assets/")) {
    event.respondWith(handleCacheFirst(request));
    return;
  }

  if (
    pathname.startsWith("/icons/") ||
    pathname === "/manifest.webmanifest"
  ) {
    event.respondWith(handleNetworkFirst(request));
  }
});

async function handleNavigate(request) {
  const cache = await caches.open(CACHE_NAME);
  try {
    const response = await fetch(request);
    const contentType = (
      response.headers.get("content-type") || ""
    ).toLowerCase();
    if (
      response.status === 200 &&
      response.type === "basic" &&
      contentType.includes("text/html")
    ) {
      await cache.put("/index.html", response.clone());
    }
    return response;
  } catch {
    const cached = await cache.match("/index.html");
    if (cached) {
      return cached;
    }
    return new Response(
      '<!doctype html><html lang="en"><head><meta charset="utf-8" /><meta name="viewport" content="width=device-width, initial-scale=1" /><title>Inventory Manager — Offline</title></head><body><main><h1>Inventory Manager is offline</h1><p>Reconnect to the server and reload to continue.</p></main></body></html>',
      {
        status: 503,
        statusText: "Service Unavailable",
        headers: { "Content-Type": "text/html; charset=utf-8" },
      },
    );
  }
}

async function handleCacheFirst(request) {
  const cache = await caches.open(CACHE_NAME);
  const cached = await cache.match(request);
  if (cached) {
    return cached;
  }
  const response = await fetch(request);
  if (response.status === 200 && response.type === "basic") {
    await cache.put(request, response.clone());
  }
  return response;
}

async function handleNetworkFirst(request) {
  const cache = await caches.open(CACHE_NAME);
  try {
    const response = await fetch(request);
    if (response.status === 200 && response.type === "basic") {
      await cache.put(request, response.clone());
    }
    return response;
  } catch (error) {
    const cached = await cache.match(request);
    if (cached) {
      return cached;
    }
    throw error;
  }
}
