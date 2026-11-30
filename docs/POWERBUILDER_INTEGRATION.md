# Integração com PowerBuilder

> **Estado:** análise estática na Fase E da Sprint 01. Export, import e compilação na
> Sprint 02.

---

## Instalação detectada

PowerBuilder **22.0** em `C:\Program Files (x86)\Appeon\PowerBuilder 22.0`.

| Executável | Finalidade | Usado em |
|---|---|---|
| `pb220.exe` | IDE | — (não automatizável) |
| `orcascr220.exe` | **ORCAScript** — export, import, build, regenerate por script | Sprint 02 |
| `pbautobuild220.exe` | **PBAutoBuild** — build automatizado por arquivo de configuração | Sprint 02 |
| `pbc220.exe` | Compilador de linha de comando | Sprint 02 |
| `SDK\ORCA\` | `pborca.h`, `pborca.lib`, `orca.pdf` — ORCA API em C | **não usado** (ADR-006) |
| `SDK\PBNI\` | PBNI, `pbsig220.exe`, `pbx2pbd220.exe` | avaliação futura |

Runtimes disponíveis: `22.1.0.2828` e `22.2.0.3409`, em
`C:\Program Files (x86)\Appeon\Common\PowerBuilder`.

Cliente Oracle 12.1.0 em `C:\Oracle\product\12.1.0\client_1`.

### Por que CLI e não a ORCA API

A ORCA API é uma biblioteca C (`pborca.h` + `pborca.lib`). Consumi-la de .NET exige um
wrapper nativo, e **não há Visual Studio nem toolset MSVC nesta máquina**. Os
executáveis de linha de comando cobrem export, import, build e regenerate, que é o
necessário, e produzem log parseável (ADR-006).

Se a ORCA API se tornar indispensável, entra como projeto separado com toolchain
própria, sem alterar o resto da arquitetura.

---

## Arquivos

### Fontes exportados — o agente lê

| Extensão | Tipo de objeto |
|---|---|
| `.srw` | Window |
| `.srd` | DataWindow |
| `.sru` | User object |
| `.srf` | Function |
| `.srm` | Menu |
| `.srs` | Structure |
| `.sra` | Application |
| `.srp` | Pipeline |

### Binários — o agente nunca lê como texto

| Extensão | Tipo |
|---|---|
| `.pbl` | Library (binário) |
| `.pbd` | Dynamic library (binário) |
| `.pbt` | Target (texto, mas de configuração) |
| `.pbw` | Workspace (texto, mas de configuração) |

`read_file` recusa `.pbl` e `.pbd` com mensagem explicando que exigem ferramenta
oficial (ADR-007). A validação é por extensão **e** por assinatura de arquivo: alguém
pode renomear um PBL.

**Motivo.** Ler um PBL como texto produz lixo. Lixo no contexto do modelo produz
alucinação confiante — exatamente o pior resultado possível em análise de impacto.

---

## Análise estática (implementada na Fase E)

Sobre fontes exportados, sem executar o PowerBuilder:

| Capacidade | Como |
|---|---|
| Identificar objetos | cabeçalho `global type <nome> from <ancestral>` |
| Listar funções | declarações `public function` / `private function` / `protected function` |
| Listar eventos | blocos `event <nome>` e `on <objeto>.<evento>` |
| Identificar herança | cláusula `from` do cabeçalho |
| Analisar DataWindow | `table(`, `column=`, `retrieve=` em `.srd` |
| Mapear dependências | referências a outros objetos no corpo dos scripts |
| Identificar referências | busca textual com contexto, por objeto |

Limitação honesta: análise textual acha referência por nome. Não resolve sobrecarga, nem polimorfismo em tempo de execução, nem chamada dinâmica por string (`TriggerEvent`, `PostEvent`, `Dynamic`, `CREATE USING`).

**Isso não é nota de rodapé: é campo obrigatório do resultado** (ADR-036). `PowerBuilderObjectAnalysis.Limitations` é preenchido em toda análise, com as limitações específicas de DataWindow acrescentadas quando aplicável, e a descrição da ferramenta instrui o agente a repassá-las nas premissas de qualquer estimativa.

Uma estimativa confiante e errada é aprovada; uma ausência de estimativa é investigada. Por isso omitir a limitação seria pior que não analisar.

### Ferramentas disponíveis

| Ferramenta | O que faz |
|---|---|
| `list_powerbuilder_objects` | Inventaria os fontes exportados por tipo, e **relata quantos binários encontrou** |
| `analyze_powerbuilder_object` | Objeto, ancestral, funções com escopo e retorno, eventos, controles, referências e, em DataWindow, tabelas, colunas e o SELECT |

Quando o workspace tem apenas binários, o inventário diz em palavras que o projeto **não** está vazio: o código está dentro das bibliotecas e precisa ser exportado. Sem essa nota, o agente receberia "zero objetos" e escreveria uma análise fundamentada em nada (ADR-035).

---

## Export e import (Sprint 02)

Via ORCAScript. Export para análise:

```
start session
set debug true
set liblist "lib1.pbl;lib2.pbl"
set application "lib1.pbl" "app_nome"
scc set connect property logfile "export.log"
export library "lib1.pbl" object "w_cadastro_cliente" "window" "w_cadastro_cliente.srw"
end session
```

Regras:

- O script é **gerado** pela plataforma, nunca escrito pelo modelo diretamente.
- Caminhos são validados pelo path jail antes da geração.
- Sempre em cópia do projeto, nunca na árvore original.
- Log capturado e anexado como evidência.

---

## Compilação (Sprint 02)

Via PBAutoBuild, que exige um arquivo de configuração JSON e um `.pbt` válido.

### Riscos reconhecidos

| Risco | Tratamento |
|---|---|
| Licença de PowerBuilder necessária para build | Falha explícita, não silenciosa |
| `.pbt`/`.pbw` precisam estar consistentes | Validação antes de tentar |
| Comportamento não documentado do `pbautobuild` | *Spike* com timebox na Sprint 02 |
| 32-bit e dependente do ambiente Windows | Compilação não é containerizável; roda nesta máquina |
| Build demorado em base grande | Timeout generoso e cancelável |

**Regra inviolável:** compilação bem-sucedida exige evidência — log e artefato. Sem
isso, o status é `BuildFailed` ou `Inconclusive`, nunca sucesso presumido
(ver [SECURITY.md](SECURITY.md), regra 11).

Erros de compilação são parseados do log e devolvidos ao agente como dado estruturado
(arquivo, linha, código, mensagem), não como texto bruto.

---

## Testes de aplicação desktop (Sprint 03)

Helena precisará automatizar interface Windows. Candidatos a avaliar:

| Ferramenta | Observação |
|---|---|
| **FlaUI** | .NET, sobre UI Automation. Primeira opção: mesma stack. |
| **Windows UI Automation** | API nativa, mais trabalho manual |
| **TestComplete** | Comercial, com suporte específico a PowerBuilder |

Limitação conhecida: controles PowerBuilder, em especial DataWindow, expõem árvore de
acessibilidade pobre. Automação de DataWindow é o ponto mais difícil e será avaliada
em *spike* antes de assumir compromisso.

Até lá, teste não automatizável é classificado como `NotExecuted` ou `Blocked`, com o
motivo registrado — nunca como `Passed`.

---

## Controle de versão

| Sistema | Cliente | Observação |
|---|---|---|
| Git | 2.55.0 | Pronto |
| SVN | 1.9.5 (TortoiseSVN) | **Defasado.** Working copies de clientes 1.10+ são ilegíveis. Atualizar para cliente 1.14 antes da Sprint 02 (impedimento I-06) |

Fontes exportados são texto e versionam bem. PBLs **não** são versionados pelo
VoxAgents (`.gitignore`).

`push` e `commit` em SVN exigem aprovação humana sempre.
