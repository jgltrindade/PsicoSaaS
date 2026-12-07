export type MindMapNodeKind = 'focus' | 'note' | 'audio' | 'image' | 'excerpt';

export type MindMapColor = 'yellow' | 'blue' | 'green' | 'pink' | 'gray';

export const MIND_MAP_COLORS: readonly { value: MindMapColor; label: string }[] = [
  { value: 'yellow', label: 'Amarelo' },
  { value: 'blue', label: 'Azul' },
  { value: 'green', label: 'Verde' },
  { value: 'pink', label: 'Rosa' },
  { value: 'gray', label: 'Cinza' },
];

export const MIND_MAP_KIND_LABELS: Readonly<Record<MindMapNodeKind, string>> = {
  focus: 'Tema central',
  note: 'Nota',
  audio: 'Áudio',
  image: 'Imagem',
  excerpt: 'Trecho do registro',
};

export interface MindMapNode {
  id: string;
  kind: MindMapNodeKind;
  /** Canto superior esquerdo do bloco, em coordenadas do mapa. */
  x: number;
  y: number;
  title: string | null;
  text: string | null;
  color: MindMapColor | null;
  audioId: string | null;
  imageId: string | null;
  recordId: string | null;
}

export interface MindMapEdge {
  id: string;
  from: string;
  to: string;
  label: string | null;
}

export interface MindMapDocument {
  version: number;
  nodes: MindMapNode[];
  edges: MindMapEdge[];
  updatedAtUtc: string | null;
  updatedByName: string | null;
}

export interface MindMapRecordOption {
  id: string;
  appointmentId: string | null;
  appointmentStartsAtUtc: string | null;
  createdAtUtc: string;
  authorName: string;
}

export interface MindMapAudioOption {
  id: string;
  appointmentId: string;
  appointmentStartsAtUtc: string;
  durationSeconds: number | null;
  authorName: string;
}

export interface MindMapImage {
  id: string;
  contentType: string;
  sizeBytes: number;
  createdAtUtc: string;
}

export interface MindMapMaterial {
  records: MindMapRecordOption[];
  audios: MindMapAudioOption[];
  images: MindMapImage[];
}

/** Material arrastado do painel do prontuário para o mapa (modo ampliado). */
export interface MindMapDragPayload {
  type: 'record' | 'audio' | 'image';
  id: string;
}

export const MIND_MAP_DRAG_TYPE = 'application/x-psicosaas-mind-map';

/** Largura de cada tipo de bloco (a altura acompanha o conteúdo). */
export const MIND_MAP_NODE_WIDTH: Readonly<Record<MindMapNodeKind, number>> = {
  focus: 230,
  note: 210,
  audio: 240,
  image: 220,
  excerpt: 260,
};

export const MIND_MAP_LIMITS = { maxNodes: 200, maxTitle: 120, maxText: 2000, maxImageBytes: 5 * 1024 * 1024 } as const;
