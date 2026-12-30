import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { AuditEvent, ChainVerification, PagedResult } from '../../core/api-types';

export interface AuditFilter {
  requestId: number | null;
  /** Local dates, YYYY-MM-DD; "to" is inclusive. */
  from: string | null;
  to: string | null;
  page: number;
}

@Injectable({ providedIn: 'root' })
export class AuditService {
  private readonly http = inject(HttpClient);

  query(filter: AuditFilter): Observable<PagedResult<AuditEvent>> {
    let params = new HttpParams().set('page', filter.page).set('pageSize', 50);
    if (filter.requestId !== null) {
      params = params.set('requestId', filter.requestId);
    }
    if (filter.from) {
      params = params.set('from', new Date(`${filter.from}T00:00:00`).toISOString());
    }
    if (filter.to) {
      const end = new Date(`${filter.to}T00:00:00`);
      end.setDate(end.getDate() + 1);
      params = params.set('to', end.toISOString());
    }
    return this.http.get<PagedResult<AuditEvent>>('/api/v1/audit', { params });
  }

  verifyChain(): Observable<ChainVerification> {
    return this.http.get<ChainVerification>('/api/v1/audit/verify-chain');
  }
}

/** One entry per name in AuditActions.cs; a backend test checks that none is missing. */
const actionLabels: Record<string, string> = {
  'auth.login': 'Signed in',
  'auth.login_failed': 'Sign-in failed',
  'auth.logout': 'Signed out',
  'request.create': 'Created request',
  'request.update': 'Updated request',
  'request.extend': 'Extended deadline',
  'holiday.add': 'Added holiday',
  'holiday.remove': 'Removed holiday',
  'document.upload': 'Uploaded document',
  'document.extract': 'Extracted text',
  'document.detect': 'Checked for private information',
  'document.process_failed': 'Processing failed',
  'document.reprocess': 'Queued document again',
  'document.delete': 'Deleted document',
  'document.purge': 'Deleted expired document',
  'document.acknowledge_ai_incomplete': 'Confirmed reading pages the AI missed',
  'document.submit': 'Submitted for approval',
  'document.approve': 'Approved review',
  'document.return': 'Returned for more review',
  'suggestion.decide': 'Decided suggestion',
  'suggestion.accept_all': 'Accepted all occurrences',
  'suggestion.add_manual': 'Added redaction',
  'suggestion.remove_manual': 'Removed redaction',
  'export.create': 'Exported document',
  'export.download': 'Downloaded export',
};

export function actionLabel(action: string): string {
  return actionLabels[action] ?? action;
}
