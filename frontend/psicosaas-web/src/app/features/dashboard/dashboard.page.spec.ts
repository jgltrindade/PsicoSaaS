import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { Router, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { vi } from 'vitest';

import { OrganizationRole } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import { addDays } from '../../core/time/sao-paulo-time';
import { PT_BR_TEST_PROVIDERS } from '../../shared/testing/pt-br-locale';
import { Appointment } from '../agenda/agenda.models';
import { DashboardPage } from './dashboard.page';
import { DashboardAppointment, DashboardDay, DashboardService, DashboardSummary } from './dashboard.service';

const EMPTY_AGING = { notDue: { balance: 0, charges: 0 }, late1To7: { balance: 0, charges: 0 }, late8To30: { balance: 0, charges: 0 }, late31Plus: { balance: 0, charges: 0 } };

describe('DashboardPage', () => {
  function appointment(overrides: Partial<Appointment>): Appointment {
    return {
      id: 'a-1',
      patientId: 'p-1',
      patientName: 'Mariana Alves',
      professionalUserId: 'u-ana',
      professionalName: 'Ana Ribeiro',
      startsAtUtc: '2030-01-07T12:00:00Z',
      endsAtUtc: '2030-01-07T12:50:00Z',
      durationMinutes: 50,
      modality: 'InPerson',
      status: 'Scheduled',
      price: 200,
      administrativeNotes: null,
      cancellationReason: null,
      unitId: null,
      unitName: null,
      permissions: { canEdit: true, canChangeStatus: true, canAccessClinical: false },
      ...overrides,
    };
  }

  function item(overrides: Partial<Appointment>, extra: Partial<DashboardAppointment> = {}): DashboardAppointment {
    return { appointment: appointment(overrides), recordStatus: null, isFirstSession: false, patientHasUpcoming: true, ...extra };
  }

  function week(start: string, counts: number[]): DashboardDay['week'] {
    return counts.map((activeAppointments, i) => ({ date: addDays(start, i), activeAppointments }));
  }

  function summary(overrides: Partial<DashboardSummary>): DashboardSummary {
    return {
      today: '2030-01-07',
      todayAppointments: [],
      upcomingAppointments: 0,
      activePatients: null,
      pendingClinicalDrafts: null,
      finance: null,
      patientsWithoutReturn: null,
      attention: null,
      ...overrides,
    };
  }

  const clinical = { canEdit: true, canChangeStatus: true, canAccessClinical: true };

  const psychologistDay: DashboardDay = {
    date: '2030-01-07',
    weekStart: '2030-01-07',
    week: week('2030-01-07', [3, 2, 0, 1, 0, 0, 0]),
    appointments: [
      item({ id: 'a-0', patientId: 'p-0', patientName: 'Pedro Lima', startsAtUtc: '2030-01-07T11:00:00Z', status: 'Completed', permissions: clinical }, { recordStatus: 'Draft' }),
      item({ id: 'a-1', permissions: clinical, unitName: 'Unidade Centro', status: 'Confirmed' }),
      item({ id: 'a-2', patientId: 'p-2', patientName: 'Carla Souza', startsAtUtc: '2030-01-07T17:00:00Z', permissions: clinical }, { isFirstSession: true }),
      item({ id: 'a-3', patientId: 'p-3', patientName: 'Rui Costa', startsAtUtc: '2030-01-07T18:00:00Z', status: 'Cancelled', cancellationReason: 'viagem' }),
    ],
    next: {
      appointmentId: 'a-1',
      patientBirthDate: '1990-03-15',
      patientPhone: '11987654321',
      patientSinceUtc: '2029-03-02T12:00:00Z',
      sessionNumber: 12,
      clinical: { lastRecordAtUtc: '2029-12-31T15:00:00Z', lastRecordStatus: 'Finalized', recordCount: 11, audioCount: 2 },
    },
  };

  async function render(
    roles: OrganizationRole[],
    data: DashboardSummary | (() => DashboardSummary),
    days: DashboardDay | ((date?: string, weekStart?: string) => DashboardDay),
  ) {
    const session = signal({
      user: { fullName: 'Ana Ribeiro' },
      activeOrganization: { id: 'org-1', name: 'Clínica Teste', type: 'Clinic', roles },
    });
    const summaryFn = vi.fn(() => of(typeof data === 'function' ? data() : data));
    const dayFn = vi.fn((date?: string, weekStart?: string) => of(typeof days === 'function' ? days(date, weekStart) : days));
    const dialogOpen = vi.fn(() => ({ afterClosed: () => of(undefined) }));
    await TestBed.configureTestingModule({
      imports: [DashboardPage],
      providers: [
        provideRouter([]),
        ...PT_BR_TEST_PROVIDERS,
        { provide: DashboardService, useValue: { summary: summaryFn, day: dayFn } },
        { provide: MatDialog, useValue: { open: dialogOpen } },
        {
          provide: AuthService,
          useValue: {
            session,
            hasAnyRole: (...r: OrganizationRole[]) => r.some((role) => roles.includes(role)),
          },
        },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(DashboardPage);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, element: fixture.nativeElement as HTMLElement, session, summaryFn, dayFn, dialogOpen };
  }

  it('psicólogo vê o dia com o próximo atendimento em destaque, prontuário resumido e pendências, sem financeiro', async () => {
    const { element } = await render(
      ['Psychologist'],
      summary({
        activePatients: 5,
        pendingClinicalDrafts: 2,
        patientsWithoutReturn: 1,
        attention: [
          { patientId: 'p-0', patientName: 'Pedro Lima', reason: 'draft', referenceUtc: '2030-01-07T11:00:00Z', appointmentId: 'a-0' },
          { patientId: 'p-9', patientName: 'Lia Prado', reason: 'inactive', referenceUtc: '2029-11-20T12:00:00Z', appointmentId: null },
        ],
      }),
      psychologistDay,
    );

    expect(element.querySelector('h1')?.textContent).toContain('Olá, Ana');
    expect(element.querySelector('[data-testid="dashboard-today"]')?.textContent).toContain('Segunda-feira, 7 de janeiro');
    expect(element.querySelector('[data-testid="kpi-drafts"]')?.textContent).toContain('2 registros para finalizar');
    expect(element.querySelector('h2#home-day-title')?.textContent).toContain('hoje, segunda, 7');
    expect(element.querySelector('[data-testid="day-stats"]')?.textContent).toMatch(/3 consultas\s*· 1 concluída\s*· 2 a seguir/);

    const days = element.querySelectorAll('[data-testid="week-days"] button');
    expect(days.length).toBe(7);
    expect(days[0].getAttribute('aria-pressed')).toBe('true');
    expect(days[0].textContent).toContain('Hoje 7');
    expect(days[1].textContent).toMatch(/Ter 8\s*2/);
    expect(days[1].getAttribute('aria-label')).toBe('Ter 8: 2 consultas');
    expect(days[3].getAttribute('aria-label')).toBe('Qui 10: 1 consulta');
    expect(element.querySelector('[data-testid="week-range"]')?.textContent?.trim()).toBe('7 – 13 jan');
    // Hoje já está selecionado: o botão não tem para onde levar.
    expect((element.querySelector('[data-testid="week-today"]') as HTMLButtonElement).disabled).toBe(true);

    const next = element.querySelector('[data-testid="next-appointment"]')!;
    expect(next.textContent).toContain('Mariana Alves');
    expect(next.textContent).toContain('Confirmada');
    expect(next.textContent).toContain('(11) 98765-4321');
    expect(next.textContent).toContain('12ª sessão');
    expect(next.textContent).toContain('Unidade Centro');
    const band = element.querySelector('[data-testid="next-clinical"]')!;
    expect(band.textContent).toContain('Último registro 31/12 · finalizado');
    expect(band.textContent).toContain('11 registros · 2 áudios');
    expect(band.querySelector('a[href="/atendimentos/a-1"]')?.textContent).toContain('Iniciar atendimento');

    const rail = element.querySelector('[data-testid="day-appointments"]')!;
    expect(rail.textContent).toContain('08:00');
    expect(rail.textContent).toContain('registro em rascunho');
    expect(rail.querySelector('a[href="/atendimentos/a-0"]')?.textContent).toContain('Finalizar registro');
    expect(rail.textContent).toContain('1ª consulta');
    expect(rail.textContent).toContain('cancelada: viagem');
    expect(rail.querySelector('a[href="/atendimentos/a-3"]')).toBeNull();
    // Psicólogo vê só a própria agenda: o nome do profissional não se repete nos cards.
    expect(rail.textContent).not.toContain('Ana Ribeiro');

    expect(element.querySelector('[data-testid="kpi-patients"]')?.textContent?.trim()).toBe('5');
    expect(element.querySelector('[data-testid="kpi-without-return"]')?.textContent?.trim()).toBe('1');
    const attention = element.querySelector('[data-testid="dashboard-attention"]')!;
    expect(attention.querySelector('a[href="/atendimentos/a-0"]')?.textContent).toContain('registro em rascunho');
    expect(attention.querySelector('a[href="/pacientes/p-9"]')?.textContent).toContain('sem consulta desde 20/11');
    expect(element.querySelector('[data-testid="dashboard-finance"]')).toBeNull();
  });

  it('papel financeiro vê o dia sem dados clínicos nem pacientes, e o financeiro discreto no fim', async () => {
    const { element } = await render(
      ['Financial'],
      summary({
        finance: {
          from: '2030-01-01',
          to: '2030-01-31',
          receivedInPeriod: 1250.5,
          billedInPeriod: 2000,
          openBalance: 750,
          overdueBalance: 250,
          openCharges: 3,
          overdueCharges: 1,
          receivedByMethod: [], openPatients: 0, aging: EMPTY_AGING,
        },
      }),
      { date: '2030-01-07', weekStart: '2030-01-07', week: week('2030-01-07', [0, 0, 0, 0, 0, 0, 0]), appointments: [], next: null },
    );

    const finance = element.querySelector('[data-testid="dashboard-finance"]')!;
    expect(finance.textContent).toMatch(/R\$\s1\.250,50/);
    expect(finance.textContent).toMatch(/R\$\s250,00/);
    expect(finance.textContent).toContain('3 cobranças');
    expect(element.querySelector('[data-testid="kpi-drafts"]')).toBeNull();
    expect(element.querySelector('[data-testid="dashboard-patients"]')).toBeNull();
    expect(element.querySelector('[data-testid="new-appointment"]')).toBeNull();
    expect(element.querySelector('[data-testid="day-empty"]')?.textContent).toContain('Nenhuma consulta neste dia.');
  });

  it('recepção vê o profissional de cada consulta e o próximo atendimento sem a faixa do prontuário', async () => {
    const { element } = await render(['Receptionist'], summary({ activePatients: 8, patientsWithoutReturn: 0, attention: [] }), {
      ...psychologistDay,
      appointments: [item({ id: 'a-1' }), item({ id: 'a-2', patientName: 'Carla Souza', professionalName: 'Bruno Melo', startsAtUtc: '2030-01-07T17:00:00Z' })],
      next: { ...psychologistDay.next!, clinical: null },
    });

    const next = element.querySelector('[data-testid="next-appointment"]')!;
    expect(next.textContent).toContain('Psicólogo(a)');
    expect(next.textContent).toContain('Ana Ribeiro · 12ª sessão');
    expect(element.querySelector('[data-testid="next-clinical"]')).toBeNull();
    expect(next.querySelector('a[href="/pacientes/p-1"]')).not.toBeNull();
    expect(element.querySelector('[data-testid="day-appointments"]')?.textContent).toContain('Bruno Melo');
    expect(element.querySelector('a[href^="/atendimentos/"]')).toBeNull();
    expect(element.querySelector('[data-testid="dashboard-attention"]')?.textContent).toContain('Nenhum paciente pendente.');
  });

  it('troca de dia e de semana pedem o dia certo à API', async () => {
    const { fixture, element, dayFn } = await render(['Psychologist'], summary({ activePatients: 1 }), (date, weekStart) => {
      const start = weekStart ?? '2030-01-07';
      return { date: date ?? '2030-01-07', weekStart: start, week: week(start, [1, 1, 1, 1, 1, 1, 1]), appointments: [], next: null };
    });
    expect(dayFn).toHaveBeenLastCalledWith(undefined, undefined);

    (element.querySelectorAll('[data-testid="week-days"] button')[2] as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(dayFn).toHaveBeenLastCalledWith('2030-01-09', '2030-01-07');
    expect(element.querySelector('h2#home-day-title')?.textContent).toContain('quarta, 9');

    (element.querySelector('button[aria-label="Próxima semana"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(dayFn).toHaveBeenLastCalledWith('2030-01-14', '2030-01-14');

    (element.querySelector('button[aria-label="Semana anterior"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    // A semana de volta contém hoje: seleciona hoje.
    expect(dayFn).toHaveBeenLastCalledWith('2030-01-07', '2030-01-07');
  });

  it('"Hoje" volta para hoje e o período mostra a virada do mês', async () => {
    const { fixture, element, dayFn } = await render(['Psychologist'], summary({ activePatients: 1 }), (date, weekStart) => {
      const start = weekStart ?? '2030-01-07';
      return { date: date ?? '2030-01-07', weekStart: start, week: week(start, [1, 1, 1, 1, 1, 1, 1]), appointments: [], next: null };
    });
    const today = () => element.querySelector('[data-testid="week-today"]') as HTMLButtonElement;
    const range = () => element.querySelector('[data-testid="week-range"]')?.textContent?.trim();

    // Outro dia da mesma faixa: "Hoje" seleciona hoje sem mudar a faixa.
    (element.querySelectorAll('[data-testid="week-days"] button')[3] as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(today().disabled).toBe(false);
    today().click();
    fixture.detectChanges();
    expect(dayFn).toHaveBeenLastCalledWith('2030-01-07', '2030-01-07');

    // Duas semanas para trás (cruza o mês): "Hoje" traz a faixa de volta a começar hoje.
    (element.querySelector('button[aria-label="Semana anterior"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    (element.querySelector('button[aria-label="Semana anterior"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(dayFn).toHaveBeenLastCalledWith('2029-12-24', '2029-12-24');
    expect(range()).toBe('24 – 30 dez');
    (element.querySelector('button[aria-label="Próxima semana"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(range()).toBe('31 dez – 6 jan');
    today().click();
    fixture.detectChanges();
    expect(dayFn).toHaveBeenLastCalledWith('2030-01-07', '2030-01-07');
    expect(range()).toBe('7 – 13 jan');
  });

  it('nova consulta abre o formulário no dia escolhido e a busca leva à lista de pacientes', async () => {
    const { element, dialogOpen } = await render(['Psychologist'], summary({ activePatients: 1 }), psychologistDay);
    const router = TestBed.inject(Router);
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    (element.querySelector('[data-testid="new-appointment"]') as HTMLButtonElement).click();
    expect(dialogOpen).toHaveBeenCalledWith(expect.anything(), { data: { date: '2030-01-07' } });

    const input = element.querySelector('#home-search-input') as HTMLInputElement;
    input.value = '  Mariana ';
    input.form!.dispatchEvent(new Event('submit', { cancelable: true }));
    expect(navigate).toHaveBeenCalledWith(['/pacientes'], { queryParams: { busca: 'Mariana' } });
  });

  it('trocar de organização recarrega a página sem manter dados da organização anterior', async () => {
    let finance: DashboardSummary['finance'] = {
      from: '2030-01-01', to: '2030-01-31', receivedInPeriod: 900, billedInPeriod: 900,
      openBalance: 0, overdueBalance: 0, openCharges: 0, overdueCharges: 0, receivedByMethod: [], openPatients: 0, aging: EMPTY_AGING,
    };
    const { fixture, element, session, summaryFn, dayFn } = await render(['Owner'], () => summary({ activePatients: 1, finance }), psychologistDay);
    expect(element.querySelector('[data-testid="dashboard-finance"]')).not.toBeNull();
    expect(summaryFn).toHaveBeenCalledTimes(1);

    (element.querySelectorAll('[data-testid="week-days"] button')[1] as HTMLButtonElement).click();
    finance = null;
    session.update((s) => ({ ...s, activeOrganization: { ...s.activeOrganization, id: 'org-2' } }));
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(summaryFn).toHaveBeenCalledTimes(2);
    expect(dayFn).toHaveBeenLastCalledWith(undefined, undefined);
    expect(element.querySelector('[data-testid="dashboard-finance"]')).toBeNull();
  });
});
