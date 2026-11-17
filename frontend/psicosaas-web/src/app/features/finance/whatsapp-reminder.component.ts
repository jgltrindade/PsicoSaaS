import { ChangeDetectionStrategy, Component, OnInit, inject, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';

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
        <article class="reminder__message" [class.reminder__message--latest]="first">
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
                [disabled]="discardingId() === message.id"
                (click)="discard(message)"
                data-testid="discard-whatsapp"
              >
                <mat-icon>delete_outline</mat-icon> Descartar
              </button>
            }
          </div>
        </article>
      } @empty {
        <p class="muted">Nenhum lembrete gerado para esta cobrança.</p>
      }
    </section>
  `,
  styles: `
    .reminder__title {
      margin: 0 0 12px;
      font: var(--mat-sys-title-small);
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
    .reminder__meta {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px;
    }
    .reminder__body {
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
export class WhatsAppReminderComponent implements OnInit {
  private readonly finance = inject(FinanceService);

  readonly chargeId = input.required<string>();
  /** Cobrança em aberto com saldo. */
  readonly canSend = input(false);

  protected readonly statusLabels = WHATSAPP_STATUS_LABELS;
  protected readonly messages = signal<WhatsAppMessage[]>([]);
  protected readonly sending = signal(false);
  protected readonly discardingId = signal<string | null>(null);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly canDiscard = canDiscardWhatsAppMessage;

  ngOnInit(): void {
    this.finance.whatsAppMessages({ chargeId: this.chargeId(), page: 1, pageSize: 10 }).subscribe({
      next: (result) => this.messages.set(result.items),
    });
  }

  protected formatInstant(value: string): string {
    return `${formatDateKey(dateKeyOf(value), { day: '2-digit', month: '2-digit', year: 'numeric' })} ${timeOf(value)}`;
  }

  protected send(): void {
    this.sending.set(true);
    this.errorMessage.set(null);
    this.finance.sendWhatsAppReminder(this.chargeId()).subscribe({
      next: (message) => {
        this.sending.set(false);
        this.messages.update((list) => [message, ...list]);
      },
      error: (error: unknown) => {
        this.sending.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }

  /** Remove o lembrete da cobrança; o registro continua em Financeiro → Mensagens de WhatsApp. */
  protected discard(message: WhatsAppMessage): void {
    if (!confirm('Descartar este lembrete? Ele não foi enviado pelo sistema e continuará no histórico de mensagens como descartado.')) {
      return;
    }

    this.discardingId.set(message.id);
    this.errorMessage.set(null);
    this.finance.discardWhatsAppMessage(message.id).subscribe({
      next: () => {
        this.discardingId.set(null);
        this.messages.update((list) => list.filter((m) => m.id !== message.id));
      },
      error: (error: unknown) => {
        this.discardingId.set(null);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }
}
