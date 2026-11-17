import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { PagedResult } from '../patients/patients.models';

export type AuditCategory = 'security' | 'operation';

export interface AuditEvent {
  id: string;
  occurredAtUtc: string;
  category: AuditCategory;
  eventType: string;
  userId: string | null;
  userName: string | null;
  email: string | null;
  organizationId: string | null;
  organizationName: string | null;
  entityName: string | null;
  entityId: string | null;
  ipAddress: string | null;
  details: string | null;
}

export interface AuditOption {
  id: string;
  name: string;
  email: string | null;
}

export interface AuditFilters {
  organizations: AuditOption[];
  users: AuditOption[];
  securityEventTypes: string[];
  operationEventTypes: string[];
}

export interface AuditQuery {
  from?: string | null;
  to?: string | null;
  userId?: string | null;
  organizationId?: string | null;
  eventType?: string | null;
  category?: AuditCategory | null;
  page: number;
  pageSize: number;
}

/** Rótulos dos eventos de segurança (os de operação mostram o código, ex.: "patient.created"). */
export const SECURITY_EVENT_LABELS: Readonly<Record<string, string>> = {
  'auth.login.failed': 'Falha de login',
  'auth.login.blocked': 'Login durante bloqueio',
  'auth.logout': 'Saída (logout)',
  'auth.refresh.reuse-detected': 'Reuso de sessão detectado',
  'auth.password-reset.requested': 'Redefinição de senha solicitada',
  'auth.password-reset.completed': 'Senha redefinida',
  'auth.password-reset.failed': 'Falha na redefinição de senha',
  'auth.password.changed': 'Senha alterada',
  'auth.password.change-failed': 'Falha ao alterar senha',
  'auth.session.revoked': 'Sessão encerrada',
  'auth.sessions.revoked-others': 'Outras sessões encerradas',
  'team.invitation.accept-failed': 'Falha ao aceitar convite',
  'access.denied': 'Acesso negado',
  'access.cross-tenant': 'Tentativa entre organizações',
};

@Injectable({ providedIn: 'root' })
export class AuditService {
  private readonly http = inject(HttpClient);

  filters(): Observable<AuditFilters> {
    return this.http.get<AuditFilters>('/api/audit/filters');
  }

  events(query: AuditQuery): Observable<PagedResult<AuditEvent>> {
    let params = new HttpParams().set('page', query.page).set('pageSize', query.pageSize);
    for (const key of ['from', 'to', 'userId', 'organizationId', 'eventType', 'category'] as const) {
      const value = query[key];
      if (value) {
        params = params.set(key, value);
      }
    }
    return this.http.get<PagedResult<AuditEvent>>('/api/audit/events', { params });
  }
}
