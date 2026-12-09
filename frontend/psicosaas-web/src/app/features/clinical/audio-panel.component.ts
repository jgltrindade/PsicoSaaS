import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  OnInit,
  afterNextRender,
  computed,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';

import { toApiError } from '../../core/http/api-error';
import { dateKeyOf, formatDateKey, timeOf } from '../../core/time/sao-paulo-time';
import { extensionFor, formatBytes, formatDuration, pickRecordingMimeType } from './audio-utils';
import { AUDIO_MAX_SIZE_BYTES, AudioRecording } from './clinical.models';
import { ClinicalService } from './clinical.service';

/** Barras da onda do reprodutor. */
const PLAYER_BARS = 40;

/** Limite de tempo por gravação; também há o limite de tamanho (25 MB). */
const MAX_RECORDING_SECONDS = 60 * 60;

/**
 * Gravação (MediaRecorder) e envio de áudio do atendimento. O botão de gravar só é habilitado
 * após a confirmação de ciência/autorização. O áudio é enviado à API, que o criptografa antes de
 * gravar em disco; a reprodução busca o arquivo autenticado e o expõe por URL temporária (blob:).
 */
@Component({
  selector: 'app-audio-panel',
  imports: [FormsModule, MatButtonModule, MatCheckboxModule, MatIconModule, MatProgressBarModule],
  templateUrl: './audio-panel.component.html',
  styleUrl: './audio-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AudioPanelComponent implements OnInit {
  private readonly clinical = inject(ClinicalService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  readonly appointmentId = input.required<string>();
  /** Gravar/enviar: apenas o psicólogo da consulta, com consulta não cancelada. */
  readonly canRecord = input(false);

  protected readonly recordingSupported =
    typeof MediaRecorder !== 'undefined' && !!navigator.mediaDevices?.getUserMedia;
  protected readonly maxSizeLabel = formatBytes(AUDIO_MAX_SIZE_BYTES);

  protected readonly consent = signal(false);
  protected readonly recordings = signal<AudioRecording[]>([]);
  protected readonly isRecording = signal(false);
  /** Gravando agora: a tela de atendimento mantém o painel à vista enquanto isso. */
  readonly recording = this.isRecording.asReadonly();
  /** Alturas da onda decorativa exibida durante a gravação (não é o nível real do microfone). */
  protected readonly waveBars = [12, 22, 34, 18, 40, 28, 14, 30, 44, 24, 16, 36, 20, 10, 26, 38, 22, 12, 30, 42, 18, 28, 14, 34, 20, 26, 16, 32];
  protected readonly elapsedSeconds = signal(0);
  protected readonly uploading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly playingId = signal<string | null>(null);
  protected readonly playbackUrl = signal<string | null>(null);
  protected readonly playbackTime = signal(0);
  protected readonly playbackDuration = signal(0);
  protected readonly playbackPaused = signal(true);
  protected readonly playbackEnded = signal(false);
  protected readonly playbackProgress = computed(() =>
    this.playbackDuration() > 0 ? Math.min(1, this.playbackTime() / this.playbackDuration()) : 0,
  );
  private readonly waves = new Map<string, number[]>();
  /** Só a gravação em reprodução tem o elemento audio montado. */
  private readonly player = viewChild<ElementRef<HTMLAudioElement>>('player');
  /** Gravação cuja exclusão aguarda confirmação na própria tela (sem janela nativa do navegador). */
  protected readonly confirmingId = signal<string | null>(null);
  protected readonly deletingId = signal<string | null>(null);
  protected readonly elapsedLabel = computed(() => {
    const seconds = this.elapsedSeconds();
    return `${String(Math.floor(seconds / 60)).padStart(2, '0')}:${String(seconds % 60).padStart(2, '0')}`;
  });

  private recorder: MediaRecorder | null = null;
  private stream: MediaStream | null = null;
  private chunks: Blob[] = [];
  private recordedBytes = 0;
  private timer: ReturnType<typeof setInterval> | null = null;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.stopTracks();
      this.clearTimer();
      this.releasePlayback();
    });
  }

  ngOnInit(): void {
    this.load();
  }

  protected formatDuration = formatDuration;
  protected formatBytes = formatBytes;

  protected formatInstant(value: string): string {
    return `${formatDateKey(dateKeyOf(value), { day: '2-digit', month: '2-digit', year: 'numeric' })} ${timeOf(value)}`;
  }

  protected async startRecording(): Promise<void> {
    if (!this.consent() || this.isRecording()) {
      return;
    }

    const mimeType = pickRecordingMimeType((type) => MediaRecorder.isTypeSupported(type));
    if (!mimeType) {
      this.errorMessage.set('Este navegador não grava áudio em formato compatível. Envie um arquivo.');
      return;
    }

    try {
      this.stream = await navigator.mediaDevices.getUserMedia({ audio: true });
    } catch {
      this.errorMessage.set('Não foi possível acessar o microfone. Verifique a permissão do navegador.');
      return;
    }

    this.errorMessage.set(null);
    this.chunks = [];
    this.recordedBytes = 0;
    this.elapsedSeconds.set(0);
    this.recorder = new MediaRecorder(this.stream, { mimeType });
    this.recorder.ondataavailable = (event) => {
      if (event.data.size > 0) {
        this.chunks.push(event.data);
        this.recordedBytes += event.data.size;
        if (this.recordedBytes >= AUDIO_MAX_SIZE_BYTES * 0.95) {
          this.stopRecording();
        }
      }
    };
    this.recorder.onstop = () => this.onRecordingStopped(mimeType);
    this.recorder.start(1000);
    this.isRecording.set(true);
    this.timer = setInterval(() => {
      this.elapsedSeconds.update((s) => s + 1);
      if (this.elapsedSeconds() >= MAX_RECORDING_SECONDS) {
        this.stopRecording();
      }
    }, 1000);
  }

  protected stopRecording(): void {
    if (this.recorder && this.recorder.state !== 'inactive') {
      this.recorder.stop();
    }
    this.clearTimer();
    this.isRecording.set(false);
  }

  protected onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) {
      return;
    }
    if (file.size > AUDIO_MAX_SIZE_BYTES) {
      this.errorMessage.set(`O arquivo deve ter até ${this.maxSizeLabel}.`);
      return;
    }
    this.upload(file, file.name, null);
  }

  protected play(recording: AudioRecording): void {
    this.releasePlayback();
    this.playingId.set(recording.id);
    this.playbackTime.set(0);
    this.playbackDuration.set(recording.durationSeconds ?? 0);
    this.playbackPaused.set(true);
    this.playbackEnded.set(false);
    this.clinical.downloadAudio(recording.id).subscribe({
      next: (blob) => this.playbackUrl.set(URL.createObjectURL(blob)),
      error: (error: unknown) => {
        this.playingId.set(null);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }

  /**
   * Alturas da onda do reprodutor. É uma forma decorativa e estável por gravação (derivada do id),
   * não a amplitude real do áudio, que exigiria decodificar o arquivo inteiro no navegador.
   */
  protected waveFor(recordingId: string): number[] {
    let wave = this.waves.get(recordingId);
    if (!wave) {
      let seed = [...recordingId].reduce((hash, char) => (hash * 31 + char.charCodeAt(0)) >>> 0, 7);
      wave = Array.from({ length: PLAYER_BARS }, () => {
        seed = (seed * 1103515245 + 12345) >>> 0;
        return 8 + (seed % 37);
      });
      this.waves.set(recordingId, wave);
    }
    return wave;
  }

  /** Arquivos do MediaRecorder (webm) costumam informar duração infinita: usa a registrada na API. */
  protected onPlaybackDuration(player: HTMLAudioElement, recording: AudioRecording): void {
    this.playbackDuration.set(Number.isFinite(player.duration) && player.duration > 0 ? player.duration : (recording.durationSeconds ?? 0));
  }

  protected togglePlayback(): void {
    const player = this.player()?.nativeElement;
    if (!player) {
      return;
    }
    if (player.paused) {
      void player.play();
    } else {
      player.pause();
    }
  }

  protected seek(event: Event): void {
    const player = this.player()?.nativeElement;
    if (!player) {
      return;
    }
    const value = Number((event.target as HTMLInputElement).value);
    player.currentTime = value;
    this.playbackTime.set(value);
  }

  /** Duração antes de tocar: a registrada na API; arquivos enviados podem não tê-la. */
  protected totalLabel(recording: AudioRecording): string {
    return recording.durationSeconds ? this.clock(recording.durationSeconds) : '--:--';
  }

  protected playLabel(recording: AudioRecording, active: boolean, loaded: boolean): string {
    if (!active) {
      return `Ouvir gravação de ${this.formatInstant(recording.createdAtUtc)}`;
    }
    if (!loaded) {
      return 'Carregando áudio';
    }
    return this.playbackEnded() ? 'Ouvir de novo' : this.playbackPaused() ? 'Continuar' : 'Pausar';
  }

  protected clock(totalSeconds: number): string {
    const seconds = Math.max(0, Math.floor(totalSeconds));
    return `${String(Math.floor(seconds / 60)).padStart(2, '0')}:${String(seconds % 60).padStart(2, '0')}`;
  }

  protected askRemove(recording: AudioRecording): void {
    this.confirmingId.set(recording.id);
    this.focusAfterRender(`[data-recording-id="${recording.id}"] [data-testid="audio-cancel-delete"]`);
  }

  protected cancelRemove(): void {
    const id = this.confirmingId();
    this.confirmingId.set(null);
    this.focusAfterRender(`[data-recording-id="${id}"] [data-testid="audio-delete"]`);
  }

  protected remove(recording: AudioRecording): void {
    this.deletingId.set(recording.id);
    this.errorMessage.set(null);
    this.clinical.deleteAudio(recording.id).subscribe({
      next: () => {
        this.deletingId.set(null);
        this.confirmingId.set(null);
        if (this.playingId() === recording.id) {
          this.releasePlayback();
        }
        this.snackBar.open('Gravação excluída.', 'Fechar', { duration: 3000 });
        this.load();
      },
      error: (error: unknown) => {
        this.deletingId.set(null);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }

  private focusAfterRender(selector: string): void {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), { injector: this.injector });
  }

  private onRecordingStopped(mimeType: string): void {
    this.stopTracks();
    const blob = new Blob(this.chunks, { type: mimeType });
    this.chunks = [];
    if (blob.size > 0) {
      this.upload(blob, `gravacao.${extensionFor(mimeType)}`, this.elapsedSeconds());
    }
  }

  private upload(file: Blob, fileName: string, durationSeconds: number | null): void {
    this.uploading.set(true);
    this.errorMessage.set(null);
    this.clinical.uploadAudio(this.appointmentId(), file, fileName, durationSeconds).subscribe({
      next: () => {
        this.uploading.set(false);
        this.snackBar.open('Áudio salvo com criptografia.', 'Fechar', { duration: 3000 });
        this.load();
      },
      error: (error: unknown) => {
        this.uploading.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }

  private load(): void {
    this.clinical.listAudio(this.appointmentId()).subscribe({
      next: (list) => this.recordings.set(list),
      error: (error: unknown) => this.errorMessage.set(toApiError(error).userMessage),
    });
  }

  private releasePlayback(): void {
    const url = this.playbackUrl();
    if (url) {
      URL.revokeObjectURL(url);
    }
    this.playbackUrl.set(null);
    this.playingId.set(null);
  }

  private stopTracks(): void {
    this.stream?.getTracks().forEach((track) => track.stop());
    this.stream = null;
  }

  private clearTimer(): void {
    if (this.timer) {
      clearInterval(this.timer);
      this.timer = null;
    }
  }
}
