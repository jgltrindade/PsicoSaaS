export type WhatsAppProvider = 'Demo' | 'MetaCloud';
export type WhatsAppMessageStatus = 'Simulated' | 'Submitted' | 'Failed';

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
};

export const WHATSAPP_PROVIDER_LABELS: Readonly<Record<WhatsAppProvider, string>> = {
  Demo: 'Demonstração (sem envio automático)',
  MetaCloud: 'WhatsApp Cloud API (Meta)',
};
