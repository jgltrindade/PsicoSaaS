import { Routes } from '@angular/router';

import { authGuard, guestGuard } from './core/auth/auth.guards';
import { roleGuard } from './core/auth/role.guard';

export const routes: Routes = [
  {
    // Apresentação pública: abre com ou sem sessão.
    path: 'conheca',
    title: 'PsicoSaaS | Gestão para psicólogos e clínicas',
    loadComponent: () => import('./features/landing/landing.page').then((m) => m.LandingPage),
  },
  {
    path: 'login',
    canActivate: [guestGuard],
    title: 'Entrar | PsicoSaaS',
    loadComponent: () => import('./features/auth/login/login.page').then((m) => m.LoginPage),
  },
  {
    path: 'cadastro',
    canActivate: [guestGuard],
    title: 'Criar organização | PsicoSaaS',
    loadComponent: () =>
      import('./features/auth/register/register-organization.page').then((m) => m.RegisterOrganizationPage),
  },
  {
    // Sem guarda: funciona logado ou não (ao aceitar, a sessão passa para a conta convidada).
    path: 'convite',
    title: 'Convite | PsicoSaaS',
    loadComponent: () =>
      import('./features/auth/accept-invitation/accept-invitation.page').then((m) => m.AcceptInvitationPage),
  },
  {
    path: 'esqueci-senha',
    canActivate: [guestGuard],
    title: 'Recuperar senha | PsicoSaaS',
    loadComponent: () => import('./features/auth/forgot-password/forgot-password.page').then((m) => m.ForgotPasswordPage),
  },
  {
    path: 'redefinir-senha',
    canActivate: [guestGuard],
    title: 'Definir nova senha | PsicoSaaS',
    loadComponent: () => import('./features/auth/reset-password/reset-password.page').then((m) => m.ResetPasswordPage),
  },
  {
    path: '',
    canActivate: [authGuard],
    loadComponent: () => import('./core/layout/shell.component').then((m) => m.ShellComponent),
    children: [
      {
        path: '',
        title: 'Início | PsicoSaaS',
        loadComponent: () => import('./features/dashboard/dashboard.page').then((m) => m.DashboardPage),
      },
      {
        path: 'agenda',
        title: 'Agenda | PsicoSaaS',
        loadComponent: () => import('./features/agenda/agenda.page').then((m) => m.AgendaPage),
      },
      {
        path: 'atendimentos/:appointmentId',
        title: 'Atendimento | PsicoSaaS',
        canActivate: [roleGuard('Psychologist')],
        loadComponent: () => import('./features/clinical/encounter.page').then((m) => m.EncounterPage),
      },
      {
        path: 'pacientes',
        title: 'Pacientes | PsicoSaaS',
        loadComponent: () => import('./features/patients/patient-list/patient-list.page').then((m) => m.PatientListPage),
      },
      {
        path: 'pacientes/novo',
        title: 'Novo paciente | PsicoSaaS',
        canActivate: [roleGuard('Owner', 'ClinicAdmin', 'Receptionist', 'Psychologist')],
        loadComponent: () => import('./features/patients/patient-editor/patient-editor.page').then((m) => m.PatientEditorPage),
      },
      {
        path: 'pacientes/:id',
        title: 'Paciente | PsicoSaaS',
        loadComponent: () => import('./features/patients/patient-detail/patient-detail.page').then((m) => m.PatientDetailPage),
      },
      {
        path: 'pacientes/:id/editar',
        title: 'Editar paciente | PsicoSaaS',
        canActivate: [roleGuard('Owner', 'ClinicAdmin', 'Receptionist', 'Psychologist')],
        loadComponent: () => import('./features/patients/patient-editor/patient-editor.page').then((m) => m.PatientEditorPage),
      },
      {
        path: 'financeiro',
        title: 'Financeiro | PsicoSaaS',
        canActivate: [roleGuard('Owner', 'ClinicAdmin', 'Financial')],
        loadComponent: () => import('./features/finance/finance.page').then((m) => m.FinancePage),
      },
      {
        path: 'financeiro/cobrancas/:id',
        title: 'Cobrança | PsicoSaaS',
        canActivate: [roleGuard('Owner', 'ClinicAdmin', 'Financial')],
        loadComponent: () => import('./features/finance/charge-detail.page').then((m) => m.ChargeDetailPage),
      },
      {
        path: 'financeiro/mensagens',
        title: 'Mensagens de WhatsApp | PsicoSaaS',
        canActivate: [roleGuard('Owner', 'ClinicAdmin', 'Financial')],
        loadComponent: () => import('./features/finance/whatsapp-history.page').then((m) => m.WhatsAppHistoryPage),
      },
      {
        path: 'configuracoes',
        title: 'Configurações | PsicoSaaS',
        canActivate: [roleGuard('Owner', 'ClinicAdmin')],
        loadComponent: () => import('./features/settings/settings.page').then((m) => m.SettingsPage),
      },
      {
        path: 'conta',
        title: 'Minha conta | PsicoSaaS',
        loadComponent: () => import('./features/account/account.page').then((m) => m.AccountPage),
      },
      {
        path: 'auditoria',
        title: 'Auditoria | PsicoSaaS',
        canActivate: [roleGuard('Owner', 'ClinicAdmin')],
        loadComponent: () => import('./features/audit/audit.page').then((m) => m.AuditPage),
      },
      {
        path: 'equipe',
        title: 'Equipe | PsicoSaaS',
        canActivate: [roleGuard('Owner', 'ClinicAdmin')],
        loadComponent: () => import('./features/team/team.page').then((m) => m.TeamPage),
      },
    ],
  },
  { path: '**', redirectTo: '' },
];
