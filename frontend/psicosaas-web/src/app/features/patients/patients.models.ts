export type PatientStatus = 'Active' | 'Inactive';

export interface Professional {
  userId: string;
  fullName: string;
}

export interface PatientListItem {
  id: string;
  fullName: string;
  phone: string;
  email: string | null;
  status: PatientStatus;
  professionals: Professional[];
}

export interface PatientDetail {
  id: string;
  fullName: string;
  birthDate: string | null;
  phone: string;
  email: string | null;
  cpf: string | null;
  emergencyContactName: string | null;
  emergencyContactPhone: string | null;
  administrativeNotes: string | null;
  status: PatientStatus;
  createdAtUtc: string;
  updatedAtUtc: string;
  professionals: Professional[];
  /** canAccessClinical: psicólogo com vínculo ativo (prontuário e áudio). */
  permissions: { canEdit: boolean; canManageAssignments: boolean; canAccessClinical: boolean };
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface PatientListQuery {
  search?: string;
  status?: PatientStatus | null;
  page: number;
  pageSize: number;
}

/** Campos enviados no cadastro/edição; datas no formato yyyy-MM-dd. */
export interface PatientFormValue {
  fullName: string;
  birthDate: string | null;
  phone: string;
  email: string | null;
  cpf: string | null;
  emergencyContactName: string | null;
  emergencyContactPhone: string | null;
  administrativeNotes: string | null;
  status: PatientStatus;
  professionalUserIds: string[];
}
