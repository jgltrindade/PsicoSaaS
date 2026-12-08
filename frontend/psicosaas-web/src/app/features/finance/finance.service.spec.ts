import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { FinanceService } from './finance.service';

describe('FinanceService', () => {
  let service: FinanceService;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(FinanceService);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpTesting.verify());

  it('lista cobranças apenas com os filtros informados', () => {
    service.listCharges({ status: 'Overdue', patientId: null, page: 2, pageSize: 10 }).subscribe();

    const call = httpTesting.expectOne((req) => req.url === '/api/charges');
    expect(call.request.params.get('status')).toBe('Overdue');
    expect(call.request.params.get('page')).toBe('2');
    expect(call.request.params.has('patientId')).toBe(false);
    call.flush({ items: [], page: 2, pageSize: 10, totalCount: 0 });
  });

  it('envia os filtros do painel: em aberto, profissional, busca e ordenação', () => {
    service.listCharges({ open: true, professionalUserId: 'u-1', search: 'Tia', sort: 'DueDateAsc', status: null, page: 1, pageSize: 20 }).subscribe();

    const params = httpTesting.expectOne((req) => req.url === '/api/charges').request.params;
    expect(params.get('open')).toBe('true');
    expect(params.get('professionalUserId')).toBe('u-1');
    expect(params.get('search')).toBe('Tia');
    expect(params.get('sort')).toBe('DueDateAsc');
    expect(params.has('status')).toBe(false);
  });

  it('busca o histórico mensal e os pagamentos do período', () => {
    service.monthlyTotals('2030-03-01', 6).subscribe();
    const monthly = httpTesting.expectOne((req) => req.url === '/api/finance/monthly').request.params;
    expect(monthly.get('until')).toBe('2030-03-01');
    expect(monthly.get('months')).toBe('6');

    service.listPayments({ from: '2030-03-01', to: '2030-03-31', search: '', page: 1, pageSize: 30 }).subscribe();
    const payments = httpTesting.expectOne((req) => req.url === '/api/finance/payments').request.params;
    expect(payments.get('from')).toBe('2030-03-01');
    expect(payments.get('pageSize')).toBe('30');
    expect(payments.has('search')).toBe(false);
  });

  it('registra pagamento, cancela e estorna nos endpoints da cobrança', () => {
    service.registerPayment('c-1', { amount: 100, method: 'Pix', paidOn: '2030-03-04', notes: null }).subscribe();
    expect(httpTesting.expectOne({ method: 'POST', url: '/api/charges/c-1/payments' }).request.body).toEqual({
      amount: 100,
      method: 'Pix',
      paidOn: '2030-03-04',
      notes: null,
    });

    service.cancelCharge('c-1', 'Valor incorreto').subscribe();
    expect(httpTesting.expectOne({ method: 'POST', url: '/api/charges/c-1/cancel' }).request.body).toEqual({ reason: 'Valor incorreto' });

    service.refundCharge('c-1', 'Estorno').subscribe();
    httpTesting.expectOne({ method: 'POST', url: '/api/charges/c-1/refund' }).flush({});
  });

  it('consulta resumo e consultas faturáveis por período', () => {
    service.summary('2030-03-01', '2030-03-31').subscribe();
    const summary = httpTesting.expectOne((req) => req.url === '/api/finance/summary');
    expect(summary.request.params.get('from')).toBe('2030-03-01');
    expect(summary.request.params.get('to')).toBe('2030-03-31');
    summary.flush({});

    service.billableAppointments('2030-01-01', '2030-03-31').subscribe();
    httpTesting.expectOne((req) => req.url === '/api/finance/billable-appointments').flush([]);
  });
});
