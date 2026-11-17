import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatAutocompleteModule } from '@angular/material/autocomplete';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatRadioModule } from '@angular/material/radio';
import { MatSelectModule } from '@angular/material/select';
import { debounceTime, distinctUntilChanged, filter, switchMap } from 'rxjs';

import { AuthService } from '../../core/auth/auth.service';
import { toApiError } from '../../core/http/api-error';
import { dateKeyOf, timeOf, toOffsetIso } from '../../core/time/sao-paulo-time';
import { Professional } from '../patients/patients.models';
import { PatientsService } from '../patients/patients.service';
import { UnitsService } from '../settings/units.service';
import { Appointment, AppointmentModality, MODALITY_LABELS } from './agenda.models';
import { AppointmentsService } from './appointments.service';

interface UnitOption {
  id: string;
  label: string;
}

export interface PatientOption {
  id: string;
  fullName: string;
  professionals: Professional[];
}

export interface AppointmentFormDialogData {
  /** Edição/reagendamento quando presente. */
  appointment?: Appointment;
  /** Paciente pré-selecionado (ex.: a partir do detalhe do paciente). */
  patient?: PatientOption;
  date?: string;
  time?: string;
}

export const DURATION_OPTIONS = [30, 45, 50, 60, 90, 120] as const;

@Component({
  selector: 'app-appointment-form-dialog',
  imports: [
    ReactiveFormsModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatRadioModule,
    MatAutocompleteModule,
    MatButtonModule,
  ],
  templateUrl: './appointment-form-dialog.component.html',
  styleUrl: './appointment-form-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppointmentFormDialogComponent implements OnInit {
  protected readonly data = inject<AppointmentFormDialogData>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(MatDialogRef<AppointmentFormDialogComponent, Appointment>);
  private readonly appointments = inject(AppointmentsService);
  private readonly patients = inject(PatientsService);
  private readonly units = inject(UnitsService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly durations = DURATION_OPTIONS;
  protected readonly modalities: { value: AppointmentModality; label: string }[] = [
    { value: 'InPerson', label: MODALITY_LABELS.InPerson },
    { value: 'Online', label: MODALITY_LABELS.Online },
  ];
  protected readonly isEdit = !!this.data.appointment;

  protected readonly patientSearch = new FormControl<string | PatientOption>('', { nonNullable: true });
  protected readonly patientOptions = signal<PatientOption[]>([]);
  protected readonly selectedPatient = signal<PatientOption | null>(this.data.patient ?? null);
  protected readonly saving = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  /** Unidades ativas (e a atual da consulta, mesmo se inativa). Vazio: o campo não aparece. */
  protected readonly unitOptions = signal<UnitOption[]>([]);

  /** Psicólogo sem papel administrativo só agenda para si mesmo. */
  private readonly canManageAny = this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Receptionist');
  private readonly currentUserId = this.auth.session()?.user.id;

  protected readonly professionalOptions = computed(() => {
    const professionals = this.selectedPatient()?.professionals ?? [];
    return this.canManageAny ? professionals : professionals.filter((p) => p.userId === this.currentUserId);
  });

  protected readonly form = inject(NonNullableFormBuilder).group({
    professionalUserId: ['', Validators.required],
    date: [this.data.date ?? '', Validators.required],
    time: [this.data.time ?? '', Validators.required],
    durationMinutes: [50, Validators.required],
    modality: ['InPerson' as AppointmentModality, Validators.required],
    price: [0, [Validators.required, Validators.min(0), Validators.max(100000)]],
    administrativeNotes: ['', Validators.maxLength(1000)],
    unitId: [''],
  });

  ngOnInit(): void {
    const appointment = this.data.appointment;
    this.units.list().subscribe({
      next: (units) => {
        const options = units.map((u) => ({ id: u.id, label: u.name }));
        if (appointment?.unitId && !options.some((o) => o.id === appointment.unitId)) {
          options.push({ id: appointment.unitId, label: `${appointment.unitName ?? 'Unidade'} (inativa)` });
        }
        this.unitOptions.set(options);
      },
    });
    if (appointment) {
      this.form.patchValue({
        professionalUserId: appointment.professionalUserId,
        date: dateKeyOf(appointment.startsAtUtc),
        time: timeOf(appointment.startsAtUtc),
        durationMinutes: appointment.durationMinutes,
        modality: appointment.modality,
        price: appointment.price,
        administrativeNotes: appointment.administrativeNotes ?? '',
        unitId: appointment.unitId ?? '',
      });
      this.patients.get(appointment.patientId).subscribe({
        next: (patient) =>
          this.selectedPatient.set({ id: patient.id, fullName: patient.fullName, professionals: patient.professionals }),
      });
    } else if (this.data.patient) {
      this.selectPatient(this.data.patient);
    }

    this.patientSearch.valueChanges
      .pipe(
        filter((value): value is string => typeof value === 'string'),
        debounceTime(250),
        distinctUntilChanged(),
        switchMap((search) => this.patients.list({ search, status: 'Active', page: 1, pageSize: 10 })),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => this.patientOptions.set(result.items));
  }

  protected displayPatient(value: string | PatientOption | null): string {
    return typeof value === 'string' ? value : (value?.fullName ?? '');
  }

  protected selectPatient(patient: PatientOption): void {
    this.selectedPatient.set(patient);
    const options = this.professionalOptions();
    this.form.controls.professionalUserId.setValue(options.length === 1 ? options[0].userId : '');
  }

  protected save(): void {
    if (!this.selectedPatient()) {
      this.patientSearch.markAsTouched();
      this.errorMessage.set('Selecione o paciente na lista.');
      return;
    }

    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    const schedule = {
      professionalUserId: value.professionalUserId,
      startsAt: toOffsetIso(value.date, value.time),
      durationMinutes: Number(value.durationMinutes),
      modality: value.modality,
      price: Number(value.price),
      administrativeNotes: value.administrativeNotes.trim() || null,
      unitId: value.unitId || null,
    };

    const request = this.data.appointment
      ? this.appointments.update(this.data.appointment.id, schedule)
      : this.appointments.create({ ...schedule, patientId: this.selectedPatient()!.id });

    this.saving.set(true);
    this.errorMessage.set(null);
    request.subscribe({
      next: (appointment) => this.dialogRef.close(appointment),
      error: (error: unknown) => {
        this.saving.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }
}
