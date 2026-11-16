import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { MatCardModule } from '@angular/material/card';

import { AuthService } from '../../core/auth/auth.service';
import { ORGANIZATION_TYPE_LABELS, formatRoles } from '../../shared/labels';

/**
 * Página inicial. Por enquanto mostra a sessão ativa; os indicadores (consultas do dia,
 * pacientes, financeiro) entram à medida que os módulos forem implementados.
 */
@Component({
  selector: 'app-dashboard-page',
  imports: [MatCardModule],
  template: `
    @if (session(); as current) {
      <h1 class="page-title">Olá, {{ firstName() }}</h1>

      <mat-card appearance="outlined" class="session-card">
        <mat-card-header>
          <mat-card-title>{{ current.activeOrganization.name }}</mat-card-title>
          <mat-card-subtitle>{{ organizationType() }}</mat-card-subtitle>
        </mat-card-header>
        <mat-card-content>
          <p><strong>Seus papéis nesta organização:</strong> {{ roles() }}</p>
          <p class="session-card__note">
            Os indicadores do painel serão exibidos aqui conforme os módulos de agenda, pacientes e
            financeiro forem implementados.
          </p>
        </mat-card-content>
      </mat-card>
    }
  `,
  styles: `
    .page-title {
      margin: 0 0 16px;
      font: var(--mat-sys-headline-small);
    }
    .session-card {
      max-width: 640px;
    }
    .session-card__note {
      color: var(--mat-sys-on-surface-variant);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardPage {
  private readonly auth = inject(AuthService);

  protected readonly session = this.auth.session;
  protected readonly firstName = computed(() => this.session()?.user.fullName.split(' ')[0] ?? '');
  protected readonly roles = computed(() => formatRoles(this.session()?.activeOrganization.roles ?? []));
  protected readonly organizationType = computed(() => {
    const type = this.session()?.activeOrganization.type;
    return type ? ORGANIZATION_TYPE_LABELS[type] : '';
  });
}
