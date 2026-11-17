import { registerLocaleData } from '@angular/common';
import localePt from '@angular/common/locales/pt';
import { DEFAULT_CURRENCY_CODE, LOCALE_ID, Provider } from '@angular/core';

registerLocaleData(localePt, 'pt-BR');

/** Mesmo locale/moeda do app.config, para specs que renderizam valores em BRL. */
export const PT_BR_TEST_PROVIDERS: Provider[] = [
  { provide: LOCALE_ID, useValue: 'pt-BR' },
  { provide: DEFAULT_CURRENCY_CODE, useValue: 'BRL' },
];
