import { OrganizationRole, OrganizationType } from '../core/auth/auth.models';

export const ROLE_LABELS: Readonly<Record<OrganizationRole, string>> = {
  Owner: 'Proprietário(a)',
  ClinicAdmin: 'Administração',
  Psychologist: 'Psicólogo(a)',
  Receptionist: 'Recepção',
  Financial: 'Financeiro',
};

export const ORGANIZATION_TYPE_LABELS: Readonly<Record<OrganizationType, string>> = {
  Individual: 'Consultório individual',
  Clinic: 'Clínica',
};

export const ALL_ROLES: readonly OrganizationRole[] = ['Owner', 'ClinicAdmin', 'Psychologist', 'Receptionist', 'Financial'];

export const PATIENT_STATUS_LABELS: Readonly<Record<'Active' | 'Inactive', string>> = {
  Active: 'Ativo',
  Inactive: 'Inativo',
};

export function formatRoles(roles: readonly OrganizationRole[]): string {
  return roles.map((role) => ROLE_LABELS[role]).join(', ');
}
