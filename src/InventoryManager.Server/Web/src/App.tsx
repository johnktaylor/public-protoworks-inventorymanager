import { useCallback, useEffect, useState } from "react";
import { LoginScreen } from "./auth/LoginScreen";
import { useAuth } from "./auth/useAuth";
import { LoadingState } from "./components/LoadingState";
import { UpdateBanner } from "./components/UpdateBanner";
import { Workspace } from "./features/browser/Workspace";
import { usePwaInstall } from "./hooks/usePwaInstall";
import { registerServiceWorker } from "./pwa/serviceWorker";

export default function App() {
  const { status } = useAuth();
  const [applyUpdate, setApplyUpdate] = useState<(() => void) | null>(null);
  const { canInstall, promptInstall } = usePwaInstall();

  useEffect(() => {
    return registerServiceWorker({
      onUpdateAvailable: (apply) => {
        setApplyUpdate(() => apply);
      },
    });
  }, []);

  const handleInstall = useCallback(() => {
    void promptInstall();
  }, [promptInstall]);

  const content =
    status === "checking" ? (
      <main className="auth-page">
        <LoadingState label="Checking your session…" />
      </main>
    ) : status === "anonymous" ? (
      <LoginScreen canInstall={canInstall} onInstall={handleInstall} />
    ) : (
      <Workspace canInstall={canInstall} onInstall={handleInstall} />
    );

  return (
    <>
      {applyUpdate !== null && (
        <UpdateBanner
          onReload={() => {
            applyUpdate();
          }}
          onDismiss={() => {
            setApplyUpdate(null);
          }}
        />
      )}
      {content}
    </>
  );
}
