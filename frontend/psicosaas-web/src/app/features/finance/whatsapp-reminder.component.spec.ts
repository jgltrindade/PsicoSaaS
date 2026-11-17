import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';

import { FinanceService } from './finance.service';
import { WhatsAppMessage } from './whatsapp.models';
import { WhatsAppReminderComponent } from './whatsapp-reminder.component';

function message(overrides: Partial<WhatsAppMessage> = {}): WhatsAppMessage {
  return {
    id: 'w-1',
    patientId: 'p-1',
    patientName: 'Helena Duarte',
    chargeId: 'c-1',
    toPhone: '5511987654321',
    provider: 'Demo',
    kind: 'ChargeReminder',
    status: 'Simulated',
    body: 'Olá, Helena! Lembrete de pagamento.',
    waMeLink: 'https://wa.me/5511987654321?text=Ol%C3%A1',
    providerMessageId: null,
    error: null,
    createdByName: 'Rafael Souza',
    createdAtUtc: '2030-04-01T13:00:00Z',
    sentAtUtc: null,
    ...overrides,
  };
}

describe('WhatsAppReminderComponent', () => {
  const service = { whatsAppMessages: vi.fn(), sendWhatsAppReminder: vi.fn() };
  let fixture: ComponentFixture<WhatsAppReminderComponent>;
  let element: HTMLElement;

  async function render(canSend: boolean, existing: WhatsAppMessage[] = []): Promise<void> {
    service.whatsAppMessages.mockReturnValue(of({ items: existing, page: 1, pageSize: 10, totalCount: existing.length }));
    await TestBed.configureTestingModule({
      imports: [WhatsAppReminderComponent],
      providers: [{ provide: FinanceService, useValue: service }],
    }).compileComponents();
    fixture = TestBed.createComponent(WhatsAppReminderComponent);
    fixture.componentRef.setInput('chargeId', 'c-1');
    fixture.componentRef.setInput('canSend', canSend);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    element = fixture.nativeElement as HTMLElement;
  }

  beforeEach(() => Object.values(service).forEach((fn) => fn.mockReset()));

  it('gera lembrete simulado e exibe o link wa.me para envio manual', async () => {
    service.sendWhatsAppReminder.mockReturnValue(of(message()));
    await render(true);

    element.querySelector<HTMLButtonElement>('[data-testid="send-whatsapp"]')!.click();
    fixture.detectChanges();

    expect(service.sendWhatsAppReminder).toHaveBeenCalledWith('c-1');
    expect(element.querySelector('[data-testid="whatsapp-status"]')?.textContent).toContain('Simulada (modo demonstração)');
    const link = element.querySelector<HTMLAnchorElement>('[data-testid="wa-me-link"]')!;
    expect(link.href).toBe('https://wa.me/5511987654321?text=Ol%C3%A1');
    expect(link.target).toBe('_blank');
    expect(link.rel).toContain('noopener');
  });

  it('mensagem enviada ao provedor não exibe link manual', async () => {
    await render(false, [message({ provider: 'MetaCloud', status: 'Submitted', waMeLink: null, providerMessageId: 'wamid.1' })]);

    expect(element.querySelector('[data-testid="whatsapp-status"]')?.textContent).toContain('Enviada ao provedor');
    expect(element.querySelector('[data-testid="wa-me-link"]')).toBeNull();
  });

  it('sem saldo em aberto não oferece novo lembrete', async () => {
    await render(false);

    expect(element.querySelector('[data-testid="send-whatsapp"]')).toBeNull();
    expect(element.textContent).toContain('Nenhum lembrete gerado');
  });
});
