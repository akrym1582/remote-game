import { defineConfig } from "@playwright/test";
export default defineConfig({
  testMatch: "browser.spec.ts",
  workers: 1,
  use: {
    launchOptions: {
      executablePath: process.env.CHROMIUM,
      args: ["--enable-unsafe-swiftshader", "--allow-loopback-in-peer-connection"],
    },
  },
});
