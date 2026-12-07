import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { vi } from 'vitest';

import { PT_BR_TEST_PROVIDERS } from '../../shared/testing/pt-br-locale';
import { Appointment } from '../agenda/agenda.models';
import { AppointmentsService } from '../agenda/appointments.service';
import { ClinicalRecord, ClinicalSessionContext } from './clinical.models';
import { ClinicalService } from './clinical.service';
import { EncounterPage, initialEncounterStep } from './encounter.page';

const MINUTE = 60_000;

function appointment(overrides: Partial<Appointment> = {}): Appointment {
  const start = new Date(Date.now() - 10 * MINUTE);
  return {
    id: 'a-1',
    patientId: 'p-1',
    patientName: 'Mariana Alves',
    professionalUserId: 'u-ana',
    professionalName: 'Ana Ribeiro',
    startsAtUtc: start.toISOString(),
    endsAtUtc: new Date(start.getTime() + 50 * MINUTE).toISOString(),
    durationMinutes: 50,
    modality: 'InPerson',
    status: 'Confirmed',
    price: 180,
    administrativeNotes: null,
    cancellationReason: null,
    unitId: null,
    unitName: null,
    permissions: { canEdit: true, canChangeStatus: true, canAccessClinical: true },
    ...overrides,
  };
}

function record(overrides: Partial<ClinicalRecord> = {}): ClinicalRecord {
  return {
    id: 'r-1',
    patientId: 'p-1',
    patientName: 'Mariana Alves',
    appointmentId: 'a-1',
    authorUserId: 'u-ana',
    authorName: 'Ana Ribeiro',
    status: 'Draft',
    content: 'Anotações da sessão',
    nextSessionNotes: null,
    createdAtUtc: '2030-01-07T12:00:00Z',
    updatedAtUtc: '2030-01-07T12:00:00Z',
    finalizedAtUtc: null,
    addenda: [],
    permissions: { canEdit: true, canFinalize: true, canAddAddendum: false },
    ...overrides,
  };
}

const context: ClinicalSessionContext = {
  sessionNumber: 12,
  previous: {
    recordId: 'r-0',
    appointmentId: 'a-0',
    sessionAtUtc: '2026-11-30T12:00:00Z',
    authorName: 'Ana Ribeiro',
    nextSessionNotes: 'Retomar o diário de humor.',
  },
  nextAppointmentAtUtc: null,
};

describe('initialEncounterStep', () => {
  const now = new Date();
  it('abre em Preparar antes do horário, Sessão durante e Registro depois', () => {
    const later = appointment({ startsAtUtc: new Date(now.getTime() + 30 * MINUTE).toISOString(), endsAtUtc: new Date(now.getTime() + 80 * MINUTE).toISOString() });
    const past = appointment({ startsAtUtc: new Date(now.getTime() - 90 * MINUTE).toISOString(), endsAtUtc: new Date(now.getTime() - 40 * MINUTE).toISOString() });
    expect(initialEncounterStep(later, null, now)).toBe('prepare');
    expect(initialEncounterStep(later, record(), now)).toBe('session');
    expect(initialEncounterStep(appointment(), null, now)).toBe('session');
    expect(initialEncounterStep(past, record(), now)).toBe('record');
  });

  it('registro finalizado abre em Concluir; consulta encerrada abre no Registro', () => {
    expect(initialEncounterStep(appointment(), record({ status: 'Finalized' }), now)).toBe('conclude');
    expect(initialEncounterStep(appointment({ status: 'Completed' }), null, now)).toBe('record');
    expect(initialEncounterStep(appointment({ status: 'NoShow' }), null, now)).toBe('record');
  });
});

describe('EncounterPage', () => {
  async function render(a: Appointment, r: ClinicalRecord | null, ctx: ClinicalSessionContext = context) {
    const appointments = { get: vi.fn(() => of(a)), complete: vi.fn(() => of({ ...a, status: 'Completed' as const })) };
    const clinical = {
      getForAppointment: vi.fn(() => of(r)),
      sessionContext: vi.fn(() => of(ctx)),
      listAudio: vi.fn(() => of([])),
      create: vi.fn(),
      updateDraft: vi.fn(),
      finalize: vi.fn(),
      addAddendum: vi.fn(),
    };
    const dialogOpen = vi.fn(() => ({ afterClosed: () => of({ ...a, id: 'a-2', startsAtUtc: '2030-01-14T21:00:00Z' }) }));
    await TestBed.configureTestingModule({
      imports: [EncounterPage],
      providers: [
        provideRouter([]),
        ...PT_BR_TEST_PROVIDERS,
        { provide: AppointmentsService, useValue: appointments },
        { provide: ClinicalService, useValue: clinical },
        { provide: MatDialog, useValue: { open: dialogOpen } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(EncounterPage);
    fixture.componentRef.setInput('appointmentId', a.id);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const click = (selector: string) => {
      element.querySelector<HTMLButtonElement>(selector)!.click();
      fixture.detectChanges();
    };
    const stepButton = (label: string) =>
      [...element.querySelectorAll<HTMLButtonElement>('.enc-step')].find((b) => b.textContent?.includes(label))!;
    return { fixture, element, appointments, clinical, dialogOpen, click, stepButton };
  }

  it('durante o horário abre na Sessão com anotações, relógio e "Para lembrar" da sessão anterior', async () => {
    const { element, clinical } = await render(appointment(), null);

    expect(clinical.sessionContext).toHaveBeenCalledWith('a-1');
    expect(element.querySelector('h1')?.textContent).toContain('Mariana Alves');
    expect(element.querySelector('[data-testid="encounter-summary"]')?.textContent).toContain('12ª sessão');
    expect(element.querySelector('[aria-current="step"]')?.textContent).toContain('Sessão');
    expect(element.querySelector('[data-testid="session-clock"]')?.textContent).toMatch(/10 min\s*de 50 min/);
    expect(element.querySelector('[data-testid="encounter-layout"]')?.classList).toContain('encounter--session');
    expect(element.querySelector('app-clinical-record-editor h2')?.textContent).toContain('Anotações da sessão');
    expect(element.querySelector('[data-testid="record-next-session"]')).toBeNull();
    expect(element.querySelector('[data-testid="remember-notes"]')?.textContent).toContain('Retomar o diário de humor.');
    expect(element.querySelector('a[href="/atendimentos/a-0"]')?.textContent).toContain('Ler registro completo');
  });

  it('as etapas trocam a área em destaque sem recriar o editor', async () => {
    const { element, stepButton, fixture, click } = await render(appointment(), record());
    const editor = element.querySelector('app-clinical-record-editor');

    stepButton('Registro').click();
    fixture.detectChanges();
    expect(element.querySelector('[data-testid="encounter-layout"]')?.classList).toContain('encounter--record');
    expect(element.querySelector('app-clinical-record-editor h2')?.textContent).toContain('Registro do atendimento');
    expect(element.querySelector('[data-testid="record-next-session"]')).not.toBeNull();
    expect(element.querySelector('app-clinical-record-editor')).toBe(editor);

    stepButton('Preparar').click();
    fixture.detectChanges();
    expect(element.textContent).toContain('12ª com você');
    click('[data-testid="start-session"]');
    expect(element.querySelector('[aria-current="step"]')?.textContent).toContain('Sessão');
  });

  it('Concluir lista registro, consulta e retorno; conclui a consulta e agenda o retorno uma semana depois', async () => {
    const a = appointment();
    const { element, appointments, dialogOpen, click } = await render(a, record({ status: 'Finalized', permissions: { canEdit: false, canFinalize: false, canAddAddendum: true } }));

    expect(element.querySelector('[aria-current="step"]')?.textContent).toContain('Concluir');
    const panel = element.querySelector('[data-testid="conclude-panel"]')!;
    expect(panel.textContent).toContain('Finalizado');
    expect(panel.textContent).toContain('Nenhuma consulta futura com este paciente');

    click('[data-testid="complete-appointment"]');
    expect(appointments.complete).toHaveBeenCalledWith('a-1');
    expect(element.querySelector('[data-testid="complete-appointment"]')).toBeNull();

    click('[data-testid="schedule-return"]');
    expect(dialogOpen).toHaveBeenCalledWith(expect.anything(), {
      data: expect.objectContaining({
        patient: { id: 'p-1', fullName: 'Mariana Alves', professionals: [{ userId: 'u-ana', fullName: 'Ana Ribeiro' }] },
        time: expect.any(String),
      }),
    });
    expect(element.querySelector('[data-testid="return-status"]')?.textContent).toContain('Marcado para');
  });

  it('consulta cancelada não mostra etapas nem permite gravar', async () => {
    const { element } = await render(appointment({ status: 'Cancelled' }), null, { ...context, previous: null });

    expect(element.querySelector('[data-testid="encounter-steps"]')).toBeNull();
    expect(element.textContent).toContain('Consulta cancelada');
    expect(element.querySelector('[data-testid="record-content"]')).toBeNull();
    expect(element.querySelector('[data-testid="remember-empty"]')).not.toBeNull();
  });

  it('quem não é o psicólogo da consulta não vê o atendimento clínico', async () => {
    const { element, clinical } = await render(
      appointment({ permissions: { canEdit: true, canChangeStatus: true, canAccessClinical: false } }),
      null,
    );

    expect(clinical.getForAppointment).not.toHaveBeenCalled();
    expect(clinical.sessionContext).not.toHaveBeenCalled();
    expect(element.textContent).toContain('acessível apenas ao psicólogo responsável');
  });
});
