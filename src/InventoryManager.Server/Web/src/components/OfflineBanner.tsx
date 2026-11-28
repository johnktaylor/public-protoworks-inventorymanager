import { useOnlineStatus } from "../hooks/useOnlineStatus";

export function OfflineBanner() {
  const isOnline = useOnlineStatus();

  if (isOnline) {
    return null;
  }

  return (
    <div className="notice notice-warning" role="status">
      <p>You are offline. Changes cannot be saved until the connection returns.</p>
    </div>
  );
}
