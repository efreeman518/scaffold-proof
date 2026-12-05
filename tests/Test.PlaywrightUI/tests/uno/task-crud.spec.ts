import { test } from "@playwright/test";
import {
  clickAppChrome,
  expectVisualChangeAfter,
  waitForApp,
} from "../../utils/unoTestUtils";

/**
 * Uno WASM paints to a single <canvas>; there is no DOM form Playwright can fill
 * (getByLabel/getByRole). The accessibility tree that carries roles and labels attaches only after
 * Uno's "Enable accessibility" control is activated, which these specs do not do, so this is not the
 * form-driven CRUD + 412 flow of tests/blazor/task-crud.spec.ts or tests/react/task-crud.spec.ts.
 * This file stays at the same canvas-fingerprint smoke level as the other
 * Uno specs, using two independent tabs against the task list as the closest honest proxy for the
 * "two-tab" scenario: it proves concurrent sessions repaint independently rather than one tab's
 * navigation corrupting or blocking the other's WASM host.
 */
test.describe("TaskFlow Uno WASM - two-tab task list smoke", () => {
  test("two tabs against the task list repaint independently", async ({ page, context }) => {
    await waitForApp(page);
    const pageB = await context.newPage();
    await waitForApp(pageB);

    await expectVisualChangeAfter(page, () => clickAppChrome(page, "tasks"));
    await expectVisualChangeAfter(pageB, () => clickAppChrome(pageB, "tasks"));

    // Both tabs still respond after both navigated - neither WASM host wedged or blanked as a side
    // effect of the other's navigation.
    await expectVisualChangeAfter(page, () => clickAppChrome(page, "categories"));
    await expectVisualChangeAfter(pageB, () => clickAppChrome(pageB, "categories"));

    await pageB.close();
  });
});
