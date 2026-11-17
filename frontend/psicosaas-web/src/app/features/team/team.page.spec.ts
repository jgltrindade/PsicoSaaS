import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { of } from 'rxjs';

import { OrganizationRole } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import { MemberDialogComponent } from './member-dialog.component';
import { Invitation, TeamMember } from './team.service';
import { TeamPage } from './team.page';

describe('TeamPage', () => {
  const members: TeamMember[] = [
    { membershipId: 'm-1', userId: 'u-1', fullName: 'Carla Mendes', email: 'carla@demo.test', roles: ['Owner'], isActive: true, isCurrentUser: true },
  ];
  const invitation: Invitation = {
    id: 'i-1',
    email: 'nova@demo.test',
    fullName: 'Pessoa Nova',
    roles: ['Psychologist'],
    status: 'Pending',
    createdAtUtc: '2030-01-07T12:00:00Z',
    expiresAtUtc: '2030-01-14T12:00:00Z',
  };
  const open = vi.fn();

  async function render(invitations: Invitation[]) {
    open.mockReset();
    TestBed.configureTestingModule({
      imports: [TeamPage],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { hasAnyRole: (...r: OrganizationRole[]) => r.includes('Owner') } },
      ],
    });
    TestBed.overrideProvider(MatDialog, { useValue: { open } });
    const fixture = TestBed.createComponent(TeamPage);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.expectOne('/api/team/members').flush(members);
    http.expectOne('/api/team/invitations').flush(invitations);
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, http, element: fixture.nativeElement as HTMLElement };
  }

  it('lista convites pendentes e cancela um convite', async () => {
    const { fixture, http, element } = await render([invitation]);

    const list = element.querySelector('[data-testid="invitations"]')!;
    expect(list.textContent).toContain('Pessoa Nova');
    expect(list.textContent).toContain('14/01/2030');

    element.querySelector<HTMLButtonElement>('button[aria-label="Cancelar convite de nova@demo.test"]')!.click();
    http.expectOne({ method: 'POST', url: '/api/team/invitations/i-1/revoke' }).flush({ ...invitation, status: 'Revoked' });
    http.expectOne('/api/team/members').flush(members);
    http.expectOne('/api/team/invitations').flush([]);
    fixture.detectChanges();

    expect(element.querySelector('[data-testid="invitations"]')).toBeNull();
    http.verify();
  });

  it('o botão principal abre o diálogo de convite (sem senha inicial)', async () => {
    const { element } = await render([]);
    open.mockReturnValue({ afterClosed: () => of(undefined) });

    const button = [...element.querySelectorAll('button')].find((b) => b.textContent?.includes('Convidar membro'))!;
    button.click();

    expect(open).toHaveBeenCalledWith(MemberDialogComponent, expect.objectContaining({ data: { member: undefined, canGrantOwner: true } }));
  });
});
