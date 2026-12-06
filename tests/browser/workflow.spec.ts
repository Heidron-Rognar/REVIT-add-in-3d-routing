import { test, expect } from '@playwright/test';
import { readFile } from 'node:fs/promises';
import * as THREE from 'three';

const createName = 'Create simulated route';
test('loads a working WebGL scene, initial route metrics and camera tools', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'Pipe extension Sandbox' })).toBeVisible();
  await expect(page.locator('canvas')).toBeVisible();
  await expect(page.locator('.webgl-error')).toHaveCount(0);
  await expect(page.locator('.route-summary')).toContainText('7.00');
  await expect(page.locator('.route-summary')).toContainText('Union');
  await page.getByRole('button', { name: 'Top', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Top', exact: true })).toHaveClass('active');
  await page.getByRole('button', { name: 'Front', exact: true }).click();
  await page.getByRole('button', { name: 'Isometric' }).click();
  await page.getByRole('button', { name: 'Fit model to view' }).click();
  await page.getByRole('button', { name: 'Toggle grid' }).click();
  await expect(page.getByRole('button', { name: 'Toggle grid' })).toHaveAttribute('aria-pressed', 'false');
  await page.getByRole('button', { name: 'Show draft in viewport' }).click();
  await expect(page.getByRole('button', { name: 'Show draft in viewport' })).toHaveAttribute('aria-pressed', 'false');
  expect(errors).toEqual([]);
});

test('clicking an endpoint in the 3D viewport selects the corresponding source', async ({ page }) => {
  await page.goto('/');
  const canvas = page.locator('canvas');
  await expect(canvas).toBeVisible();
  const bounds = (await canvas.boundingBox())!;
  // Match the initial fit bounds/camera to project P-002 end B into screen coordinates.
  const center = new THREE.Vector3(-0.5, 2, 2.55);
  const distance = new THREE.Vector3(7, 4, 1.5).length() * 1.4;
  const camera = new THREE.PerspectiveCamera(40, bounds.width / bounds.height, 0.01, 1000);
  camera.up.set(0, 0, 1);
  camera.position.copy(center).add(new THREE.Vector3(1, -1.4, 1.1).normalize().multiplyScalar(distance));
  camera.lookAt(center); camera.updateMatrixWorld();
  const point = new THREE.Vector3(1, 4, 2.4).project(camera);
  await canvas.click({ position: { x: (point.x + 1) / 2 * bounds.width, y: (1 - point.y) / 2 * bounds.height } });
  await expect(page.locator('.source-card')).toContainText('P-002');
  await expect(page.locator('.source-card')).toContainText('DN 150');
});

test('rejects occupied ends, malformed points and source reversals', async ({ page }) => {
  await page.goto('/');
  const create = page.getByRole('button', { name: createName });
  await page.getByRole('button', { name: 'P-001 end A, connected' }).click();
  await expect(create).toBeDisabled();
  await expect(page.locator('#route-validation')).toContainText('already connected');
  await page.getByRole('button', { name: 'P-001 end B, open' }).click();
  await page.getByLabel('X / Y / Z').fill('0,0,0\nNaN,0,0');
  await expect(create).toBeDisabled();
  await expect(page.locator('#route-validation')).toContainText('finite numbers');
  await page.getByLabel('X / Y / Z').fill('0,0,0\n-3000,0,0');
  await expect(page.locator('#route-validation')).toContainText('doubles back');
  await expect(create).toBeDisabled();
  await page.getByRole('button', { name: '3D rise', exact: true }).click();
  await expect(create).toBeEnabled();
});

test('creates chained routes and undoes both source occupancy and geometry', async ({ page }) => {
  await page.goto('/');
  const create = page.getByRole('button', { name: createName });
  await create.click();
  await expect(page.locator('.source-card')).toContainText('R-001');
  await expect(page.locator('.generated-pipe')).toHaveCount(1);
  await create.click();
  await expect(page.locator('.generated-pipe')).toHaveCount(2);
  await page.getByRole('button', { name: /Undo last route/ }).click();
  await expect(page.locator('.generated-pipe')).toHaveCount(1);
  await expect(page.locator('.source-card')).toContainText('R-001');
  await page.getByRole('button', { name: /Undo last route/ }).click();
  await expect(page.locator('.generated-pipe')).toHaveCount(0);
  await expect(page.locator('.source-card')).toContainText('P-001');
  await expect(page.getByRole('button', { name: 'P-001 end B, open' })).toBeVisible();
  await expect(page.locator('.route-summary')).toContainText('7.00');
});

test('step builder supports negative source direction and vertical steps', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('button', { name: 'P-002 end A, open' }).click();
  await expect(page.locator('.source-card')).toContainText('DN 150');
  await page.getByRole('button', { name: 'Step builder' }).click();
  await page.getByRole('button', { name: 'Start again at anchor' }).click();
  await page.getByLabel('Step length').fill('2000');
  await page.getByRole('button', { name: '−X', exact: true }).click();
  await page.getByRole('button', { name: '+Z', exact: true }).click();
  await expect(page.locator('.route-summary')).toContainText('4.00');
  await expect(page.getByRole('button', { name: createName })).toBeEnabled();
  await page.getByRole('button', { name: createName }).click();
  await expect(page.locator('.source-card')).toContainText('R-001');
  await expect(page.locator('.source-card')).toContainText('DN 150');
});

test('exports simulation-only geometry and resets only after confirmation', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('button', { name: createName }).click();
  const downloadEvent = page.waitForEvent('download');
  await page.getByRole('button', { name: 'Export JSON' }).click();
  const download = await downloadEvent;
  const data = JSON.parse(await readFile((await download.path())!, 'utf8'));
  expect(data.simulationOnly).toBe(true);
  expect(data.units).toBe('millimeters');
  expect(data.routes).toHaveLength(1);
  expect(data.routes[0].sourceKey).toBe('P-001:B');
  await page.getByRole('button', { name: 'Reset scene', exact: true }).click();
  await page.getByRole('button', { name: 'Keep working' }).click();
  await expect(page.locator('.generated-pipe')).toHaveCount(1);
  await page.getByRole('button', { name: 'Reset scene', exact: true }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Reset scene' }).click();
  await expect(page.locator('.generated-pipe')).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Export JSON' })).toBeDisabled();
});

test('help dialog explains limits and closes with Escape', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('button', { name: 'Quick guide' }).click();
  await expect(page.getByRole('dialog')).toContainText('This is not Revit.');
  await expect(page.getByRole('dialog')).toContainText('JSON export has no Revit importer.');
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Quick guide' })).toBeFocused();
});

test('mobile layout has no horizontal overflow and creation is usable', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  await page.getByRole('button', { name: createName }).scrollIntoViewIfNeeded();
  await page.getByRole('button', { name: createName }).click();
  await expect(page.locator('.source-card')).toContainText('R-001');
  const inspector = (await page.locator('.inspector-panel').boundingBox())!;
  const status = (await page.locator('.status-bar').boundingBox())!;
  expect(status.y).toBeGreaterThanOrEqual(inspector.y + inspector.height);
  await page.screenshot({ path: '.cache/screenshots/mobile.png', fullPage: true });
});

test('without WebGL the geometry workflow remains usable', async ({ page }) => {
  await page.addInitScript(() => {
    const original = HTMLCanvasElement.prototype.getContext;
    HTMLCanvasElement.prototype.getContext = function (this: HTMLCanvasElement, ...args: Parameters<typeof original>) {
      if (String(args[0]).startsWith('webgl') || args[0] === 'experimental-webgl') return null;
      return original.apply(this, args);
    } as typeof original;
  });
  await page.goto('/');
  await expect(page.getByText('3D rendering is unavailable')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Draw route', exact: true })).toBeDisabled();
  await page.getByRole('button', { name: createName }).click();
  await expect(page.locator('.source-card')).toContainText('R-001');
});

test('click-to-route switches planes with Tab at the last point, previews a rise and commits', async ({ page }) => {
  await page.goto('/');
  const canvas = page.locator('canvas');
  const bounds = (await canvas.boundingBox())!;
  const center = new THREE.Vector3(-0.5, 2, 2.55);
  const distance = Math.max(new THREE.Vector3(7, 4, 1.5).length() * 1.4, 12);
  const camera = new THREE.PerspectiveCamera(40, bounds.width / bounds.height, 0.01, 1000);
  camera.up.set(0, 0, 1);
  camera.position.copy(center).add(new THREE.Vector3(1, -1.4, 1.1).normalize().multiplyScalar(distance));
  camera.lookAt(center); camera.updateMatrixWorld();
  const position = (x: number, y: number, z: number) => {
    const p = new THREE.Vector3(x, y, z).project(camera);
    return { x: (p.x + 1) / 2 * bounds.width, y: (1 - p.y) / 2 * bounds.height };
  };
  await page.getByRole('button', { name: 'Draw route', exact: true }).click();
  const viewport = page.getByRole('region', { name: 'Interactive routing viewport' });
  await expect(viewport).toBeFocused();
  await expect(page.getByTestId('active-plane')).toHaveText('XY plane');
  await canvas.click({ position: position(2, 0, 1.8) });
  await expect(page.locator('#route-offsets')).toHaveValue('0, 0, 0\n2000, 0, 0');
  await viewport.press('Tab');
  await expect(page.getByTestId('active-plane')).toHaveText('XZ plane');
  const rise = position(2, 0, 3.8);
  await page.mouse.move(bounds.x + rise.x, bounds.y + rise.y);
  await expect(page.getByTestId('drawing-cursor')).toContainText('2,000 / 0 / 3,800');
  await canvas.click({ position: rise });
  await viewport.press('Tab');
  await expect(page.getByTestId('active-plane')).toHaveText('YZ plane');
  await canvas.click({ position: position(2, 2, 3.8) });
  await viewport.press('Backspace');
  await expect(page.locator('#route-offsets')).toHaveValue('0, 0, 0\n2000, 0, 0\n2000, 0, 2000');
  await canvas.click({ position: position(2, 2, 3.8) });
  await expect(page.locator('#route-offsets')).toHaveValue('0, 0, 0\n2000, 0, 0\n2000, 0, 2000\n2000, 2000, 2000');
  await expect(page.getByRole('button', { name: createName })).toBeDisabled();
  await viewport.press('Enter');
  await expect(page.getByLabel('Interactive routing controls')).toHaveCount(0);
  await page.getByRole('button', { name: createName }).click();
  await expect(page.locator('.generated-pipe')).toHaveCount(1);
});

test('draw cancellation restores draft; Tab in a form does not switch the routing plane', async ({ page }) => {
  await page.goto('/');
  const previous = await page.locator('#route-offsets').inputValue();
  await page.getByRole('button', { name: 'Draw route', exact: true }).click();
  const viewport = page.getByRole('region', { name: 'Interactive routing viewport' });
  await viewport.press('Shift+Tab');
  await expect(page.getByTestId('active-plane')).toHaveText('YZ plane');
  await page.locator('#route-offsets').focus();
  await page.keyboard.press('Tab');
  await expect(page.getByTestId('active-plane')).toHaveText('YZ plane');
  await viewport.focus();
  await viewport.press('Escape');
  await expect(page.locator('#route-offsets')).toHaveValue(previous);
  await expect(page.getByLabel('Interactive routing controls')).toHaveCount(0);
  await expect(page.locator('.generated-pipe')).toHaveCount(0);
});

test('edge-on plane picks are refused; visible controls let users finish or cancel without a keyboard', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('button', { name: 'Top', exact: true }).click();
  await page.getByRole('button', { name: 'Draw route', exact: true }).click();
  await page.getByRole('region', { name: 'Interactive routing viewport' }).press('Tab');
  const canvas = page.locator('canvas');
  const box = (await canvas.boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + box.height * 0.7);
  await expect(page.getByText('Plane is edge-on.', { exact: false })).toBeVisible();
  await canvas.click({ position: { x: box.width / 2, y: box.height * 0.7 } });
  await expect(page.locator('#route-offsets')).toHaveValue('0, 0, 0');
  await page.getByRole('button', { name: 'Finish', exact: true }).click();
  await expect(page.getByLabel('Interactive routing controls')).toBeVisible();
  await page.getByRole('button', { name: 'Cancel', exact: true }).click();
  await expect(page.getByLabel('Interactive routing controls')).toHaveCount(0);
});
