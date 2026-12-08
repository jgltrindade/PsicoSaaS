export type ChargeStatus = 'Pending' | 'PartiallyPaid' | 'Paid' | 'Overdue' | 'Cancelled' | 'Refunded';
export type PaymentMethod = 'Pix' | 'Cash' | 'CreditCard' | 'DebitCard' | 'BankTransfer' | 'Other';

export interface Payment {
  id: string;
  amount: number;
  method: PaymentMethod;
  paidOn: string;
  notes: string | null;
  recordedByName: string;
  createdAtUtc: string;
}

export interface Charge {
  id: string;
  appointmentId: string;
  appointmentStartsAtUtc: string;
  patientId: string;
  patientName: string;
  patientPhone: string;
  professionalName: string;
  amount: number;
  paidAmount: number;
  balance: number;
  dueDate: string;
  description: string;
  status: ChargeStatus;
  statusReason: string | null;
  createdAtUtc: string;
  payments: Payment[];
}

export interface FinanceSummary {
  from: string;
  to: string;
  receivedInPeriod: number;
  billedInPeriod: number;
  openBalance: number;
  overdueBalance: number;
  openCharges: number;
  overdueCharges: number;
  receivedByMethod: { method: PaymentMethod; amount: number }[];
  /** Pacientes distintos com cobrança em aberto. */
  openPatients: number;
  /** Saldo em aberto por dias de atraso. */
  aging: OpenBalanceAging;
}

export interface AgingBucket {
  balance: number;
  charges: number;
}

export interface OpenBalanceAging {
  notDue: AgingBucket;
  late1To7: AgingBucket;
  late8To30: AgingBucket;
  late31Plus: AgingBucket;
}

/** Recebido (pela data do pagamento) e faturado (pelo vencimento) de um mês. */
export interface MonthlyTotals {
  /** Primeiro dia do mês (yyyy-MM-dd). */
  month: string;
  received: number;
  billed: number;
}

export interface PaymentListItem {
  id: string;
  chargeId: string;
  patientId: string;
  patientName: string;
  professionalName: string;
  amount: number;
  method: PaymentMethod;
  paidOn: string;
  chargeStatus: ChargeStatus;
  chargeBalance: number;
}

export interface PaymentListQuery {
  from?: string | null;
  to?: string | null;
  professionalUserId?: string | null;
  search?: string | null;
  page: number;
  pageSize: number;
}

export type ChargeSort = 'DueDateDesc' | 'DueDateAsc';

export interface ChargeListQuery {
  status?: ChargeStatus | null;
  patientId?: string | null;
  dueFrom?: string | null;
  dueTo?: string | null;
  /** Somente cobranças com saldo (pendentes, parciais e vencidas). */
  open?: boolean | null;
  professionalUserId?: string | null;
  /** Parte do nome do paciente. */
  search?: string | null;
  sort?: ChargeSort | null;
  page: number;
  pageSize: number;
}

export const CHARGE_STATUS_LABELS: Readonly<Record<ChargeStatus, string>> = {
  Pending: 'Pendente',
  PartiallyPaid: 'Parcialmente paga',
  Paid: 'Paga',
  Overdue: 'Vencida',
  Cancelled: 'Cancelada',
  Refunded: 'Estornada',
};

export const PAYMENT_METHOD_LABELS: Readonly<Record<PaymentMethod, string>> = {
  Pix: 'PIX',
  Cash: 'Dinheiro',
  CreditCard: 'Cartão de crédito',
  DebitCard: 'Cartão de débito',
  BankTransfer: 'Transferência',
  Other: 'Outro',
};

/** Rótulos curtos para legendas compactas. */
export const PAYMENT_METHOD_SHORT_LABELS: Readonly<Record<PaymentMethod, string>> = {
  Pix: 'PIX',
  Cash: 'Dinheiro',
  CreditCard: 'Crédito',
  DebitCard: 'Débito',
  BankTransfer: 'Transf.',
  Other: 'Outro',
};

/** Cobranças que ainda aceitam pagamento. */
export function isOpenCharge(status: ChargeStatus): boolean {
  return status === 'Pending' || status === 'PartiallyPaid' || status === 'Overdue';
}
