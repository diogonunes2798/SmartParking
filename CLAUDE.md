# Protótipo: arquitetura híbrida de persistência para estacionamento urbano

Projeto de mestrado. O código é o artefacto avaliado (DSRM): a reprodutibilidade e a rastreabilidade contam tanto como o funcionamento.

- Especificação: `docs/specs/001-prototipo.md`. Lê a secção relevante antes de implementar.
- Guião e progresso: `docs/guiao.md`. Atualiza as caixas da fase quando houver prova.
- Decisões: `docs/decisions.md` (data, decisão, razão, secção do relatório afetada).

## Língua

Fala comigo e escreve documentos em português europeu. Código, nomes, comentários e commits em inglês.

## Stack

.NET 10 / C# 14, ASP.NET Core Minimal APIs, EF Core 10 (Npgsql), PostgreSQL com PostGIS, MongoDB (3 nós), Redis (com réplica) e Redis Streams, FluentValidation, OpenTelemetry, xUnit v3, Testcontainers, NBomber, docker compose.

Sem Aspire, MediatR, bibliotecas de `Result<T>`, bibliotecas de *messaging* ou bases de dados em memória.

## Estrutura e dependências

`Domain` ← `Application` ← `Infrastructure.{Postgres,Mongo,Redis}` ← `Api` e `Workers`.

- `Domain` não referencia pacotes de persistência nem de ASP.NET.
- `Application` define as interfaces; as infraestruturas implementam-nas.
- A variante (`H`, `VPG`, `VMG`) escolhe-se por `Persistence:Variant`, só na composição da injeção de dependências. Nada de `if (variant)` no `Domain` ou na `Application`.

## Regras (prevalecem sobre o dotnet-agent-kit)

O detalhe está em `.claude/rules/`. Não o dupliques aqui.

| Regra | Essencial |
|---|---|
| `architecture.md` | Camadas; variante escolhida só na composição; paridade entre H, V-PG e V-MG |
| `data-access.md` | Repositórios específicos obrigatórios, nunca um genérico; relatórios só sobre resumos |
| `messaging.md` | Outbox atrás de `IOutbox`; em H, PostgreSQL e Redis Streams; `XACK` no fim |
| `mongodb.md` | Índices, `eventId` como `_id`, `majority` com `j: true`, arquivo verificado antes de expirar |
| `performance.md` | Nenhuma *cache* sobre o estado de disponibilidade |
| `orchestration.md` | docker compose com quotas; sem Aspire |

Regras gerais:

- **Tempo:** `TimeProvider` injetado; UTC; exceção documentada: `expireAt` usa o relógio real.
- **Medições:** não alterar configuração, versões ou código depois da etiqueta `eval-v1` sem registar a razão e repetir as execuções afetadas. Nunca editar ficheiros em `results/raw/`.

## Critérios de aceitação

Os cenários A1 a L2 (secção 12 da especificação) são os critérios de aceitação.

- `/spec`: a especificação 001 é a referência; uma nova só para o que ela não cubra, com os cenários identificados.
- `/tdd`: começa pelo teste do cenário, com a *trait* `Scenario`.
- `/verify`: corre também os cenários da fase e apresenta a tabela cenário, resultado.
- `/code-review`: revê contra os cenários e as regras deste projeto.
- E1 a E3, F1, I1, I3, J1 e K1 só contam como cumpridos com resultados em `results/`.

## Convenções .NET

- Um `IEndpoint` por funcionalidade; devolve `TypedResults`; erros em *ProblemDetails* com `code` estável.
- `internal sealed` por omissão; um tipo por ficheiro; *namespaces* de ficheiro.
- `CancellationToken` propagado em todas as chamadas assíncronas.
- `Guid.CreateVersion7()` para identificadores novos.
- Versões de pacotes exatas, resolvidas com a CLI, em `Directory.Packages.props`. `Microsoft.*` e EF Core em 10.0.x.
- Sem segredos no repositório. `.env` ignorado; fornecer `.env.example`.
- Sem dados pessoais em registos.

## Testes

- Integração com Testcontainers sobre os motores reais; *fixture* partilhada por *assembly*.
- Cada teste de cenário tem `[Trait("Scenario", "A1")]`.
- Nome: `Method_Scenario_ExpectedResult`.
- Nunca desativar nem enfraquecer um teste para o fazer passar.

## Comandos (confirmados na F1, 01/12/2026)

```bash
dotnet build                          # na raiz (Parking.slnx)
dotnet test                           # na raiz; corre a solução pela MTP (global.json)
dotnet test tests/Parking.IntegrationTests --filter "Scenario=A1"
dotnet test tests/Parking.IntegrationTests --filter-trait "Scenario=A1"   # equivalente (xUnit na MTP)
dotnet format --verify-no-changes
powershell -File scripts/build-images.ps1                           # imagens da API, dos workers, da migração (F3-COMPOSE) e da semente (F5); antes de subir a variante H
docker compose -f deploy/compose.h.yml up -d --wait                     # exige CLOCK_OFFSET em deploy/.env, que o reset.ps1 grava
docker compose -f deploy/compose.vpg.yml up -d --wait                    # variante V-PG (parar antes a H: mesmas portas)
powershell -File scripts/smoke-vpg.ps1                               # prova de ponta a ponta da V-PG
docker compose -f deploy/compose.vmg.yml up -d --wait                    # variante V-MG (parar antes as outras: mesmas portas)
powershell -File scripts/smoke-vmg.ps1                               # prova de ponta a ponta da V-MG, com os secundários parados (48a)
docker compose -f deploy/compose.h.yml --profile seed run --rm --no-deps seeder catalogue                                   # catálogo de referência numa base vazia; parar antes a API e os workers
# O semeador serve as três variantes (F6, passo 8): o mesmo comando com -f deploy/compose.vpg.yml ou compose.vmg.yml
docker compose -f deploy/compose.h.yml --profile seed run --rm --no-deps seeder history --window-end <aaaa-mm-dd> --days <dias>  # histórico; CLOCK_OFFSET tem de pôr o «agora» no fim da janela
powershell -File scripts/reset.ps1    # repor a variante H (down -v, up --wait, mongo1 primário); falha se faltarem as imagens
powershell -File scripts/reset.ps1 -RegenerateCertificates         # idem, com certificados novos; necessário depois de alterar certificados ou utilizadores
powershell -File scripts/ensure-network.ps1                         # rede partilhada com o Prometheus (F5-OBS-NET); o reset.ps1 e o restore.ps1 já a criam
docker compose -f deploy/compose.observability.yml up -d --wait   # cAdvisor, Prometheus (:9090), Grafana (:3000)
powershell -File scripts/smoke-h.ps1                                # prova de ponta a ponta no compose (HTTPS, ACL, MongoDB, workers)
powershell -File scripts/fault-redis.ps1                            # H1 no compose: remove o Redis e os volumes e cronometra a reconstrução; grava em results/raw/h1/
powershell -File scripts/run-i1.ps1                                 # I1 no compose (comando send do simulador); grava em results/raw/i1/
powershell -File scripts/run-i3.ps1 -Variant <VPG|VMG>                                  # I3 no compose da variante (parar as outras antes); grava em results/raw/i3/<variante>/
powershell -File scripts/run-j1-short.ps1                            # ensaio curto do J1 (~3 h 30; APAGA os dados da variante H); grava em results/raw/j1/
powershell -File scripts/snapshot.ps1 -Dataset <nome> -WindowEnd <aaaa-mm-dd> -RestoreAt <aaaa-mm-ddThh:mm:ssZ>   # cópia dos volumes de um conjunto de dados; recusa se já existir; deixa a pilha parada
powershell -File scripts/restore.ps1 -Dataset <nome>                                   # APAGA os dados da variante H, repõe a cópia e confirma o conteúdo (-VerifyOnly só compara)
powershell -File scripts/build-dataset.ps1 -Dataset <catalogue|day1|days120> -WindowEnd <aaaa-mm-dd> -RestoreAt <aaaa-mm-ddThh:mm:ssZ>   # constrói, copia e repõe um conjunto; APAGA os dados da variante H; grava em results/raw/datasets/
powershell -File scripts/run-scenario.ps1 -Scenario <E1|E2|E3|F1-RAMP|F1-DRAIN|J1>                           # execução completa (F5-STEP10, F6-RAMP, F6-J1; o J1 exige -Condition on ou off e usa o days120): repõe o day1, corre, verifica a integridade e grava manifest.json; a rampa (H e V-PG) repõe antes de cada degrau e o escoamento (H) corre a série do F1; APAGA os dados da variante; ensaios em results/raw/formative/, -Summative (só com a eval-v1) em results/raw/<cenário>/<variante>/<repetição>/
powershell -File scripts/check-capacity.ps1                                                   # capacidade da máquina (F5-STEP11, ~1 h): E3 completo e degraus de 340/s e 680/s com amostragem de memória e trocas; APAGA os dados da variante H; grava em results/raw/capacity/
powershell -File scripts/run-load.ps1 -Scenario <E1|E2|E3|F1-RAMP>                           # carga NBomber (modelo aberto) contra a pilha H com um conjunto reposto; F1-RAMP exige -Rate; -SampleConnections grava as ligações ao PostgreSQL e ao MongoDB em -connections.json (só em ensaios); grava em results/raw/load/, com a fila medida em -queue.json e o resumo do pg_stat_statements e do profiler em -profile.json; com a observabilidade de pé, as métricas em -metrics.json
powershell -File scripts/diagnose-load.ps1 -Scenario <E2|E3>                                  # carga com sondas ao Redis (F5-E3-DIAG); -ProfileRedis junta as fases de cada comando; APAGA os dados da variante H; grava -redis-probe.json em results/raw/load/
powershell -File scripts/run-f1.ps1 -Consumers <1|2|4>                                        # F1 por escoamento (F5-F1): para os workers, acumula um atraso e cronometra n consumidores iguais; repor o conjunto antes de cada medição; grava em results/raw/f1/
powershell -File scripts/run-f1-series.ps1                                                   # F1 em série de 5 blocos com aquecimento (F5-F1-REP, F6-RAMP, ~3 h 30); APAGA os dados da variante H em cada execução; grava em results/raw/f1/
powershell -File scripts/measure-idle.ps1                           # métricas em repouso das três variantes (F6, passo 9, ~25 min); APAGA os dados de cada uma; grava em results/raw/idle/
powershell -File scripts/check-bitlocker.ps1                        # L2: cifragem do disco do Docker (Q7); grava em results/raw/l2/ (-NoRecord para só ver)
dotnet tool restore                   # dotnet-ef 10.0.15, ferramenta local (dotnet-tools.json)
dotnet ef migrations add <Name> --context ParkingDbContext --project src/Parking.Infrastructure.Postgres --startup-project src/Parking.Infrastructure.Postgres --output-dir Persistence/Migrations
dotnet ef migrations script --context ParkingDbContext --project src/Parking.Infrastructure.Postgres --startup-project src/Parking.Infrastructure.Postgres --output <ficheiro>.sql
# V-PG tem um contexto próprio (F6, 46a): os mesmos comandos com --context MonolithicDbContext --output-dir Persistence/Monolithic/Migrations
```

- Um filtro que não encontre testes sai com o código 8 (falha na MTP): os filtros `Scenario=…` só passam depois de existir o primeiro teste do cenário.
- As migrações usam o `ParkingDbContextFactory` (não arrancam a API) e aplicam-se com a função dona do esquema (`ParkingDatabase.MigrateAsync`), nunca com `parking_app` (F2-MIG). Rever o SQL gerado antes do *commit*.

## Advisor

O modelo principal é o Sonnet e o advisor é o Opus. Consulta o advisor:

1. antes de fixar o desenho de cada fase;
2. antes de alterar o outbox, o *script* Lua, o republicador, a reconstrução, a concorrência de sessões ou o ciclo de vida;
3. quando o mesmo erro persistir após duas tentativas;
4. antes de declarar uma fase concluída;
5. antes de criar a etiqueta `eval-v1`.

Se o conselho contrariar a especificação ou a evidência dos testes, diz-mo em vez de o seguir.

## Forma de trabalhar

- Tarefas com 3 ou mais passos: propor plano e esperar acordo.
- Se faltar uma decisão ou a especificação for ambígua, pergunta. Não assumas.
- Concluído significa `dotnet build` e `dotnet test` sem falhas, com a saída apresentada.
- Um commit por alteração lógica (`feat:`, `fix:`, `test:`, `docs:`, `chore:`), com os testes.
- Não declarar valores de desempenho que não venham de ficheiros em `results/`.

## Skills do dotnet-agent-kit

Carrega a skill antes de começar a tarefa (prefixo `dotnet-agent-kit:`):

| Tarefa | Skills |
|---|---|
| Estrutura e C# | `modern-csharp`, `dependency-injection`, `configuration` |
| API | `minimal-api`, `error-handling`, `openapi`, `authentication` |
| Dados | `ef-core` (ignorar a proibição de repositórios), `messaging` (só os conceitos de outbox e inbox; sem outbox por módulo) |
| Operação | `docker`, `logging`, `opentelemetry`, `resilience`, `ci-cd` |
| Qualidade | `testing`, `spec`, `tdd`, `verify`, `code-review`, `build-fix` |

Não usar `modular-slices`, `aspire` nem `caching` para o estado de ocupação. MongoDB e Redis Streams: confirmar as API na documentação oficial da versão instalada.
