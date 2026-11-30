# Estado do projeto

> **Este arquivo é a fonte de verdade sobre o que está pronto.** Leia-o antes de
> continuar o desenvolvimento, inclusive em uma sessão nova de qualquer assistente.

**Última atualização:** 2026-11-30

---

## Onde estamos

| Campo | Valor |
|---|---|
| Sprint atual | **01 — Fundação e análise técnica** |
| Fase atual | **F — Agente Arthur e ciclo de execução: concluída** |
| Próxima fase | **G — Consolidação e demonstração** (aguardando aprovação) |
| Build | Limpo: 0 erros, 0 avisos, com `TreatWarningsAsErrors` |
| Testes | **310**: 309 passando (222 unitários, 87 de integração), 1 ignorado, 0 falhas |
| Banco | PostgreSQL 18.7 em container, pgvector 0.8.7, **16 tabelas**, 2 migrations |
| Provedor de IA | **Anthropic Claude** — SDK oficial 13.14.0, adaptador implementado. **Chave não configurada** (I-09) |
| Versionamento | **Nenhum repositório Git inicializado.** Nada foi commitado. |

---

## Critérios de aceite da Fase C

| # | Critério | Estado | Evidência |
|---|---|---|---|
| 1 | Entidades mapeadas, migration aplicada, `DATABASE.md` atualizado | **Atendido** | 16 tabelas; `20261130134710_DomainEntities` |
| 2 | Máquina de estados como lista explícita de transições válidas; inválida devolve 409 dizendo qual foi tentada | **Atendido** | `DemandStatusMachine`; teste de integração confirma 409 com origem e destino na mensagem |
| 3 | Teste cobrindo **toda** transição inválida a partir de cada um dos 22 status | **Atendido** | `DemandStatusMachineTests` — tabela esperada escrita de forma independente da implementação, 22 linhas × 22 destinos |
| 4 | `Completed` inalcançável sem análise persistida e aprovação registrada | **Atendido** | 12 casos de teste cobrindo cada situação anterior à homologação |
| 5 | Endpoints de Agent, Project e Demand com FluentValidation; 400 com detalhe por campo | **Atendido** | `ValidationFilter<T>` devolve `ValidationProblemDetails` |
| 6 | `ProjectWorkspace` exige caminho absoluto existente; relativo ou inexistente é rejeitado | **Atendido** | 4 casos: relativo, travessia, UNC, inexistente — todos recusados |
| 7 | Toda mudança de status gera `DemandStatusHistory` **e** `AuditLog` na mesma transação | **Atendido** | Verificado no banco: 83 registros de histórico, 30 `DemandStatusChanged` auditados, 10 recusas com `outcome = Denied` |
| 8 | Build sem avisos; todos os testes passando | **Atendido** | 0 avisos, 159 testes verdes |

---

## Implementado na Fase C

### Domínio — 14 entidades, 16 tabelas

**Demandas.** `Demand` com os 22 status da especificação, 9 tipos, 4 prioridades e 6 complexidades. `DemandStatusMachine` declara a tabela de transições; nada é inferido da ordem do enum. `DemandStatusHistory` (append-only), `DemandAnalysis` (oito listas em `jsonb`), `DemandEstimate` (intervalos, ADR-021).

**Agentes.** `Agent` + `AgentConfiguration` + `AgentModelConfiguration` + `AgentSkill` + `AgentPermission`. Agentes são configuração, não código (ADR-020): não existe classe por agente. 15 status operacionais. `AgentPermissions.IsWriteOperation` torna "nenhuma ferramenta de escrita registrada" verificável por código.

**Projetos.** `Project` com `AllowExternalAiProviders` falso por padrão — enviar código a provedor externo exige autorização por projeto, registrada com autor e data. `ProjectWorkspace` valida formato do caminho e deriva `AllowsWrite` da finalidade.

**Execuções.** `AgentExecution` (checkpoint em `jsonb`, heartbeat, contadores de token e custo, `DeclaredProgress` nulável), `AgentExecutionStep`, `AgentToolExecution` (com `Denied` distinto de `Failed`), `TokenUsage` (uma linha por chamada, com `PricingVersion`).

### Aplicação

Portas (`IAgentRepository`, `IProjectRepository`, `IDemandRepository`, `IUnitOfWork`, `IDirectoryProbe`), três serviços de caso de uso, contratos como `record` e validadores FluentValidation registrados por varredura.

### API

20 endpoints em `/api/agents`, `/api/projects` e `/api/demands`. Tradução de exceções em HTTP com distinção deliberada: **404** não existe, **409** estado incompatível, **403** ator sem autoridade, **400** entrada inválida. Enums como texto (ADR-024).

### Testes

**129 unitários**, dos quais os mais relevantes:

- `DemandStatusMachineTests` — a tabela esperada está escrita no teste, status por status, de forma independente da máquina. Um teste que pergunta à máquina o que ela permite e confirma que ela permite aquilo não testaria nada.
- Autoridade de transição: agente tentando aprovar, concluir ou cancelar é recusado, e nada muda.
- Limite de retrabalho: três ciclos automáticos, o quarto desvia para `Blocked` com motivo registrado; humano não está sujeito ao limite.
- Arquitetura: 5 testes de fronteira de camada.

**30 de integração** contra a API e o PostgreSQL reais, cobrindo os 8 critérios de aceite.

---

## Fase D — Motor de inteligência artificial (concluída)

### Critérios de aceite

| # | Critério | Estado |
|---|---|---|
| 1 | `IAiProvider` sem tipo de `Anthropic`, `OpenAI` ou `Microsoft.Extensions.AI` na assinatura | ✅ teste de arquitetura verifica 5 prefixos de SDK |
| 2 | Chave de user-secrets; erro claro se ausente, sem registrar o valor | ✅ a mensagem traz o comando a executar |
| 3 | Não conformidade re-solicitada no máximo 2 vezes; na terceira, falha explícita | ✅ `MaxAttempts = 3` (ADR-030) |
| 4 | `TokenUsage` com entrada, saída, cache e custo por chamada | ✅ com `pricing_version` |
| 5 | Gate de orçamento bloqueia **antes** de enviar | ✅ teste prova que o provedor não é chamado |
| 6 | Teste do motor com `IAiProvider` falso, sem rede e sem custo | ✅ 19 testes com provedor roteirizado |
| 7 | Dois agentes com provedores ou modelos diferentes na mesma execução | ✅ registro resolve por `AiProviderKind` |

### Entregue

**Application** — `IAiProvider`, `IAiProviderRegistry`, `IAiBudgetGate`, `IModelPricing`, `IAiUsageReader`/`Writer`, e o `AiCompletionService` que orquestra: gate antes de cada tentativa, conformidade verificada na volta, problemas realimentados na re-solicitação, consumo registrado em todas as tentativas.

**Infrastructure** — `AnthropicAiProvider` contra o SDK nativo (efeito de raciocínio, saída estruturada, tokens de cache, detecção de recusa), `AiProviderRegistry`, `ModelPricingTable` versionada, `AiBudgetGate` com projeção de pior caso, `AiUsageRepository` com agregação no servidor.

**API** — `GET /api/diagnostics/ai`: provedores registrados, quais estão configurados e a versão da tabela de preços, sem revelar qualquer parte de credencial.

### Um bug encontrado pelo próprio teste

`ModelPricingTable.TryGetPrice` devolvia `out price` **nulo** no caminho de falha, porque `TryGetValue` deixa o default do dicionário — e para um `record class` o default é `null`, não um preço zero. A porta declara o parâmetro como não-anulável, então qualquer chamador que ignorasse o booleano teria `NullReferenceException` em vez de custo zero. Corrigido com atribuição explícita de `FreePrice`.

### Decisões

**ADR-027** adaptador nativo por provedor, refinando a ADR-018 · **ADR-028** conformidade verificada na volta, sem garimpar JSON de prosa · **ADR-029** recusa não é repetida, truncamento é · **ADR-030** três tentativas com consumo registrado em todas · **ADR-031** fallback de recusa do servidor não usado, com o motivo verificado no pacote.

### Não implementado, com motivo declarado

- **Fallback de recusa do servidor** (ADR-031): existe só no endpoint beta do SDK 13.14.0 — `MessageCreateParams` do endpoint estável não tem `Fallbacks` nem `Betas`. Verificado na documentação do pacote, não presumido.
- **Adaptadores de OpenAI, Azure OpenAI, Gemini e Ollama**: a porta e o registro já os suportam; o adaptador entra quando houver agente que os use.
- **Limites por equipe, organização, dia e mês**, e alertas de consumo: Sprint 04 e 06. Listados em [COST_MANAGEMENT.md](COST_MANAGEMENT.md).

### Documentação criada

[TESTING_STRATEGY.md](TESTING_STRATEGY.md) e [COST_MANAGEMENT.md](COST_MANAGEMENT.md), ambos obrigatórios pela especificação e sem conteúdo real antes desta fase.

### Pendência que atravessa a fase

A chave da Anthropic **não está configurada** (I-09, verificado: nem user-secrets nem variável de ambiente). O adaptador está pronto e testado contra provedor falso, mas o motor de IA **nunca foi exercitado de ponta a ponta contra o provedor real**. O smoke test existe e é reportado como ignorado.

---

## Fase E — Ferramentas de leitura e path jail (concluída)

| # | Critério | Estado |
|---|---|---|
| 1 | `IAgentTool` com nome, descrição, schema de entrada **e de saída**, permissão, timeout, política de aprovação e de auditoria, indicação de leitura/escrita | **Atendido** — todos os campos têm consequência de execução, nenhum é decorativo |
| 2 | As quatro ferramentas funcionando sobre um workspace real | **Atendido com ressalva** — ver abaixo |
| 3 | Path jail comprovado pelos casos de escape | **Atendido** — 23 testes, incluindo 3 com junction real |
| 4 | `.pbl`/`.pbd` recusados com mensagem | **Atendido** — por extensão **e** por assinatura `HDR*` |
| 5 | Agente sem permissão recebe recusa auditada como `Denied` | **Atendido** — nas duas trilhas, com categoria `Security` |
| 6 | Toda execução grava `AgentToolExecution` com parâmetros, duração e resultado | **Atendido** — inclusive recusas e ferramenta inexistente |
| 7 | Nenhuma ferramenta de escrita registrada | **Atendido** — teste falha se alguma aparecer |

### Seis ferramentas, todas de leitura

| Ferramenta | Permissão | Auditoria do resultado |
|---|---|---|
| `list_directory` | `FileSystemList` | sim |
| `find_files` | `FileSystemSearch` | sim |
| `read_file` | `FileSystemRead` | **não** — é código do cliente |
| `search_content` | `FileSystemSearch` | **não** — é código do cliente |
| `list_powerbuilder_objects` | `PowerBuilderAnalyze` | sim |
| `analyze_powerbuilder_object` | `PowerBuilderAnalyze` | sim |

### O path jail

Seis verificações, nenhuma omissível: byte nulo, UNC, caractere inválido, canonicalização, contenção textual na raiz e **ponto de nova análise em qualquer segmento entre a raiz e o alvo**.

A sexta é a que quase sempre falta, e é a razão da ADR-032: com uma junction em `<raiz>\atalho`, o caminho `<raiz>\atalho\segredo.txt` passa na contenção textual — textualmente está dentro — e lê de fora. Três testes criam junctions reais com `mklink /J` e exigem recusa.

### Análise estática de PowerBuilder

Sobre o formato real de export, verificado: `$PBExportHeader$`, `global type … from …`, `type … from … within …`, blocos de função e de evento, `on <objeto>.<evento>`, e para DataWindow o bloco `table(…)` com `retrieve="SELECT …"`.

Extrai objeto, ancestral, funções com escopo e tipo de retorno, eventos, controles, referências a outros objetos e, em DataWindow, tabelas, colunas e o SELECT.

**As limitações fazem parte do resultado** (ADR-036): análise textual não resolve sobrecarga, polimorfismo em tempo de execução nem chamada dinâmica, e as referências são candidatas por convenção de nome. A ferramenta instrui o agente a repassá-las nas premissas de qualquer estimativa.

### Ressalva do critério 2

As ferramentas foram validadas contra um workspace real, com fontes escritos à mão no formato verificado de export do PB 22 — incluindo um PBL com a assinatura `HDR*` real e um fonte em UTF-16LE com BOM e acentuação.

Isso prova as **ferramentas**: o parser reconhece o formato, o jail contém, o binário é recusado, o encoding é preservado.

**Não prova** a análise de legado real. Variedade, tamanho e as construções esquisitas de uma base de vinte anos só o projeto real tem, e essa validação continua dependendo do impedimento **I-05a**.

### Decisões

**ADR-032** reparse point em toda a cadeia · **ADR-033** regex sem retrocesso para padrão do modelo · **ADR-034** política de auditoria por ferramenta · **ADR-035** binário por extensão e assinatura, com inventário que relata binários · **ADR-036** limitações como parte do resultado.

### Dois erros que os testes pegaram

1. **`NotSupportedException` não era capturada.** Um padrão com retrovisor derrubava a ferramenta em vez de devolver "seu padrão usa recurso não suportado". A mensagem útil se perdia.
2. **A limpeza do teste apagava através de junction.** `Directory.Delete(recursive: true)` numa árvore com junction falhava por permissão — e, pior, era uma operação que podia alcançar arquivos fora do diretório temporário. A junction passou a ser removida como link, antes da árvore.

---

## Fase F — Agente Arthur e ciclo de execução (concluída)

| # | Critério | Estado |
|---|---|---|
| 1 | Arthur cadastrado com persona, instruções e permissões a partir de `agents/arthur/` | **Atendido** — carregado de `definition.json`, sem classe específica (ADR-020) |
| 2 | Ciclo completo: objetivo → contexto → plano → ferramentas → análise → registro → entrega | **Atendido** |
| 3 | A análise cita arquivos e objetos que existem de fato, com cada leitura rastreável | **Atendido como mecanismo; não demonstrado contra legado real** — ver ressalva |
| 4 | Estimativa persistida em intervalos | **Atendido** |
| 5 | Demanda termina em `AwaitingApproval`, nunca em `Completed` | **Atendido** |
| 6 | `GET /api/demands/{id}/analysis` com passos e custo | **Atendido** |
| 7 | **Retomada comprovada**: matar no meio e continuar do checkpoint sem repetir chamadas | **Atendido** |
| 8 | Cancelamento interrompe a execução | **Atendido** — na iteração seguinte ao pedido |
| 9 | Timeout e limite de iterações comprovados | **Atendido** |
| 10 | **Zero bytes escritos no projeto analisado** | **Atendido** — hash recursivo antes e depois |

### O que foi construído

**Motor** (`VoxAgents.AgentEngine`): laço determinístico com sete etapas por iteração, nenhuma opcional. Checkpoint serializado no banco após cada iteração completa, com o histórico da conversa — é o que torna a retomada possível sem repetir chamadas já pagas.

**Prompt**: persona primeiro, regras da plataforma depois, e todo conteúdo de terceiro envelopado com identificador aleatório por execução (ADR-039).

**Validação da análise**: cada arquivo citado é resolvido pelo path jail e verificado no disco (ADR-040).

**Arthur**: `agents/arthur/definition.json` + `instructions.md` + `persona.md`. Quatro permissões, **todas de leitura**.

**Fila do Worker**: `FOR UPDATE SKIP LOCKED` com ordenação semântica de prioridade e aquisição em transação curta (ADR-042). Concorrência 2.

**API**: `POST /api/demands/{id}/execution`, `GET /api/demands/{id}/analysis`, `GET /api/demands/{id}/usage`, `POST /api/agents/from-definition`.

### Quatro bugs que os testes pegaram

1. **A retomada era impossível.** `Start()` recusava `Running`, que é exatamente o estado em que uma queda deixa a execução (ADR-037).
2. **O cancelamento nunca era visto.** A verificação relia a entidade pelo repositório e recebia a instância do próprio rastreador, cega a um cancelamento gravado por outra unidade de trabalho — ou seja, pela API (ADR-038).
3. **A fila ordenaria errado.** `priority` é texto; `ORDER BY priority DESC` colocaria `Medium` antes de `Critical` (ADR-042).
4. **Um teste não era repetível.** O nome de Arthur vem do arquivo e é fixo, e `ux_agent_name` é único — corretamente. O teste passou a limpar antes, em vez de relaxar a asserção.

### Decisões

**ADR-037** retomada de `Running` · **ADR-038** cancelamento fora do rastreador · **ADR-039** envelope com identificador por execução · **ADR-040** análise verificada contra o disco · **ADR-041** três mecanismos contra laço · **ADR-042** prioridade semântica na fila.

### Ressalva do critério 3, e o que ela significa

O **mecanismo** está verificado: uma análise citando arquivo inexistente é recusada e a demanda vai para `Blocked`; citando arquivo fora do workspace, idem; concluindo sem nenhuma ferramenta, idem. Há teste para os três.

O que **não** foi demonstrado é o ciclo contra um provedor de IA real e contra uma base PowerBuilder real. Todos os 15 testes do motor usam provedor roteirizado e um workspace com fontes escritos à mão. Isso é deliberado para os testes — determinismo e custo zero — mas significa que **a Sprint 01 ainda não foi demonstrada de ponta a ponta**:

- **I-09** (chave da Anthropic não configurada): nenhuma chamada real ao modelo aconteceu em nenhum momento do projeto.
- **I-05a** (sem fontes PowerBuilder exportados): a análise nunca enfrentou a variedade de uma base de vinte anos.

Os dois são do gestor, e os dois são pré-requisito da Fase G.

---

## Pendente

### Fase G (próxima)

Os 13 critérios de aceite da Sprint 01 demonstrados **em sequência, contra o provedor real e uma base PowerBuilder real**, com evidência registrada. Documentação completa, suíte verde, pendências e dívidas listadas.

**A Fase G é a única que não pode ser feita sem os dois impedimentos resolvidos.** Até aqui foi possível construir e testar com dublês; demonstrar, não.

### Documentação ainda não criada

`docs/agents/ARTHUR.md` (Fase F), `HELENA.md` (Sprint 03), `VICTOR.md` (Sprint 04), `docs/sprints/SPRINT_02.md` a `SPRINT_06.md` (no início de cada sprint). Escrever documentação antes da implementação correspondente a faz envelhecer antes de ser lida.

Criados na Fase D: `docs/TESTING_STRATEGY.md` e `docs/COST_MANAGEMENT.md`.

---

## Impedimentos

| # | Impedimento | Severidade | Bloqueia | Responsável |
|---|---|---|---|---|
| I-09 | **Chave da Anthropic não configurada.** Verificado: nem user-secrets nem variável de ambiente. O adaptador está pronto e `GET /api/diagnostics/ai` reporta `isConfigured: false` | Alta | Smoke test real e uso do motor de IA de ponta a ponta | **Você**: `dotnet user-secrets set "Ai:Anthropic:ApiKey" "<chave>" --project src/VoxAgents.Api`. A chave não é lida nem registrada pelo assistente |
| I-05a | **Fontes PowerBuilder exportados inexistentes.** O Tutorial do PB 22 (`Tutorial\Solutions\`) traz workspace real — `MyWorkspace.pbw`, `pbtutor.pbt`, `pbtutor.pbl` (680 KB), `tutor_pb.pbl` — mas o código está dentro dos PBLs | Alta | Fase E | **Decisão sua**: antecipar o export via ORCAScript (recomendado), fornecer árvore já exportada, ou aceitar fontes sintéticos |
| S-09 | Avaliação jurídica (LGPD, propriedade intelectual, retenção) | Alta | uso de projeto empresarial real | **Você** |
| I-10 | Docker Desktop instável nesta máquina | Média | operação | Observado: daemon caiu durante extração de imagem; `com.docker.service` segue parado. Monitorar |
| I-03 / I-04 | Node 22.21.1 abaixo do mínimo do Angular 22.3.0; CLI em 19.2.18 | Média | Sprint 05 | você, na Sprint 05 |
| I-06 | Cliente SVN 1.9.5 (2016) | Média | Sprint 02 | você, na Sprint 02 |

Resolvidos: I-01, I-02, I-07, I-08 (Fase B).

---

## Últimos testes executados

**2026-11-30**

```
dotnet build                                            → 0 Aviso(s), 0 Erro(s)
dotnet test --project tests/VoxAgents.UnitTests          → total 222, falhou 0
dotnet test --project tests/VoxAgents.IntegrationTests   → total  88, falhou 0, ignorado 1
  (sem VOXAGENTS_TEST_CONNECTION)                        → reportados como ignorados
```

Verificação direta no banco:

```
demand_status_history ........ 83 registros
audit_log / DemandStatusChanged 30
audit_log / outcome = Denied .. 10  (DemandTransitionDenied, WorkspaceRegistrationRejected)
tabelas ...................... 16
```

---

## Decisões da Fase C

**ADR-018** Anthropic Claude primário (revisa a ADR-004) · **ADR-019** não adotar o Microsoft Agent Framework · **ADR-020** agentes são configuração · **ADR-021** estimativas em intervalos · **ADR-022** progresso verificável ou indeterminado · **ADR-023** autoridade separada da validade · **ADR-024** enums como texto na API · **ADR-025** sem logger estático global · **ADR-026** identificação de ator por cabeçalho.

Detalhes em [DECISIONS.md](DECISIONS.md), que tem 26 ADRs.

### Dois defeitos encontrados pela própria implementação

1. **Um agente podia aprovar o próprio trabalho.** A tabela de transições declarava `AwaitingApproval → Approved` como válida sem olhar quem pedia. Corrigido pela ADR-023: validade e autoridade são verificações separadas, e a recusa devolve 403, não 409.

2. **A API só era hospedável uma vez por processo.** `Log.Logger` do Serilog é estático e congela na primeira configuração. O sintoma apareceu no teste de integração (`The logger is already frozen`), mas o defeito era de desenho. Corrigido pela ADR-025 na API e no Worker.

---

## Próxima atividade

**Aguardando aprovação para iniciar a Fase G.** O plano e os critérios de aceite estão em [sprints/SPRINT_01.md](sprints/SPRINT_01.md). A Fase F depende de **dois** impedimentos, e agora os dois bloqueiam de verdade:

- **I-09** (chave da Anthropic): o ciclo de execução de Arthur faz chamadas reais ao modelo. Sem a chave, a Fase F não pode ser demonstrada, apenas testada com provedor falso.
- **I-05a** (fontes PowerBuilder exportados): a análise precisa citar arquivos e objetos que existem de fato. Sem fontes reais, o critério 3 da Fase F não é verificável.
