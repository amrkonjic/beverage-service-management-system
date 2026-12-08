import { useState, type FormEvent } from "react";
import { Navigate, useNavigate } from "react-router-dom";
import { ApiError } from "../api/ApiError";
import { useAuth } from "./useAuth";

export function getHomePath(roles: readonly string[]): string {
  return roles.includes("Manager") ? "/manager" : "/waiter";
}

export function LoginPage() {
  const { auth, login } = useAuth();
  const navigate = useNavigate();
  const [userName, setUserName] = useState("");
  const [password, setPassword] = useState("");
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);

  if (auth) {
    return <Navigate replace to={getHomePath(auth.user.roles)} />;
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setErrorMessage(null);
    setIsSubmitting(true);

    try {
      const nextAuth = await login({ userName, password });
      navigate(getHomePath(nextAuth.user.roles), { replace: true });
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) {
        setErrorMessage("Neispravno korisničko ime ili lozinka");
      } else {
        setErrorMessage("Prijava trenutačno nije moguća. Provjerite vezu i pokušajte ponovno.");
      }
    } finally {
      setIsSubmitting(false);
    }
  }

  return (
    <main className="flex min-h-dvh items-center justify-center px-5 py-10">
      <section className="w-full max-w-sm rounded-2xl border border-slate-200 bg-white p-6 shadow-sm sm:p-8">
        <h1 className="mb-2 text-2xl font-semibold tracking-tight text-slate-900">Prijava zaposlenika</h1>
        <p className="mb-7 text-sm text-slate-600">Unesite podatke za prijavu u BSMS.</p>
        <form className="space-y-5" onSubmit={handleSubmit}>
          <label className="block text-sm font-medium text-slate-700">
            Korisničko ime
            <input
              autoComplete="username"
              className="mt-2 min-h-12 w-full rounded-xl border border-slate-300 px-4 text-base text-slate-900 outline-none focus:border-indigo-600 focus:ring-2 focus:ring-indigo-100"
              name="userName"
              onChange={(event) => setUserName(event.target.value)}
              required
              value={userName}
            />
          </label>
          <label className="block text-sm font-medium text-slate-700">
            Lozinka
            <input
              autoComplete="current-password"
              className="mt-2 min-h-12 w-full rounded-xl border border-slate-300 px-4 text-base text-slate-900 outline-none focus:border-indigo-600 focus:ring-2 focus:ring-indigo-100"
              name="password"
              onChange={(event) => setPassword(event.target.value)}
              required
              type="password"
              value={password}
            />
          </label>
          {errorMessage && (
            <p aria-live="polite" className="rounded-lg bg-rose-50 p-3 text-sm text-rose-800" role="alert">
              {errorMessage}
            </p>
          )}
          <button
            className="min-h-12 w-full rounded-xl bg-indigo-700 px-4 font-semibold text-white focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-indigo-700 disabled:cursor-not-allowed disabled:opacity-60"
            disabled={isSubmitting}
            type="submit"
          >
            {isSubmitting ? "Prijava u tijeku…" : "Prijava"}
          </button>
        </form>
      </section>
    </main>
  );
}
