// What the demo recording and the screenshots share: accounts, API calls and the review screen.
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

export const here = dirname(fileURLToPath(import.meta.url));
export const media = join(here, '../../../docs/media');
export const sample = (name) => join(here, '../../../data/synthetic/dev', name);
export const baseURL = process.env.E2E_BASE_URL ?? 'http://localhost:5288';
export const size = { width: 1280, height: 800 };

export const accounts = {
  staff: { email: 'staff@demo.test', password: process.env.DEMO_STAFF_PASSWORD },
  supervisor: { email: 'supervisor@demo.test', password: process.env.DEMO_SUPERVISOR_PASSWORD },
};
if (!accounts.staff.password || !accounts.supervisor.password) {
  throw new Error(
    'Set DEMO_STAFF_PASSWORD and DEMO_SUPERVISOR_PASSWORD (scripts/setup.ps1 shows them).',
  );
}

export async function signIn(page, { email, password }) {
  await page.goto('/login');
  await page.fill('#email', email);
  await page.fill('#password', password);
  await page.keyboard.press('Enter');
  await page.getByText(`Signed in as ${email}`).waitFor({ state: 'attached' });
}

export async function api(page, method, path, options = {}) {
  const cookies = await page.context().cookies();
  const token = cookies.find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  const response = await page.request.fetch(path, {
    method,
    headers: { 'X-XSRF-TOKEN': decodeURIComponent(token) },
    ...options,
  });
  if (!response.ok()) {
    throw new Error(`${method} ${path}: ${response.status()} ${await response.text()}`);
  }
  return response.json();
}

/** Creates a request received some days ago and returns it. */
export function newRequest(
  page,
  description = 'Incident reports from the Oak Valley Sports Complex, March 2026.',
  daysAgo = 2,
) {
  const receivedDate = new Date(Date.now() - daysAgo * 24 * 3600_000).toISOString().slice(0, 10);
  return api(page, 'POST', '/api/v1/requests', { data: { description, receivedDate } });
}

export async function waitUntilReady(page, documentId) {
  while ((await api(page, 'GET', `/api/v1/documents/${documentId}`)).status !== 'ReadyForReview') {
    await page.waitForTimeout(500);
  }
}

/** Uploads a PDF, waits until it can be reviewed and returns the document id. */
export async function upload(page, requestId, name, buffer) {
  const { id } = await api(page, 'POST', `/api/v1/requests/${requestId}/documents`, {
    multipart: { file: { name, mimeType: 'application/pdf', buffer } },
  });
  await waitUntilReady(page, id);
  return id;
}

/** The suggestions in list order, with the text each one covers. */
export async function suggestions(page, documentId) {
  const list = await api(page, 'GET', `/api/v1/documents/${documentId}/suggestions`);
  const { text } = await api(page, 'GET', `/api/v1/documents/${documentId}/text`);
  return list.suggestions.map((s) => ({ ...s, value: text.slice(s.charStart, s.charEnd) }));
}

/** The records office's own phone number and email are public, so a reviewer rejects them. */
export const isPublic = (s) =>
  s.value === '916.555.0110' || s.value.endsWith('@cityofriverbend.example');

export async function showPageImages(page) {
  await page.getByRole('listbox').waitFor();
  await page.getByLabel('Page images').check();
  await page.locator('.overlay-box').first().waitFor();
  // Put the list and the page next to each other.
  await page.evaluate(() => {
    const list = document.querySelector('[role="listbox"]');
    window.scrollTo(0, list.getBoundingClientRect().top + window.scrollY - 180);
  });
  await page
    .locator('[role="option"][tabindex="0"]')
    .evaluate((o) => o.focus({ preventScroll: true }));
}
