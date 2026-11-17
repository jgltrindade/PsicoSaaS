import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { OrganizationSettings, SettingsPage } from './settings.page';

describe('SettingsPage', () => {
  const settings: OrganizationSettings = {
    id: 'o-1',
    name: 'Clínica Teste',
    type: 'Clinic',
    paymentInstructions: 'PIX: pix@exemplo.test',
    whatsAppProvider: 'Demo',
    allowsOverlappingAppointments: false,
    canEdit: true,
  };

  async function render(initial: OrganizationSettings, units: object[] = []) {
    await TestBed.configureTestingModule({
      imports: [SettingsPage],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    const fixture = TestBed.createComponent(SettingsPage);
    const httpTesting = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    httpTesting.expectOne('/api/organizations/current/settings').flush(initial);
    fixture.detectChanges();
    httpTesting.match((r) => r.url === '/api/units').forEach((r) => r.flush(units));
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, httpTesting, element: fixture.nativeElement as HTMLElement };
  }

  it('mostra o modo Demo e salva instruções de pagamento', async () => {
    const { fixture, httpTesting, element } = await render(settings);

    expect(element.querySelector('[data-testid="whatsapp-mode"]')?.textContent).toContain('Demonstração');
    expect(element.textContent).toContain('simuladas');
    expect(element.querySelector('[data-testid="overlap-policy"]')?.textContent).toContain('Bloqueadas');

    const textarea = element.querySelector<HTMLTextAreaElement>('[data-testid="payment-instructions"]')!;
    textarea.value = '  Link: https://pagamento.exemplo.test  ';
    textarea.dispatchEvent(new Event('input'));
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();

    const put = httpTesting.expectOne({ method: 'PUT', url: '/api/organizations/current/settings' });
    expect(put.request.body).toEqual({ name: 'Clínica Teste', paymentInstructions: 'Link: https://pagamento.exemplo.test' });
    put.flush({ ...settings, paymentInstructions: 'Link: https://pagamento.exemplo.test' });
    fixture.detectChanges();
    httpTesting.verify();
  });

  it('lista unidades, adiciona uma nova e desativa outra', async () => {
    const centro = { id: 'u-1', name: 'Unidade Centro', address: 'Rua Fictícia, 1', isActive: true };
    const { fixture, httpTesting, element } = await render(settings, [centro]);

    expect(element.querySelectorAll('[data-testid="unit-item"]').length).toBe(1);
    expect(element.textContent).toContain('Rua Fictícia, 1');

    const name = element.querySelector<HTMLInputElement>('[data-testid="unit-name"]')!;
    name.value = '  Unidade Norte ';
    name.dispatchEvent(new Event('input'));
    const unitsForm = name.closest('form')!;
    unitsForm.dispatchEvent(new Event('submit'));

    const post = httpTesting.expectOne({ method: 'POST', url: '/api/units' });
    expect(post.request.body).toEqual({ name: 'Unidade Norte', address: null, isActive: true });
    post.flush({ id: 'u-2', name: 'Unidade Norte', address: null, isActive: true });
    fixture.detectChanges();
    expect(element.querySelectorAll('[data-testid="unit-item"]').length).toBe(2);

    element.querySelector<HTMLButtonElement>('button[aria-label="Desativar Unidade Centro"]')!.click();
    const put = httpTesting.expectOne({ method: 'PUT', url: '/api/units/u-1' });
    expect(put.request.body).toEqual({ name: 'Unidade Centro', address: 'Rua Fictícia, 1', isActive: false });
    put.flush({ ...centro, isActive: false });
    fixture.detectChanges();
    expect(element.textContent).toContain('Inativa');
    httpTesting.verify();
  });

  it('sem permissão de edição, o formulário fica desabilitado', async () => {
    const { element } = await render({ ...settings, canEdit: false });

    expect(element.querySelector<HTMLTextAreaElement>('[data-testid="payment-instructions"]')!.disabled).toBe(true);
    expect(element.querySelector('button[type="submit"]')).toBeNull();
    expect(element.textContent).toContain('Somente proprietário(a) ou administração');
  });

  it('mostra quando o servidor permite consultas sobrepostas', async () => {
    const { element } = await render({ ...settings, allowsOverlappingAppointments: true });

    expect(element.querySelector('[data-testid="overlap-policy"]')?.textContent).toContain('Permitidas');
    expect(element.textContent).toContain('Scheduling__AllowOverlappingAppointments');
  });
});
