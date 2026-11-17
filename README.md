# PsicoSaaS

Aplicação web de gestão para psicólogos independentes e clínicas: pacientes, agenda, registros
clínicos criptografados, áudio protegido, cobranças e mensagens de cobrança por WhatsApp.

> ⚠️ **Projeto de portfólio, executado localmente.** Não utilize dados reais de pacientes.
> O protótipo não é uma solução certificada em LGPD/CFP nem está pronto para produção.

**Status:** Fases 1 a 6 concluídas (autenticação, multi-tenancy, proteção local, pacientes, equipe, agenda,
prontuário criptografado, áudio protegido, financeiro e WhatsApp em modo Demo).
Acompanhe em [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md).

## Stack

| Camada | Tecnologia |
|---|---|
| Backend | .NET 10 LTS, ASP.NET Core Web API (controllers) |
| Persistência | EF Core 10 + `MySql.EntityFrameworkCore` (Oracle) + MySQL 8.4 LTS |
| Autenticação | ASP.NET Core Identity, JWT de curta duração + refresh token em cookie HttpOnly |
| Frontend | Angular 22, Angular Material, Reactive Forms, Signals |
| Criptografia | ASP.NET Core Data Protection com chaves protegidas por Windows DPAPI |
| Testes | xUnit v3 (backend), Vitest (frontend) |

Decisões e verificações de compatibilidade: [docs/architecture-decisions.md](docs/architecture-decisions.md).

## Estrutura

```text
PsicoSaaS.sln
src/
  PsicoSaaS.Domain/          entidades, enums e regras de domínio
  PsicoSaaS.Application/     contratos, DTOs, abstrações (tenant, proteção de dados, auditoria)
  PsicoSaaS.Infrastructure/  EF Core/MySQL, Identity, auth, Data Protection, seed
  PsicoSaaS.Api/             controllers, autenticação HTTP, tratamento de erros, OpenAPI
tests/PsicoSaaS.Tests/       testes unitários e de integração
frontend/psicosaas-web/      aplicação Angular
scripts/                     utilitários de configuração local
docs/                        especificação, plano e decisões
```

## Pré-requisitos (Windows 10/11)

| Ferramenta | Versão | Instalação sugerida |
|---|---|---|
| .NET SDK | 10.0.404 ou superior na linha 10.0 | `winget install Microsoft.DotNet.SDK.10` |
| Node.js | 22.22.3+, 24.15+ ou 26+ (testado com 26.13.1 LTS) | https://nodejs.org |
| MySQL Server | 8.4 LTS (testado com 8.4.9) | `winget install Oracle.MySQL` |
| Git | qualquer versão recente | https://git-scm.com |

Docker é opcional e não é necessário.

Certificado HTTPS de desenvolvimento (uma vez por máquina; o Windows pede confirmação):

```bash
dotnet dev-certs https --trust
```

## Configuração local (uma vez)

### 1. Segredos locais

Gera a senha do usuário MySQL da aplicação e a chave JWT, grava ambos em **User Secrets**
(fora do repositório) e cria `.local/mysql-setup.sql` (ignorado pelo Git):

```bash
powershell -ExecutionPolicy Bypass -File scripts/setup-local-secrets.ps1
```

> Rodar o script novamente gera **novos** segredos; execute o passo 2 outra vez em seguida.

### 2. Bancos e usuário no MySQL

Cria `psicosaas`, `psicosaas_test` e o usuário `psicosaas_app` com permissões apenas nesses
bancos. Será pedida a senha do `root` do MySQL. No PowerShell (o `&` é obrigatório antes de um
caminho entre aspas, e o operador `<` não existe):

```powershell
& "C:\Program Files\MySQL\MySQL Server 8.4\bin\mysql.exe" -u root -p -e "source .local/mysql-setup.sql"
```

No Git Bash, o mesmo comando sem o `&`.

### 3. Ferramentas e migrations

```bash
dotnet tool restore
```

```bash
dotnet tool run dotnet-ef database update --project src/PsicoSaaS.Infrastructure --startup-project src/PsicoSaaS.Api
```

## Executando

### API

```bash
dotnet run --project src/PsicoSaaS.Api --launch-profile https
```

- API: `https://localhost:7109`
- Health check: `https://localhost:7109/api/health`
- Swagger UI (Development): `https://localhost:7109/swagger`

Em Development, a API cria automaticamente os dados de demonstração na primeira execução
(se as migrations estiverem aplicadas).

### Frontend

```bash
cd frontend/psicosaas-web
```

```bash
npm install
```

```bash
npm start
```

Acesse `http://localhost:4200`. Chamadas para `/api` são encaminhadas para a API pelo
`proxy.conf.json`; mantenha a API rodando em outro terminal.

### Usuários de demonstração (somente Development, dados fictícios)

Senha de todos: `PsicoDemo#2026`

| E-mail | Organização | Papéis |
|---|---|---|
| `ana.ribeiro@demo.psicosaas.test` | Consultório Ana Ribeiro (Demo) | Proprietária + Psicóloga |
| `ana.ribeiro@demo.psicosaas.test` | Clínica Bem-Estar (Demo) | Psicóloga (troca de organização pelo menu do usuário) |
| `carla.mendes@demo.psicosaas.test` | Clínica Bem-Estar (Demo) | Proprietária + Administração |
| `bruno.costa@demo.psicosaas.test` | Clínica Bem-Estar (Demo) | Psicólogo |
| `recepcao@demo.psicosaas.test` | Clínica Bem-Estar (Demo) | Recepção |
| `financeiro@demo.psicosaas.test` | Clínica Bem-Estar (Demo) | Financeiro |

O seed também cria pacientes fictícios (sem CPF) — três no consultório da Ana e quatro na clínica,
com vínculos a Bruno e Ana — e consultas fictícias em torno da data da primeira execução (ontem,
amanhã e nos próximos dias, horário de Brasília). Experimente entrar como `bruno.costa@...` (vê apenas
os pacientes e consultas dele), `financeiro@...` (somente leitura) e `carla.mendes@...` (gestão da equipe).

### Quem pode o quê

| Papel | Pacientes | Agenda | Financeiro | Equipe |
|---|---|---|---|---|
| Proprietário(a) / Administração | ver, cadastrar, editar e vincular todos | ver e gerenciar toda a agenda | cobranças, pagamentos e resumo | gerenciar membros e papéis (papel de proprietário só por proprietário) |
| Recepção | ver, cadastrar, editar e vincular todos | ver e gerenciar toda a agenda | — | — |
| Financeiro | ver todos (somente leitura) | ver toda a agenda (somente leitura) | cobranças, pagamentos e resumo | — |
| Psicólogo(a) | ver e editar apenas os vinculados; ao cadastrar, fica vinculado | ver e gerenciar só as próprias consultas | — | — |

Regras da agenda: só é possível agendar com psicólogo **vinculado** ao paciente, pacientes inativos não
são agendados e o mesmo psicólogo não pode ter consultas sobrepostas (agendada, confirmada ou concluída).
Horários são gravados em UTC e exibidos no fuso America/Sao_Paulo.

### Financeiro

Cobranças são geradas a partir de consultas (tela **Financeiro** → "Nova cobrança"), com valor e vencimento
sugeridos pela consulta. Regras: consulta cancelada não gera cobrança; uma cobrança ativa por consulta;
pagamentos parciais ou integrais **lançados manualmente** (PIX, dinheiro, cartões, transferência, outro) sem
ultrapassar o saldo; cobrança sem pagamento pode ser cancelada e, com pagamento, estornada (registro simulado).
A situação "Vencida" é calculada pela data de vencimento (horário de Brasília). O resumo mostra recebido e
faturado no mês, saldo em aberto e vencido. O seed cria uma cobrança paga (consultório) e uma parcialmente
paga e vencida (clínica). Detalhes em [ADR-013](docs/architecture-decisions.md).

### Lembrete de cobrança por WhatsApp

No detalhe de uma cobrança em aberto, "Gerar lembrete de cobrança" monta uma mensagem **apenas administrativa**
(primeiro nome, data da consulta, saldo, vencimento e as instruções de pagamento definidas em **Configurações**).

- **Modo Demo (padrão):** nada é enviado automaticamente. A mensagem fica registrada como *Simulada* e o sistema
  oferece o link `wa.me` para abrir o WhatsApp e enviar manualmente.
- **Modo Meta Cloud (opcional):** usa a WhatsApp Cloud API oficial com um modelo aprovado. Configure somente por
  variáveis de ambiente ou User Secrets; com qualquer valor faltando, o sistema permanece em Demo:

  ```bash
  dotnet user-secrets set "WhatsApp:Provider" "MetaCloud" --project src/PsicoSaaS.Api
  ```

  Também são necessários `WhatsApp:MetaCloud:ApiVersion` (confirme na documentação da Meta),
  `WhatsApp:MetaCloud:PhoneNumberId`, `WhatsApp:MetaCloud:AccessToken` e `WhatsApp:MetaCloud:TemplateName`
  (modelo com 6 parâmetros de corpo: nome, organização, data da consulta, valor, vencimento e instruções).

O histórico fica em **Financeiro → Mensagens de WhatsApp**. Automação do WhatsApp Web ou APIs não oficiais não são
usadas. Detalhes em [ADR-014](docs/architecture-decisions.md).

### Prontuário e áudio

O atendimento é aberto pela agenda ("Abrir atendimento", só para o psicólogo da consulta) e reúne o
registro clínico e a área de áudio:

- **Registro clínico:** rascunho editável só pelo autor; ao finalizar, o texto fica imutável e correções
  entram como adendos com justificativa. Texto, adendos e justificativas são criptografados antes de ir
  para o MySQL.
- **Áudio:** gravação pelo navegador (MediaRecorder) ou envio de arquivo (WebM, OGG, MP3, M4A/MP4, WAV,
  até 25 MB), liberados só após confirmar a ciência/autorização do paciente. Os bytes são criptografados
  e gravados em `src/PsicoSaaS.Api/App_Data/EncryptedAudio/{GUID}.bin` (fora do Git); a reprodução passa
  sempre pela API autenticada.
- **Acesso:** apenas psicólogos vinculados ao paciente. Proprietário(a), administração, recepção e
  financeiro recebem acesso negado, mesmo sendo administradores. Leituras são auditadas.
- **Transcrição automática:** não implementada; existe apenas o ponto de extensão desativado.

Para conferir a criptografia no banco (o conteúdo aparece como `CfDJ8…`, nunca em texto claro):

```sql
SELECT Status, LEFT(ContentProtected, 40) FROM psicosaas.ClinicalRecords;
```

Detalhes em [ADR-009, ADR-011 e ADR-012](docs/architecture-decisions.md).

## Testes

```bash
dotnet test
```

```bash
npm --prefix frontend/psicosaas-web run test:ci
```

Os testes de integração do backend usam o MySQL local no banco `psicosaas_test`, que é
**apagado e recriado** a cada execução (a fixture recusa bancos cujo nome não termine em
`_test`). Sem `ConnectionStrings:TestConnection` configurada, esses testes aparecem como
ignorados, com o motivo.

## Segurança local e limitações

- Senhas: ASP.NET Core Identity (hash próprio do framework), bloqueio após 5 tentativas.
- Sessão: access token JWT de 15 minutos mantido só em memória no navegador; refresh token em
  cookie `HttpOnly`, `Secure`, `SameSite=Strict`, com rotação, detecção de reuso e revogação.
  No banco fica apenas o hash SHA-256 do refresh token.
- Multi-tenancy: a organização ativa vem do token e é revalidada no banco a cada requisição;
  filtros globais do EF Core e validação em `SaveChanges` impedem leitura/escrita fora dela.
- As chaves do Data Protection ficam em `%LOCALAPPDATA%\ASP.NET\DataProtection-Keys`,
  protegidas por DPAPI e vinculadas ao usuário Windows que executa a API. Trocar de usuário ou
  de computador, ou apagar essa pasta, impede a leitura dos dados criptografados (registros
  clínicos e áudios). Data Protection protege os dados em repouso, mas não contra quem controla o
  computador ou o processo em execução.
- Nome, telefone e e-mail de pacientes ficarão em texto simples para permitir busca e WhatsApp;
  são protegidos por autorização, não por criptografia.
- Abrir o app em várias abas pode, raramente, provocar renovações simultâneas interpretadas
  como reuso de token; nesse caso basta entrar novamente.
