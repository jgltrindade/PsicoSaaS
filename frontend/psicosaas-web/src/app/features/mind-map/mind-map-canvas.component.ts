import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';

import { toApiError } from '../../core/http/api-error';
import { dateKeyOf, formatDateKey } from '../../core/time/sao-paulo-time';
import { ExcerptDialogComponent, ExcerptDialogData } from './excerpt-dialog.component';
import {
  MIND_MAP_COLORS,
  MIND_MAP_DRAG_TYPE,
  MIND_MAP_KIND_LABELS,
  MIND_MAP_LIMITS,
  MIND_MAP_NODE_WIDTH,
  MindMapAudioOption,
  MindMapColor,
  MindMapDragPayload,
  MindMapNode,
  MindMapRecordOption,
} from './mind-map.models';
import { MindMapStore } from './mind-map.store';

/** Altura aproximada do ponto onde as conexões encostam no bloco (perto do título). */
const EDGE_ANCHOR_Y = 34;
const MIN_ZOOM = 0.3;
const MAX_ZOOM = 2;
/** Espaço ocupado pelas ferramentas (esquerda) e pelo zoom (embaixo) no modo ampliado. */
const EXPANDED_TOOLS_INSET = 112;
const EXPANDED_VIEW_INSET = 64;
/** Altura aproximada de um bloco e folga mínima entre blocos, para posicionar blocos novos. */
const nodeHeight = (kind: MindMapNode['kind']): number => (kind === 'image' ? 190 : 110);
const NODE_GAP = 16;
/** Deslocamentos (em anel) dos blocos novos em relação ao centro visível. */
const NEW_NODE_SLOTS: readonly [number, number][] = [
  [0, 0],
  [-280, -120],
  [280, -120],
  [-280, 130],
  [280, 130],
  [0, -190],
  [0, 200],
  [-300, 0],
  [300, 0],
];

interface PointerGesture {
  kind: 'node' | 'pan';
  nodeId?: string;
  startX: number;
  startY: number;
  originX: number;
  originY: number;
  moved: boolean;
}

/**
 * Mapa mental: blocos arrastáveis, conexões, zoom e anexos dos atendimentos. O mesmo componente serve
 * a página do paciente (layout "inline") e o modo ampliado (layout "expanded", com ferramentas na
 * lateral e material arrastado do prontuário). O estado e o salvamento ficam no {@link MindMapStore}.
 */
@Component({
  selector: 'app-mind-map-canvas',
  imports: [MatButtonModule, MatIconModule, MatMenuModule, MatFormFieldModule, MatInputModule, MatTooltipModule],
  templateUrl: './mind-map-canvas.component.html',
  styleUrl: './mind-map-canvas.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MindMapCanvasComponent {
  protected readonly store = inject(MindMapStore);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  readonly layout = input<'inline' | 'expanded'>('inline');
  /** Pedido para abrir o modo ampliado (só no layout inline). */
  readonly expand = output<void>();

  protected readonly colors = MIND_MAP_COLORS;
  protected readonly kindLabels = MIND_MAP_KIND_LABELS;
  protected readonly widths = MIND_MAP_NODE_WIDTH;
  protected readonly limits = MIND_MAP_LIMITS;

  protected readonly panX = signal(0);
  protected readonly panY = signal(0);
  protected readonly zoom = signal(1);
  protected readonly connectMode = signal(false);
  protected readonly connectSource = signal<string | null>(null);
  protected readonly uploading = signal(false);

  protected readonly transform = computed(() => `translate(${this.panX()}px, ${this.panY()}px) scale(${this.zoom()})`);
  protected readonly zoomLabel = computed(() => `${Math.round(this.zoom() * 100)}%`);
  protected readonly gridPosition = computed(() => `${this.panX()}px ${this.panY()}px`);
  protected readonly gridSize = computed(() => `${22 * this.zoom()}px ${22 * this.zoom()}px`);

  protected readonly records = computed(() => this.store.material()?.records ?? []);
  protected readonly audios = computed(() => this.store.material()?.audios ?? []);

  protected readonly edgePaths = computed(() => {
    const byId = new Map(this.store.nodes().map((n) => [n.id, n]));
    return this.store.edges().flatMap((edge) => {
      const from = byId.get(edge.from);
      const to = byId.get(edge.to);
      if (!from || !to) {
        return [];
      }

      const ax = from.x + this.widths[from.kind] / 2;
      const ay = from.y + EDGE_ANCHOR_Y;
      const bx = to.x + this.widths[to.kind] / 2;
      const by = to.y + EDGE_ANCHOR_Y;
      const dx = (bx - ax) / 2;
      return [{ id: edge.id, d: `M ${ax} ${ay} C ${ax + dx} ${ay}, ${bx - dx} ${by}, ${bx} ${by}`, selected: this.store.selectedEdgeId() === edge.id }];
    });
  });

  protected readonly statusLabel = computed(() => {
    switch (this.store.status()) {
      case 'loading':
        return 'Carregando…';
      case 'pending':
      case 'saving':
        return 'Salvando…';
      case 'error':
        return 'Não salvo';
      case 'conflict':
        return 'Versão recarregada';
      default:
        return 'Salvo · criptografado';
    }
  });

  private readonly viewport = viewChild.required<ElementRef<HTMLElement>>('viewport');
  private gesture: PointerGesture | null = null;
  private fittedOnce = false;

  private readonly onPointerMove = (event: PointerEvent) => this.handlePointerMove(event);
  private readonly onPointerUp = (event: PointerEvent) => this.handlePointerUp(event);

  constructor() {
    // Baixa as imagens dos blocos visíveis (o cache do store evita downloads repetidos).
    effect(() => {
      for (const node of this.store.nodes()) {
        if (node.kind === 'image' && node.imageId) {
          this.store.loadImage(node.imageId);
        }
      }
    });

    // Enquadra o mapa na primeira carga.
    effect(() => {
      if (this.store.status() !== 'loading' && !this.fittedOnce) {
        this.fittedOnce = true;
        queueMicrotask(() => this.fit());
      }
    });

    inject(DestroyRef).onDestroy(() => this.stopListening());
  }

  // ---------- Ferramentas

  protected addNote(): void {
    this.store.addNode('note', this.visibleCenter('note'), { title: 'Nova nota' });
    this.focusSelected();
  }

  addAudio(audio: MindMapAudioOption, position = this.visibleCenter('audio')): void {
    this.store.addNode('audio', position, { audioId: audio.id, title: `Atendimento de ${this.formatDate(audio.appointmentStartsAtUtc)}` });
  }

  /** Imagem já enviada ao mapa (painel do modo ampliado). */
  addImage(imageId: string, position = this.visibleCenter('image')): void {
    this.store.addNode('image', position, { imageId });
  }

  addExcerpt(record: MindMapRecordOption, position = this.visibleCenter('excerpt')): void {
    const label = this.formatDate(record.appointmentStartsAtUtc ?? record.createdAtUtc);
    this.dialog
      .open<ExcerptDialogComponent, ExcerptDialogData, string>(ExcerptDialogComponent, {
        data: { recordLabel: label, content: this.store.recordContent(record.id) },
        width: '640px',
        maxWidth: '95vw',
      })
      .afterClosed()
      .subscribe((text) => {
        if (text) {
          this.store.addNode('excerpt', position, { recordId: record.id, text, title: `Registro de ${label}` });
        }
      });
  }

  protected chooseImage(input: HTMLInputElement): void {
    input.value = '';
    input.click();
  }

  protected uploadImage(event: Event, position = this.visibleCenter('image')): void {
    const file = (event.target as HTMLInputElement).files?.[0];
    if (!file) {
      return;
    }

    if (file.size > MIND_MAP_LIMITS.maxImageBytes) {
      this.snackBar.open('A imagem deve ter até 5 MB.', 'Fechar', { duration: 5000 });
      return;
    }

    this.uploading.set(true);
    this.store.uploadImage(file).subscribe({
      next: (image) => {
        this.uploading.set(false);
        this.store.addNode('image', position, { imageId: image.id, title: file.name.replace(/\.[^.]+$/, '').slice(0, MIND_MAP_LIMITS.maxTitle) });
      },
      error: (error: unknown) => {
        this.uploading.set(false);
        this.snackBar.open(toApiError(error).userMessage, 'Fechar', { duration: 6000 });
      },
    });
  }

  protected toggleConnect(): void {
    this.connectMode.update((on) => !on);
    this.connectSource.set(this.connectMode() ? this.store.selectedNodeId() : null);
  }

  // ---------- Bloco selecionado

  protected setTitle(node: MindMapNode, value: string): void {
    this.store.updateNode(node.id, { title: value.slice(0, MIND_MAP_LIMITS.maxTitle) || null });
  }

  protected setText(node: MindMapNode, value: string): void {
    this.store.updateNode(node.id, { text: value.slice(0, MIND_MAP_LIMITS.maxText) || null });
  }

  protected setColor(node: MindMapNode, color: MindMapColor): void {
    this.store.updateNode(node.id, { color });
  }

  protected toggleFocus(node: MindMapNode): void {
    this.store.updateNode(node.id, { kind: node.kind === 'focus' ? 'note' : 'focus' });
  }

  protected removeSelected(): void {
    const node = this.store.selectedNode();
    if (node) {
      this.store.removeNode(node.id);
      this.viewport().nativeElement.focus();
    }
  }

  // ---------- Zoom e enquadramento

  protected zoomBy(factor: number, clientX?: number, clientY?: number): void {
    const rect = this.viewport().nativeElement.getBoundingClientRect();
    const px = (clientX ?? rect.left + rect.width / 2) - rect.left;
    const py = (clientY ?? rect.top + rect.height / 2) - rect.top;
    const current = this.zoom();
    const next = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, current * factor));
    // Mantém parado o ponto sob o cursor (ou o centro).
    this.panX.set(px - ((px - this.panX()) * next) / current);
    this.panY.set(py - ((py - this.panY()) * next) / current);
    this.zoom.set(next);
  }

  /** Enquadra todos os blocos (ou centraliza a origem quando o mapa está vazio). */
  protected fit(): void {
    const element = this.viewport().nativeElement;
    // No modo ampliado as ferramentas (à esquerda) e o zoom (embaixo) ficam sobre o mapa.
    const insetLeft = this.layout() === 'expanded' ? EXPANDED_TOOLS_INSET : 0;
    const insetBottom = this.layout() === 'expanded' ? EXPANDED_VIEW_INSET : 0;
    const width = (element.clientWidth || 800) - insetLeft;
    const height = (element.clientHeight || 500) - insetBottom;
    const nodes = this.store.nodes();
    if (nodes.length === 0) {
      this.zoom.set(1);
      this.panX.set(insetLeft + width / 2 - MIND_MAP_NODE_WIDTH.note / 2);
      this.panY.set(height / 2 - 60);
      return;
    }

    const minX = Math.min(...nodes.map((n) => n.x));
    const minY = Math.min(...nodes.map((n) => n.y));
    const maxX = Math.max(...nodes.map((n) => n.x + this.widths[n.kind]));
    const maxY = Math.max(...nodes.map((n) => n.y + 140));
    const zoom = Math.min(1, Math.max(MIN_ZOOM, Math.min((width - 80) / (maxX - minX), (height - 80) / (maxY - minY))));
    this.zoom.set(zoom);
    this.panX.set(insetLeft + (width - (maxX - minX) * zoom) / 2 - minX * zoom);
    this.panY.set((height - (maxY - minY) * zoom) / 2 - minY * zoom);
  }

  // ---------- Ponteiro, teclado e arrastar do prontuário

  protected onNodePointerDown(event: PointerEvent, node: MindMapNode): void {
    if (event.button !== 0 || isInteractive(event.target)) {
      return;
    }

    event.stopPropagation();
    if (this.connectMode()) {
      this.handleConnectClick(node.id);
      return;
    }

    this.store.select(node.id);
    this.startGesture({ kind: 'node', nodeId: node.id, startX: event.clientX, startY: event.clientY, originX: node.x, originY: node.y, moved: false });
  }

  protected onViewportPointerDown(event: PointerEvent): void {
    if (event.button !== 0 || isInteractive(event.target)) {
      return;
    }

    this.startGesture({ kind: 'pan', startX: event.clientX, startY: event.clientY, originX: this.panX(), originY: this.panY(), moved: false });
  }

  protected onEdgeClick(event: MouseEvent, edgeId: string): void {
    event.stopPropagation();
    this.store.selectEdge(edgeId);
  }

  protected onWheel(event: WheelEvent): void {
    event.preventDefault();
    if (event.ctrlKey || event.metaKey) {
      this.zoomBy(event.deltaY < 0 ? 1.1 : 1 / 1.1, event.clientX, event.clientY);
    } else {
      this.panX.update((x) => x - event.deltaX);
      this.panY.update((y) => y - event.deltaY);
    }
  }

  /** Teclado no bloco focado: setas movem, Delete remove, Enter conecta no modo de conexão. */
  protected onNodeKeydown(event: KeyboardEvent, node: MindMapNode): void {
    if (isInteractive(event.target) && event.target !== event.currentTarget) {
      return;
    }

    const step = event.shiftKey ? 50 : 10;
    const moves: Record<string, [number, number]> = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, -step], ArrowDown: [0, step] };
    if (moves[event.key]) {
      event.preventDefault();
      const [dx, dy] = moves[event.key];
      // Posição atual do store (o objeto do template pode ser de antes de um arraste).
      const current = this.store.nodes().find((n) => n.id === node.id) ?? node;
      this.store.moveNode(node.id, current.x + dx, current.y + dy, true);
    } else if (event.key === 'Delete' || event.key === 'Backspace') {
      event.preventDefault();
      this.store.removeNode(node.id);
      this.viewport().nativeElement.focus();
    } else if (event.key === 'Enter' && this.connectMode()) {
      event.preventDefault();
      this.handleConnectClick(node.id);
    }
  }

  protected onViewportKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape' && this.connectMode()) {
      // No mapa ampliado, o Esc só encerra o modo conectar (sem fechar o diálogo).
      event.stopPropagation();
      this.connectMode.set(false);
      this.connectSource.set(null);
    } else if ((event.key === 'Delete' || event.key === 'Backspace') && this.store.selectedEdgeId() && event.target === event.currentTarget) {
      this.store.removeEdge(this.store.selectedEdgeId()!);
    }
  }

  protected onDragOver(event: DragEvent): void {
    if (event.dataTransfer?.types.includes(MIND_MAP_DRAG_TYPE)) {
      event.preventDefault();
      event.dataTransfer.dropEffect = 'copy';
    }
  }

  protected onDrop(event: DragEvent): void {
    const raw = event.dataTransfer?.getData(MIND_MAP_DRAG_TYPE);
    if (!raw) {
      return;
    }

    event.preventDefault();
    const payload = JSON.parse(raw) as MindMapDragPayload;
    const point = this.toWorld(event.clientX, event.clientY);
    const material = this.store.material();
    if (payload.type === 'audio') {
      const audio = material?.audios.find((a) => a.id === payload.id);
      if (audio) {
        this.addAudio(audio, { x: point.x - this.widths.audio / 2, y: point.y - 30 });
      }
    } else if (payload.type === 'image') {
      this.addImage(payload.id, { x: point.x - this.widths.image / 2, y: point.y - 30 });
    } else {
      const record = material?.records.find((r) => r.id === payload.id);
      if (record) {
        this.addExcerpt(record, { x: point.x - this.widths.excerpt / 2, y: point.y - 30 });
      }
    }
  }

  protected formatDate(value: string): string {
    return formatDateKey(dateKeyOf(value), { day: '2-digit', month: '2-digit', year: 'numeric' });
  }

  protected formatDuration(seconds: number | null): string {
    if (seconds === null) {
      return '';
    }

    return `${String(Math.floor(seconds / 60)).padStart(2, '0')}:${String(seconds % 60).padStart(2, '0')}`;
  }

  protected nodeAriaLabel(node: MindMapNode): string {
    return `${this.kindLabels[node.kind]}: ${node.title ?? node.text ?? 'sem título'}`;
  }

  private handleConnectClick(nodeId: string): void {
    const source = this.connectSource();
    if (!source) {
      this.connectSource.set(nodeId);
      this.store.select(nodeId);
      return;
    }

    if (source !== nodeId && !this.store.connect(source, nodeId)) {
      this.snackBar.open('Esses blocos já estão conectados.', 'Fechar', { duration: 3000 });
    }

    // Continua no modo conectar para ligar outros pares; Esc ou "Conectar" encerra.
    this.connectSource.set(null);
    this.store.select(null);
  }

  private startGesture(gesture: PointerGesture): void {
    this.gesture = gesture;
    window.addEventListener('pointermove', this.onPointerMove);
    window.addEventListener('pointerup', this.onPointerUp);
  }

  private handlePointerMove(event: PointerEvent): void {
    const gesture = this.gesture;
    if (!gesture) {
      return;
    }

    const dx = event.clientX - gesture.startX;
    const dy = event.clientY - gesture.startY;
    if (Math.abs(dx) + Math.abs(dy) > 3) {
      gesture.moved = true;
    }

    if (!gesture.moved) {
      return;
    }

    if (gesture.kind === 'node') {
      this.store.moveNode(gesture.nodeId!, gesture.originX + dx / this.zoom(), gesture.originY + dy / this.zoom(), false);
    } else {
      this.panX.set(gesture.originX + dx);
      this.panY.set(gesture.originY + dy);
    }
  }

  private handlePointerUp(event: PointerEvent): void {
    const gesture = this.gesture;
    this.stopListening();
    if (!gesture) {
      return;
    }

    if (gesture.kind === 'node' && gesture.moved) {
      const dx = event.clientX - gesture.startX;
      const dy = event.clientY - gesture.startY;
      this.store.moveNode(gesture.nodeId!, gesture.originX + dx / this.zoom(), gesture.originY + dy / this.zoom(), true);
    } else if (gesture.kind === 'pan' && !gesture.moved) {
      this.store.select(null);
      this.store.selectEdge(null);
    }
  }

  private stopListening(): void {
    this.gesture = null;
    window.removeEventListener('pointermove', this.onPointerMove);
    window.removeEventListener('pointerup', this.onPointerUp);
  }

  private toWorld(clientX: number, clientY: number): { x: number; y: number } {
    const rect = this.viewport().nativeElement.getBoundingClientRect();
    return { x: (clientX - rect.left - this.panX()) / this.zoom(), y: (clientY - rect.top - this.panY()) / this.zoom() };
  }

  /**
   * Posição de um bloco novo: em volta do centro da parte visível do mapa (em anel), para que blocos
   * adicionados em sequência não fiquem empilhados.
   */
  private visibleCenter(kind: MindMapNode['kind']): { x: number; y: number } {
    const element = this.viewport().nativeElement;
    const rect = element.getBoundingClientRect();
    // Só a parte do mapa que aparece na janela (a página pode estar rolada).
    const top = Math.max(rect.top, 0);
    const bottom = Math.min(rect.bottom, window.innerHeight || rect.bottom);
    const visibleCenterY = (bottom > top ? (top + bottom) / 2 : rect.top + rect.height / 2) - rect.top;
    const insetLeft = this.layout() === 'expanded' ? EXPANDED_TOOLS_INSET : 0;
    const centerX = ((element.clientWidth + insetLeft) / 2 - this.panX()) / this.zoom() - this.widths[kind] / 2;
    const centerY = (visibleCenterY - this.panY()) / this.zoom() - 40;
    const width = this.widths[kind];
    const nodes = this.store.nodes();
    const isFree = (x: number, y: number) =>
      nodes.every(
        (n) =>
          x + width + NODE_GAP <= n.x ||
          n.x + this.widths[n.kind] + NODE_GAP <= x ||
          y + nodeHeight(kind) + NODE_GAP <= n.y ||
          n.y + nodeHeight(n.kind) + NODE_GAP <= y,
      );

    // Primeiro lugar livre no anel (e num anel maior); se tudo estiver ocupado, segue a sequência.
    for (const scale of [1, 1.8]) {
      for (const [dx, dy] of NEW_NODE_SLOTS) {
        const position = { x: centerX + dx * scale, y: centerY + dy * scale };
        if (isFree(position.x, position.y)) {
          return position;
        }
      }
    }

    const [dx, dy] = NEW_NODE_SLOTS[nodes.length % NEW_NODE_SLOTS.length];
    return { x: centerX + dx, y: centerY + dy };
  }

  private focusSelected(): void {
    queueMicrotask(() => this.viewport().nativeElement.querySelector<HTMLElement>('.mm__node.is-selected')?.focus());
  }
}

/** Cliques em controles do bloco (botões, campos, player) não iniciam arraste nem seleção. */
function isInteractive(target: EventTarget | null): boolean {
  return target instanceof Element && !!target.closest('button, a, input, textarea, select, audio, .mm__panel, .mm__tools, .mm__view');
}
