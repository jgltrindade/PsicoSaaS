import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { OrganizationRole } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import { PT_BR_TEST_PROVIDERS } from '../../shared/testing/pt-br-locale';
import { Appointment } from '../agenda/agenda.models';
import { DashboardPage } from './dashboard.page';
import { DashboardService, DashboardSummary } from './dashboard.service';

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

  async function render(roles: OrganizationRole[], summary: DashboardSummary) {
    await TestBed.configureTestingModule({
      imports: [DashboardPage],
      providers: [
        provideRouter([]),
        ...PT_BR_TEST_PROVIDERS,
        { provide: DashboardService, useValue: { summary: () => of(summary) } },
        {
          provide: AuthService,
          useValue: {
            session: signal({
              user: { fullName: 'Ana Ribeiro' },
              activeOrganization: { name: 'Clínica Teste', type: 'Clinic', roles },
            }),
            hasAnyRole: (...r: OrganizationRole[]) => r.some((role) => roles.includes(role)),
          },
        },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(DashboardPage);
    fixture.detectChanges();
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  it('psicólogo vê a própria agenda, rascunhos e atalho para o atendimento, sem financeiro', async () => {
    const element = await render(['Psychologist'], {
      today: '2030-01-07',
      todayAppointments: [
        appointment({ permissions: { canEdit: true, canChangeStatus: true, canAccessClinical: true }, unitName: 'Unidade Centro' }),
        appointment({ id: 'a-2', status: 'Cancelled', patientName: 'Pedro Lima' }),
      ],
      upcomingAppointments: 3,
      activePatients: 5,
      pendingClinicalDrafts: 2,
      finance: null,
    });

    expect(element.querySelector('h1')?.textContent).toContain('Olá, Ana');
    expect(element.querySelector('[data-testid="dashboard-today"]')?.textContent).toContain('7 de janeiro de 2030');
    expect(element.querySelector('[data-testid="kpi-today"]')?.textContent?.trim()).toBe('1');
    expect(element.querySelector('[data-testid="kpi-upcoming"]')?.textContent?.trim()).toBe('3');
    expect(element.querySelector('[data-testid="kpi-drafts"]')?.textContent?.trim()).toBe('2');
    expect(element.textContent).toContain('Meus pacientes ativos');
    expect(element.textContent).toContain('09:00');
    expect(element.textContent).toContain('Unidade Centro');
    expect(element.querySelectorAll('a[href="/atendimentos/a-1"]').length).toBe(1);
    expect(element.querySelector('a[href="/atendimentos/a-2"]')).toBeNull();
    expect(element.querySelector('[data-testid="dashboard-finance"]')).toBeNull();
  });

  it('papel financeiro vê o resumo do mês e nenhum indicador clínico', async () => {
    const element = await render(['Financial'], {
      today: '2030-01-07',
      todayAppointments: [],
      upcomingAppointments: 0,
      activePatients: null,
      pendingClinicalDrafts: null,
      finance: {
        from: '2030-01-01',
        to: '2030-01-31',
        receivedInPeriod: 1250.5,
        billedInPeriod: 2000,
        openBalance: 750,
        overdueBalance: 250,
        openCharges: 3,
        overdueCharges: 1,
        receivedByMethod: [],
      },
    });

    const finance = element.querySelector('[data-testid="dashboard-finance"]')!;
    expect(finance.textContent).toMatch(/R\$\s1\.250,50/);
    expect(finance.textContent).toMatch(/R\$\s250,00/);
    expect(element.querySelector('[data-testid="kpi-drafts"]')).toBeNull();
    expect(element.querySelector('[data-testid="kpi-patients"]')).toBeNull();
    expect(element.textContent).toContain('Nenhuma consulta para hoje.');
  });
});
