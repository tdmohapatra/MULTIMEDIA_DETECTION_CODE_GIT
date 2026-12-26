import { test, expect } from '@playwright/test';

const moduleRoutes = [
  { path: '/Dashboard', heading: 'STAR MULTIMEDIA v2.0 Workspace' },
  { path: '/STARVision', heading: 'STAR Vision' },
  { path: '/DocumentAI', heading: 'STAR Document AI' },
  { path: '/GestureControl', heading: 'STAR Gesture Control' },
  { path: '/SafetyMonitor', heading: 'STAR Safety Monitor' },
  { path: '/AIResearchLab', heading: 'STAR AI Research Lab' },
  { path: '/Analytics', heading: 'STAR Analytics' },
  { path: '/Settings', heading: 'Settings & Security' }
];

test('all 8 unified platform modules render with zero uncaught errors', async ({ page }) => {
  const errors = [];
  page.on('pageerror', (err) => errors.push(err.message));

  for (const mod of moduleRoutes) {
    await page.goto(mod.path);
    await expect(page.locator('h1')).toContainText(mod.heading);
  }
  expect(errors).toEqual([]);
});

test('dark and light theme toggle persists across SPA navigation', async ({ page }) => {
  await page.goto('/Dashboard');
  await page.selectOption('#uiThemeSelect', 'theme-light');
  await expect(page.locator('body')).toHaveClass(/theme-light/);

  await page.click('a[href="/SafetyMonitor"]');
  await expect(page.locator('h1')).toContainText('STAR Safety Monitor');
  await expect(page.locator('body')).toHaveClass(/theme-light/);

  await expect(page.locator('.star-advisory-banner')).toContainText('Advisory disclaimer');
});

test('legacy detection routes remain reachable', async ({ page }) => {
  for (const p of ['/SceneAnalysis', '/ModelCanvas', '/DetectionView', '/Home/Privacy']) {
    const resp = await page.goto(p);
    expect(resp?.status()).toBe(200);
  }
});
