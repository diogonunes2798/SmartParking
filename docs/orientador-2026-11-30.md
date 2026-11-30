# Mensagem ao orientador (rascunho, 30/11/2026)

**Assunto:** Protótipo — decisões de desenho que precisam do seu acordo

Caro Professor,

Antes de começar a implementação (início a 02/12), revi a especificação do protótipo e fechei as questões em aberto. As que se seguem alteram o método de avaliação ou o texto do relatório, por isso peço o seu acordo. Avanço com estas propostas como provisórias e altero-as se discordar.

**1. Variantes monolíticas (V-PG e V-MG).** O v43 não especifica como processam os eventos. Proposta: o evento e o estado gravam-se na mesma transação, sem barramento nem projetores; a auditoria e a receita entram na transação do comando, sem outbox. Consequência: o tempo «recebido até visível» fica quase nulo nestas variantes, o que declaro na comparação.

**2. Rampa de carga na V-PG (F1/K1).** Como a V-PG não tem consumidores, a rampa aumenta a taxa de chegada com recursos fixos até à saturação, e comparo o ponto de saturação e a latência com H. A eficiência de escalonamento ≥ 0,8 (RNF-02) aplica-se só a H.

**3. Repartição de recursos.** A repartição de H somava 6,0 vCPU sem margem para o republicador, a agregação e o ciclo de vida. Proposta inicial: PostgreSQL 1,5 vCPU, MongoDB 2,25, Redis 0,5, *workers* 1,75, a fixar no ensaio formativo. Em V-PG e V-MG a API mantém 2 vCPU e o orçamento da variante vai para a base de dados. Isto altera a secção 7.1.2.

**4. Contagem do armazenamento (J1, RNF-05).** Arquivo em NDJSON comprimido (gzip). Conta-se uma cópia lógica de cada repositório (dados e índices do primário, mais o arquivo); o total com réplicas regista-se à parte.

**5. Condição «sem políticas» no J1.** A agregação fica ativa nas duas condições, porque os relatórios precisam dela; alterna-se só retenção, compressão e arquivo. O alvo de CPU (≥ 5 % inferior) pode não ser atingido, e nesse caso reporto-o como resultado.

**6. Duração e análise do J1.** 24 h em tempo real, 3 pares. Com 3 observações por condição, o teste exato de Mann-Whitney bilateral tem p mínimo de 0,10 e nunca é significativo a 0,05. Por isso proponho decidir o J1 de forma descritiva (mediana e amplitude face aos limiares de 10 % e 5 %), sem teste inferencial. O calendário das execuções fica dependente dos tempos de reposição, que meço até 28/12.

**7. Cifragem em repouso.** O MongoDB Community não a inclui. Proposta: BitLocker no disco da máquina e cifragem na aplicação dos dados pessoais, declarando a limitação.

**8. Âmbito do RNF-03.** Avalio a recuperação só para a perda do Redis (H1) e a paragem do publicador (G2). A falha dos primários PostgreSQL e MongoDB fica fora e declara-se como limitação: as réplicas garantem a durabilidade, não o tempo de recuperação.

**Alterações ao relatório que resultam da especificação:**

- R1 (5.3 e Figura 8): os eventos ficam gravados no MongoDB antes de entrarem no barramento, com um republicador.
- R2 (5.6.2, 5.8, Tabelas 17 e 18): confirmar a coerência com R1.
- R3 (5.3, 5.4, 5.4.1 e 5.9): reservas, contratos, câmaras e parquímetros ficam fora do protótipo.
- R4 (7.1.2): indicar os componentes novos no orçamento de recursos (ver ponto 3).

Se preferir, falamos disto numa reunião curta.

Com os melhores cumprimentos,
Diogo Nunes
