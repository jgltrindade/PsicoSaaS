# PsicoSaaS

Aplicação web de gestão para psicólogos independentes e clínicas: pacientes, agenda, registros
clínicos criptografados, áudio protegido, cobranças e mensagens de cobrança por WhatsApp.

> ⚠️ **Projeto de portfólio, executado localmente.** Não utilize dados reais de pacientes.
> O protótipo não é uma solução certificada em LGPD/CFP nem está pronto para produção.

**Status:** Fase 0 concluída (estrutura). Acompanhe em [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md).

## Stack

| Camada | Tecnologia |
|---|---|
| Backend | .NET 10 LTS, ASP.NET Core Web API (controllers) |
| Persistência | EF Core 10 + `MySql.EntityFrameworkCore` (Oracle) + MySQL 8.4 LTS |
| Frontend | Angular 22, Angular Material, Reactive Forms, Signals |
| Criptografia | ASP.NET Core Data Protection com chaves protegidas por Windows DPAPI |
| Testes | xUnit v3 (backend), Vitest (frontend) |

Decisões e verificações de compatibilidade: [docs/architecture-decisions.md](docs/architecture-decisions.md).

## Estrutura

```text
PsicoSaaS.sln
src/
  PsicoSaaS.Domain/          entidades, enums e regras de domínio
  PsicoSaaS.Application/     casos de uso, DTOs, validação, autorização
  PsicoSaaS.Infrastructure/  EF Core/MySQL, Identity, Data Protection, arquivos, integrações
  PsicoSaaS.Api/             controllers, middleware, configuração, OpenAPI
tests/PsicoSaaS.Tests/       testes unitários e de integração
frontend/psicosaas-web/      aplicação Angular
docs/                        especificação, plano e decisões
```

## Pré-requisitos (Windows 10/11)

| Ferramenta | Versão | Instalação sugerida |
|---|---|---|
| .NET SDK | 10.0.404 ou superior na linha 10.0 | `winget install Microsoft.DotNet.SDK.10` |
| Node.js | 22.22.3+, 24.15+ ou 26+ (testado com 26.13.1 LTS) | https://nodejs.org |
| MySQL Server | 8.4 LTS (necessário a partir da Fase 1) | `winget install Oracle.MySQL` |
| Git | qualquer versão recente | https://git-scm.com |

Docker é opcional e não é necessário.

Certificado HTTPS de desenvolvimento (uma vez por máquina; o Windows pede confirmação):

```bash
dotnet dev-certs https --trust
```

## Executando

### Backend

```bash
dotnet tool restore
```

```bash
dotnet build PsicoSaaS.sln
```

```bash
dotnet run --project src/PsicoSaaS.Api --launch-profile https
```

- API: `https://localhost:7109`
- Health check: `https://localhost:7109/api/health`
- Swagger UI (Development): `https://localhost:7109/swagger`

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

### Testes

```bash
dotnet test
```

```bash
npm --prefix frontend/psicosaas-web run test:ci
```

## Configuração e segredos

- Nenhum segredo é versionado. Em desenvolvimento, use User Secrets no projeto da API
  (a configuração do banco será documentada na Fase 1):

  ```bash
  dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost;Port=3306;Database=psicosaas;User=psicosaas_app;Password=<sua-senha-local>;" --project src/PsicoSaaS.Api
  ```

- Variáveis de ambiente de exemplo: [.env.example](.env.example).
- Áudio criptografado (`App_Data/`), key ring do Data Protection e backups ficam fora do Git.

## Limitações conhecidas

- As chaves do Data Protection são protegidas por DPAPI e ficam vinculadas ao usuário Windows que
  executa a API (`%LOCALAPPDATA%\ASP.NET\DataProtection-Keys`). Trocar de usuário ou de computador,
  ou apagar essa pasta, pode impedir a leitura dos dados criptografados.
- Nome, telefone e e-mail de pacientes ficam em texto simples para permitir busca e WhatsApp;
  são protegidos por autorização, não por criptografia.
