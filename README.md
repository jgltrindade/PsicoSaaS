# PsicoSaaS

Aplicação web de gestão para psicólogos independentes e clínicas: pacientes, agenda, registros
clínicos criptografados, áudio protegido, cobranças e mensagens de cobrança por WhatsApp.

> ⚠️ **Projeto de portfólio, executado localmente.** Não utilize dados reais de pacientes.
> O protótipo não é uma solução certificada em LGPD/CFP nem está pronto para produção.

**Status:** MVP concluído (Fases 0 a 7): autenticação, multi-tenancy, proteção local, pacientes, equipe,
agenda com unidades, prontuário criptografado, áudio protegido, financeiro, WhatsApp em modo Demo, painel
por papel e recuperação de senha simulada. Histórico em [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md).

| Documento | Conteúdo |
|---|---|
| [docs/arquitetura.md](docs/arquitetura.md) | Camadas, fluxo de requisição, módulos e modelo de dados |
| [docs/api.md](docs/api.md) | Endpoints, papéis e convenções de erro |
| [docs/seguranca-local.md](docs/seguranca-local.md) | Segredos, sessão, isolamento, criptografia e como verificar |
| [docs/architecture-decisions.md](docs/architecture-decisions.md) | Decisões técnicas (ADRs) |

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
scripts/                     configuração local, backup e restauração dos dados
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
amanhã e nos próximos dias, horário de Brasília) e duas unidades de atendimento na clínica. Experimente
entrar como `bruno.costa@...` (vê apenas os pacientes e consultas dele), `financeiro@...` (somente leitura)
e `carla.mendes@...` (gestão da equipe e configurações).

### Painel inicial

A página **Início** muda conforme o papel: consultas de hoje e dos próximos 7 dias (o psicólogo vê só as
próprias, com atalho "Abrir atendimento"), pacientes ativos, quantidade de prontuários em rascunho do
próprio psicólogo (sem conteúdo) e, para proprietário(a), administração e financeiro, o resumo financeiro do mês.

### Unidades de atendimento

Em **Configurações**, proprietário(a) e administração cadastram unidades (nome e endereço). Ao agendar, a
unidade é opcional; unidades desativadas não aparecem para novas consultas, mas continuam nas antigas.

### Equipe e convites

Em **Equipe**, proprietário(a) e administração usam **Convidar membro** (nome, e-mail e papéis). Ninguém é
adicionado diretamente: a pessoa recebe um link (na caixa de saída local, em Development) e só entra na
organização ao aceitar — criando a própria senha ou, se já usa o PsicoSaaS, confirmando a senha dela. O gestor
não descobre se o e-mail já tinha conta nem vê dados de outras organizações. Convites valem 7 dias, aparecem
em "Convites aguardando aceite" e podem ser cancelados; convidar o mesmo e-mail de novo invalida o link anterior.
Detalhes em [ADR-018](docs/architecture-decisions.md).

### Minha conta, sessões e auditoria

- **Minha conta** (menu do usuário): troca de senha (exige a atual; encerra todas as sessões e mantém só este navegador)
  e lista de sessões ativas, com opção de encerrar uma ou todas as outras. Sessões expiram após 7 dias sem uso ou 30 dias
  após o login.
- **Auditoria** (Owner/ClinicAdmin): falhas de login, redefinições e trocas de senha, sessões encerradas, acessos negados
  e operações administrativas das organizações que você administra, com filtros por período, organização, usuário e
  tipo. Os registros não guardam senhas, tokens nem conteúdo clínico.

### Recuperação de senha (simulada)

Na tela de login, "Esqueci minha senha" pede o e-mail. **Nenhum e-mail é enviado**: em Development, a
mensagem com o link fica em `%LOCALAPPDATA%\PsicoSaaS\DevOutbox\` (um `.txt` por mensagem, fora do repositório).
Abra o link no navegador, defina a nova senha (todas as sessões abertas são encerradas) e entre de novo.
O link vale 60 minutos e só pode ser usado uma vez. Detalhes em [ADR-017](docs/architecture-decisions.md).

### Quem pode o quê

| Papel | Pacientes | Agenda | Prontuário e áudio | Financeiro | Equipe e configurações |
|---|---|---|---|---|---|
| Proprietário(a) / Administração | ver, cadastrar, editar e vincular todos | ver e gerenciar toda a agenda | — | cobranças, pagamentos e resumo | gerenciar membros, papéis (proprietário só por proprietário) e unidades |
| Recepção | ver, cadastrar, editar e vincular todos | ver e gerenciar toda a agenda | — | — | — |
| Financeiro | ver todos (somente leitura) | ver toda a agenda (somente leitura) | — | cobranças, pagamentos e resumo | — |
| Psicólogo(a) | ver e editar apenas os vinculados; ao cadastrar, fica vinculado | ver e gerenciar só as próprias consultas | dos pacientes vinculados | — | — |

Regras da agenda: só é possível agendar com psicólogo **vinculado** ao paciente, pacientes inativos não
são agendados e o mesmo psicólogo não pode ter consultas sobrepostas (agendada, confirmada ou concluída).
Horários são gravados em UTC e exibidos no fuso America/Sao_Paulo.

A sobreposição só é aceita se for habilitada explicitamente no servidor (ex.: atendimentos em grupo), para toda a
instalação; as demais regras continuam valendo e **Configurações** mostra a regra em uso:

```bash
dotnet user-secrets set "Scheduling:AllowOverlappingAppointments" "true" --project src/PsicoSaaS.Api
```

### Financeiro

Cobranças são geradas a partir de consultas (tela **Financeiro** → "Nova cobrança"), com valor e vencimento
sugeridos pela consulta. Regras: consulta cancelada não gera cobrança; uma cobrança ativa por consulta;
pagamentos parciais ou integrais **lançados manualmente** (PIX, dinheiro, cartões, transferência, outro) sem
ultrapassar o saldo; cobrança sem pagamento pode ser cancelada e, com pagamento, estornada (registro simulado).
A situação "Vencida" é calculada pela data de vencimento (horário de Brasília). O resumo mostra recebido e
faturado no mês, saldo em aberto e vencido. O seed cria uma cobrança paga (consultório) e uma parcialmente
paga e vencida (clínica). Detalhes em [ADR-013](docs/architecture-decisions.md).

Agenda e financeiro andam juntos ([ADR-020](docs/architecture-decisions.md)):

| Ação na consulta | Cobrança pendente, sem pagamento | Cobrança com pagamento |
|---|---|---|
| Cancelar | cancelada junto, com motivo (fica no histórico) | cancelamento recusado até o financeiro estornar |
| Registrar falta | mantida (falta pode ser cobrada); lembrete permitido | mantida |
| Remarcar data | vencimento acompanha, se era a data da sessão | vencimento mantido |
| Alterar preço | valor acompanha, se era o preço anterior (valor ajustado à mão é mantido); preço zero cancela | alteração recusada |

Lembretes por WhatsApp nunca são gerados para consulta cancelada. O banco garante no máximo uma cobrança ativa
por consulta (índice único), mesmo com cliques/requisições simultâneos.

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

Pagamentos são sempre lançados manualmente: não há gateway de pagamento nem confirmação bancária simulada.
`IPaymentGateway` existe apenas como ponto de extensão para uma integração futura ([ADR-028](docs/architecture-decisions.md)).

Um lembrete igual (mesmo saldo, vencimento e instruções) não é gerado de novo para a mesma cobrança dentro de 24 horas.
Lembretes que o sistema não enviou (simulados ou com falha) podem ser **descartados** no detalhe da cobrança: saem
dali e ficam no histórico como "Descartada". Mensagens já enviadas ao paciente pela API da Meta não são descartáveis.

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
  e gravados em `%LOCALAPPDATA%\PsicoSaaS\EncryptedAudio\{GUID}.bin` (fora do repositório); a reprodução passa
  sempre pela API autenticada.
- **Acesso:** apenas psicólogos vinculados ao paciente. Proprietário(a), administração, recepção e
  financeiro recebem acesso negado, mesmo sendo administradores. Leituras são auditadas.
- **Transcrição automática:** não implementada; existe apenas o ponto de extensão desativado.

Para conferir a criptografia no banco (o conteúdo aparece como `CfDJ8…`, nunca em texto claro):

```sql
SELECT Status, LEFT(ContentProtected, 40) FROM psicosaas.ClinicalRecords;
```

Detalhes em [ADR-009, ADR-011 e ADR-012](docs/architecture-decisions.md).

## Dados locais, backup e restauração

Tudo o que não está no MySQL fica **fora do repositório**, em `%LOCALAPPDATA%\PsicoSaaS\` (configurável em
`LocalData:RootPath`, sempre caminho absoluto):

| Pasta | Conteúdo |
|---|---|
| `DataProtection-Keys\` | key ring do Data Protection (chaves cifradas por DPAPI do seu usuário Windows) |
| `EncryptedAudio\` | áudios criptografados |
| `DevOutbox\` | e-mails simulados (convites, redefinição de senha) |

Prontuários e áudios **só abrem com as chaves do mesmo key ring**: guarde banco, chaves e áudios juntos.
Na primeira execução após a atualização, a API copia as chaves da pasta antiga do ASP.NET
(`%LOCALAPPDATA%\ASP.NET\DataProtection-Keys`) e move os arquivos de `src/PsicoSaaS.Api/App_Data` para cá,
sem sobrescrever nada.

Backup completo (banco + chaves + áudios, com SHA-256 de cada arquivo; pasta acessível só ao seu usuário;
destino padrão `%USERPROFILE%\PsicoSaaS-Backups`):

```bash
powershell -ExecutionPolicy Bypass -File scripts/backup-local-data.ps1
```

Ensaio de restauração sem tocar nos dados reais (banco de testes + pasta temporária, com verificação ao final):

```bash
powershell -ExecutionPolicy Bypass -File scripts/restore-local-data.ps1 -BackupPath <pasta-do-backup> -ConnectionStringName TestConnection -DataRoot C:\Temp\psicosaas-restore -Force
```

Conferir se todo o conteúdo protegido abre com as chaves e pastas atuais (exibe só contagens; código de saída 2 se
algo não abrir):

```bash
dotnet run --project src/PsicoSaaS.Api -- --verify-protected-data
```

O backup só é restaurável pelo **mesmo usuário Windows** (DPAPI). Restaurar sobre os dados em uso exige a API
parada e `-Force` (os arquivos atuais são preservados em `_antes-da-restauracao-*`). Detalhes em
[docs/seguranca-local.md](docs/seguranca-local.md) e [ADR-019](docs/architecture-decisions.md).

## Testes

```bash
dotnet test
```

```bash
npm --prefix frontend/psicosaas-web run test:ci
```

Inclui o roteiro de aceite do MVP de ponta a ponta (`AcceptanceFlowTests`: organização, pacientes, agenda,
prontuário cifrado, áudio cifrado, cobrança com pagamento parcial e quitação, WhatsApp Demo, isolamento e
bloqueio clínico de perfis administrativos).

Os testes de integração do backend usam o MySQL local no banco `psicosaas_test`, que é
**apagado e recriado** a cada execução (a fixture recusa bancos cujo nome não termine em
`_test`). Sem `ConnectionStrings:TestConnection` configurada, esses testes aparecem como
ignorados, com o motivo.

## Segurança local e limitações

Cabeçalhos HTTP de segurança (CSP, anti-clickjacking, `nosniff`, `no-referrer`) valem na API e no `ng serve`;
confira com `powershell -ExecutionPolicy Bypass -File scripts/check-security-headers.ps1` com os dois rodando.

Resumo abaixo; detalhes e como verificar cada item em [docs/seguranca-local.md](docs/seguranca-local.md).

- Senhas: ASP.NET Core Identity (hash próprio do framework). Login com mensagem e tempo de resposta iguais para
  e-mail inexistente, senha errada e bloqueio; 5 falhas bloqueiam só a origem (e-mail + IP) que errou, e um
  limite maior por conta protege contra ataques distribuídos — terceiros não bloqueiam o dono da conta.
- Recuperação de senha sem e-mail real: link só na caixa de saída local em Development; resposta igual para
  e-mails cadastrados ou não; token fora de respostas e logs.
- Sessão: access token JWT de 15 minutos mantido só em memória no navegador; refresh token em
  cookie `HttpOnly`, `Secure`, `SameSite=Strict`, com rotação atômica, detecção de reuso e revogação.
  No banco fica apenas o hash SHA-256 do refresh token. Logout, redefinição de senha e troca de organização
  invalidam o access token **na hora** (o token carrega a sessão, conferida a cada requisição).
- Multi-tenancy: a organização ativa vem do token e é revalidada no banco a cada requisição;
  filtros globais do EF Core e validação em `SaveChanges` impedem leitura/escrita fora dela.
- As chaves do Data Protection ficam em `%LOCALAPPDATA%\PsicoSaaS\DataProtection-Keys`,
  protegidas por DPAPI e vinculadas ao usuário Windows que executa a API. Trocar de usuário ou
  de computador, ou apagar essa pasta sem backup, impede a leitura dos dados criptografados (registros
  clínicos e áudios) — faça backups com `scripts/backup-local-data.ps1`. Data Protection protege os dados em repouso, mas não contra quem controla o
  computador ou o processo em execução.
- Nome, telefone e e-mail de pacientes ficarão em texto simples para permitir busca e WhatsApp;
  são protegidos por autorização, não por criptografia.
- Várias abas renovando a sessão ao mesmo tempo: só uma renovação vence; as outras recebem 409 e repetem
  automaticamente, sem derrubar a sessão.
- Acessibilidade básica: link "Pular para o conteúdo" (primeiro Tab), item de menu ativo anunciado
  (`aria-current`), rótulos em formulários e mensagens de erro com `role="alert"`. Não houve auditoria
  formal de WCAG.
- Fora do escopo: e-mail real, MFA, retenção formal de prontuários (CFP), backup automatizado,
  implantação em nuvem e transcrição de áudio.
