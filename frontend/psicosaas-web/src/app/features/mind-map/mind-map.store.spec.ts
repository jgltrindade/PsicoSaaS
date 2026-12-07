import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';

import { ClinicalService } from '../clinical/clinical.service';
import { MindMapDocument } from './mind-map.models';
import { MindMapService } from './mind-map.service';
import { MIND_MAP_SAVE_DELAY_MS, MindMapStore } from './mind-map.store';

function document(version: number, overrides: Partial<MindMapDocument> = {}): MindMapDocument {
  return { version, nodes: [], edges: [], updatedAtUtc: null, updatedByName: null, ...overrides };
}

describe('MindMapStore', () => {
  const api = { get: vi.fn(), save: vi.fn(), material: vi.fn(), uploadImage: vi.fn(), downloadImage: vi.fn() };
  const clinical = { get: vi.fn(), downloadAudio: vi.fn() };
  let store: MindMapStore;

  beforeEach(() => {
    vi.useFakeTimers();
    Object.values(api).forEach((fn) => fn.mockReset());
    api.get.mockReturnValue(of(document(0)));
    api.save.mockReturnValue(of(document(1)));
    api.material.mockReturnValue(of({ records: [], audios: [], images: [] }));
    TestBed.configureTestingModule({
      providers: [MindMapStore, { provide: MindMapService, useValue: api }, { provide: ClinicalService, useValue: clinical }],
    });
    store = TestBed.inject(MindMapStore);
    store.load('p-1');
  });

  afterEach(() => vi.useRealTimers());

  it('salva automaticamente o documento inteiro depois de uma pausa, a partir da versão lida', () => {
    api.save.mockReturnValue(of(document(1)));
    const first = store.addNode('note', { x: 10.4, y: 20.6 }, { title: 'Sono' })!;
    store.moveNode(first.id, 50, 60, false);
    expect(api.save).not.toHaveBeenCalled();
    expect(store.status()).toBe('pending');

    vi.advanceTimersByTime(MIND_MAP_SAVE_DELAY_MS);

    expect(api.save).toHaveBeenCalledTimes(1);
    const [patientId, version, nodes] = api.save.mock.calls[0];
    expect([patientId, version]).toEqual(['p-1', 0]);
    expect(nodes[0]).toMatchObject({ kind: 'note', title: 'Sono', x: 50, y: 60, color: 'yellow' });
    expect(store.version()).toBe(1);
    expect(store.status()).toBe('saved');
  });

  it('conecta blocos sem duplicar e remove as conexões junto com o bloco', () => {
    const a = store.addNode('note', { x: 0, y: 0 }, { title: 'A' })!;
    const b = store.addNode('focus', { x: 100, y: 0 }, { title: 'B' })!;

    expect(store.connect(a.id, b.id)).toBe(true);
    expect(store.connect(b.id, a.id)).toBe(false);
    expect(store.connect(a.id, a.id)).toBe(false);
    expect(store.edges().length).toBe(1);

    store.removeNode(a.id);
    expect(store.nodes().map((n) => n.id)).toEqual([b.id]);
    expect(store.edges()).toEqual([]);
  });

  it('em conflito (409) recarrega a versão do servidor e avisa', () => {
    api.save.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 409, error: { detail: 'O mapa foi alterado em outra janela.' } })));
    api.get.mockReturnValue(of(document(5, { nodes: [{ id: 'srv', kind: 'note', x: 0, y: 0, title: 'Do servidor', text: null, color: 'blue', audioId: null, imageId: null, recordId: null }] })));
    store.addNode('note', { x: 0, y: 0 }, { title: 'Local' });

    vi.advanceTimersByTime(MIND_MAP_SAVE_DELAY_MS);

    expect(store.status()).toBe('conflict');
    expect(store.message()).toContain('alterado em outra janela');
    expect(store.version()).toBe(5);
    expect(store.nodes().map((n) => n.title)).toEqual(['Do servidor']);
  });

  it('erro de validação mantém o mapa local e mostra o motivo', () => {
    api.save.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 422, error: { detail: 'Uma nota precisa de título ou texto.' } })));
    store.addNode('note', { x: 0, y: 0 });

    vi.advanceTimersByTime(MIND_MAP_SAVE_DELAY_MS);

    expect(store.status()).toBe('error');
    expect(store.message()).toBe('Uma nota precisa de título ou texto.');
    expect(store.nodes().length).toBe(1);
  });

  it('flush salva na hora o que estiver pendente', () => {
    api.save.mockReturnValue(of(document(1)));
    store.addNode('note', { x: 0, y: 0 }, { title: 'Pendente' });

    store.flush();

    expect(api.save).toHaveBeenCalledTimes(1);
  });

  it('baixa o áudio só quando pedido e uma única vez', () => {
    clinical.downloadAudio.mockReturnValue(of(new Blob(['x'])));
    const createUrl = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:audio-1');

    expect(store.audioUrl('a-1')).toBeNull();
    store.loadAudio('a-1');
    store.loadAudio('a-1');

    expect(clinical.downloadAudio).toHaveBeenCalledTimes(1);
    expect(store.audioUrl('a-1')).toBe('blob:audio-1');
    createUrl.mockRestore();
  });
});
