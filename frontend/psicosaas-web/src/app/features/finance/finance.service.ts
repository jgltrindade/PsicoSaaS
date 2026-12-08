import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { Appointment } from '../agenda/agenda.models';
import { PagedResult } from '../patients/patients.models';
import { Charge, ChargeListQuery, FinanceSummary, MonthlyTotals, PaymentListItem, PaymentListQuery, PaymentMethod } from './finance.models';
import { WhatsAppMessage } from './whatsapp.models';

export interface CreateChargeRequest {
  appointmentId: string;
  amount: number | null;
  dueDate: string | null;
  description: string | null;
}

export interface RegisterPaymentRequest {
  amount: number;
  method: PaymentMethod;
  paidOn: string;
  notes: string | null;
}

@Injectable({ providedIn: 'root' })
export class FinanceService {
  private readonly http = inject(HttpClient);

  listCharges(query: ChargeListQuery): Observable<PagedResult<Charge>> {
    const params = pagedParams(query, ['status', 'patientId', 'dueFrom', 'dueTo', 'open', 'professionalUserId', 'search', 'sort']);
    return this.http.get<PagedResult<Charge>>('/api/charges', { params });
  }

  getCharge(id: string): Observable<Charge> {
    return this.http.get<Charge>(`/api/charges/${id}`);
  }

  createCharge(request: CreateChargeRequest): Observable<Charge> {
    return this.http.post<Charge>('/api/charges', request);
  }

  registerPayment(chargeId: string, request: RegisterPaymentRequest): Observable<Charge> {
    return this.http.post<Charge>(`/api/charges/${chargeId}/payments`, request);
  }

  cancelCharge(chargeId: string, reason: string): Observable<Charge> {
    return this.http.post<Charge>(`/api/charges/${chargeId}/cancel`, { reason });
  }

  refundCharge(chargeId: string, reason: string): Observable<Charge> {
    return this.http.post<Charge>(`/api/charges/${chargeId}/refund`, { reason });
  }

  summary(from: string, to: string): Observable<FinanceSummary> {
    return this.http.get<FinanceSummary>('/api/finance/summary', { params: new HttpParams().set('from', from).set('to', to) });
  }

  /** Recebido e faturado dos `months` meses que terminam no mês de `until`. */
  monthlyTotals(until: string, months: number): Observable<MonthlyTotals[]> {
    return this.http.get<MonthlyTotals[]>('/api/finance/monthly', { params: new HttpParams().set('until', until).set('months', months) });
  }

  /** Pagamentos lançados no período (sem cobranças estornadas), do mais recente ao mais antigo. */
  listPayments(query: PaymentListQuery): Observable<PagedResult<PaymentListItem>> {
    const params = pagedParams(query, ['from', 'to', 'professionalUserId', 'search']);
    return this.http.get<PagedResult<PaymentListItem>>('/api/finance/payments', { params });
  }

  sendWhatsAppReminder(chargeId: string): Observable<WhatsAppMessage> {
    return this.http.post<WhatsAppMessage>(`/api/charges/${chargeId}/send-whatsapp`, null);
  }

  whatsAppMessages(query: {
    chargeId?: string;
    page: number;
    pageSize: number;
    /** Histórico completo (inclui descartados); por padrão a API devolve só os ativos. */
    includeDiscarded?: boolean;
  }): Observable<PagedResult<WhatsAppMessage>> {
    let params = new HttpParams().set('page', query.page).set('pageSize', query.pageSize);
    if (query.chargeId) {
      params = params.set('chargeId', query.chargeId);
    }
    if (query.includeDiscarded) {
      params = params.set('includeDiscarded', true);
    }
    return this.http.get<PagedResult<WhatsAppMessage>>('/api/whatsapp/messages', { params });
  }

  /** Descarta um lembrete não enviado pelo sistema; ele sai da cobrança e fica no histórico. */
  discardWhatsAppMessage(messageId: string): Observable<WhatsAppMessage> {
    return this.http.post<WhatsAppMessage>(`/api/whatsapp/messages/${messageId}/discard`, null);
  }

  billableAppointments(from: string, to: string): Observable<Appointment[]> {
    return this.http.get<Appointment[]>('/api/finance/billable-appointments', {
      params: new HttpParams().set('from', from).set('to', to),
    });
  }
}

/** Página e tamanho, mais os filtros preenchidos (vazios e nulos ficam de fora). */
function pagedParams<T extends { page: number; pageSize: number }>(query: T, keys: readonly (keyof T & string)[]): HttpParams {
  let params = new HttpParams().set('page', query.page).set('pageSize', query.pageSize);
  for (const key of keys) {
    const value = query[key];
    if (value !== null && value !== undefined && value !== '' && value !== false) {
      params = params.set(key, String(value));
    }
  }
  return params;
}
