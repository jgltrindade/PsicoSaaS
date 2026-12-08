import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';

import { PhonePipe } from '../../../shared/format.pipes';
import { PatientListItem } from '../patients.models';
import { RHYTHM_LABELS, cardStatus, financeCell, professionalNames, whatsappHref } from './patient-list-format';

/** Iniciais do primeiro e do último nome (ex.: "Mariana de Souza Alves" → "MA"). */
export function initialsOf(fullName: string): string {
  const parts = fullName.trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) {
    return '?';
  }

  const first = parts[0][0];
  const last = parts.length > 1 ? parts[parts.length - 1][0] : '';
  return (first + last).toLocaleUpperCase('pt-BR');
}

/** Tom do avatar estável por nome (mesma pessoa, mesma cor), entre as cores de contêiner do tema. */
export function avatarTone(fullName: string): number {
  let hash = 0;
  for (const char of fullName) {
    hash = (hash * 31 + char.charCodeAt(0)) >>> 0;
  }

  return hash % 3;
}

/**
 * Card da visualização em cards: quem é, a próxima consulta (ou o motivo de atenção) em destaque,
 * etiquetas (ritmo, novo, saldo) e ações. Nenhum dado clínico aparece aqui.
 */
@Component({
  selector: 'app-patient-card',
  imports: [RouterLink, MatButtonModule, PhonePipe],
  template: `
    @let p = patient();
    @let s = status();
    <article class="card" [class.card--dashed]="p.followUp === 'NoProfessional'" [attr.aria-labelledby]="titleId()" data-testid="patient-card">
      <div class="card__head">
        <span
          class="avatar avatar--tone-{{ p.followUp === 'Inactive' || p.followUp === 'NoProfessional' ? 'neutral' : tone(p.fullName) }}"
          aria-hidden="true"
          >{{ initials(p.fullName) }}</span
        >
        <div class="card__who">
          <h3 class="card__name" [id]="titleId()">{{ p.fullName }}</h3>
          <span class="card__line">{{ professionals() || 'Sem psicólogo' }} · {{ p.phone | phone }}</span>
        </div>
      </div>

      <div class="status status--{{ s.tone }}" data-testid="card-status">
        <strong class="status__title">{{ s.title }}</strong>
        <span class="status__detail">{{ s.detail }}</span>
      </div>

      <div class="badges">
        @if (p.rhythm) {
          <span class="badge">{{ rhythmLabels[p.rhythm] }}</span>
        }
        @if (p.isNew) {
          <span class="badge badge--info">Novo</span>
        }
        @if (finance(); as f) {
          @if (f.text !== 'Em dia') {
            <span class="badge" [class.badge--error]="f.overdue" [class.badge--info]="!f.overdue">{{ f.text }}</span>
          }
        }
      </div>

      <div class="card__actions">
        <a mat-flat-button class="action-open" [routerLink]="['/pacientes', p.id]" [attr.aria-label]="'Abrir ' + p.fullName">Abrir</a>
        @switch (secondaryAction()) {
          @case ('schedule') {
            <button mat-stroked-button type="button" (click)="schedule.emit(p)" data-testid="card-schedule">Agendar</button>
          }
          @case ('assign') {
            <a mat-stroked-button [routerLink]="['/pacientes', p.id]" data-testid="card-assign">Vincular psicólogo</a>
          }
          @case ('edit') {
            <a mat-stroked-button [routerLink]="['/pacientes', p.id, 'editar']" data-testid="card-edit">Editar dados</a>
          }
        }
        @if (p.followUp !== 'Inactive') {
          <a
            mat-stroked-button
            [href]="whatsapp()"
            target="_blank"
            rel="noopener noreferrer"
            [attr.aria-label]="'Abrir conversa no WhatsApp com ' + p.fullName"
            data-testid="card-whatsapp"
            >WhatsApp</a
          >
        }
      </div>
    </article>
  `,
  styles: `
    :host {
      display: block;
      height: 100%;
    }
    .card {
      display: flex;
      flex-direction: column;
      gap: 12px;
      height: 100%;
      box-sizing: border-box;
      padding: 16px;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: var(--app-radius);
      background: var(--mat-sys-surface-container-lowest);
    }
    .card--dashed {
      border-style: dashed;
      border-color: var(--mat-sys-outline);
    }
    .card__head {
      display: flex;
      align-items: center;
      gap: 12px;
    }
    .card__who {
      display: flex;
      flex-direction: column;
      min-width: 0;
    }
    .card__name {
      margin: 0;
      font: var(--mat-sys-title-medium);
      overflow-wrap: anywhere;
    }
    .card__line {
      font: var(--mat-sys-body-small);
      color: var(--mat-sys-on-surface-variant);
    }
    .avatar {
      display: inline-flex;
      flex: none;
      align-items: center;
      justify-content: center;
      width: 48px;
      height: 48px;
      border-radius: 50%;
      font: var(--mat-sys-title-medium);
    }
    .avatar--tone-0 {
      background: var(--mat-sys-primary-container);
      color: var(--mat-sys-on-primary-container);
    }
    .avatar--tone-1 {
      background: var(--mat-sys-secondary-container);
      color: var(--mat-sys-on-secondary-container);
    }
    .avatar--tone-2 {
      background: var(--mat-sys-tertiary-container);
      color: var(--mat-sys-on-tertiary-container);
    }
    .avatar--tone-neutral {
      background: var(--mat-sys-surface-container-highest);
      color: var(--mat-sys-on-surface);
    }
    .status {
      display: flex;
      flex-direction: column;
      gap: 2px;
      padding: 10px 12px;
      border-radius: var(--app-radius);
    }
    .status__title {
      font-weight: 500;
    }
    .status__detail {
      font: var(--mat-sys-body-small);
    }
    .status--today {
      background: var(--mat-sys-primary);
      color: var(--mat-sys-on-primary);
    }
    .status--scheduled {
      background: var(--mat-sys-surface-container);
      color: var(--mat-sys-on-surface);
    }
    .status--scheduled .status__detail,
    .status--muted .status__detail {
      color: var(--mat-sys-on-surface-variant);
    }
    .status--warning {
      background: #ffdcc2;
      color: #6e3900;
    }
    .status--error {
      background: var(--mat-sys-error-container);
      color: var(--mat-sys-on-error-container);
    }
    .status--muted {
      background: var(--mat-sys-surface-container-high);
      color: var(--mat-sys-on-surface);
    }
    .badges {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
      min-height: 24px;
    }
    .badge {
      padding: 3px 8px;
      border-radius: 4px;
      background: var(--mat-sys-surface-container-highest);
      color: var(--mat-sys-on-surface);
      font: var(--mat-sys-label-medium);
    }
    .badge--info {
      background: var(--mat-sys-primary-container);
      color: var(--mat-sys-on-primary-container);
    }
    .badge--error {
      background: var(--mat-sys-error-container);
      color: var(--mat-sys-on-error-container);
    }
    .card__actions {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
      margin-top: auto;
    }
    .card__actions > * {
      flex: 1 1 auto;
    }
    .action-open {
      --mat-button-filled-container-color: var(--mat-sys-secondary-container);
      --mat-button-filled-label-text-color: var(--mat-sys-on-secondary-container);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PatientCardComponent {
  readonly patient = input.required<PatientListItem>();
  /** Instante de referência para "Hoje", "Amanhã" e "há N dias". */
  readonly now = input.required<Date>();
  readonly canSchedule = input(false);
  readonly canManageAssignments = input(false);
  readonly canEdit = input(false);
  readonly schedule = output<PatientListItem>();

  protected readonly rhythmLabels = RHYTHM_LABELS;
  protected readonly initials = initialsOf;
  protected readonly tone = avatarTone;
  protected readonly titleId = computed(() => `patient-card-${this.patient().id}`);
  protected readonly status = computed(() => cardStatus(this.patient(), this.now()));
  protected readonly finance = computed(() => financeCell(this.patient().balance));
  protected readonly professionals = computed(() => professionalNames(this.patient()));
  protected readonly whatsapp = computed(() => whatsappHref(this.patient().phone));

  /** Ação ao lado de "Abrir", conforme a situação e o papel. */
  protected readonly secondaryAction = computed<'schedule' | 'assign' | 'edit' | null>(() => {
    switch (this.patient().followUp) {
      case 'NoProfessional':
        return this.canManageAssignments() ? 'assign' : null;
      case 'Inactive':
        return this.canEdit() ? 'edit' : null;
      default:
        return this.canSchedule() ? 'schedule' : null;
    }
  });
}
