import { expect, test } from "@playwright/test";

test("offers active categories and retains the task's assigned inactive category", async ({ page }) => {
  const categories = [
    { id: "active", name: "Active category", isActive: true },
    { id: "assigned", name: "Assigned category", isActive: false },
    { id: "inactive", name: "Other inactive category", isActive: false },
  ];
  await page.route("**/api/v1/task-metadata", (route) => route.fulfill({ json: { categories, tags: [] } }));
  await page.route("**/api/v1/task-items/sample-task", (route) => route.fulfill({
    json: { item: { id: "sample-task", title: "Sample task", categoryId: "assigned", priority: "Medium", status: "Open" } },
  }));

  await page.goto("/tasks/sample-task");
  const picker = page.getByRole("combobox", { name: /^Category\b/ });
  await expect(picker).toHaveText("Assigned category");
  await picker.click();
  await expect(page.getByRole("option", { name: "Active category", exact: true })).toBeVisible();
  await expect(page.getByRole("option", { name: "Other inactive category" })).toHaveCount(0);
  await page.getByRole("option", { name: "Active category", exact: true }).click();
  await picker.click();
  await expect(page.getByRole("option", { name: "Assigned category" })).toBeVisible();
});

for (const path of ["/tasks", "/tasks/new"]) {
  test(`shows a failed category load on ${path} and loads the categories on retry`, async ({ page }) => {
    let fail = true;
    await page.route("**/api/v1/task-metadata", (route) => fail
      ? route.fulfill({ status: 400, json: { title: "Categories are unavailable" } })
      : route.fulfill({ json: { categories: [{ id: "loaded", name: "Loaded category", isActive: true }], tags: [] } }));
    await page.route("**/api/v1/task-items/search", (route) => route.fulfill({ json: { items: [], hasMore: false } }));

    await page.goto(path);
    const alert = page.getByRole("alert");
    await expect(alert).toBeVisible();
    fail = false;
    await alert.getByRole("button", { name: "Retry" }).click();
    await page.getByRole("combobox", { name: /^Category/ })
      .or(page.getByRole("combobox").filter({ hasText: "All categories" })).click();
    await expect(page.getByRole("option", { name: "Loaded category" })).toBeVisible();
  });
}
