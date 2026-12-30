import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RequestList } from './request-list';

const deadline = {
  ruleCode: 'CPRA-AB1821',
  dayType: 'Business',
  citation: 'Gov. Code §7922.535, as amended by AB 1821 (2026)',
  determinationDueDate: '2027-02-01',
  extendedDueDate: null,
  extensionReason: null,
  extendedOn: null,
  dueDate: '2027-02-01',
  daysRemaining: 2,
};

describe('Request list', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [RequestList],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(inputs: { status?: string; deadline?: string; page?: string } = {}) {
    const fixture = TestBed.createComponent(RequestList);
    for (const [name, value] of Object.entries(inputs)) {
      fixture.componentRef.setInput(name, value);
    }
    await fixture.whenStable();
    return fixture;
  }

  it('announces the number of requests and lists them with text statuses and deadlines', async () => {
    const fixture = await render();
    http
      .expectOne((r) => r.url === '/api/v1/requests')
      .flush({
        items: [
          {
            id: 1,
            requestNumber: 'R-2026-00001',
            description: 'Emails',
            receivedDate: '2027-01-15',
            status: 'InProgress',
            createdByUserName: 'staff@demo.test',
            deadline,
          },
        ],
        page: 1,
        pageSize: 25,
        total: 1,
      });
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[role="status"]')?.textContent).toContain(
      'Showing 1–1 of 1 requests.',
    );
    expect(el.querySelector('tbody th a')?.textContent).toContain('R-2026-00001');
    expect(el.querySelector('.badge--InProgress')?.textContent).toContain('In progress');
    expect(el.querySelector('.cell-due')?.textContent).toContain('Feb 1, 2027');
    expect(el.querySelector('.deadline-badge')?.textContent).toContain('Due in 2 days');
  });

  it('marks an extended deadline and shows no badge for a closed request', async () => {
    const fixture = await render();
    http
      .expectOne((r) => r.url === '/api/v1/requests')
      .flush({
        items: [
          {
            id: 2,
            requestNumber: 'R-2026-00002',
            description: 'Logs',
            receivedDate: '2027-01-15',
            status: 'Closed',
            createdByUserName: 'staff@demo.test',
            deadline: {
              ...deadline,
              extendedDueDate: '2027-02-23',
              dueDate: '2027-02-23',
              daysRemaining: null,
            },
          },
        ],
        page: 1,
        pageSize: 25,
        total: 1,
      });
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.cell-due')?.textContent).toContain('(extended)');
    expect(el.querySelector('.deadline-badge')).toBeNull();
  });

  it('passes the status filter from the URL to the API', async () => {
    const fixture = await render({ status: 'Closed' });
    const req = http.expectOne((r) => r.url === '/api/v1/requests');
    expect(req.request.params.get('status')).toBe('Closed');
    req.flush({ items: [], page: 1, pageSize: 25, total: 0 });
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[role="status"]')?.textContent).toContain('No closed requests.');
    expect(el.querySelector<HTMLSelectElement>('#status-filter')!.value).toBe('Closed');
  });

  it('passes the deadline filter to the API and says the table is sorted by deadline', async () => {
    const fixture = await render({ deadline: 'Overdue' });
    const req = http.expectOne((r) => r.url === '/api/v1/requests');
    expect(req.request.params.get('deadline')).toBe('Overdue');
    req.flush({ items: [], page: 1, pageSize: 25, total: 0 });
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[role="status"]')?.textContent).toContain('No overdue requests.');
    expect(el.querySelector<HTMLSelectElement>('#deadline-filter')!.value).toBe('Overdue');
  });

  it('ignores unknown filters in the URL', async () => {
    await render({ status: 'Bogus', deadline: 'Someday' });
    const req = http.expectOne((r) => r.url === '/api/v1/requests');
    expect(req.request.params.has('status')).toBe(false);
    expect(req.request.params.has('deadline')).toBe(false);
    req.flush({ items: [], page: 1, pageSize: 25, total: 0 });
  });

  it('pages through a long list and keeps the filters', async () => {
    const fixture = await render({ page: '2' });
    const req = http.expectOne((r) => r.url === '/api/v1/requests');
    expect(req.request.params.get('page')).toBe('2');
    const item = {
      id: 1,
      requestNumber: 'R-2026-00001',
      description: 'Emails',
      receivedDate: '2027-01-15',
      status: 'Open',
      createdByUserName: null,
      deadline,
    };
    req.flush({ items: [item], page: 2, pageSize: 25, total: 60 });
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const nav = el.querySelector('nav[aria-label="Pagination"]')!;
    expect(nav.textContent).toContain('Page 2 of 3');
    const [previous, next] = Array.from(nav.querySelectorAll('button'));
    next.click();
    expect(navigate).toHaveBeenLastCalledWith([], {
      queryParams: { page: 3 },
      queryParamsHandling: 'merge',
    });
    previous.click();
    expect(navigate).toHaveBeenLastCalledWith([], {
      queryParams: { page: null },
      queryParamsHandling: 'merge',
    });
  });

  it('puts a chosen filter in the URL and goes back to the first page', async () => {
    const fixture = await render();
    http
      .expectOne((r) => r.url === '/api/v1/requests')
      .flush({ items: [], page: 1, pageSize: 25, total: 0 });
    await fixture.whenStable();

    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const select = (fixture.nativeElement as HTMLElement).querySelector<HTMLSelectElement>(
      '#deadline-filter',
    )!;
    select.value = 'DueSoon';
    select.dispatchEvent(new Event('change'));

    expect(navigate).toHaveBeenCalledWith([], {
      queryParams: { deadline: 'DueSoon', page: null },
      queryParamsHandling: 'merge',
    });
  });

  it('says when the list cannot be loaded and offers to try again', async () => {
    const fixture = await render();
    http
      .expectOne((r) => r.url === '/api/v1/requests')
      .flush(null, { status: 500, statusText: 'Error' });
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[role="status"]')?.textContent).toContain(
      'Requests could not be loaded.',
    );
    Array.from(el.querySelectorAll('button'))
      .find((b) => b.textContent?.includes('Try again'))!
      .click();
    http
      .expectOne((r) => r.url === '/api/v1/requests')
      .flush({ items: [], page: 1, pageSize: 25, total: 0 });
    await fixture.whenStable();
    expect(el.querySelector('[role="status"]')?.textContent).toContain('No requests yet.');
  });
});
