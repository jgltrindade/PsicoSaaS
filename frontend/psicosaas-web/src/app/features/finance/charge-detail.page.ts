import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormControl, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';

import { toApiError } from '../../core/http/api-error';
import { dateKeyOf, formatDateKey, timeOf, todayKey } from '../../core/time/sao-paulo-time';
import { DateOnlyPipe, PhonePipe } from '../../shared/format.pipes';
import { CHARGE_STATUS_LABELS, Charge, PAYMENT_METHOD_LABELS, PaymentMethod, isOpenCharge } from './finance.models';
import { FinanceService } from './finance.service';
import { WhatsAppReminderComponent } from './whatsapp-reminder.component';

type ReasonAction = 'cancel' | 'refund';

@Component({
  selector: 'app-charge-detail-page',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    CurrencyPipe,
    DateOnlyPipe,
    PhonePipe,
    MatCardModule,
    MatButtonModule,
    MatIconModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatProgressBarModule,
    WhatsAppReminderComponent,
  ],
  templateUrl: './charge-detail.page.html',
  styleUrl: './charge-detail.page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ChargeDetailPage implements OnInit {
  private readonly finance = inject(FinanceService);
  private readonly snackBar = inject(MatSnackBar);

  /** Parâmetro de rota (withComponentInputBinding). */
  readonly id = input.required<string>();

  protected readonly statusLabels = CHARGE_STATUS_LABELS;
  protected readonly methodLabels = PAYMENT_METHOD_LABELS;
  protected readonly methods = Object.entries(PAYMENT_METHOD_LABELS) as [PaymentMethod, string][];
  protected readonly today = todayKey();

  protected readonly charge = signal<Charge | null>(null);
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly reasonAction = signal<ReasonAction | null>(null);

  protected readonly isOpen = computed(() => {
    const charge = this.charge();
    return !!charge && isOpenCharge(charge.status);
  });
  protected readonly canCancel = computed(() => this.isOpen() && this.charge()!.paidAmount === 0);
  protected readonly canRefund = computed(() => {
    const charge = this.charge();
    return !!charge && charge.paidAmount > 0 && charge.status !== 'Refunded' && charge.status !== 'Cancelled';
  });
  protected readonly appointmentLabel = computed(() => {
    const charge = this.charge();
    return charge
      ? `${formatDateKey(dateKeyOf(charge.appointmentStartsAtUtc), { day: '2-digit', month: '2-digit', year: 'numeric' })} às ${timeOf(charge.appointmentStartsAtUtc)}`
      : '';
  });

  protected readonly paymentForm = inject(NonNullableFormBuilder).group({
    amount: [0, [Validators.required, Validators.min(0.01)]],
    method: ['Pix' as PaymentMethod, Validators.required],
    paidOn: [todayKey(), Validators.required],
    notes: ['', Validators.maxLength(300)],
  });
  protected readonly reason = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.minLength(3)] });

  ngOnInit(): void {
    this.finance.getCharge(this.id()).subscribe({
      next: (charge) => this.apply(charge),
      error: (error: unknown) => {
        this.loading.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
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

  protected confirmReason(): void {
    const charge = this.charge();
    const action = this.reasonAction();
    if (!charge || !action || this.reason.invalid) {
      this.reason.markAsTouched();
      return;
    }
    const request = action === 'cancel' ? this.finance.cancelCharge(charge.id, this.reason.value) : this.finance.refundCharge(charge.id, this.reason.value);
    this.run(request, action === 'cancel' ? 'Cobrança cancelada.' : 'Estorno registrado.');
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
    this.reasonAction.set(null);
    this.reason.reset();
    this.paymentForm.reset({ amount: charge.balance, method: 'Pix', paidOn: todayKey(), notes: '' });
    this.paymentForm.controls.amount.setValidators([Validators.required, Validators.min(0.01), Validators.max(charge.balance)]);
    this.paymentForm.controls.amount.updateValueAndValidity();
  }
}
