import type { NodeDetailsDto } from "../../api/types";
import { ErrorNotice } from "../../components/ErrorNotice";
import { formatBytes, formatDateTime } from "../../components/format";
import { canDuplicateNode } from "../../components/nodeActions";

export interface AttachmentPanelProps {
  details: NodeDetailsDto;
  onDuplicate: () => void;
  onMove: () => void;
  onDelete: () => void;
  isDuplicating?: boolean;
  isDuplicateDisabled?: boolean;
}

/**
 * Attachment bytes never travel to the browser: the web client shows the stored
 * metadata and lets the user duplicate, move, or delete the item. Upload,
 * download, and replace live in the desktop app.
 */
export function AttachmentPanel({
  details,
  onDuplicate,
  onMove,
  onDelete,
  isDuplicating = false,
  isDuplicateDisabled = false,
}: AttachmentPanelProps) {
  const attachment = details.attachment ?? null;

  return (
    <div className="form">
      {attachment === null ? (
        <ErrorNotice message="This attachment item has no stored file metadata." />
      ) : (
        <dl className="metadata">
          <dt>File name</dt>
          <dd>{attachment.fileName}</dd>
          <dt>Content type</dt>
          <dd>{attachment.contentType ?? "Not recorded"}</dd>
          <dt>Size</dt>
          <dd>{formatBytes(attachment.length)}</dd>
          <dt>SHA-256</dt>
          <dd className="mono break-all">{attachment.sha256}</dd>
          <dt>Added</dt>
          <dd>{formatDateTime(attachment.createdAt)}</dd>
        </dl>
      )}

      <p className="field-hint">
        The file itself stays in the database. Uploading, downloading, and replacing attachments is
        only available in the desktop app.
      </p>

      <div className="form-actions">
        {canDuplicateNode(details) && (
          <button
            type="button"
            className="btn"
            aria-busy={isDuplicating || undefined}
            disabled={isDuplicating || isDuplicateDisabled}
            onClick={onDuplicate}
          >
            {isDuplicating ? "Duplicating…" : "Duplicate"}
          </button>
        )}
        <button type="button" className="btn" onClick={onMove}>
          Move
        </button>
        <button type="button" className="btn btn-danger" onClick={onDelete}>
          Delete
        </button>
      </div>
    </div>
  );
}
