import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AiStatus } from '../../core/api-types';
import { AuthService } from '../../core/auth.service';
import { Status } from './status';

describe('Status page', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [Status],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function setup() {
    const fixture = TestBed.createComponent(Status);
    fixture.detectChanges();
    return fixture;
  }

  it('announces Operational in text when the API responds ok', async () => {
    const fixture = setup();
    http.expectOne('/api/v1/ping').flush({ status: 'ok' });
    await fixture.whenStable();
    fixture.detectChanges();

    const status = (fixture.nativeElement as HTMLElement).querySelector('[role="status"]');
    expect(status?.textContent).toContain('Operational');
  });

  it('announces Unavailable when the API errors', async () => {
    const fixture = setup();
    http
      .expectOne('/api/v1/ping')
      .flush('down', { status: 503, statusText: 'Service Unavailable' });
    await fixture.whenStable();
    fixture.detectChanges();

    const status = (fixture.nativeElement as HTMLElement).querySelector('[role="status"]');
    expect(status?.textContent).toContain('Unavailable');
  });

  describe('signed in', () => {
    async function aiStatus(availability: AiStatus['availability']): Promise<string> {
      const login = TestBed.inject(AuthService).login('staff@demo.test', 'x');
      http
        .expectOne('/api/v1/auth/login')
        .flush({ isAuthenticated: true, userName: 'staff@demo.test', roles: ['Staff'] });
      await login;
      const fixture = setup();
      http.expectOne('/api/v1/ping').flush({ status: 'ok' });
      http
        .expectOne('/api/v1/llm/status')
        .flush({ provider: 'Ollama', model: 'qwen3:8b', availability } satisfies AiStatus);
      await fixture.whenStable();
      fixture.detectChanges();
      return (fixture.nativeElement as HTMLElement).querySelector('#ai-status')!.textContent!;
    }

    it('names the model when it is ready', async () => {
      const text = await aiStatus('Ready');
      expect(text).toContain('Operational');
      expect(text).toContain('Local model qwen3:8b.');
    });

    it('says what to do when Ollama is not running', async () => {
      expect(await aiStatus('Unreachable')).toContain('Ollama does not answer. Start it');
    });

    it('gives the command when the model is missing', async () => {
      expect(await aiStatus('ModelNotFound')).toContain('Run "ollama pull qwen3:8b"');
    });

    it('does not present sample answers as a model', async () => {
      expect(await aiStatus('SampleAnswers')).toContain('No model is in use.');
    });
  });
});
