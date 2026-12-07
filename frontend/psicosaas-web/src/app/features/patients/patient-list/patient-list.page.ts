import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleChange, MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorIntl, MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { debounceTime, distinctUntilChanged, merge } from 'rxjs';

import { AuthService } from '../../../core/auth/auth.service';
import { toApiError } from '../../../core/http/api-error';
import { PhonePipe } from '../../../shared/format.pipes';
import { PATIENT_STATUS_LABELS } from '../../../shared/labels';
import { PtBrPaginatorIntl } from '../../../shared/paginator-intl';
import { PatientListItem, PatientStatus } from '../patients.models';
import { PatientsService } from '../patients.service';
import { PatientCardComponent } from './patient-card.component';

export type PatientViewMode = 'table' | 'cards';

/** Preferência local de cada navegador (não vai para a API). */
export const PATIENT_VIEW_KEY = 'psicosaas.patients.view';

function readViewPreference(): PatientViewMode {
  try {
    return localStorage.getItem(PATIENT_VIEW_KEY) === 'cards' ? 'cards' : 'table';
  } catch {
    return 'table';
  }
}

function storeViewPreference(mode: PatientViewMode): void {
  try {
    localStorage.setItem(PATIENT_VIEW_KEY, mode);
  } catch {
    // Sem armazenamento (modo privado ou bloqueado): a escolha vale até sair da página.
  }
}

@Component({
  selector: 'app-patient-list-page',
  imports: [
    NgTemplateOutlet,
    ReactiveFormsModule,
    RouterLink,
    MatButtonToggleModule,
    PatientCardComponent,
    MatTableModule,
    MatPaginatorModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatButtonModule,
    MatIconModule,
    MatProgressBarModule,
    PhonePipe,
  ],
  providers: [{ provide: MatPaginatorIntl, useClass: PtBrPaginatorIntl }],
  templateUrl: './patient-list.page.html',
  styleUrl: './patient-list.page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PatientListPage implements OnInit {
  private readonly patients = inject(PatientsService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);

  protected readonly statusLabels = PATIENT_STATUS_LABELS;
  protected readonly columns = ['fullName', 'phone', 'professionals', 'status'];
  protected readonly pageSizeOptions = [10, 20, 50];

  protected readonly searchControl = new FormControl('', { nonNullable: true });
  protected readonly statusControl = new FormControl<PatientStatus | null>('Active');

  protected readonly items = signal<PatientListItem[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly pageIndex = signal(0);
  protected readonly pageSize = signal(20);
  protected readonly loading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  /** Lista ou cards: troca só a apresentação dos itens já carregados (sem nova requisição). */
  protected readonly viewMode = signal<PatientViewMode>(readViewPreference());

  protected readonly canCreate = computed(() => this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Receptionist', 'Psychologist'));
  /** Os mesmos papéis que cadastram também editam (psicólogo vê só os vinculados); a API valida cada paciente. */
  protected readonly canEdit = this.canCreate;
  protected readonly onlyAssigned = computed(
    () => this.auth.hasAnyRole('Psychologist') && !this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Receptionist', 'Financial'),
  );

  ngOnInit(): void {
    // A busca rápida da página inicial chega como ?busca=; aplicada antes de assinar, não dispara carga extra.
    const initialSearch = this.route.snapshot.queryParamMap.get('busca')?.trim();
    if (initialSearch) {
      this.searchControl.setValue(initialSearch, { emitEvent: false });
    }

    merge(this.searchControl.valueChanges.pipe(debounceTime(300), distinctUntilChanged()), this.statusControl.valueChanges)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.pageIndex.set(0);
        this.load();
      });

    this.load();
  }

  protected onPage(event: PageEvent): void {
    this.pageIndex.set(event.pageIndex);
    this.pageSize.set(event.pageSize);
    this.load();
  }

  protected onViewModeChange(event: MatButtonToggleChange): void {
    const mode: PatientViewMode = event.value === 'cards' ? 'cards' : 'table';
    this.viewMode.set(mode);
    storeViewPreference(mode);
  }

  protected professionalNames(item: PatientListItem): string {
    return item.professionals.map((p) => p.fullName).join(', ') || '—';
  }

  private load(): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    this.patients
      .list({
        search: this.searchControl.value,
        status: this.statusControl.value,
        page: this.pageIndex() + 1,
        pageSize: this.pageSize(),
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.items.set(result.items);
          this.totalCount.set(result.totalCount);
          this.loading.set(false);
        },
        error: (error: unknown) => {
          this.loading.set(false);
          this.errorMessage.set(toApiError(error).userMessage);
        },
      });
  }
}
