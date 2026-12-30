import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { AiStatus } from '../../core/api-types';
import { AuthService } from '../../core/auth.service';

type CheckState = 'checking' | 'ok' | 'error';

interface AiRow {
  state: 'checking' | 'ok' | 'error' | 'info';
  label: string;
  detail: string;
}

@Component({
  selector: 'app-status',
  templateUrl: './status.html',
  styleUrl: './status.scss',
})
export class Status implements OnInit {
  private readonly http = inject(HttpClient);

  protected readonly auth = inject(AuthService);
  protected readonly api = signal<CheckState>('checking');
  /** Null while checking; 'error' when the API did not answer. */
  protected readonly ai = signal<AiStatus | 'error' | null>(null);
  protected readonly aiRow = computed(() => aiRow(this.ai()));
  protected readonly icons = { checking: '…', ok: '✔', error: '✖', info: 'ℹ' };

  ngOnInit(): void {
    this.check();
  }

  protected check(): void {
    this.api.set('checking');
    this.http.get<{ status: string }>('/api/v1/ping').subscribe({
      next: (r) => this.api.set(r.status === 'ok' ? 'ok' : 'error'),
      error: () => this.api.set('error'),
    });

    // Which model is configured is only shown to signed-in staff.
    if (this.auth.isAuthenticated()) {
      this.ai.set(null);
      this.http.get<AiStatus>('/api/v1/llm/status').subscribe({
        next: (s) => this.ai.set(s),
        error: () => this.ai.set('error'),
      });
    }
  }

  protected label(state: CheckState): string {
    switch (state) {
      case 'checking':
        return 'Checking…';
      case 'ok':
        return 'Operational';
      case 'error':
        return 'Unavailable';
    }
  }
}

function aiRow(status: AiStatus | 'error' | null): AiRow {
  if (status === null) {
    return { state: 'checking', label: 'Checking…', detail: '' };
  }
  const withoutAi =
    'Uploaded documents are checked by the pattern rules only, and a reviewer must read them in full.';
  if (status === 'error') {
    return { state: 'error', label: 'Unknown', detail: 'The API did not answer.' };
  }
  switch (status.availability) {
    case 'Ready':
      return { state: 'ok', label: 'Operational', detail: `Local model ${status.model}.` };
    case 'Unreachable':
      return {
        state: 'error',
        label: 'Unavailable',
        detail: `Ollama does not answer. Start it, then check again. ${withoutAi}`,
      };
    case 'ModelNotFound':
      return {
        state: 'error',
        label: 'Unavailable',
        detail: `The model ${status.model} is not installed. Run "ollama pull ${status.model}", then check again. ${withoutAi}`,
      };
    case 'SampleAnswers':
      return {
        state: 'info',
        label: 'Sample answers',
        detail:
          'No model is in use. The answers were prepared for the sample documents, so other documents get few or no AI suggestions.',
      };
    case 'Off':
      return { state: 'info', label: 'Turned off', detail: withoutAi };
  }
}
