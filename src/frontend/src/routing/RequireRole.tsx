import { Navigate, Outlet } from "react-router-dom";
import { getHomePath } from "../auth/LoginPage";
import { useAuth } from "../auth/useAuth";

export function RequireRole({ requiredRole }: { requiredRole: "Waiter" | "Manager" }) {
  const { auth } = useAuth();
  if (!auth) {
    return <Navigate replace to="/login" />;
  }

  if (!auth.user.roles.includes(requiredRole)) {
    return <Navigate replace to={getHomePath(auth.user.roles)} />;
  }

  return <Outlet />;
}
