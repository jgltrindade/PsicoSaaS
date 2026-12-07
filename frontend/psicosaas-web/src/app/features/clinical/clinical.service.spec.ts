import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';

import { ClinicalService } from './clinical.service';

describe('ClinicalService', () => {
  let service: ClinicalService;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(ClinicalService);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpTesting.verify());

  it('retorna null quando a consulta ainda não tem registro (204)', async () => {
    const result = firstValueFrom(service.getForAppointment('a-1'));
    httpTesting.expectOne('/api/appointments/a-1/clinical-record').flush(null, { status: 204, statusText: 'No Content' });
    await expect(result).resolves.toBeNull();
  });

  it('envia o áudio como multipart com confirmação de consentimento e duração', () => {
    service.uploadAudio('a-1', new Blob(['x'], { type: 'audio/webm' }), 'gravacao.webm', 42).subscribe();

    const call = httpTesting.expectOne({ method: 'POST', url: '/api/appointments/a-1/audio' });
    const body = call.request.body as FormData;
    expect(body.get('consentConfirmed')).toBe('true');
    expect(body.get('durationSeconds')).toBe('42');
    expect((body.get('file') as File).name).toBe('gravacao.webm');
    call.flush({});
  });

  it('baixa o áudio autenticado como Blob', () => {
    service.downloadAudio('au-1').subscribe();
    const call = httpTesting.expectOne('/api/audio/au-1');
    expect(call.request.responseType).toBe('blob');
    call.flush(new Blob(['audio']));
  });

  it('usa os endpoints de rascunho, finalização e adendo', () => {
    service.create('p-1', 'a-1', 'texto', 'retomar').subscribe();
    expect(httpTesting.expectOne({ method: 'POST', url: '/api/patients/p-1/clinical-records' }).request.body).toEqual({
      appointmentId: 'a-1',
      content: 'texto',
      nextSessionNotes: 'retomar',
    });
    service.updateDraft('r-1', 'novo').subscribe();
    const put = httpTesting.expectOne({ method: 'PUT', url: '/api/clinical-records/r-1' });
    expect(put.request.body).toEqual({ content: 'novo', nextSessionNotes: '' });
    put.flush({});
    service.sessionContext('a-1').subscribe();
    httpTesting.expectOne({ method: 'GET', url: '/api/appointments/a-1/clinical-context' }).flush({});
    service.finalize('r-1').subscribe();
    httpTesting.expectOne({ method: 'POST', url: '/api/clinical-records/r-1/finalize' }).flush({});
    service.addAddendum('r-1', 'adendo', 'motivo').subscribe();
    expect(httpTesting.expectOne({ method: 'POST', url: '/api/clinical-records/r-1/addenda' }).request.body).toEqual({
      content: 'adendo',
      reason: 'motivo',
    });
  });
});
