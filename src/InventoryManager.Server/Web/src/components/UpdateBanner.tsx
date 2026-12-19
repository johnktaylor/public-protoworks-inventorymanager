export interface UpdateBannerProps {
  onReload: () => void;
  onDismiss: () => void;
}

export function UpdateBanner({ onReload, onDismiss }: UpdateBannerProps) {
  return (
    <div className="notice notice-info update-banner" role="status">
      <p>A new version of Inventory Manager is available.</p>
      <div className="notice-actions">
        <button type="button" className="btn btn-small btn-primary" onClick={onReload}>
          Reload
        </button>
        <button type="button" className="btn btn-small btn-ghost" onClick={onDismiss}>
          Dismiss
        </button>
      </div>
    </div>
  );
}
