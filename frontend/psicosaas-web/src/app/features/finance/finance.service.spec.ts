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
