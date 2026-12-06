# Verificação do realismo dos dados simulados

Passo 6 da fase F5. Responde à secção 7.1.3 do relatório (v43, «Validação do realismo dos dados simulados»): número de eventos por dia, taxa média e de pico, e forma da curva de ocupação diária por zona. Os parâmetros vêm da Tabela 9.

Os critérios e as tolerâncias foram fixados antes de medir (decisão F5-6 em `docs/decisions.md`).

## Como repetir

Um comando, com a árvore limpa (o ficheiro de saída tem de ser novo):

```powershell
dotnet run --project tools/Parking.Simulator -c Release -- realism --seed 20261203 --commit <hash> --out <ficheiro>.json
```

Resultado desta verificação: `results/raw/realism/20261203T141859Z.json` (*commit* `7377527`, semente 20261203, sem alterações por gravar).

Duas execuções posteriores do mesmo comando, com os mesmos argumentos, produziram ficheiros idênticos a esse (SHA-256 `9e0fc1aa…`).

## Resultados

| ID | Critério | Medido | Resultado |
|---|---|---|---|
| C1 | cada um de 7 dias a 17 eventos/s: 1 440 000 ±3 % | 1 468 740 a 1 468 856 | cumprido (ver nota) |
| C2 | cada um dos 120 dias do histórico: 144 000 ±1 % | 143 974 a 144 045 | cumprido |
| C3 | E1, E2, E3: 8,5, 17, 170 eventos/s ±0,5 %; pico = 10 × média ±1 % | 8,496; 16,981; 169,994; 10,011 | cumprido |
| C4 | cada zona e tipo de dia: correlação ≥ 0,90 e desvio absoluto médio ≤ 80 ‰ | menor correlação 0,926; maior desvio 46,1 ‰ | cumprido |
| C5 | cada grande evento liberta ≥ 200 de 500 lugares num intervalo de relatório | 5 eventos, 272 a 291 lugares | cumprido |
| C6 | 6 ocupações por lugar e dia ±10 % | 6,16 | cumprido |

**Nota ao C1:** os valores ficam 2 % acima de 1 440 000 por escolha, não por erro de medição: 17 eventos/s × 86 400 s são 1 468 800 (F5-6A). A tolerância de ±3 % foi fixada já a saber isso, por isso o C1 não mostra uma coincidência com os 1,44 milhões. A diferença está registada na especificação (R15).

Medidos sem critério:

- duração média das ocupações: 107 min;
- ocupações por lugar e dia no histórico a 10 %: 5,03.

## O que esta verificação não prova

- **Não há comparação com dados reais.** As curvas de procura (três tipos de zona, dia útil, sábado, domingo) e os grandes eventos são escolhas do projeto. O C4 mostra que os dados seguem as curvas definidas, não que as curvas são as de uma cidade. A 7.1.3 declara-o e a 7.1.7 trata-o como ameaça à validade externa.
- **O C6 não é uma validação independente.** A memória do estado (2 450 s) foi calibrada para dar 6 ocupações, com a semente 7; a verificação usou outra semente.
- **Débito constante.** Os picos dos perfis são de ocupação. A taxa de pico só existe como débito injetado no E3 (decisão do autor).
- **Histórico a 10 %.** Com um relatório a cada 50 min, o estado é sorteado de novo em todos os relatórios (a memória de 2 450 s não se aplica): cada relatório é independente. As 5,03 ocupações por dia e as durações resultam dessa amostragem, e a libertação de um grande evento distribui-se pelos 50 min seguintes. Não afeta a comparação do J1, que usa o mesmo histórico nas duas condições.
- **O C4 só cobre a série de 17 eventos/s.** A curva não foi medida no histórico de 120 dias.
- **C5 com poucos casos:** 5 grandes eventos na semana medida.
- **C4:** as horas de grandes eventos e a hora seguinte ficam fora da comparação.
- **Duração das ocupações:** a Tabela 9 não a indica, apesar de a 7.1.3 a citar (R14).

## Dados que diferem do texto

| Texto da 7.1.3 | Estado |
|---|---|
| utilizadores, veículos e meios de pagamento gerados com uma biblioteca de dados sintéticos | gerados pelo gerador de semente do protótipo, sem biblioteca (F5-H, R16): o texto a corrigir no relatório |
| relógio simulado no J1 | decidido (F5-H, F5-H-CLK): relógio simulado por deslocamento, como no texto |
| estado esperado de cada lugar registado pelo simulador | existe em `generate`; o plano de carga passa a registá-lo no passo 8 |
| relógios dessincronizados e sensores silenciosos | acrescentados, desligados por omissão; nenhum cenário de aceitação os usa |
| 5 000 lugares distribuídos por parques e zonas | 10 zonas de 5 parques de 100 lugares; o catálogo é criado no passo 7 |
