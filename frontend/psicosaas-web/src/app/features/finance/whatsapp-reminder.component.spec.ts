import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';

import { ApiError } from '../../core/http/api-error';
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
  const service = { whatsAppMessages: vi.fn(), sendWhatsAppReminder: vi.fn(), discardWhatsAppMessage: vi.fn() };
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

  it('descarta lembrete não enviado após confirmação na própria tela e o remove da cobrança', async () => {
    const confirmSpy = vi.spyOn(window, 'confirm');
    service.discardWhatsAppMessage.mockReturnValue(of(message({ status: 'Discarded', waMeLink: null })));
    await render(true, [message({ id: 'w-1' }), message({ id: 'w-2', status: 'Failed', waMeLink: null, error: 'Falhou' })]);

    expect(element.querySelectorAll('[data-testid="discard-whatsapp"]').length).toBe(2);
    element.querySelector<HTMLButtonElement>('[data-testid="discard-whatsapp"]')!.click();
    fixture.detectChanges();

    expect(service.discardWhatsAppMessage).not.toHaveBeenCalled();
    const confirmation = element.querySelector('[data-testid="discard-confirmation"]')!;
    expect(confirmation.textContent).toContain('Descartar este lembrete?');
    expect(confirmation.closest('[data-message-id]')?.getAttribute('data-message-id')).toBe('w-1');

    element.querySelector<HTMLButtonElement>('[data-testid="confirm-discard"]')!.click();
    fixture.detectChanges();

    expect(confirmSpy).not.toHaveBeenCalled();
    expect(service.discardWhatsAppMessage).toHaveBeenCalledWith('w-1');
    expect(element.querySelectorAll('[data-testid="whatsapp-status"]').length).toBe(1);
    expect(element.querySelector('[data-testid="discard-confirmation"]')).toBeNull();
    confirmSpy.mockRestore();
  });

  it('voltar fecha a confirmação sem descartar; enviada ao provedor não pode ser descartada', async () => {
    await render(false, [message(), message({ id: 'w-3', provider: 'MetaCloud', status: 'Submitted', waMeLink: null })]);

    expect(element.querySelectorAll('[data-testid="discard-whatsapp"]').length).toBe(1);
    element.querySelector<HTMLButtonElement>('[data-testid="discard-whatsapp"]')!.click();
    fixture.detectChanges();
    element.querySelector<HTMLButtonElement>('[data-testid="cancel-discard"]')!.click();
    fixture.detectChanges();

    expect(service.discardWhatsAppMessage).not.toHaveBeenCalled();
    expect(element.querySelector('[data-testid="discard-confirmation"]')).toBeNull();
    expect(element.querySelectorAll('[data-testid="discard-whatsapp"]').length).toBe(1);
  });

  it('lembrete repetido: destaca o lembrete existente e permite descartá-lo para gerar outro', async () => {
    // Como chega da API: o interceptor global já converteu a resposta em ApiError.
    service.sendWhatsAppReminder.mockReturnValueOnce(
      throwError(
        () => new ApiError(422, 'Regra', 'Já existe um lembrete igual para esta cobrança nas últimas 24 horas.', {}, 'whatsapp.reminder-duplicated'),
      ),
    );
    service.discardWhatsAppMessage.mockReturnValue(of(message({ id: 'w-5', status: 'Discarded' })));
    await render(true, [message({ id: 'w-5' }), message({ id: 'w-4', status: 'Failed', waMeLink: null })]);

    element.querySelector<HTMLButtonElement>('[data-testid="send-whatsapp"]')!.click();
    fixture.detectChanges();

    expect(element.querySelector('[role="alert"]')?.textContent).toContain('destacado abaixo');
    const flagged = element.querySelector('.reminder__message--highlighted');
    expect(flagged?.getAttribute('data-message-id')).toBe('w-5');
    expect(flagged?.querySelector('[data-testid="duplicate-flag"]')).not.toBeNull();

    flagged!.querySelector<HTMLButtonElement>('[data-testid="discard-whatsapp"]')!.click();
    fixture.detectChanges();
    element.querySelector<HTMLButtonElement>('[data-testid="confirm-discard"]')!.click();
    fixture.detectChanges();

    expect(service.discardWhatsAppMessage).toHaveBeenCalledWith('w-5');
    expect(element.querySelector('.reminder__message--highlighted')).toBeNull();

    service.sendWhatsAppReminder.mockReturnValue(of(message({ id: 'w-6' })));
    element.querySelector<HTMLButtonElement>('[data-testid="send-whatsapp"]')!.click();
    fixture.detectChanges();

    expect(element.querySelector('[role="alert"]')).toBeNull();
    expect(element.querySelector('[data-message-id="w-6"]')).not.toBeNull();
  });

  it('mostra o motivo quando a API recusa um lembrete repetido', async () => {
    service.sendWhatsAppReminder.mockReturnValue(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 422,
            error: {
              code: 'whatsapp.reminder-duplicated',
              detail: 'Já existe um lembrete igual para esta cobrança nas últimas 24 horas.',
            },
          }),
      ),
    );
    await render(true, [message()]);

    element.querySelector<HTMLButtonElement>('[data-testid="send-whatsapp"]')!.click();
    fixture.detectChanges();

    expect(element.querySelector('[role="alert"]')?.textContent).toContain('Já existe um lembrete igual');
    expect(element.querySelectorAll('[data-testid="whatsapp-status"]').length).toBe(1);
  });

  it('informa os lembretes à página e recarrega quando a cobrança muda', async () => {
    await render(true, [message()]);
    const emitted: WhatsAppMessage[][] = [];
    fixture.componentInstance.messagesChange.subscribe((list) => emitted.push(list));

    service.whatsAppMessages.mockReturnValue(of({ items: [message({ id: 'w-9', chargeId: 'c-2' })], page: 1, pageSize: 10, totalCount: 1 }));
    fixture.componentRef.setInput('chargeId', 'c-2');
    fixture.detectChanges();
    await fixture.whenStable();

    expect(service.whatsAppMessages).toHaveBeenLastCalledWith(expect.objectContaining({ chargeId: 'c-2' }));
    expect(emitted.at(-1)?.map((m) => m.id)).toEqual(['w-9']);
  });

  it('sem saldo em aberto não oferece novo lembrete', async () => {
    await render(false);

    expect(element.querySelector('[data-testid="send-whatsapp"]')).toBeNull();
    expect(element.textContent).toContain('Nenhum lembrete gerado');
  });
});
