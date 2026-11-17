export interface DayEvent<T> {
  item: T;
  /** Minutos desde 00:00 (fuso de São Paulo). */
  start: number;
  end: number;
}

export interface PositionedEvent<T> extends DayEvent<T> {
  /** Coluna do evento dentro do grupo de eventos sobrepostos. */
  lane: number;
  /** Total de colunas do grupo (largura = 1 / lanes). */
  lanes: number;
}

/**
 * Distribui eventos de um dia em colunas para que eventos sobrepostos (ex.: profissionais
 * diferentes no mesmo horário) fiquem lado a lado. Algoritmo guloso por grupos de sobreposição.
 */
export function layoutDayEvents<T>(events: DayEvent<T>[]): PositionedEvent<T>[] {
  const sorted = [...events].sort((a, b) => a.start - b.start || b.end - a.end);
  const result: PositionedEvent<T>[] = [];

  let group: PositionedEvent<T>[] = [];
  let laneEnds: number[] = [];
  let groupEnd = -Infinity;

  const flush = () => {
    for (const event of group) {
      event.lanes = laneEnds.length;
    }
    result.push(...group);
    group = [];
    laneEnds = [];
  };

  for (const event of sorted) {
    if (event.start >= groupEnd) {
      flush();
      groupEnd = -Infinity;
    }

    let lane = laneEnds.findIndex((end) => end <= event.start);
    if (lane === -1) {
      lane = laneEnds.length;
      laneEnds.push(event.end);
    } else {
      laneEnds[lane] = event.end;
    }

    group.push({ ...event, lane, lanes: 1 });
    groupEnd = Math.max(groupEnd, event.end);
  }

  flush();
  return result;
}
