import { expect, Page, test } from '@playwright/test';
import { createRequest, staff, uploadSample } from './helpers';

test.use({ storageState: staff.storageState });

/** Collects everything the Content-Security-Policy blocked on the page. */
async function recordViolations(page: Page): Promise<string[]> {
  const violations: string[] = [];
  await page.exposeFunction('reportViolation', (v: string) => violations.push(v));
  await page.addInitScript(() => {
    document.addEventListener('securitypolicyviolation', (e) =>
      (window as unknown as { reportViolation(v: string): void }).reportViolation(
        `${e.violatedDirective}: ${e.blockedURI}`,
      ),
    );
  });
  return violations;
}

// The policy must not break the page images: pdf.js loads a worker and draws embedded fonts.
test('the review screen works under the Content-Security-Policy', async ({ page }) => {
  const violations = await recordViolations(page);
  const workers: string[] = [];
  page.on('worker', (w) => workers.push(new URL(w.url()).pathname));
  const requestId = await createRequest(page);
  const documentId = await uploadSample(page, requestId);

  const response = await page.goto(`/documents/${documentId}`);
  expect(response!.headers()['content-security-policy']).toContain("script-src 'self';");
  await page.getByLabel('Page images').check();
  await expect(page.locator('.overlay-box').first()).toBeVisible();

  expect(workers).toEqual(['/pdfjs/pdf.worker.min.mjs']);
  expect(violations).toEqual([]);
});

test('the policy blocks an inline script', async ({ page }) => {
  const violations = await recordViolations(page);
  await page.goto('/');
  await page.evaluate(() => {
    const script = document.createElement('script');
    script.textContent = 'window.injected = true';
    document.body.append(script);
  });

  await expect.poll(() => violations.join()).toContain('script-src');
  expect(await page.evaluate(() => 'injected' in window)).toBe(false);
});
