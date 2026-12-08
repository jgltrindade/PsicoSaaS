using System.Globalization;

namespace PsicoSaaS.Infrastructure.Seeding.Demo;

/// <summary>
/// Textos clínicos SINTÉTICOS para a demonstração do prontuário, montados a partir de fragmentos
/// genéricos escritos para este projeto (nada copiado de prontuários reais ou da internet; nenhum
/// nome ou dado identificável). O texto só existe em memória: o seed o protege com o
/// <c>IClinicalDataProtector</c> da aplicação antes de criar o registro e nunca o escreve em log.
/// </summary>
internal static class DemoClinicalTexts
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Tema de acompanhamento sorteado uma vez por paciente (mantém o histórico coerente).</summary>
    public static IReadOnlyList<string> Themes { get; } =
    [
        "ansiedade antes de apresentações no trabalho",
        "dificuldade para organizar a rotina de estudos",
        "adaptação à mudança de cidade",
        "conflitos familiares em torno da divisão de tarefas da casa",
        "insegurança diante de uma transição de carreira",
        "sono irregular e cansaço ao longo do dia",
        "luto pela perda de um animal de estimação",
        "sobrecarga com o cuidado de um familiar idoso",
        "dificuldade de impor limites no ambiente de trabalho",
        "preocupação excessiva com o desempenho acadêmico",
        "retomada da rotina após um período de afastamento",
        "tensão no relacionamento com colegas de equipe",
        "adaptação à chegada de um novo membro da família",
        "isolamento social depois do fim da faculdade",
        "autocrítica intensa em situações do dia a dia",
        "irritabilidade e pouca paciência em casa",
        "organização financeira gerando preocupação constante",
        "dificuldade de tomar decisões sem buscar aprovação",
    ];

    private static readonly string[] Openings =
    [
        "Paciente relata semana com episódios de {0}.",
        "Sessão centrada em {0}, tema trazido logo no início.",
        "Paciente retoma o assunto de {0} e descreve situações recentes.",
        "Relata melhora parcial em relação a {0}, com oscilações ao longo da semana.",
        "Chega à sessão mencionando {0} como principal preocupação do período.",
    ];

    private static readonly string[] Observations =
    [
        "Mostrou-se colaborativo(a) e com boa disponibilidade para refletir sobre os exemplos trazidos.",
        "Demonstrou boa adesão às combinações da sessão anterior.",
        "Apresentou discurso organizado e afeto congruente com o relato.",
        "Relatou ter conseguido aplicar parte das estratégias discutidas.",
        "Identificou com mais clareza os gatilhos das situações descritas.",
        "Referiu dificuldade em manter as tarefas combinadas por falta de tempo.",
        "Trouxe exemplos concretos, o que facilitou a análise das situações.",
        "Manteve-se reflexivo(a) e engajado(a) durante toda a sessão.",
    ];

    private static readonly string[] Interventions =
    [
        "Trabalhada psicoeducação sobre a relação entre pensamentos, emoções e comportamentos.",
        "Realizado registro de pensamentos automáticos a partir de uma situação da semana.",
        "Praticada técnica de respiração diafragmática, com orientação para uso diário.",
        "Exploradas alternativas de resposta para as situações mais difíceis relatadas.",
        "Discutido planejamento de atividades prazerosas ao longo da semana.",
        "Realizado ensaio comportamental de uma conversa que o(a) paciente pretende ter.",
        "Trabalhada a identificação de valores pessoais e prioridades do momento.",
        "Feita revisão das metas definidas no início do acompanhamento.",
        "Utilizada técnica de resolução de problemas em etapas para uma decisão pendente.",
        "Trabalhada a higiene do sono e a construção de uma rotina noturna.",
    ];

    private static readonly string[] Agreements =
    [
        "Combinado registrar, durante a semana, situações de desconforto e o que pensou no momento.",
        "Combinado retomar a prática de respiração antes de situações desafiadoras.",
        "Combinado experimentar uma atividade prazerosa em dois dias da semana.",
        "Combinado observar e anotar os horários de sono até a próxima sessão.",
        "Sem tarefas específicas nesta semana; manter as estratégias já em uso.",
        "Combinado listar prós e contras da decisão discutida.",
    ];

    private static readonly string[] NextSession =
    [
        "Retomar o registro de pensamentos combinado.",
        "Verificar como foi a conversa ensaiada na sessão.",
        "Revisar as anotações sobre o sono.",
        "Avaliar a adesão às atividades prazerosas planejadas.",
        "Retomar a lista de prós e contras.",
        "Conferir se as estratégias de respiração foram usadas.",
    ];

    public static string First(Random rng, string theme, string frequency) =>
        $"Primeira sessão (acolhimento). Demanda inicial relacionada a {theme}. " +
        $"Apresentado o contrato terapêutico: frequência {frequency}, sigilo e combinados de faltas e remarcações. " +
        Pick(rng, Observations) + " " +
        "Definidas metas iniciais em conjunto com o(a) paciente.";

    public static string FollowUp(Random rng, string theme, int sessionNumber) =>
        $"Sessão {sessionNumber.ToString(PtBr)}. " +
        string.Format(PtBr, Pick(rng, Openings), theme) + " " +
        Pick(rng, Observations) + " " +
        Pick(rng, Interventions) + " " +
        Pick(rng, Agreements);

    public static string Closing(Random rng, string theme, int sessionNumber) =>
        $"Sessão {sessionNumber.ToString(PtBr)} (encerramento). Revisão do percurso em relação a {theme}. " +
        "Paciente reconhece os avanços e as estratégias que pretende manter. " +
        "Alta combinada em comum acordo, com abertura para retorno se necessário.";

    public static string NextSessionNotes(Random rng) => Pick(rng, NextSession);

    public static string Standalone(Random rng) =>
        rng.Next(2) == 0
            ? "Registro avulso: contato breve fora do horário da sessão para ajuste de combinados. Sem intercorrências."
            : "Registro avulso: orientação ao responsável sobre a rotina de sessões, com consentimento do(a) paciente.";

    public static string AddendumContent(Random rng) =>
        rng.Next(2) == 0
            ? "Complemento: incluída a técnica de respiração praticada ao final da sessão, omitida no registro original."
            : "Complemento: a tarefa combinada foi ajustada para três dias da semana, e não para todos os dias.";

    public static string AddendumReason(Random rng) =>
        rng.Next(2) == 0 ? "Informação omitida no registro original." : "Correção de um detalhe registrado incorretamente.";

    private static string Pick(Random rng, string[] values) => values[rng.Next(values.Length)];
}
