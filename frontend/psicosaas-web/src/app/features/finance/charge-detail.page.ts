import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { Observable, Subscription } from 'rxjs';

import { toApiError } from '../../core/http/api-error';
import { dateKeyOf, formatDateKey, timeOf, todayKey } from '../../core/time/sao-paulo-time';
import { DateOnlyPipe, PhonePipe } from '../../shared/format.pipes';
import { PagedResult } from '../patients/patients.models';
import { buildChargeTimeline, daysLabel, formatBrl, overdueDays } from './charge-timeline';
import { CHARGE_STATUS_LABELS, Charge, ChargeStatus, PAYMENT_METHOD_LABELS, PaymentMethod, isOpenCharge } from './finance.models';
import { FinanceService } from './finance.service';
import { WhatsAppMessage } from './whatsapp.models';
import { WhatsAppReminderComponent } from './whatsapp-reminder.component';

/** Rótulos curtos para os botões de forma de pagamento. */
const METHOD_SHORT_LABELS: Readonly<Record<PaymentMethod, string>> = {
  Pix: 'PIX',
  Cash: 'Dinheiro',
  CreditCard: 'Crédito',
  DebitCard: 'Débito',
  BankTransfer: 'Transferência',
  Other: 'Outro',
};

/** Quantas cobranças do paciente aparecem no card lateral. */
const PATIENT_CHARGES_SHOWN = 5;
const PATIENT_CHARGES_PAGE = 100;

interface StatusChip {
  label: string;
  css: string;
  testId: string | null;
}

/**
 * Cobrança (ADR-032): saldo em destaque com pagamento rápido, histórico em linha do tempo, área de estorno
 * (ou de cancelamento, antes do primeiro pagamento) e, ao lado, as cobranças do paciente e o lembrete por WhatsApp.
 */
@Component({
  selector: 'app-charge-detail-page',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    CurrencyPipe,
    DateOnlyPipe,
    PhonePipe,
    MatButtonModule,
    MatButtonToggleModule,
    MatCheckboxModule,
    MatIconModule,
    MatFormFieldModule,
    MatInputModule,
    MatProgressBarModule,
    WhatsAppReminderComponent,
  ],
  templateUrl: './charge-detail.page.html',
  styleUrl: './charge-detail.page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ChargeDetailPage {
  private readonly finance = inject(FinanceService);
  private readonly snackBar = inject(MatSnackBar);

  /** Parâmetro de rota (withComponentInputBinding). */
  readonly id = input.required<string>();

  protected readonly statusLabels = CHARGE_STATUS_LABELS;
  protected readonly methods = Object.entries(METHOD_SHORT_LABELS) as [PaymentMethod, string][];
  protected readonly methodLabels = PAYMENT_METHOD_LABELS;
  protected readonly today = todayKey();
  protected readonly formatBrl = formatBrl;

  protected readonly charge = signal<Charge | null>(null);
  protected readonly messages = signal<WhatsAppMessage[]>([]);
  protected readonly patientCharges = signal<PagedResult<Charge> | null>(null);
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected readonly isOpen = computed(() => {
    const charge = this.charge();
    return !!charge && isOpenCharge(charge.status);
  });
  protected readonly canCancel = computed(() => this.isOpen() && this.charge()!.paidAmount === 0);
  protected readonly canRefund = computed(() => {
    const charge = this.charge();
    return !!charge && charge.paidAmount > 0 && charge.status !== 'Refunded' && charge.status !== 'Cancelled';
  });

  protected readonly lateDays = computed(() => {
    const charge = this.charge();
    return charge ? overdueDays(charge, this.today) : 0;
  });

  protected readonly statusChips = computed<StatusChip[]>(() => {
    const charge = this.charge();
    if (!charge) {
      return [];
    }
    if (charge.status === 'Overdue') {
      const chips: StatusChip[] = [{ label: `Vencida há ${daysLabel(Math.max(this.lateDays(), 1))}`, css: 'overdue', testId: 'charge-status' }];
      if (charge.paidAmount > 0) {
        chips.push({ label: CHARGE_STATUS_LABELS.PartiallyPaid, css: 'partiallypaid', testId: null });
      }
      return chips;
    }
    return [{ label: CHARGE_STATUS_LABELS[charge.status], css: charge.status.toLowerCase(), testId: 'charge-status' }];
  });

  protected readonly session = computed(() => {
    const charge = this.charge();
    if (!charge) {
      return { date: '', time: '' };
    }
    return {
      date: formatDateKey(dateKeyOf(charge.appointmentStartsAtUtc), { day: '2-digit', month: '2-digit', year: 'numeric' }),
      time: timeOf(charge.appointmentStartsAtUtc),
    };
  });

  /** Percentual recebido (0–100) para a barra do resumo. */
  protected readonly paidPercent = computed(() => {
    const charge = this.charge();
    return charge && charge.amount > 0 ? Math.min(Math.round((charge.paidAmount / charge.amount) * 100), 100) : 0;
  });

  protected readonly timeline = computed(() => {
    const charge = this.charge();
    return charge ? buildChargeTimeline(charge, this.messages(), this.today) : [];
  });

  /** Total em aberto e vencidas do paciente, e as cobranças mais recentes (a atual sempre aparece). */
  protected readonly patientAccount = computed(() => {
    const result = this.patientCharges();
    const current = this.charge();
    if (!result || !current) {
      return null;
    }
    const open = result.items.filter((c) => isOpenCharge(c.status));
    let shown = result.items.slice(0, PATIENT_CHARGES_SHOWN);
    if (!shown.some((c) => c.id === current.id)) {
      shown = [...shown.slice(0, PATIENT_CHARGES_SHOWN - 1), current];
    }
    return {
      openTotal: open.reduce((sum, c) => sum + c.balance, 0),
      overdueCount: open.filter((c) => c.status === 'Overdue').length,
      shown,
      hidden: Math.max(result.totalCount - shown.length, 0),
    };
  });

  protected readonly paymentForm = inject(NonNullableFormBuilder).group({
    amount: [0, [Validators.required, Validators.min(0.01)]],
    method: ['Pix' as PaymentMethod, Validators.required],
    paidOn: [todayKey(), Validators.required],
    notes: ['', Validators.maxLength(300)],
  });
  private readonly amountValue = toSignal(this.paymentForm.controls.amount.valueChanges, { initialValue: 0 });

  /** Valor digitado, quando válido e dentro do saldo. */
  protected readonly typedAmount = computed(() => {
    const amount = Number(this.amountValue());
    const balance = this.charge()?.balance ?? 0;
    return Number.isFinite(amount) && amount > 0 && amount <= balance ? amount : null;
  });
  protected readonly paymentHint = computed(() => {
    const amount = this.typedAmount();
    const balance = this.charge()?.balance ?? 0;
    if (amount === null) {
      return '';
    }
    const remaining = Math.round((balance - amount) * 100) / 100;
    return remaining <= 0 ? 'Com este valor a cobrança fica paga.' : `Restarão ${formatBrl(remaining)} em aberto.`;
  });

  protected readonly refundReason = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.minLength(3), Validators.maxLength(500)],
  });
  protected readonly refundConfirmed = new FormControl(false, { nonNullable: true, validators: [Validators.requiredTrue] });
  protected readonly cancelReason = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.minLength(3), Validators.maxLength(500)],
  });
  private readonly refundReasonValue = toSignal(this.refundReason.valueChanges, { initialValue: '' });
  protected readonly refundReasonLength = computed(() => this.refundReasonValue().length);

  private chargeSubscription?: Subscription;
  private patientSubscription?: Subscription;

  constructor() {
    // A rota reaproveita o componente ao abrir outra cobrança (card do paciente): recarrega pelo id.
    effect(() => {
      const id = this.id();
      untracked(() => this.load(id));
    });
    inject(DestroyRef).onDestroy(() => {
      this.chargeSubscription?.unsubscribe();
      this.patientSubscription?.unsubscribe();
    });
  }

  protected statusCss(status: ChargeStatus): string {
    return status.toLowerCase();
  }

  protected shortDate(dateKey: string): string {
    return formatDateKey(dateKey, { day: '2-digit', month: '2-digit' });
  }

  protected sessionShort(charge: Charge): string {
    return this.shortDate(dateKeyOf(charge.appointmentStartsAtUtc));
  }

  protected initials(name: string): string {
    const parts = name.trim().split(/\s+/).filter(Boolean);
    return ((parts[0]?.[0] ?? '') + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toUpperCase();
  }

  protected registerPayment(): void {
    const charge = this.charge();
    const value = this.paymentForm.getRawValue();
    if (!charge || this.paymentForm.invalid) {
      this.paymentForm.markAllAsTouched();
      return;
    }
    if (Number(value.amount) > charge.balance) {
      this.errorMessage.set('O pagamento não pode ultrapassar o saldo em aberto.');
      return;
    }
    this.run(
      this.finance.registerPayment(charge.id, {
        amount: Number(value.amount),
        method: value.method,
        paidOn: value.paidOn,
        notes: value.notes.trim() || null,
      }),
      'Pagamento registrado.',
    );
  }

  protected refund(): void {
    const charge = this.charge();
    if (!charge || this.refundReason.invalid || this.refundConfirmed.invalid) {
      this.refundReason.markAsTouched();
      this.refundConfirmed.markAsTouched();
      return;
    }
    this.run(this.finance.refundCharge(charge.id, this.refundReason.value.trim()), 'Estorno registrado.');
  }

  protected cancel(): void {
    const charge = this.charge();
    if (!charge || this.cancelReason.invalid) {
      this.cancelReason.markAsTouched();
      return;
    }
    this.run(this.finance.cancelCharge(charge.id, this.cancelReason.value.trim()), 'Cobrança cancelada.');
  }

  private load(id: string): void {
    this.chargeSubscription?.unsubscribe();
    this.patientSubscription?.unsubscribe();
    this.loading.set(true);
    this.errorMessage.set(null);
    this.charge.set(null);
    this.patientCharges.set(null);
    this.chargeSubscription = this.finance.getCharge(id).subscribe({
      next: (charge) => this.apply(charge),
      error: (error: unknown) => {
        this.loading.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }

  /** Cobranças do paciente para o card lateral; sem elas o card mostra só o paciente. */
  private loadPatientCharges(patientId: string): void {
    this.patientSubscription?.unsubscribe();
    this.patientSubscription = this.finance.listCharges({ patientId, page: 1, pageSize: PATIENT_CHARGES_PAGE }).subscribe({
      next: (result) => this.patientCharges.set(result),
      error: () => this.patientCharges.set(null),
    });
  }

  private run(request: Observable<Charge>, successMessage: string): void {
    this.busy.set(true);
    this.errorMessage.set(null);
    request.subscribe({
      next: (charge) => {
        this.apply(charge);
        this.snackBar.open(successMessage, 'Fechar', { duration: 4000 });
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }

  private apply(charge: Charge): void {
    this.charge.set(charge);
    this.loading.set(false);
    this.busy.set(false);
    this.refundReason.reset();
    this.refundConfirmed.reset();
    this.cancelReason.reset();
    this.paymentForm.reset({ amount: charge.balance, method: 'Pix', paidOn: todayKey(), notes: '' });
    this.paymentForm.controls.amount.setValidators([Validators.required, Validators.min(0.01), Validators.max(charge.balance)]);
    this.paymentForm.controls.amount.updateValueAndValidity();
    this.loadPatientCharges(charge.patientId);
  }
}
