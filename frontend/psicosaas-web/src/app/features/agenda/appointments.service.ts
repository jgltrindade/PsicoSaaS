import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { PagedResult } from '../patients/patients.models';
import { Appointment, AppointmentScheduleRequest, CreateAppointmentRequest } from './agenda.models';

export interface AppointmentRange {
  from: Date;
  to: Date;
  professionalUserId?: string | null;
}

@Injectable({ providedIn: 'root' })
export class AppointmentsService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/appointments';

  /** Instantes enviados em UTC (ISO com "Z"), evitando problemas com "+" na query string. */
  list(range: AppointmentRange): Observable<Appointment[]> {
    let params = new HttpParams().set('from', range.from.toISOString()).set('to', range.to.toISOString());
    if (range.professionalUserId) {
      params = params.set('professionalUserId', range.professionalUserId);
    }
    return this.http.get<Appointment[]>(this.baseUrl, { params });
  }

  listForPatient(patientId: string, pageSize = 10): Observable<PagedResult<Appointment>> {
    return this.http.get<PagedResult<Appointment>>(`/api/patients/${patientId}/appointments`, {
      params: new HttpParams().set('page', 1).set('pageSize', pageSize),
    });
  }

  get(id: string): Observable<Appointment> {
    return this.http.get<Appointment>(`${this.baseUrl}/${id}`);
  }

  create(request: CreateAppointmentRequest): Observable<Appointment> {
    return this.http.post<Appointment>(this.baseUrl, request);
  }

  update(id: string, request: AppointmentScheduleRequest): Observable<Appointment> {
    return this.http.put<Appointment>(`${this.baseUrl}/${id}`, request);
  }

  confirm(id: string): Observable<Appointment> {
    return this.http.post<Appointment>(`${this.baseUrl}/${id}/confirm`, null);
  }

  cancel(id: string, reason: string): Observable<Appointment> {
    return this.http.post<Appointment>(`${this.baseUrl}/${id}/cancel`, { reason });
  }

  complete(id: string): Observable<Appointment> {
    return this.http.post<Appointment>(`${this.baseUrl}/${id}/complete`, null);
  }

  markNoShow(id: string): Observable<Appointment> {
    return this.http.post<Appointment>(`${this.baseUrl}/${id}/no-show`, null);
  }
}
