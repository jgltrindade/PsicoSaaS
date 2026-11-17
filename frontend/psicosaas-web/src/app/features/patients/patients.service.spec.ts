import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { PatientFormValue } from './patients.models';
import { PatientsService } from './patients.service';

describe('PatientsService', () => {
  let service: PatientsService;
  let httpTesting: HttpTestingController;

  const formValue: PatientFormValue = {
    fullName: 'Paciente Teste',
    birthDate: '1990-04-12',
    phone: '(11) 98765-4321',
    email: null,
    cpf: null,
    emergencyContactName: null,
    emergencyContactPhone: null,
    administrativeNotes: null,
    status: 'Active',
    professionalUserIds: ['psi-1'],
  };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(PatientsService);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpTesting.verify());

  it('lista com paginação, busca e situação como parâmetros de consulta', () => {
    service.list({ search: '  souza ', status: 'Active', page: 2, pageSize: 20 }).subscribe();

    const call = httpTesting.expectOne((req) => req.url === '/api/patients');
    expect(call.request.params.get('page')).toBe('2');
    expect(call.request.params.get('pageSize')).toBe('20');
    expect(call.request.params.get('search')).toBe('souza');
    expect(call.request.params.get('status')).toBe('Active');
    call.flush({ items: [], page: 2, pageSize: 20, totalCount: 0 });
  });

  it('omite filtros vazios', () => {
    service.list({ search: '  ', status: null, page: 1, pageSize: 10 }).subscribe();

    const call = httpTesting.expectOne((req) => req.url === '/api/patients');
    expect(call.request.params.has('search')).toBe(false);
    expect(call.request.params.has('status')).toBe(false);
    call.flush({ items: [], page: 1, pageSize: 10, totalCount: 0 });
  });

  it('cadastro envia vínculos e não envia situação; edição envia situação e não envia vínculos', () => {
    service.create(formValue).subscribe();
    const create = httpTesting.expectOne({ method: 'POST', url: '/api/patients' });
    expect(create.request.body.professionalUserIds).toEqual(['psi-1']);
    expect('status' in create.request.body).toBe(false);
    create.flush({});

    service.update('p-1', formValue).subscribe();
    const update = httpTesting.expectOne({ method: 'PUT', url: '/api/patients/p-1' });
    expect(update.request.body.status).toBe('Active');
    expect('professionalUserIds' in update.request.body).toBe(false);
    update.flush({});
  });

  it('vincula e desvincula psicólogos', () => {
    service.assign('p-1', 'psi-1').subscribe();
    const assign = httpTesting.expectOne({ method: 'POST', url: '/api/patients/p-1/assignments' });
    expect(assign.request.body).toEqual({ professionalUserId: 'psi-1' });
    assign.flush({});

    service.unassign('p-1', 'psi-1').subscribe();
    httpTesting.expectOne({ method: 'DELETE', url: '/api/patients/p-1/assignments/psi-1' }).flush({});
  });
});
