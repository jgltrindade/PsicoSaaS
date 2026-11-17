import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { Appointment } from '../agenda/agenda.models';
import { FinanceSummary } from '../finance/finance.models';

/** Resumo da página inicial; blocos que o papel não pode ver chegam como null. */
export interface DashboardSummary {
  /** Data de hoje (yyyy-MM-dd) no fuso de São Paulo. */
  today: string;
  todayAppointments: Appointment[];
  upcomingAppointments: number;
  activePatients: number | null;
  pendingClinicalDrafts: number | null;
  finance: FinanceSummary | null;
}

@Injectable({ providedIn: 'root' })
export class DashboardService {
  private readonly http = inject(HttpClient);

  summary(): Observable<DashboardSummary> {
    return this.http.get<DashboardSummary>('/api/dashboard/summary');
  }
}
