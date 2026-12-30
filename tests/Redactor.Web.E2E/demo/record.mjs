// Records the README's demo video and GIF from a running application (scripts/setup.ps1).
//
//   $env:DEMO_STAFF_PASSWORD = '...'; $env:DEMO_SUPERVISOR_PASSWORD = '...'
//   node demo/record.mjs          (add "gif" or "video" for one of them)
//
// Playwright records video at a fixed, high bitrate. To shrink it to about a third for the repository:
//   ffmpeg -i demo.webm -c:v libvpx-vp9 -crf 34 -b:v 0 small.webm
// (Playwright's own ffmpeg, installed by "npx playwright install ffmpeg", can do this.)
//
// It adds one request per recording to the application's database. Only the caption bar is added to the
// pages; everything else is the application as it runs. All input after signing in is keyboard input,
// except choosing the file and moving between pages.
import { chromium } from '@playwright/test';
import gifenc from 'gifenc';
import { mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { PNG } from 'pngjs';

const { GIFEncoder, applyPalette, quantize } = gifenc;
const here = dirname(fileURLToPath(import.meta.url));
const root = join(here, '../../..');
const media = join(root, 'docs/media');
const samplePdf = join(root, 'data/synthetic/dev/dev-001.pdf');
const baseURL = process.env.E2E_BASE_URL ?? 'http://localhost:5288';
const size = { width: 1280, height: 800 };
const only = process.argv[2];

const accounts = {
  staff: { email: 'staff@demo.test', password: process.env.DEMO_STAFF_PASSWORD },
  supervisor: { email: 'supervisor@demo.test', password: process.env.DEMO_SUPERVISOR_PASSWORD },
};
if (!accounts.staff.password || !accounts.supervisor.password) {
  throw new Error(
    'Set DEMO_STAFF_PASSWORD and DEMO_SUPERVISOR_PASSWORD (scripts/setup.ps1 shows them).',
  );
}

/** Shows a caption along the bottom of the window. */
async function caption(page, text) {
  await page.evaluate((value) => {
    let bar = document.getElementById('demo-caption');
    if (!bar) {
      bar = document.createElement('div');
      bar.id = 'demo-caption';
      bar.setAttribute('aria-hidden', 'true');
      Object.assign(bar.style, {
        position: 'fixed',
        inset: 'auto 0 0 0',
        zIndex: '1000',
        padding: '14px 24px',
        background: '#111',
        color: '#fff',
        font: '600 20px/1.35 "Segoe UI", system-ui, sans-serif',
        textAlign: 'center',
      });
      document.body.append(bar);
    }
    bar.textContent = value;
  }, text);
}

const announcement = (page, selector = 'app-document-view > .confirmation') =>
  page.locator(selector).innerText();

async function signIn(page, { email, password }) {
  await page.goto('/login');
  await page.fill('#email', email);
  await page.fill('#password', password);
  await page.keyboard.press('Enter');
  await page.getByText(`Signed in as ${email}`).waitFor({ state: 'attached' });
}

async function api(page, method, path, options = {}) {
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

async function newRequest(page) {
  const receivedDate = new Date(Date.now() - 48 * 3600_000).toISOString().slice(0, 10);
  const description = 'Incident reports from the Oak Valley Sports Complex, March 2026.';
  return (await api(page, 'POST', '/api/v1/requests', { data: { description, receivedDate } })).id;
}

/** The suggestions in list order, with the text each one covers. */
async function suggestions(page, documentId) {
  const list = await api(page, 'GET', `/api/v1/documents/${documentId}/suggestions`);
  const { text } = await api(page, 'GET', `/api/v1/documents/${documentId}/text`);
  return list.suggestions.map((s) => ({ ...s, value: text.slice(s.charStart, s.charEnd) }));
}

/** The records office's own phone number and email are public, so a reviewer rejects them. */
const isPublic = (s) => s.value === '916.555.0110' || s.value.endsWith('@cityofriverbend.example');

async function showPageImages(page) {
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

async function recordVideo(browser) {
  const folder = join(here, '../test-results/video');
  rmSync(folder, { recursive: true, force: true });
  const context = await browser.newContext({
    baseURL,
    viewport: size,
    recordVideo: { dir: folder, size },
  });
  const page = await context.newPage();
  const pause = (ms) => page.waitForTimeout(ms);

  await page.goto('/');
  await caption(page, 'Reviewing a public record before release. All data is synthetic.');
  await pause(3500);
  await signIn(page, accounts.staff);
  const requestId = await newRequest(page);
  await page.goto(`/requests/${requestId}`);
  await page.locator('#file').waitFor();
  await caption(
    page,
    'A staff member opens a records request and uploads a police incident report.',
  );
  await pause(3000);
  await page.locator('#file').scrollIntoViewIfNeeded();
  await page.setInputFiles('#file', samplePdf);
  await pause(1500);
  await page.getByRole('button', { name: 'Upload', exact: true }).click();
  await caption(page, 'Pattern rules and a language model running on this computer check it.');
  const link = page.getByRole('link', { name: /dev-001\.pdf/ }).first();
  await link.waitFor();
  const [{ id: documentId }] = await api(page, 'GET', `/api/v1/requests/${requestId}/documents`);
  while ((await api(page, 'GET', `/api/v1/documents/${documentId}`)).status !== 'ReadyForReview') {
    await pause(500);
  }
  await pause(3000);

  await link.click();
  await showPageImages(page);
  const items = await suggestions(page, documentId);
  await caption(
    page,
    `${items.length} suggestions, each marked on the page. The software suggests; a person decides.`,
  );
  await pause(4500);
  for (const [i, s] of items.entries()) {
    const reject = isPublic(s);
    if (i === 0) {
      await caption(page, 'A accepts: this name will be removed from the released copy.');
      await pause(2500);
    } else if (reject) {
      await caption(
        page,
        "R rejects: this is the records office's own contact detail, so it stays public.",
      );
      await pause(2500);
    } else if (i === 3) {
      await caption(page, 'The whole review works from the keyboard.');
    }
    await page.keyboard.press(reject ? 'r' : 'a');
    await page.waitForFunction(
      (n) =>
        document
          .querySelector('app-document-view > .confirmation')
          ?.textContent.includes(`item ${n}.`),
      i + 1,
    );
    await pause(i < 3 || reject ? 1500 : 500);
  }

  const submit = page.getByRole('button', { name: 'Submit for approval' });
  await submit.scrollIntoViewIfNeeded();
  await caption(page, 'Every suggestion is decided, so the review goes to a supervisor.');
  await pause(2500);
  await submit.focus();
  await page.keyboard.press('Enter');
  await page.getByText('Submitted for approval.').first().waitFor();
  await pause(2000);

  await context.clearCookies();
  await signIn(page, accounts.supervisor);
  await page.goto(`/documents/${documentId}`);
  const approve = page.getByRole('button', { name: 'Approve', exact: true });
  await approve.scrollIntoViewIfNeeded();
  await caption(
    page,
    'A supervisor, who cannot be the person who submitted it, approves the review.',
  );
  await pause(3500);
  await approve.focus();
  await page.keyboard.press('Enter');
  const exportButton = page.locator('app-workflow-panel button[aria-describedby="export-hint"]');
  await exportButton.waitFor();
  await caption(
    page,
    'The export removes the accepted text from the file, then checks the result.',
  );
  await pause(3000);
  await exportButton.focus();
  await page.keyboard.press('Enter');
  await page.locator('#export-report-heading').waitFor();
  await page
    .locator('#export-report-heading')
    .evaluate((h) => h.scrollIntoView({ block: 'start' }));
  await caption(page, 'It can be downloaded only because every check passed.');
  await pause(5000);

  // Show the exported file itself, drawn by the same viewer, with the extracted text next to it.
  const [latest] = (await api(page, 'GET', `/api/v1/documents/${documentId}/workflow`)).exports;
  const exported = await page.request.get(`/api/v1/exports/${latest.id}/file`);
  const body = await exported.body();
  const second = await newRequest(page);
  const copy = await api(page, 'POST', `/api/v1/requests/${second}/documents`, {
    multipart: {
      file: { name: 'dev-001-redacted.pdf', mimeType: 'application/pdf', buffer: body },
    },
  });
  while ((await api(page, 'GET', `/api/v1/documents/${copy.id}`)).status !== 'ReadyForReview') {
    await pause(500);
  }
  await page.goto(`/documents/${copy.id}`);
  await page.locator('.text-lines').first().waitFor();
  await page.locator('#text-heading').evaluate((h) => h.scrollIntoView({ block: 'start' }));
  await caption(page, 'The exported file, opened again: the removed text cannot be extracted.');
  await pause(5000);
  await page.getByLabel('Page images').check();
  await page.locator('canvas').waitFor();
  await page.locator('canvas').evaluate((c) => c.scrollIntoView({ block: 'start' }));
  await caption(page, 'Black boxes mark where it was. Nothing is hidden underneath them.');
  await pause(5000);

  const video = page.video();
  await context.close();
  await video.saveAs(join(media, 'demo.webm'));
}

/** Frames with a delay each; pixels that did not change are left transparent, which keeps the file small. */
class GifRecorder {
  encoder = GIFEncoder();
  previous = null;

  async add(page, delay) {
    const { data, width, height } = PNG.sync.read(await page.screenshot());
    const palette = quantize(data, 255);
    const index = applyPalette(data, palette);
    const transparentIndex = palette.length;
    const pixels = new Uint32Array(data.buffer, data.byteOffset, width * height);
    if (this.previous) {
      for (let i = 0; i < pixels.length; i++) {
        if (pixels[i] === this.previous[i]) index[i] = transparentIndex;
      }
    }
    this.previous = pixels.slice();
    this.encoder.writeFrame(index, width, height, {
      palette: [...palette, [0, 0, 0]],
      delay,
      transparent: true,
      transparentIndex,
      dispose: 1,
    });
  }

  save(path) {
    this.encoder.finish();
    writeFileSync(path, this.encoder.bytes());
  }
}

async function recordGif(browser) {
  const context = await browser.newContext({ baseURL, viewport: size });
  const page = await context.newPage();
  await signIn(page, accounts.staff);
  const requestId = await newRequest(page);
  const { id: documentId } = await api(page, 'POST', `/api/v1/requests/${requestId}/documents`, {
    multipart: {
      file: { name: 'dev-001.pdf', mimeType: 'application/pdf', buffer: readFileSync(samplePdf) },
    },
  });
  while ((await api(page, 'GET', `/api/v1/documents/${documentId}`)).status !== 'ReadyForReview') {
    await page.waitForTimeout(500);
  }
  await page.goto(`/documents/${documentId}`);
  await showPageImages(page);
  const items = await suggestions(page, documentId);

  const gif = new GifRecorder();
  await caption(page, 'Keyboard only: A accepts, R rejects, U undoes, arrows move.');
  await gif.add(page, 3000);
  const press = async (key, expected) => {
    await page.keyboard.press(key);
    if (expected) {
      await page.getByRole('status').filter({ hasText: expected }).first().waitFor();
    }
    await page.waitForTimeout(150);
    const said = expected ? ` · Announced: "${await announcement(page)}"` : '';
    await caption(page, `Key: ${key.replace('Arrow', '').toUpperCase()}${said}`);
    await gif.add(page, expected ? 1500 : 700);
  };
  await press('a', 'Accepted item 1.');
  await press('a', 'Accepted item 2.');
  await press('r', 'Rejected item 3.');
  await press('ArrowUp');
  await press('u', 'Item 3 is pending again.');
  await press('a', 'Accepted item 3.');
  for (let i = 3; i < items.length; i++) {
    const reject = isPublic(items[i]);
    await press(reject ? 'r' : 'a', `${reject ? 'Rejected' : 'Accepted'} item ${i + 1}.`);
  }
  await caption(page, 'Every suggestion is decided. The review can be submitted for approval.');
  await gif.add(page, 3500);
  gif.save(join(media, 'keyboard-review.gif'));
  await context.close();
}

mkdirSync(media, { recursive: true });
const browser = await chromium.launch({ channel: process.env.E2E_CHANNEL || undefined });
try {
  if (only !== 'gif') await recordVideo(browser);
  if (only !== 'video') await recordGif(browser);
} finally {
  await browser.close();
}
