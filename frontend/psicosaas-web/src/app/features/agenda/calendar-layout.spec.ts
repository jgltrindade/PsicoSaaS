import { layoutDayEvents } from './calendar-layout';

describe('layoutDayEvents', () => {
  it('mantém eventos sem sobreposição em uma única coluna', () => {
    const result = layoutDayEvents([
      { item: 'a', start: 540, end: 590 },
      { item: 'b', start: 590, end: 640 },
    ]);

    expect(result.map((e) => [e.item, e.lane, e.lanes])).toEqual([
      ['a', 0, 1],
      ['b', 0, 1],
    ]);
  });

  it('coloca eventos sobrepostos lado a lado e reaproveita colunas livres', () => {
    const result = layoutDayEvents([
      { item: 'a', start: 540, end: 600 },
      { item: 'b', start: 550, end: 610 },
      { item: 'c', start: 600, end: 650 },
    ]);
    const byItem = Object.fromEntries(result.map((e) => [e.item, e]));

    expect(byItem['a'].lane).toBe(0);
    expect(byItem['b'].lane).toBe(1);
    expect(byItem['c'].lane).toBe(0);
    expect(result.every((e) => e.lanes === 2)).toBe(true);
  });

  it('inicia um novo grupo após o fim dos eventos sobrepostos', () => {
    const result = layoutDayEvents([
      { item: 'a', start: 540, end: 600 },
      { item: 'b', start: 550, end: 600 },
      { item: 'c', start: 700, end: 750 },
    ]);

    expect(result.find((e) => e.item === 'c')).toMatchObject({ lane: 0, lanes: 1 });
  });
});
