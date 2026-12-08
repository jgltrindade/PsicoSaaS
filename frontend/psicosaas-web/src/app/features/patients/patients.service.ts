import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import {
  PagedResult,
  PatientDetail,
  PatientFormValue,
  PatientListItem,
  PatientListQuery,
  PatientSummary,
  Professional,
} from './patients.models';

@Injectable({ providedIn: 'root' })
export class PatientsService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/patients';

  list(query: PatientListQuery): Observable<PagedResult<PatientListItem>> {
    let params = new HttpParams().set('page', query.page).set('pageSize', query.pageSize);
    const search = query.search?.trim();
    if (search) {
      params = params.set('search', search);
    }
    if (query.status) {
      params = params.set('status', query.status);
    }
    if (query.filter) {
      params = params.set('filter', query.filter);
    }
    if (query.professionalUserId) {
      params = params.set('professionalUserId', query.professionalUserId);
    } else if (query.unassigned) {
      params = params.set('unassigned', true);
    }
    if (query.sort && query.sort !== 'Name') {
      params = params.set('sort', query.sort);
    }
    return this.http.get<PagedResult<PatientListItem>>(this.baseUrl, { params });
  }

  /** Contagens do topo da lista (mesmo escopo dela). */
  summary(professionalUserId?: string | null): Observable<PatientSummary> {
    const params = professionalUserId ? new HttpParams().set('professionalUserId', professionalUserId) : undefined;
    return this.http.get<PatientSummary>(`${this.baseUrl}/summary`, { params });
  }

  get(id: string): Observable<PatientDetail> {
    return this.http.get<PatientDetail>(`${this.baseUrl}/${id}`);
  }

  create(value: PatientFormValue): Observable<PatientDetail> {
    const { status: _status, ...body } = value;
    return this.http.post<PatientDetail>(this.baseUrl, body);
  }

  update(id: string, value: PatientFormValue): Observable<PatientDetail> {
    const { professionalUserIds: _professionals, ...body } = value;
    return this.http.put<PatientDetail>(`${this.baseUrl}/${id}`, body);
  }

  assign(id: string, professionalUserId: string): Observable<PatientDetail> {
    return this.http.post<PatientDetail>(`${this.baseUrl}/${id}/assignments`, { professionalUserId });
  }

  unassign(id: string, professionalUserId: string): Observable<PatientDetail> {
    return this.http.delete<PatientDetail>(`${this.baseUrl}/${id}/assignments/${professionalUserId}`);
  }

  /** Psicólogos ativos da organização (para vínculos). */
  professionals(): Observable<Professional[]> {
    return this.http.get<Professional[]>('/api/team/professionals');
  }
}
