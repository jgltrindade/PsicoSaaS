export type ClinicalRecordStatus = 'Draft' | 'Finalized';

export interface ClinicalRecordSummary {
  id: string;
  appointmentId: string | null;
  appointmentStartsAtUtc: string | null;
  authorUserId: string;
  authorName: string;
  status: ClinicalRecordStatus;
  createdAtUtc: string;
  finalizedAtUtc: string | null;
  addendaCount: number;
}

export interface ClinicalAddendum {
  id: string;
  authorName: string;
  content: string;
  reason: string;
  createdAtUtc: string;
}

export interface ClinicalRecord {
  id: string;
  patientId: string;
  patientName: string;
  appointmentId: string | null;
  authorUserId: string;
  authorName: string;
  status: ClinicalRecordStatus;
  content: string;
  createdAtUtc: string;
  updatedAtUtc: string;
  finalizedAtUtc: string | null;
  addenda: ClinicalAddendum[];
  permissions: { canEdit: boolean; canFinalize: boolean; canAddAddendum: boolean };
}

export interface AudioRecording {
  id: string;
  appointmentId: string;
  authorName: string;
  contentType: string;
  sizeBytes: number;
  durationSeconds: number | null;
  consentConfirmedAtUtc: string;
  createdAtUtc: string;
  canDelete: boolean;
}

export const CLINICAL_STATUS_LABELS: Readonly<Record<ClinicalRecordStatus, string>> = {
  Draft: 'Rascunho',
  Finalized: 'Finalizado',
};

/** Limites espelhados da API. */
export const CLINICAL_CONTENT_MAX_LENGTH = 50_000;
export const AUDIO_MAX_SIZE_BYTES = 25 * 1024 * 1024;
