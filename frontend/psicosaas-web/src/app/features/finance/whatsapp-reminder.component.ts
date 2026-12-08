import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { Subscription } from 'rxjs';

import { toApiError } from '../../core/http/api-error';
import { dateKeyOf, formatDateKey, timeOf } from '../../core/time/sao-paulo-time';
import { FinanceService } from './finance.service';
import { WHATSAPP_STATUS_LABELS, WhatsAppMessage, canDiscardWhatsAppMessage } from './whatsapp.models';

/**
 * Lembrete de cobrança por WhatsApp. No modo Demo, a mensagem é apenas registrada como simulada e o
 * usuário abre o link wa.me para enviar manualmente. O texto é montado pela API, sem dados clínicos.
 */
@Component({
  selector: 'app-whatsapp-reminder',
  imports: [MatButtonModule, MatIconModule],
  template: `
    <section class="reminder" aria-labelledby="whatsapp-titulo">
      <h2 id="whatsapp-titulo" class="reminder__title">Lembrete por WhatsApp</h2>

      @if (errorMessage(); as message) {
        <p class="page-error" role="alert">{{ message }}</p>
      }

      @if (canSend()) {
        <button mat-stroked-button type="button" [disabled]="sending()" (click)="send()" data-testid="send-whatsapp">
          <mat-icon>chat</mat-icon> Gerar lembrete de cobrança
        </button>
        <p class="muted">A mensagem contém apenas nome, data da consulta, valor, vencimento e instruções de pagamento.</p>
      }

      @for (message of messages(); track message.id; let first = $first) {
        <article
          class="reminder__message"
          [class.reminder__message--latest]="first"
          [class.reminder__message--highlighted]="highlightedId() === message.id"
          [attr.data-message-id]="message.id"
          data-testid="whatsapp-message"
        >
          @if (highlightedId() === message.id) {
            <p class="reminder__flag" data-testid="duplicate-flag"><mat-icon>arrow_downward</mat-icon> Lembrete igual já gerado</p>
          }
          <header class="reminder__meta">
            <span [class]="'wa-status wa-status--' + message.status.toLowerCase()" data-testid="whatsapp-status">
              {{ statusLabels[message.status] }}
            </span>
            <small class="muted">{{ formatInstant(message.createdAtUtc) }} · {{ message.createdByName }} · +{{ message.toPhone }}</small>
          </header>
          <p class="reminder__body">{{ message.body }}</p>
          @if (message.error) {
            <p class="page-error">{{ message.error }}</p>
          }
          @if (confirmingId() === message.id) {
            <div class="reminder__confirm" role="group" aria-label="Confirmar descarte do lembrete" data-testid="discard-confirmation">
              <p>
                <strong>Descartar este lembrete?</strong> Ele não foi enviado pelo sistema e continuará no histórico de mensagens
                como descartado.
              </p>
              <div class="reminder__actions">
                <button
                  mat-button
                  type="button"
                  class="reminder__cancel"
                  [disabled]="discardingId() === message.id"
                  (click)="cancelDiscard()"
                  data-testid="cancel-discard"
                >
                  Voltar
                </button>
                <button
                  mat-flat-button
                  type="button"
                  class="reminder__danger"
                  [disabled]="discardingId() === message.id"
                  (click)="discard(message)"
                  data-testid="confirm-discard"
                >
                  <mat-icon>delete_outline</mat-icon> Descartar
                </button>
              </div>
            </div>
          } @else {
            <div class="reminder__actions">
              @if (message.waMeLink) {
                <a mat-flat-button [href]="message.waMeLink" target="_blank" rel="noopener noreferrer" data-testid="wa-me-link">
                  <mat-icon>open_in_new</mat-icon> Abrir no WhatsApp para enviar
                </a>
              }
              @if (canDiscard(message)) {
                <button
                  mat-button
                  type="button"
                  class="reminder__discard"
                  (click)="askDiscard(message)"
                  data-testid="discard-whatsapp"
                >
                  <mat-icon>delete_outline</mat-icon> Descartar
                </button>
              }
            </div>
          }
        </article>
      } @empty {
        <p class="muted">Nenhum lembrete gerado para esta cobrança.</p>
      }
    </section>
  `,
  styles: `
    .reminder__title {
      margin: 0 0 12px;
      font: var(--mat-sys-title-medium);
    }
    .reminder__message {
      margin-top: 12px;
      padding: 12px;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: var(--app-radius);
    }
    .reminder__message--latest {
      border-color: var(--mat-sys-primary);
    }
    .reminder__message--highlighted {
      border-color: var(--mat-sys-tertiary);
      box-shadow: 0 0 0 3px color-mix(in srgb, var(--mat-sys-tertiary) 25%, transparent);
    }
    .reminder__flag {
      display: flex;
      align-items: center;
      gap: 4px;
      margin: 0 0 8px;
      font: var(--mat-sys-label-large);
      color: var(--mat-sys-tertiary);
    }
    .reminder__flag mat-icon {
      width: 18px;
      height: 18px;
      font-size: 18px;
    }
    .reminder__confirm {
      padding: 10px 12px;
      border-radius: var(--app-radius);
      background: var(--mat-sys-error-container);
      color: var(--mat-sys-on-error-container);
    }
    .reminder__confirm p {
      margin: 0 0 8px;
    }
    .reminder__confirm .reminder__actions {
      justify-content: flex-end;
    }
    .reminder__cancel {
      --mat-button-text-label-text-color: var(--mat-sys-on-error-container);
    }
    .reminder__danger {
      --mat-button-filled-container-color: var(--mat-sys-error);
      --mat-button-filled-label-text-color: var(--mat-sys-on-error);
      --mat-button-filled-icon-color: var(--mat-sys-on-error);
    }
    .reminder__meta {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px;
    }
    .reminder__body {
      margin: 10px 0;
      padding: 10px 12px;
      border-radius: 12px 12px 12px 2px;
      background: var(--mat-sys-surface-container);
      white-space: pre-wrap;
      overflow-wrap: anywhere;
    }
    .reminder__actions {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px;
    }
    .reminder__discard {
      --mat-button-text-label-text-color: var(--mat-sys-error);
    }
    .muted {
      color: var(--mat-sys-on-surface-variant);
    }
    .wa-status {
      padding: 2px 10px;
      border-radius: var(--app-radius);
      font: var(--mat-sys-label-medium);
      background: var(--mat-sys-secondary-container);
      color: var(--mat-sys-on-secondary-container);
    }
    .wa-status--submitted {
      background: var(--mat-sys-tertiary-container);
      color: var(--mat-sys-on-tertiary-container);
    }
    .wa-status--failed {
      background: var(--mat-sys-error-container);
      color: var(--mat-sys-on-error-container);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class WhatsAppReminderComponent {
  private readonly finance = inject(FinanceService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  readonly chargeId = input.required<string>();
  /** Cobrança em aberto com saldo. */
  readonly canSend = input(false);
  /** Lembretes ativos da cobrança a cada carga, envio ou descarte (usados no histórico da página). */
  readonly messagesChange = output<WhatsAppMessage[]>();

  private loadSubscription?: Subscription;

  protected readonly statusLabels = WHATSAPP_STATUS_LABELS;
  protected readonly messages = signal<WhatsAppMessage[]>([]);
  protected readonly sending = signal(false);
  protected readonly discardingId = signal<string | null>(null);
  /** Lembrete cujo descarte aguarda confirmação na própria tela (sem janela nativa do navegador). */
  protected readonly confirmingId = signal<string | null>(null);
  /** Lembrete igual ao que a API recusou gerar de novo. */
  protected readonly highlightedId = signal<string | null>(null);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly canDiscard = canDiscardWhatsAppMessage;

  constructor() {
    // A rota reaproveita a página ao abrir outra cobrança: recarrega quando o id muda.
    effect(() => {
      const chargeId = this.chargeId();
      untracked(() => this.load(chargeId));
    });
    inject(DestroyRef).onDestroy(() => this.loadSubscription?.unsubscribe());
  }

  private load(chargeId: string): void {
    this.loadSubscription?.unsubscribe();
    this.messages.set([]);
    this.errorMessage.set(null);
    this.confirmingId.set(null);
    this.highlightedId.set(null);
    this.loadSubscription = this.finance.whatsAppMessages({ chargeId, page: 1, pageSize: 10 }).subscribe({
      next: (result) => this.setMessages(result.items),
    });
  }

  private setMessages(messages: WhatsAppMessage[]): void {
    this.messages.set(messages);
    this.messagesChange.emit(messages);
  }

  protected formatInstant(value: string): string {
    return `${formatDateKey(dateKeyOf(value), { day: '2-digit', month: '2-digit', year: 'numeric' })} ${timeOf(value)}`;
  }

  protected send(): void {
    this.sending.set(true);
    this.errorMessage.set(null);
    this.highlightedId.set(null);
    this.finance.sendWhatsAppReminder(this.chargeId()).subscribe({
      next: (message) => {
        this.sending.set(false);
        this.setMessages([message, ...this.messages()]);
      },
      error: (error: unknown) => {
        this.sending.set(false);
        const existing = isDuplicateReminder(error) ? this.activeReminder() : undefined;
        if (!existing) {
          this.errorMessage.set(toApiError(error).userMessage);
          return;
        }
        this.errorMessage.set(
          'Já existe um lembrete igual gerado nas últimas 24 horas. Ele está destacado abaixo: abra-o no WhatsApp para enviar ou descarte-o para gerar outro.',
        );
        this.highlightedId.set(existing.id);
        this.afterRender(() =>
          this.messageElement(existing.id)?.scrollIntoView?.({ block: 'nearest', behavior: 'smooth' }),
        );
      },
    });
  }

  /** O lembrete que bloqueia um novo: o mais recente ainda ativo (simulado ou enviado ao provedor). */
  private activeReminder(): WhatsAppMessage | undefined {
    return this.messages().find((m) => m.status === 'Simulated' || m.status === 'Submitted');
  }

  protected askDiscard(message: WhatsAppMessage): void {
    this.confirmingId.set(message.id);
    this.afterRender(() => this.messageElement(message.id)?.querySelector<HTMLButtonElement>('[data-testid="cancel-discard"]')?.focus());
  }

  protected cancelDiscard(): void {
    const id = this.confirmingId();
    this.confirmingId.set(null);
    if (id) {
      this.afterRender(() => this.messageElement(id)?.querySelector<HTMLButtonElement>('[data-testid="discard-whatsapp"]')?.focus());
    }
  }

  private messageElement(id: string): HTMLElement | null {
    return this.host.nativeElement.querySelector<HTMLElement>(`[data-message-id="${id}"]`);
  }

  private afterRender(action: () => void): void {
    afterNextRender(action, { injector: this.injector });
  }

  /** Remove o lembrete da cobrança; o registro continua em Financeiro → Mensagens de WhatsApp. */
  protected discard(message: WhatsAppMessage): void {
    this.discardingId.set(message.id);
    this.errorMessage.set(null);
    this.finance.discardWhatsAppMessage(message.id).subscribe({
      next: () => {
        this.discardingId.set(null);
        this.confirmingId.set(null);
        if (this.highlightedId() === message.id) {
          this.highlightedId.set(null);
        }
        this.setMessages(this.messages().filter((m) => m.id !== message.id));
      },
      error: (error: unknown) => {
        this.discardingId.set(null);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }
}

function isDuplicateReminder(error: unknown): boolean {
  return toApiError(error).code === 'whatsapp.reminder-duplicated';
}
