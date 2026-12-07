import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';

import { ClinicalService } from '../clinical/clinical.service';
import { MindMapCanvasComponent } from './mind-map-canvas.component';
import { MindMapDocument } from './mind-map.models';
import { MindMapService } from './mind-map.service';
import { MindMapStore } from './mind-map.store';

describe('MindMapCanvasComponent', () => {
  const api = { get: vi.fn(), save: vi.fn(), material: vi.fn(), uploadImage: vi.fn(), downloadImage: vi.fn() };
  let fixture: ComponentFixture<MindMapCanvasComponent>;
  let element: HTMLElement;
  let store: MindMapStore;

  const existing: MindMapDocument = {
    version: 3,
    nodes: [
      { id: 'a', kind: 'focus', x: 0, y: 0, title: 'Rotina e trabalho', text: null, color: null, audioId: null, imageId: null, recordId: null },
      { id: 'b', kind: 'note', x: 300, y: 0, title: 'Sono', text: 'Dorme melhor', color: 'yellow', audioId: null, imageId: null, recordId: null },
    ],
    edges: [],
    updatedAtUtc: null,
    updatedByName: null,
  };

  async function render(layout: 'inline' | 'expanded' = 'inline'): Promise<void> {
    Object.values(api).forEach((fn) => fn.mockReset());
    api.get.mockReturnValue(of(existing));
    api.save.mockReturnValue(of({ ...existing, version: 4 }));
    api.material.mockReturnValue(of({ records: [], audios: [], images: [] }));

    await TestBed.configureTestingModule({
      imports: [MindMapCanvasComponent],
      providers: [MindMapStore, { provide: MindMapService, useValue: api }, { provide: ClinicalService, useValue: { get: vi.fn(), downloadAudio: vi.fn() } }],
    }).compileComponents();
    store = TestBed.inject(MindMapStore);
    store.load('p-1');
    fixture = TestBed.createComponent(MindMapCanvasComponent);
    fixture.componentRef.setInput('layout', layout);
    fixture.detectChanges();
    await fixture.whenStable();
    element = fixture.nativeElement as HTMLElement;
  }

  const nodes = () => Array.from(element.querySelectorAll<HTMLElement>('[data-testid="mm-node"]'));

  function pointer(target: Element, type: string, x = 0, y = 0): void {
    target.dispatchEvent(new PointerEvent(type, { bubbles: true, button: 0, clientX: x, clientY: y }));
  }

  it('desenha os blocos com tipo e título acessíveis', async () => {
    await render();

    expect(nodes().map((n) => n.getAttribute('aria-label'))).toEqual(['Tema central: Rotina e trabalho', 'Nota: Sono']);
    expect(element.querySelector('[data-testid="mm-status"]')?.textContent).toContain('Salvo');
    expect(element.querySelector('[data-testid="mm-expand"]')).not.toBeNull();
  });

  it('adiciona nota pela barra e abre o painel de edição do bloco', async () => {
    await render();

    element.querySelector<HTMLButtonElement>('[data-testid="mm-add-note"]')!.click();
    fixture.detectChanges();

    expect(nodes().length).toBe(3);
    const title = element.querySelector<HTMLInputElement>('[data-testid="mm-title"]')!;
    expect(title.value).toBe('Nova nota');
    title.value = 'Trabalho';
    title.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(store.selectedNode()?.title).toBe('Trabalho');
  });

  it('conecta dois blocos no modo de conexão', async () => {
    await render();

    element.querySelector<HTMLButtonElement>('[data-testid="mm-connect"]')!.click();
    fixture.detectChanges();
    pointer(nodes()[0], 'pointerdown');
    fixture.detectChanges();
    pointer(nodes()[1], 'pointerdown');
    fixture.detectChanges();

    expect(store.edges()).toEqual([expect.objectContaining({ from: 'a', to: 'b' })]);
    expect(element.querySelectorAll('.mm__edge').length).toBe(1);

    // O modo continua ativo para ligar outro par; Esc encerra.
    expect(element.querySelector('.mm__hint')).not.toBeNull();
    element.querySelector<HTMLElement>('[data-testid="mm-viewport"]')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    fixture.detectChanges();
    expect(element.querySelector('.mm__hint')).toBeNull();
  });

  it('arrasta um bloco pelo ponteiro e move com as setas do teclado', async () => {
    await render();

    pointer(nodes()[1], 'pointerdown', 100, 100);
    window.dispatchEvent(new PointerEvent('pointermove', { clientX: 140, clientY: 130 }));
    window.dispatchEvent(new PointerEvent('pointerup', { clientX: 140, clientY: 130 }));
    expect(store.nodes()[1]).toMatchObject({ x: 340, y: 30 });

    nodes()[1].dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    expect(store.nodes()[1].x).toBe(350);
  });

  it('remove o bloco com Delete e pelo painel', async () => {
    await render();

    nodes()[1].dispatchEvent(new KeyboardEvent('keydown', { key: 'Delete', bubbles: true }));
    fixture.detectChanges();
    expect(nodes().length).toBe(1);

    pointer(nodes()[0], 'pointerdown');
    window.dispatchEvent(new PointerEvent('pointerup'));
    fixture.detectChanges();
    element.querySelector<HTMLButtonElement>('[data-testid="mm-remove"]')!.click();
    fixture.detectChanges();
    expect(nodes().length).toBe(0);
    expect(element.textContent).toContain('Mapa vazio');
  });

  it('no modo ampliado não oferece "Ampliar"', async () => {
    await render('expanded');
    expect(element.querySelector('[data-testid="mm-expand"]')).toBeNull();
  });
});
