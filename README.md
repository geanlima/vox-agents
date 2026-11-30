# VoxAgents

Plataforma de gerenciamento e execucao de equipes de desenvolvimento de software
compostas por agentes autonomos de inteligencia artificial.

Um gestor humano contrata virtualmente, configura, gerencia e acompanha agentes
especializados. A supervisao estrategica e as aprovacoes criticas permanecem humanas.

> **Estado atual: Sprint 01, Fase B (fundacao).**
> Consulte [docs/PROJECT_STATUS.md](docs/PROJECT_STATUS.md) antes de continuar o
> desenvolvimento. Esse arquivo e a fonte de verdade sobre o que esta pronto.

---

## Stack

| Camada | Tecnologia | Versao |
|---|---|---|
| Backend | .NET / C# | 10 LTS (SDK 10.0.404) |
| API | ASP.NET Core Web API | 10.0.15 |
| Banco | PostgreSQL + pgvector | 18 (container) |
| ORM | Entity Framework Core | 10.0.15 |
| Memoria vetorial | pgvector | Sprint 03+ |
| IA | **Anthropic Claude** (primario), via abstracao propria | Fase D |
| Orquestracao | propria (ADR-005). Agent Framework avaliado e nao adotado (ADR-019) | Fase F |
| Tempo real | SignalR | Sprint 05 |
| Fila de execucao | .NET Worker Service | Fase F |
| Frontend | Angular | 22.3.0 (Sprint 05) |
| Testes backend | xUnit v3 sobre Microsoft Testing Platform | 4.0.3 |
| Testes frontend | Playwright | Sprint 05 |

Todas as versoes sao fixadas centralmente em `Directory.Packages.props`.
Nenhum pacote entra sem verificacao previa de versao e de suporte a `net10.0`.

## Pre-requisitos

- Windows 10/11 x64
- .NET SDK 10
- Docker Desktop (para o PostgreSQL)
- `dotnet-ef` 10.0.15: `dotnet tool install --global dotnet-ef --version 10.0.15`

Para as sprints seguintes: Git, SVN 1.14+, PowerBuilder 22, Node 24 LTS.

## Primeiros passos

1. Copie `.env.example` para `.env` e defina `POSTGRES_PASSWORD`.

2. Suba o banco:

   ```powershell
   docker compose up -d
   ```

3. Configure a connection string (nunca em arquivo versionado):

   ```powershell
   dotnet user-secrets set "ConnectionStrings:VoxAgentsDb" "Host=localhost;Port=5433;Database=voxagents;Username=voxagents;Password=<senha do .env>" --project src/VoxAgents.Api
   ```

4. Aplique as migrations:

   ```powershell
   $env:VOXAGENTS_DESIGN_CONNECTION = "Host=localhost;Port=5433;Database=voxagents;Username=voxagents;Password=<senha do .env>"; dotnet ef database update --project src/VoxAgents.Infrastructure --startup-project src/VoxAgents.Api
   ```

5. Execute a API:

   ```powershell
   dotnet run --project src/VoxAgents.Api
   ```

6. Verifique:

   ```powershell
   curl http://localhost:5194/health/ready
   ```

## Estrutura

```
src/
  VoxAgents.Domain              Entidades, regras e maquina de estados. Sem dependencias.
  VoxAgents.Application         Casos de uso e portas (interfaces). Sem ORM, sem IA.
  VoxAgents.Infrastructure      EF Core, PostgreSQL, provedores de IA, execucao de processos.
  VoxAgents.AgentEngine         Ciclo de execucao dos agentes. Independente da interface.
  VoxAgents.Tools.FileSystem    Ferramentas de arquivo, com path jail.
  VoxAgents.Tools.PowerBuilder  Analise estatica de fontes PowerBuilder exportados.
  VoxAgents.Api                 Host HTTP e SignalR.
  VoxAgents.Worker              Host de execucao das demandas.
tests/
  VoxAgents.UnitTests           Dominio, motor e testes de arquitetura.
  VoxAgents.IntegrationTests    API e banco reais.
agents/                         Personas, instrucoes e politicas de ferramentas.
docs/                           Documentacao viva do projeto.
db/init/                        Scripts de inicializacao do container PostgreSQL.
```

Workspaces de codigo analisado ficam em `D:\VoxAgents\workspaces\`, **fora** deste
repositorio: fonte de cliente nunca e versionada aqui.

## Documentacao

| Arquivo | Conteudo |
|---|---|
| [docs/PROJECT_STATUS.md](docs/PROJECT_STATUS.md) | Estado atual. Leia primeiro. |
| [docs/PROJECT_CONTEXT.md](docs/PROJECT_CONTEXT.md) | Visao do produto e glossario. |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | Camadas, fluxos e invariantes. |
| [docs/DECISIONS.md](docs/DECISIONS.md) | Decisoes arquiteturais (ADRs). |
| [docs/DATABASE.md](docs/DATABASE.md) | Esquema e convencoes de banco. |
| [docs/SECURITY.md](docs/SECURITY.md) | Regras obrigatorias de seguranca. |
| [docs/AGENT_ENGINE.md](docs/AGENT_ENGINE.md) | Ciclo de execucao e limites. |
| [docs/AGENT_PROTOCOL.md](docs/AGENT_PROTOCOL.md) | Contratos de entrada e saida dos agentes. |
| [docs/POWERBUILDER_INTEGRATION.md](docs/POWERBUILDER_INTEGRATION.md) | Integracao com PowerBuilder 22. |
| [docs/ROADMAP.md](docs/ROADMAP.md) | Sprints e escopo. |
| [AGENTS.md](AGENTS.md) | Instrucoes para assistentes de IA que trabalham neste repositorio. |
| [CLAUDE.md](CLAUDE.md) | Instrucoes permanentes para sessoes do Claude Code. |
| [docs/TESTING_STRATEGY.md](docs/TESTING_STRATEGY.md) | Estrategia de testes e o que esta coberto. |
| [docs/COST_MANAGEMENT.md](docs/COST_MANAGEMENT.md) | Precos, orcamento e controle de custo. |
| [docs/agents/ARTHUR.md](docs/agents/ARTHUR.md) | O primeiro agente operacional. |

## Licenca

Projeto privado. Todos os direitos reservados.
