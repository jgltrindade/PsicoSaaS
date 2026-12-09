import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';

import { AudioPanelComponent } from './audio-panel.component';
import { AudioRecording } from './clinical.models';
import { ClinicalService } from './clinical.service';

describe('AudioPanelComponent', () => {
  const recording: AudioRecording = {
    id: 'au-1',
    appointmentId: 'a-1',
    authorName: 'Ana Ribeiro',
    contentType: 'audio/webm',
    sizeBytes: 2048,
    durationSeconds: 65,
    consentConfirmedAtUtc: '2030-01-07T12:00:00Z',
    createdAtUtc: '2030-01-07T12:00:00Z',
    canDelete: true,
  };
  const service = { listAudio: vi.fn(), uploadAudio: vi.fn(), downloadAudio: vi.fn(), deleteAudio: vi.fn() };
  let fixture: ComponentFixture<AudioPanelComponent>;
  let element: HTMLElement;

  async function render(canRecord: boolean): Promise<void> {
    Object.values(service).forEach((fn) => fn.mockReset());
    service.listAudio.mockReturnValue(of([recording]));
    await TestBed.configureTestingModule({
      imports: [AudioPanelComponent],
      providers: [{ provide: ClinicalService, useValue: service }],
    }).compileComponents();
    fixture = TestBed.createComponent(AudioPanelComponent);
    fixture.componentRef.setInput('appointmentId', 'a-1');
    fixture.componentRef.setInput('canRecord', canRecord);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    element = fixture.nativeElement as HTMLElement;
  }

  it('lista as gravações da consulta com duração e tamanho', async () => {
    await render(true);

    expect(service.listAudio).toHaveBeenCalledWith('a-1');
    expect(element.textContent).toContain('01:05');
    expect(element.textContent).toContain('2 KB');
  });

  it('mantém gravação e envio desabilitados até a confirmação de consentimento', async () => {
    await render(true);

    const fileInput = element.querySelector<HTMLInputElement>('[data-testid="audio-file"]')!;
    expect(fileInput.disabled).toBe(true);
    const record = element.querySelector<HTMLButtonElement>('[data-testid="audio-record"]');
    if (record) {
      expect(record.disabled).toBe(true);
    }

    element.querySelector<HTMLInputElement>('[data-testid="audio-consent"] input')!.click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element.querySelector<HTMLInputElement>('[data-testid="audio-file"]')!.disabled).toBe(false);
  });

  it('sem permissão de gravar, exibe apenas a lista', async () => {
    await render(false);

    expect(element.querySelector('[data-testid="audio-consent"]')).toBeNull();
    expect(element.querySelector('[data-testid="audio-file"]')).toBeNull();
    expect(element.querySelector('[data-testid="audio-play"]')?.getAttribute('aria-label')).toContain('Ouvir gravação');
  });

  it('mostra o reprodutor de cada gravação já aberto, com o play à esquerda, e só baixa o áudio ao tocar', async () => {
    await render(false);
    service.downloadAudio.mockReturnValue(of(new Blob(['x'], { type: 'audio/webm' })));

    const player = element.querySelector('[data-recording-id="au-1"] .player')!;
    const button = player.querySelector<HTMLButtonElement>('[data-testid="audio-play"]')!;
    expect(button.nextElementSibling?.classList).toContain('player__wave');
    expect(button.getAttribute('aria-label')).toContain('Ouvir gravação de');
    expect(player.querySelectorAll('.player__bars span').length).toBe(40);
    expect(player.querySelector('.player__time')?.textContent).toMatch(/00:00\s*\/\s*01:05/);
    expect(player.querySelector('audio')).toBeNull();
    expect(service.downloadAudio).not.toHaveBeenCalled();

    button.click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(service.downloadAudio).toHaveBeenCalledWith('au-1');
    expect(player.querySelector('audio')).not.toBeNull();
    expect(button.getAttribute('aria-label')).toBe('Continuar');
  });

  it('exclui a gravação só depois da confirmação na própria tela', async () => {
    await render(true);
    service.deleteAudio.mockReturnValue(of(undefined));
    service.listAudio.mockReturnValue(of([]));

    element.querySelector<HTMLButtonElement>('[data-testid="audio-delete"]')!.click();
    fixture.detectChanges();
    expect(service.deleteAudio).not.toHaveBeenCalled();
    expect(element.querySelector('[data-testid="audio-delete-confirmation"]')?.textContent).toContain('não poderá ser recuperado');

    element.querySelector<HTMLButtonElement>('[data-testid="audio-cancel-delete"]')!.click();
    fixture.detectChanges();
    expect(element.querySelector('[data-testid="audio-delete-confirmation"]')).toBeNull();
    expect(service.deleteAudio).not.toHaveBeenCalled();

    element.querySelector<HTMLButtonElement>('[data-testid="audio-delete"]')!.click();
    fixture.detectChanges();
    element.querySelector<HTMLButtonElement>('[data-testid="audio-confirm-delete"]')!.click();
    fixture.detectChanges();

    expect(service.deleteAudio).toHaveBeenCalledWith('au-1');
    expect(element.textContent).toContain('Nenhuma gravação para esta consulta.');
  });
});
