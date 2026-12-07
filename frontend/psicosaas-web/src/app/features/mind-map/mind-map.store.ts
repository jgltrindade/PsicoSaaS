import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { Observable, map, tap } from 'rxjs';

import { toApiError } from '../../core/http/api-error';
import { ClinicalService } from '../clinical/clinical.service';
import {
  MIND_MAP_LIMITS,
  MindMapDocument,
  MindMapEdge,
  MindMapImage,
  MindMapMaterial,
  MindMapNode,
  MindMapNodeKind,
} from './mind-map.models';
import { MindMapService } from './mind-map.service';

export type MindMapSaveStatus = 'loading' | 'saved' | 'pending' | 'saving' | 'error' | 'conflict';

/** Atraso do salvamento automático depois da última alteração. */
export const MIND_MAP_SAVE_DELAY_MS = 1000;

/** Partes de um bloco novo além do tipo e da posição. */
export type NewNodeData = Partial<Pick<MindMapNode, 'title' | 'text' | 'color' | 'audioId' | 'imageId' | 'recordId'>>;

/**
 * Estado do mapa mental de UM paciente, compartilhado pela página e pelo modo ampliado (fornecido no
 * componente da página). Salva o documento inteiro automaticamente, a partir da versão lida; se outra
 * pessoa salvou antes (409), recarrega a versão do servidor e avisa. URLs de imagens e áudios são
 * blobs locais revogados ao sair.
 */
@Injectable()
export class MindMapStore {
  private readonly api = inject(MindMapService);
  private readonly clinical = inject(ClinicalService);

  readonly patientId = signal<string | null>(null);
  readonly nodes = signal<MindMapNode[]>([]);
  readonly edges = signal<MindMapEdge[]>([]);
  readonly version = signal(0);
  readonly updatedAtUtc = signal<string | null>(null);
  readonly updatedByName = signal<string | null>(null);
  readonly status = signal<MindMapSaveStatus>('loading');
  readonly message = signal<string | null>(null);
  readonly material = signal<MindMapMaterial | null>(null);
  readonly selectedNodeId = signal<string | null>(null);
  readonly selectedEdgeId = signal<string | null>(null);

  readonly selectedNode = computed(() => this.nodes().find((n) => n.id === this.selectedNodeId()) ?? null);
  readonly isFull = computed(() => this.nodes().length >= MIND_MAP_LIMITS.maxNodes);

  /** Endereços locais (blob:) de imagens e áudios já baixados. */
  private readonly blobUrls = signal<Record<string, string>>({});
  private readonly loadingBlobs = new Set<string>();
  private saveTimer: ReturnType<typeof setTimeout> | null = null;
  private saving = false;
  private dirtyWhileSaving = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.flush();
      Object.values(this.blobUrls()).forEach((url) => URL.revokeObjectURL(url));
    });
  }

  load(patientId: string): void {
    this.patientId.set(patientId);
    this.status.set('loading');
    this.api.get(patientId).subscribe({
      next: (document) => {
        this.apply(document);
        this.status.set('saved');
      },
      error: (error: unknown) => {
        this.status.set('error');
        this.message.set(toApiError(error).userMessage);
      },
    });
    this.refreshMaterial();
  }

  refreshMaterial(): void {
    const patientId = this.patientId();
    if (patientId) {
      this.api.material(patientId).subscribe({ next: (material) => this.material.set(material) });
    }
  }

  addNode(kind: MindMapNodeKind, position: { x: number; y: number }, data: NewNodeData = {}): MindMapNode | null {
    if (this.isFull()) {
      this.message.set(`O mapa pode ter no máximo ${MIND_MAP_LIMITS.maxNodes} blocos.`);
      return null;
    }

    const node: MindMapNode = {
      id: newId('n'),
      kind,
      x: Math.round(position.x),
      y: Math.round(position.y),
      title: data.title ?? null,
      text: data.text ?? null,
      color: data.color ?? (kind === 'note' ? 'yellow' : null),
      audioId: data.audioId ?? null,
      imageId: data.imageId ?? null,
      recordId: data.recordId ?? null,
    };
    this.nodes.update((nodes) => [...nodes, node]);
    this.select(node.id);
    this.markDirty();
    return node;
  }

  /** Move durante o arraste; <code>commit</code> no fim do gesto agenda o salvamento. */
  moveNode(id: string, x: number, y: number, commit: boolean): void {
    this.nodes.update((nodes) => nodes.map((n) => (n.id === id ? { ...n, x: Math.round(x), y: Math.round(y) } : n)));
    if (commit) {
      this.markDirty();
    }
  }

  updateNode(id: string, patch: Partial<Pick<MindMapNode, 'title' | 'text' | 'color' | 'kind'>>): void {
    this.nodes.update((nodes) => nodes.map((n) => (n.id === id ? { ...n, ...patch } : n)));
    this.markDirty();
  }

  removeNode(id: string): void {
    this.nodes.update((nodes) => nodes.filter((n) => n.id !== id));
    this.edges.update((edges) => edges.filter((e) => e.from !== id && e.to !== id));
    if (this.selectedNodeId() === id) {
      this.selectedNodeId.set(null);
    }
    this.markDirty();
  }

  /** Liga dois blocos; ignora a ligação com ele mesmo e a repetida (em qualquer sentido). */
  connect(from: string, to: string): boolean {
    const exists = this.edges().some((e) => (e.from === from && e.to === to) || (e.from === to && e.to === from));
    if (from === to || exists) {
      return false;
    }

    this.edges.update((edges) => [...edges, { id: newId('e'), from, to, label: null }]);
    this.markDirty();
    return true;
  }

  removeEdge(id: string): void {
    this.edges.update((edges) => edges.filter((e) => e.id !== id));
    if (this.selectedEdgeId() === id) {
      this.selectedEdgeId.set(null);
    }
    this.markDirty();
  }

  select(nodeId: string | null): void {
    this.selectedNodeId.set(nodeId);
    this.selectedEdgeId.set(null);
  }

  selectEdge(edgeId: string | null): void {
    this.selectedEdgeId.set(edgeId);
    this.selectedNodeId.set(null);
  }

  uploadImage(file: File): Observable<MindMapImage> {
    return this.api.uploadImage(this.patientId()!, file).pipe(tap(() => this.refreshMaterial()));
  }

  /** Texto completo de um registro finalizado (para escolher o trecho). */
  recordContent(recordId: string): Observable<string> {
    return this.clinical.get(recordId).pipe(map((record) => record.content));
  }

  /** Endereço local da imagem já baixada (sem efeitos colaterais: seguro no template). */
  imageUrl(imageId: string): string | null {
    return this.blobUrls()[`image:${imageId}`] ?? null;
  }

  audioUrl(audioId: string): string | null {
    return this.blobUrls()[`audio:${audioId}`] ?? null;
  }

  loadImage(imageId: string): void {
    this.download(`image:${imageId}`, () => this.api.downloadImage(imageId));
  }

  /** Áudio só é baixado quando alguém pede para ouvir (cada reprodução é auditada pela API). */
  loadAudio(audioId: string): void {
    this.download(`audio:${audioId}`, () => this.clinical.downloadAudio(audioId));
  }

  /** Salva já o que estiver pendente (ao sair da página ou fechar o modo ampliado). */
  flush(): void {
    if (this.saveTimer) {
      clearTimeout(this.saveTimer);
      this.saveTimer = null;
      this.save();
    }
  }

  private markDirty(): void {
    this.message.set(null);
    this.status.set('pending');
    if (this.saving) {
      this.dirtyWhileSaving = true;
      return;
    }

    if (this.saveTimer) {
      clearTimeout(this.saveTimer);
    }
    this.saveTimer = setTimeout(() => {
      this.saveTimer = null;
      this.save();
    }, MIND_MAP_SAVE_DELAY_MS);
  }

  private save(): void {
    const patientId = this.patientId();
    if (!patientId) {
      return;
    }

    this.saving = true;
    this.status.set('saving');
    this.api.save(patientId, this.version(), this.nodes(), this.edges()).subscribe({
      next: (document) => {
        this.saving = false;
        this.version.set(document.version);
        this.updatedAtUtc.set(document.updatedAtUtc);
        this.updatedByName.set(document.updatedByName);
        if (this.dirtyWhileSaving) {
          this.dirtyWhileSaving = false;
          this.markDirty();
        } else {
          this.status.set('saved');
        }
      },
      error: (error: unknown) => {
        this.saving = false;
        this.dirtyWhileSaving = false;
        const apiError = toApiError(error);
        if (apiError.status === 409) {
          // Outra aba ou outro psicólogo salvou antes: a versão do servidor prevalece.
          this.status.set('conflict');
          this.message.set(apiError.userMessage);
          this.api.get(patientId).subscribe({ next: (document) => this.apply(document) });
          return;
        }

        this.status.set('error');
        this.message.set(apiError.userMessage);
      },
    });
  }

  private apply(document: MindMapDocument): void {
    this.version.set(document.version);
    this.nodes.set(document.nodes.map((n) => ({ ...n })));
    this.edges.set(document.edges.map((e) => ({ ...e })));
    this.updatedAtUtc.set(document.updatedAtUtc);
    this.updatedByName.set(document.updatedByName);
    if (!document.nodes.some((n) => n.id === this.selectedNodeId())) {
      this.selectedNodeId.set(null);
    }
  }

  private download(key: string, request: () => Observable<Blob>): void {
    if (this.blobUrls()[key] || this.loadingBlobs.has(key)) {
      return;
    }

    this.loadingBlobs.add(key);
    request().subscribe({
      next: (blob) => this.blobUrls.update((urls) => ({ ...urls, [key]: URL.createObjectURL(blob) })),
      error: () => this.loadingBlobs.delete(key),
    });
  }
}

function newId(prefix: string): string {
  return `${prefix}${Date.now().toString(36)}${Math.random().toString(36).slice(2, 8)}`;
}
