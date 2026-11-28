import { LoginScreen } from "./auth/LoginScreen";
import { useAuth } from "./auth/useAuth";
import { LoadingState } from "./components/LoadingState";
import { Workspace } from "./features/browser/Workspace";

export default function App() {
  const { status } = useAuth();

  if (status === "checking") {
    return (
      <main className="auth-page">
        <LoadingState label="Checking your session…" />
      </main>
    );
  }

  if (status === "anonymous") {
    return <LoginScreen />;
  }

  return <Workspace />;
}
