import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';

import { LandingPage } from './landing.page';

describe('LandingPage', () => {
  async function render() {
    await TestBed.configureTestingModule({
      imports: [LandingPage],
      providers: [provideRouter([])],
    }).compileComponents();

    const fixture = TestBed.createComponent(LandingPage);
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  }

  it('apresenta o produto com um único h1 e leva ao login e ao cadastro', async () => {
    const { element } = await render();

    expect(element.querySelectorAll('h1').length).toBe(1);
    expect(element.querySelector('h1')?.textContent).toContain('O consultório inteiro');
    expect(element.querySelector('a[href="/login"]')).not.toBeNull();
    expect(element.querySelector('a[href="/cadastro"]')).not.toBeNull();
    expect(element.querySelectorAll('.lp-steps__list li').length).toBe(4);
    expect(element.textContent).toContain('Não utilize dados reais de pacientes');
  });

  it('rola até a seção do link interno sem navegar', async () => {
    const { element } = await render();
    const section = element.querySelector<HTMLElement>('#seguranca')!;
    const scroll = vi.fn();
    section.scrollIntoView = scroll;
    document.body.appendChild(element);

    const link = element.querySelector<HTMLAnchorElement>('.lp-nav__links a[href="#seguranca"]')!;
    const event = new MouseEvent('click', { bubbles: true, cancelable: true });
    link.dispatchEvent(event);

    expect(event.defaultPrevented).toBe(true);
    expect(scroll).toHaveBeenCalledTimes(1);
    element.remove();
  });
});
