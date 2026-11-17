import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { zonedToUtc } from '../../core/time/sao-paulo-time';
import { AppointmentsService } from './appointments.service';

describe('AppointmentsService', () => {
  let service: AppointmentsService;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(AppointmentsService);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpTesting.verify());

  it('envia o período em UTC (ISO com Z) e o filtro de profissional', () => {
    service
      .list({ from: zonedToUtc('2030-01-07', '00:00'), to: zonedToUtc('2030-01-14', '00:00'), professionalUserId: 'psi-1' })
      .subscribe();

    const call = httpTesting.expectOne((req) => req.url === '/api/appointments');
    expect(call.request.params.get('from')).toBe('2030-01-07T03:00:00.000Z');
    expect(call.request.params.get('to')).toBe('2030-01-14T03:00:00.000Z');
    expect(call.request.params.get('professionalUserId')).toBe('psi-1');
    call.flush([]);
  });

  it('usa os endpoints de mudança de situação', () => {
    service.cancel('a-1', 'Paciente pediu remarcação').subscribe();
    const cancel = httpTesting.expectOne({ method: 'POST', url: '/api/appointments/a-1/cancel' });
    expect(cancel.request.body).toEqual({ reason: 'Paciente pediu remarcação' });
    cancel.flush({});

    service.confirm('a-1').subscribe();
    httpTesting.expectOne({ method: 'POST', url: '/api/appointments/a-1/confirm' }).flush({});
    service.complete('a-1').subscribe();
    httpTesting.expectOne({ method: 'POST', url: '/api/appointments/a-1/complete' }).flush({});
    service.markNoShow('a-1').subscribe();
    httpTesting.expectOne({ method: 'POST', url: '/api/appointments/a-1/no-show' }).flush({});
  });
});
