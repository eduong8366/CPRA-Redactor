import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthService } from './auth.service';
import { sessionInterceptor } from './session.interceptor';

describe('Session interceptor', () => {
  let http: HttpTestingController;
  let client: HttpClient;
  let auth: AuthService;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([sessionInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    client = TestBed.inject(HttpClient);
    auth = TestBed.inject(AuthService);
    const signedIn = auth.login('staff@demo.test', 'a password');
    http
      .expectOne('/api/v1/auth/login')
      .flush({ isAuthenticated: true, userName: 'staff@demo.test', roles: ['Staff'] });
    await signedIn;
  });

  afterEach(() => http.verify());

  /** Sends a request that fails, and returns the status the caller sees and where the app went. */
  function fail(url: string, status: number) {
    const router = TestBed.inject(Router);
    vi.spyOn(router, 'url', 'get').mockReturnValue('/documents/7');
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    let seen = 0;
    client.get(url).subscribe({ error: (e: { status: number }) => (seen = e.status) });
    http.expectOne(url).flush(null, { status, statusText: 'Error' });
    return { seen, navigate };
  }

  it('returns to sign-in, and remembers the page, when the session has ended', () => {
    const { seen, navigate } = fail('/api/v1/documents/7', 401);

    expect(auth.isAuthenticated()).toBe(false);
    expect(navigate).toHaveBeenCalledWith(['/login'], {
      queryParams: { returnUrl: '/documents/7', expired: 1 },
    });
    expect(seen).toBe(401);
  });

  it('leaves a failed sign-in to the sign-in page', () => {
    const { seen, navigate } = fail('/api/v1/auth/me', 401);

    expect(navigate).not.toHaveBeenCalled();
    expect(seen).toBe(401);
  });

  it('does not end the session for other errors', () => {
    const { seen, navigate } = fail('/api/v1/audit', 403);

    expect(auth.isAuthenticated()).toBe(true);
    expect(navigate).not.toHaveBeenCalled();
    expect(seen).toBe(403);
  });
});
