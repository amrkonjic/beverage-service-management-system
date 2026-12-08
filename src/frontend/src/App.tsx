import { Navigate, Route, Routes } from "react-router-dom";
import { getHomePath, LoginPage } from "./auth/LoginPage";
import { useAuth } from "./auth/useAuth";
import { ManagerLayout } from "./layouts/ManagerLayout";
import { WaiterLayout } from "./layouts/WaiterLayout";
import { PlaceholderPage } from "./pages/PlaceholderPage";
import GuestPage from './features/guest/GuestPage';
import { RequireRole } from "./routing/RequireRole";
import { HistoryPage } from "./features/waiter/HistoryPage";
import { OrdersPage } from "./features/waiter/OrdersPage";
import { TablesPage } from "./features/waiter/TablesPage";
import { InterventionsPage } from "./features/manager/InterventionsPage";
import { ManagerTablesPage } from "./features/manager/ManagerTablesPage";

function HomeRedirect() {
  const { auth } = useAuth();
  return <Navigate replace to={auth ? getHomePath(auth.user.roles) : "/login"} />;
}

export function App() {
  return (
    <Routes>
      <Route element={<HomeRedirect />} path="/" />
      <Route element={<LoginPage />} path="/login" />
      <Route element={<GuestPage />} path="/t/:tableCode" />
      <Route element={<RequireRole requiredRole="Waiter" />}>
        <Route element={<WaiterLayout />} path="/waiter">
          <Route element={<OrdersPage />} index />
          <Route element={<TablesPage />} path="tables" />
          <Route element={<HistoryPage />} path="history" />
          <Route element={<PlaceholderPage />} path="*" />
        </Route>
      </Route>
      <Route element={<RequireRole requiredRole="Manager" />}>
        <Route element={<ManagerLayout />} path="/manager">
          <Route element={<ManagerTablesPage />} index />
          <Route element={<InterventionsPage />} path="interventions" />
          <Route element={<PlaceholderPage />} path="*" />
        </Route>
      </Route>
      <Route element={<HomeRedirect />} path="*" />
    </Routes>
  );
}
