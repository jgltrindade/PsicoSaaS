import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';

import { AUTOSAVE_DELAY_MS, ClinicalRecordEditorComponent } from './clinical-record-editor.component';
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
    nextSessionNotes: null,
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
      providers: [
        { provide: ClinicalService, useValue: service },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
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

  function type(value: string, testId = 'record-content'): void {
    const textarea = element.querySelector<HTMLTextAreaElement>(`[data-testid="${testId}"]`)!;
    textarea.value = value;
    textarea.dispatchEvent(new Event('input'));
  }

  afterEach(() => vi.useRealTimers());

  it('cria o rascunho na consulta quando ainda não há registro', async () => {
    service.create.mockReturnValue(of(record({})));
    fixture.componentRef.setInput('canCreate', true);
    await render();

    type('Primeira evolução');
    element.querySelector<HTMLButtonElement>('[data-testid="save-draft"]')!.click();

    expect(service.create).toHaveBeenCalledWith('p-1', 'a-1', 'Primeira evolução', '');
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
    expect(element.textContent).toContain('não poderão ser alterados');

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

  it('salva o rascunho sozinho alguns segundos depois da última alteração, com "Para a próxima sessão"', async () => {
    vi.useFakeTimers();
    service.updateDraft.mockReturnValue(of(record({ content: 'Texto revisado', nextSessionNotes: 'Retomar o diário', updatedAtUtc: '2030-01-07T12:30:00Z' })));
    fixture.componentRef.setInput('record', record({}));
    fixture.detectChanges();

    type('Texto revisado');
    type('Retomar o diário', 'record-next-session');
    fixture.detectChanges();
    expect(element.querySelector('[data-testid="save-state"]')?.textContent).toContain('Alterações não salvas');

    vi.advanceTimersByTime(AUTOSAVE_DELAY_MS - 100);
    expect(service.updateDraft).not.toHaveBeenCalled();
    vi.advanceTimersByTime(200);
    fixture.detectChanges();

    expect(service.updateDraft).toHaveBeenCalledTimes(1);
    expect(service.updateDraft).toHaveBeenCalledWith('r-1', 'Texto revisado', 'Retomar o diário');
    expect(element.querySelector('[data-testid="save-state"]')?.textContent).toContain('Salvo às 09:30');
    // O registro devolvido pelo salvamento não apaga o que está na tela.
    expect(element.querySelector<HTMLTextAreaElement>('[data-testid="record-content"]')!.value).toBe('Texto revisado');
  });

  it('não cria registro vazio sozinho', async () => {
    vi.useFakeTimers();
    fixture.componentRef.setInput('canCreate', true);
    fixture.detectChanges();

    type('   ');
    vi.advanceTimersByTime(AUTOSAVE_DELAY_MS * 2);
    expect(service.create).not.toHaveBeenCalled();
  });

  it('nas anotações da sessão mostra só o texto, sem finalizar nem "Para a próxima sessão"', async () => {
    fixture.componentRef.setInput('record', record({}));
    fixture.componentRef.setInput('mode', 'notes');
    await render();

    expect(element.querySelector('h2')?.textContent).toContain('Anotações da sessão');
    expect(element.querySelector('[data-testid="record-content"]')).not.toBeNull();
    expect(element.querySelector('[data-testid="record-next-session"]')).toBeNull();
    expect(element.querySelector('[data-testid="finalize"]')).toBeNull();
  });

  it('finalizar grava antes o que ainda não foi salvo', async () => {
    service.updateDraft.mockReturnValue(of(record({ content: 'Versão final' })));
    service.finalize.mockReturnValue(of(record({ status: 'Finalized' })));
    fixture.componentRef.setInput('record', record({}));
    await render();

    type('Versão final');
    element.querySelector<HTMLButtonElement>('[data-testid="finalize"]')!.click();
    fixture.detectChanges();
    element.querySelector<HTMLButtonElement>('[data-testid="confirm-finalize"]')!.click();

    expect(service.updateDraft).toHaveBeenCalledWith('r-1', 'Versão final', '');
    expect(service.finalize).toHaveBeenCalledWith('r-1');
    expect(service.updateDraft.mock.invocationCallOrder[0]).toBeLessThan(service.finalize.mock.invocationCallOrder[0]);
  });

  it('mostra "Para a próxima sessão" no registro finalizado', async () => {
    fixture.componentRef.setInput(
      'record',
      record({ status: 'Finalized', nextSessionNotes: 'Retomar o diário de humor', permissions: { canEdit: false, canFinalize: false, canAddAddendum: true } }),
    );
    await render();

    expect(element.querySelector('[data-testid="record-next-session-readonly"]')?.textContent).toContain('Retomar o diário de humor');
  });
});
