import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

/** Sessão ativa (um navegador/aparelho). Datas em UTC. */
export interface UserSession {
  id: string;
  device: string;
  ipAddress: string | null;
  organizationId: string;
  organizationName: string;
  startedAtUtc: string;
  lastActivityAtUtc: string;
  idleExpiresAtUtc: string;
  absoluteExpiresAtUtc: string;
  isCurrent: boolean;
}

@Injectable({ providedIn: 'root' })
export class SessionsService {
  private readonly http = inject(HttpClient);

  list(): Observable<UserSession[]> {
    return this.http.get<UserSession[]>('/api/auth/sessions');
  }

  revoke(id: string): Observable<void> {
    return this.http.delete<void>(`/api/auth/sessions/${id}`);
  }

  revokeOthers(): Observable<{ revoked: number }> {
    return this.http.post<{ revoked: number }>('/api/auth/sessions/revoke-others', null);
  }
}
