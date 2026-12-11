import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

export default defineConfig({
  base: "./",
  plugins: [react()],
  build: {
    outDir: "../NotchIsland.App/Assets/SettingsWeb",
    emptyOutDir: true,
    assetsInlineLimit: 0
  }
});
