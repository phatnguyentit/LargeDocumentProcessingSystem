import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// Dev server on :5173; the API (CORS-enabled) is at VITE_API_URL (default :8080).
export default defineConfig({
  plugins: [react()],
  server: { port: 5173 },
});
