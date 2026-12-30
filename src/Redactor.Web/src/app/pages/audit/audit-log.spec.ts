import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuditLog } from './audit-log';

const event = {
  id: 3,
  occurredAtUtc: '2026-12-01T17:00:00Z',
  actorUserId: 'u1',
  actorUserName: 'staff@demo.test',
  actorRole: 'Staff',
  action: 'request.update',
  entityType: 'RecordsRequest',
  entityId: '1',
  requestId: 1,
  documentId: null,
  detailsJson: '{"fields":["Description","Status"],"statusFrom":"Open","statusTo":null}',
  correlationId: 'c',
  hash: 'h',
};

describe('Audit log page', () => {
  let fixture: ComponentFixture<AuditLog>;
  let http: HttpTestingController;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [AuditLog],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(AuditLog);
    await fixture.whenStable();
    http
      .expectOne((r) => r.url === '/api/v1/audit')
      .flush({
        items: [event],
        page: 1,
        pageSize: 50,
        total: 1,
      });
    await fixture.whenStable();
  });

  afterEach(() => http.verify());

  const el = () => fixture.nativeElement as HTMLElement;

  function clickVerify(): void {
    Array.from(el().querySelectorAll('button'))
      .find((b) => b.textContent?.includes('Verify audit chain'))!
      .click();
  }

  it('shows events with readable actions and compact details', () => {
    const row = el().querySelector('tbody tr')!;
    expect(row.textContent).toContain('Updated request');
    expect(row.textContent).toContain('request.update');
    expect(row.textContent).toContain('fields: Description, Status; statusFrom: Open');
    expect(row.textContent).not.toContain('statusTo');
    expect(row.querySelector('a')?.getAttribute('href')).toBe('/requests/1');
  });

  it('announces an intact chain in a live region', async () => {
    clickVerify();
    await fixture.whenStable();
    http.expectOne('/api/v1/audit/verify-chain').flush({
      isValid: true,
      checkedCount: 42,
      firstInvalidId: null,
      reason: null,
      verifiedAtUtc: '2026-12-01T17:00:00Z',
    });
    await fixture.whenStable();

    const region = el().querySelector('.verify__result')!;
    expect(region.getAttribute('role')).toBe('status');
    expect(region.textContent).toContain('Chain intact.');
    expect(region.textContent).toContain('All 42 events verified');
  });

  it('announces where a broken chain fails, in words', async () => {
    clickVerify();
    await fixture.whenStable();
    http.expectOne('/api/v1/audit/verify-chain').flush({
      isValid: false,
      checkedCount: 5,
      firstInvalidId: 5,
      reason: 'The event may have been modified.',
      verifiedAtUtc: '2026-12-01T17:00:00Z',
    });
    await fixture.whenStable();

    const text = el().querySelector('.verify__result')!.textContent;
    expect(text).toContain('Chain broken at event 5.');
    expect(text).toContain('The event may have been modified.');
  });

  /** Changes a query parameter and answers the request it causes. */
  async function show(inputs: Record<string, string>, items: object[], total = items.length) {
    for (const [name, value] of Object.entries(inputs)) {
      fixture.componentRef.setInput(name, value);
    }
    await fixture.whenStable();
    const req = http.expectOne((r) => r.url === '/api/v1/audit');
    req.flush({ items, page: Number(inputs['page'] ?? 1), pageSize: 50, total });
    await fixture.whenStable();
    return req.request.params;
  }

  it('names the application, deleted users and visitors who are not signed in', async () => {
    await show({ requestId: '1' }, [
      { ...event, id: 3, actorUserId: null, actorUserName: null, actorRole: 'System' },
      { ...event, id: 2, actorUserId: 'gone', actorUserName: null, actorRole: 'Staff' },
      { ...event, id: 1, actorUserId: null, actorUserName: null, actorRole: null },
    ]);

    const who = Array.from(el().querySelectorAll('tbody tr')).map((row) =>
      row.children[2].textContent.trim(),
    );
    expect(who).toEqual(['System', 'Deleted user', 'Not signed in']);
  });

  it('writes out counts by category and leaves out empty lists', async () => {
    await show({ requestId: '1' }, [
      {
        ...event,
        action: 'document.detect',
        detailsJson: '{"suggestionCount":3,"byCategory":{"EMAIL":2,"PHONE":1},"failedPages":[]}',
      },
    ]);

    const row = el().querySelector('tbody tr')!;
    expect(row.textContent).toContain('Checked for private information');
    expect(row.querySelector('.details')?.textContent).toBe(
      'suggestionCount: 3; byCategory: EMAIL 2, PHONE 1',
    );
  });

  it('includes the whole last day of a date range', async () => {
    const params = await show({ from: '2026-12-01', to: '2026-12-02' }, []);

    expect(params.get('from')).toBe(new Date(2026, 11, 1).toISOString());
    expect(params.get('to')).toBe(new Date(2026, 11, 3).toISOString());
    expect(el().querySelector('.result-summary')?.textContent).toContain(
      'No audit events match these filters.',
    );
  });

  it('puts the filters and the page in the URL', async () => {
    await show({ page: '2' }, [event], 120);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

    expect(el().querySelector('.pagination')?.textContent).toContain('Page 2 of 3');
    const [newer, older] = Array.from(el().querySelectorAll<HTMLElement>('.pagination button'));
    older.click();
    expect(navigate).toHaveBeenLastCalledWith([], {
      queryParams: { page: 3 },
      queryParamsHandling: 'merge',
    });
    newer.click();
    expect(navigate).toHaveBeenLastCalledWith([], {
      queryParams: { page: null },
      queryParamsHandling: 'merge',
    });

    const id = el().querySelector<HTMLInputElement>('#filter-request')!;
    id.value = '7';
    id.dispatchEvent(new Event('input'));
    el().querySelector('form')!.dispatchEvent(new Event('submit'));
    expect(navigate).toHaveBeenLastCalledWith([], {
      queryParams: { requestId: '7', from: null, to: null, page: null },
    });
  });

  it('says when the integrity check could not run', async () => {
    clickVerify();
    await fixture.whenStable();
    http
      .expectOne('/api/v1/audit/verify-chain')
      .flush({ title: 'Too busy' }, { status: 503, statusText: 'Unavailable' });
    await fixture.whenStable();

    expect(el().querySelector('.verify__result')?.textContent).toContain('The check could not run');
  });
});
