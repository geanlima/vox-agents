# Contexto do projeto

## O que é o VoxAgents

Plataforma de gerenciamento e execução de equipes de desenvolvimento de software
compostas por agentes autônomos de inteligência artificial.

Um gestor humano contrata virtualmente, configura, gerencia e acompanha agentes
especializados em diferentes tecnologias e funções profissionais. O objetivo de longo
prazo é uma software house cuja execução operacional seja realizada majoritariamente
por agentes, mantendo supervisão estratégica e aprovações críticas sob
responsabilidade humana.

## O que o VoxAgents não é

| Não é | Por quê importa |
|---|---|
| Um chatbot de programação | O agente recebe demanda, investiga código real, produz análise auditável e para para aprovação. Não conversa; trabalha. |
| Um gerador de código | A entrega é análise, estimativa fundamentada, implementação verificada e evidência de teste. |
| Um orquestrador que confia no modelo | O fluxo é controlado por código determinístico. O modelo executa tarefas cognitivas dentro de limites. |
| Uma automação sem rastro | Toda execução de ferramenta, toda transição de status e todo custo ficam auditados. |

## Caso de uso que originou o projeto

Manutenção de sistemas legados em PowerBuilder — a tecnologia onde o custo de
contexto humano é mais alto: base grande, poucos especialistas disponíveis, análise
de impacto demorada e cara.

O primeiro agente, Arthur, é desenvolvedor PowerBuilder sênior. A primeira entrega
real da plataforma é: dada uma demanda, investigar a base, identificar objetos
afetados, mapear dependências e produzir análise técnica com estimativa — sem
alterar nada e sem inventar.

## Equipe inicial de agentes

| Agente | Papel | Entra em |
|---|---|---|
| **Arthur** | Desenvolvedor PowerBuilder sênior | Sprint 01 |
| **Helena** | Analista de testes sênior | Sprint 03 |
| **Victor** | Tech lead | Sprint 04 |

Helena valida de forma **independente**. Não aprova porque Arthur disse que concluiu,
e classifica explicitamente teste não executado como não executado, bloqueado ou
inconclusivo. Não altera código de produção.

Victor distribui demandas, revisa estimativas, identifica riscos, controla ciclos de
retrabalho e pede intervenção humana quando necessário.

## Glossário

| Termo | Significado |
|---|---|
| **Agente** | Identidade profissional com cargo, senioridade, especialidades, instruções, memória, ferramentas e permissões próprias. |
| **Demanda** | Unidade de trabalho: bug, melhoria, nova funcionalidade, refatoração, investigação técnica, correção de banco ou documentação. |
| **Execução** | Uma passagem do ciclo do agente sobre uma demanda, persistida e retomável. |
| **Passo** | Uma iteração dentro de uma execução: planejar, chamar ferramenta, analisar resultado. |
| **Ferramenta** | Capacidade concreta que o agente pode invocar, com schema, permissão e auditoria. |
| **Workspace** | Diretório autorizado onde o agente pode operar. Fora dele, nada. |
| **Path jail** | Verificação de que um caminho canonicalizado está contido no workspace. |
| **Gate de orçamento** | Verificação de limite de tokens, chamadas e custo **antes** da chamada ao modelo. |
| **Checkpoint** | Estado persistido que permite retomar uma execução após falha ou reinício. |
| **Retrabalho** | Ciclo de reprovação pelo tester e correção pelo desenvolvedor. Máximo de 3 automáticos. |

## Ambiente de desenvolvimento

| Item | Valor verificado em 2026-11-30 |
|---|---|
| SO | Windows 11 Pro, build 10.0.26200.9911 |
| CPU / RAM | Intel i5-1235U, 10 núcleos / 12 threads, 15,7 GB |
| Disco | `C:` 35,3 GB livres · `D:` 497 GB livres |
| .NET SDK | 10.0.404 (travado em `global.json`) |
| Git | 2.55.0 |
| SVN | 1.9.5 (TortoiseSVN) — defasado, ver impedimento I-06 |
| Node | 22.21.1 — abaixo do mínimo do Angular 22, ver I-03 |
| Docker | 29.5.2, Compose v5.1.4 |
| PostgreSQL | 18.7 em container |
| PowerBuilder | 22.0, com ORCAScript, PBAutoBuild, compilador e SDK ORCA/PBNI |
| Oracle Client | 12.1.0 |
| Visual Studio / MSVC | **ausente** — base do ADR-003 e do ADR-006 |

## Restrições que moldaram as decisões

1. **Sem MSVC.** Não há como compilar pgvector nativamente nem um wrapper C para a
   ORCA API. Daí o PostgreSQL em container (ADR-003) e a automação PowerBuilder por
   CLI (ADR-006).
2. **35 GB em `C:`.** Workspaces vão para `D:` (ADR-009).
3. **15,7 GB de RAM.** Execução paralela de agentes é limitada; o padrão inicial é 2
   execuções concorrentes.
4. **Uma máquina, um gestor.** Monólito modular, sem microsserviços (ADR-002).
5. **PowerBuilder 22 é 32-bit e dependente de IDE.** Compilação não é containerizável
   e fica na Sprint 02, com *spike* dedicado.

## Metodologia

Trabalho por sprints, dividido em fases pequenas. Antes de cada fase: analisar o
estado atual, identificar dependências, apresentar plano, riscos e decisões, e
**aguardar aprovação**. Depois de cada fase: compilar, testar, corrigir, documentar,
apresentar resultados e pendências, e aguardar aprovação antes de avançar.

Nenhum `commit` ou `push` sem autorização explícita.

## Como retomar o projeto

1. Leia [PROJECT_STATUS.md](PROJECT_STATUS.md) — sprint, fase, o que está pronto, o
   que falta, impedimentos e próxima atividade.
2. Leia [DECISIONS.md](DECISIONS.md) — por que as coisas são como são.
3. Leia [AGENTS.md](../AGENTS.md) — regras de trabalho neste repositório.
4. Siga o plano da fase corrente em [sprints/SPRINT_01.md](sprints/SPRINT_01.md).
