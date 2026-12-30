import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from './auth.service';

describe('Auth service', () => {
  const supervisor = { isAuthenticated: true, userName: 's@demo.test', roles: ['Supervisor'] };
  let http: HttpTestingController;
  let auth: AuthService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
  });

  afterEach(() => http.verify());

  async function signIn(): Promise<void> {
    const done = auth.login('s@demo.test', 'a password');
    http.expectOne('/api/v1/auth/login').flush(supervisor);
    await done;
  }

  it('starts signed out when the API cannot be reached', async () => {
    const done = auth.init();
    http.expectOne('/api/v1/auth/antiforgery').error(new ProgressEvent('error'));
    await done;

    expect(auth.isAuthenticated()).toBe(false);
  });

  it('knows the user and role after signing in', async () => {
    await signIn();

    expect(auth.user().userName).toBe('s@demo.test');
    expect(auth.isSupervisor()).toBe(true);
  });

  it('stays signed out when signing in fails', async () => {
    const done = auth.login('s@demo.test', 'wrong');
    http.expectOne('/api/v1/auth/login').flush(null, { status: 401, statusText: 'Unauthorized' });

    await expect(done).rejects.toMatchObject({ status: 401 });
    expect(auth.isAuthenticated()).toBe(false);
  });

  it('forgets the user on signing out, even if the request fails', async () => {
    await signIn();
    const done = auth.logout();
    http.expectOne('/api/v1/auth/logout').error(new ProgressEvent('error'));

    await expect(done).rejects.toBeTruthy();
    expect(auth.isAuthenticated()).toBe(false);
  });
});
