# Versões

Versões exatas de ferramentas, imagens e pacotes. Nenhuma foi escrita de memória: cada linha indica como foi confirmada. Resolvidas a 30/11/2026.

Qualquer alteração depois da etiqueta `eval-v1` exige uma razão registada em `docs/decisions.md` e a repetição das execuções afetadas.

## Regra de escolha

- **`Microsoft.*`, `System.*`, EF Core e Npgsql:** a versão 10.0.x mais recente, porque a 11.x exige `net11.0` (`packages.md`).
- **Pacotes de terceiros:** a versão estável mais recente que suporta `net10.0` (ou `netstandard2.x`/`net8.0`, que o `net10.0` consome).
- **Imagens:** a versão GA mais recente, exceto o `.0` de uma versão *major* acabada de sair. As imagens ficam fixadas por *tag* exata e por *digest*.
- **Sem pré-lançamentos.** Onde o único pacote disponível é *beta*, a decisão fica registada abaixo.

## Ferramentas

| Ferramenta | Versão | Confirmação |
|---|---|---|
| SDK .NET | 10.0.404 | `dotnet --version` |
| Runtime .NET / ASP.NET Core | 10.0.15 | `dotnet --list-runtimes` |
| Docker (Desktop, VM de 18 GB) | 29.9.3 | `docker version`, `docker info` |
| Git | 2.56.1 | `git --version` |
| Claude Code | 2.1.332 | `claude --version` |
| dotnet-agent-kit | *commit* `5234a0c` | `git -C ..\dotnet-agent-kit rev-parse HEAD` |
| `dotnet-ef` (ferramenta local) | 10.0.15 | `dotnet package search dotnet-ef --exact-match` |
| OpenSSL (Git for Windows) | o do Git 2.56.1 | `/ucrt64/bin/openssl` |

## Anfitrião

| Aspeto | Estado desde 02/12/2026 | Confirmação |
|---|---|---|
| Placa e BIOS | MSI MS-7B86, UEFI, BIOS M.70 | `Get-CimInstance Win32_ComputerSystem`, `Win32_BIOS` |
| TPM | 2.0, ativo | `Get-PnpDevice -Class SecurityDevices` |
| BitLocker no `C:` (disco do Docker) | proteção ativa; XTS-AES 128; **só o espaço usado** cifrado (100 %); BitLocker 2.0, com os protetores TPM e palavra-passe numérica | `scripts/check-bitlocker.ps1`, `results/raw/l2/20261202T181311081Z.json`; saída de `manage-bde -status C:` fornecida pelo autor a 03/12/2026 |

Como só o espaço usado foi cifrado, o que tenha sido apagado do disco antes de 02/12/2026 pode continuar legível no espaço livre até ser reescrito: é uma limitação a declarar (RNF-06, Q7).

O estado da cifragem mantém-se até ao fim da avaliação. As execuções formativas do H1 e do I1 de 02/12/2026 são anteriores e correram com o disco por cifrar.

## CI (GitHub Actions)

*Actions* fixadas pelo SHA do *commit* da *release*, obtido com `gh api repos/<repo>/releases/latest` e `gh api repos/<repo>/git/ref/tags/<tag>`.

| *Action* / *runner* | Versão | SHA |
|---|---|---|
| `actions/checkout` | v7.0.1 | `3d3c42e5aac5ba805825da76410c181273ba90b1` |
| `actions/setup-dotnet` | v6.1.0 | `0f4a354dd5547a28c70b7853dbd95d5b67886e73` |
| *Runner* | `ubuntu-24.04` | imagem gerida pelo GitHub |

## Imagens

*Digest* do índice multiplataforma, obtido com `docker buildx imagetools inspect <imagem>`. *Tags* listadas na API do Docker Hub (ou do GitHub, no cAdvisor).

| Uso | Imagem | *Digest* |
|---|---|---|
| PostgreSQL 18 + PostGIS 3.7 (primário e réplica) | `postgis/postgis:18-3.7` | `sha256:6c3614d782094a536017671547fa94db99ab02b6df28ca8a50eaaacffe9bfdcf` |
| MongoDB Community (3 nós) | `mongo:9.0.8` | `sha256:b0c835c26e5997413e985000f1013c275377cd9607761c1784d486f6dd620b7f` |
| Redis Open Source (primário e réplica) | `redis:8.12.0` | `sha256:56a1737794e36c3ebe8a4544a8ab421af3ab1a6488fb2238aec228c404933fed` |
| Métricas por contentor | `ghcr.io/google/cadvisor:v0.61.1` | `sha256:4929b70e82079d001d0028b85d6a4dd25ad4666b719455c9542b983489963916` |
| Prometheus | `prom/prometheus:v3.16.0` | `sha256:e04987641b57704f408e31f6373ba4138ecf27cb4a165d24aabb6c38fddd0f06` |
| Grafana | `grafana/grafana:13.3.2` | `sha256:81556409ba48b2b922e0adb69a2511337d8ba7578f11962eefa6149a2d815101` |
| *Runtime* da API (imagem `parking-api`) | `mcr.microsoft.com/dotnet/aspnet:10.0.15` | `sha256:aac50ceef10391e78a899e3d2ccd00bbafa2dcb56ccf4586cbccf00edb84fc21` |
| *Runtime* dos *workers* e da ferramenta de migração (imagens `parking-workers` e `parking-migrator`) | `mcr.microsoft.com/dotnet/runtime:10.0.15` | `sha256:0a0e20d12b84b081fb737fddb92d8d205edce9ac2dc62796d2aab30f03804498` |

Alternativas consideradas e postas de lado:

- PostgreSQL 19.0: `.0` de uma versão *major* nova.
- MongoDB 8.0.38: ver a decisão V1.

Licenças:

- O Redis 8 é distribuído sob RSALv2, SSPLv1 ou AGPLv3, à escolha. O uso académico, sem distribuição, é compatível com a AGPLv3.
- O MongoDB Community usa a SSPL.

## Pacotes NuGet

Resolvidos com `dotnet package search <id> --exact-match --format json` (só versões estáveis). As frameworks-alvo e as licenças foram lidas no `.nuspec` de cada versão.

### Aplicação

| Pacote | Versão | Projeto | Notas |
|---|---|---|---|
| Microsoft.EntityFrameworkCore | 10.0.15 | Infrastructure.Postgres | 11.0.0 exige `net11.0` |
| Microsoft.EntityFrameworkCore.Design | 10.0.15 | Infrastructure.Postgres (migrações) | |
| Npgsql.EntityFrameworkCore.PostgreSQL | 10.0.4 | Infrastructure.Postgres | |
| Npgsql.OpenTelemetry | 10.0.4 | Telemetry | `AddNpgsql()`; o rastreio do Npgsql vem do próprio Npgsql |
| MongoDB.Driver | 3.14.1 | Infrastructure.Mongo | ver a decisão V2 |
| StackExchange.Redis | 3.4.35 | Infrastructure.Redis | MIT; tem alvo `net10.0` |
| FluentValidation | 12.2.0 | Application, Api | Apache-2.0; alvo `net8.0` |
| FluentValidation.DependencyInjectionExtensions | 12.2.0 | Api | |
| Microsoft.AspNetCore.Authentication.JwtBearer | 10.0.15 | Api | |
| Microsoft.Bcl.Cryptography | 10.0.16 | Api | fixada para corrigir a dependência transitiva 10.0.2 do JwtBearer (GHSA-jhxf-6qff-p2jg; F5-VERIFY) |
| Microsoft.AspNetCore.OpenApi | 10.0.15 | Api | |
| Scalar.AspNetCore | 3.4.0 | Api | MIT; alvo `net10.0` |
| Microsoft.Extensions.Hosting | 10.0.15 | Workers, Simulator | |
| OpenTelemetry.Extensions.Hosting | 1.21.0 | Telemetry | Apache-2.0 |
| OpenTelemetry.Exporter.OpenTelemetryProtocol | 1.21.0 | Telemetry | `UseOtlpExporter()`, só com `OTEL_EXPORTER_OTLP_ENDPOINT` |
| OpenTelemetry.Instrumentation.AspNetCore | 1.21.0 | Api | |
| OpenTelemetry.Instrumentation.Http | 1.21.0 | Api, Workers | |
| OpenTelemetry.Instrumentation.Runtime | 1.21.0 | Telemetry | |
| Microsoft.Extensions.Diagnostics | 10.0.15 | Telemetry | `AddMetrics()` (`IMeterFactory`); linha 10.0, como o resto de `Microsoft.*` |

### Testes

| Pacote | Versão | Notas |
|---|---|---|
| xunit.v3 | 4.0.3 | Apache-2.0; usa a Microsoft Testing Platform v2 (`xunit.v3.mtp-v2`); ver a decisão V5 |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.15 | |
| Microsoft.Extensions.TimeProvider.Testing | 10.11.1 | a 11.0.1 é da linha do .NET 11 |
| Testcontainers | 4.17.0 | MIT; alvo `net10.0` |
| Testcontainers.PostgreSql | 4.17.0 | |
| Testcontainers.MongoDb | 4.17.0 | API do conjunto replicado a confirmar no passo 13 |
| Testcontainers.Redis | 4.17.0 | |
| OpenTelemetry.Exporter.InMemory | 1.21.0 | resolvida com a CLI a 01/12/2026; os testes do rastreio passam pelo registo real do OpenTelemetry de cada *host* (F3 passo 12a) |

### Carga

| Pacote | Versão | Notas |
|---|---|---|
| NBomber | 6.7.1 | alvo `netstandard2.1`; licença NBomber License Agreement 3.2 (em vigor desde 01/09/2026), em ficheiro `LICENSE` dentro do pacote; a secção 2.6 isenta o uso académico (teses, dissertações e investigação não comercial), confirmado na F5 (F5-NBOMBER); ver a decisão V4 |

### Ferramentas

| Pacote | Versão | Notas |
|---|---|---|
| System.CommandLine | 3.0.0 | MIT; alvo `net10.0`; versão estável mais recente, resolvida com a CLI a 01/12/2026 (a linha 2.0.x vai até à 2.0.15, para `net8.0`). Usado só em `tools/Parking.Simulator` (F3-SIM) |

## Decisões

Aprovadas pelo autor a 30/11/2026 e registadas em `docs/decisions.md`.

| ID | Questão | Decisão |
|---|---|---|
| V1 | MongoDB 9.0.8 ou 8.0.38 | 9.0.8: versão *major* mais recente, já com 8 correções; a tabela oficial dá o *driver* 3.10 a 3.13 como compatível com o 9.0 e o 8.0 |
| V2 | *Driver* MongoDB 3.14.1 ou 3.13.0 | 3.14.1. A tabela de compatibilidade (docs/drivers/csharp/current/compatibility) só vai até à 3.13. Regista-se a lacuna e confirma-se no teste de ligação do passo 13. Confirmado em 01/12/2026 contra o servidor 9.0.8 |
| V3 | `OpenTelemetry.Exporter.Prometheus.AspNetCore` e `OpenTelemetry.Instrumentation.StackExchangeRedis` só existem em *beta* (1.21.0-beta.1) | Não usar. Métricas por OTLP (pacote estável) para o recetor OTLP nativo do Prometheus 3; *spans* manuais com `ActivitySource` nas chamadas ao Redis |
| V4 | `NBomber.Http` 7.0.0 depende de `System.Net.Http.Json` 11.0.0 e de `NBomber.Contracts` 6.4.1, sem condizer com o NBomber 6.7.1 | Não usar. Os cenários usam `HttpClient` de `IHttpClientFactory` |
| V5 | O xUnit v3 4.x corre sobre a Microsoft Testing Platform v2: dispensa `Microsoft.NET.Test.Sdk` e `xunit.runner.visualstudio` e exige `"test": { "runner": "Microsoft.Testing.Platform" }` no `global.json`. A sintaxe do filtro por *trait* muda (provavelmente `--filter-trait`, por confirmar) | Adotar a MTP; confirmar a sintaxe no passo 5 e corrigir os comandos do `CLAUDE.md` |
| V6 | `Npgsql.EntityFrameworkCore.PostgreSQL.NetTopologySuite` 10.0.4 estava fixado para o PostGIS, mas a F2 gera a geografia dos parques na base de dados a partir da latitude e da longitude (F2-SCHEMA) e nenhum projeto o referencia | Removido do `Directory.Packages.props` a 01/12/2026 (F2-CLOSE). Volta só se a V-PG (F6) precisar de tipos geométricos no código; nesse caso, versão resolvida com a CLI |
