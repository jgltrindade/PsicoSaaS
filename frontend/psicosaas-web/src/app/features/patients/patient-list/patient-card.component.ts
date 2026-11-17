import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatTooltipModule } from '@angular/material/tooltip';
import { RouterLink } from '@angular/router';

import { digitsOnly } from '../../../shared/brazilian-formats';
import { PhonePipe } from '../../../shared/format.pipes';
import { PATIENT_STATUS_LABELS } from '../../../shared/labels';
import { PatientListItem } from '../patients.models';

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
 * Cartão de paciente da visualização em cards: identificação, situação, contato e psicólogos vinculados.
 * Sem foto (o cadastro não tem): o avatar mostra as iniciais. Nenhum dado clínico aparece aqui.
 */
@Component({
  selector: 'app-patient-card',
  imports: [RouterLink, MatButtonModule, MatIconModule, MatMenuModule, MatTooltipModule, PhonePipe],
  template: `
    @let p = patient();
    <article class="card" [attr.aria-labelledby]="titleId()" data-testid="patient-card">
      <div class="card__top">
        <span class="avatar avatar--tone-{{ tone(p.fullName) }}" aria-hidden="true">{{ initials(p.fullName) }}</span>
        <button mat-icon-button type="button" [matMenuTriggerFor]="actions" [attr.aria-label]="'Ações para ' + p.fullName">
          <mat-icon>more_horiz</mat-icon>
        </button>
        <mat-menu #actions="matMenu" xPosition="before">
          <a mat-menu-item [routerLink]="['/pacientes', p.id]">
            <mat-icon>visibility</mat-icon>
            <span>Abrir ficha</span>
          </a>
          @if (canEdit()) {
            <a mat-menu-item [routerLink]="['/pacientes', p.id, 'editar']" data-testid="card-edit">
              <mat-icon>edit</mat-icon>
              <span>Editar dados</span>
            </a>
          }
        </mat-menu>
      </div>

      <h2 class="card__name" [id]="titleId()">
        <a [routerLink]="['/pacientes', p.id]">{{ p.fullName }}</a>
      </h2>
      <span class="status-badge card__status" [class.status-badge--inactive]="p.status === 'Inactive'">
        {{ statusLabels[p.status === 'Inactive' ? 'Inactive' : 'Active'] }}
      </span>

      <div class="card__contact">
        <div class="card__contact-text">
          <span class="card__label">Contato</span>
          <span class="card__value">{{ p.phone | phone }}</span>
        </div>
        <div class="card__contact-actions">
          <a mat-icon-button [href]="telHref()" [attr.aria-label]="'Ligar para ' + p.fullName" matTooltip="Ligar" data-testid="card-call">
            <mat-icon>call</mat-icon>
          </a>
          @if (p.email) {
            <a
              mat-icon-button
              [href]="'mailto:' + p.email"
              [attr.aria-label]="'Enviar e-mail para ' + p.fullName"
              matTooltip="Enviar e-mail"
              data-testid="card-email"
            >
              <mat-icon>mail</mat-icon>
            </a>
          }
        </div>
      </div>

      <div class="card__section">
        <span class="card__label">Psicólogos</span>
        <ul class="people">
          @for (professional of p.professionals; track professional.userId) {
            <li class="person">
              <span class="avatar avatar--small avatar--tone-{{ tone(professional.fullName) }}" aria-hidden="true">
                {{ initials(professional.fullName) }}
              </span>
              <span class="person__name">{{ professional.fullName }}</span>
            </li>
          } @empty {
            <li class="person person--empty">Nenhum psicólogo vinculado</li>
          }
        </ul>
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
      height: 100%;
      box-sizing: border-box;
      padding: 16px 16px 12px;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: var(--app-radius);
      background: var(--mat-sys-surface-container-lowest);
      transition: box-shadow 120ms ease-out, border-color 120ms ease-out;
    }
    .card:hover,
    .card:focus-within {
      border-color: var(--mat-sys-outline);
      box-shadow: var(--mat-sys-level1);
    }
    .card__top {
      display: flex;
      align-items: flex-start;
      justify-content: space-between;
      margin-bottom: 12px;
    }
    .avatar {
      display: inline-flex;
      flex: none;
      align-items: center;
      justify-content: center;
      width: 56px;
      height: 56px;
      border-radius: 50%;
      font: var(--mat-sys-title-medium);
      letter-spacing: 0.5px;
    }
    .avatar--small {
      width: 28px;
      height: 28px;
      font: var(--mat-sys-label-small);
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
    .card__name {
      margin: 0 0 4px;
      font: var(--mat-sys-title-medium);
      font-weight: 600;
      overflow-wrap: anywhere;
    }
    .card__name a {
      color: var(--mat-sys-on-surface);
      text-decoration: none;
    }
    .card__name a:hover,
    .card__name a:focus-visible {
      color: var(--mat-sys-primary);
      text-decoration: underline;
    }
    .card__status {
      align-self: flex-start;
    }
    .card__contact {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
      margin-top: 16px;
      padding-bottom: 12px;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
    }
    .card__contact-text {
      display: flex;
      flex-direction: column;
      min-width: 0;
    }
    .card__contact-actions {
      display: flex;
      flex: none;
      color: var(--mat-sys-on-surface-variant);
    }
    .card__label {
      font: var(--mat-sys-label-medium);
      color: var(--mat-sys-on-surface-variant);
    }
    .card__value {
      font: var(--mat-sys-body-medium);
      white-space: nowrap;
    }
    .card__section {
      margin-top: 12px;
    }
    .people {
      display: flex;
      flex-direction: column;
      gap: 6px;
      margin: 6px 0 0;
      padding: 0;
      list-style: none;
    }
    .person {
      display: flex;
      align-items: center;
      gap: 8px;
      font: var(--mat-sys-body-medium);
      font-weight: 500;
    }
    .person--empty {
      font-weight: 400;
      color: var(--mat-sys-on-surface-variant);
    }
    .person__name {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PatientCardComponent {
  readonly patient = input.required<PatientListItem>();
  /** Mostra "Editar dados" (a API continua validando o acesso a cada paciente). */
  readonly canEdit = input(false);

  protected readonly statusLabels = PATIENT_STATUS_LABELS;
  protected readonly initials = initialsOf;
  protected readonly tone = avatarTone;
  protected readonly titleId = computed(() => `patient-card-${this.patient().id}`);

  /** Telefone guardado só com dígitos (DDD + número): discagem internacional com +55. */
  protected readonly telHref = computed(() => `tel:+55${digitsOnly(this.patient().phone)}`);
}
