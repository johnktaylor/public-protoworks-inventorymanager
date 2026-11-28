import { useCallback, useEffect, useState } from "react";
import { toApiError } from "../api/client";
import type { ApiError } from "../api/client";

export interface AsyncResult<T> {
  data: T | null;
  error: ApiError | null;
  isLoading: boolean;
  reload: () => void;
}

type Loader<T> = (signal: AbortSignal) => Promise<T>;

interface AsyncState<T> {
  /** The loader this state belongs to, so a loader change is visible in render. */
  load: Loader<T>;
  data: T | null;
  error: ApiError | null;
  isLoading: boolean;
}

/**
 * Loads data for a component and re-runs whenever `load` changes or `reload`
 * is called. The loader must be stable (wrap it in `useCallback`), and it is
 * handed an `AbortSignal` that fires when the component unmounts or the loader
 * changes, so in-flight requests are cancelled instead of leaking.
 *
 * When the loader changes, the result is empty in the same render: stale rows
 * are never shown under a new heading, and no effect has to reset them. When
 * the same loader is refreshed and the request fails, the previous data stays
 * available next to the error so the caller can keep showing it.
 */
export function useAsync<T>(load: Loader<T>): AsyncResult<T> {
  const [state, setState] = useState<AsyncState<T>>({
    load,
    data: null,
    error: null,
    isLoading: true,
  });
  const [reloadToken, setReloadToken] = useState(0);

  useEffect(() => {
    const controller = new AbortController();

    setState((previous) => {
      // A manual reload of the same loader keeps its data to avoid flicker; a
      // new loader starts empty.
      const keepsData = previous.load === load;
      return {
        load,
        data: keepsData ? previous.data : null,
        error: null,
        isLoading: true,
      };
    });

    load(controller.signal).then(
      (data) => {
        if (controller.signal.aborted) {
          return;
        }
        setState({ load, data, error: null, isLoading: false });
      },
      (error: unknown) => {
        if (controller.signal.aborted) {
          return;
        }
        setState((previous) => ({
          load,
          // A failed refresh keeps the rows that are already on screen so the
          // error can be shown beside them; a failed first load has nothing to
          // keep.
          data: previous.load === load ? previous.data : null,
          error: toApiError(error),
          isLoading: false,
        }));
      },
    );

    return () => controller.abort();
  }, [load, reloadToken]);

  const reload = useCallback(() => {
    setReloadToken((token) => token + 1);
  }, []);

  const isCurrentLoader = state.load === load;

  return {
    data: isCurrentLoader ? state.data : null,
    error: isCurrentLoader ? state.error : null,
    isLoading: isCurrentLoader ? state.isLoading : true,
    reload,
  };
}
