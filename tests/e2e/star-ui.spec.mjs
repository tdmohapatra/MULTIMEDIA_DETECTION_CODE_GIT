import { test, expect } from '@playwright/test';

const moduleRoutes = [
  { path: '/Dashboard', heading: 'STAR COMMAND CENTER 3.0' },
  { path: '/STARVision', heading: 'STAR Vision' },
  { path: '/DocumentAI', heading: 'STAR Document AI' },
  { path: '/GestureControl', heading: 'STAR Gesture Control' },
  { path: '/SafetyMonitor', heading: 'STAR Safety Monitor' },
  { path: '/EventCenter', heading: 'Event Center' },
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

test('all 5 themes apply and persist across SPA navigation', async ({ page }) => {
  await page.goto('/Dashboard');
  for (const theme of ['theme-light', 'theme-cyberpunk', 'theme-neon', 'theme-minimal', 'theme-dark']) {
    await page.selectOption('#uiThemeSelect', theme);
    await expect(page.locator('body')).toHaveClass(new RegExp(theme));
  }

  await page.selectOption('#uiThemeSelect', 'theme-light');
  await page.click('.star-sidebar a[href="/SafetyMonitor"]');
  await expect(page.locator('h1')).toContainText('STAR Safety Monitor');
  await expect(page.locator('body')).toHaveClass(/theme-light/);
  await expect(page.locator('.star-advisory-banner')).toContainText('Advisory disclaimer');
});

test('responsive viewports 320px to 1920px have no horizontal overflow', async ({ page }) => {
  for (const width of [320, 375, 390, 768, 1024, 1366, 1920]) {
    await page.setViewportSize({ width, height: 800 });
    await page.goto('/Dashboard');
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth);
    expect(overflow).toBe(false);
  }
});

test('legacy detection routes remain reachable', async ({ page }) => {
  for (const p of ['/SceneAnalysis', '/ModelCanvas', '/DetectionView', '/Home/Privacy']) {
    const resp = await page.goto(p);
    expect(resp?.status()).toBe(200);
  }
});
