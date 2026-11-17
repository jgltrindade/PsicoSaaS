import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';

import { ClinicalRecordEditorComponent } from './clinical-record-editor.component';
import { ClinicalRecord } from './clinical.models';
import { ClinicalService } from './clinical.service';

function record(overrides: Partial<ClinicalRecord>): ClinicalRecord {
  return {
    id: 'r-1',
    patientId: 'p-1',
    patientName: 'Paciente Teste',
    appointmentId: 'a-1',
    authorUserId: 'u-1',
    authorName: 'Ana Ribeiro',
    status: 'Draft',
    content: 'Texto do rascunho',
    createdAtUtc: '2030-01-07T12:00:00Z',
    updatedAtUtc: '2030-01-07T12:00:00Z',
    finalizedAtUtc: null,
    addenda: [],
    permissions: { canEdit: true, canFinalize: true, canAddAddendum: false },
    ...overrides,
  };
}

describe('ClinicalRecordEditorComponent', () => {
  const service = { create: vi.fn(), updateDraft: vi.fn(), finalize: vi.fn(), addAddendum: vi.fn() };
  let fixture: ComponentFixture<ClinicalRecordEditorComponent>;
  let element: HTMLElement;

  beforeEach(async () => {
    Object.values(service).forEach((fn) => fn.mockReset());
    await TestBed.configureTestingModule({
      imports: [ClinicalRecordEditorComponent],
      providers: [{ provide: ClinicalService, useValue: service }],
    }).compileComponents();
    fixture = TestBed.createComponent(ClinicalRecordEditorComponent);
    fixture.componentRef.setInput('patientId', 'p-1');
    fixture.componentRef.setInput('appointmentId', 'a-1');
    element = fixture.nativeElement as HTMLElement;
  });

  async function render(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  function type(value: string): void {
    const textarea = element.querySelector<HTMLTextAreaElement>('[data-testid="record-content"]')!;
    textarea.value = value;
    textarea.dispatchEvent(new Event('input'));
  }

  it('cria o rascunho na consulta quando ainda não há registro', async () => {
    service.create.mockReturnValue(of(record({})));
    fixture.componentRef.setInput('canCreate', true);
    await render();

    type('Primeira evolução');
    element.querySelector<HTMLButtonElement>('[data-testid="save-draft"]')!.click();

    expect(service.create).toHaveBeenCalledWith('p-1', 'a-1', 'Primeira evolução');
  });

  it('não permite salvar registro vazio', async () => {
    fixture.componentRef.setInput('canCreate', true);
    await render();

    element.querySelector<HTMLButtonElement>('[data-testid="save-draft"]')!.click();
    fixture.detectChanges();

    expect(service.create).not.toHaveBeenCalled();
    expect(element.textContent).toContain('Escreva o registro do atendimento.');
  });

  it('exige confirmação explícita para finalizar', async () => {
    service.finalize.mockReturnValue(of(record({ status: 'Finalized' })));
    fixture.componentRef.setInput('record', record({}));
    await render();

    element.querySelector<HTMLButtonElement>('[data-testid="finalize"]')!.click();
    fixture.detectChanges();
    expect(service.finalize).not.toHaveBeenCalled();
    expect(element.textContent).toContain('não poderá ser alterado');

    element.querySelector<HTMLButtonElement>('[data-testid="confirm-finalize"]')!.click();
    expect(service.finalize).toHaveBeenCalledWith('r-1');
  });

  it('exibe registro finalizado somente leitura com adendos e justificativas', async () => {
    fixture.componentRef.setInput(
      'record',
      record({
        status: 'Finalized',
        finalizedAtUtc: '2030-01-07T13:00:00Z',
        permissions: { canEdit: false, canFinalize: false, canAddAddendum: true },
        addenda: [{ id: 'ad-1', authorName: 'Ana Ribeiro', content: 'Complemento', reason: 'Informação omitida', createdAtUtc: '2030-01-08T12:00:00Z' }],
      }),
    );
    await render();

    expect(element.querySelector('[data-testid="record-content"]')).toBeNull();
    expect(element.querySelector('[data-testid="record-readonly"]')?.textContent).toContain('Texto do rascunho');
    expect(element.textContent).toContain('Informação omitida');
    expect(element.textContent).toContain('Novo adendo');
    expect(element.querySelector('[data-testid="record-status"]')?.textContent).toContain('Finalizado');
  });
});
