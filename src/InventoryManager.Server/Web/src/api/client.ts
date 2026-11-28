import { notifySessionExpired } from "./sessionExpiry";

export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  instance?: string;
  errors?: Record<string, string[]>;
}

export type HttpMethod = "GET" | "POST" | "PUT" | "DELETE";

/**
 * Abandons a request that never answers, so a stalled save cannot leave a dialog
 * busy forever (the caller's `finally` still runs on the rejection).
 */
const DEFAULT_REQUEST_TIMEOUT_MS = 30_000;

const NETWORK_MESSAGE = "Cannot reach the server. Check your connection and try again.";
const TIMEOUT_MESSAGE = "The server did not respond in time. Try again.";

export interface RequestOptions {
  method?: HttpMethod;
  body?: unknown;
  signal?: AbortSignal;
  /**
   * Defaults to true. Set false for endpoints where a 401 is a credential
   * check rather than an ended session (login and change password).
   */
  notifySessionExpiry?: boolean;
  /** Overrides {@link DEFAULT_REQUEST_TIMEOUT_MS} for this request. */
  timeoutMs?: number;
}

export interface ApiErrorOptions {
  problem?: ProblemDetails | null;
  timedOut?: boolean;
}

/**
 * A failed API call. `status` is the HTTP status, or 0 when no response arrived
 * (offline, DNS, refused connection, or a timeout).
 */
export class ApiError extends Error {
  readonly status: number;
  readonly problem: ProblemDetails | null;
  readonly timedOut: boolean;

  constructor(status: number, message: string, options: ApiErrorOptions = {}) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.problem = options.problem ?? null;
    this.timedOut = options.timedOut ?? false;
  }

  get isNetworkError(): boolean {
    return this.status === 0;
  }

  get isUnauthorized(): boolean {
    return this.status === 401;
  }
}

const REQUEST_HEADERS: Record<string, string> = {
  Accept: "application/json",
  "Content-Type": "application/json",
};

interface ComposedSignal {
  signal: AbortSignal;
  timedOut: () => boolean;
  release: () => void;
}

/** Combines the caller's cancellation with a request timeout. */
function composeAbortSignal(
  callerSignal: AbortSignal | undefined,
  timeoutMs: number,
): ComposedSignal {
  const controller = new AbortController();
  let timedOut = false;

  const timer = setTimeout(() => {
    timedOut = true;
    controller.abort();
  }, timeoutMs);

  const forwardAbort = (): void => {
    controller.abort();
  };

  if (callerSignal !== undefined) {
    if (callerSignal.aborted) {
      controller.abort();
    } else {
      callerSignal.addEventListener("abort", forwardAbort, { once: true });
    }
  }

  return {
    signal: controller.signal,
    timedOut: () => timedOut,
    release: () => {
      clearTimeout(timer);
      callerSignal?.removeEventListener("abort", forwardAbort);
    },
  };
}

async function send(path: string, options: RequestOptions): Promise<Response> {
  const requestSignal = composeAbortSignal(
    options.signal,
    options.timeoutMs ?? DEFAULT_REQUEST_TIMEOUT_MS,
  );

  try {
    return await fetch(path, {
      method: options.method ?? "GET",
      // The session cookie is HttpOnly; the browser attaches it for us.
      credentials: "include",
      headers: REQUEST_HEADERS,
      body: options.body === undefined ? null : JSON.stringify(options.body),
      signal: requestSignal.signal,
    });
  } catch (error) {
    if (requestSignal.timedOut()) {
      throw new ApiError(0, TIMEOUT_MESSAGE, { timedOut: true });
    }
    if (isAbortError(error)) {
      throw error;
    }
    throw new ApiError(0, NETWORK_MESSAGE);
  } finally {
    requestSignal.release();
  }
}

async function throwIfNotOk(response: Response, options: RequestOptions): Promise<void> {
  if (response.ok) {
    return;
  }

  const problem = await readProblem(response);
  if (response.status === 401 && options.notifySessionExpiry !== false) {
    notifySessionExpired();
  }
  throw new ApiError(response.status, describeProblem(response.status, problem), { problem });
}

/** Performs a request whose successful response carries a JSON body. */
export async function requestJson<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const response = await send(path, options);
  await throwIfNotOk(response, options);

  try {
    // The server owns this shape; the DTOs in `types.ts` describe the contract.
    const payload: unknown = await response.json();
    return payload as T;
  } catch (error) {
    if (isAbortError(error)) {
      throw error;
    }
    throw new ApiError(response.status, "The server returned an unexpected response.");
  }
}

/** Performs a request whose successful response carries no body. */
export async function requestNoContent(path: string, options: RequestOptions = {}): Promise<void> {
  const response = await send(path, options);
  await throwIfNotOk(response, options);
}

export function toApiError(error: unknown): ApiError {
  if (error instanceof ApiError) {
    return error;
  }
  if (isAbortError(error)) {
    return new ApiError(0, "The request was cancelled.");
  }
  return new ApiError(-1, "Something went wrong. Please try again.");
}

function isAbortError(error: unknown): boolean {
  if (typeof error !== "object" || error === null) {
    return false;
  }
  return "name" in error && error.name === "AbortError";
}

async function readProblem(response: Response): Promise<ProblemDetails | null> {
  const contentType = response.headers.get("content-type") ?? "";
  if (!contentType.toLowerCase().includes("json")) {
    return null;
  }

  const payload: unknown = await response.json().catch(() => null);
  return isProblemDetails(payload) ? payload : null;
}

function isProblemDetails(value: unknown): value is ProblemDetails {
  return typeof value === "object" && value !== null;
}

/**
 * Statuses whose problem body is written for the user and can be shown verbatim.
 * Everything else (notably 5xx and 429) uses a fixed message so a stack trace or
 * internal detail in the body cannot leak into the interface.
 */
const VERBATIM_PROBLEM_STATUSES: ReadonlySet<number> = new Set([400, 401, 403, 404, 409]);

function describeProblem(status: number, problem: ProblemDetails | null): string {
  if (!VERBATIM_PROBLEM_STATUSES.has(status)) {
    return fallbackMessage(status);
  }

  const validationMessage = problem?.errors ? firstErrorMessage(problem.errors) : null;
  return validationMessage ?? problem?.detail ?? problem?.title ?? fallbackMessage(status);
}

function firstErrorMessage(errors: Record<string, string[]>): string | null {
  for (const messages of Object.values(errors)) {
    const first = messages[0];
    if (first !== undefined && first.length > 0) {
      return first;
    }
  }
  return null;
}

function fallbackMessage(status: number): string {
  switch (status) {
    case 400:
      return "The request was rejected. Check the values and try again.";
    case 401:
      return "Your session has ended. Sign in again.";
    case 403:
      return "You do not have access to that data.";
    case 404:
      return "That record no longer exists. Refresh and try again.";
    case 409:
      return "The change conflicts with the current data. Refresh and try again.";
    case 429:
      return "Too many attempts. Wait a moment and try again.";
    case 500:
      return "The server could not complete the request.";
    default:
      return "The request failed. Please try again.";
  }
}
