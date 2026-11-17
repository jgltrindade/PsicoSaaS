import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';

import { addDays, todayKey } from '../../core/time/sao-paulo-time';
import { AuditEvent, AuditService } from './audit.service';
import { AuditPage } from './audit.page';

describe('AuditPage', () => {
  const events: AuditEvent[] = [
    {
      id: 'e-1',
      occurredAtUtc: '2030-01-07T12:00:00Z',
      category: 'security',
      eventType: 'access.denied',
      userId: 'u-1',
      userName: 'Marina Lopes',
      email: null,
      organizationId: 'o-1',
      organizationName: 'Clínica Teste',
      entityName: null,
      entityId: null,
      ipAddress: '127.0.0.1',
      details: 'GET /api/charges — papel sem permissão.',
    },
    {
      id: 'e-2',
      occurredAtUtc: '2030-01-07T11:00:00Z',
      category: 'operation',
      eventType: 'patient.created',
      userId: 'u-1',
      userName: 'Marina Lopes',
      email: null,
      organizationId: 'o-1',
      organizationName: 'Clínica Teste',
      entityName: 'Patient',
      entityId: 'p-1',
      ipAddress: null,
      details: '{"Assignments":1}',
    },
  ];
  const service = { filters: vi.fn(), events: vi.fn() };

  beforeEach(() => {
    service.filters.mockReset().mockReturnValue(
      of({
        organizations: [{ id: 'o-1', name: 'Clínica Teste', email: null }],
        users: [{ id: 'u-1', name: 'Marina Lopes', email: 'recepcao@demo.test' }],
        securityEventTypes: ['access.denied', 'auth.login.failed'],
        operationEventTypes: ['patient.created'],
      }),
    );
    service.events.mockReset().mockReturnValue(of({ items: events, page: 1, pageSize: 25, totalCount: 2 }));
  });

  async function render() {
    TestBed.configureTestingModule({ imports: [AuditPage], providers: [{ provide: AuditService, useValue: service }] });
    const fixture = TestBed.createComponent(AuditPage);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  }

  it('carrega os últimos 30 dias e mostra eventos com rótulos e categoria', async () => {
    const { element } = await render();

    expect(service.events).toHaveBeenCalledWith(
      expect.objectContaining({ from: addDays(todayKey(), -30), to: todayKey(), page: 1, pageSize: 25, category: null }),
    );
    const table = element.querySelector('[data-testid="audit-table"]')!;
    expect(table.textContent).toContain('Acesso negado');
    expect(table.textContent).toContain('Segurança');
    expect(table.textContent).toContain('patient.created');
    expect(table.textContent).toContain('IP 127.0.0.1');
  });

  it('envia os filtros escolhidos e volta para a primeira página', async () => {
    const { fixture, element } = await render();
    const component = fixture.componentInstance as unknown as { form: { patchValue(v: object): void }; page: { set(v: number): void } };
    component.page.set(3);
    component.form.patchValue({ userId: 'u-1', eventType: 'access.denied', category: 'security', organizationId: 'o-1' });

    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();

    expect(service.events).toHaveBeenLastCalledWith(
      expect.objectContaining({ userId: 'u-1', eventType: 'access.denied', category: 'security', organizationId: 'o-1', page: 1 }),
    );
  });
});
