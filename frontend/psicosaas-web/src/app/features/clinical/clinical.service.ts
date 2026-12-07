import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';

import { AudioRecording, ClinicalRecord, ClinicalRecordSummary, ClinicalSessionContext } from './clinical.models';

/**
 * Prontuário e áudio. O conteúdo clínico só existe em memória enquanto exibido: não é
 * persistido no navegador nem registrado no console.
 */
@Injectable({ providedIn: 'root' })
export class ClinicalService {
  private readonly http = inject(HttpClient);

  listForPatient(patientId: string): Observable<ClinicalRecordSummary[]> {
    return this.http.get<ClinicalRecordSummary[]>(`/api/patients/${patientId}/clinical-records`);
  }

  /** Registro completo (leitura auditada pela API). */
  get(id: string): Observable<ClinicalRecord> {
    return this.http.get<ClinicalRecord>(`/api/clinical-records/${id}`);
  }

  /** Registro da consulta ou null (204) quando ainda não existe. */
  getForAppointment(appointmentId: string): Observable<ClinicalRecord | null> {
    return this.http
      .get<ClinicalRecord>(`/api/appointments/${appointmentId}/clinical-record`, { observe: 'response' })
      .pipe(map((response) => (response.status === 204 ? null : response.body)));
  }

  create(patientId: string, appointmentId: string, content: string, nextSessionNotes = ''): Observable<ClinicalRecord> {
    return this.http.post<ClinicalRecord>(`/api/patients/${patientId}/clinical-records`, { appointmentId, content, nextSessionNotes });
  }

  updateDraft(id: string, content: string, nextSessionNotes = ''): Observable<ClinicalRecord> {
    return this.http.put<ClinicalRecord>(`/api/clinical-records/${id}`, { content, nextSessionNotes });
  }

  /** Número da sessão, "Para lembrar" da sessão anterior (leitura auditada) e a próxima consulta. */
  sessionContext(appointmentId: string): Observable<ClinicalSessionContext> {
    return this.http.get<ClinicalSessionContext>(`/api/appointments/${appointmentId}/clinical-context`);
  }

  finalize(id: string): Observable<ClinicalRecord> {
    return this.http.post<ClinicalRecord>(`/api/clinical-records/${id}/finalize`, null);
  }

  addAddendum(id: string, content: string, reason: string): Observable<ClinicalRecord> {
    return this.http.post<ClinicalRecord>(`/api/clinical-records/${id}/addenda`, { content, reason });
  }

  listAudio(appointmentId: string): Observable<AudioRecording[]> {
    return this.http.get<AudioRecording[]>(`/api/appointments/${appointmentId}/audio`);
  }

  uploadAudio(appointmentId: string, file: Blob, fileName: string, durationSeconds: number | null): Observable<AudioRecording> {
    const form = new FormData();
    form.append('file', file, fileName);
    form.append('consentConfirmed', 'true');
    if (durationSeconds) {
      form.append('durationSeconds', String(durationSeconds));
    }
    return this.http.post<AudioRecording>(`/api/appointments/${appointmentId}/audio`, form);
  }

  /** Áudio descriptografado pela API, entregue como Blob (o elemento audio não envia o Bearer token). */
  downloadAudio(id: string): Observable<Blob> {
    return this.http.get(`/api/audio/${id}`, { responseType: 'blob' });
  }

  deleteAudio(id: string): Observable<void> {
    return this.http.delete<void>(`/api/audio/${id}`);
  }
}
