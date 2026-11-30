# Arquitetura

Monólito modular com Clean Architecture (ADR-002). Dependências em sentido único, do
exterior para o núcleo. As fronteiras são verificadas por testes a cada build.

---

## Camadas

```
┌──────────────────────────────────────────────────────────────┐
│  HOSTS                                                       │
│  VoxAgents.Api        ASP.NET Core + SignalR (Sprint 05)     │
│  VoxAgents.Worker     Host de execução das demandas          │
└──────────────────────────────────────────────────────────────┘
            │                               │
            ▼                               ▼
┌──────────────────────────────────────────────────────────────┐
│  VoxAgents.Application                                       │
│  Casos de uso, DTOs, validações e PORTAS (interfaces)        │
│  IAuditTrail · IVoxAgentsDbConnectivity                      │
│  Fase D: IAiProvider · ICostLedger                           │
│  Fase E: IAgentTool · IToolRegistry                          │
│  Sem ORM. Sem SDK de IA. Sem ASP.NET Core.                   │
└──────────────────────────────────────────────────────────────┘
            │                               │
            ▼                               ▼
┌─────────────────────────┐  ┌───────────────────────────────┐
│ VoxAgents.Domain        │  │ VoxAgents.AgentEngine         │
│ Entidades e agregados   │  │ Ciclo de execução, limites,   │
│ Máquina de estados      │◄─┤ checkpoints, replanejamento   │
│ Regras e invariantes    │  │ Independente da interface     │
│ ZERO dependências       │  │ gráfica                       │
└─────────────────────────┘  └───────────────────────────────┘
            ▲                               ▲
            │                               │
┌──────────────────────────────────────────────────────────────┐
│  VoxAgents.Infrastructure                                    │
│  EF Core + Npgsql · Auditoria · Diagnóstico                  │
│  Fase D: adaptadores de IA                                   │
│  Sprint 02: executor seguro de processos                     │
└──────────────────────────────────────────────────────────────┘
            ▲
┌──────────────────────────────────────────────────────────────┐
│  FERRAMENTAS (implementam IAgentTool)                        │
│  Tools.FileSystem · Tools.PowerBuilder                       │
│  Sprint 02: Tools.Git · Tools.Svn · Tools.Database           │
└──────────────────────────────────────────────────────────────┘
```

### Regra de dependência

| Projeto | Pode depender de |
|---|---|
| `Domain` | nada |
| `Application` | `Domain` |
| `AgentEngine` | `Domain`, `Application` |
| `Infrastructure` | `Domain`, `Application` |
| `Tools.*` | `Domain`, `Application` |
| `Api`, `Worker` | todos |

Verificado por `tests/VoxAgents.UnitTests/Architecture/LayerDependencyTests.cs`. Se
EF Core, Npgsql, um SDK de IA, ASP.NET Core ou Serilog aparecer em `Domain` ou
`Application`, o build de teste falha.

---

## Três invariantes

### 1. O motor nunca confia no modelo para controlar o fluxo

A máquina de estados da demanda e o laço de execução são código C# determinístico. O
modelo recebe um objetivo, devolve uma decisão estruturada validada contra schema
(ADR-011) e a orquestração decide a transição.

Um modelo que responda `"status": "Completed"` não conclui nada. Só uma transição
válida, autorizada e com evidência conclui.

### 2. Toda execução é retomável

O estado vive no PostgreSQL (`AgentExecution` + `AgentExecutionStep`), não na memória
nem no histórico de conversa. Reiniciar a aplicação no meio de uma análise permite
retomada a partir do último checkpoint.

O `Worker` adquire trabalho com `SELECT ... FOR UPDATE SKIP LOCKED` (ADR-010), o que
dá concorrência segura sem broker de mensagens.

### 3. Nenhuma ferramenta executa sem autorização verificada em tempo de execução

Cada chamada atravessa, nesta ordem:

```
ToolRegistry  →  validação de parâmetros  →  verificação de AgentPermission
              →  path jail (caminho canonicalizado, contido no workspace)
              →  execução  →  AgentToolExecution auditado
```

O agente não consegue ampliar as próprias permissões porque o conjunto de permissões
não é exposto como ferramenta. Na Sprint 01, nenhuma ferramenta de escrita está
registrada (ADR-014): a garantia é por ausência de capacidade.

---

## Fluxo de uma demanda

```
Gestor cadastra demanda
        │
        ▼
Worker adquire (FOR UPDATE SKIP LOCKED)
        │
        ▼
AgentEngine: contexto → plano → ferramentas → análise
        │
        ▼
Análise e estimativa persistidas  ─────►  AwaitingApproval
        │                                       │
        │                              (aprovação humana)
        ▼                                       ▼
   AuditLog + DemandStatusHistory         InDevelopment (Sprint 02)
```

A demanda não avança de `AwaitingApproval` sem ação humana. Limite de três ciclos
automáticos de retrabalho antes de exigir intervenção.

---

## Persistência

PostgreSQL 18 com nomenclatura `snake_case` (`EFCore.NamingConventions`): o banco
será consultado por pessoas em `psql`, não apenas pelo ORM.

- Um único `DbContext` (`VoxAgentsDbContext`). Monólito modular não precisa de um
  contexto por módulo, e vários contextos sobre um banco complicam transação.
- Enums persistidos como texto: legíveis em consulta direta e estáveis diante de
  reordenação dos membros.
- Histórico de migrations em `__ef_migrations_history`.
- Migrations nunca aplicadas automaticamente pela aplicação. `EnsureCreated` não é
  usado em nenhum ambiente.
- Auditoria é append-only, garantida em `SaveChanges` (ADR-017).

Detalhes em [DATABASE.md](DATABASE.md).

---

## Observabilidade

Serilog com log estruturado em console. No Worker, mensagens geradas por
`[LoggerMessage]`: o processo roda por horas e registra cada passo de cada agente,
então o custo de log importa.

Health checks separam liveness de readiness: um processo vivo sem banco não deve
receber tráfego, e também não deve ser reiniciado em laço por isso.

| Endpoint | Verifica |
|---|---|
| `/health/live` | nada além do processo responder |
| `/health/ready` | checks com tag `ready`, hoje o `postgresql` |
| `/health` | todos os checks, com duração individual |
| `/api/diagnostics/database` | versão do servidor, pgvector, estado das migrations |

As respostas de health não expõem mensagem de exceção: ela pode conter host, usuário
ou detalhe de conexão. O diagnóstico completo fica no log.

---

## Configuração e segredos

| Ambiente | Mecanismo |
|---|---|
| Desenvolvimento | `dotnet user-secrets` (fora da árvore do repositório) |
| Produção | variáveis de ambiente (`ConnectionStrings__VoxAgentsDb`) |
| Container local | `.env`, ignorado pelo Git |
| Ferramentas EF | `VOXAGENTS_DESIGN_CONNECTION` |

`appsettings.json` versionado nunca contém credencial. A ausência de configuração
falha com mensagem que indica o comando exato a executar, sem imprimir valor.

Ver [SECURITY.md](SECURITY.md).

---

## O que foi deliberadamente evitado

| Evitado | Motivo |
|---|---|
| Microsserviços | Um gestor, uma máquina. Fronteiras por projeto bastam. |
| Broker de mensagens | `FOR UPDATE SKIP LOCKED` resolve com uma peça a menos. |
| Repository genérico sobre o EF Core | O `DbContext` já é unidade de trabalho. Abstração a mais sem ganho. |
| MediatR e CQRS completo | Sem volume que justifique a indireção. |
| As 31 entidades da especificação de uma vez | 14 na Sprint 01. O resto quando houver uso. |
| Frontend antes do motor | Validar a execução dos agentes primeiro. |
