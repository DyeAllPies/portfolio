import { useEffect, useState } from "react";
import { api } from "./api";
import type { User } from "./types";
import { SignIn } from "./views/SignIn";
import { PatientView } from "./views/PatientView";
import { ClinicianView } from "./views/ClinicianView";
import { AdminView } from "./views/AdminView";

export function App() {
  const [loading, setLoading] = useState(true);
  const [user, setUser] = useState<User | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  useEffect(() => {
    let live = true;
    api
      .me()
      .then((u) => live && setUser(u))
      .catch(() => live && setUser(null))
      .finally(() => live && setLoading(false));
    return () => {
      live = false;
    };
  }, []);

  const onExpired = () => {
    setNotice("Your session expired. Sign in again.");
    setUser(null);
  };

  const signOut = async () => {
    try {
      await api.logout();
    } catch {
      // The server session may already be gone; the client still returns to sign-in.
    }
    setNotice(null);
    setUser(null);
  };

  if (loading) return <main>Loading...</main>;

  if (!user) {
    return (
      <main>
        {notice && <p className="notice">{notice}</p>}
        <SignIn
          onSignedIn={(u) => {
            setNotice(null);
            setUser(u);
          }}
        />
      </main>
    );
  }

  return (
    <>
      <header className="bar">
        <strong>{user.displayName}</strong>
        <span className="badge role">{user.role}</span>
        <span className="spacer" />
        <button onClick={signOut}>Sign out</button>
      </header>
      <main>
        {user.role === "patient" && <PatientView onExpired={onExpired} />}
        {user.role === "clinician" && <ClinicianView onExpired={onExpired} />}
        {user.role === "admin" && <AdminView onExpired={onExpired} />}
      </main>
    </>
  );
}
