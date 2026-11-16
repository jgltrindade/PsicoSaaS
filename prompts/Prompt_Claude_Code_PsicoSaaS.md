# Prompt mestre para Claude Code — Projeto PsicoSaaS

> **Como usar:** abra a pasta raiz do projeto no Claude Code e cole todo o conteúdo deste arquivo. O prompt foi pensado para um projeto de portfólio executado localmente no Windows. Ele orienta a implementação por etapas, com builds e testes entre elas.

---

## PAPEL E OBJETIVO

Atue como um engenheiro de software sênior full-stack, com experiência em .NET, Angular, MySQL, segurança de aplicações web e arquitetura multi-tenant.

Sua tarefa é implementar o **PsicoSaaS**, uma aplicação web de gestão para psicólogos independentes e clínicas. O projeto é um **protótipo de portfólio pessoal**, executado localmente em uma máquina Windows. Não trate o projeto como uma plataforma pronta para armazenar dados reais de pacientes ou como uma solução certificada em LGPD/CFP.

A aplicação deve demonstrar uma solução funcional de ponta a ponta, com código organizado, testes, documentação e instruções reproduzíveis de execução.

**Não gere todo o código de uma só vez sem verificar compatibilidade e funcionamento.** Trabalhe em etapas pequenas, mantenha o projeto compilável e execute builds/testes após cada etapa. Não pare apenas em um plano: depois de inspecionar o repositório, comece a implementação da primeira etapa viável.

## 1. TECNOLOGIAS E DECISÕES FIXAS

Use as tecnologias abaixo, respeitando a compatibilidade real entre as versões:

- **Backend:** .NET 10 LTS, ASP.NET Core Web API.
- **ORM:** Entity Framework Core 10.
- **Banco:** MySQL 8.4 LTS.
- **Provedor EF Core/MySQL:** preferir o provedor oficial `MySql.EntityFrameworkCore` do Oracle MySQL Connector/NET em versão estável compatível com EF Core 10 e .NET 10. Confirme a matriz de compatibilidade e valide com `dotnet restore` e `dotnet build` antes de continuar.
- **Não usar automaticamente Pomelo 9.x com EF Core 10.** A matriz publicada do Pomelo 9.x consultada indica EF Core 9.0.x. Só use Pomelo se existir uma versão estável oficialmente compatível com EF Core 10 no momento da implementação e isso for comprovado.
- **Frontend:** Angular 22, utilizando a versão estável mais recente compatível no momento da instalação.
- **UI:** Angular Material.
- **Formulários:** Reactive Forms.
- **Reatividade:** Angular Signals e RxJS quando apropriado.
- **Testes backend:** xUnit.
- **Criptografia local:** ASP.NET Core Data Protection com proteção das chaves via Windows DPAPI.
- **Áudio:** MediaRecorder no navegador e armazenamento criptografado em disco pelo backend.
- **Documentação API:** OpenAPI/Swagger em Development.

Não introduza microsserviços, Kubernetes, Azure, AWS, Key Vault, Redis, RabbitMQ, CQRS/MediatR ou bibliotecas complexas sem justificativa concreta. O projeto deve permanecer simples o suficiente para ser desenvolvido e mantido por uma única pessoa.

## 2. COMO COMEÇAR

1. Inspecione os arquivos e pastas existentes antes de modificá-los.
2. Identifique se o repositório está vazio ou se já existe código.
3. Preserve funcionalidades e convenções que já estejam corretas.
4. Caso o repositório esteja vazio, crie a solução e a estrutura descrita neste prompt.
5. Antes de instalar dependências, verifique a compatibilidade das versões .NET, EF Core, MySQL Provider, Angular, Node.js e TypeScript.
6. Crie um arquivo `docs/IMPLEMENTATION_PLAN.md` com as etapas e marque o andamento conforme implementar.
7. Crie/atualize `README.md` com pré-requisitos, configuração e comandos reais.
8. Não invente resultados de build ou testes. Execute os comandos e informe o resultado verdadeiro.

Se a versão estável de algum pacote não for compatível, procure a alternativa oficial compatível e registre a decisão em `docs/architecture-decisions.md`. Não force downgrade silencioso nem instale pacote preview sem avisar.

## 3. VISÃO DO PRODUTO

O PsicoSaaS centraliza:

- cadastro e gerenciamento de pacientes;
- gerenciamento de psicólogos, funcionários e permissões;
- agenda e agendamentos;
- registro clínico por texto;
- gravação/upload e reprodução de áudio associado a atendimento;
- controle de cobranças e pagamentos;
- envio/preparação de cobrança pelo WhatsApp;
- dashboard administrativo e financeiro.

A mesma aplicação atende um consultório individual e uma clínica. O consultório individual também é uma `Organization`, normalmente com um único usuário. Clínicas podem ter vários usuários com papéis distintos.

O projeto deve nascer preparado para multi-tenancy, mesmo sendo local.

## 4. ESCOPO DO MVP

### 4.1 Entregas obrigatórias

1. Login e autenticação.
2. Cadastro de organização Individual ou Clinic.
3. Associação de usuários a organizações e papéis por organização.
4. Isolamento multi-tenant com `OrganizationId`.
5. CRUD de pacientes.
6. Associação de paciente a psicólogo.
7. Agenda e CRUD de consultas.
8. Registro clínico textual criptografado.
9. Gravação pelo navegador e upload de áudio; arquivo protegido antes de ser salvo em disco.
10. Download/reprodução do áudio somente por endpoint autenticado e autorizado.
11. Cobranças vinculadas a consultas.
12. Pagamentos manuais integrais e parciais.
13. Resumo financeiro básico.
14. WhatsApp em modo Demo, com mensagem registrada e link `wa.me` para abertura manual.
15. Dashboard com indicadores básicos.
16. Testes automatizados para criptografia, autorização, isolamento de tenants e regras financeiras.
17. README e instruções para executar tudo localmente.

### 4.2 Não implementar no MVP

- Aplicativo mobile nativo.
- Portal completo do paciente.
- Assinatura SaaS real, checkout ou cobrança recorrente do plano.
- Gateway bancário real. Os pagamentos serão lançamentos manuais.
- Transcrição automática por IA. O MVP grava e armazena áudio e permite registro textual independente. Deixe uma interface futura para transcrição, sem enviar dados a serviços externos.
- Diagnóstico ou orientação clínica por IA.
- Videochamada/teleconsulta integrada.
- WhatsApp Web automatizado, Selenium ou scraping.

## 5. PAPÉIS E AUTORIZAÇÃO

As funções são específicas por organização e devem ser guardadas em `OrganizationMembership`.

Papéis iniciais:

- `Owner`: gerencia configurações e usuários da organização; não recebe acesso automático ao conteúdo clínico de profissionais.
- `ClinicAdmin`: gerencia a operação administrativa; não recebe acesso automático a prontuários.
- `Psychologist`: gerencia seus atendimentos e acessa dados clínicos de pacientes atribuídos a ele.
- `Receptionist`: cadastro administrativo básico, agenda e confirmações; não acessa prontuários nem áudios.
- `Financial`: cobranças, pagamentos e relatórios financeiros; não acessa prontuários nem áudios.

Regras obrigatórias:

- O backend é a fonte final da autorização.
- Angular guards e ocultação de botões são apenas UX.
- Todo acesso clínico exige papel `Psychologist` e vínculo ativo com paciente, ou uma permissão explícita de compartilhamento implementada e auditada.
- `Receptionist` e `Financial` não podem acessar texto clínico, transcrições ou gravações.
- Administrador da organização não deve ganhar automaticamente permissão clínica.
- A API deve retornar 404 ou 403 de forma consistente para recursos não autorizados, sem revelar dados de outro tenant.

## 6. MULTI-TENANCY — REQUISITO CRÍTICO

Adote inicialmente **shared database / shared schema**: um MySQL, tabelas compartilhadas e `OrganizationId` em todas as entidades de negócio pertencentes a uma organização.

Implemente:

1. `ICurrentOrganization` ou `ITenantContext` como serviço scoped.
2. Organização ativa extraída da identidade autenticada e validada contra `OrganizationMembership`.
3. Global Query Filters do EF Core em todas as entidades tenant-owned.
4. Validação de `OrganizationId` em toda operação de escrita.
5. Validação explícita de relacionamentos: paciente, consulta, cobrança, gravação e profissional devem pertencer à mesma organização.
6. Índices e constraints compostas sempre que apropriado para evitar referências cruzadas entre tenants.
7. Testes de isolamento comprovando que usuário do Tenant A não lista, consulta, altera, exclui, paga ou baixa arquivos do Tenant B.
8. Cuidado específico com SQL direto, `IgnoreQueryFilters`, relatórios, downloads, tarefas em background e endpoints de administração.

**Nunca confie em um `organizationId` enviado pelo Angular como autorização.** Se houver endpoint para trocar organização ativa, verifique membership e emita uma nova sessão/token para o contexto selecionado.

## 7. AUTENTICAÇÃO

Use ASP.NET Core Identity para usuários e senhas.

Implemente uma estratégia adequada para SPA:

- access token de curta duração;
- refresh token em cookie HttpOnly, SameSite apropriado e política Secure ajustada por ambiente;
- armazenar hash do refresh token no banco, nunca o token em texto puro;
- rotação e revogação do refresh token;
- logout com revogação.

Não guardar senha em texto puro. Não implementar hash próprio. Use os mecanismos de senha do ASP.NET Core Identity.

Se, após avaliar o ambiente local, optar por autenticação via cookie de sessão em vez de JWT, documente a escolha e configure CORS, credentials e proteção CSRF corretamente. Não misture abordagens incompletas.

## 8. CRIPTOGRAFIA LOCAL — SIMPLES E OBRIGATÓRIA

A execução-alvo é Windows local. Use **ASP.NET Core Data Protection**. Não implemente AES manualmente, não crie uma chave fixa e não coloque segredo em `appsettings.json` ou no código.

Configuração esperada no `Program.cs`:

```csharp
builder.Services.AddDataProtection()
    .SetApplicationName("PsicoSaaS")
    .ProtectKeysWithDpapi();
```

Use o repositório padrão de chaves no perfil do Windows. Não configure um caminho customizado para as chaves sem necessidade; a mudança do repositório pode desativar a proteção automática em repouso, a menos que DPAPI seja explicitamente configurado.

A proteção é vinculada ao usuário Windows que executa a aplicação e à máquina/ambiente local. Documente que trocar de usuário, computador ou apagar o key ring poderá impedir a descriptografia.

Crie uma abstração central, por exemplo:

```csharp
public interface IClinicalDataProtector
{
    string ProtectText(string value);
    string UnprotectText(string protectedValue);
    byte[] ProtectBytes(byte[] value);
    byte[] UnprotectBytes(byte[] protectedValue);
}
```

Crie protectors com propósitos separados e versionados:

- `PsicoSaaS.ClinicalText.v1`
- `PsicoSaaS.AudioFile.v1`

Criptografar obrigatoriamente:

- texto de registros clínicos;
- texto de adendos/correções;
- transcrições, caso venham a existir;
- bytes dos arquivos de áudio antes de gravar no disco.

Para áudio:

- gravar em uma pasta privada fora de `wwwroot`, por exemplo `App_Data/EncryptedAudio`;
- usar identificador aleatório/GUID para o nome do arquivo;
- guardar no MySQL apenas metadados e a chave lógica do arquivo;
- validar tamanho, extensão e MIME type;
- exigir autorização antes de descriptografar e transmitir ao navegador;
- limitar o tamanho inicial (por exemplo, 25 MB) por configuração.

Tratar `CryptographicException` sem retornar dados parciais. Não registrar texto, bytes, chaves, token ou conteúdo clínico em logs.

Campos como nome e telefone podem ficar em texto simples no protótipo para possibilitar pesquisa e uso do WhatsApp; documente essa limitação e proteja-os por autorização. Não afirmar que todos os dados pessoais estão criptografados.

Crie testes de round-trip para texto e bytes e teste de falha quando o conteúdo protegido for adulterado.

## 9. MODELO DE DOMÍNIO

Crie entidades com nomes consistentes e `OrganizationId` obrigatório em todas as entidades tenant-owned.

Entidades mínimas:

- `Organization`: Id, Name, Type (Individual/Clinic), CreatedAt, IsActive.
- `OrganizationMembership`: Id, OrganizationId, UserId, Role, IsActive.
- `OrganizationUnit`: Id, OrganizationId, Name, Address opcional.
- `Patient`: Id, OrganizationId, FullName, BirthDate opcional, Phone, Email opcional, CPF opcional, Status.
- `PatientProfessionalAssignment`: Id, OrganizationId, PatientId, ProfessionalUserId, IsActive.
- `Appointment`: Id, OrganizationId, PatientId, ProfessionalUserId, UnitId opcional, StartsAtUtc, DurationMinutes, Type, Status, Price.
- `ClinicalRecord`: Id, OrganizationId, PatientId, AppointmentId, AuthorUserId, ContentProtected, Status, CreatedAt, FinalizedAt opcional.
- `ClinicalRecordAddendum`: Id, OrganizationId, ClinicalRecordId, AuthorUserId, ContentProtected, Reason, CreatedAt.
- `AudioRecording`: Id, OrganizationId, PatientId, AppointmentId, AuthorUserId, StorageKey, ContentType, SizeBytes, DurationSeconds, ConsentConfirmedAt.
- `Charge`: Id, OrganizationId, AppointmentId, PatientId, Amount, DueDate, Description, Status.
- `Payment`: Id, OrganizationId, ChargeId, Amount, Method, PaidAt, Notes opcional.
- `WhatsAppMessage`: Id, OrganizationId, PatientId, ChargeId opcional, ToPhone, Provider, Status, SentAt opcional, ProviderMessageId opcional.
- `AuditLog`: Id, OrganizationId, ActorUserId, Action, EntityName, EntityId, OccurredAt, MetadataJson opcional.

ASP.NET Core Identity terá suas próprias entidades/tabelas.

Boas práticas de persistência:

- Valores financeiros em `decimal`/`DECIMAL`, nunca `float` ou `double`.
- Datas armazenadas em UTC e exibidas no Angular em `America/Sao_Paulo`.
- Índices compostos com `OrganizationId`.
- Não expor entidades EF diretamente nos controllers; utilizar DTOs.
- Não fazer hard delete de registros clínicos finalizados; usar adendo/correção e trilha de auditoria.

## 10. REGRAS DE NEGÓCIO

### Pacientes e consultas

- Um paciente pertence a uma organização.
- Um paciente pode ser atribuído a um ou mais psicólogos da mesma organização.
- Uma consulta referencia paciente e psicólogo da mesma organização.
- Impedir sobreposição de consultas ativas do mesmo profissional.
- Status de consulta: `Scheduled`, `Confirmed`, `Completed`, `Cancelled`, `NoShow`.
- Uma consulta cancelada não deve gerar cobrança automática.
- Registrar horário UTC; apresentar horário local.

### Registros clínicos

- Registro sempre vinculado a paciente, organização, autor e consulta quando aplicável.
- Permitir rascunho e finalização.
- Registro finalizado não pode ser sobrescrito sem histórico; correção deve gerar adendo com justificativa.
- Conteúdo protegido no banco não pode aparecer em texto legível quando inspecionado diretamente.

### Áudio

- Gravação desativada até o profissional marcar confirmação de ciência/autorização no protótipo.
- Mostrar aviso claro de gravação.
- Permitir upload e gravação via `MediaRecorder` quando suportado pelo navegador.
- Áudio nunca será acessível por URL pública sem autenticação.

### Financeiro

- Uma cobrança pode ter vários pagamentos.
- Permitir pagamentos parciais.
- Saldo = valor da cobrança menos pagamentos válidos.
- Estados: `Pending`, `PartiallyPaid`, `Paid`, `Overdue`, `Cancelled`, `Refunded`.
- Não permitir que pagamentos ultrapassem o saldo sem regra explícita.
- Registro de pagamento é manual no MVP; não afirmar que houve confirmação bancária automática.

### WhatsApp

- Mensagem deve ser estritamente administrativa/financeira.
- Não inserir diagnóstico, evolução, motivo da consulta ou outro dado clínico.
- Modo Demo grava `WhatsAppMessage` como `Simulated` e gera link `https://wa.me/{numero}?text={mensagemCodificada}`.
- Opcionalmente criar adaptador para Meta WhatsApp Cloud API oficial, carregando credenciais apenas de variáveis de ambiente/User Secrets. Se não houver credenciais, permanecer no Demo.
- Não utilizar Selenium, automação do WhatsApp Web ou APIs não oficiais.

## 11. FRONTEND ANGULAR

Organize por features, usando standalone components:

```text
src/app/
  core/          # auth, interceptors, guards, api, layout, tenant context
  shared/        # componentes, pipes e utilitários compartilhados
  features/
    dashboard/
    patients/
    agenda/
    clinical-records/
    finance/
    team/
    settings/
```

Telas obrigatórias:

1. Login.
2. Dashboard.
3. Lista/cadastro/detalhe de pacientes.
4. Agenda semanal/mensal e formulário de consulta.
5. Atendimento com editor de texto clínico, estado do registro e área de áudio.
6. Financeiro com cobranças e pagamentos.
7. Equipe/permissões básicas.
8. Configurações da organização e modo WhatsApp.

Diretrizes:

- Interface em pt-BR.
- Moeda em BRL com vírgula decimal.
- Datas no formato brasileiro.
- Layout responsivo, priorizando desktop.
- Componentes acessíveis, labels e mensagens de validação claras.
- Interceptor HTTP para autenticação e tratamento padronizado de erros.
- Guards para controlar navegação por perfil, mantendo validação no backend.
- Evitar componente gigante; separar formulários, tabelas, modais e serviços.
- Não colocar conteúdo clínico em logs do navegador ou ferramentas de analytics.

## 12. ENDPOINTS SUGERIDOS

Implemente controllers REST em `/api` e documente no Swagger:

- Auth: `POST /api/auth/register-organization`, `POST /api/auth/login`, `POST /api/auth/logout`, `GET /api/auth/me`, `POST /api/auth/refresh`.
- Organizations: `GET /api/organizations`, `GET /api/organizations/current`, `POST /api/organizations/switch`.
- Patients: `GET/POST /api/patients`, `GET/PUT /api/patients/{id}`, `POST /api/patients/{id}/assignments`.
- Appointments: `GET/POST /api/appointments`, `GET/PUT /api/appointments/{id}`, `POST /api/appointments/{id}/cancel`, `POST /api/appointments/{id}/complete`.
- Clinical: `GET/POST /api/patients/{patientId}/clinical-records`, `GET /api/clinical-records/{id}`, `POST /api/clinical-records/{id}/finalize`, `POST /api/clinical-records/{id}/addenda`.
- Audio: `POST /api/appointments/{appointmentId}/audio`, `GET /api/audio/{id}`, `DELETE /api/audio/{id}` conforme regra de retenção.
- Finance: `GET/POST /api/charges`, `GET /api/charges/{id}`, `POST /api/charges/{id}/payments`, `GET /api/finance/summary`.
- WhatsApp: `POST /api/charges/{id}/send-whatsapp`, `GET /api/whatsapp/messages`.
- Dashboard: `GET /api/dashboard/summary`.

Ajuste os endpoints caso exista uma convenção melhor, mas mantenha cobertura funcional equivalente e documente o contrato final.

## 13. ESTRUTURA BACKEND SUGERIDA

```text
src/
  PsicoSaaS.Domain/
    Entities/
    Enums/
    Exceptions/
  PsicoSaaS.Application/
    Abstractions/
    DTOs/
    Features/
    Validators/
    Authorization/
  PsicoSaaS.Infrastructure/
    Persistence/
    Identity/
    Security/
    FileStorage/
    Integrations/WhatsApp/
  PsicoSaaS.Api/
    Controllers/
    Middleware/
    Extensions/
    Program.cs
tests/
  PsicoSaaS.Tests/
frontend/
  psicosaas-web/
```

Mantenha a solução simples. Não crie classes ou camadas sem uso real. Use injeção de dependência e interfaces nos limites externos (proteção de dados, armazenamento de áudio, WhatsApp e futura transcrição).

## 14. TESTES OBRIGATÓRIOS

Backend:

- Criptografia de string e bytes (round-trip).
- Falha de descriptografia após adulteração.
- Tenant A não acessa paciente/consulta/prontuário/cobrança/áudio do Tenant B.
- Receptionist não acessa prontuário ou áudio.
- Financial não acessa prontuário ou áudio.
- Psicólogo só acessa paciente vinculado.
- Consulta não referencia paciente/profissional de outra organização.
- Prevenção de sobreposição de agenda.
- Pagamentos parciais e quitação de cobrança.
- WhatsApp Demo gera mensagem `Simulated` sem chamar serviço externo.

Frontend:

- Serviços de API e interceptors.
- Guards e exibição condicional por papel.
- Formulários de paciente, consulta e cobrança.
- Componentes básicos de agenda e atendimento.

Não declare que testes passaram sem executá-los. Corrija erros antes de avançar.

## 15. CONFIGURAÇÃO E EXECUÇÃO LOCAL

- MySQL 8.4 local; Docker Compose pode ser oferecido como opção, mas não deve ser obrigatório se o usuário já possuir MySQL instalado.
- Connection string por User Secrets ou variáveis de ambiente.
- Criar `.env.example` sem segredos reais.
- Criar `.gitignore` para `bin`, `obj`, `node_modules`, `dist`, dados locais, áudio, backups, chaves e arquivos de configuração com segredos.
- Criar migrations EF Core e instruções para atualizar o banco.
- Criar seed exclusivamente com dados fictícios.
- Criar usuário demo e informar credenciais claramente no README apenas para ambiente Development.
- Não colocar arquivos de áudio, key ring ou dados reais no Git.

## 16. PLANO DE IMPLEMENTAÇÃO OBRIGATÓRIO

Implemente nesta ordem, sem deixar o repositório em estado quebrado:

### Fase 0 — Inspeção e estrutura

- Inspecionar repositório e ferramentas instaladas.
- Criar solution, projetos backend, Angular app, `.gitignore`, README inicial e plano de implementação.
- Rodar builds vazios e corrigir problemas.

### Fase 1 — Fundação, autenticação, multi-tenancy e proteção local

- Configurar MySQL e EF Core compatível.
- Criar entidades Organization e OrganizationMembership.
- Configurar Identity e autenticação.
- Criar tenant context, filtros globais e proteção de escrita.
- Configurar Data Protection com DPAPI.
- Criar IClinicalDataProtector e testes básicos.
- Criar migrations.
- Validar build e testes.

### Fase 2 — Pacientes e equipe

- CRUD de pacientes.
- Gestão básica de membros/papéis.
- Vínculos de pacientes a psicólogos.
- Telas Angular e testes de autorização.

### Fase 3 — Agenda

- Consultas, status, validação de conflitos e visualização no frontend.

### Fase 4 — Registros clínicos e áudio

- Registro textual criptografado.
- Rascunho/finalização/adendo.
- MediaRecorder/upload.
- Proteção de bytes e armazenamento local privado.
- Endpoints e UI para reprodução autorizada.

### Fase 5 — Financeiro

- Cobranças, pagamentos parciais, estados derivados e dashboard financeiro.

### Fase 6 — WhatsApp

- Gateway Demo e link wa.me.
- Adaptador Meta Cloud opcional, desativado por padrão e sem segredos no código.

### Fase 7 — Finalização

- Dashboard completo por papel.
- Testes de integração e regressão.
- Acessibilidade e validação de UX básica.
- README completo, documentação de arquitetura, API, segurança local e limitações.
- Rodar todos os builds e testes.

Ao final de cada fase:

1. Liste os arquivos criados/alterados.
2. Execute os comandos de build e testes relevantes.
3. Corrija os erros antes de prosseguir.
4. Atualize `docs/IMPLEMENTATION_PLAN.md`.
5. Informe claramente o que está pronto e o que continua pendente.

Se houver limite de contexto ou tempo, conclua a fase atual em estado compilável e indique precisamente a próxima tarefa; não crie stubs que aparentem funcionalidade concluída.

## 17. CRITÉRIOS DE QUALIDADE DO CÓDIGO

- Nullable reference types habilitado.
- Async/await para I/O.
- CancellationToken nos endpoints/serviços de I/O quando apropriado.
- DTOs para entrada/saída.
- Validação no backend.
- Tratamento consistente de erros com Problem Details.
- Não retornar stack traces em respostas públicas.
- Logs estruturados sem dados clínicos, credenciais ou tokens.
- Segredos fora do repositório.
- Migrations revisáveis e nomeadas.
- Nomes e código em inglês; interface, mensagens e documentação de usuário em português brasileiro.
- Evitar abstrações prematuras e duplicação.
- Comentários explicam decisões, não traduzem o código linha a linha.

## 18. RESULTADO ESPERADO

Ao concluir, o repositório deve permitir que uma pessoa clone o projeto, configure o MySQL local, execute migrations, inicie a API e o Angular e faça uma demonstração com dados fictícios deste fluxo:

1. Entrar no sistema como psicólogo.
2. Visualizar dashboard e agenda.
3. Cadastrar um paciente.
4. Agendar uma consulta.
5. Abrir o atendimento e salvar uma evolução clínica.
6. Confirmar que o conteúdo gravado no MySQL está protegido/ilegível em texto puro.
7. Gravar ou enviar um áudio e confirmar que o arquivo em disco está criptografado.
8. Reabrir o atendimento e recuperar texto e áudio com o mesmo ambiente/chaveiro local.
9. Criar cobrança e registrar pagamento parcial e depois integral.
10. Gerar uma cobrança por WhatsApp em modo Demo e abrir o link wa.me.
11. Demonstrar que outro tenant e perfis administrativos sem permissão não conseguem acessar os dados clínicos.

O resultado final deve ser um projeto de portfólio executável e demonstrável, não apenas um conjunto de telas estáticas ou endpoints sem persistência.

---

## Instrução final para iniciar

Comece inspecionando o repositório atual. Em seguida, apresente um resumo curto das decisões e execute a **Fase 0 e a Fase 1**, com código funcional, migrations, configuração local, autenticação, isolamento multi-tenant e Data Protection. Não implemente as fases seguintes antes de concluir os builds e testes da fase atual. Depois, continue fase por fase, mantendo o projeto compilável.
