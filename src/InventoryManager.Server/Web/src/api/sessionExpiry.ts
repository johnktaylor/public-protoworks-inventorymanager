type SessionExpiredListener = () => void;

let listener: SessionExpiredListener | null = null;

/**
 * The HTTP layer reports a 401 here so the application can drop back to the
 * login screen from anywhere, without threading a callback through every
 * request. The auth provider owns the only listener.
 */
export function setSessionExpiredListener(next: SessionExpiredListener | null): void {
  listener = next;
}

export function notifySessionExpired(): void {
  listener?.();
}
