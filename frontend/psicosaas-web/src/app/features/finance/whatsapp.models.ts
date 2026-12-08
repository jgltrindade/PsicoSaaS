import { toApiError } from '../../core/http/api-error';

export type WhatsAppProvider = 'Demo' | 'MetaCloud';
export type WhatsAppMessageStatus = 'Simulated' | 'Submitted' | 'Failed' | 'Discarded';

/** Lembretes que o sistema não enviou ao paciente (podem ser descartados). */
export function canDiscardWhatsAppMessage(message: Pick<WhatsAppMessage, 'status'>): boolean {
  return message.status === 'Simulated' || message.status === 'Failed';
}

export interface WhatsAppMessage {
  id: string;
  patientId: string;
  patientName: string;
  chargeId: string | null;
  toPhone: string;
  provider: WhatsAppProvider;
  kind: 'ChargeReminder';
  status: WhatsAppMessageStatus;
  body: string;
  /** Somente no modo Demo: link para abrir o WhatsApp e enviar manualmente. */
  waMeLink: string | null;
  providerMessageId: string | null;
  error: string | null;
  createdByName: string;
  createdAtUtc: string;
  sentAtUtc: string | null;
}

/** Rótulos explícitos: o modo usado precisa ficar visível (Demo/Simulada ou Meta/Enviada ao provedor). */
export const WHATSAPP_STATUS_LABELS: Readonly<Record<WhatsAppMessageStatus, string>> = {
  Simulated: 'Simulada (modo demonstração)',
  Submitted: 'Enviada ao provedor',
  Failed: 'Falhou',
  Discarded: 'Descartada',
};

export const WHATSAPP_PROVIDER_LABELS: Readonly<Record<WhatsAppProvider, string>> = {
  Demo: 'Demonstração (sem envio automático)',
  MetaCloud: 'WhatsApp Cloud API (Meta)',
};

/** A API recusa um lembrete igual a outro gerado nas últimas 24 horas. */
export function isDuplicateReminder(error: unknown): boolean {
  return toApiError(error).code === 'whatsapp.reminder-duplicated';
}
