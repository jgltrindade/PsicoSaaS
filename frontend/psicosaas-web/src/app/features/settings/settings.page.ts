import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';

import { OrganizationType } from '../../core/auth/auth.models';
import { toApiError } from '../../core/http/api-error';
import { WHATSAPP_PROVIDER_LABELS, WhatsAppProvider } from '../finance/whatsapp.models';
import { ORGANIZATION_TYPE_LABELS } from '../../shared/labels';
import { UnitsCardComponent } from './units-card.component';

export interface OrganizationSettings {
  id: string;
  name: string;
  type: OrganizationType;
  paymentInstructions: string | null;
  whatsAppProvider: WhatsAppProvider;
  /** Política do servidor (Scheduling__AllowOverlappingAppointments); somente leitura. */
  allowsOverlappingAppointments: boolean;
  canEdit: boolean;
}

/** Dados da organização, instruções de pagamento usadas no lembrete, modo do WhatsApp e política de agenda. */
@Component({
  selector: 'app-settings-page',
  imports: [ReactiveFormsModule, UnitsCardComponent, MatCardModule, MatFormFieldModule, MatInputModule, MatButtonModule, MatProgressBarModule],
  template: `
    <header class="page-header">
      <div>
        <h1 class="page-header__title">Configurações</h1>
        <p class="page-header__subtitle">Organização ativa, unidades de atendimento e mensagens de cobrança.</p>
      </div>
    </header>

    @if (loading()) {
      <mat-progress-bar mode="indeterminate" aria-label="Carregando configurações" />
    }
    @if (errorMessage(); as message) {
      <p class="page-error" role="alert">{{ message }}</p>
    }

    @if (settings(); as s) {
      <div class="settings-grid">
        <mat-card appearance="outlined">
          <mat-card-header>
            <mat-card-title>Organização</mat-card-title>
            <mat-card-subtitle>{{ typeLabels[s.type] }}</mat-card-subtitle>
          </mat-card-header>
          <mat-card-content>
            <form [formGroup]="form" (ngSubmit)="save()" novalidate class="settings-form">
              <mat-form-field appearance="outline">
                <mat-label>Nome da organização</mat-label>
                <input matInput formControlName="name" required />
                @if (form.controls.name.invalid) {
                  <mat-error>Informe um nome entre 2 e 200 caracteres.</mat-error>
                }
              </mat-form-field>
              <mat-form-field appearance="outline">
                <mat-label>Instruções de pagamento (opcional)</mat-label>
                <textarea matInput formControlName="paymentInstructions" rows="3" maxlength="300" data-testid="payment-instructions"></textarea>
                <mat-hint>Incluídas no lembrete por WhatsApp (ex.: chave PIX ou link de pagamento). Não use dados clínicos.</mat-hint>
                <mat-hint align="end">{{ form.controls.paymentInstructions.value.length }}/300</mat-hint>
              </mat-form-field>
              @if (s.canEdit) {
                <div class="actions">
                  <button mat-flat-button type="submit" [disabled]="saving()">Salvar</button>
                </div>
              } @else {
                <p class="muted">Somente proprietário(a) ou administração podem alterar estes dados.</p>
              }
            </form>
          </mat-card-content>
        </mat-card>

        <mat-card appearance="outlined">
          <mat-card-header><mat-card-title>WhatsApp</mat-card-title></mat-card-header>
          <mat-card-content>
            <p><strong>Modo em uso: </strong><span data-testid="whatsapp-mode">{{ providerLabels[s.whatsAppProvider] }}</span></p>
            @if (s.whatsAppProvider === 'Demo') {
              <p class="muted">
                As mensagens são registradas como <strong>simuladas</strong> e o sistema gera um link wa.me para abrir o
                WhatsApp e enviar manualmente. Nenhuma mensagem é enviada automaticamente.
              </p>
            } @else {
              <p class="muted">
                As mensagens são enviadas pela API oficial (WhatsApp Cloud API) usando o modelo aprovado configurado no servidor.
              </p>
            }
            <p class="muted">
              O modo é definido no servidor (<code>WhatsApp__Provider</code>); credenciais da Meta ficam apenas em variáveis de
              ambiente ou User Secrets.
            </p>
          </mat-card-content>
        </mat-card>

        <mat-card appearance="outlined">
          <mat-card-header><mat-card-title>Agenda</mat-card-title></mat-card-header>
          <mat-card-content>
            <p><strong>Consultas sobrepostas do mesmo profissional: </strong><span data-testid="overlap-policy">{{ s.allowsOverlappingAppointments ? 'Permitidas' : 'Bloqueadas' }}</span></p>
            @if (s.allowsOverlappingAppointments) {
              <p class="muted">
                O servidor aceita mais de uma consulta ativa no mesmo horário para o mesmo profissional (ex.: atendimentos em
                grupo). As demais regras da agenda continuam valendo.
              </p>
            } @else {
              <p class="muted">Um profissional não pode ter duas consultas ativas no mesmo horário.</p>
            }
            <p class="muted">A regra é definida no servidor (<code>Scheduling__AllowOverlappingAppointments</code>).</p>
          </mat-card-content>
        </mat-card>

        @if (s.canEdit) {
          <app-units-card />
        }
      </div>
    }
  `,
  styles: `
    .settings-grid {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(340px, 1fr));
      gap: 16px;
    }
    .settings-form {
      display: flex;
      flex-direction: column;
      margin-top: 8px;
    }
    .actions {
      display: flex;
      justify-content: flex-end;
    }
    .muted {
      color: var(--mat-sys-on-surface-variant);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SettingsPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly typeLabels = ORGANIZATION_TYPE_LABELS;
  protected readonly providerLabels = WHATSAPP_PROVIDER_LABELS;
  protected readonly settings = signal<OrganizationSettings | null>(null);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected readonly form = inject(NonNullableFormBuilder).group({
    name: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(200)]],
    paymentInstructions: ['', Validators.maxLength(300)],
  });

  ngOnInit(): void {
    this.http.get<OrganizationSettings>('/api/organizations/current/settings').subscribe({
      next: (settings) => this.apply(settings),
      error: (error: unknown) => {
        this.loading.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }

  protected save(): void {
    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    this.saving.set(true);
    this.errorMessage.set(null);
    this.http
      .put<OrganizationSettings>('/api/organizations/current/settings', {
        name: value.name.trim(),
        paymentInstructions: value.paymentInstructions.trim() || null,
      })
      .subscribe({
        next: (settings) => {
          this.saving.set(false);
          this.apply(settings);
          this.snackBar.open('Configurações salvas. O nome no menu é atualizado no próximo acesso.', 'Fechar', { duration: 5000 });
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.errorMessage.set(toApiError(error).userMessage);
        },
      });
  }

  private apply(settings: OrganizationSettings): void {
    this.settings.set(settings);
    this.loading.set(false);
    this.form.reset({ name: settings.name, paymentInstructions: settings.paymentInstructions ?? '' });
    if (settings.canEdit) {
      this.form.enable();
    } else {
      this.form.disable();
    }
  }
}
