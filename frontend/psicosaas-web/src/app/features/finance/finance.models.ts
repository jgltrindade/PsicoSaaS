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
}

export interface ChargeListQuery {
  status?: ChargeStatus | null;
  patientId?: string | null;
  dueFrom?: string | null;
  dueTo?: string | null;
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

/** Cobranças que ainda aceitam pagamento. */
export function isOpenCharge(status: ChargeStatus): boolean {
  return status === 'Pending' || status === 'PartiallyPaid' || status === 'Overdue';
}
