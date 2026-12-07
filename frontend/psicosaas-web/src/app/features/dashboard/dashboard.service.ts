import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { Appointment } from '../agenda/agenda.models';
import { ClinicalRecordStatus } from '../clinical/clinical.models';
import { FinanceSummary } from '../finance/finance.models';

export type DashboardAttentionReason = 'draft' | 'no-show' | 'inactive';

/** Paciente que pede uma ação; rascunhos só aparecem para o psicólogo autor. */
export interface DashboardAttentionItem {
  patientId: string;
  patientName: string;
  reason: DashboardAttentionReason;
  referenceUtc: string | null;
  appointmentId: string | null;
}

/** Resumo da página inicial; blocos que o papel não pode ver chegam como null. */
export interface DashboardSummary {
  /** Data de hoje (yyyy-MM-dd) no fuso de São Paulo. */
  today: string;
  todayAppointments: Appointment[];
  upcomingAppointments: number;
  activePatients: number | null;
  pendingClinicalDrafts: number | null;
  finance: FinanceSummary | null;
  /** Pacientes ativos sem consulta futura agendada ou confirmada. */
  patientsWithoutReturn: number | null;
  attention: DashboardAttentionItem[] | null;
}

export interface DashboardDayCount {
  date: string;
  activeAppointments: number;
}

/** recordStatus só vem para quem tem acesso clínico à consulta (nunca há conteúdo clínico). */
export interface DashboardAppointment {
  appointment: Appointment;
  recordStatus: ClinicalRecordStatus | null;
  isFirstSession: boolean;
  patientHasUpcoming: boolean;
}

export interface DashboardNextAppointment {
  appointmentId: string;
  patientBirthDate: string | null;
  patientPhone: string;
  patientSinceUtc: string;
  sessionNumber: number;
  clinical: {
    lastRecordAtUtc: string | null;
    lastRecordStatus: ClinicalRecordStatus | null;
    recordCount: number;
    audioCount: number;
  } | null;
}

/** Um dia da agenda na página inicial: faixa de 7 dias, consultas do dia e o próximo atendimento. */
export interface DashboardDay {
  date: string;
  weekStart: string;
  week: DashboardDayCount[];
  appointments: DashboardAppointment[];
  next: DashboardNextAppointment | null;
}

@Injectable({ providedIn: 'root' })
export class DashboardService {
  private readonly http = inject(HttpClient);

  summary(): Observable<DashboardSummary> {
    return this.http.get<DashboardSummary>('/api/dashboard/summary');
  }

  /** Datas em yyyy-MM-dd (fuso de São Paulo); sem elas, hoje e a semana a partir de hoje. */
  day(date?: string, weekStart?: string): Observable<DashboardDay> {
    let params = new HttpParams();
    if (date) {
      params = params.set('date', date);
    }
    if (weekStart) {
      params = params.set('weekStart', weekStart);
    }
    return this.http.get<DashboardDay>('/api/dashboard/day', { params });
  }
}
