# Guião de desenvolvimento do protótipo

Início: 30/11/2026. Entrega: 18/01/2027. Orçamento estimado: **240 horas** (cerca de 34 por semana).

As horas são estimativas sem histórico de execução. No limite de 29 h por semana há cerca de 203 h, menos 37 do que o estimado. Regista as horas reais em cada fase.

## Como usar este guião

Segue as fases pela ordem em que aparecem (F0 a F8) e, dentro de cada fase, os passos do número 1 até ao último. Só passas ao passo seguinte quando o critério **Pronto** estiver cumprido. A fase termina quando a **Saída** for verdadeira.

- **Marcar:** assinala a caixa quando houver prova (saída de um comando, teste verde, ficheiro criado).
- **Sessão:** salvo indicação em contrário, abre-a na raiz do repositório:

```powershell
claude --plugin-dir ..\dotnet-agent-kit --model sonnet --advisor opus
```

- **Entre passos:** pede um de cada vez, por exemplo «Avança com o passo 3 e para no fim para eu rever».
- **Testes:** nos passos com um cenário (A1 a L2), usa `/dotnet-agent-kit:tdd` e começa pelo teste.
- **Commits:** pelo menos um por passo que altere o repositório.
- **Fechar a sessão:** corre `/dotnet-agent-kit:wrap-up`.
- **Retomar uma fase:** abre uma sessão nova e escreve:

```text
Continuamos a fase F_. Lê docs/guiao.md e diz-me o que está feito e qual é o próximo passo. Não alteres nada antes de eu confirmar.
```

- **Skills:** quando um passo tem a linha **Skills**, pede ao Claude que as carregue antes de começar, por exemplo «Avança com o passo 4 usando as skills `ef-core` e `migrate`», ou escreve `/dotnet-agent-kit:ef-core`. Um passo sem essa linha não precisa de nenhuma. Para MongoDB e Redis não há *skill*: aplicam-se as regras do projeto. Em `ef-core` ignora-se a proibição de repositórios, e em `messaging` o outbox por módulo.
- **Comandos transversais:**

| Comando | Quando |
|---|---|
| `tdd` | passos com cenário de teste |
| `build-fix` | a compilação falha ou há testes vermelhos que não consegues resolver |
| `verify` | passo de verificação de cada fase |
| `code-review` | a seguir ao `verify` |
| `spec` | surge uma funcionalidade que a especificação 001 não cobre |
| `wrap-up` | antes de fechar a sessão (só corre se o escreveres) |
| `doctor` | na F0 e depois de atualizar ferramentas |

- **Fase concluída:** testes dos cenários verdes, compilação sem avisos, *commit* feito, caixas marcadas, decisões registadas e parágrafo da secção 5.9 do relatório escrito.

## Calendário

| Fase | Datas | Horas | Resultado |
|---|---|---:|---|
| F0 Preparação | 30/11 a 02/12 | 8 | ferramentas ativas, especificação aprovada |
| F1 Esqueleto e ambiente | 02/12 a 06/12 | 18 | solução compila, motores arrancam |
| F2 Núcleo relacional | 07/12 a 11/12 | 30 | B1 a B4 |
| F3 Ingestão e leitura | 12/12 a 20/12 | 40 | A1 a A4, C1, G1 a G3 |
| **Ponto de controlo** | **20/12** | | decisão de continuar |
| F4 Analítica, ciclo de vida, restantes requisitos | 21/12 a 24/12 | 28 | D1, H1, I1, I2, L1, L2 |
| F5 Simulador, carga e instrumentação | 26/12 a 28/12 | 24 | E1 a E3 e F1 executáveis |
| F6 Variantes V-PG e V-MG | 28/12 a 01/01 | 36 | testes comuns verdes; `eval-v1` |
| F7 Execuções sumativas | 02/01 a 10/01 | 16 | dados brutos completos |
| F8 Análise e escrita | 11/01 a 18/01 | 40 | relatório entregue |

**Este calendário excede a tua disponibilidade em parte do percurso.** F4 a F6 concentram 88 horas nos 12 dias de 21/12 a 01/01, com o Natal e o Ano Novo, o que equivale a cerca de 51 horas por semana. A 36 horas por semana caberiam cerca de 62, e faltariam 26. Decide no ponto de controlo de 20/12 como cobrir essa diferença. A escrita das 40 horas de F8 inclui só o que não for adiantado antes: escreve a secção 5.9 no fim de cada fase.

---

## F0. Preparação (8 h, 30/11 a 02/12)

- [x] **1. Instalar ou confirmar as ferramentas:** SDK .NET 10, Docker Desktop (VM a 18 GB), Git com `bash`, Claude Code atualizado, BitLocker ativo.
  **Pronto:** `dotnet --version`, `docker version`, `git --version` e `claude --version` respondem.
- [x] **2. Criar o repositório:** `git init`, `dotnet new gitignore`, pastas `docs/specs` e `.claude/rules`.
  **Pronto:** pastas criadas.
- [x] **3. Copiar os documentos:** `CLAUDE.md` para a raiz, `001-prototipo.md` para `docs/specs/` e este ficheiro para `docs/guiao.md`.
  **Pronto:** os três ficheiros no sítio.
- [x] **4. Obter o kit** numa pasta ao lado do repositório:

  ```powershell
  git clone https://github.com/codewithmukesh/dotnet-agent-kit.git ..\dotnet-agent-kit
  git -C ..\dotnet-agent-kit checkout 5234a0c
  ```

  **Pronto:** o kit está no *commit* `5234a0c`.
- [x] **5. Criar `.claude/settings.json`:**

  ```json
  {
    "model": "sonnet",
    "advisorModel": "opus",
    "env": { "CWM_SESSION_CONTEXT": "off" }
  }
  ```

  **Pronto:** ficheiro criado antes da primeira sessão.
- [x] **6. Copiar do kit as regras sem alterações:**

  ```powershell
  'coding-style','error-handling','packages','security','testing','workflow' |
    ForEach-Object { Copy-Item "..\dotnet-agent-kit\.claude\rules\$_.md" .claude\rules\ }
  ```

  **Pronto:** 6 ficheiros em `.claude/rules/`.
- [x] **7. Copiar as regras do projeto** para `.claude/rules/`: `architecture`, `data-access`, `messaging`, `mongodb`, `orchestration` e `performance`. Não correr `/dotnet-agent-kit:dotnet-init`.
  **Pronto:** 12 ficheiros em `.claude/rules/`.
- [x] **8. Abrir a primeira sessão** com o comando de «Como usar este guião» e correr `/dotnet-agent-kit:doctor`.
  **Pronto:** sem erros.
- [x] **9. Confirmar a configuração:** `/advisor` mostra o Opus ativo; `/memory` mostra o `CLAUDE.md` e as 12 regras. Se `DISABLE_TELEMETRY` estiver definida, o advisor fica desligado.
  **Pronto:** ambos confirmados.
- [x] **10. Rever a especificação.** Colar o *prompt* e responder a Q1 a Q10:

  ```text
  Lê CLAUDE.md, docs/specs/001-prototipo.md e docs/guiao.md. Não escrevas código.
  Aponta contradições, lacunas e riscos da especificação, consulta o advisor e
  faz-me perguntas sobre as questões em aberto, uma de cada vez.
  Regista cada resposta em docs/decisions.md.
  ```

  **Pronto:** todas as questões com resposta ou proposta provisória.
- [x] **11. Enviar ao orientador** Q1, Q4 a Q7 e as alterações R1 a R4.
  **Pronto:** enviado.
- [x] **12. Aprovar a especificação:** atualizar com as decisões e mudar o estado para `Approved`. Se a resposta do orientador demorar, avança com as propostas e regista o risco.
  **Pronto:** estado atualizado.
- [x] **13. Fazer o primeiro *commit*.**
  **Pronto:** `git status` limpo.

**Saída:** `/dotnet-agent-kit:doctor` sem erros; especificação aprovada.

---

## F1. Esqueleto e ambiente (18 h, 02/12 a 06/12)

**Antes de começar:** F0 concluída.

- [x] **1. Abrir sessão e colar o *prompt*:**

  ```text
  Fase F1 do guião (docs/guiao.md). Segue as secções 4, 6 e 11 da especificação
  e os passos 3 a 14 por ordem. Apresenta o plano com o critério de conclusão de
  cada passo, consulta o advisor sobre a replicação, a durabilidade e o orçamento
  de recursos e espera pela minha aprovação. Não escrevas código antes disso.
  ```

  **Pronto:** plano apresentado.
- [x] **2. Rever e aprovar o plano.**
  **Pronto:** aprovado por ti.
- [x] **3. Criar `docs/versions.md`** com as versões exatas de imagens e pacotes.
  **Pronto:** versões confirmadas na CLI e nos registos.
- [x] **4. Criar a solução:** `global.json`, `.editorconfig`, `Directory.Build.props` (avisos como erros, *nullable*), `Directory.Packages.props` e os projetos da secção 4.  
  **Skills:** `modern-csharp`, `configuration`  
  **Pronto:** `dotnet build` sem avisos.
- [x] **5. Escrever os testes de arquitetura** para as dependências.  
  **Skills:** `testing`  
  **Pronto:** `dotnet test` verde.
- [x] **6. Configurar a CI:** compilação, testes e formatação.  
  **Skills:** `ci-cd`  
  **Pronto:** primeira execução verde.
- [x] **7. Criar o *script* dos certificados TLS** de teste; os certificados ficam fora do Git.
  **Pronto:** certificados gerados e ignorados pelo Git.
- [x] **8. `deploy/compose.h.yml`, PostgreSQL:** PostGIS, primário e réplica síncrona, TLS, quotas, *healthcheck*.  
  **Skills:** `docker`  
  **Pronto:** saudável e réplica síncrona confirmada.
- [x] **9. `deploy/compose.h.yml`, MongoDB:** 3 nós, TLS, quotas, *healthcheck*.  
  **Skills:** `docker`  
  **Pronto:** saudável, com um primário e dois secundários.
- [x] **10. `deploy/compose.h.yml`, Redis:** primário e réplica, `appendfsync always`, TLS, quotas, *healthcheck*.  
  **Skills:** `docker`  
  **Pronto:** `docker compose -f deploy/compose.h.yml up -d --wait` com tudo saudável.
- [x] **11. Criar `scripts/reset.ps1`** para repor o ambiente.
  **Pronto:** repor e voltar a arrancar sem passos manuais.
- [x] **12. Verificar as métricas por contentor** (cAdvisor ou `docker stats`).
  **Pronto:** CPU e memória recolhidas por contentor.
- [x] **13. Criar as *fixtures* Testcontainers** (o MongoDB como conjunto replicado).  
  **Skills:** `testing`  
  **Pronto:** um teste de ligação verde por motor.
- [x] **14. API base:** `/health`, *ProblemDetails*, autenticação de teste e funções.  
  **Skills:** `minimal-api`, `error-handling`, `authentication`, `logging`, `openapi`  
  **Pronto:** testes de saúde, 401 e 403 verdes.
- [x] **15. Verificar a fase:** `/dotnet-agent-kit:verify`, `/dotnet-agent-kit:code-review` e consulta ao advisor.
  **Pronto:** sem falhas por resolver.
- [x] **16. Fechar a fase:** *commit*, `docs/decisions.md`, secção 5.9 (ambiente e ferramentas) e `/dotnet-agent-kit:wrap-up`.
  **Pronto:** «Fase concluída» cumprida.

**Saída:** `docker compose up -d --wait` com tudo saudável; `dotnet build` e `dotnet test` verdes.

---

## F2. Núcleo relacional (30 h, 07/12 a 11/12)

**Antes de começar:** F1 concluída.

- [x] **1. Abrir sessão e colar o *prompt*:**

  ```text
  Fase F2 do guião. Segue os passos 3 a 13 por ordem. Em cada funcionalidade,
  escreve primeiro o teste e mostra-o a falhar. Propõe o modelo EF Core e a
  transação de fecho, consulta o advisor sobre essa transação e a concorrência
  e espera pela minha aprovação.
  ```

  **Pronto:** plano apresentado.
- [x] **2. Rever e aprovar o plano.**
  **Pronto:** aprovado por ti.
- [x] **3. Domínio:** entidades, regras de estado e cálculo de tarifas, com testes unitários primeiro.  
  **Skills:** `tdd`, `modern-csharp`  
  **Pronto:** testes unitários verdes.
- [x] **4. Base de dados:** `DbContext`, configurações, migrações, índices parciais, PostGIS.  
  **Skills:** `ef-core`, `migrate`  
  **Pronto:** migração aplicada num contentor de teste.
- [x] **5. Repositórios:** interfaces em `Application` e implementações.  
  **Skills:** `ef-core`, `dependency-injection`  
  **Pronto:** testes de integração e de arquitetura verdes.
- [x] **6. Auditoria só por acréscimo.**  
  **Skills:** `tdd`, `ef-core`  
  **Pronto:** teste que prova que a auditoria rejeita alterações.
- [x] **7. `IOutbox` em PostgreSQL,** na mesma transação da alteração e da auditoria.  
  **Skills:** `tdd`, `ef-core`, `messaging`  
  **Pronto:** teste que confirma que as três gravações ficam ou falham juntas.
- [x] **8. CRUD de parques, lugares, sensores e tarifários** (RF-06).  
  **Skills:** `tdd`, `minimal-api`, `error-handling`, `openapi`  
  **Pronto:** testes dos *endpoints* verdes.
- [x] **9. Sessões** (RF-02): teste B1 a falhar, depois abrir, prolongar, fechar e pagar.  
  **Skills:** `tdd`, `minimal-api`, `error-handling`  
  **Pronto:** B1 verde.
- [x] **10. Atomicidade:** teste B2 com falha injetada.  
  **Skills:** `tdd`  
  **Pronto:** B2 verde.
- [x] **11. Concorrência:** teste B3 com 100 repetições.  
  **Skills:** `tdd`, `ef-core`  
  **Pronto:** B3 verde.
- [x] **12. Alterações com sessões abertas:** teste B4.  
  **Skills:** `tdd`  
  **Pronto:** B4 verde.
- [x] **13. Publicador do outbox** atrás de `IEventBus`, com Redis Streams.  
  **Skills:** `messaging`, `resilience`  
  **Pronto:** teste de publicação verde.
- [x] **14. Verificar a fase:** `/dotnet-agent-kit:verify`, `/dotnet-agent-kit:code-review` e consulta ao advisor.
  **Pronto:** sem falhas por resolver.
- [x] **15. Fechar a fase:** *commit*, `docs/decisions.md`, secção 5.9 (lógica de negócio) e `/dotnet-agent-kit:wrap-up`.
  **Pronto:** «Fase concluída» cumprida.

**Saída:** B1 a B4 verdes; teste que prova que a auditoria rejeita alterações.

---

## F3. Ingestão e leitura (40 h, 12/12 a 20/12)

**Antes de começar:** F2 concluída.

- [x] **1. Abrir sessão e colar o *prompt*:**

  ```text
  Fase F3 do guião. Implementa a secção 7 da especificação seguindo os passos
  3 a 12 por ordem, com o teste antes da implementação. Antes do código, consulta
  o advisor sobre o script Lua, o republicador, a ordem entre vários consumidores
  e os casos de falha entre cada par de passos da ingestão. Apresenta a tabela
  desses casos e espera pela minha aprovação.
  ```

  **Pronto:** plano e tabela de falhas apresentados.
- [x] **2. Rever e aprovar o plano.**
  **Pronto:** aprovado por ti.
- [x] **3. Simulador mínimo:** sementes fixas e estado esperado.  
  **Skills:** `console-cli`  
  **Pronto:** a mesma semente produz os mesmos eventos.
- [x] **4. Validação e `rejected_events`.**  
  **Skills:** `tdd`, `minimal-api`, `error-handling`  
  **Pronto:** A4 verde.
- [x] **5. Escrita no MongoDB** com índices; duplicado devolve 200.  
  **Skills:** `tdd`  
  **Pronto:** testes de persistência e de duplicado verdes.
- [x] **6. Publicação no *stream*** com `traceparent`.  
  **Skills:** `opentelemetry`  
  **Pronto:** a mensagem aparece em `stream:occupancy`.
- [x] **7. *Script* Lua** com testes próprios (ordem, empate, repetição, estado repetido).  
  **Skills:** `tdd`  
  **Pronto:** testes do *script* verdes.
- [x] **8. Projetor** com grupo de consumidores, `XAUTOCLAIM` e `XACK` no fim.  
  **Skills:** `tdd`, `messaging`  
  **Pronto:** A1, A2, A3 e G3 verdes.
- [x] **9. Republicador** com limite de lote: primeiro o teste que para o Redis durante a ingestão.  
  **Skills:** `tdd`, `resilience`  
  **Pronto:** nenhum evento aceite se perde.
- [x] **10. Projetores dos eventos de domínio** com inbox.  
  **Skills:** `tdd`, `messaging`  
  **Pronto:** G2 verde.
- [x] **11. Consulta de disponibilidade.**  
  **Skills:** `tdd`, `minimal-api`  
  **Pronto:** C1 verde.
- [x] **12. Rastreio de ponta a ponta** e janela de consistência.  
  **Skills:** `tdd`, `opentelemetry`  
  **Pronto:** um evento visível no rastreio da API até ao Redis; G1 verde.
- [x] **13. Verificar a fase:** `/dotnet-agent-kit:verify`, `/dotnet-agent-kit:code-review` e consulta ao advisor.
  **Pronto:** sem falhas por resolver.
- [x] **14. Fechar a fase:** *commit*, `docs/decisions.md`, secção 5.9 (persistência híbrida e ingestão), revisão de 5.3 e Figura 8 (R1, R2) e `/dotnet-agent-kit:wrap-up`.
  **Pronto:** «Fase concluída» cumprida.

**Saída:** A1 a A4, C1 e G1 a G3 verdes; um evento visível no rastreio da API até ao Redis.

---

## Ponto de controlo (20/12)

- [x] **1.** Um evento e uma sessão funcionam de ponta a ponta em H.
- [x] **2.** A1 a A4 e B1 a B4 estão verdes.
- [x] **3.** Consegues cumprir as 144 h restantes (F4 a F8), incluindo as 88 h até 01/01.

Se os três se verificarem, passa à F4. Se algum falhar, decide nesse dia e fala com o orientador: (a) pedir o adiamento; ou (b) cortar a V-MG, o que obriga a rever HP7c, I3, K1 e OE7, e depois, se necessário, J1 e F1. Mantém as 5 repetições nos cenários com teste estatístico.

---

## F4. Analítica, ciclo de vida e restantes requisitos (28 h, 21/12 a 24/12)

**Antes de começar:** ponto de controlo decidido.

- [x] **1. Abrir sessão e colar o *prompt*:**

  ```text
  Fase F4 do guião. Segue os passos 3 a 10 por ordem, com o teste antes da
  implementação. Para o ciclo de vida, mostra em que ponto uma falha pode apagar
  dados não arquivados e como o teste o deteta. Consulta o advisor sobre o ciclo
  de vida e a reconstrução sob carga e espera pela minha aprovação.
  ```

  **Pronto:** plano apresentado.
- [x] **2. Rever e aprovar o plano.**
  **Pronto:** aprovado por ti.
- [x] **3. Agregação** idempotente e tabelas de resumo.  
  **Skills:** `tdd`, `ef-core`  
  **Pronto:** D1 verde.
- [x] **4. Relatórios e exportação CSV** (RF-05).  
  **Skills:** `tdd`, `minimal-api`, `openapi`  
  **Pronto:** testes dos *endpoints* verdes.
- [x] **5. Ciclo de vida:** arquivo, verificação, `expireAt`, interruptor, relógio simulado.  
  **Skills:** `tdd`, `configuration`  
  **Pronto:** teste que prova que nada expira sem arquivo verificado.
- [x] **6. Reconstrução do estado** e `scripts/fault-redis.ps1`, incluindo as mensagens de domínio por consumir (Q10).  
  **Skills:** `tdd`, `resilience`  
  **Pronto:** H1 verde.
- [x] **7. Evolução do esquema:** campos novos em `metadata`, novo tipo de sensor e sonda de 100 ms.  
  **Skills:** `tdd`  
  **Pronto:** I1 e I2 verdes.
- [x] **8. Pesquisa por raio.**  
  **Skills:** `tdd`, `minimal-api`  
  **Pronto:** L1 verde.
- [x] **9. Segurança:** RBAC, cifragem dos dados pessoais e apagamento.  
  **Skills:** `tdd`, `authentication`  
  **Pronto:** L2 verde.
- [x] **10. Ensaio curto do J1** (1 h) para medir armazenamento e CPU.
  **Pronto:** valores gravados em `results/`.
- [x] **11. Verificar a fase:** `/dotnet-agent-kit:verify`, `/dotnet-agent-kit:code-review` e consulta ao advisor.
  **Pronto:** sem falhas por resolver.
- [x] **12. Fechar a fase:** *commit*, `docs/decisions.md`, secção 5.9, início do Capítulo 6 e `/dotnet-agent-kit:wrap-up`.
  **Pronto:** «Fase concluída» cumprida.

**Saída:** D1, H1, I1, I2, L1 e L2 verdes.

---

## F5. Simulador, carga e instrumentação (24 h, 26/12 a 28/12)

**Antes de começar:** F4 concluída.

- [x] **1. Abrir sessão e colar o *prompt*:**

  ```text
  Fase F5 do guião. Segue os passos 3 a 11 por ordem. Quero que cada execução
  seja reproduzível com um único comando. Consulta o advisor sobre erros de
  medição, em particular a interferência do gerador e dos coletores, e espera
  pela minha aprovação.
  ```

  **Pronto:** plano apresentado.
- [x] **2. Rever e aprovar o plano.**
  **Pronto:** aprovado por ti.
- [x] **3. Perfis** diários e semanais por zona, com picos de grandes eventos.
  **Pronto:** perfis gerados a partir de uma semente.
- [x] **4. Anomalias:** 1 % de duplicados, 0,5 % fora de ordem, inválidos, novo sensor.
  **Pronto:** proporções confirmadas por contagem.
- [x] **5. Agregados esperados,** calculados sem usar código do protótipo.
  **Pronto:** coincidem com os do protótipo num conjunto pequeno.
- [x] **6. Verificar o realismo dos dados** (7.1.3).
  **Pronto:** verificação registada.
- [x] **7. Histórico** de ~120 dias a 10 % da densidade e cópias de segurança do histórico de 1 dia.
  **Pronto:** histórico carregado e reposto a partir da cópia.
- [x] **8. NBomber** com modelo aberto: E1, E2, E3 e rampa F1. Confirmar a licença.
  **Pronto:** cada cenário arranca num ensaio curto.
- [x] **9. Observabilidade:** Prometheus, Grafana, cAdvisor, `pg_stat_statements` e *profiler*.  
  **Skills:** `opentelemetry`, `docker`  
  **Pronto:** métricas visíveis durante um ensaio.
- [x] **10. `scripts/run-scenario.ps1`:** repor, carregar, aquecer 5 min, medir, recolher, verificar integridade e gravar em `results/raw/<cenário>/<variante>/<repetição>/` com versões, semente e *hash* do commit.
  **Pronto:** uma execução completa de E2 produzida só pelo *script*.
- [x] **11. Confirmar a capacidade da máquina:** variante, API, gerador e observabilidade dentro dos 18 GB.
  **Pronto:** sem trocas de memória nem CPU do gerador saturada.
- [x] **12. Verificar a fase:** `/dotnet-agent-kit:verify`, `/dotnet-agent-kit:code-review` e consulta ao advisor.
  **Pronto:** sem falhas por resolver.
- [x] **13. Fechar a fase:** *commit*, `docs/decisions.md`, secção 5.9 e `/dotnet-agent-kit:wrap-up`.
  **Pronto:** «Fase concluída» cumprida.

**Saída:** uma execução completa de E2 produzida só pelo *script*; E1, E3 e F1 executáveis.

---

## F6. Variantes monolíticas (36 h, 28/12 a 01/01)

**Antes de começar:** F5 concluída e Q1 decidida.

- [x] **1. Abrir sessão e colar o *prompt*:**

  ```text
  Fase F6 do guião. Implementa primeiro a variante V-PG, apenas atrás das
  interfaces existentes (passos 3 e 4). Se precisares de alterar o Domain ou a
  Application, para e explica porquê. Consulta o advisor, apresenta o plano e
  espera pela minha aprovação.
  ```

  **Pronto:** plano apresentado.
- [x] **2. Rever e aprovar o plano.**
  **Pronto:** aprovado por ti.
- [x] **3. V-PG:** implementações dos repositórios, índices e `compose.vpg.yml`.  
  **Skills:** `ef-core`, `docker`  
  **Pronto:** a variante arranca saudável.
- [x] **4. Parametrizar os testes funcionais** pelas variantes.  
  **Skills:** `testing`  
  **Pronto:** testes verdes em H e V-PG.
- [x] **5. V-MG:** pedir «Agora a V-MG, nas mesmas condições». Implementações, transações, 2dsphere e `compose.vmg.yml`.  
  **Skills:** `docker`  
  **Pronto:** os mesmos testes verdes nas três variantes.
- [x] **6. Teste I3.**  
  **Skills:** `testing`  
  **Pronto:** tempos e indisponibilidade registados nas duas variantes.
- [x] **7. `docs/baselines.md`:** índices e configuração, com justificação.
  **Pronto:** documento completo.
- [x] **8. Ensaio formativo de carga;** fixar a repartição de recursos (Q9).
  **Pronto:** repartição registada e aplicada.
- [x] **9. Verificar a fase:** `/dotnet-agent-kit:verify`, `/dotnet-agent-kit:code-review` e pedir ao advisor que procure desigualdades de tratamento entre variantes.
  **Pronto:** sem falhas por resolver. Verificado a 14/12 (F6-REVIEW): correções feitas; fica em aberto, registada, a causa dos dois 500 na V-MG (F6-FLAKY, 75a).
- [x] **10. Fechar a fase:** *commit*, `docs/decisions.md`, secção 5.9 e etiqueta `eval-v1`.
  **Pronto:** etiqueta criada (F6-CLOSE; `docs/relatorio/5.9-variantes-monoliticas.md`).

  **Antes de criar a `eval-v1`** (F5-CLOSE; depois da etiqueta, qualquer destas alterações obriga a registar a razão e repetir execuções):
  - [x] repetir `scripts/check-capacity.ps1` (F5-HOST-RAM): o ambiente fica dimensionado para 24 GiB sem alterar o anfitrião (105a, F6-DOC24); capacidade com E3 e degraus de 340/s e 510/s a passar em `results/raw/capacity/20261217T105403Z` e `20261217T113944Z` (F6-CAP11, F6-CAP12); nota retirada da secção 5.9;
  - [x] juntar a rampa e o F1 por escoamento ao `scripts/run-scenario.ps1` (31a; ensaiado a 14/12, F6-SCRIPTS);
  - [x] definir o ponto de saturação (K1, HP7b): 84a, 87a e 91a (F6-RAMP, F6-RAMP2);
  - [x] diagnosticar ou declarar o atraso da rampa a 340 eventos/s: o MongoDB (CPU do primário) satura na H e a V-PG passa o mesmo degrau (101a, F6-DIAG340); o estado lento da publicação declara-se como limitação (104a, F6-CAP10);
  - [x] repartição final do Q9 (feita no passo 10.4, F6-DIAG340 e F6-IDLE; a H mantém contenção de CPU nos nós MongoDB, limitação declarada na secção 5.9) (fixada no passo 8; a H mantém contenção de CPU nos nós MongoDB em carga, ver F6-Q9 e F6-IDLE) e paridade da ligação de leituras na V-PG e na V-MG (inspeção feita, F6-READS; falta medir as ligações com `pg_stat_activity` e o *pool* do MongoDB num E3 completo e a 340/s; nessa reavaliação registar também o tempo estrangulado absoluto, 82a);
  - [x] medir as ligações ao PostgreSQL também na H, contra `max_connections` 100 (API e 4 *workers*, *pools* de 100 cada; F6-READS): 26 ligações no degrau de 340/s (F6-DIAG340);
  - [x] confirmar que o `workers-1` da H (0,45 vCPU) não limita a agregação e o ciclo de vida: no ensaio do J1 sobre o `days120` (`results/raw/formative/J1/H/20261218T151534Z`, 30 min) usou 0,054 vCPU e foi travado em 3,4 % dos períodos (36 s); **mas os três nós MongoDB foram travados em 47 a 71 % dos períodos** enquanto o ciclo de vida arquivava (0,74 a 0,90 vCPU de 1,05), o que condiciona o J1 na H e fica declarado na secção 5.9;
  - [x] reconstruir o `day1` e o `days120` com o mesmo *commit* da semente e comparar as contagens (F6-DATA, F6-DATA2): contagens iguais às das cópias antigas e, no `day1`, entre as três variantes;
  - [x] `run-j1-short.ps1` passa o `--clock-offset` ao `send` (ensaiado com deslocamento zero);
  - [x] *script* do J1 sumativo sobre o `days120` (92a, 93a): ensaiado sobre o `days120` reconstruído, válido e íntegro (`results/raw/formative/J1/H/20261218T151534Z`; F6-J1-ENS);
  - [x] diagnosticar os 500 intermitentes na criação de dados da V-MG ou declará-los na tese (F6-FLAKY, 83a): declarados como limitação (97a), com a hipótese da criação implícita da coleção em transação e o extrato de 15/12 (a causa não ficou provada; secção 5.9);

**Saída:** testes comuns verdes nas três variantes; etiqueta `eval-v1`.

---

## F7. Execuções sumativas (16 h de trabalho, cerca de 8 dias de máquina, 02/01 a 10/01)

**Antes de começar:** etiqueta `eval-v1`. Esta fase não tem *prompt*: são execuções por *script*. Escreve noutro equipamento.

**Em todas as execuções:** verificar a integridade no fim, anotar anomalias e copiar `results/` para fora da máquina todos os dias. Uma correção ao código exige nova etiqueta, razão registada e repetição das execuções afetadas.

- [ ] **1. Preparar a máquina:** suspensão desligada, atualizações do Windows em pausa, sem outras aplicações, espaço em disco verificado.
  **Pronto:** máquina preparada.
- [ ] **2. Cenários funcionais** A a D e L sobre `eval-v1`.
  **Pronto:** relatório guardado.
- [ ] **3. 02/01 a 03/01 (~30 h de máquina):** K1 com E1 a E3, 5 repetições nas 3 variantes.
  **Pronto:** 45 execuções com dados brutos.
- [ ] **4. 04/01 (~15 h de máquina):** F1 (H com 1, 2 e 4 consumidores; rampa em V-PG; 5 repetições), G1 a G3, H1 e I1 a I3.
  **Pronto:** dados brutos de todos os cenários.
- [ ] **5. 05/01 a 10/01 (144 h de máquina, mais reposições):** J1, 6 execuções de 24 h. **Calendário por fechar (Q6):** 144 h não deixam tempo para reposições. Mover o J1 para 04/01 a 10/01 só resulta se cada reposição levar no máximo 4 h, e K1 com F1 a I3 não cabem em 02/01 a 03/01 com as reposições. Medir os tempos na F5 (passos 7 e 10) e decidir a 20/12.
  **Pronto:** 6 execuções com integridade verificada.
- [ ] **6. Fechar a fase:** confirmar que `results/` está completo e copiado para fora da máquina.
  **Pronto:** «Fase concluída» cumprida.

Não há folga para repetir o J1. Se o código ficar pronto antes, antecipa tudo. Se o calendário derrapar, reduz primeiro o âmbito com o orientador; não encurtes execuções sem o declarar.

**Saída:** dados brutos completos.

---

## F8. Análise e escrita (40 h, 11/01 a 18/01)

**Antes de começar:** F7 concluída.

- [ ] **1. Abrir sessão e colar o *prompt*:**

  ```text
  Fase F8 do guião, passos 2 e 3. Lê apenas results/raw. Gera o script de análise,
  as tabelas e os gráficos. Cada valor tem de ser rastreável a um ficheiro. Não
  interpretes resultados que não existam e consulta o advisor sobre a aplicação
  dos testes estatísticos.
  ```

  **Pronto:** plano apresentado.
- [ ] **2. *Script* de análise:** mediana, amplitude, percentis, Mann-Whitney, A12, Holm.
  **Pronto:** tabelas geradas a partir dos dados brutos.
- [ ] **3. Gráficos:** CDF das latências, débito contra latência, *speedup*.
  **Pronto:** gráficos gerados por *script*.
- [ ] **4. Secções 7.2 a 7.4:** resultados, volume elevado, evolução do esquema.
  **Pronto:** texto escrito.
- [ ] **5. Secção 7.5:** comparação com as monolíticas.
  **Pronto:** texto escrito.
- [ ] **6. Secção 7.6:** tabela de requisitos e objetivos; decidir HP1 a HP7.
  **Pronto:** cada hipótese com decisão justificada.
- [ ] **7. Secções 7.7 a 7.9:** compromissos, iterações e síntese (substituir a síntese provisória).
  **Pronto:** texto escrito.
- [ ] **8. Capítulo 6:** cenário, ambiente, execução dos UC-01 a UC-05.
  **Pronto:** capítulo completo.
- [ ] **9. Capítulo 8:** contributos, QI1 a QI3, comunicação, limitações.
  **Pronto:** capítulo completo.
- [ ] **10. Aplicar R1 a R6** e confirmar a secção 5.9.
  **Pronto:** alterações feitas.
- [ ] **11. Resumo, *abstract*** e declaração de uso de IA, segundo as regras da instituição.
  **Pronto:** textos incluídos.
- [ ] **12. Conferir cada número do texto** com os ficheiros de resultados.
  **Pronto:** sem divergências.
- [ ] **13. Publicar o repositório** com instruções de reprodução, sem segredos nem certificados.
  **Pronto:** repositório acessível.
- [ ] **14. Entregar o relatório.**
  **Pronto:** entregue até 18/01.

**Saída:** relatório entregue.

---

## Riscos

| Risco | Sinal | Resposta |
|---|---|---|
| Atraso acumulado | ponto de controlo falhado | adiar ou cortar a 20/12 |
| Máquina sem recursos | trocas de memória, CPU do gerador saturada | reduzir coletores; segunda máquina para o gerador, declarada |
| HP3 ou HP6 rejeitadas | eficiência < 0,8; CPU não desce | reportar como resultado e explicar a causa |
| Limite de uso do plano Claude | avisos de consumo | consultas ao advisor só nos momentos do CLAUDE.md |
| Falha na máquina durante o J1 | reinício, disco cheio | verificar espaço antes; cópias diárias |

---

## Anexo. Adaptação do kit

Consulta; não são passos a executar. dotnet-agent-kit 0.14.0, *commit* `5234a0c`. As regras do projeto prevalecem sobre as regras, as *skills* e os exemplos do kit.

| Tema | Adaptação | Onde fica |
|---|---|---|
| Acesso a dados | Alterar: o relatório (5.4.2 e 5.7) exige Repository. Repositórios específicos, nunca um genérico | `.claude/rules/data-access.md` |
| Arquitetura | Alterar: solução em camadas, para trocar entre H, V-PG e V-MG | `.claude/rules/architecture.md` |
| Outbox | Alterar: outbox em PostgreSQL com Redis Streams, atrás de uma interface | `.claude/rules/messaging.md` |
| Cache | Não aplicar ao estado de disponibilidade, que é um modelo de leitura em Redis | `.claude/rules/performance.md` |
| MongoDB | Regra própria: índices, idempotência, *write concern*, arquivo | `.claude/rules/mongodb.md` |
| Orquestração | Substituir o Aspire por docker compose com quotas de CPU e memória (7.1.2) | `.claude/rules/orchestration.md` |
| Testes | Manter | `.claude/rules/testing.md`, do kit |
| Erros | Manter | `.claude/rules/error-handling.md`, do kit |
| `/spec`, `/tdd`, `/verify`, `/code-review` | Manter, com os cenários A1 a L2 como critérios de aceitação | `CLAUDE.md` |

Na V-PG e na V-MG, o comportamento do outbox depende de Q1.

### Cenários como critérios de aceitação

| Comando | Aplicação |
|---|---|
| `/spec` | A especificação 001 é a referência. Uma especificação nova (002 em diante) só para o que ela não cubra, com os cenários identificados |
| `/tdd` | Cada ciclo começa por um teste com `[Trait("Scenario","…")]` |
| `/verify` | Além das 7 fases, correr os cenários da fase e apresentar a tabela cenário, resultado |
| `/code-review` | Rever contra os cenários e as regras do projeto, não contra o *modular slices* do kit |

Os cenários A1 a D1, G1 a H1, I2, L1 e L2 verificam-se com testes xUnit. E1 a E3, F1, I1, I3, J1 e K1 precisam de carga ou medição: a prova são execuções por *script*, com resultados em `results/`.

### Complementos propostos (por confirmar)

| Componente | Proposta |
|---|---|
| Versão | Cópia local fixa, carregada com `--plugin-dir` |
| Regras `coding-style`, `packages`, `security`, `workflow` | Copiar sem alterações |
| Agentes | `code-reviewer` e `build-error-resolver`; `refactor-cleaner` só antes de `eval-v1` |
| *Hooks* | Manter; desligar o contexto de início de sessão, que injeta a proibição de repositórios |
| Servidor Roslyn | Manter; registar a versão em `docs/versions.md` |
| Outros comandos | `/build-fix`, `/migrate`, `/wrap-up`, `/doctor`; `/scaffold` só no CRUD do RF-06, revendo a estrutura gerada |
| Não usar | `/dotnet-init` (o `CLAUDE.md` já existe); *skills* `modular-slices` e `aspire` |
