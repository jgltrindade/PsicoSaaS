using System.Globalization;
using System.Text;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Infrastructure.Seeding.Demo;

/// <summary>Como a organização define o vencimento das cobranças.</summary>
internal enum DemoDueDateRule
{
    /// <summary>Vence no dia da sessão.</summary>
    SessionDate = 1,

    /// <summary>Vence 7 dias depois da sessão.</summary>
    SevenDaysAfter = 2,

    /// <summary>Fechamento mensal: vence no dia 10 do mês seguinte.</summary>
    TenthOfNextMonth = 3,
}

internal enum DemoInvitationState
{
    Pending = 1,
    Expired = 2,
    Revoked = 3,

    /// <summary>Convite revogado pelo reenvio: fica o revogado e um novo pendente para o mesmo e-mail.</summary>
    Resent = 4,
}

/// <summary>Grade de atendimento de um psicólogo na organização (dias "1".."6" = segunda a sábado).</summary>
internal sealed record DemoPractice(string Days, int StartHour, int EndHour, int DurationMinutes, decimal Price, int OnlinePercent);

internal sealed record DemoMember(
    string FullName,
    OrganizationRole[] Roles,
    int JoinedAfterDays = 0,
    bool ViaInvitation = false,
    DemoPractice? Practice = null)
{
    public string Email => DemoCatalog.EmailFor(FullName);

    public bool IsPsychologist => Roles.Contains(OrganizationRole.Psychologist);
}

internal sealed record DemoUnit(string Name, string Address, bool IsActive = true);

internal sealed record DemoInvitation(string FullName, string Email, OrganizationRole[] Roles, DemoInvitationState State);

internal sealed record DemoOrganizationSpec(
    int Index,
    string Name,
    OrganizationType Type,
    string Scenario,
    string City,
    string AreaCode,
    int MonthsActive,
    int PatientCount,
    DemoDueDateRule DueDateRule,
    bool ChargesNoShow,
    string PaymentInstructions,
    DemoMember[] Members,
    DemoUnit[] Units,
    DemoInvitation[] Invitations)
{
    public IEnumerable<DemoMember> Psychologists => Members.Where(m => m.IsPsychologist);

    public DemoMember Owner => Members.First(m => m.Roles.Contains(OrganizationRole.Owner));
}

/// <summary>
/// Catálogo fixo da massa de demonstração (ADR-035). Todos os nomes, e-mails, telefones, endereços e
/// textos são fictícios. As organizações levam "(Demo)" no nome e os membros usam o domínio reservado
/// <see cref="UserEmailDomain"/>: é assim que o seed reconhece o que criou.
/// </summary>
internal static class DemoCatalog
{
    public const string UserEmailDomain = "demo.psicosaas.test";

    private static readonly OrganizationRole[] OwnerPsychologist = [OrganizationRole.Owner, OrganizationRole.Psychologist];
    private static readonly OrganizationRole[] Psychologist = [OrganizationRole.Psychologist];
    private static readonly OrganizationRole[] Receptionist = [OrganizationRole.Receptionist];
    private static readonly OrganizationRole[] Financial = [OrganizationRole.Financial];

    public static IReadOnlyList<DemoOrganizationSpec> Organizations { get; } =
    [
        new(1, "Consultório Helena Duarte (Demo)", OrganizationType.Individual, "Consultório autônomo", "São Paulo/SP", "11",
            MonthsActive: 18, PatientCount: 38, DemoDueDateRule.SessionDate, ChargesNoShow: true,
            "PIX (chave fictícia de demonstração): pix.helena@example.com",
            [new("Helena Duarte", OwnerPsychologist, Practice: new("1234", 9, 19, 50, 240m, 30))],
            [],
            [new("Yasmin Coelho", "yasmin.coelho@example.com", Receptionist, DemoInvitationState.Pending)]),

        new(2, "Consultório Marcos Vieira (Demo)", OrganizationType.Individual, "Consultório autônomo", "Belo Horizonte/MG", "31",
            MonthsActive: 14, PatientCount: 32, DemoDueDateRule.SevenDaysAfter, ChargesNoShow: false,
            "PIX (chave fictícia de demonstração): marcos.vieira@example.com",
            [new("Marcos Vieira", OwnerPsychologist, Practice: new("1235", 13, 21, 50, 180m, 50))],
            [],
            [new("Rogério Antunes", "rogerio.antunes@example.com", Financial, DemoInvitationState.Expired)]),

        new(3, "Espaço Escuta Lívia Moraes (Demo)", OrganizationType.Individual, "Consultório autônomo", "Curitiba/PR", "41",
            MonthsActive: 10, PatientCount: 32, DemoDueDateRule.SessionDate, ChargesNoShow: true,
            "Transferência ou PIX (chave fictícia de demonstração): espacoescuta@example.com",
            [new("Lívia Moraes", OwnerPsychologist, Practice: new("23456", 8, 17, 45, 200m, 20))],
            [],
            []),

        new(4, "Consultório Tiago Albuquerque (Demo)", OrganizationType.Individual, "Consultório autônomo (também atende em clínica)", "Campinas/SP", "19",
            MonthsActive: 24, PatientCount: 28, DemoDueDateRule.SessionDate, ChargesNoShow: true,
            "PIX (chave fictícia de demonstração): tiago.psi@example.com",
            [new("Tiago Albuquerque", OwnerPsychologist, Practice: new("135", 8, 18, 50, 210m, 40))],
            [],
            [new("Bruna Tavares", "bruna.tavares@example.com", Receptionist, DemoInvitationState.Revoked)]),

        new(5, "Clínica Recomeço (Demo)", OrganizationType.Clinic, "Clínica pequena", "Porto Alegre/RS", "51",
            MonthsActive: 12, PatientCount: 45, DemoDueDateRule.SessionDate, ChargesNoShow: true,
            "PIX (chave fictícia de demonstração): financeiro@recomeco.example.com",
            [
                new("Renata Siqueira", OwnerPsychologist, Practice: new("1234", 8, 17, 50, 200m, 25)),
                new("Felipe Andrade", Psychologist, 30, ViaInvitation: true, new("2345", 12, 20, 50, 180m, 35)),
                new("Juliana Prado", Receptionist, 15),
            ],
            [new("Sede Moinhos", "Rua Fictícia das Acácias, 410 - Moinhos de Vento, Porto Alegre/RS")],
            [new("Otto Kessler", "otto.kessler@example.test", Psychologist, DemoInvitationState.Pending)]),

        new(6, "Núcleo Ser Inteiro (Demo)", OrganizationType.Clinic, "Clínica pequena", "Campinas/SP", "19",
            MonthsActive: 9, PatientCount: 40, DemoDueDateRule.SevenDaysAfter, ChargesNoShow: false,
            "PIX (chave fictícia de demonstração): contato@serinteiro.example.com",
            [
                new("Patrícia Fontes", OwnerPsychologist, Practice: new("12345", 8, 14, 50, 190m, 30)),
                new("Tiago Albuquerque", Psychologist, 20, ViaInvitation: true, new("24", 8, 18, 50, 190m, 40)),
                new("Débora Lins", [OrganizationRole.Receptionist, OrganizationRole.Financial], 10, ViaInvitation: true),
            ],
            [],
            [new("Nathália Brum", "nathalia.brum@example.test", Psychologist, DemoInvitationState.Resent)]),

        new(7, "Clínica Caminhos (Demo)", OrganizationType.Clinic, "Clínica pequena", "Salvador/BA", "71",
            MonthsActive: 16, PatientCount: 55, DemoDueDateRule.SessionDate, ChargesNoShow: true,
            "PIX ou cartão na recepção (chave fictícia de demonstração): pix@caminhos.example.com",
            [
                new("Eduardo Campos", OwnerPsychologist, Practice: new("135", 8, 18, 50, 170m, 20)),
                new("Aline Barreto", Psychologist, 45, ViaInvitation: true, new("1234", 13, 20, 50, 160m, 30)),
                new("Gustavo Teles", Psychologist, 90, ViaInvitation: true, new("2456", 8, 16, 45, 150m, 15)),
                new("Sabrina Couto", Receptionist, 5),
            ],
            [new("Unidade Rio Vermelho", "Avenida Fictícia Oceânica, 1200 - Rio Vermelho, Salvador/BA")],
            [
                new("Leandro Matos", "leandro.matos@example.com", Receptionist, DemoInvitationState.Expired),
                new("Cíntia Vasconcelos", "cintia.vasconcelos@example.com", Financial, DemoInvitationState.Pending),
            ]),

        new(8, "Instituto Equilíbrio (Demo)", OrganizationType.Clinic, "Clínica média", "Rio de Janeiro/RJ", "21",
            MonthsActive: 30, PatientCount: 80, DemoDueDateRule.SevenDaysAfter, ChargesNoShow: true,
            "PIX (chave fictícia de demonstração): financeiro@equilibrio.example.com. Boleto sob solicitação.",
            [
                new("Roberto Falcão", [OrganizationRole.Owner]),
                new("Cláudia Rezende", [OrganizationRole.ClinicAdmin], 3),
                new("Vanessa Pires", Psychologist, 10, Practice: new("1234", 8, 16, 50, 260m, 30)),
                new("Daniel Moura", Psychologist, 60, ViaInvitation: true, new("2345", 12, 20, 50, 240m, 40)),
                new("Isabela Teixeira", Psychologist, 120, ViaInvitation: true, new("13", 8, 18, 50, 280m, 20)),
                new("Leonardo Brandão", Psychologist, 200, Practice: new("12345", 14, 21, 50, 230m, 60)),
                new("Priscila Antunes", Receptionist, 10),
                new("Otávio Rangel", Financial, 10),
            ],
            [
                new("Unidade Botafogo", "Rua Fictícia Voluntários do Bem, 88 - Botafogo, Rio de Janeiro/RJ"),
                new("Unidade Tijuca", "Rua Fictícia Conde de Exemplo, 512 - Tijuca, Rio de Janeiro/RJ"),
            ],
            [
                new("Henrique Lobato", "henrique.lobato@example.com", Psychologist, DemoInvitationState.Pending),
                new("Sueli Ramalho", "sueli.ramalho@example.com", Receptionist, DemoInvitationState.Revoked),
            ]),

        new(9, "Clínica Horizonte (Demo)", OrganizationType.Clinic, "Clínica média", "Recife/PE", "81",
            MonthsActive: 20, PatientCount: 86, DemoDueDateRule.SevenDaysAfter, ChargesNoShow: false,
            "PIX (chave fictícia de demonstração): recebimentos@horizonte.example.com",
            [
                new("Sílvia Paranhos", [OrganizationRole.Owner, OrganizationRole.ClinicAdmin]),
                new("Natália Freitas", Psychologist, 5, Practice: new("1234", 8, 17, 50, 200m, 25)),
                new("Caio Menezes", Psychologist, 40, ViaInvitation: true, new("2345", 13, 21, 50, 190m, 45)),
                new("Fernanda Lacerda", Psychologist, 15, Practice: new("135", 8, 18, 60, 260m, 20)),
                new("Bianca Nogueira", Psychologist, 150, ViaInvitation: true, new("246", 9, 18, 50, 180m, 30)),
                new("Henrique Bastos", Psychologist, 220, Practice: new("12345", 7, 12, 50, 170m, 50)),
                new("Tatiane Queiroz", Receptionist, 5),
                new("Mauro Peixoto", Financial, 5),
            ],
            [
                new("Unidade Boa Viagem", "Avenida Fictícia Beira-Mar, 3050 - Boa Viagem, Recife/PE"),
                new("Unidade Graças", "Rua Fictícia dos Navegantes, 77 - Graças, Recife/PE"),
            ],
            [new("Patrícia Lemos", "patricia.lemos@example.test", Psychologist, DemoInvitationState.Pending)]),

        new(10, "Centro Integrado Vida Plena (Demo)", OrganizationType.Clinic, "Clínica maior", "Florianópolis/SC", "48",
            MonthsActive: 36, PatientCount: 117, DemoDueDateRule.TenthOfNextMonth, ChargesNoShow: true,
            "Fechamento mensal. PIX (chave fictícia de demonstração): financeiro@vidaplena.example.com",
            [
                new("Augusto Leal", [OrganizationRole.Owner]),
                new("Mônica Serpa", [OrganizationRole.ClinicAdmin], 2),
                new("Larissa Cordeiro", Psychologist, 5, Practice: new("12345", 8, 15, 50, 250m, 30)),
                new("Mateus Valadares", Psychologist, 30, ViaInvitation: true, new("1234", 13, 21, 50, 240m, 40)),
                new("Gabriela Rios", Psychologist, 60, Practice: new("2345", 8, 17, 50, 230m, 20)),
                new("Vinícius Amaral", Psychologist, 300, ViaInvitation: true, new("1356", 8, 14, 50, 220m, 35)),
                new("Carolina Pacheco", Psychologist, 500, ViaInvitation: true, new("1234", 14, 21, 45, 210m, 50)),
                new("Isabela Teixeira", Psychologist, 900, ViaInvitation: true, new("24", 8, 18, 50, 280m, 20)),
                new("Elaine Batista", Receptionist, 2),
                new("Jéssica Moreira", Receptionist, 700, ViaInvitation: true),
                new("Wagner Coelho", Financial, 2),
            ],
            [
                new("Unidade Centro", "Rua Fictícia Felipe Exemplo, 640 - Centro, Florianópolis/SC"),
                new("Unidade Trindade", "Rua Fictícia Lauro Modelo, 1500 - Trindade, Florianópolis/SC"),
                new("Unidade Coqueiros", "Rua Fictícia da Baía, 32 - Coqueiros, Florianópolis/SC", IsActive: false),
            ],
            [
                new("Rebeca Furtado", "rebeca.furtado@example.com", Psychologist, DemoInvitationState.Pending),
                new("Diego Saldanha", "diego.saldanha@example.test", Financial, DemoInvitationState.Expired),
            ]),
    ];

    /// <summary>Nomes já usados pelo seed pequeno (ADR anterior): não se repetem na massa grande.</summary>
    public static IReadOnlyList<string> ReservedPatientNames { get; } =
    [
        "Mariana Alves", "Pedro Henrique Lima", "Sofia Martins", "João Pereira", "Camila Rocha", "Rodrigo Nunes", "Beatriz Gomes",
    ];

    public static IReadOnlyList<string> FemaleFirstNames { get; } =
    [
        "Adriana", "Alessandra", "Alice", "Amanda", "Ana Clara", "Ana Luísa", "Antônia", "Bárbara", "Beatriz", "Bruna", "Carla",
        "Cecília", "Clara", "Cristina", "Daniela", "Denise", "Eduarda", "Elisa", "Emanuelly", "Estela", "Fabiana", "Flávia",
        "Gabriela", "Giovana", "Glória", "Heloísa", "Ingrid", "Iara", "Jaqueline", "Joana", "Júlia", "Karina", "Kátia", "Laís",
        "Laura", "Letícia", "Lorena", "Luana", "Lúcia", "Luíza", "Manuela", "Márcia", "Maria Eduarda", "Maria Fernanda", "Mariane",
        "Marta", "Melissa", "Michele", "Mirela", "Nicole", "Noemi", "Olívia", "Paloma", "Paula", "Rafaela", "Raquel", "Regina",
        "Rita", "Rosana", "Sabrina", "Samara", "Sandra", "Sara", "Simone", "Sônia", "Stella", "Tânia", "Teresa", "Valentina",
        "Vera", "Viviane", "Yara", "Zilda",
    ];

    public static IReadOnlyList<string> MaleFirstNames { get; } =
    [
        "Adriano", "Alexandre", "André", "Antônio", "Arthur", "Benedito", "Benjamin", "Bernardo", "Carlos", "César", "Cláudio",
        "Davi", "Diego", "Douglas", "Emanuel", "Enzo", "Fábio", "Fernando", "Francisco", "Gabriel", "Geraldo", "Guilherme",
        "Heitor", "Hugo", "Igor", "Ivan", "Jorge", "José", "Júlio", "Kauã", "Lauro", "Lorenzo", "Lucas", "Luís", "Marcelo",
        "Mário", "Matheus", "Miguel", "Murilo", "Nelson", "Nicolas", "Paulo", "Raul", "Renan", "Ricardo", "Roberto", "Rogério",
        "Samuel", "Sérgio", "Theo", "Ulisses", "Valter", "Victor", "Wesley", "Yuri",
    ];

    public static IReadOnlyList<string> Surnames { get; } =
    [
        "Almeida", "Amorim", "Andrade", "Aragão", "Araújo", "Azevedo", "Barros", "Bezerra", "Borges", "Brito", "Cabral", "Caldeira",
        "Camargo", "Cardoso", "Carvalho", "Castro", "Cavalcanti", "Correia", "Cunha", "Dantas", "Dias", "Esteves", "Faria",
        "Farias", "Fernandes", "Ferraz", "Figueiredo", "Fonseca", "Franco", "Galvão", "Garcia", "Godoy", "Gouveia", "Guimarães",
        "Jardim", "Leite", "Lima", "Lopes", "Macedo", "Machado", "Magalhães", "Maia", "Marques", "Medeiros", "Melo", "Mendonça",
        "Miranda", "Monteiro", "Mota", "Neves", "Nogueira", "Novaes", "Oliveira", "Pereira", "Pimentel", "Pinheiro", "Pinto",
        "Prates", "Quintela", "Ramos", "Reis", "Ribeiro", "Rodrigues", "Sampaio", "Santana", "Santos", "Siqueira", "Soares",
        "Tavares", "Torres", "Uchôa", "Vasconcelos", "Veloso", "Viana", "Xavier",
    ];

    /// <summary>Observações administrativas (nunca clínicas) para parte dos pacientes.</summary>
    public static IReadOnlyList<string> AdministrativeNotes { get; } =
    [
        "Prefere horários depois das 18h.",
        "Prefere contato por WhatsApp; evitar ligações no horário comercial.",
        "Atendimento particular; solicita recibo mensal para reembolso.",
        "Prefere atendimento online às sextas.",
        "Avisar com antecedência em caso de troca de sala.",
        "Solicita lembrete na véspera da consulta.",
        "Pagamento sempre no início do mês.",
        "Valor social combinado na primeira consulta.",
        "Encaminhado(a) por outro profissional (dado fictício).",
        "Acessibilidade: prefere sala do térreo.",
    ];

    public static IReadOnlyList<string> CancellationReasons { get; } =
    [
        "Paciente pediu para desmarcar por compromisso de trabalho.",
        "Paciente viajou e pediu para cancelar.",
        "Cancelada pela clínica: ajuste de agenda do profissional.",
        "Paciente avisou que estava sem conexão para a sessão online.",
        "Paciente pediu para desmarcar por motivo pessoal.",
        "Cancelada por chuva forte na região (aviso da recepção).",
    ];

    /// <summary>"Nome Sobrenome" → nome.sobrenome@demo.psicosaas.test (sem acentos).</summary>
    public static string EmailFor(string fullName) =>
        $"{Slug(fullName)}@{UserEmailDomain}";

    /// <summary>Minúsculas, sem acentos, partes separadas por ponto.</summary>
    public static string Slug(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '.');
        }

        return string.Join('.', builder.ToString().Split('.', StringSplitOptions.RemoveEmptyEntries));
    }
}
