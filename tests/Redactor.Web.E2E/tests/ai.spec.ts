import { expect, test } from '@playwright/test';
import {
  createRequest,
  decideAll,
  expectNoAxeViolations,
  failingAiPdf,
  staff,
  tabTo,
  uploadSample,
} from './helpers';

test.use({ storageState: staff.storageState });

// The S10 demo: rule and AI suggestions side by side, with reasons and confidence.
test('shows AI suggestions next to rule suggestions, saying who found each', async ({ page }) => {
  const requestId = await createRequest(page);
  const documentId = await uploadSample(page, requestId);
  await page.goto(`/documents/${documentId}`);

  await expect(
    page.getByText(/by AI detection \(fake provider, model fixture-[0-9a-f]{8}, prompt llm-\d+\)/),
  ).toBeVisible();
  const aiOption = page.getByRole('option').filter({ hasText: 'Maria Adeyemi' }).first();
  await aiOption.click();
  const facts = page.locator('.review-facts');
  await expect(facts).toContainText('Found by');
  await expect(facts).toContainText('AI');
  await expect(facts).toContainText('AI: A private person named in the case.');
  await expect(facts).toContainText('85%');
  await expectNoAxeViolations(page, 'review with AI suggestions');
});

// Pages the AI could not check block submission until a reviewer confirms reading them.
test('confirms the pages AI detection missed with the keyboard, then submits', async ({ page }) => {
  const requestId = await createRequest(page);
  const documentId = await uploadSample(page, requestId, failingAiPdf);

  // Before the first decision, the check can also be run again.
  await page.goto(`/documents/${documentId}`);
  await expect(page.getByRole('button', { name: 'Check this document again' })).toBeVisible();
  await expectNoAxeViolations(page, 'the AI-incomplete banner, before review starts');

  await decideAll(page, documentId);
  await page.reload();
  const heading = page.locator('#ai-incomplete-heading');
  await expect(heading).toContainText('AI detection incomplete for page 1: review manually');
  await expect(page.getByText('AI detection did not check every page.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Submit for approval' })).toHaveCount(0);
  await expectNoAxeViolations(page, 'the AI-incomplete banner');

  await tabTo(page, '.callout--warning button');
  await expect(page.locator(':focus')).toHaveText('I have read page 1');
  await page.keyboard.press('Enter');
  await expect(page.locator('app-document-view > .confirmation')).toContainText(
    'Confirmed: you read page 1.',
  );
  await expect(heading).toBeFocused();
  await expect(page.getByText(/Confirmed as read by staff@demo\.test/)).toBeVisible();
  await expectNoAxeViolations(page, 'the AI-incomplete banner, confirmed');

  await tabTo(page, 'app-workflow-panel button.button');
  await expect(page.locator(':focus')).toHaveText('Submit for approval');
  await page.keyboard.press('Enter');
  await expect(page.locator('app-workflow-panel .confirmation')).toHaveText(
    'Submitted for approval.',
  );
});
