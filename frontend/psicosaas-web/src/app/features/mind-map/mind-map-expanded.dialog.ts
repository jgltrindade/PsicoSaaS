import { ChangeDetectionStrategy, Component, computed, inject, viewChild } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';

import { dateKeyOf, formatDateKey } from '../../core/time/sao-paulo-time';
import { ageFromDateOnly } from '../../shared/brazilian-formats';
import { PhonePipe } from '../../shared/format.pipes';
import { PATIENT_STATUS_LABELS } from '../../shared/labels';
import { PatientDetail } from '../patients/patients.models';
import { MindMapCanvasComponent } from './mind-map-canvas.component';
import { MIND_MAP_DRAG_TYPE, MindMapAudioOption, MindMapDragPayload } from './mind-map.models';
import { MindMapStore } from './mind-map.store';

export interface MindMapExpandedData {
  patient: PatientDetail;
}

/**
 * Mapa mental ampliado (proposta 3): cabeçalho compacto do paciente, mapa ocupando a tela e o prontuário
 * em painel lateral. Registros, áudios e imagens podem ser arrastados para o mapa ou adicionados pelo
 * botão de cada item (alternativa de teclado). Usa o mesmo {@link MindMapStore} da página.
 */
@Component({
  selector: 'app-mind-map-expanded',
  imports: [MatButtonModule, MatIconModule, RouterLink, PhonePipe, MindMapCanvasComponent],
  template: `
    <div class="xp">
      <header class="xp__header">
        <button mat-button type="button" (click)="close()" data-testid="mm-close"><mat-icon>close_fullscreen</mat-icon> Fechar mapa</button>
        <div class="xp__patient">
          <span class="xp__avatar" aria-hidden="true">{{ initials() }}</span>
          <div>
            <h1 class="xp__name">{{ patient.fullName }}</h1>
            <span class="xp__meta">{{ statusLabels[patient.status] }}{{ age() !== null ? ' · ' + age() + ' anos' : '' }} · {{ professionals() }}</span>
          </div>
        </div>
        <dl class="xp__contact">
          <div><dt>Telefone</dt><dd>{{ patient.phone | phone }}</dd></div>
          <div><dt>E-mail</dt><dd>{{ patient.email ?? 'Não informado' }}</dd></div>
        </dl>
      </header>

      <div class="xp__body">
        <app-mind-map-canvas class="xp__canvas" layout="expanded" />

        <aside class="xp__panel" aria-labelledby="xp-prontuario">
          <div class="xp__panel-header">
            <h2 id="xp-prontuario">Prontuário</h2>
            <span class="xp__badge"><mat-icon aria-hidden="true">lock</mat-icon> Sigiloso</span>
          </div>
          <p class="xp__help">Arraste um registro, áudio ou imagem para o mapa, ou use “Adicionar”.</p>

          <h3 class="xp__section">Registros finalizados</h3>
          @for (record of material().records; track record.id) {
            <article class="xp__item" draggable="true" (dragstart)="drag($event, { type: 'record', id: record.id })" data-testid="xp-record">
              <div class="xp__item-main">
                <strong>{{ formatDate(record.appointmentStartsAtUtc ?? record.createdAtUtc) }}</strong>
                <span class="xp__muted">{{ record.authorName }}</span>
              </div>
              <div class="xp__item-actions">
                @if (record.appointmentId) {
                  <a mat-button [routerLink]="['/atendimentos', record.appointmentId]" (click)="close()">Abrir</a>
                }
                <button mat-stroked-button type="button" (click)="canvas().addExcerpt(record)">Adicionar</button>
              </div>
            </article>
          } @empty {
            <p class="xp__muted">Nenhum registro finalizado.</p>
          }

          <h3 class="xp__section">Áudios dos atendimentos</h3>
          @for (audio of material().audios; track audio.id) {
            <article class="xp__item" draggable="true" (dragstart)="drag($event, { type: 'audio', id: audio.id })">
              <div class="xp__item-main">
                <strong>{{ formatDate(audio.appointmentStartsAtUtc) }}</strong>
                <span class="xp__muted">{{ audioLabel(audio) }}</span>
              </div>
              <button mat-stroked-button type="button" (click)="canvas().addAudio(audio)">Adicionar</button>
            </article>
          } @empty {
            <p class="xp__muted">Nenhum áudio gravado.</p>
          }

          <h3 class="xp__section">Imagens enviadas</h3>
          @for (image of material().images; track image.id) {
            <article class="xp__item" draggable="true" (dragstart)="drag($event, { type: 'image', id: image.id })">
              <div class="xp__item-main">
                <strong>{{ formatDate(image.createdAtUtc) }}</strong>
                <span class="xp__muted">{{ (image.sizeBytes / 1024).toFixed(0) }} KB</span>
              </div>
              <button mat-stroked-button type="button" (click)="canvas().addImage(image.id)">Adicionar</button>
            </article>
          } @empty {
            <p class="xp__muted">Use “Imagem” na barra do mapa para enviar.</p>
          }
        </aside>
      </div>
    </div>
  `,
  styles: `
    :host {
      display: block;
      height: 100%;
    }
    .xp {
      display: flex;
      flex-direction: column;
      height: 100%;
      background: var(--mat-sys-surface);
    }
    .xp__header {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 12px 28px;
      padding: 12px 20px;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
      background: var(--mat-sys-surface-container-lowest);
    }
    .xp__patient {
      display: flex;
      align-items: center;
      gap: 12px;
    }
    .xp__avatar {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      width: 44px;
      height: 44px;
      border-radius: 50%;
      background: var(--mat-sys-primary-container);
      color: var(--mat-sys-on-primary-container);
      font: var(--mat-sys-title-medium);
    }
    .xp__name {
      margin: 0;
      font: var(--mat-sys-title-large);
    }
    .xp__meta,
    .xp__muted {
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-body-small);
    }
    .xp__contact {
      display: flex;
      flex-wrap: wrap;
      gap: 4px 24px;
      margin: 0;
    }
    .xp__contact dt {
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-label-small);
    }
    .xp__contact dd {
      margin: 0;
    }
    .xp__body {
      flex: 1;
      display: flex;
      min-height: 0;
    }
    .xp__canvas {
      flex: 1;
      min-width: 0;
    }
    .xp__panel {
      width: 340px;
      flex: none;
      box-sizing: border-box;
      overflow-y: auto;
      padding: 16px;
      border-left: 1px solid color-mix(in srgb, var(--mat-sys-primary) 30%, transparent);
      background: color-mix(in srgb, var(--mat-sys-primary-container) 55%, var(--mat-sys-surface));
    }
    .xp__panel-header {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
    }
    .xp__panel-header h2 {
      margin: 0;
      font: var(--mat-sys-headline-small);
      color: var(--mat-sys-on-primary-container);
    }
    .xp__badge {
      display: inline-flex;
      align-items: center;
      gap: 4px;
      padding: 2px 8px;
      border-radius: var(--app-radius-sm);
      background: var(--mat-sys-surface-container-lowest);
      font: var(--mat-sys-label-medium);
    }
    .xp__badge mat-icon {
      font-size: 16px;
      width: 16px;
      height: 16px;
    }
    .xp__help {
      margin: 8px 0 4px;
      color: var(--mat-sys-on-primary-container);
      font: var(--mat-sys-body-small);
    }
    .xp__section {
      margin: 16px 0 8px;
      font: var(--mat-sys-title-small);
    }
    .xp__item {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
      margin-bottom: 8px;
      padding: 10px 12px;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: var(--app-radius);
      background: var(--mat-sys-surface-container-lowest);
      cursor: grab;
    }
    .xp__item-main {
      display: flex;
      flex-direction: column;
    }
    .xp__item-actions {
      display: flex;
      gap: 4px;
    }
    @media (max-width: 899.98px) {
      .xp__body {
        flex-direction: column;
      }
      .xp__canvas {
        min-height: 60vh;
      }
      .xp__panel {
        width: auto;
        border-left: 0;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MindMapExpandedDialogComponent {
  private readonly dialogRef = inject(MatDialogRef<MindMapExpandedDialogComponent>);
  private readonly store = inject(MindMapStore);
  protected readonly patient = inject<MindMapExpandedData>(MAT_DIALOG_DATA).patient;

  protected readonly canvas = viewChild.required(MindMapCanvasComponent);
  protected readonly statusLabels = PATIENT_STATUS_LABELS;
  protected readonly material = computed(() => this.store.material() ?? { records: [], audios: [], images: [] });
  protected readonly age = computed(() => ageFromDateOnly(this.patient.birthDate));
  protected readonly initials = computed(() => {
    const parts = this.patient.fullName.trim().split(/\s+/);
    return ((parts[0]?.[0] ?? '') + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toLocaleUpperCase('pt-BR');
  });
  protected readonly professionals = computed(() => this.patient.professionals.map((p) => p.fullName).join(', ') || 'Sem psicólogo vinculado');

  protected drag(event: DragEvent, payload: MindMapDragPayload): void {
    event.dataTransfer?.setData(MIND_MAP_DRAG_TYPE, JSON.stringify(payload));
    if (event.dataTransfer) {
      event.dataTransfer.effectAllowed = 'copy';
    }
  }

  protected close(): void {
    this.store.flush();
    this.dialogRef.close();
  }

  protected formatDate(value: string): string {
    return formatDateKey(dateKeyOf(value), { day: '2-digit', month: '2-digit', year: 'numeric' });
  }

  protected audioLabel(audio: MindMapAudioOption): string {
    const duration = audio.durationSeconds === null ? '' : `${Math.floor(audio.durationSeconds / 60)}:${String(audio.durationSeconds % 60).padStart(2, '0')} · `;
    return `${duration}${audio.authorName}`;
  }
}
