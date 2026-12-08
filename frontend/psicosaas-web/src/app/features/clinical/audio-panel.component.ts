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
  protected readonly elapsedSeconds = signal(0);
  protected readonly uploading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly playingId = signal<string | null>(null);
  protected readonly playbackUrl = signal<string | null>(null);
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
    this.clinical.downloadAudio(recording.id).subscribe({
      next: (blob) => this.playbackUrl.set(URL.createObjectURL(blob)),
      error: (error: unknown) => {
        this.playingId.set(null);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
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
