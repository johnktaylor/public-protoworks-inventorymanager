import { HttpResponse } from "msw";

/**
 * An RFC 7807 problem response, matching what the server's `ApiProblem` and
 * `ApiResults` helpers write.
 */
export function problem(status: number, detail: string, title = "The request failed"): Response {
  return HttpResponse.json(
    { type: "about:blank", title, status, detail },
    {
      status,
      headers: { "Content-Type": "application/problem+json; charset=utf-8" },
    },
  );
}

/** A successful response with no body, as the write endpoints return. */
export function noContent(): Response {
  return new HttpResponse(null, { status: 204 });
}

export interface Deferred<T> {
  promise: Promise<T>;
  resolve: (value: T) => void;
  reject: (reason?: unknown) => void;
}

/** A promise the test controls, for asserting an in-flight or loading state. */
export function deferred<T>(): Deferred<T> {
  let resolve: (value: T) => void = () => undefined;
  let reject: (reason?: unknown) => void = () => undefined;
  const promise = new Promise<T>((resolvePromise, rejectPromise) => {
    resolve = resolvePromise;
    reject = rejectPromise;
  });
  return { promise, resolve, reject };
}
