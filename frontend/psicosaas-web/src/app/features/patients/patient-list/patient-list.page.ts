import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleChange, MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorIntl, MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectChange, MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Subscription, debounceTime, distinctUntilChanged } from 'rxjs';

import { AuthService } from '../../../core/auth/auth.service';
import { toApiError } from '../../../core/http/api-error';
import { PhonePipe } from '../../../shared/format.pipes';
import { PtBrPaginatorIntl } from '../../../shared/paginator-intl';
import { Appointment } from '../../agenda/agenda.models';
import { AppointmentFormDialogComponent, AppointmentFormDialogData } from '../../agenda/appointment-form-dialog.component';
import { brl, plural } from '../../finance/finance-format';
import {
  PatientListFilter,
  PatientListItem,
  PatientListQuery,
  PatientListSort,
  PatientSummary,
  PatientStatus,
  Professional,
} from '../patients.models';
import { PatientsService } from '../patients.service';
import { PatientCardComponent, avatarTone, initialsOf } from './patient-card.component';
import { financeCell, lastCell, nextCell, professionalNames } from './patient-list-format';

export type PatientViewMode = 'table' | 'cards';

/** Preferência local de cada navegador (não vai para a API). */
export const PATIENT_VIEW_KEY = 'psicosaas.patients.view';

/** Filtro rápido da página: um por vez, compartilhado pelos quadros de resumo e pelos botões. */
export type QuickFilter = 'active' | 'today' | 'next7' | 'noReturn' | 'overdue' | 'new' | 'inactive' | 'all';

type Tone = 'neutral' | 'warning' | 'error';

interface QuickFilterOption {
  key: QuickFilter;
  label: string;
  count: number;
  tone: Tone;
}

interface SummaryTile {
  key: QuickFilter;
  label: string;
  value: string;
  detail: string;
  tone: Tone;
}

/** Como cada filtro rápido vira parâmetros da API. */
const QUICK_FILTER_QUERY: Readonly<Record<QuickFilter, { status?: PatientStatus; filter?: PatientListFilter }>> = {
  active: { status: 'Active' },
  today: { filter: 'Today' },
  next7: { filter: 'Next7Days' },
  noReturn: { filter: 'NoReturn' },
  overdue: { filter: 'Overdue' },
  new: { filter: 'New' },
  inactive: { status: 'Inactive' },
  all: {},
};

/** Valor do seletor de psicólogo para "sem psicólogo vinculado". */
export const UNASSIGNED = 'unassigned';
/** Valor do seletor de psicólogo para "todos" (um texto, para o campo exibir "Todos"). */
export const ALL_PROFESSIONALS = 'all';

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

/**
 * Lista de pacientes (ADR-034): resumo clicável, filtros rápidos, lista ou cards com última e
 * próxima consulta e, para papéis financeiros, o saldo em aberto. Nenhum dado clínico.
 */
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
  private readonly dialog = inject(MatDialog);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);

  protected readonly pageSizeOptions = [10, 20, 50];
  protected readonly unassignedValue = UNASSIGNED;
  protected readonly allProfessionalsValue = ALL_PROFESSIONALS;
  protected readonly initials = initialsOf;
  protected readonly tone = avatarTone;
  protected readonly professionalNames = professionalNames;

  protected readonly searchControl = new FormControl('', { nonNullable: true });

  protected readonly quickFilter = signal<QuickFilter>('active');
  /** ALL_PROFESSIONALS = todos; UNASSIGNED = sem psicólogo; senão o id do psicólogo. */
  protected readonly professionalFilter = signal<string>(ALL_PROFESSIONALS);
  protected readonly sort = signal<PatientListSort>('Name');

  protected readonly items = signal<PatientListItem[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly pageIndex = signal(0);
  protected readonly pageSize = signal(20);
  protected readonly loading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly summary = signal<PatientSummary | null>(null);
  protected readonly professionals = signal<Professional[]>([]);
  /** "Agora" da última carga: base de "Hoje", "Amanhã" e "há N dias". */
  protected readonly now = signal(new Date());

  /** Lista ou cards: troca só a apresentação dos itens já carregados (sem nova requisição). */
  protected readonly viewMode = signal<PatientViewMode>(readViewPreference());

  protected readonly canCreate = computed(() => this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Receptionist', 'Psychologist'));
  /** Os mesmos papéis que cadastram também editam (psicólogo vê só os vinculados); a API valida cada paciente. */
  protected readonly canEdit = this.canCreate;
  /** Agenda: recepção e administração para todos; psicólogo para as próprias consultas. */
  protected readonly canSchedule = this.canCreate;
  protected readonly canManageAssignments = computed(() => this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Receptionist'));
  protected readonly showFinance = computed(() => this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Financial'));
  protected readonly onlyAssigned = computed(
    () => this.auth.hasAnyRole('Psychologist') && !this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Receptionist', 'Financial'),
  );

  protected readonly columns = computed(() =>
    this.showFinance()
      ? ['patient', 'professionals', 'last', 'next', 'finance', 'status', 'actions']
      : ['patient', 'professionals', 'last', 'next', 'status', 'actions'],
  );

  protected readonly tiles = computed<SummaryTile[]>(() => {
    const s = this.summary();
    if (!s) {
      return [];
    }
    const tiles: SummaryTile[] = [
      { key: 'active', label: 'Ativos', value: `${s.active}`, detail: plural(s.inactive, 'inativo', 'inativos'), tone: 'neutral' },
      {
        key: 'next7',
        label: 'Consulta nos próximos 7 dias',
        value: `${s.next7Days}`,
        detail: `${s.today} hoje`,
        tone: 'neutral',
      },
      {
        key: 'noReturn',
        label: 'Sem retorno marcado',
        value: `${s.noReturn}`,
        detail: `${s.noReturnOver30Days} há mais de 30 dias`,
        tone: 'warning',
      },
    ];
    if (this.showFinance() && s.overdue !== null) {
      tiles.push({
        key: 'overdue',
        label: 'Com cobrança vencida',
        value: `${s.overdue}`,
        detail: `${brl(s.overdueAmount ?? 0)} no total`,
        tone: 'error',
      });
    }
    tiles.push({
      key: 'new',
      label: 'Novos em 30 dias',
      value: `${s.new}`,
      detail: this.onlyAssigned() ? 'vinculados a você' : `${s.noProfessional} sem psicólogo`,
      tone: 'neutral',
    });
    return tiles;
  });

  protected readonly quickFilters = computed<QuickFilterOption[]>(() => {
    const s = this.summary();
    if (!s) {
      return [];
    }
    const options: QuickFilterOption[] = [
      { key: 'active', label: 'Ativos', count: s.active, tone: 'neutral' },
      { key: 'today', label: 'Consulta hoje', count: s.today, tone: 'neutral' },
      { key: 'next7', label: 'Próximos 7 dias', count: s.next7Days, tone: 'neutral' },
      { key: 'noReturn', label: 'Sem retorno', count: s.noReturn, tone: 'warning' },
    ];
    if (this.showFinance() && s.overdue !== null) {
      options.push({ key: 'overdue', label: 'Cobrança vencida', count: s.overdue, tone: 'error' });
    }
    options.push({ key: 'inactive', label: 'Inativos', count: s.inactive, tone: 'neutral' });
    return options;
  });

  private listRequest?: Subscription;
  private summaryRequest?: Subscription;

  ngOnInit(): void {
    // A busca rápida da página inicial chega como ?busca=; aplicada antes de assinar, não dispara carga extra.
    const initialSearch = this.route.snapshot.queryParamMap.get('busca')?.trim();
    if (initialSearch) {
      this.searchControl.setValue(initialSearch, { emitEvent: false });
    }

    this.searchControl.valueChanges
      .pipe(debounceTime(300), distinctUntilChanged(), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.reload());

    if (!this.onlyAssigned()) {
      this.patients
        .professionals()
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({ next: (list) => this.professionals.set(list) });
    }

    this.loadSummary();
    this.load();
  }

  /** Quadros e botões usam o mesmo filtro; clicar no filtro ativo volta para "todos". */
  protected selectQuickFilter(key: QuickFilter): void {
    this.quickFilter.set(this.quickFilter() === key ? 'all' : key);
    this.reload();
  }

  protected onProfessionalChange(event: MatSelectChange): void {
    this.professionalFilter.set(event.value as string);
    this.loadSummary();
    this.reload();
  }

  protected onSortChange(event: MatSelectChange): void {
    this.sort.set(event.value as PatientListSort);
    this.reload();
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

  /** Abre o agendamento com o paciente e os psicólogos dele; ao salvar, recarrega lista e resumo. */
  protected schedule(patient: PatientListItem): void {
    const data: AppointmentFormDialogData = {
      patient: { id: patient.id, fullName: patient.fullName, professionals: patient.professionals },
    };
    this.dialog
      .open<AppointmentFormDialogComponent, AppointmentFormDialogData, Appointment>(AppointmentFormDialogComponent, { data })
      .afterClosed()
      .subscribe((saved) => {
        if (saved) {
          this.loadSummary();
          this.load();
        }
      });
  }

  protected next(item: PatientListItem) {
    return nextCell(item, this.now());
  }

  protected last(item: PatientListItem) {
    return lastCell(item, this.now());
  }

  protected finance(item: PatientListItem) {
    return financeCell(item.balance);
  }

  private reload(): void {
    this.pageIndex.set(0);
    this.load();
  }

  private query(): PatientListQuery {
    return {
      ...QUICK_FILTER_QUERY[this.quickFilter()],
      search: this.searchControl.value,
      professionalUserId: this.selectedProfessionalId(),
      unassigned: this.professionalFilter() === UNASSIGNED,
      sort: this.sort(),
      page: this.pageIndex() + 1,
      pageSize: this.pageSize(),
    };
  }

  private load(): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    // Só a resposta mais recente vale: filtros trocados rápido não sobrepõem o resultado.
    this.listRequest?.unsubscribe();
    this.listRequest = this.patients
      .list(this.query())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.now.set(new Date());
          this.items.set(result.items);
          this.totalCount.set(result.totalCount);
          this.loading.set(false);
        },
        error: (error: unknown) => {
          this.loading.set(false);
          this.items.set([]);
          this.totalCount.set(0);
          this.errorMessage.set(toApiError(error).userMessage);
        },
      });
  }

  /** Id do psicólogo escolhido, ou null para "todos" e "sem psicólogo". */
  private selectedProfessionalId(): string | null {
    const value = this.professionalFilter();
    return value === ALL_PROFESSIONALS || value === UNASSIGNED ? null : value;
  }

  private loadSummary(): void {
    this.summaryRequest?.unsubscribe();
    this.summaryRequest = this.patients
      .summary(this.selectedProfessionalId())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: (summary) => this.summary.set(summary) });
  }
}
