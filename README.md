# PsicoSaaS

![PsicoSaaS: agenda, prontuário criptografado e financeiro para psicólogos e clínicas](docs/capa/capa.png)

![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![Angular 22](https://img.shields.io/badge/Angular-22-DD0031?logo=angular&logoColor=white)
![MySQL 8.4](https://img.shields.io/badge/MySQL-8.4-4479A1?logo=mysql&logoColor=white)

Plataforma web de gestão para **psicólogos independentes e clínicas**: pacientes, agenda, prontuário com **criptografia no backend**, áudio dos atendimentos protegido, cobranças com pagamentos parciais e lembretes de cobrança por WhatsApp. Um consultório individual e uma clínica com vários papéis usam o mesmo sistema, com **isolamento entre organizações** (multi-tenancy).

> **Status:** MVP concluído (fases 0 a 7) e duas rodadas de correções da auditoria técnica. O roteiro de aceite completo é verificado automaticamente.
> Projeto de portfólio, executado localmente: **não utilize dados reais de pacientes**. Não é uma solução certificada em LGPD/CFP.
> Histórico e decisões em [`docs/IMPLEMENTATION_PLAN.md`](docs/IMPLEMENTATION_PLAN.md) e [`docs/architecture-decisions.md`](docs/architecture-decisions.md) (ADRs).

## Funcionalidades

**Para psicólogos**
- Agenda por dia, semana e mês, sem sobreposição de consultas, com horários sempre no fuso de Brasília.
- Atendimento em etapas (Preparar, Sessão, Registro, Concluir) com salvamento automático e "Para lembrar": o que a sessão anterior deixou anotado para esta.
- Registro clínico: rascunho, finalização e correções por **adendo com justificativa** (o texto finalizado nunca é sobrescrito).
- Áudio do atendimento gravado no navegador ou enviado como arquivo, liberado só após confirmar a autorização do paciente.
- Página do paciente com dados e contato num só card, prontuário em destaque e **mapa mental**: notas em blocos, conexões, imagens, áudios e trechos dos registros, com modo em tela cheia e salvamento automático criptografado.
- Acesso clínico **apenas aos pacientes vinculados**. Administração, recepção e financeiro não abrem prontuários nem áudios.
- Página inicial com os atendimentos do dia escolhido numa faixa de 7 dias (pílulas com a quantidade de consultas e atalho para hoje), o próximo atendimento em destaque (contato, número da sessão e resumo do prontuário) e os pacientes que precisam de atenção.

**Para a clínica (proprietário, administração e recepção)**
- Pacientes em lista ou em cards:
  - resumo clicável: ativos, consultas nos próximos 7 dias, sem retorno marcado, cobrança vencida e novos;
  - filtros rápidos, busca, filtro por psicólogo e ordenação;
  - última e próxima consulta de cada paciente;
  - nos cards, ações diretas: agendar, vincular psicólogo ou WhatsApp.
- Equipe por convite (o gestor nunca vê dados de outras organizações), papéis por organização e unidades de atendimento.
- Auditoria de acessos e operações administrativas, sem senhas, tokens ou conteúdo clínico.
- Minha conta: sessões ativas, encerramento de sessões e troca de senha.

**Financeiro**
- Cobranças geradas a partir das consultas, pagamentos parciais e integrais lançados manualmente, cancelamento e estorno.
- Página da cobrança com o saldo em destaque, pagamento rápido, histórico em linha do tempo, área de estorno com motivo e confirmação, e as demais cobranças do paciente com o total em aberto.
- Painel do financeiro: saldo a receber por faixa de atraso (clique filtra a lista), recebido por forma de pagamento, faturado, gráfico de 6 meses, "Para cobrar hoje" com lembrete em um clique e cobranças em lista ou quadro.
- Consistência com a agenda: cancelar ou remarcar a consulta atualiza a cobrança.
- Lembrete de cobrança por WhatsApp com conteúdo apenas administrativo: modo **Demo** (link `wa.me` para envio manual) ou WhatsApp Cloud API oficial.

## Telas

![Início da clínica: dia escolhido na faixa de 7 dias, próximo atendimento em destaque e pacientes que precisam de atenção](docs/screenshots/03-painel-clinica.png)

![Atendimento: registro clínico finalizado com adendo e áudio criptografado da sessão](docs/screenshots/18-atendimento-prontuario-audio.png)

![Agenda semanal com consultas de vários psicólogos](docs/screenshots/04-agenda-semana.png)

| Pacientes em cards | Cobrança e lembrete por WhatsApp |
|---|---|
| ![Pacientes em cards com resumo clicável, filtros rápidos e a próxima consulta em destaque](docs/screenshots/07-pacientes-cards.png) | ![Cobrança parcialmente paga com lembrete por WhatsApp em modo demonstração](docs/screenshots/09-cobranca-pagamentos-whatsapp.png) |
| **Auditoria** | **Login (ilustração sorteada a cada acesso)** |
| ![Auditoria de acessos e operações](docs/screenshots/13-auditoria.png) | ![Tela de login com ilustração de consultório](docs/screenshots/01-login-consultorio.png) |

| Celular: painel | Celular: pacientes | Celular: login |
|---|---|---|
| <img src="docs/screenshots/20-celular-painel.png" alt="Início no celular" width="260"> | <img src="docs/screenshots/21-celular-pacientes-cards.png" alt="Pacientes em cards no celular" width="260"> | <img src="docs/screenshots/19-celular-login.png" alt="Login no celular" width="260"> |

<sub>Dados fictícios do seed de demonstração. Todas as 22 capturas estão em [docs/screenshots](docs/screenshots).</sub>

## Stack

| Camada | Tecnologias |
|---|---|
| Frontend | Angular 22 (standalone, zoneless, signals), Angular Material 22 (Material 3), SCSS, Reactive Forms |
| Backend | .NET 10 (LTS), ASP.NET Core Web API, ASP.NET Core Identity, JWT + refresh token em cookie HttpOnly, OpenAPI/Swagger |
| Banco de dados | MySQL 8.4 (LTS) com EF Core 10 e o provider oficial `MySql.EntityFrameworkCore` |
| Criptografia | ASP.NET Core Data Protection com as chaves protegidas por Windows DPAPI |
| Testes | xUnit v3 e testes de integração em MySQL real (backend), Vitest (frontend) |

## Arquitetura

```mermaid
flowchart LR
    U[Navegador<br/>Angular SPA] -- HTTPS + JWT --> API[ASP.NET Core API<br/>Controllers e políticas]
    API --> APP[Application<br/>casos de uso e regras de acesso]
    APP --> DOM[Domain<br/>entidades e invariantes]
    APP --> INF[Infrastructure]
    INF -- EF Core + filtro por organização --> DB[(MySQL 8.4)]
    INF -- Data Protection + DPAPI --> KEYS[(Chaves locais)]
    INF --> AUDIO[(Áudios<br/>criptografados)]
    INF -. opcional .-> WA[(WhatsApp<br/>Cloud API)]
```

- **Multi-tenancy:** a organização ativa vem do token e é revalidada no banco a cada requisição. Filtros globais do EF Core e uma checagem no `SaveChanges` impedem ler ou gravar dados de outra organização.
- **Dados clínicos:** texto, adendos e áudio são criptografados no backend antes de chegar ao MySQL ou ao disco. No banco aparece apenas o conteúdo protegido (`CfDJ8…`).
- **Camadas:** os casos de uso migrados ficam em Application e dependem só de portas (repositórios, consultas e unidade de trabalho), sem EF Core. Testes de arquitetura protegem essa fronteira ([ADR-027](docs/architecture-decisions.md)).

```text
PsicoSaaS/
├── src/
│   ├── PsicoSaaS.Domain/          # Entidades, enums e regras de domínio
│   ├── PsicoSaaS.Application/     # Casos de uso, contratos, portas e regras de acesso
│   ├── PsicoSaaS.Infrastructure/  # EF Core/MySQL, Identity, Data Protection, áudio, WhatsApp, seed
│   └── PsicoSaaS.Api/             # Controllers, autenticação, cabeçalhos de segurança, OpenAPI
├── tests/PsicoSaaS.Tests/         # Testes unitários, de arquitetura e de integração
├── frontend/psicosaas-web/        # SPA Angular (core, shared, features)
├── scripts/                       # Segredos locais, backup, restauração e checagem de cabeçalhos
└── docs/                          # Especificação, arquitetura, API, segurança, ADRs, capturas de tela e capa
```

## Início rápido

Pré-requisitos (Windows 10/11): [.NET SDK 10](https://dotnet.microsoft.com/download) (10.0.404+), [Node.js](https://nodejs.org/) 22.22+, 24.15+ ou 26+, e [MySQL 8.4](https://dev.mysql.com/downloads/mysql/). Docker não é necessário.

```powershell
# 1. Certificado HTTPS de desenvolvimento (uma vez por máquina)
dotnet dev-certs https --trust
# 2. Segredos locais (User Secrets) e script do banco em .local/ (ignorado pelo Git)
powershell -ExecutionPolicy Bypass -File scripts/setup-local-secrets.ps1
# 3. Bancos e usuário no MySQL (pede a senha do root)
& "C:\Program Files\MySQL\MySQL Server 8.4\bin\mysql.exe" -u root -p -e "source .local/mysql-setup.sql"
# 4. Migrations e API (o seed de demonstração roda na primeira execução)
dotnet tool restore
dotnet tool run dotnet-ef database update --project src/PsicoSaaS.Infrastructure --startup-project src/PsicoSaaS.Api
dotnet run --project src/PsicoSaaS.Api --launch-profile https
# 5. Frontend (em outro terminal)
cd frontend/psicosaas-web
npm install
npm start
```

Acesse <http://localhost:4200> e entre com uma conta de demonstração, por exemplo `ana.ribeiro@demo.psicosaas.test` (psicóloga) ou `carla.mendes@demo.psicosaas.test` (proprietária da clínica), senha `PsicoDemo#2026`.

## Roteiro de demonstração (cenário de aceite)

1. Entre como psicóloga (`ana.ribeiro@…`) e veja o painel e a agenda.
2. Em **Pacientes → Novo paciente**, cadastre um paciente fictício.
3. Na **Agenda**, agende uma consulta para ele.
4. Abra o atendimento e salve uma evolução clínica; finalize e registre um adendo.
5. No MySQL, confira que o texto está protegido: `SELECT Status, LEFT(ContentProtected, 40) FROM psicosaas.ClinicalRecords;`
6. Grave ou envie um áudio e confira que o arquivo em disco está criptografado.
   Na página do paciente, monte o mapa mental com uma nota, o áudio e um trecho do registro, e use **Ampliar** para a tela cheia.
7. Reinicie a API e reabra o atendimento: texto e áudio continuam legíveis com o mesmo key ring.
8. Como `financeiro@…`, gere a cobrança, registre um pagamento parcial e depois quite o saldo.
9. Gere o lembrete por WhatsApp em modo Demo e abra o link `wa.me`.
10. Entre com outra organização ou com um perfil administrativo e confira que o prontuário fica inacessível.

O mesmo roteiro é executado automaticamente pelo teste `AcceptanceFlowTests` (backend).

## Usuários de demonstração

Somente em Development, com dados fictícios. **Senha de todas as contas: `PsicoDemo#2026`.**

| E-mail | Organização | Papéis |
|---|---|---|
| `ana.ribeiro@demo.psicosaas.test` | Consultório Ana Ribeiro (Demo) e Clínica Bem-Estar (Demo) | Proprietária + Psicóloga no consultório; Psicóloga na clínica (troca pelo menu do usuário) |
| `carla.mendes@demo.psicosaas.test` | Clínica Bem-Estar (Demo) | Proprietária + Administração |
| `bruno.costa@demo.psicosaas.test` | Clínica Bem-Estar (Demo) | Psicólogo |
| `recepcao@demo.psicosaas.test` | Clínica Bem-Estar (Demo) | Recepção |
| `financeiro@demo.psicosaas.test` | Clínica Bem-Estar (Demo) | Financeiro |

O seed cria pacientes sem CPF, consultas em torno da data da primeira execução, cobranças (uma paga e uma parcialmente paga), instruções de pagamento e duas unidades na clínica.

### Massa de demonstração (10 organizações)

Uma base maior, para portfólio e testes funcionais (ADR-035). Ela é criada por um comando explícito, só em Development; o seed pequeno acima continua igual.

```powershell
dotnet run --project src/PsicoSaaS.Api --launch-profile https -- --seed-demo-data
```

- **Sem duplicação:** cria só as organizações do catálogo que ainda não existem. Rodar de novo não duplica nada nem altera o que já existe.
- **Determinística:** usa semente fixa. Os horários são distribuídos em torno da data de execução: de 6 meses atrás a 2 meses à frente, sem atendimentos entre 24/12 e 01/01.
- **Só contagens na saída:** imprime uma tabela por organização, sem conteúdo clínico. "Membros" e "Psi" contam vínculos por organização: quem atende em duas aparece nas duas.
- **Sem integrações externas:** não envia e-mail nem WhatsApp e não chama nada fora da aplicação.
- **Precisa das migrations aplicadas:** com migration pendente, sai com código 3 sem gravar nada.
- **Mesmo terminal da API:** rode no mesmo terminal e perfil do Windows em que a API roda. O texto clínico é criptografado com o key ring desse perfil (`LocalData:RootPath`).

Resultado de uma execução em 08/12/2026:

| Entidade | Quantidade |
|---|---:|
| Organizações | 10 |
| Usuários | 39 (24 psicólogos) |
| Pacientes | 553 |
| Consultas | ~1.800 a 1.900 |
| Registros clínicos (criptografados) | ~800 a 820 |
| Cobranças | ~1.100 a 1.150 |
| Pagamentos | ~890 |
| Convites | 27 |

| Organização | Cenário | Psicólogos |
|---|---|---:|
| Consultório Helena Duarte (Demo) | Consultório autônomo (São Paulo/SP) | 1 |
| Consultório Marcos Vieira (Demo) | Consultório autônomo (Belo Horizonte/MG) | 1 |
| Espaço Escuta Lívia Moraes (Demo) | Consultório autônomo (Curitiba/PR) | 1 |
| Consultório Tiago Albuquerque (Demo) | Consultório autônomo (Campinas/SP) | 1 |
| Clínica Recomeço (Demo) | Clínica pequena (Porto Alegre/RS) | 2 |
| Núcleo Ser Inteiro (Demo) | Clínica pequena (Campinas/SP) | 2 |
| Clínica Caminhos (Demo) | Clínica pequena (Salvador/BA) | 3 |
| Instituto Equilíbrio (Demo) | Clínica média (Rio de Janeiro/RJ) | 4 |
| Clínica Horizonte (Demo) | Clínica média (Recife/PE) | 5 |
| Centro Integrado Vida Plena (Demo) | Clínica maior (Florianópolis/SC) | 6 |

**Logins sugeridos.** Senha de todas as contas: `PsicoDemo#2026`. Os e-mails são `nome.sobrenome@demo.psicosaas.test`, sem acentos, e a lista completa está em `src/PsicoSaaS.Infrastructure/Seeding/Demo/DemoCatalog.cs`.

| E-mail | Perfil |
|---|---|
| `helena.duarte@demo.psicosaas.test` | Proprietária + Psicóloga de consultório individual |
| `roberto.falcao@demo.psicosaas.test` | Proprietário de clínica sem papel clínico (Instituto Equilíbrio) |
| `claudia.rezende@demo.psicosaas.test` | Administração de clínica (Instituto Equilíbrio) |
| `larissa.cordeiro@demo.psicosaas.test` | Psicóloga de clínica (Vida Plena) |
| `isabela.teixeira@demo.psicosaas.test` | Psicóloga em duas clínicas (Equilíbrio e Vida Plena; troca pelo menu) |
| `tiago.albuquerque@demo.psicosaas.test` | Consultório próprio + psicólogo no Núcleo Ser Inteiro |
| `priscila.antunes@demo.psicosaas.test` | Recepção (Instituto Equilíbrio) |
| `wagner.coelho@demo.psicosaas.test` | Financeiro (Vida Plena) |
| `debora.lins@demo.psicosaas.test` | Recepção + Financeiro (Núcleo Ser Inteiro) |

**O que há para explorar:**
- **Pacientes:** aguardando a primeira consulta, em acompanhamento, sem retorno, com alta (inativos), sem psicólogo e cadastrados recentemente. Há crianças, adolescentes, adultos e idosos, com contato de emergência e observações administrativas.
- **Agenda:** consultas realizadas, agendadas, confirmadas, canceladas (com motivo), faltas e remarcações. São presenciais (com unidade) ou online.
- **Prontuário:** rascunhos, finalizados, adendos e "Para a próxima sessão".
- **Financeiro:** cobranças pagas, parciais, pendentes, vencidas, canceladas e estornadas, com seis formas de pagamento e três regras de vencimento.
- **Equipe:** convites aceitos, pendentes, expirados e revogados.

**Limitações:**
- O cadastro de paciente não tem endereço: os endereços fictícios estão nas unidades das clínicas.
- O CPF é opcional e não é gerado.
- "Remarcada" aparece como observação da consulta remarcada.

**Para conferir:**
- No MySQL, as contagens por organização:

  ```sql
  SELECT o.Name, (SELECT COUNT(*) FROM Patients p WHERE p.OrganizationId = o.Id) AS Pacientes,
         (SELECT COUNT(*) FROM Appointments a WHERE a.OrganizationId = o.Id) AS Consultas
  FROM Organizations o WHERE o.Name LIKE '%(Demo)';
  ```

- O texto clínico fica protegido: `SELECT LEFT(ContentProtected, 40) FROM ClinicalRecords LIMIT 5;`.
- `--verify-protected-data` confere se tudo pode ser lido com o key ring atual.
- Os testes `DemoDataGeneratorTests` e `DemoDataSeedTests` cobrem volumes, regras, criptografia e isolamento entre organizações.

**Remover e recriar.** O comando abaixo mostra o que será apagado e só continua se você digitar `APAGAR DADOS DEMO`:

```powershell
dotnet run --project src/PsicoSaaS.Api --launch-profile https -- --reset-demo-data
```

- **O que apaga:** as organizações do catálogo e todos os seus dados, inclusive auditoria e áudios de quem usou a demo, além dos usuários do catálogo que ficarem sem organização.
- **O que preserva:** uma organização do catálogo que tenha qualquer membro fora dele, o seed pequeno e qualquer outro dado.
- **Para recriar:** rode `--seed-demo-data` de novo.

## Configuração

Em desenvolvimento, os segredos ficam em **User Secrets**, fora do repositório; `scripts/setup-local-secrets.ps1` gera a senha do usuário do banco e a chave JWT sem exibi-las. Rodar o script de novo gera **novos** segredos (execute o passo 3 do início rápido outra vez). Em outros ambientes, use variáveis de ambiente no formato `Secao__Chave`.

| Chave | Descrição |
|---|---|
| `ConnectionStrings:DefaultConnection` | Banco da aplicação (**obrigatória**) |
| `ConnectionStrings:TestConnection` | Banco dos testes de integração; o nome precisa terminar em `_test` |
| `Jwt:SigningKey` | Chave dos tokens, mínimo de 256 bits em Base64 (**obrigatória**, secreta) |
| `Jwt:AccessTokenMinutes`, `RefreshTokenDays`, `SessionAbsoluteDays` | Validade do token (15 min), inatividade da sessão (7 dias) e limite absoluto (30 dias) |
| `LocalData:RootPath` | Pasta de chaves, áudios e e-mails simulados (padrão `%LOCALAPPDATA%\PsicoSaaS`) |
| `WhatsApp:Provider` e `WhatsApp:MetaCloud:*` | `Demo` (padrão) ou `MetaCloud`, com `ApiVersion`, `PhoneNumberId`, `AccessToken` e `TemplateName`. Com qualquer valor faltando, permanece Demo |
| `Scheduling:AllowOverlappingAppointments` | Aceita consultas sobrepostas do mesmo profissional (padrão `false`) |
| `LoginProtection:*`, `RateLimiting:*` | Limites de tentativas de login por origem e por conta, e de requisições de autenticação |

## Executar

| | Comando | Endereço |
|---|---|---|
| API | `dotnet run --project src/PsicoSaaS.Api --launch-profile https` | <https://localhost:7109> · Swagger em `/swagger` (só em Development) · health em `/api/health` |
| Frontend | `npm start` (em `frontend/psicosaas-web`) | <http://localhost:4200> · `/api` encaminhado para a API pelo `proxy.conf.json` |

Recuperação de senha e convites são simulados em Development: o e-mail com o link fica em `%LOCALAPPDATA%\PsicoSaaS\DevOutbox\`.

## Testes

```powershell
dotnet test
```

```powershell
npm --prefix frontend/psicosaas-web run test:ci
```

- **Backend:** regras de domínio, casos de uso com portas em memória, regras de arquitetura e testes de integração contra o MySQL real `psicosaas_test`, que é **apagado e recriado** a cada execução. Sem `ConnectionStrings:TestConnection`, os testes de integração aparecem como ignorados.
- **Cobertura de segurança:** isolamento entre organizações, bloqueio clínico de perfis administrativos, criptografia (ida e volta e adulteração), sessões, proteção do login, cabeçalhos HTTP e concorrência (cobrança e agenda).
- **Frontend:** serviços, guards, interceptor, formulários de paciente, consulta e cobrança, agenda, atendimento e componentes compartilhados.
- **Cabeçalhos:** `scripts/check-security-headers.ps1` confere os cabeçalhos da API e do `ng serve` com os dois rodando.

## Regras de negócio principais

| Papel | Pacientes | Agenda | Prontuário e áudio | Financeiro | Equipe e configurações |
|---|---|---|---|---|---|
| Proprietário(a) / Administração | ver, cadastrar, editar e vincular todos | toda a agenda | — | cobranças, pagamentos e resumo | membros, papéis e unidades |
| Recepção | ver, cadastrar, editar e vincular todos | toda a agenda | — | — | — |
| Financeiro | somente leitura | somente leitura | — | cobranças, pagamentos e resumo | — |
| Psicólogo(a) | apenas os vinculados | só as próprias consultas | dos pacientes vinculados (inclui o mapa mental) | — | — |

- Só é possível agendar com psicólogo **vinculado** ao paciente; pacientes inativos não são agendados.
- Uma cobrança ativa por consulta (garantido por índice único). Consulta cancelada não gera cobrança, e cancelar uma consulta com cobrança paga é recusado até o financeiro estornar.
- Pagamentos nunca ultrapassam o saldo; a situação "Vencida" é calculada pela data no fuso de Brasília.
- O lembrete por WhatsApp leva só nome, data da consulta, saldo, vencimento e instruções de pagamento. Um lembrete igual não é gerado de novo em 24 horas, e lembretes não enviados podem ser descartados.
- O mapa mental segue o sigilo do prontuário: só psicólogos vinculados, conteúdo e imagens criptografados, e edições simultâneas não se sobrescrevem (a segunda recebe 409 e recarrega).
- Registro clínico finalizado é imutável; correções entram como adendos. A API responde 404 para recursos de outra organização.

Detalhes por endpoint em [`docs/api.md`](docs/api.md).

## Dados locais, backup e restauração

Tudo o que não está no MySQL fica fora do repositório, em `%LOCALAPPDATA%\PsicoSaaS\`: `DataProtection-Keys\` (chaves cifradas pelo DPAPI do seu usuário Windows), `EncryptedAudio\` e `DevOutbox\`. Prontuários e áudios **só abrem com as chaves do mesmo key ring**: guarde banco, chaves e áudios juntos.

```powershell
# Backup completo (banco + chaves + áudios, com SHA-256 de cada arquivo)
powershell -ExecutionPolicy Bypass -File scripts/backup-local-data.ps1
# Ensaio de restauração sem tocar nos dados em uso (banco de testes + pasta temporária)
powershell -ExecutionPolicy Bypass -File scripts/restore-local-data.ps1 -BackupPath <pasta-do-backup> -ConnectionStringName TestConnection -DataRoot C:\Temp\psicosaas-restore -Force
# Conferir se todo o conteúdo protegido abre com as chaves atuais (só contagens)
dotnet run --project src/PsicoSaaS.Api -- --verify-protected-data
```

O backup só é restaurável pelo **mesmo usuário Windows** (DPAPI). Detalhes em [`docs/seguranca-local.md`](docs/seguranca-local.md).

## Segurança

| Item | Como é tratado |
|---|---|
| Senhas | ASP.NET Core Identity. Login com resposta e tempo iguais para e-mail inexistente, senha errada e bloqueio; 5 falhas bloqueiam só a origem (e-mail + IP), e um limite maior por conta protege contra ataques distribuídos |
| Sessão | Access token JWT de 15 min só em memória; refresh token em cookie `HttpOnly`, `Secure`, `SameSite=Strict`, com rotação atômica, detecção de reuso e revogação. No banco fica só o hash SHA-256. Logout e troca de senha invalidam o token na hora |
| Multi-tenancy | Organização ativa revalidada a cada requisição; filtros globais e checagem no `SaveChanges`; testes de isolamento entre organizações |
| Dados clínicos | Texto, adendos, áudio e mapa mental (com as imagens) criptografados com Data Protection (chaves protegidas por DPAPI); leitura apenas por psicólogo vinculado, com auditoria |
| Arquivos de áudio | Tipo e tamanho validados (até 25 MB), nome aleatório, pasta fora do repositório, reprodução sempre pela API autenticada |
| Cabeçalhos | CSP, `nosniff`, anti-clickjacking, `no-referrer`, `Permissions-Policy` e `no-store` na API e no `ng serve` |
| Auditoria | Falhas de login, sessões, acessos negados e operações administrativas, sem senhas, tokens ou conteúdo clínico |
| Segredos | User Secrets em desenvolvimento e variáveis de ambiente fora dele; nenhum segredo no Git |

Nome, telefone e e-mail dos pacientes ficam em texto simples para permitir busca e WhatsApp: são protegidos por autorização, não por criptografia.

## Limitações conhecidas e próximos passos

- **Chaves locais:** trocar de usuário Windows ou de computador, ou apagar a pasta de chaves sem backup, impede a leitura dos dados criptografados.
- **E-mail:** convites e recuperação de senha usam uma caixa de saída local; não há envio real.
- **Pagamentos:** sempre lançados manualmente; `IPaymentGateway` existe só como ponto de extensão ([ADR-028](docs/architecture-decisions.md)).
- **Arquitetura:** Agenda, Pacientes, Equipe, Prontuário, Autenticação e Auditoria ainda serão migrados para a camada Application (fases 3 a 7 da [ADR-027](docs/architecture-decisions.md)).
- **Fora do escopo do MVP:** MFA, retenção formal de prontuários (CFP), backup automatizado, implantação em nuvem, transcrição de áudio, teleconsulta e portal do paciente.

## Serviços externos

| Serviço | Uso | Observações |
|---|---|---|
| WhatsApp (`wa.me`) | Link para enviar o lembrete manualmente no modo Demo | Nenhuma mensagem é enviada pelo sistema |
| WhatsApp Cloud API (Meta) | Envio automático do lembrete com modelo aprovado | Opcional e desligado por padrão; credenciais só em variáveis de ambiente ou User Secrets |
| Google Fonts | Fontes Roboto e Material Symbols | Carregadas no `index.html` |
