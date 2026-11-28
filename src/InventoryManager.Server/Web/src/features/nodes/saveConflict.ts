import { toApiError } from "../../api/client";
import { getNode } from "../../api/nodesApi";

/**
 * Appended to a conflict message so the user knows their edits survived and what
 * saving again will do.
 */
const OVERWRITE_NOTICE = "Your edits are still here; saving again will overwrite the newer version.";

/**
 * Turns a save failure into the message a dialog shows. A 409 means the record
 * changed elsewhere, so the current version is re-read and its timestamp handed
 * back through `rebase`; without that, every retry would send the stale
 * `expectedUpdatedAt` and fail again.
 */
export async function describeSaveFailure(
  error: unknown,
  nodeId: string | null,
  rebase: (updatedAt: string) => void,
): Promise<string> {
  const apiError = toApiError(error);
  if (nodeId === null || apiError.status !== 409) {
    return apiError.message;
  }

  try {
    const current = await getNode(nodeId);
    rebase(current.updatedAt);
    return `${apiError.message} ${OVERWRITE_NOTICE}`;
  } catch (reloadError) {
    return toApiError(reloadError).message;
  }
}
