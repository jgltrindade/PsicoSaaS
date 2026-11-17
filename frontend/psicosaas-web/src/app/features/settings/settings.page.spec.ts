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
    canEdit: true,
  };

  async function render(initial: OrganizationSettings) {
    await TestBed.configureTestingModule({
      imports: [SettingsPage],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    const fixture = TestBed.createComponent(SettingsPage);
    const httpTesting = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    httpTesting.expectOne('/api/organizations/current/settings').flush(initial);
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, httpTesting, element: fixture.nativeElement as HTMLElement };
  }

  it('mostra o modo Demo e salva instruções de pagamento', async () => {
    const { fixture, httpTesting, element } = await render(settings);

    expect(element.querySelector('[data-testid="whatsapp-mode"]')?.textContent).toContain('Demonstração');
    expect(element.textContent).toContain('simuladas');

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

  it('sem permissão de edição, o formulário fica desabilitado', async () => {
    const { element } = await render({ ...settings, canEdit: false });

    expect(element.querySelector<HTMLTextAreaElement>('[data-testid="payment-instructions"]')!.disabled).toBe(true);
    expect(element.querySelector('button[type="submit"]')).toBeNull();
    expect(element.textContent).toContain('Somente proprietário(a) ou administração');
  });
});
