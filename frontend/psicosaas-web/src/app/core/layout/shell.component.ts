import { BreakpointObserver, Breakpoints } from '@angular/cdk/layout';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatListModule } from '@angular/material/list';
import { MatMenuModule } from '@angular/material/menu';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { map } from 'rxjs';

import { OrganizationRole } from '../auth/auth.models';
import { AuthService } from '../auth/auth.service';
import { toApiError } from '../http/api-error';
import { formatRoles } from '../../shared/labels';

interface NavItem {
  label: string;
  icon: string;
  link: string;
  exact: boolean;
  /** Papéis que veem o item; ausente = todos os membros. */
  roles?: OrganizationRole[];
}

const NAV_ITEMS: readonly NavItem[] = [
  { label: 'Início', icon: 'home', link: '/', exact: true },
  { label: 'Agenda', icon: 'calendar_month', link: '/agenda', exact: false },
  { label: 'Pacientes', icon: 'group', link: '/pacientes', exact: false },
  { label: 'Financeiro', icon: 'payments', link: '/financeiro', exact: false, roles: ['Owner', 'ClinicAdmin', 'Financial'] },
  { label: 'Equipe', icon: 'badge', link: '/equipe', exact: false, roles: ['Owner', 'ClinicAdmin'] },
  { label: 'Configurações', icon: 'settings', link: '/configuracoes', exact: false, roles: ['Owner', 'ClinicAdmin'] },
  { label: 'Auditoria', icon: 'policy', link: '/auditoria', exact: false, roles: ['Owner', 'ClinicAdmin'] },
];

/** Preferência local de cada navegador (não é dado do usuário nem vai para a API). */
export const SIDENAV_COLLAPSED_KEY = 'psicosaas.sidenav.collapsed';

function readCollapsedPreference(): boolean {
  try {
    return localStorage.getItem(SIDENAV_COLLAPSED_KEY) === 'true';
  } catch {
    return false; // armazenamento bloqueado (modo privado, política do navegador)
  }
}

function storeCollapsedPreference(collapsed: boolean): void {
  try {
    localStorage.setItem(SIDENAV_COLLAPSED_KEY, String(collapsed));
  } catch {
    // Sem armazenamento: a preferência vale só nesta sessão da página.
  }
}

@Component({
  selector: 'app-shell',
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    MatToolbarModule,
    MatSidenavModule,
    MatListModule,
    MatIconModule,
    MatButtonModule,
    MatMenuModule,
    MatDividerModule,
    MatTooltipModule,
  ],
  templateUrl: './shell.component.html',
  styleUrl: './shell.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ShellComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly isHandset = toSignal(
    inject(BreakpointObserver)
      .observe(Breakpoints.Handset)
      .pipe(map((result) => result.matches)),
    { initialValue: false },
  );

  /** Barra lateral recolhida (preferência do desktop; no celular o menu continua sobreposto). */
  protected readonly collapsed = signal(readCollapsedPreference());
  protected readonly railMode = computed(() => !this.isHandset() && this.collapsed());

  protected readonly session = this.auth.session;
  protected readonly activeOrganization = this.auth.activeOrganization;
  protected readonly otherOrganizations = computed(() => {
    const session = this.session();
    return session ? session.organizations.filter((o) => o.id !== session.activeOrganization.id) : [];
  });
  protected readonly activeRoles = computed(() => formatRoles(this.activeOrganization()?.roles ?? []));
  protected readonly switching = signal(false);

  /** Menu filtrado por papel (apenas UX; a API valida cada acesso). */
  protected readonly navItems = computed(() =>
    NAV_ITEMS.filter((item) => !item.roles || this.auth.hasAnyRole(...item.roles)),
  );

  protected switchOrganization(organizationId: string): void {
    this.switching.set(true);
    this.auth.switchOrganization(organizationId).subscribe({
      next: (session) => {
        this.switching.set(false);
        this.snackBar.open(`Organização ativa: ${session.activeOrganization.name}`, 'Fechar', { duration: 4000 });
        void this.router.navigateByUrl('/');
      },
      error: (error: unknown) => {
        this.switching.set(false);
        this.snackBar.open(toApiError(error).userMessage, 'Fechar', { duration: 6000 });
      },
    });
  }

  protected toggleCollapsed(): void {
    this.collapsed.update((value) => !value);
    storeCollapsedPreference(this.collapsed());
  }

  protected logout(): void {
    void this.auth.logout();
  }

  /** Link "pular para o conteúdo": move o foco sem alterar a URL (o roteador não vê o fragmento). */
  protected skipToContent(event: Event, main: HTMLElement): void {
    event.preventDefault();
    main.focus();
  }
}
