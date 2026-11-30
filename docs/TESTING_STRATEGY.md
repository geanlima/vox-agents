# Estratégia de testes

> **Estado:** em vigor desde a Fase B. Automação de interface desktop entra na
> Sprint 03.

A regra que vale acima de todas as outras: **teste não executado é reportado como
não executado.** Nunca como aprovado. Isso está em `docs/SECURITY.md` como regra
obrigatória 10, e é o requisito que molda esta estratégia inteira.

---

## Estado atual

```
dotnet build                                            → 0 avisos, 0 erros
dotnet test --project tests/VoxAgents.UnitTests          → 222 testes
dotnet test --project tests/VoxAgents.IntegrationTests   →  88 testes
```

**310 testes.** Dos 88 de integração, 1 é reportado como **ignorado** — o smoke
test que faz chamada real ao provedor de IA, sem chave configurada.

---

## Três categorias, com propósitos distintos

### 1. Testes determinísticos — `VoxAgents.UnitTests`

Sem rede, sem banco, sem custo. Rodam em segundos e são a rede de segurança do
dia a dia.

| Área | O que cobrem |
|---|---|
| Máquina de estados | Toda transição inválida a partir de cada um dos 22 status |
| Autoridade | Agente tentando aprovar, concluir ou cancelar é recusado |
| Limite de retrabalho | Três ciclos automáticos; o quarto desvia para `Blocked` |
| Auditoria | Conversão para UTC, truncamento, `Denied` distinto de `Failed` |
| Orçamento | Gate consultado antes de cada tentativa; negação não chama o provedor |
| Conformidade | Re-solicitação, campo não previsto, validação de domínio |
| Arquitetura | Fronteiras de camada |

#### O princípio do teste da máquina de estados

A tabela esperada de transições está escrita **no teste**, status por status, de
forma independente da implementação. Não é derivada da própria máquina.

Um teste que pergunta à máquina o que ela permite e depois confirma que ela
permite aquilo não testa nada — é uma tautologia com aparência de cobertura. O
teste só tem valor porque alguém escreveu a expectativa duas vezes, em lugares
diferentes, e as duas têm de concordar.

#### Testes de arquitetura

`LayerDependencyTests` falha o build quando uma dependência atravessa uma
fronteira:

- `Domain` não depende de nada.
- `Application` depende apenas de `Domain` — sem EF Core, Npgsql, `Anthropic`,
  `OpenAI`, `Microsoft.Extensions.AI`, ASP.NET Core ou Serilog.
- `AgentEngine` não depende da API.

O prefixo `Microsoft.Extensions.AI` é verificado de forma exata, de propósito:
Application depende legitimamente de outros `Microsoft.Extensions.*`.

### 2. Testes de integração — `VoxAgents.IntegrationTests`

Contra a API e o PostgreSQL reais. Cobrem o que só falha quando as peças se
encontram: migrations aplicadas, índices, constraints, códigos HTTP, serialização
de enums, imutabilidade da auditoria no `SaveChanges`.

Sem a variável `VOXAGENTS_TEST_CONNECTION`, todo teste que precisa do banco é
reportado como **ignorado**, com a mensagem dizendo o que configurar:

```
(sem VOXAGENTS_TEST_CONNECTION) → total 88, ignorados 62, aprovados 26, falhou 0
```

Os 26 que rodam não tocam o banco: tabela de preços, validação de opções do
provedor e registro de ferramentas e de provedores. Eles vivem neste projeto por
referenciarem internos de `VoxAgents.Infrastructure`, não por precisarem de
infraestrutura em execução.

Esses números foram **medidos**, não presumidos. É o mecanismo de que Helena vai
depender na Sprint 03: teste que não executou nunca aparece como aprovado.

Cada teste cria as próprias entidades com identificadores únicos: a suíte roda
contra um banco compartilhado, e testes que disputam a mesma linha falham por
motivo errado.

### 3. Avaliações de qualidade de modelo — Sprint 03+

Separadas das duas categorias acima, porque medem outra coisa e falham de outro
jeito.

Um teste determinístico responde "o código faz o que foi especificado?" com sim
ou não. Uma avaliação responde "o modelo analisou bem?" com uma medida que varia
entre execuções. Misturar as duas produz uma suíte que falha de forma
intermitente e que as pessoas aprendem a ignorar — o pior resultado possível.

O que as avaliações vão medir, com demandas PowerBuilder representativas:

- Precisão da análise técnica.
- Acerto na identificação de objetos afetados.
- Precisão das estimativas, comparando intervalo previsto com tempo real.
- Qualidade das implementações.
- Capacidade de detectar erro de compilação.
- Taxa de sucesso e custo por execução.

Ferramenta candidata: `Microsoft.Extensions.AI.Evaluation` 10.11.1, já verificada
como disponível. A decisão fica para a Sprint 03, quando houver o que avaliar.

---

## Provedores de IA em teste

**Nenhum teste determinístico chama um provedor real.** Um teste que chama a rede
falha quando a internet oscila e cobra a cada execução.

O motor é exercitado com `FakeAiProvider`, que devolve respostas roteirizadas e
registra as requisições recebidas. Isso permite verificar coisas que seriam
impraticáveis contra o provedor real:

| Cenário | Como é simulado |
|---|---|
| Resposta não conforme | Script devolve `"lixo"` |
| Recusa de classificador | `StopReason = "refusal"` com categoria |
| Truncamento | `StopReason = "max_tokens"` |
| Falha de rede | Status `Failed` com motivo |
| Orçamento esgotado no meio | `FakeBudgetGate.DenyAfter` |

### O smoke test real

Um único teste faz chamada real, e só quando `ANTHROPIC_API_KEY` está definida.
Sem a chave, a mensagem de `Assert.Skip` diz, em palavras:

> Este teste NÃO foi executado e NÃO está aprovado.

Usa `claude-haiku-5-5`, o modelo mais barato, de propósito: o smoke test verifica
a integração, não a qualidade do raciocínio.

---

## Automação de interface desktop — Sprint 03

Helena precisará automatizar interface Windows de aplicação PowerBuilder.

| Ferramenta | Situação |
|---|---|
| **FlaUI** (`FlaUI.Core`, `FlaUI.UIA3` 5.0.0) | Primeira opção: .NET, sobre UI Automation, mesma stack |
| Windows UI Automation | API nativa, mais trabalho manual |
| TestComplete | Comercial, com suporte específico a PowerBuilder |

**Limitação conhecida:** controles PowerBuilder, em especial DataWindow, expõem
árvore de acessibilidade pobre. Automação de DataWindow é o ponto mais difícil e
será avaliada em *spike* antes de assumir compromisso.

Até lá, e depois dela quando for o caso, teste não automatizável é classificado
como `NotExecuted` ou `Blocked`, com o motivo registrado — nunca como `Passed`.

---

## Prioridades de cobertura

Ordem da especificação, com o estado atual:

| # | Área | Estado |
|---|---|---|
| 1 | Regras de negócio | coberto |
| 2 | Máquina de estados | coberto, exaustivamente |
| 3 | Controle de permissões | coberto — verificado no banco a cada chamada de ferramenta |
| 4 | Restrições de ferramentas | coberto — nenhuma ferramenta de escrita registrada, com teste que falha se aparecer |
| 5 | Segurança de diretórios | coberto — 23 testes de escape, três com junction real |
| 6 | Isolamento de workspaces | Sprint 02 |
| 7 | Persistência | coberto |
| 8 | Comunicação entre agentes | Sprint 04 |
| 9 | Controle de concorrência | parcial — fila com SKIP LOCKED coberta; coordenação entre instâncias na Sprint 04 |
| 10 | Controle de orçamento | coberto |
| 11 | Aprovações | coberto |
| 12 | Cancelamento | coberto — pedido gravado por outra unidade de trabalho é visto (ADR-038) |
| 13 | Recuperação de falhas | coberto — retomada do checkpoint sem repetir chamadas (ADR-037) |

---

## Convenções

| Item | Convenção |
|---|---|
| Nome | `Metodo_Cenario_Resultado`, em português |
| Asserções | Shouldly, com mensagem explicando o **porquê** quando não é óbvio |
| Tempo | `FakeTimeProvider`, nunca `DateTimeOffset.UtcNow` |
| Runner | xUnit v3 sobre Microsoft Testing Platform, declarado em `global.json` |
| `CA1707` | Suprimido apenas em projetos de teste: `Metodo_Cenario_Resultado` é o que torna a saída de falha legível |
| Cancelamento | `TestContext.Current.CancellationToken` em todo `await` |

---

## Comandos

```powershell
dotnet test --project tests/VoxAgents.UnitTests
```

```powershell
$env:VOXAGENTS_TEST_CONNECTION = "Host=localhost;Port=5433;Database=voxagents;Username=voxagents;Password=<senha do .env>"; dotnet test --project tests/VoxAgents.IntegrationTests
```

Incluindo o smoke test real, que consome tokens e é cobrado:

```powershell
$env:ANTHROPIC_API_KEY = "<sua chave>"; dotnet test --project tests/VoxAgents.IntegrationTests
```
