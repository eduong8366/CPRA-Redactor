// Takes the README's screenshots from a running application, preferably one with an empty database:
//
//   $env:DEMO_STAFF_PASSWORD = '...'; $env:DEMO_SUPERVISOR_PASSWORD = '...'
//   node demo/screenshots.mjs
//
// It creates six requests and reviews one document. The exported file is left in
// test-results/dev-001-redacted.pdf, to try to get the removed text out of it.
import { chromium } from '@playwright/test';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import {
  accounts,
  api,
  baseURL,
  here,
  isPublic,
  media,
  newRequest,
  sample,
  showPageImages,
  signIn,
  size,
  suggestions,
  upload,
} from './app.mjs';

const output = join(here, '../test-results');
mkdirSync(output, { recursive: true });

const browser = await chromium.launch({ channel: process.env.E2E_CHANNEL || undefined });
const open = async (account) => {
  const context = await browser.newContext({ baseURL, viewport: size });
  const page = await context.newPage();
  await signIn(page, account);
  return page;
};
const shoot = (page, name, options = {}) =>
  page.screenshot({ path: join(media, `${name}.png`), ...options });

/** Moves the window so an element is near the top, below a little of what comes before it. */
const scrollTo = (locator, margin = 24) =>
  locator.evaluate((el, m) => {
    window.scrollTo(0, el.getBoundingClientRect().top + window.scrollY - m);
  }, margin);

try {
  const staff = await open(accounts.staff);
  const supervisor = await open(accounts.supervisor);

  // Requests in different states: overdue, due soon, extended, closed and new.
  await newRequest(staff, 'Contracts with towing companies, 2024 to 2026.', 19);
  const extended = await newRequest(staff, 'Inspection records for four apartment buildings.', 9);
  await api(supervisor, 'POST', `/api/v1/requests/${extended.id}/extension`, {
    data: { reason: 'VoluminousRecords', rowVersion: extended.rowVersion },
  });
  await newRequest(staff, 'Emails about the 5th Street repaving project.', 9);
  const closed = await newRequest(staff, 'Minutes of the Parks Commission, May 2026.', 30);
  await api(staff, 'PUT', `/api/v1/requests/${closed.id}`, {
    data: {
      description: closed.description,
      receivedDate: closed.receivedDate,
      status: 'Closed',
      rowVersion: closed.rowVersion,
    },
  });
  await newRequest(staff, 'Noise complaints near the stadium since January.', 5);
  const { id: requestId } = await newRequest(staff);
  const pdf = readFileSync(sample('dev-001.pdf'));
  const documentId = await upload(staff, requestId, 'dev-001.pdf', pdf);

  await staff.goto('/requests');
  await staff.locator('tbody tr').first().waitFor();
  await shoot(staff, 'requests');

  // The review half done, with the keyboard focus on the next suggestion.
  await staff.goto(`/documents/${documentId}`);
  await showPageImages(staff);
  const items = await suggestions(staff, documentId);
  const decide = async (i) => {
    await staff.keyboard.press(isPublic(items[i]) ? 'r' : 'a');
    await staff.waitForFunction(
      (n) =>
        document
          .querySelector('app-document-view > .confirmation')
          ?.textContent.match(/^\s*(Accepted|Rejected) item (\d+)\./)?.[2] === String(n),
      i + 1,
    );
  };
  const half = Math.ceil(items.length / 2);
  for (let i = 0; i < half; i++) await decide(i);
  await shoot(staff, 'review');
  for (let i = half; i < items.length; i++) await decide(i);
  await api(staff, 'POST', `/api/v1/documents/${documentId}/submit`);

  await api(supervisor, 'POST', `/api/v1/documents/${documentId}/approve`, { data: {} });
  const result = await api(supervisor, 'POST', `/api/v1/documents/${documentId}/exports`);
  await supervisor.goto(`/documents/${documentId}`);
  const report = supervisor.locator('.export-report');
  await report.waitFor();
  await scrollTo(report);
  await shoot(supervisor, 'verification');
  const file = await supervisor.request.get(`/api/v1/exports/${result.id}/file`);
  writeFileSync(join(output, 'dev-001-redacted.pdf'), await file.body());

  await supervisor.goto('/audit');
  await supervisor.getByRole('button', { name: 'Verify audit chain' }).click();
  await supervisor.getByText('Chain intact.').waitFor();
  await supervisor.locator('tbody tr').first().waitFor();
  await scrollTo(supervisor.locator('.verify'));
  await shoot(supervisor, 'audit-log');
} finally {
  await browser.close();
}
