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
import { join } from 'node:path';
import { PNG } from 'pngjs';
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
  waitUntilReady,
} from './app.mjs';

const { GIFEncoder, applyPalette, quantize } = gifenc;
const samplePdf = sample('dev-001.pdf');
const only = process.argv[2];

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
  const { id: requestId } = await newRequest(page);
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
  await waitUntilReady(page, documentId);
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
  const copyId = await upload(page, second.id, 'dev-001-redacted.pdf', body);
  await page.goto(`/documents/${copyId}`);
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
  const { id: requestId } = await newRequest(page);
  const documentId = await upload(page, requestId, 'dev-001.pdf', readFileSync(samplePdf));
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
