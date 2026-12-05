import { defineConfig, devices } from "@playwright/test";

// The MSTest runner sets this when it has to use the installed Chrome instead of Playwright's own Chromium.
const chromeFallback = process.env.PLAYWRIGHT_USE_SYSTEM_CHROME === "true" ? { channel: "chrome" } : {};

export default defineConfig({
  outputDir: "../TestResults/Test.PlaywrightUI/playwright",
  reporter: [["list"]],
  workers: 1,
  retries: 1,
  timeout: (Number.parseInt(process.env.TASKFLOW_PLAYWRIGHT_TEST_TIMEOUT_SECONDS ?? "", 10) || 120) * 1000,

  projects: [
    {
      name: "blazor",
      testDir: "./tests/blazor",
      use: {
        baseURL: process.env.PLAYWRIGHT_BLAZOR_URL,
        ignoreHTTPSErrors: true,
        screenshot: "only-on-failure",
        trace: "on-first-retry",
        ...devices["Desktop Chrome"],
        ...chromeFallback,
      },
    },
    {
      name: "uno",
      testDir: "./tests/uno",
      use: {
        baseURL: process.env.PLAYWRIGHT_UNO_URL,
        ignoreHTTPSErrors: true,
        screenshot: "only-on-failure",
        trace: "on-first-retry",
        ...devices["Desktop Chrome"],
        ...chromeFallback,
      },
    },
    {
      name: "uno-release-cold-start",
      testDir: "./tests/uno-release-cold-start",
      retries: 0,
      use: {
        baseURL: process.env.PLAYWRIGHT_UNO_URL,
        ignoreHTTPSErrors: true,
        screenshot: "only-on-failure",
        trace: "retain-on-failure",
        ...devices["Desktop Chrome"],
        ...chromeFallback,
      },
    },
    {
      name: "react",
      testDir: "./tests/react",
      use: {
        baseURL: process.env.PLAYWRIGHT_REACT_URL ?? process.env.TASKFLOW_REACT_BASE_URL,
        screenshot: "only-on-failure",
        trace: "on-first-retry",
        ...devices["Desktop Chrome"],
        ...chromeFallback,
      },
    },
  ],
});
