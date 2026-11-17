import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTableModule } from '@angular/material/table';
import { forkJoin } from 'rxjs';

import { AuthService } from '../../core/auth/auth.service';
import { toApiError } from '../../core/http/api-error';
import { formatDateKey, dateKeyOf } from '../../core/time/sao-paulo-time';
import { formatRoles } from '../../shared/labels';
import { MemberDialogComponent, MemberDialogData, MemberDialogResult } from './member-dialog.component';
import { Invitation, TeamMember, TeamService } from './team.service';

@Component({
  selector: 'app-team-page',
  imports: [MatTableModule, MatButtonModule, MatIconModule, MatMenuModule, MatProgressBarModule],
  template: `
    <header class="page-header">
      <div>
        <h1 class="page-header__title">Equipe</h1>
        <p class="page-header__subtitle">Membros, papéis e acesso à organização.</p>
      </div>
      <button mat-flat-button type="button" (click)="openDialog()"><mat-icon>person_add</mat-icon> Convidar membro</button>
    </header>

    @if (errorMessage(); as message) {
      <p class="page-error" role="alert">{{ message }}</p>
    }

    <div class="table-container">
      @if (loading()) {
        <mat-progress-bar mode="indeterminate" aria-label="Carregando equipe" />
      }
      <table mat-table [dataSource]="members()" aria-label="Membros da equipe">
        <ng-container matColumnDef="fullName">
          <th mat-header-cell *matHeaderCellDef>Nome</th>
          <td mat-cell *matCellDef="let member">
            {{ member.fullName }}
            @if (member.isCurrentUser) {
              <span class="muted">(você)</span>
            }
          </td>
        </ng-container>
        <ng-container matColumnDef="email">
          <th mat-header-cell *matHeaderCellDef>E-mail</th>
          <td mat-cell *matCellDef="let member">{{ member.email }}</td>
        </ng-container>
        <ng-container matColumnDef="roles">
          <th mat-header-cell *matHeaderCellDef>Papéis</th>
          <td mat-cell *matCellDef="let member">{{ rolesOf(member) }}</td>
        </ng-container>
        <ng-container matColumnDef="status">
          <th mat-header-cell *matHeaderCellDef>Situação</th>
          <td mat-cell *matCellDef="let member">
            <span class="status-badge" [class.status-badge--inactive]="!member.isActive">
              {{ member.isActive ? 'Ativo' : 'Inativo' }}
            </span>
          </td>
        </ng-container>
        <ng-container matColumnDef="actions">
          <th mat-header-cell *matHeaderCellDef><span class="visually-hidden">Ações</span></th>
          <td mat-cell *matCellDef="let member" class="actions-cell">
            <button mat-icon-button type="button" [matMenuTriggerFor]="menu" [attr.aria-label]="'Ações para ' + member.fullName">
              <mat-icon>more_vert</mat-icon>
            </button>
            <mat-menu #menu="matMenu">
              <button mat-menu-item type="button" (click)="openDialog(member)"><mat-icon>badge</mat-icon> Editar papéis</button>
              @if (!member.isCurrentUser) {
                <button mat-menu-item type="button" (click)="setActive(member, !member.isActive)">
                  <mat-icon>{{ member.isActive ? 'person_off' : 'person' }}</mat-icon>
                  {{ member.isActive ? 'Desativar acesso' : 'Reativar acesso' }}
                </button>
              }
            </mat-menu>
          </td>
        </ng-container>

        <tr mat-header-row *matHeaderRowDef="columns"></tr>
        <tr mat-row *matRowDef="let row; columns: columns"></tr>
      </table>
    </div>

    @if (invitations().length > 0) {
      <section class="invitations" aria-labelledby="invitations-title">
        <h2 id="invitations-title" class="invitations__title">Convites aguardando aceite</h2>
        <ul class="invitations__list" data-testid="invitations">
          @for (invitation of invitations(); track invitation.id) {
            <li class="invitations__item">
              <div>
                <strong>{{ invitation.fullName }}</strong> · {{ invitation.email }}
                <div class="muted">
                  {{ rolesOf(invitation) }} ·
                  @if (invitation.status === 'Expired') {
                    <span class="status-badge status-badge--inactive">Expirado</span>
                  } @else {
                    válido até {{ expiry(invitation) }}
                  }
                </div>
              </div>
              <button mat-button type="button" (click)="revoke(invitation)" [attr.aria-label]="'Cancelar convite de ' + invitation.email">
                Cancelar convite
              </button>
            </li>
          }
        </ul>
        <p class="muted">Para reenviar, convide o mesmo e-mail de novo: o link anterior deixa de valer.</p>
      </section>
    }
  `,
  styles: `
    .table-container {
      overflow-x: auto;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: var(--app-radius);
    }
    table {
      width: 100%;
    }
    .actions-cell {
      text-align: right;
    }
    .muted {
      color: var(--mat-sys-on-surface-variant);
    }
    .invitations {
      margin-top: 24px;
    }
    .invitations__title {
      margin: 0 0 8px;
      font: var(--mat-sys-title-medium);
    }
    .invitations__list {
      list-style: none;
      margin: 0 0 8px;
      padding: 0;
    }
    .invitations__item {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      align-items: center;
      gap: 8px;
      padding: 8px 0;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TeamPage implements OnInit {
  private readonly team = inject(TeamService);
  private readonly auth = inject(AuthService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly columns = ['fullName', 'email', 'roles', 'status', 'actions'];
  protected readonly members = signal<TeamMember[]>([]);
  protected readonly invitations = signal<Invitation[]>([]);
  protected readonly loading = signal(true);
  protected readonly errorMessage = signal<string | null>(null);
  private readonly canGrantOwner = computed(() => this.auth.hasAnyRole('Owner'));

  ngOnInit(): void {
    this.load();
  }

  protected rolesOf(item: { roles: TeamMember['roles'] }): string {
    return formatRoles(item.roles);
  }

  protected expiry(invitation: Invitation): string {
    return formatDateKey(dateKeyOf(invitation.expiresAtUtc), { day: '2-digit', month: '2-digit', year: 'numeric' });
  }

  protected revoke(invitation: Invitation): void {
    this.team.revokeInvitation(invitation.id).subscribe({
      next: () => {
        this.snackBar.open('Convite cancelado. O link deixou de valer.', 'Fechar', { duration: 4000 });
        this.load();
      },
      error: (error: unknown) => this.snackBar.open(toApiError(error).userMessage, 'Fechar', { duration: 6000 }),
    });
  }

  protected openDialog(member?: TeamMember): void {
    const data: MemberDialogData = { member, canGrantOwner: this.canGrantOwner() };
    this.dialog
      .open<MemberDialogComponent, MemberDialogData, MemberDialogResult>(MemberDialogComponent, { data, autoFocus: 'first-tabbable' })
      .afterClosed()
      .subscribe((saved) => {
        if (saved) {
          this.snackBar.open(member ? 'Papéis atualizados.' : `Convite enviado para ${saved.fullName}. A pessoa entra na equipe ao aceitar.`, 'Fechar', { duration: 5000 });
          this.load();
        }
      });
  }

  protected setActive(member: TeamMember, isActive: boolean): void {
    this.team.setActive(member.membershipId, isActive).subscribe({
      next: () => {
        this.snackBar.open(isActive ? 'Acesso reativado.' : 'Acesso desativado.', 'Fechar', { duration: 4000 });
        this.load();
      },
      error: (error: unknown) => this.snackBar.open(toApiError(error).userMessage, 'Fechar', { duration: 6000 }),
    });
  }

  private load(): void {
    this.loading.set(true);
    forkJoin({ members: this.team.list(), invitations: this.team.listInvitations() }).subscribe({
      next: ({ members, invitations }) => {
        this.members.set(members);
        this.invitations.set(invitations);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loading.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }
}
