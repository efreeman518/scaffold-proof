import { test } from "@playwright/test";
import {
  clickAppChrome,
  expectVisualChangeAfter,
  waitForApp,
} from "../../utils/unoTestUtils";

test.describe("TaskFlow Uno WASM canvas smoke", () => {
  test("dashboard paints the canvas", async ({ page }) => {
    await waitForApp(page);
  });

  test("desktop chrome navigation changes the painted surface", async ({ page }) => {
    await waitForApp(page);

    await expectVisualChangeAfter(page, () => clickAppChrome(page, "tasks"));
    await expectVisualChangeAfter(page, () => clickAppChrome(page, "categories"));
    await expectVisualChangeAfter(page, () => clickAppChrome(page, "tags"));
  });
});
