
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { BrowserRouter } from "react-router-dom";
import { QueryClientProvider } from "@tanstack/react-query";
import { createAppQueryClient } from "./app/queryClient";
import { AuthProvider } from "./auth/AuthProvider";
import { App } from "./App";
import "./styles.css";

const queryClient = createAppQueryClient();
const rootElement = document.getElementById("root");

if (!rootElement) {
  throw new Error("Nije pronađen korijenski element aplikacije.");
}

createRoot(rootElement).render(
  <StrictMode>
    <BrowserRouter>
      <QueryClientProvider client={queryClient}>
        <AuthProvider>
          <App />
        </AuthProvider>
      </QueryClientProvider>
    </BrowserRouter>
  </StrictMode>,
);
