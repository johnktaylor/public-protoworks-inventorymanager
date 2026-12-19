import { useId, useState } from "react";
import type { FormEvent } from "react";
import { toApiError } from "../api/client";
import { ErrorNotice } from "../components/ErrorNotice";
import { FormField } from "../components/FormField";
import { useAuth } from "./useAuth";

export interface LoginScreenProps {
  canInstall?: boolean;
  onInstall?: () => void;
}

export function LoginScreen({ canInstall = false, onInstall }: LoginScreenProps = {}) {
  const { login } = useAuth();
  const userNameId = useId();
  const passwordId = useId();

  const [userName, setUserName] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);

  async function submit(): Promise<void> {
    if (userName.trim() === "" || password === "") {
      setError("Enter your user name and password.");
      return;
    }

    setError(null);
    setIsSubmitting(true);
    try {
      await login(userName.trim(), password);
    } catch (submitError) {
      setError(describeLoginFailure(toApiError(submitError)));
    } finally {
      setIsSubmitting(false);
    }
  }

  function handleSubmit(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    void submit();
  }

  return (
    <main className="auth-page">
      <form className="card auth-card" onSubmit={handleSubmit} aria-labelledby="login-title">
        <h1 id="login-title">Inventory Manager</h1>
        <p className="muted">Sign in to browse your food stores and equipment.</p>

        {error !== null && <ErrorNotice message={error} />}

        <FormField id={userNameId} label="User name">
          {(controlProps) => (
            <input
              {...controlProps}
              type="text"
              value={userName}
              onChange={(event) => {
                setUserName(event.target.value);
              }}
              autoComplete="username"
              autoCapitalize="none"
              autoCorrect="off"
              spellCheck={false}
              disabled={isSubmitting}
              required
            />
          )}
        </FormField>

        <FormField id={passwordId} label="Password">
          {(controlProps) => (
            <input
              {...controlProps}
              type="password"
              value={password}
              onChange={(event) => {
                setPassword(event.target.value);
              }}
              autoComplete="current-password"
              disabled={isSubmitting}
              required
            />
          )}
        </FormField>

        <button type="submit" className="btn btn-primary btn-block" disabled={isSubmitting}>
          {isSubmitting ? "Signing in…" : "Sign in"}
        </button>

        {canInstall && onInstall !== undefined && (
          <button
            type="button"
            className="btn btn-block auth-install-btn"
            disabled={isSubmitting}
            onClick={onInstall}
          >
            Install app
          </button>
        )}
      </form>
    </main>
  );
}

function describeLoginFailure(error: ReturnType<typeof toApiError>): string {
  if (error.isUnauthorized) {
    return "Incorrect user name or password.";
  }
  if (error.status === 429) {
    return "Too many sign-in attempts. Wait a moment and try again.";
  }
  return error.message;
}
